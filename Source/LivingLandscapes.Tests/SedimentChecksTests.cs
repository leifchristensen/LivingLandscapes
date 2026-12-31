using System;
using System.Collections.Generic;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// Issue 379 (owner decisions 2026-12-22): the sediment checks that replace "grain does not coarsen downstream"
/// (<see cref="SedimentChecks"/>, DevTools invariants 15 to 20). Each check passes the real river walk and laying step on a
/// hand-made river, and fails when its books are changed the way the law forbids: sediment created, a finer class turning into a
/// coarser one, load lost between cells, a class settling or being laid where the flow carries it, the load carried on coarsening.
/// </summary>
public class SedimentChecksTests
{
    private const int SizeX = 40, SizeZ = 9, Row = 4, Pond = 3;

    /// <summary>
    /// One river along row <see cref="Row"/>: steep at its head and flattening (so it picks up load and then drops it), entering the
    /// map loaded, ending at the map's edge or in still water. Walked by <see cref="Sediment.Deposits"/> and laid by
    /// <see cref="Sediment.Spread"/> with the books kept.
    /// </summary>
    private sealed class River
    {
        public readonly List<int> Cells = new List<int>();
        public readonly int[] Receiver = new int[SizeX * SizeZ];
        public readonly float[] Alluvium, Grain;
        public readonly float[] Filled;
        /// <summary>The depth of the water spilling over the ground cell (m), as the game derives it from the overflow's discharge.</summary>
        public const float SpillDepth = 0.2f;
        public const float GroundBelowWater = 0.2f;
        public readonly GrainLoads Grains;
        public readonly LaidBooks Books;
        public readonly SedimentSettings P;

        public River(bool endsInStillWater, bool room, bool keepBooks = true, bool poolThenRiffle = false, bool pondBesideChannel = false, bool pondOpenToEdge = true, bool pondSpills = false, bool barFull = false, bool landAtTheMouth = false, bool noCoast = false, bool pondFullToTheEdge = false, bool barBeyondTheMouth = false)
        {
            int n = SizeX * SizeZ;
            P = new SedimentSettings { accommodation = room };
            float[] discharge = new float[n], filled = new float[n], natural = new float[n], inflow = new float[n], width = new float[n],
                speed = new float[n], depth = new float[n];
            var still = new bool[n];
            for (int i = 0; i < n; i++)
            {
                Receiver[i] = -1;
                width[i] = 2f;
                speed[i] = 1.2f;
                depth[i] = 1f;
                int x0 = i % SizeX;
                // Pool then riffle: a gentle head (fine supply), a flat reach (x 10 to 19), a steep reach (x 20 to 27, coarse supply) and a flat one again.
                filled[i] = !poolThenRiffle ? 6f * (float)Math.Exp(-x0 / 5.0)
                    : x0 < 10 ? 10f - 0.02f * x0
                    : x0 < 20 ? 9.8f - 0.000001f * (x0 - 10)
                    : x0 < 28 ? 9.79998f - 0.5f * (x0 - 20)
                    : 5.79998f - 0.001f * (x0 - 28);
                if (poolThenRiffle && x0 >= 10 && x0 < 20)
                {
                    // The flat reach runs slow and shallow, so even the fines reach its bed.
                    speed[i] = 0.1f;
                    depth[i] = 0.3f;
                }
                natural[i] = filled[i] - 0.3f;
            }
            // Pond beside the channel: the river's last cells are still water no channel crosses, so its water runs out of the
            // network into them (the last three cells of the row, level). Open to the map's edge it is the sea; with its last
            // cell dry it is a pond enclosed inside the map.
            int channelEnd = pondBesideChannel ? SizeX - Pond : SizeX;
            for (int x = 0; x < SizeX; x++)
            {
                int c = Row * SizeX + x;
                if (x < channelEnd)
                {
                    Cells.Add(c);
                    discharge[c] = 10f;
                    Receiver[c] = x < SizeX - 1 ? c + 1 : -1;
                }
                else
                {
                    still[c] = true;
                    filled[c] = filled[Row * SizeX + channelEnd - 1];
                    natural[c] = filled[c] - 2f;
                }
            }
            inflow[Row * SizeX] = 10f;
            if (!pondBesideChannel)
                still[Row * SizeX + SizeX - 1] = endsInStillWater;
            else if (!pondOpenToEdge)
                still[Row * SizeX + SizeX - 1] = false;
            if (pondSpills)
            {
                // A full pond spills over the dry ground between it and the map's edge, where no channel runs: its water goes
                // pond cell to pond cell and then over the last cell of the row, lower than the pond, off the map. The pond's
                // floor lies at its surface, so it has no room and all it is given spills.
                for (int x = SizeX - Pond; x < SizeX - 1; x++)
                {
                    Receiver[Row * SizeX + x] = Row * SizeX + x + 1;
                    natural[Row * SizeX + x] = filled[Row * SizeX + x];
                }
                int ground = Row * SizeX + SizeX - 1;
                filled[ground] = filled[ground - 1] - 0.05f;
                // The ground stands above the level the pond's jet fills to, so only the spill lays on it; its room is the
                // GroundBelowWater metres under its water plus the flood stage.
                natural[ground] = filled[ground] - GroundBelowWater;
                // As in the game: no channel is shaped on that ground, so it has no depth or speed of its own.
                depth[ground] = 0f;
                speed[ground] = 0f;
            }
            if (barFull)
            {
                // The floor across the still water's first column already stands at its surface (a mouth bar built up): no room
                // there. The whole column is still water, as a bar across a mouth is.
                for (int z = 0; z < SizeZ; z++)
                {
                    natural[z * SizeX + SizeX - Pond] = filled[Row * SizeX + SizeX - Pond];
                    still[z * SizeX + SizeX - Pond] = true;
                }
            }
            if (pondFullToTheEdge)
            {
                // The pond's floor stands at its surface (no room), and its water runs cell to cell to the map's edge.
                for (int x = SizeX - Pond; x < SizeX; x++)
                {
                    natural[Row * SizeX + x] = filled[Row * SizeX + x];
                    Receiver[Row * SizeX + x] = x < SizeX - 1 ? Row * SizeX + x + 1 : -1;
                }
            }
            if (landAtTheMouth)
            {
                // Dry land across the whole second column of the still water: ground as high as a built-up floor would be,
                // but not still water, so not a full floor. One whole section of the jet has no cell with room.
                for (int z = 0; z < SizeZ; z++)
                {
                    natural[z * SizeX + SizeX - Pond + 1] = filled[Row * SizeX + SizeX - Pond];
                    still[z * SizeX + SizeX - Pond + 1] = false;
                }
            }
            if (barBeyondTheMouth)
            {
                // The same column as a floor of the still water built up to its surface: the same section, with no room.
                for (int z = 0; z < SizeZ; z++)
                {
                    natural[z * SizeX + SizeX - Pond + 1] = filled[Row * SizeX + SizeX - Pond];
                    still[z * SizeX + SizeX - Pond + 1] = true;
                }
            }
            if (poolThenRiffle)
                RiverSlopes.RunWithTheGround(Cells, Receiver, filled, speed, depth, SizeX);
            Filled = filled;
            Grains = new GrainLoads(P, speed, depth);
            Sediment.Deposits(Cells, Receiver, discharge, 1f, filled, inflow, null, still, SizeX, P, out float[] deposit, out float[] depositGrain,
                out _, out _, out _, out _, grains: Grains, gradedSlope: RiverSlopes.InBalance(Receiver, filled, inflow, still, SizeX),
                gouged: RiverSlopes.CutBanks(Cells, Receiver, filled, discharge, still, SizeX));
            Books = keepBooks ? new LaidBooks() : null;
            Sediment.Spread(Cells, Receiver, null, deposit, depositGrain, width, filled, natural, SizeX, SizeZ, P, new DepositLedger(P),
                out Alluvium, out Grain, discharge, still, grains: Grains, books: Books,
                overflowDepth: pondSpills ? i => i == Row * SizeX + SizeX - 1 ? SpillDepth : 0f : null,
                coastWater: noCoast ? _ => false : landAtTheMouth || barBeyondTheMouth ? i => still[i] : null);
        }

        public int Cell(int x) => Row * SizeX + x;

        public int Fines => Grains.Count - 1;

        /// <summary>A cell of the river that hands load of every class on to the next one.</summary>
        public int CarryingCell()
        {
            foreach (int c in Cells)
            {
                bool all = Receiver[c] >= 0;
                for (int i = 0; i < Grains.Count; i++)
                    all &= Grains.Onward[i][c] > 0.01f;
                if (all)
                    return c;
            }
            throw new InvalidOperationException("the fixture must carry every class through some cell");
        }
    }

    private static string Say(SedimentCheck r) => $"{r.Breaks} of {r.Cells} break it, worst {r.Worst} at cell {r.WorstCell}, class {r.WorstClass}";

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void TheRealWalkAndLayingStepPassEveryCheck(bool endsInStillWater, bool room)
    {
        var river = new River(endsInStillWater, room);
        GrainLoads g = river.Grains;
        LaidBooks b = river.Books;
        SedimentCheck settled = SedimentChecks.ConservationSettled(g), handed = SedimentChecks.HandedOn(g), laid = SedimentChecks.ConservationLaid(b),
            totals = SedimentChecks.MapTotalsLaid(b), settles = SedimentChecks.SettlesWhereFlowAllows(g), lays = SedimentChecks.LaysWhereFlowAllows(g, b),
            walkFines = SedimentChecks.LoadCarriedOn(g), laidFines = SedimentChecks.LoadCarriedOn(g, b);
        // The fixture must measure something, or passing proves nothing.
        Assert.Equal(SizeX, settled.Cells);
        Assert.True(handed.Cells > 10 && laid.Cells > 0 && lays.Cells > 0 && walkFines.Cells > 10, "the river must carry, settle and lay sediment");
        Assert.True(settled.Ok, "conservation, settled: " + Say(settled));
        Assert.True(handed.Ok, "conservation, handed on: " + Say(handed));
        Assert.True(laid.Ok, "conservation, deposited: " + Say(laid));
        Assert.True(totals.Ok, "conservation, map totals: " + Say(totals));
        Assert.True(settles.Ok, "settles where the flow allows: " + Say(settles));
        Assert.True(lays.Ok, "lays where the flow allows: " + Say(lays));
        Assert.True(walkFines.Ok, "load carried on, settled: " + Say(walkFines));
        Assert.True(laidFines.Ok, "load carried on, deposited: " + Say(laidFines));
    }

    /// <summary>
    /// Running water that leaves the network into still water beside it (a pond no channel crosses) lays its load there by the
    /// jet. The books count that load as leaving the last channel cell and as carried to the pond cell, which lays it as still
    /// water: nothing the pond took is booked as laid by the running cell, and all eight checks are asserted, for the sea beside
    /// the channel (open to the map's edge) and for a pond enclosed inside the map. The load still in the walk's water is taken
    /// over by the laying step at the still-water cell (issue 381): read with the laying step's books it arrives there, read on
    /// the walk alone it is handed to a cell the walk never visits.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LoadLaidInStillWaterBesideTheChannelIsBookedToThatWater(bool openToEdge)
    {
        var river = new River(false, true, pondBesideChannel: true, pondOpenToEdge: openToEdge);
        GrainLoads g = river.Grains;
        LaidBooks b = river.Books;
        int last = river.Cell(SizeX - Pond - 1), pond = river.Cell(SizeX - Pond);
        float carried = 0f, laidInPond = 0f, taken = 0f;
        for (int i = 0; i < g.Count; i++)
        {
            carried += b.Carried[i][pond];
            laidInPond += (float)b.Laid[i][pond];
            for (int x = SizeX - Pond; x < SizeX; x++)
                taken += b.OnBed[i][river.Cell(x)];
        }
        Assert.True(carried > 0f, "the river must hand load to the pond");
        Assert.True(laidInPond > 0f && taken > 0f, "the pond must take some of it");
        Assert.Equal(LaidBooks.StillWater, b.Kind[pond]);
        Assert.Equal(LaidBooks.Running, b.Kind[last]);
        SedimentCheck settled = SedimentChecks.ConservationSettled(g), handed = SedimentChecks.HandedOn(g, b), walkOnly = SedimentChecks.HandedOn(g),
            laid = SedimentChecks.ConservationLaid(b),
            totals = SedimentChecks.MapTotalsLaid(b), settles = SedimentChecks.SettlesWhereFlowAllows(g), lays = SedimentChecks.LaysWhereFlowAllows(g, b),
            walkFines = SedimentChecks.LoadCarriedOn(g), laidFines = SedimentChecks.LoadCarriedOn(g, b);
        Assert.True(settled.Ok, "conservation, settled: " + Say(settled));
        Assert.True(handed.Ok, "conservation, handed on, with the laying step's books: " + Say(handed));
        // Without the books the check cannot see the handover: the one break is at the still-water cell, as before the fix.
        Assert.True(walkOnly.Breaks == 1 && walkOnly.WorstCell == pond, "conservation, handed on, the walk alone: " + Say(walkOnly));
        float offeredAtPond = 0f, handedToPond = 0f;
        for (int i = 0; i < g.Count; i++)
        {
            offeredAtPond += b.Offered[i][pond];
            handedToPond += g.Onward[i][last];
        }
        Assert.True(handedToPond > 0f, "the walk must hand load to the pond");
        Assert.Equal(handedToPond, offeredAtPond, 4);
        Assert.True(laid.Ok, "conservation, deposited: " + Say(laid));
        Assert.True(totals.Ok, "conservation, map totals: " + Say(totals));
        Assert.True(settles.Ok, "settles where the flow allows: " + Say(settles));
        Assert.True(lays.Ok, "lays where the flow allows: " + Say(lays));
        Assert.True(walkFines.Ok, "load carried on, settled: " + Say(walkFines));
        Assert.True(laidFines.Ok, "load carried on, deposited: " + Say(laidFines));
    }

    /// <summary>
    /// Coarse first (owner decision 2026-12-22): a finer size is laid at no larger share of what is due than the coarser sizes
    /// before it; a size with nothing due sets no limit; the share never rises again.
    /// </summary>
    [Fact]
    public void AFinerSizeIsLaidAtNoLargerShareThanTheCoarserOnes()
    {
        float share = Principles.SedimentTransport.CoarseFirstShareFloat(1f, 2f, 8f); // gravel: a quarter found room
        Assert.Equal(0.25f, share, 6);
        Assert.Equal(0.25f, Principles.SedimentTransport.CoarseFirstShareFloat(share, 0f, 0f), 6); // no sand due: no new limit
        Assert.Equal(0.25f, Principles.SedimentTransport.CoarseFirstShareFloat(share, 3f, 3f), 6); // fines all laid: the limit stays
        Assert.Equal(0f, Principles.SedimentTransport.CoarseFirstShareFloat(share, 0f, 5f), 6); // none found room: nothing finer is laid
    }

    /// <summary>
    /// Coarse first in the laying step: on a river whose ground has not room for all that is due, at every cell the ground
    /// takes no larger share of a finer size's due than of a coarser one's, and the fining check on the laying step passes.
    /// The fixture must be short of room somewhere, or the test proves nothing. Both variants are laid by the floodplain law
    /// (the fixture gives no flow direction, so the still mouth has no jet); the jet's coarse first is tested by
    /// AFullFloorAtTheMouthHoldsTheFinerSizesBackToo.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithRoomShortTheGroundTakesNoLargerShareOfAFinerSize(bool endsInStillWater)
    {
        var river = new River(endsInStillWater, true, poolThenRiffle: true);
        LaidBooks b = river.Books;
        int short_ = 0;
        foreach (int c in river.Cells)
        {
            float coarser = 1f;
            for (int i = 0; i < river.Grains.Count; i++)
            {
                if (b.Due[i][c] <= 1e-4f)
                    continue;
                float share = (float)b.Laid[i][c] / b.Due[i][c];
                Assert.True(share <= coarser + 1e-3f, $"cell {c}, class {i}: the ground took {share} of what was due, more than the {coarser} of a coarser size");
                coarser = Math.Min(coarser, share);
            }
            if (coarser < 0.99f)
                short_++;
        }
        Assert.True(short_ > 0, "the fixture must have cells short of room");
        SedimentCheck laidFines = SedimentChecks.LoadCarriedOn(river.Grains, b);
        Assert.True(laidFines.Cells > 10, "the river must carry load past cells that lay some");
        Assert.True(laidFines.Ok, "load carried on, deposited: " + Say(laidFines));
    }

    /// <summary>
    /// A full lake spills over ground no channel runs on (owner 2026-12-18, "Settle along the way"): the load it has no room
    /// for settles on that ground by the settling law, coarse more than fine, and only the rest leaves the map. The books
    /// close: what the ground took is laid by the lake's cell, the rest is booked as leaving.
    /// </summary>
    [Fact]
    public void ALakesSpillSettlesOnTheGroundItCrosses()
    {
        var river = new River(false, true, pondBesideChannel: true, pondOpenToEdge: false, pondSpills: true);
        LaidBooks b = river.Books;
        int ground = river.Cell(SizeX - 1);
        float onGround = 0f, left = 0f;
        var share = new float[river.Grains.Count];
        for (int i = 0; i < river.Grains.Count; i++)
        {
            onGround += b.OnBed[i][ground];
            left += b.Exit[i];
            share[i] = b.OnBed[i][ground] + b.Exit[i] > 0f ? b.OnBed[i][ground] / (b.OnBed[i][ground] + b.Exit[i]) : float.NaN;
        }
        Assert.True(onGround > 0f, "the spill must lay sediment on the ground it crosses");
        Assert.True(left > 0f, "what does not settle on the way must leave the map");
        // The ground has no depth of its own (as in the game); the water's depth is the overflow's, its speed the uniform speed of
        // that depth on the ground's slope, and each size drops the share the settling law gives over the one-cell step.
        float u = Hydraulics.Speed(River.SpillDepth, Hydraulics.ReachSlope(ground, river.Receiver, river.Filled, SizeX), river.Grains.ManningN);
        int measured = 0;
        float byLaw = 0f;
        for (int i = 0; i < share.Length; i++)
        {
            if (float.IsNaN(share[i]))
                continue;
            measured++;
            float law = (float)Principles.SedimentTransport.Settled(1, 0, 1, river.Grains.Length(i, u, River.SpillDepth));
            Assert.True(share[i] <= law + 1e-3f, $"class {i} settled {share[i]} of its load, more than the settling law's {law}");
            byLaw += law * (b.OnBed[i][ground] + b.Exit[i]);
        }
        Assert.True(measured > 0, "some size must reach the ground");
        // A coarser size settles at least as large a share over the same step (it falls faster, and is laid first where room is short).
        for (int i = 1; i < share.Length; i++)
            if (!float.IsNaN(share[i]) && !float.IsNaN(share[i - 1]))
                Assert.True(share[i] <= share[i - 1] + 1e-4f, $"class {i} settled {share[i]} of its load, more than the coarser class's {share[i - 1]}");
        // All that the law drops is laid, up to the room under the spill's flood surface.
        float room = (River.GroundBelowWater + Sediment.FloodStage(River.SpillDepth, river.P)) / new DepositLedger(river.P).Kappa;
        Assert.Equal(Math.Min(byLaw, room), onGround, 3);
        SedimentCheck laid = SedimentChecks.ConservationLaid(b), totals = SedimentChecks.MapTotalsLaid(b);
        Assert.True(laid.Ok, "conservation, deposited: " + Say(laid));
        Assert.True(totals.Ok, "conservation, map totals: " + Say(totals));
    }

    /// <summary>
    /// Coarse first in the jet (owner 2026-12-22, "Yes, it is no room"): where the still water's floor near the mouth already
    /// stands at its surface, the gravel aimed there finds no room, and the sand and fines are laid at no larger share than the
    /// gravel got, although the floor farther out has room for them.
    /// </summary>
    [Fact]
    public void AFullFloorAtTheMouthHoldsTheFinerSizesBackToo()
    {
        var river = new River(false, true, pondBesideChannel: true, barFull: true);
        LaidBooks b = river.Books;
        int pond = river.Cell(SizeX - Pond);
        float coarser = 1f;
        int due = 0;
        for (int i = 0; i < river.Grains.Count; i++)
        {
            if (b.Due[i][pond] <= 1e-4f)
                continue;
            due++;
            float share = (float)b.Laid[i][pond] / b.Due[i][pond];
            Assert.True(share <= coarser + 1e-3f, $"class {i}: the still water took {share} of what was due, more than the {coarser} of a coarser size");
            coarser = Math.Min(coarser, share);
        }
        Assert.True(due >= 2, "at least two sizes must reach the still water");
        Assert.True(coarser < 0.99f, "the full floor must refuse part of the load");
        SedimentCheck laid = SedimentChecks.ConservationLaid(b), totals = SedimentChecks.MapTotalsLaid(b);
        Assert.True(laid.Ok, "conservation, deposited: " + Say(laid));
        Assert.True(totals.Ok, "conservation, map totals: " + Say(totals));
    }

    /// <summary>
    /// Land is not a full floor (this session's reading of the owner's 2026-12-22 answer, which was about a sea floor built up
    /// to bar height): with dry ground across one whole section of the jet, the load aimed there is not refused by any floor,
    /// so the finer sizes are not held back for it: the still water takes more sand and fines than it does with a built-up
    /// floor of the still water in the same place. The two rivers differ only in whether that ground is still water; both
    /// meet open water (the coast's).
    /// </summary>
    [Fact]
    public void LandInTheJetsPathDoesNotHoldTheFinerSizesBack()
    {
        River land = new River(false, true, pondBesideChannel: true, landAtTheMouth: true),
            bar = new River(false, true, pondBesideChannel: true, barBeyondTheMouth: true);
        float finerBehindLand = 0f, finerBehindBar = 0f;
        for (int i = 1; i < land.Grains.Count; i++)
        {
            for (int x = SizeX - Pond; x < SizeX; x++)
            {
                finerBehindLand += land.Books.OnBed[i][land.Cell(x)];
                finerBehindBar += bar.Books.OnBed[i][bar.Cell(x)];
            }
        }
        // What coarse first holds back at a mouth in open water goes on into the sea: behind the built-up floor the finer sizes
        // lose part of their load that way, behind land none.
        float heldBehindLand = 0f, heldBehindBar = 0f;
        for (int i = 1; i < land.Grains.Count; i++)
        {
            heldBehindLand += land.Books.Sea[i];
            heldBehindBar += bar.Books.Sea[i];
        }
        Assert.True(heldBehindBar > 1e-3f, $"a full floor of the still water must hold part of the finer sizes back: {heldBehindBar}");
        Assert.True(heldBehindLand < 1e-5f, $"land in the jet's path must hold none of the finer sizes back: {heldBehindLand}");
        Assert.True(finerBehindLand > finerBehindBar, $"sand and fines laid: {finerBehindLand} behind land, {finerBehindBar} behind a full floor");
        SedimentCheck totals = SedimentChecks.MapTotalsLaid(land.Books);
        Assert.True(totals.Ok, "conservation, map totals: " + Say(totals));
    }

    /// <summary>
    /// Open water is the water the world's coast makes, not any still water at the map's edge (owner 2026-12-22): the same
    /// still water beside the channel, touching the map's edge, sends its leftover off as washload and into the sea when the
    /// coast makes it, and when no coast does it is enclosed water, which keeps its leftover (the fixture's pond has room and no
    /// outlet, so nothing leaves it).
    /// </summary>
    [Fact]
    public void StillWaterAtTheMapsEdgeIsOpenOnlyWhereTheCoastMakesIt()
    {
        River coast = new River(false, true, pondBesideChannel: true), pond = new River(false, true, pondBesideChannel: true, noCoast: true);
        float Sum(float[] a) { float s = 0f; foreach (float v in a) s += v; return s; }
        Assert.True(Sum(coast.Books.Washload) + Sum(coast.Books.Sea) > 0f, "the coast's water must take the leftover");
        Assert.Equal(0f, Sum(pond.Books.Washload) + Sum(pond.Books.Sea));
        float taken = 0f, coastTaken = 0f;
        for (int i = 0; i < pond.Grains.Count; i++)
            for (int x = SizeX - Pond; x < SizeX; x++)
            {
                taken += pond.Books.OnBed[i][pond.Cell(x)];
                coastTaken += coast.Books.OnBed[i][coast.Cell(x)];
            }
        Assert.True(taken > coastTaken, $"enclosed water keeps more of the load: {taken} against {coastTaken}");
        SedimentCheck totals = SedimentChecks.MapTotalsLaid(pond.Books), laid = SedimentChecks.ConservationLaid(pond.Books);
        Assert.True(totals.Ok, "conservation, map totals: " + Say(totals));
        Assert.True(laid.Ok, "conservation, deposited: " + Say(laid));
    }

    /// <summary>
    /// Enclosed still water at the map's edge that is full sends its excess off the map where its own water leaves it (the
    /// pond's water runs to the edge cell and ends there), booked as leaving by the map's edge, not as sea or washload.
    /// </summary>
    [Fact]
    public void FullEnclosedWaterAtTheMapsEdgeSendsItsExcessOffTheMap()
    {
        var river = new River(false, true, pondBesideChannel: true, noCoast: true, pondFullToTheEdge: true);
        LaidBooks b = river.Books;
        float Sum(float[] a) { float s = 0f; foreach (float v in a) s += v; return s; }
        Assert.True(Sum(b.Exit) > 0f, "a full pond's excess must leave by the map's edge");
        Assert.Equal(0f, Sum(b.Washload) + Sum(b.Sea) + Sum(b.Lake));
        SedimentCheck totals = SedimentChecks.MapTotalsLaid(b), laid = SedimentChecks.ConservationLaid(b);
        Assert.True(totals.Ok, "conservation, map totals: " + Say(totals));
        Assert.True(laid.Ok, "conservation, deposited: " + Say(laid));
    }

    /// <summary>Keeping the books is measurement only: the bed the spread lays is the same with and without them.</summary>
    [Fact]
    public void KeepingTheBooksChangesNothingLaid()
    {
        River with = new River(true, true), without = new River(true, true, keepBooks: false);
        for (int i = 0; i < with.Alluvium.Length; i++)
        {
            Assert.Equal(without.Alluvium[i], with.Alluvium[i]);
            Assert.Equal(without.Grain[i], with.Grain[i]);
        }
    }

    [Fact]
    public void SedimentAppearingInACellFailsConservation()
    {
        var river = new River(false, true);
        int c = river.CarryingCell();
        river.Grains.Deposit[0][c] += 1f; // a unit of gravel nobody supplied
        SedimentCheck settled = SedimentChecks.ConservationSettled(river.Grains);
        Assert.Equal(1, settled.Breaks);
        Assert.Equal(c, settled.WorstCell);
        Assert.Equal(0, settled.WorstClass);
        Assert.Equal(1f, settled.Worst, 3);
    }

    [Fact]
    public void ALoadThatIsNoNumberNeverPassesAsBalanced()
    {
        var river = new River(false, true);
        int c = river.CarryingCell();
        river.Grains.Deposit[0][c] = float.NaN;
        SedimentCheck settled = SedimentChecks.ConservationSettled(river.Grains);
        Assert.True(settled.Breaks > 0);
        Assert.Equal(c, settled.WorstCell);
    }

    /// <summary>
    /// The one-way ladder: a coarser class may lose mass to a finer one in a cell (grains wear down), a finer class never turns into
    /// a coarser one. Half the gravel a cell hands on is booked as fines (passes), then half the fines as gravel (fails).
    /// </summary>
    [Fact]
    public void MassMayMoveDownTheSizeLadderAndNeverUp()
    {
        var worn = new River(false, true);
        int c = worn.CarryingCell();
        float gravel = 0.5f * worn.Grains.Onward[0][c];
        worn.Grains.Onward[0][c] -= gravel;
        worn.Grains.Onward[worn.Fines][c] += gravel;
        SedimentCheck down = SedimentChecks.ConservationSettled(worn.Grains);
        Assert.True(down.Ok, "gravel worn to fines keeps the ladder: " + Say(down));

        var grown = new River(false, true);
        float fines = 0.5f * grown.Grains.Onward[grown.Fines][c];
        grown.Grains.Onward[grown.Fines][c] -= fines;
        grown.Grains.Onward[0][c] += fines;
        SedimentCheck up = SedimentChecks.ConservationSettled(grown.Grains);
        Assert.Equal(1, up.Breaks);
        Assert.Equal(c, up.WorstCell);
        Assert.Equal(0, up.WorstClass);
    }

    /// <summary>
    /// What arrived is read as the load there less what the cell added. Where the cell adds a great deal the difference is only as exact
    /// as the great number: that rounding is no loss, anything beyond it is.
    /// </summary>
    [Fact]
    public void RoundingOfAGreatLoadIsNoLossButARealLossBesideItIs()
    {
        var river = new River(false, true);
        int c = river.CarryingCell(), next = river.Receiver[c];
        const float Great = 30000f;
        float arrived = river.Grains.DropLoad[1][next] - river.Grains.Added[1][next];
        river.Grains.Added[1][next] = Great;
        river.Grains.DropLoad[1][next] = arrived + Great + 0.002f; // the next number up single precision can write
        Assert.Equal(0, SedimentChecks.HandedOn(river.Grains).Breaks);
        river.Grains.DropLoad[1][next] = arrived + Great - 0.02f;
        SedimentCheck lost = SedimentChecks.HandedOn(river.Grains);
        Assert.Equal(1, lost.Breaks);
        Assert.Equal(next, lost.WorstCell);
    }

    [Fact]
    public void LoadLostBetweenTwoCellsFailsConservation()
    {
        var river = new River(false, true);
        int c = river.CarryingCell(), next = river.Receiver[c];
        float lost = 0.5f * river.Grains.Onward[1][c];
        river.Grains.DropLoad[1][next] -= lost; // half the sand handed on never arrives
        SedimentCheck handed = SedimentChecks.HandedOn(river.Grains);
        Assert.Equal(1, handed.Breaks);
        Assert.Equal(next, handed.WorstCell);
        Assert.Equal(1, handed.WorstClass);
        Assert.Equal(lost, handed.ByClass[1], 3);
    }

    [Fact]
    public void SedimentAppearingOnTheGroundFailsTheLaidBooks()
    {
        var river = new River(true, true);
        LaidBooks b = river.Books;
        int c = river.Cell(SizeX / 2);
        b.Laid[0][c] += 1f;
        b.OnBed[0][c] += 1f;
        SedimentCheck laid = SedimentChecks.ConservationLaid(b), totals = SedimentChecks.MapTotalsLaid(b);
        Assert.Equal(1, laid.Breaks);
        Assert.Equal(c, laid.WorstCell);
        Assert.False(totals.Ok, "a unit of gravel on the ground that nobody dropped must show in the map's totals");
        Assert.Equal(1f, totals.ByClass[0], 2);
    }

    [Fact]
    public void AClassSettlingWhereTheFlowCarriesItFails()
    {
        var river = new River(false, true);
        GrainLoads g = river.Grains;
        int c = river.CarryingCell(), fines = river.Fines;
        float extra = 0.5f * g.Onward[fines][c];
        g.Deposit[fines][c] += extra; // fines the flow was carrying on are booked as settled
        g.Onward[fines][c] -= extra;
        Assert.True(SedimentChecks.ConservationSettled(g).Ok, "the change keeps the books: only where the fines settle is wrong");
        SedimentCheck settles = SedimentChecks.SettlesWhereFlowAllows(g);
        Assert.Equal(1, settles.Breaks);
        Assert.Equal(c, settles.WorstCell);
        Assert.Equal(fines, settles.WorstClass);
        Assert.Equal(extra, settles.ByClass[fines], 3);
    }

    [Fact]
    public void GroundTakingMoreThanTheFlowDropsFails()
    {
        var river = new River(false, true);
        LaidBooks b = river.Books;
        int c = river.CarryingCell(), fines = river.Fines;
        Assert.Equal(LaidBooks.Running, b.Kind[c]);
        b.Laid[fines][c] += 1f;
        SedimentCheck lays = SedimentChecks.LaysWhereFlowAllows(river.Grains, b);
        Assert.Equal(1, lays.Breaks);
        Assert.Equal(c, lays.WorstCell);
        Assert.Equal(fines, lays.WorstClass);
    }

    [Fact]
    public void ASeepLayingAnythingFails()
    {
        var river = new River(false, true);
        LaidBooks b = river.Books;
        int c = river.CarryingCell();
        b.Kind[c] = LaidBooks.Seep;
        for (int i = 0; i < river.Grains.Count; i++)
            b.Laid[i][c] = 0f;
        Assert.DoesNotContain(c, BreakCells(river, b));
        b.Laid[1][c] = 0.5f;
        Assert.Contains(c, BreakCells(river, b));
    }

    private static List<int> BreakCells(River river, LaidBooks b)
    {
        SedimentCheck lays = SedimentChecks.LaysWhereFlowAllows(river.Grains, b);
        return lays.Breaks > 0 ? new List<int> { lays.WorstCell } : new List<int>();
    }

    /// <summary>
    /// Selective deposition: a cell that keeps its fines and sends its gravel on makes the load coarser downstream, which no flow
    /// does. The settled books are changed that way (the books still close), then the laid books.
    /// </summary>
    [Fact]
    public void TheLoadCarriedOnCoarseningFails()
    {
        var river = new River(false, true);
        GrainLoads g = river.Grains;
        int c = river.CarryingCell(), fines = river.Fines;
        float kept = 0.9f * g.Onward[fines][c];
        g.Onward[fines][c] -= kept;
        g.Deposit[fines][c] += kept;
        float sent = g.Deposit[0][c];
        g.Deposit[0][c] = 0f;
        g.Onward[0][c] += sent;
        Assert.True(SedimentChecks.ConservationSettled(g).Ok, "the change keeps the books");
        SedimentCheck walk = SedimentChecks.LoadCarriedOn(g);
        Assert.Equal(1, walk.Breaks);
        Assert.Equal(c, walk.WorstCell);

        var laid = new River(false, true);
        Assert.True(SedimentChecks.LoadCarriedOn(laid.Grains, laid.Books).Ok);
        // The ground refuses a unit of gravel the walk dropped: it travels on in water that was carrying finer load.
        laid.Books.Out[0][c] += 1f;
        SedimentCheck after = SedimentChecks.LoadCarriedOn(laid.Grains, laid.Books);
        Assert.True(after.Breaks >= 1 && after.WorstCell == c, "gravel sent on beyond its share must fail: " + Say(after));
    }

    /// <summary>The old check's case that was no fault (issue 379): a slow reach lays fines, a faster reach below it lays only coarser
    /// sediment. The deposits coarsen downstream; every law holds.</summary>
    [Fact]
    public void AFinerDepositUpstreamOfACoarserOneBreaksNoLaw()
    {
        var river = new River(false, false, poolThenRiffle: true);
        GrainLoads g = river.Grains;
        // Find two cells in order where the walk's own deposit is coarser at the lower one.
        float Mean(int c)
        {
            float sum = 0f, mass = 0f;
            for (int i = 0; i < g.Count; i++)
            {
                sum += g.Deposit[i][c] * river.P.grains[i].index;
                mass += g.Deposit[i][c];
            }
            return mass > 0f ? sum / mass : float.NaN;
        }
        // The last deposit of the flat reach against the first deposit below the steep one.
        float pool = float.NaN, below = float.NaN;
        for (int x = 10; x < 20; x++)
            pool = float.IsNaN(Mean(river.Cell(x))) ? pool : Mean(river.Cell(x));
        for (int x = SizeX - 1; x >= 27; x--)
            below = float.IsNaN(Mean(river.Cell(x))) ? below : Mean(river.Cell(x));
        Assert.True(below > pool + 0.15f,
            $"the fixture must lay a clearly coarser deposit below the steep reach than in the flat one above it (the old limit was 0.15): {pool} then {below}; means source to mouth: " + string.Join(" ", System.Linq.Enumerable.Select(river.Cells, c => Mean(c).ToString("0.00"))));
        SedimentCheck fines = SedimentChecks.LoadCarriedOn(g), settles = SedimentChecks.SettlesWhereFlowAllows(g), conserved = SedimentChecks.ConservationSettled(g);
        Assert.True(fines.Ok, "load carried on: " + Say(fines));
        Assert.True(settles.Ok, "settles where the flow allows: " + Say(settles));
        Assert.True(conserved.Ok, "conservation: " + Say(conserved));
    }
}
