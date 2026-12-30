using System;
using System.Collections.Generic;
using LivingLandscapes.Geology;
using UnityEngine;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// Steps S3a-S3c of the hydrology unification (#186): sediment carried as separate loads per grain class (gravel, sand, fines).
/// Guards: a one-class table is a lumped load; every class conserves mass (supplied = deposited + left at the end); the capacity
/// is shared among the classes the water can move and never exceeded; coarse settles before fine; joins add and splits share the
/// loads; the jet's washload is booked, not lost; the mouth jet thins monotonically along its axis and books every class to its supply.
/// </summary>
public class GrainLoadsTests
{
    private const int SizeX = 24, SizeZ = 11, Row = 5;

    private sealed class Channel
    {
        public readonly List<int> Cells = new List<int>();
        public readonly int[] Receiver = new int[SizeX * SizeZ];
        public readonly float[] Discharge = new float[SizeX * SizeZ];
        public readonly float[] Filled = new float[SizeX * SizeZ];
        public readonly float[] Inflow = new float[SizeX * SizeZ];
        public readonly float[] Width = new float[SizeX * SizeZ];
        public readonly float[] Speed = new float[SizeX * SizeZ];
        public readonly float[] Depth = new float[SizeX * SizeZ];
        public readonly bool[] BaseLevel = new bool[SizeX * SizeZ];

        public Channel(bool endsInBaseLevel, float speed = 1.2f, float depth = 1f)
        {
            for (int i = 0; i < Receiver.Length; i++)
            {
                Receiver[i] = -1;
                Width[i] = 2f;
                Speed[i] = speed;
                Depth[i] = depth;
            }
            for (int z = 0; z < SizeZ; z++)
            {
                for (int x = 0; x < SizeX; x++)
                    Filled[z * SizeX + x] = 6f * (float)Math.Exp(-x / 5.0);
            }
            for (int x = 0; x < SizeX; x++)
            {
                int c = Row * SizeX + x;
                Cells.Add(c);
                Discharge[c] = 10f;
                Receiver[c] = x < SizeX - 1 ? c + 1 : -1;
            }
            Inflow[Row * SizeX] = 10f;
            BaseLevel[Row * SizeX + SizeX - 1] = endsInBaseLevel;
        }

        public GrainLoads Grains(SedimentSettings p) => new GrainLoads(p, Speed, Depth);

        public void Deposits(SedimentSettings p, GrainLoads grains, out float[] deposit, out float[] grain, out float total, out float atBase, out float eroded,
            out float exits) =>
            Sediment.Deposits(Cells, Receiver, Discharge, 1f, Filled, Inflow, null, BaseLevel, SizeX, p, out deposit, out grain, out total, out atBase, out eroded,
                out exits, grains: grains, gradedSlope: RiverSlopes.InBalance(Receiver, Filled, Inflow, BaseLevel, SizeX),
                gouged: RiverSlopes.CutBanks(Cells, Receiver, Filled, Discharge, BaseLevel, SizeX));
    }

    private static SedimentSettings Classes() => new SedimentSettings();

    private static float Sum(float[] values)
    {
        float s = 0f;
        foreach (float v in values)
            s += v;
        return s;
    }

    /// <summary>
    /// Load with no room upstream arrives at a cell and takes capacity from the sizes the walk sent on: of all the load in the water a
    /// finer size never settles at a larger share than a coarser one did (coarse first), whatever was carried in.
    /// </summary>
    [Theory]
    [InlineData(50f, 0f, 200f)]
    [InlineData(0f, 100f, 400f)]
    [InlineData(20f, 5f, 1000f)]
    public void LoadCarriedIn_SettlesCoarseFirst(float gravel, float sand, float fines)
    {
        SedimentSettings p = Classes();
        var river = new Channel(endsInBaseLevel: false);
        GrainLoads grains = river.Grains(p);
        river.Deposits(p, grains, out _, out _, out _, out _, out _, out _);
        float[] carried = { gravel, sand, fines }, settles = new float[3];
        int settled = 0;
        foreach (int c in river.Cells)
        {
            Assert.True(grains.DropAgain(c, carried, settles));
            float least = 1f;
            for (int k = 0; k < 3; k++)
            {
                float load = grains.DropLoad[k][c] + carried[k];
                float share = load > 0f ? (grains.Deposit[k][c] + settles[k]) / load : least;
                Assert.InRange(settles[k], 0f, carried[k]);
                if (settles[k] > 0f)
                {
                    settled++;
                    Assert.True(share <= least * 1.0001f, $"cell {c}, size {k}: {share} against {least}");
                }
                least = Mathf.Min(least, share);
            }
        }
        Assert.True(settled > 0);
    }

    /// <summary>Mean cell position along the channel of a class's deposit.</summary>
    private static float MeanPosition(float[] deposit)
    {
        float mass = 0f, moment = 0f;
        for (int x = 0; x < SizeX; x++)
        {
            float d = deposit[Row * SizeX + x];
            mass += d;
            moment += d * x;
        }
        return mass > 0f ? moment / mass : float.NaN;
    }

    /// <summary>A grain table of one class is a lumped load: it is always competent and the books close.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AOneClassTableConservesMassAndIsAlwaysCompetent(bool baseLevel)
    {
        var channel = new Channel(baseLevel);
        var one = new SedimentSettings
        {
            grains = new List<GrainClass> { new GrainClass { name = "mixed", index = 0.5f, diameter = 0.5f, criticalSpeed = 0f } },
        };
        GrainLoads grains = channel.Grains(one);
        Assert.Equal(1f, grains.Competence(0, 0f));
        channel.Deposits(one, grains, out float[] deposit, out float[] grain, out float total, out _, out float eroded, out float exits);
        Assert.True(total > 0f);
        Assert.Equal(Sum(deposit), total, 3);
        Assert.Equal(eroded, total + exits, 2);
        Assert.Equal(grains.Supplied[0], grains.Deposited[0] + grains.Exits[0], 2);
        for (int x = 0; x < SizeX; x++)
        {
            float g = grain[Row * SizeX + x];
            if (deposit[Row * SizeX + x] > 0f)
                Assert.Equal(0.5f, g, 4); // the only class: its grain index is every deposit's grain
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryClassConservesMass(bool baseLevel)
    {
        var channel = new Channel(baseLevel);
        var p = Classes();
        GrainLoads grains = channel.Grains(p);
        channel.Deposits(p, grains, out float[] deposit, out _, out float total, out _, out float eroded, out float exits);
        Assert.True(eroded > 0f && total > 0f);
        Assert.Equal(Sum(deposit), total, 3);
        Assert.Equal(eroded, total + exits, 2);
        float supplied = 0f;
        for (int k = 0; k < grains.Count; k++)
        {
            Assert.Equal(grains.Supplied[k], grains.Deposited[k] + grains.Exits[k], 2);
            Assert.Equal(grains.Deposited[k], Sum(grains.Deposit[k]), 3);
            supplied += grains.Supplied[k];
        }
        Assert.Equal(eroded, supplied, 2);
    }

    /// <summary>
    /// #186 grain order 4 (measurement only): the walk's record of local pick-up and load carried in adds up. Along a single
    /// channel the first cell carries nothing in, what each cell carries on is what it picked up plus what came in minus what it
    /// dropped, the pick-up sums to the eroded total, and every cell below the first has one donor.
    /// </summary>
    [Fact]
    public void TheWalkRecordsPickUpAndLoadCarriedIn()
    {
        var channel = new Channel(false);
        var p = Classes();
        GrainLoads grains = channel.Grains(p);
        channel.Deposits(p, grains, out float[] deposit, out _, out _, out _, out float eroded, out _);
        Assert.Equal(0f, grains.CarriedIn[channel.Cells[0]]);
        Assert.Equal(eroded, Sum(grains.PickedUp), 2);
        for (int x = 0; x < channel.Cells.Count; x++)
        {
            int c = channel.Cells[x];
            Assert.True(grains.Walked[c]);
            if (channel.Receiver[c] >= 0)
                Assert.True(grains.Slope[c] > 0f, $"cell {x}: slope {grains.Slope[c]}");
            Assert.Equal(x == 0 ? 0 : 1, grains.Donors[c]);
            if (x + 1 < channel.Cells.Count)
                Assert.Equal(grains.PickedUp[c] + grains.CarriedIn[c] - deposit[c], grains.CarriedIn[channel.Cells[x + 1]], 3);
        }
    }

    [Fact]
    public void CoarseSettlesBeforeFine()
    {
        var channel = new Channel(false);
        var p = Classes();
        GrainLoads grains = channel.Grains(p);
        channel.Deposits(p, grains, out _, out _, out _, out _, out _, out _);
        float gravel = MeanPosition(grains.Deposit[0]), sand = MeanPosition(grains.Deposit[1]), fines = MeanPosition(grains.Deposit[2]);
        Assert.False(float.IsNaN(gravel) || float.IsNaN(sand) || float.IsNaN(fines));
        Assert.True(gravel < sand, $"gravel {gravel} settles upstream of sand {sand}");
        Assert.True(sand < fines, $"sand {sand} settles upstream of fines {fines}");
    }

    [Fact]
    public void SettlingLengthsOrderByFallSpeedAndMatchTheLaw()
    {
        var p = Classes();
        var grains = new GrainLoads(p, new float[1], new float[1]);
        Assert.True(grains.Length(0, 1f, 1f) < grains.Length(1, 1f, 1f));
        Assert.True(grains.Length(1, 1f, 1f) < grains.Length(2, 1f, 1f));
        // The law's numbers at u = d = 1 (within 0.5%): gravel 1.71, sand 14.07, fines 1275 cells.
        Assert.True(Math.Abs(grains.Length(0, 1f, 1f) - 1.71f) / 1.71f < 0.005f, $"gravel {grains.Length(0, 1f, 1f)}");
        Assert.True(Math.Abs(grains.Length(1, 1f, 1f) - 14.07f) / 14.07f < 0.005f, $"sand {grains.Length(1, 1f, 1f)}");
        Assert.True(Math.Abs(grains.Length(2, 1f, 1f) - 1275f) / 1275f < 0.005f, $"fines {grains.Length(2, 1f, 1f)}");
        // Sand at u d = 1 settles 1 - exp(-1 / 14.07) of its excess over one cell (the law's number).
        Assert.Equal(1f - Mathf.Exp(-1f / 14.07f), grains.Settled(1, 1f, 1f, 1f), 3);
        // Faster and deeper water carries a grain farther before it settles.
        Assert.True(grains.Length(1, 2f, 1f) > grains.Length(1, 1f, 1f));
        Assert.True(grains.Length(1, 1f, 2f) > grains.Length(1, 1f, 1f));
        // The length is clamped below, so a dry cell cannot give zero; a torrential cell gives a finite, large length.
        Assert.Equal(p.ellMin, grains.Length(0, 0f, 0f), 3);
        Assert.True(grains.Length(2, 100f, 100f) > grains.Length(2, 1f, 1f));
        Assert.False(float.IsInfinity(grains.Length(2, 100f, 100f)));
    }

    /// <summary>
    /// The still-water floors are named settings (<see cref="SedimentSettings.uMin"/> m/s and <see cref="SedimentSettings.dMin"/> m,
    /// #186), not literals buried in the two expressions that read a speed or a depth. With the shipped grain table neither floor can
    /// move a number (every class has a critical speed above uMin, and ellMin already clamps a length of 0), so the test first pins
    /// the defaults and shows the numbers are still the ones the inline literals gave, then lifts the clamp and the critical speeds to
    /// show the floors themselves are what keeps standing water usable: a settling length above 0 (which <c>Settled</c> divides by)
    /// and a competence that is a finite number rather than a 0-by-0 NaN for a class that starts moving at no speed at all.
    /// </summary>
    [Fact]
    public void TheStillWaterFloorsKeepStandingWaterUsable()
    {
        var p = Classes();
        Assert.Equal(0.05f, p.uMin, 6); // m/s - the literal Mathf.Max(u, 0.05f) used to be
        Assert.Equal(0.05f, p.dMin, 6); // m   - the literal Mathf.Max(d, 0.05f) used to be
        var grains = new GrainLoads(p, new float[1], new float[1]);

        // Standing water is the same water as water exactly at the floors, for every class.
        for (int k = 0; k < grains.Count; k++)
            Assert.Equal(grains.Length(k, 0f, 0f), grains.Length(k, p.uMin, p.dMin), 6);

        // The floor, not the ellMin clamp, is what keeps the length usable: lift the clamp and standing water still has a length,
        // the product of the two floors, above 0 and finite, and the share settling over a cell is a number, not NaN.
        p.ellMin = 0f;
        for (int k = 0; k < grains.Count; k++)
        {
            float still = grains.Length(k, 0f, 0f);
            Assert.False(float.IsNaN(still) || float.IsInfinity(still), $"class {k}: settling length in standing water is {still}");
            Assert.True(still > 0f, $"class {k}: settling length in standing water is {still}, not above 0");
            Assert.Equal(p.settlingCompression * (float)Principles.SedimentTransport.SettlingLength(p.uMin, p.dMin, p.grains[k].FallSpeed), still, 6);
            float settled = grains.Settled(k, 0f, 0f, 1f);
            Assert.False(float.IsNaN(settled) || float.IsInfinity(settled), $"class {k}: share settling in standing water is {settled}");
            Assert.Equal(1f - Mathf.Exp(-1f / still), settled, 6);
        }

        // Competence reads the floor too, where the class's speed of first movement is the width of the logistic: without the floor a
        // class that starts moving at no speed at all would divide 0 by 0 in standing water and give NaN. With it the logistic is
        // defined everywhere - half competent in standing water (the logistic sits at its centre, u = uc = 0), not NaN.
        var soft = Classes();
        soft.grains = new List<GrainClass>
        {
            new GrainClass { name = "dust", index = 0.1f, diameter = 0.03f, criticalSpeed = 0f },
            new GrainClass { name = "sand", index = 0.42f, diameter = 0.5f, criticalSpeed = 0.4f },
        };
        var dust = new GrainLoads(soft, new float[1], new float[1]);
        float dustStill = dust.Competence(0, 0f);
        Assert.False(float.IsNaN(dustStill), "a class with criticalSpeed 0 must not divide 0 by 0 in the competence logistic");
        Assert.Equal(0.5f, dustStill, 6);
        // The floor bounds the logistic's width, not its centre: the centre stays at u = uc = 0, so one floor-speed above it the
        // class is already almost fully competent - 1 / (1 + exp(-sharpness)) - and the number is finite, which is what the floor is for.
        Assert.Equal(1f / (1f + Mathf.Exp(-soft.competenceSharpness)), dust.Competence(0, soft.uMin), 6);

        // And with the shipped table no floor bites, so the competence of gravel in standing water is still exactly what the
        // logistic gives with the class's own critical speed: 1 / (1 + exp(competenceSharpness)).
        var q = Classes();
        float uc = q.grains[0].criticalSpeed;
        Assert.True(uc > q.uMin, "every class must stay above the speed floor, or the floor would move the shipped numbers");
        var table = new GrainLoads(q, new float[1], new float[1]);
        Assert.Equal(1f / (1f + Mathf.Exp(-q.competenceSharpness * (0f - uc) / uc)), table.Competence(0, 0f), 6);
    }

    [Fact]
    public void SlowWaterCannotCarryGravelButCarriesFines()
    {
        var p = Classes();
        var grains = new GrainLoads(p, new float[1], new float[1]);
        var load = new[] { 1f, 1f, 1f };
        var excess = new float[3];
        grains.Excess(load, 1.5f, 0.15f, excess);
        Assert.True(excess[0] > 0.95f, "gravel is almost all excess in slow water");
        Assert.True(excess[2] < excess[0]);
        grains.Excess(load, 1.5f, 3f, excess);
        float carried = 0f;
        for (int k = 0; k < 3; k++)
            carried += load[k] - excess[k];
        Assert.True(carried <= 1.5f + 1e-4f, "the shares never add to more than the capacity");
        Assert.True(carried > 1.4f, "fast water uses the whole capacity");
    }

    [Fact]
    public void GravelAloneInSlowWaterIsNotCarriedOnTheWholeCapacity()
    {
        var p = Classes();
        var grains = new GrainLoads(p, new float[1], new float[1]);
        var excess = new float[3];
        grains.Excess(new[] { 1f, 0f, 0f }, 1f, 0.1f, excess);
        Assert.True(excess[0] > 0.9f);
    }

    [Theory]
    [InlineData(0.1f)]
    [InlineData(0.15f)]
    [InlineData(0.3f)]
    [InlineData(0.42f)]
    [InlineData(0.6f)]
    [InlineData(0.9f)]
    public void SupplyMixKeepsTheMeanGrainAndAddsToOne(float index)
    {
        var p = Classes();
        var grains = new GrainLoads(p, new float[1], new float[1]);
        var shares = new float[3];
        grains.Mix(index, shares);
        Assert.Equal(1f, shares[0] + shares[1] + shares[2], 4);
        float mean = shares[0] * 0.8f + shares[1] * 0.42f + shares[2] * 0.15f;
        Assert.Equal(Mathf.Clamp(index, 0.15f, 0.8f), mean, 3);
    }

    [Fact]
    public void AnEntryCarriesOnlyWhatItsSpeedCanMove()
    {
        var p = Classes();
        var grains = new GrainLoads(p, new float[1], new float[1]);
        var fast = new float[3];
        var slow = new float[3];
        grains.EntryMix(0.6f, 3f, fast);
        grains.EntryMix(0.6f, 0.15f, slow);
        Assert.True(fast[0] > 0.1f, "a fast river brings gravel");
        Assert.True(slow[0] < 0.25f && slow[0] < fast[0] * 0.6f, "a slow river brings little gravel");
        Assert.True(slow[1] > fast[1], "a slow river brings a finer mix");
        Assert.Equal(1f, fast[0] + fast[1] + fast[2], 4);
        Assert.Equal(1f, slow[0] + slow[1] + slow[2], 4);
        // Nothing movable falls back to the finest class.
        var none = new float[3];
        new GrainLoads(Classes(), new float[1], new float[1]).EntryMix(0.8f, 0f, none);
        Assert.Equal(1f, none[0] + none[1] + none[2], 4);
    }

    [Fact]
    public void ASplitAndRejoinConservesEveryClass()
    {
        // Cells 0 -> 1 -> 3 and a second way 0 -> 2 -> 3 (40% of the water), then 3 leaves.
        const int n = 4;
        var cells = new List<int> { 0, 1, 2, 3 };
        var receiver = new[] { 1, 3, 3, -1 };
        var secondary = new[] { 2, -1, -1, -1 };
        var share = new[] { 0.4f, 0f, 0f, 0f };
        var discharge = new[] { 10f, 6f, 4f, 10f };
        var filled = new[] { 4f, 3f, 3f, 2f };
        var inflow = new[] { 10f, 0f, 0f, 0f };
        var p = Classes();
        var grains = new GrainLoads(p, new[] { 1.2f, 1.2f, 1.2f, 1.2f }, new[] { 1f, 1f, 1f, 1f });
        Sediment.Deposits(cells, receiver, discharge, 1f, filled, inflow, null, null, n, p, out float[] deposit, out _, out float total, out _, out float eroded,
            out float exits, secondary: secondary, secondaryShare: share, grains: grains, gradedSlope: RiverSlopes.InBalance(receiver, filled, inflow, null, n));
        Assert.Equal(eroded, total + exits, 3);
        for (int k = 0; k < 3; k++)
            Assert.Equal(grains.Supplied[k], grains.Deposited[k] + grains.Exits[k], 3);
        Assert.True(deposit[2] > 0f || deposit[1] > 0f);
    }

    /// <summary>
    /// The join/split fixture for the plan's S3 arithmetic test (HYDRO-UNIFICATION section 10 point 12, #186): two rivers join at
    /// cell 2, which then divides its water again (the main way to cell 3, a second way to cell 4 taking
    /// <paramref name="splitShare"/>). Cells 3 and 4 are base level on solid rock, so they drop exactly the load that arrives at them
    /// (Sediment.Grains.cs:262-266): their per-class deposits read the load on each way before anything else can settle. Each branch's
    /// load is known by construction: the only supply is <c>gouged</c> (rock = 1 erodes nothing, inflow = 0 brings nothing), shared
    /// over the classes by the supply's mix, and the mix follows from the reach's slope (grainSupply = slope / coarseSlope at rock 1,
    /// Sediment.Grains.cs:243, since Lerp(0.7, 1, 1) = 1). Cell 0 (slope (0.15 - 0) / 2 = 0.075 → index 0.6) brings 1.0 as gravel
    /// 0.4737 + sand 0.5263; cell 1 (slope 0.0452625 / 2.414 = 0.01875 → index 0.3) brings 0.5 as sand 0.2778 + fines 0.2222. The
    /// cells lie two to a row, so every link runs to a true neighbour (cell 1 to 2 diagonally, 1.414 cells long). The water
    /// above the base-level cells is fast and deep (discharge 100), so its capacity is more than the load on it and nothing settles
    /// on the way: the load at the probes is the load at the join.
    /// </summary>
    private static GrainLoads TwoRiversJoinAndSplit(float splitShare, bool steepBranch = true, bool gentleBranch = true)
    {
        var cells = new List<int> { 0, 1, 2, 3, 4 };
        var receiver = new[] { 2, 2, 3, -1, -1 };
        var secondary = new[] { -1, -1, 4, -1, -1 };
        var share = new[] { 0f, 0f, splitShare, 0f, 0f };
        var discharge = new[] { 100f, 100f, 100f, 0f, 0f };
        var filled = new[] { 0.15f, 0.0452625f, 0.8f, 0f, 0f };
        var inflow = new float[5];
        var rock = new[] { 1f, 1f, 1f, 1f, 1f };
        var gouged = new[] { steepBranch ? 1f : 0f, gentleBranch ? 0.5f : 0f, 0f, 0f, 0f };
        var baseLevel = new[] { false, false, false, true, true };
        var p = Classes();
        var grains = new GrainLoads(p, new[] { 1.2f, 1.2f, 1.2f, 1.2f, 1.2f }, new[] { 1f, 1f, 1f, 1f, 1f });
        Sediment.Deposits(cells, receiver, discharge, 1f, filled, inflow, rock, baseLevel, 2, p, out _, out _, out _, out _, out _, out _,
            gouged: gouged, secondary: secondary, secondaryShare: share, grains: grains, gradedSlope: RiverSlopes.InBalance(receiver, filled, inflow, baseLevel, 2));
        return grains;
    }

    /// <summary>What class <paramref name="k"/> laid on the two base-level probes: the whole load that reached them.</summary>
    private static float ArrivedLoad(GrainLoads grains, int k) => grains.Deposit[k][3] + grains.Deposit[k][4];

    /// <summary>
    /// C4 (#186): the per-class loads are extensive, so a confluence adds them. Downstream of the join, before anything settles,
    /// every class's load is the sum of the two rivers' loads: gravel comes only from the steep branch, fines only from the gentle
    /// one, and sand from both, so the join is checked class by class and not only in total.
    /// </summary>
    [Fact]
    public void AJoinSumsEveryClassDownstreamOfTheConfluence()
    {
        GrainLoads both = TwoRiversJoinAndSplit(0.3f);
        GrainLoads steep = TwoRiversJoinAndSplit(0.3f, gentleBranch: false);
        GrainLoads gentle = TwoRiversJoinAndSplit(0.3f, steepBranch: false);
        // The two rivers' own loads, per class: gouged supply x the supply's mix (the hat of Grains.Mix, Sediment.Grains.cs:56).
        var steepLoad = new[] { 1f * 0.4736842f, 1f * 0.5263158f, 0f };
        var gentleLoad = new[] { 0f, 0.5f * 0.5555556f, 0.5f * 0.4444444f };
        for (int k = 0; k < 3; k++)
        {
            AssertClose(steepLoad[k], ArrivedLoad(steep, k), $"the steep branch's own load, class {k}");
            AssertClose(gentleLoad[k], ArrivedLoad(gentle, k), $"the gentle branch's own load, class {k}");
            AssertClose(steepLoad[k] + gentleLoad[k], ArrivedLoad(both, k), $"the joined load below the confluence, class {k}");
            AssertClose(both.Supplied[k], both.Deposited[k] + both.Exits[k], $"class {k} mass closure at the join");
        }
        Assert.True(ArrivedLoad(both, 0) > 0f && ArrivedLoad(both, 1) > 0f && ArrivedLoad(both, 2) > 0f, "all three classes reach the join");
    }

    /// <summary>
    /// #186 grain order 4 (measurement only): at a confluence the walk's record names the junction. The join cell has two donors,
    /// each way below the split has one, the two source cells have none, and the load carried into the join is what the two
    /// rivers picked up and carried in minus what they dropped on the way.
    /// </summary>
    [Fact]
    public void TheWalkRecordsTwoDonorsAtAJunction()
    {
        GrainLoads grains = TwoRiversJoinAndSplit(0.3f);
        Assert.Equal(0, grains.Donors[0]);
        Assert.Equal(0, grains.Donors[1]);
        Assert.Equal(2, grains.Donors[2]);
        Assert.Equal(1, grains.Donors[3]);
        Assert.Equal(1, grains.Donors[4]);
        float Dropped(int c)
        {
            float d = 0f;
            for (int k = 0; k < grains.Count; k++)
                d += grains.Deposit[k][c];
            return d;
        }
        float arriving = grains.PickedUp[0] + grains.CarriedIn[0] - Dropped(0) + grains.PickedUp[1] + grains.CarriedIn[1] - Dropped(1);
        Assert.True(grains.PickedUp[0] > 0f && grains.PickedUp[1] > 0f, "both rivers pick up load");
        AssertClose(arriving, grains.CarriedIn[2], "the load carried into the junction is the two rivers' loads");
    }

    /// <summary>
    /// C4 (#186): where the water divides, the load divides with it by the same share (the routing's <c>secondaryShare</c>, the rule
    /// of #118): the second way takes exactly that share of every class, no more of the fines than of the gravel.
    /// </summary>
    [Theory]
    [InlineData(0.1f)]
    [InlineData(0.3f)]
    [InlineData(0.5f)]
    public void ASplitSendsExactlyTheSecondaryShareOfEveryClass(float share)
    {
        GrainLoads grains = TwoRiversJoinAndSplit(share);
        for (int k = 0; k < 3; k++)
        {
            float main = grains.Deposit[k][3], second = grains.Deposit[k][4], joined = main + second;
            Assert.True(joined > 0f, $"class {k} must reach the split");
            AssertClose(share * joined, second, $"the second way's share {share} of class {k}");
            AssertClose((1f - share) * joined, main, $"the main way's share {1f - share} of class {k}");
        }
    }

    [Fact]
    public void TheJetBooksItsWashloadAndLaysEachClassOnItsOwnGrain()
    {
        var channel = new Channel(true);
        var p = Classes();
        p.minThickness = 0f;
        GrainLoads grains = channel.Grains(p);
        channel.Deposits(p, grains, out float[] deposit, out float[] grain, out _, out _, out _, out _);
        // Water is slow below the middle of the profile: make sure the base-level cell deposits something.
        Assert.True(deposit[Row * SizeX + SizeX - 1] > 0f);
        var ledger = new DepositLedger();
        LayTotals totals = Sediment.Spread(channel.Cells, channel.Receiver, null, deposit, grain, channel.Width, channel.Filled, channel.Filled, SizeX, SizeZ, p,
            ledger, out float[] alluvium, out float[] grainSize, channel.Discharge, channel.BaseLevel, grains: grains);
        Assert.True(totals.Washload > 0f, "the fines settle beyond the jet's reach and leave");
        Assert.Equal(totals.Offered, totals.Laid + totals.Sea + totals.Lake + totals.Exit + totals.Unplaced + totals.Washload, 2);
        Assert.Equal(grains.Washload * ledger.Kappa, totals.Washload, 3);
        foreach (float g in grainSize)
            Assert.InRange(g, 0f, 0.8001f);
        Assert.True(Sum(alluvium) > 0f);
    }

    /// <summary>The fixture river: a straight channel on row 5 from x = 0 to the mouth, still cells as given, filled falling downstream.</summary>
    private sealed class JetFixtureData
    {
        public List<int> Cells = new List<int>();
        public int[] Receiver;
        public float[] Discharge, Filled, Inflow, Width, Speed, Depth;
        public bool[] BaseLevel;
    }

    private static JetFixtureData JetFixture(int mouth, bool[] still)
    {
        int n = SizeX * SizeZ;
        var f = new JetFixtureData();
        f.Receiver = new int[n];
        f.Discharge = new float[n];
        f.Filled = new float[n];
        f.Inflow = new float[n];
        f.Width = new float[n];
        f.Speed = new float[n];
        f.Depth = new float[n];
        f.BaseLevel = new bool[n];
        for (int i = 0; i < n; i++)
        {
            f.Receiver[i] = -1;
            f.Width[i] = 2f;
            f.Speed[i] = 1.2f;
            f.Depth[i] = 1f;
            f.Filled[i] = 6f * (float)Math.Exp(-(i % SizeX) / 5.0); // falls downstream, so the jet's ground lies below its level
            f.BaseLevel[i] = still[i];
        }
        for (int x = 0; x <= mouth; x++)
        {
            int c = Row * SizeX + x;
            f.Cells.Add(c);
            f.Discharge[c] = 10f;
            f.Receiver[c] = x < mouth ? c + 1 : -1;
        }
        f.Inflow[Row * SizeX] = 10f;
        return f;
    }

    /// <summary>
    /// The jet test the plan asks for (HYDRO-UNIFICATION section 10 point 14, #186): monotone decay along the axis plus mass
    /// closure, not equality with the old kernel. The fixture river ends inland (mouth at x = 19) so the jet's axis lies on the
    /// map: row 5, x = 19..23, straight downstream (the momentum at the mouth of a straight channel is exactly +x). The mouth sits
    /// where the profile 6 e^(-x/5) has gone gentle (slope under ~0.055 = the coarseSlope 0.15 threshold times the mix factor):
    /// the reach above it erodes a supply fine enough (grain index under the sand class's 0.42, Sediment.Grains.cs:243) to carry
    /// fines at all. Two checks:
    /// (1) walking away from the mouth, each class's deposit per cell never grows; (2) fed only one class's load, the jet lays
    /// that class on the map, and what it lays adds back to the supply Deposits booked. The mouth's still region here is a
    /// closed lake inside the map (x = 19..22, rows 1..9), so nothing leaves as washload: the part still suspended at the end of the march, and
    /// any unlaid share, spreads over that region instead. Changed expectation (order 3, #186): before the march, this test
    /// asserted washload > 0 exactly for the classes whose reach exceeded jetMaxReach (fines left, gravel and sand did not);
    /// now washload = 0 for every class because the region is closed. TheJetBooksItsWashloadAndLaysEachClassOnItsOwnGrain
    /// still covers a jet that leaves washload.
    /// </summary>
    [Fact]
    public void TheJetDecaysAlongItsAxisAndBooksEveryClassToItsSupply()
    {
        const int Mouth = 19;
        int n = SizeX * SizeZ;
        var still = new bool[n];
        for (int z = 1; z < SizeZ - 1; z++)
            for (int x = Mouth; x < SizeX - 1; x++) still[z * SizeX + x] = true;
        var f = JetFixture(Mouth, still);
        var cells = f.Cells;
        var receiver = f.Receiver;
        var discharge = f.Discharge;
        var filled = f.Filled;
        var inflow = f.Inflow;
        var width = f.Width;
        var speed = f.Speed;
        var depth = f.Depth;
        var baseLevel = f.BaseLevel;
        float[] ground = LakeBed(f);

        var p = Classes();
        p.minThickness = 0f;
        p.accommodation = false; // nor the room under the flood surface
        GrainLoads grains = new GrainLoads(p, speed, depth);
        Sediment.Deposits(cells, receiver, discharge, 1f, filled, inflow, null, baseLevel, SizeX, p,
            out float[] deposit, out float[] grain, out _, out _, out _, out _, grains: grains, gradedSlope: RiverSlopes.InBalance(receiver, filled, inflow, baseLevel, SizeX),
            gouged: RiverSlopes.CutBanks(cells, receiver, filled, discharge, baseLevel, SizeX));
        Assert.True(deposit[Row * SizeX + Mouth] > 0f, "the base-level mouth deposits the load the jet carries");

        // All three classes at once: the ledger closes on itself and the axis only thins away from the mouth.
        var combinedLedger = new DepositLedger();
        LayTotals combined = Sediment.Spread(cells, receiver, null, deposit, grain, width, filled, ground, SizeX, SizeZ, p,
            combinedLedger, out float[] alluviumAll, out _, discharge, baseLevel, grains: grains);
        Assert.Equal(0f, combined.Unplaced, 2);
        Assert.Equal(combined.Offered, combined.Laid + combined.Sea + combined.Lake + combined.Exit + combined.Unplaced + combined.Washload, 2);
        AssertThinsAlongAxis(alluviumAll, Mouth, "all classes together");

        // One class at a time: the same jet fed only that class's load. Then the volume laid on the map plus the washload that
        // leaves past the reach is exactly the supply Deposits booked for the class (within 1e-4).
        for (int k = 0; k < grains.Count; k++)
        {
            var only = new GrainLoads(p, speed, depth) { Deposit = new float[grains.Count][] };
            for (int j = 0; j < grains.Count; j++)
                only.Deposit[j] = j == k ? grains.Deposit[j] : new float[n];
            var classDeposit = (float[])grains.Deposit[k].Clone();
            var classGrain = new float[n];
            for (int i = 0; i < n; i++)
                classGrain[i] = p.grains[k].index;
            var ledger = new DepositLedger();
            LayTotals t = Sediment.Spread(cells, receiver, null, classDeposit, classGrain, width, filled, ground, SizeX, SizeZ, p,
                ledger, out float[] alluvium, out _, discharge, baseLevel, grains: only);
            string cls = p.grains[k].name;
            Assert.Equal(0f, t.Unplaced, 4);
            Assert.Equal(0f, t.Trace + t.Sea + t.Lake + t.Exit, 4);
            // The jet was offered exactly the class's supply, and laid it on the map or let it leave: map + washload = supply,
            // within 1e-4 (the plan's closure tolerance).
            AssertClose(grains.Supplied[k], t.Offered / ledger.Kappa, $"{cls}: offered vs supplied");
            AssertClose(grains.Supplied[k], (t.Laid + t.Washload) / ledger.Kappa, $"{cls}: map + washload vs supplied");
            AssertClose(only.Washload, t.Washload / ledger.Kappa, $"{cls}: grains washload vs ledger washload");
            Assert.Equal(0f, t.Washload, 4);
            AssertThinsAlongAxis(alluvium, Mouth, cls);
            Assert.True(alluvium[Row * SizeX + Mouth + 1] > 0f, $"{cls} lays along the axis past the mouth");
        }
    }

    /// <summary>
    /// The fixture's ground: the still water is 2 m deep. With its floor at the water surface the jet has no room at all (P29), and
    /// what these tests took for the jet's deposit was the old flood spread reaching past the mouth from the river above it (#447).
    /// </summary>
    private static float[] LakeBed(JetFixtureData f)
    {
        var ground = (float[])f.Filled.Clone();
        for (int i = 0; i < ground.Length; i++)
        {
            if (f.BaseLevel[i])
                ground[i] -= 2f;
        }
        return ground;
    }

    /// <summary>Runs the fixture jet for one class and returns the laid alluvium, the ledger and the lay totals.</summary>
    private static (float[] alluvium, DepositLedger ledger, LayTotals totals) JetSpreadOneClass(JetFixtureData f, GrainLoads grains, int k, SedimentSettings p)
    {
        int n = SizeX * SizeZ;
        var only = new GrainLoads(p, f.Speed, f.Depth) { Deposit = new float[grains.Count][] };
        for (int j = 0; j < grains.Count; j++)
            only.Deposit[j] = j == k ? grains.Deposit[j] : new float[n];
        var classDeposit = (float[])grains.Deposit[k].Clone();
        var classGrain = new float[n];
        for (int i = 0; i < n; i++)
            classGrain[i] = p.grains[k].index;
        var ledger = new DepositLedger();
        LayTotals t = Sediment.Spread(f.Cells, f.Receiver, null, classDeposit, classGrain, f.Width, f.Filled, LakeBed(f), SizeX, SizeZ, p,
            ledger, out float[] alluvium, out _, f.Discharge, f.BaseLevel, grains: only);
        return (alluvium, ledger, t);
    }

    private static GrainLoads JetDeposits(JetFixtureData f, SedimentSettings p)
    {
        GrainLoads grains = new GrainLoads(p, f.Speed, f.Depth);
        Sediment.Deposits(f.Cells, f.Receiver, f.Discharge, 1f, f.Filled, f.Inflow, null, f.BaseLevel, SizeX, p,
            out _, out _, out _, out _, out _, out _, grains: grains, gradedSlope: RiverSlopes.InBalance(f.Receiver, f.Filled, f.Inflow, f.BaseLevel, SizeX),
            gouged: RiverSlopes.CutBanks(f.Cells, f.Receiver, f.Filled, f.Discharge, f.BaseLevel, SizeX));
        return grains;
    }

    private static SedimentSettings JetSettings()
    {
        var p = Classes();
        p.minThickness = 0f;
        p.accommodation = false; // nor the room under the flood surface
        return p;
    }

    /// <summary>
    /// A closed lake five cells long (x = 16..20, row 5) inside the map: every class's supply ends on the map, none leaves.
    /// The mouth sits at x = 16, where the fixture slope is gentle enough for the reach above to supply sand and fines; each
    /// class's supply is asserted above zero first, so the balance cannot hold trivially as 0 = 0.
    /// </summary>
    [Fact]
    public void AClosedLakeInsideTheMapLosesNothing()
    {
        const int Mouth = 16;
        var still = new bool[SizeX * SizeZ];
        for (int x = Mouth; x <= Mouth + 4; x++) still[Row * SizeX + x] = true;
        var f = JetFixture(Mouth, still);
        var p = JetSettings();
        GrainLoads grains = JetDeposits(f, p);
        for (int k = 0; k < grains.Count; k++)
        {
            string cls = p.grains[k].name;
            Assert.True(grains.Supplied[k] > 0f, $"{cls}: the reach above the mouth must supply this class");
            var (_, ledger, t) = JetSpreadOneClass(f, grains, k, p);
            Assert.Equal(0f, t.Washload, 4);
            AssertClose(grains.Supplied[k], (t.Laid + t.Washload) / ledger.Kappa, $"{cls}: map + washload vs supplied");
        }
    }

    /// <summary>
    /// The same closed lake (x = 16..20) with high dry ground across the full map width beyond it (x >= 21, every row): the
    /// jet's far bins find no ground below its level, so their share is unlaid and must go to the lake. Nothing is lost.
    /// </summary>
    [Fact]
    public void AClosedLakeWithDryGroundBeyondLosesNothing()
    {
        const int Mouth = 16;
        var still = new bool[SizeX * SizeZ];
        for (int x = Mouth; x <= Mouth + 4; x++) still[Row * SizeX + x] = true;
        var f = JetFixture(Mouth, still);
        for (int z = 0; z < SizeZ; z++)
            for (int x = Mouth + 5; x < SizeX; x++)
                f.Filled[z * SizeX + x] = 100f; // dry ground beyond the lake, across the full width
        var p = JetSettings();
        GrainLoads grains = JetDeposits(f, p);
        for (int k = 0; k < grains.Count; k++)
        {
            string cls = p.grains[k].name;
            Assert.True(grains.Supplied[k] > 0f, $"{cls}: the reach above the mouth must supply this class");
            var (_, ledger, t) = JetSpreadOneClass(f, grains, k, p);
            Assert.Equal(0f, t.Washload, 4);
            AssertClose(grains.Supplied[k], (t.Laid + t.Washload) / ledger.Kappa, $"{cls}: map + washload vs supplied");
        }
    }

    [Fact]
    public void ALakeTouchingTheMapEdgeLeavesWashload()
    {
        const int Mouth = 20;
        var still = new bool[SizeX * SizeZ];
        for (int x = Mouth; x < SizeX; x++) still[Row * SizeX + x] = true;
        var f = JetFixture(Mouth, still);
        var p = JetSettings();
        GrainLoads grains = JetDeposits(f, p);
        for (int k = 0; k < grains.Count; k++)
        {
            var (_, ledger, t) = JetSpreadOneClass(f, grains, k, p);
            string cls = p.grains[k].name;
            Assert.True(t.Washload > 0f, $"{cls}: the lake touches the edge, so the jet's leftover must leave");
            AssertClose(grains.Supplied[k], (t.Laid + t.Washload) / ledger.Kappa, $"{cls}: map + washload vs supplied");
        }
    }

    [Fact]
    public void GravelDepositsCloserToTheMouthThanSandAndFines()
    {
        // A wide edge lake: the leftover leaves as washload, so the deposit is the jet-laid part, which is what the ordering is about.
        // The mouth sits at x = 16, where the profile 6 e^(-x/5) is gentle enough for the reach above it to supply sand and fines
        // (at x = 10 the slope is too steep and only gravel arrives). Only cells in the lake (x >= Mouth) count: gravel laid in
        // the channel upstream of the mouth is the river's own deposit, not the jet's.
        const int Mouth = 16;
        var still = new bool[SizeX * SizeZ];
        for (int x = Mouth; x < SizeX; x++) still[Row * SizeX + x] = true;
        var f = JetFixture(Mouth, still);
        var p = JetSettings();
        GrainLoads grains = JetDeposits(f, p);
        float[] meanDist = new float[grains.Count];
        for (int k = 0; k < grains.Count; k++)
        {
            var (alluvium, _, _) = JetSpreadOneClass(f, grains, k, p);
            float mass = 0f, moment = 0f;
            for (int i = 0; i < SizeX * SizeZ; i++)
            {
                float d = alluvium[i];
                if (d <= 0f || i % SizeX < Mouth) continue;
                mass += d;
                moment += d * ((i % SizeX) - Mouth);
            }
            Assert.True(mass > 0f, $"{p.grains[k].name}: the jet must lay some of this class in the lake (x >= {Mouth})");
            meanDist[k] = moment / mass;
        }
        Assert.True(meanDist[0] < meanDist[1] && meanDist[1] < meanDist[2],
            $"gravel {meanDist[0]:E4} < sand {meanDist[1]:E4} < fines {meanDist[2]:E4}");
    }

    [Fact]
    public void TheMouthSpeedRecordsTheDonorsSpeed()
    {
        const int Mouth = 19;
        var still = new bool[SizeX * SizeZ];
        still[Row * SizeX + Mouth] = true;
        var f = JetFixture(Mouth, still);
        f.Speed[Row * SizeX + Mouth - 1] = 2.0f; // the donor cell runs faster than the mouth cell
        var p = JetSettings();
        GrainLoads grains = JetDeposits(f, p);
        Assert.Equal(2.0f, grains.MouthSpeed[Row * SizeX + Mouth], 6);
    }

    /// <summary>Two budget-unit volumes agree within 1e-4 (absolute near zero, relative above): the plan's mass-closure tolerance.</summary>
    private static void AssertClose(float expected, float actual, string what)
    {
        Assert.True(Math.Abs(expected - actual) <= 1e-4f * Math.Max(1f, Math.Abs(expected)),
            $"{what}: expected {expected:E4}, got {actual:E4}");
    }

    /// <summary>The jet's deposit per cell along the axis (the mouth's row, from the mouth to the map edge) never grows.</summary>
    private static void AssertThinsAlongAxis(float[] alluvium, int mouth, string what)
    {
        for (int x = mouth; x < SizeX - 1; x++)
        {
            float a = alluvium[Row * SizeX + x], b = alluvium[Row * SizeX + x + 1];
            Assert.True(b - a <= 1e-4f * Math.Max(1f, a),
                $"{what}: the jet's deposit grows from x = {x} ({a:E4}) to x = {x + 1} ({b:E4}) away from the mouth");
        }
        Assert.True(alluvium[Row * SizeX + mouth + 4] < alluvium[Row * SizeX + mouth],
            $"{what}: the jet's deposit must fall along its axis");
    }

    [Fact]
    public void FinesReachFartherAcrossThePlainThanGravel()
    {
        var channel = new Channel(false);
        var p = Classes();
        p.minThickness = 0f;
        GrainLoads grains = channel.Grains(p);
        grains.Floods(channel.Filled, channel.Width, null, SizeZ); // only floods lay ground beyond the river's own bed
        channel.Deposits(p, grains, out float[] deposit, out float[] grain, out _, out _, out _, out _);
        Sediment.Spread(channel.Cells, channel.Receiver, null, deposit, grain, channel.Width, channel.Filled, channel.Filled, SizeX, SizeZ, p, new DepositLedger(),
            out float[] alluvium, out float[] grainSize, grains: grains);
        // Beside the channel the ground is coarser than at the edge of the plain. Measured at x = 16: the walk first drops sand at
        // x = 10, and since layer 18 a deposit is laid only across and down the flow, so the plain at x = 6 (the column this test
        // used before) gets no sand at all; it had it only from the spread laying sand upstream of where it was dropped.
        int near = (Row + 1) * SizeX + 16, far = (Row + 4) * SizeX + 16;
        Assert.True(alluvium[near] > 0f && alluvium[far] > 0f);
        Assert.True(grainSize[near] > grainSize[far], $"near {grainSize[near]} coarser than far {grainSize[far]}");
    }

    [Fact]
    public void TheSameInputGivesTheSameDeposit()
    {
        var channel = new Channel(true);
        var p = Classes();
        GrainLoads a = channel.Grains(p), b = channel.Grains(p);
        channel.Deposits(p, a, out float[] first, out _, out _, out _, out _, out _);
        channel.Deposits(p, b, out float[] second, out _, out _, out _, out _, out _);
        Assert.Equal(first, second);
    }

    /// <summary>
    /// The settling law's prerequisite (HYDRO-UNIFICATION section 10, #186): every consumer of the settling constants and of a
    /// deposit's mean grain index is listed here and pinned. If one of these defaults moves, every consumer below moves with it,
    /// so the change must be deliberate and this test updated on purpose. No XML sets any of these values (grep over *.xml finds
    /// none), so the code defaults are the live values.
    ///
    /// Consumers found by grep (2026-11-09):
    /// - settlingCompression (1), ellMin (1): Sediment.Grains.cs, the per-class settling length
    ///   Length = Max(settlingCompression x SettlingLength(max(u,uMin), max(d,dMin), FallSpeed), ellMin) cells.
    /// - uMin (0.05 m/s), dMin (0.05 m): the still-water floors in that same length (Sediment.Grains.cs:126) and, for uMin, the
    ///   floor under a class's critical speed where it sets the width of the competence logistic (Sediment.Grains.cs:92). Named
    ///   settings since the still-water-floor step (#186); before that the same two literals sat inline in those expressions.
    /// - competenceSharpness (6): the steepness of the logistic that switches a class on around its critical speed
    ///   (Sediment.Grains.cs:92).
    /// - jetMaxReach (60): the jet in Sediment.cs stops at this many cells; what would settle beyond leaves as washload.
    /// - the grain table (index / diameter / criticalSpeed): Sediment.cs, the classes the load is split into.
    /// - mean grain index of a deposit: written per class at Sediment.Grains.cs (the mean of the classes dropped); read by
    ///   the jet and floodplain spread (Sediment.cs, Spread) into DepositLedger.cs:105 (grainSize = Clamp01(grainSum/raw)),
    ///   stored as the layer's GrainSize (SedimentLayers.cs:20), published as LL_GrainSize (SedimentWorkers.cs:20-28), which the
    ///   floor seepage rules threshold at grainSilt 0.25 / grainGravel 0.7 (FloorSeepageRules.cs:29-30, used by
    ///   FloorSeepageGrid.cs:19/33), and checked downstream by invariant 9 (Invariants.cs:205).
    ///
    /// The fixture numbers are the grain path's as measured when the old one-load path was deleted (grain-6, #186): they pin what
    /// the settings above must never alter by accident. Re-measured once at layer 14 (owner-approved law change 2026-12-10: real-unit
    /// kappa 15.85 m per unit instead of the fixture's own 15.60, the threshold of motion, flood stage from bankfull depth and the
    /// room under the flood surface); before that: total 4.0420 / 4.2442, kappa 15.5958, alluvium beside the channel 2.0860 and
    /// 1.6120, laid 62.67 / 62.74, clipped 0.37 / 0.30. Re-measured again in the layer 14 review (same approval): the threshold of
    /// motion became the one threshold per class (the excess-shear factor replaces the speed logistic where it is on) and loose
    /// sand taken up obeys it too; before that: total 4.0262, exits 0.1967, deposits 0.4548 / 0.2261 / 0.0749 / 0.0402 (mouth
    /// 0.2369 at base level), alluvium beside the channel 1.6813, laid 61.43 / 61.39, clipped 2.39 / 2.43, washload 3.1182.
    /// Re-measured in L14b (bypass, sediment budget conservation P28; the clip and the 3 m maxThickness stand-in removed): each
    /// deposit fills at most the room under the flood surface that lays it, and what has no room travels on downstream. The walk's
    /// numbers (deposits, grain, kappa) are unchanged; before: alluvium in the channel at x = 6 1.8888 (now 1.0000, its own flood
    /// room), one row over 1.5322, at the mouth 0.1528 / 0.3433 (grain 0.7853 / 0.7523), laid 61.15 / 61.11, clipped 2.59 / 2.62
    /// (now trace 0.39 / 0.35 and exit 0.28 / 0), washload 3.2004.
    /// Re-measured in the L14b review: load carried on is offered to the walk's capacity (only the excess settles), it divides with a
    /// second way as the walk's load does, and traces thinner than minThickness count as laid (they raise the ground; the layer
    /// still leaves them out). The walk is unchanged; before: mouth alluvium 0.2039 / 0.4292 (grain 0.7884 / 0.7603), laid 63.07 /
    /// 63.11 (traces 0.39 / 0.35 were booked apart), exit 0.28 / 0, washload 3.4743.
    /// Re-measured in layer 18 (sediment moves with the water: the floodplain spread lays a deposit only across and down the flow,
    /// never upstream of the cell that dropped it). The walk is unchanged (deposits, grain, kappa); the gravel that used to spread
    /// back upstream now lands beside and below its drop. Before: alluvium one row over at x = 6 0.9193, at the mouth 0.2197 /
    /// 0.4649 (grain 0.7889 / 0.7643), laid 63.38 / 63.39, trace 0.42 / 0.39, exit 0.35 / 0, washload 0 / 3.5499.
    /// </summary>
    [Fact]
    public void EveryConsumerOfTheSettlingConstantsIsPinned()
    {
        var p = new SedimentSettings();
        Assert.Equal(1f, p.settlingCompression, 6);
        Assert.Equal(1f, p.ellMin, 6);
        Assert.Equal(6f, p.competenceSharpness, 6);
        Assert.Equal(0.05f, p.uMin, 6);   // m/s
        Assert.Equal(0.05f, p.dMin, 6);   // m
        Assert.Equal(60f, p.jetMaxReach, 6);

        Assert.Equal(3, p.grains.Count);
        Assert.Equal("gravel", p.grains[0].name);
        Assert.Equal(0.8f, p.grains[0].index, 6);
        Assert.Equal(16f, p.grains[0].diameter, 6);
        Assert.Equal(0.9f, p.grains[0].criticalSpeed, 6);
        Assert.Equal("sand", p.grains[1].name);
        Assert.Equal(0.42f, p.grains[1].index, 6);
        Assert.Equal(0.5f, p.grains[1].diameter, 6);
        Assert.Equal(0.4f, p.grains[1].criticalSpeed, 6);
        Assert.Equal("fines", p.grains[2].name);
        Assert.Equal(0.15f, p.grains[2].index, 6);
        Assert.Equal(0.03f, p.grains[2].diameter, 6);
        Assert.Equal(0.1f, p.grains[2].criticalSpeed, 6);

        var rules = new FloorSeepageRules();
        Assert.Equal(0.25f, rules.grainSilt, 6);
        Assert.Equal(0.7f, rules.grainGravel, 6);

        // The fixture river on the grain path: deposits/grain at channel cells x = 6, 12, 18, 23; alluvium/grainSize beside the
        // channel (in the channel at x=6, one row over, four rows over) and at the mouth x = 23.
        // Re-pinned 2026-12-22 (owner decision "coarse first"): where the ground has not room for all that is due, a finer size
        // is laid at no larger share of its due than the coarser sizes got, so a little sand and fines that used to settle beside
        // a full bed now travels on. The walk is unchanged (deposits, grain, kappa). Before: grain at the mouth 0.7820 / 0.7565,
        // alluvium at the still-water mouth 0.8656, laid 63.55 / 63.49, trace 0.30 / 0.33, washload 0 / 3.4440.
        // Re-pinned 2026-12-28 (issue 422, owner decisions "river's own slope" and "only with spare room"): the river enters with the
        // load of its own slope and a loaded river picks nothing more up from its bed, so the fixture's sand and fines now come from
        // ground its water cuts loose (RiverSlopes.CutBanks). Before: total 4.0211, eroded 4.2230, deposits 0.4367 / 0.2431 /
        // 0.0770 / 0.0450, laid 63.56 (still-water mouth 63.49, washload 3.4496).
        // The change is both at once: the new laws and the fixture's cut ground; RiverEntryLoadTests pins the laws alone.
        // The same day the owner added the swap (a full river lifts finer grains for the coarse ones it drops): total 4.4016 before it.
        // Re-pinned 2026-12-29 (issue 447, owner decision "settle from the bank"): what a river drops stays in its own bed, and only
        // what floods take over the bank lies beside it. The fixture has no floods, so its beds (3 rows, 1 m of room) fill and the rest
        // travels on; before, the drop was spread over the plain by a fixed reach. The walk is unchanged. Before: mouth 0.2344 (grain 0.7655) /
        // 0.8295 (0.7288), laid 70.2777 / 70.1867, trace 0.5437 / 0.5558, sea 0, exit 0.2774 / 0, washload 0 / 4.6255.
        PinFixture(baseLevel: false, total: 4.4513f, atBase: 0.0000f, eroded: 4.7199f, exits: 0.2686f, kappa: 15.8505f,
            dep: new[] { 0.4919f, 0.2546f, 0.0788f, 0.0390f }, grn: new[] { 0.8000f, 0.7945f, 0.7688f, 0.7057f },
            all: new[] { 1.0000f, 1.0000f, 0.0000f, 1.0000f }, gs: new[] { 0.8000f, 0.8000f, 0.0000f, 0.8000f },
            offered: 70.5551f, laid: 60.0000f, trace: 0.0000f, sea: 0.0000f, lake: 0.0000f, exit: 10.5551f, unplaced: 0.0000f, washload: 0.0000f);
        // Re-pinned 2026-12-17 (P29, owner approved): the jet now fills still water only to the depth at which a mouth bar stalls
        // (0.4 of the mouth's depth below the surface), not a flood depth above it, and the share of a flood spread that falls on the open sea stays in the water; the fixture's sea
        // is 2 m deep (see PinFixture). The mouth (x = 23) now takes its load from the jet alone.
        // Coarse first applies in still water too, but only a bed with no room lowers the share: this mouth has room (sea 0), so
        // what stays in suspension past the jet's reach is washload as before and nothing is held back. (2026-12-29: the gravel that
        // now reaches the mouth fills it to its 1.6 m, so part of the load is held back to the sea.)
        PinFixture(baseLevel: true, total: 4.7199f, atBase: 0.3076f, eroded: 4.7199f, exits: 0.0000f, kappa: 15.8505f,
            dep: new[] { 0.4919f, 0.2546f, 0.0788f, 0.3076f }, grn: new[] { 0.8000f, 0.7945f, 0.7688f, 0.4570f },
            all: new[] { 1.0000f, 1.0000f, 0.0000f, 1.6000f }, gs: new[] { 0.8000f, 0.8000f, 0.0000f, 0.8000f },
            offered: 74.8122f, laid: 58.6000f, trace: 0.0000f, sea: 7.0832f, lake: 0.0000f, exit: 0.0000f, unplaced: 0.0000f, washload: 9.1290f);
    }


    /// <summary>A tenth of the time lays a bed below its fill limit, so the way the load spreads along and across the river shows.</summary>
    [Fact]
    public void Spread_WithLittleLoad_ThinsDownstream_AndClosesItsLedger()
    {
        var channel = new Channel(false);
        var p = new SedimentSettings();
        GrainLoads grains = channel.Grains(p);
        Sediment.Deposits(channel.Cells, channel.Receiver, channel.Discharge, 1f, channel.Filled, channel.Inflow, null, channel.BaseLevel,
            SizeX, p, out float[] deposit, out float[] grain, out _, out _, out _, out _, grains: grains, gradedSlope: RiverSlopes.InBalance(channel.Receiver, channel.Filled, channel.Inflow, channel.BaseLevel, SizeX),
            gouged: RiverSlopes.CutBanks(channel.Cells, channel.Receiver, channel.Filled, channel.Discharge, channel.BaseLevel, SizeX));
        LayTotals t = Sediment.Spread(channel.Cells, channel.Receiver, null, deposit, grain, channel.Width, channel.Filled, (float[])channel.Filled.Clone(),
            SizeX, SizeZ, p, new DepositLedger(p, 0.3f), out float[] alluvium, out _, channel.Discharge, channel.BaseLevel, grains: grains);
        float At(int x, int dz = 0) => alluvium[(Row + dz) * SizeX + x];
        // Pinned 2026-12-30; the bed lies under its fill limit (1 m) everywhere, so a change in how the load is shared out shows.
        float[] want = { 0.7797f, 0.6363f, 0.4035f, 0.2298f, 0.1250f, 0.0603f };
        for (int k = 0; k < want.Length; k++)
            Assert.Equal(want[k], At(6 + 3 * k), 3);
        Assert.Equal(At(6), At(6, 1), 4);   // even across the bed
        Assert.Equal(0f, At(6, 4));         // too little for the floods to show on the plain
        Assert.Equal(t.Offered, t.Laid + t.Sea + t.Lake + t.Exit + t.Unplaced + t.Washload, 2);
    }

    private static void PinFixture(bool baseLevel, float total, float atBase, float eroded, float exits, float kappa,
        float[] dep, float[] grn, float[] all, float[] gs, float offered, float laid, float trace, float sea, float lake, float exit, float unplaced, float washload)
    {
        var channel = new Channel(baseLevel);
        var p = new SedimentSettings();
        GrainLoads grains = channel.Grains(p);
        Sediment.Deposits(channel.Cells, channel.Receiver, channel.Discharge, 1f, channel.Filled, channel.Inflow, null, channel.BaseLevel,
            SizeX, p, out float[] deposit, out float[] grain, out float gotTotal, out float gotAtBase, out float gotEroded, out float gotExits, grains: grains, gradedSlope: RiverSlopes.InBalance(channel.Receiver, channel.Filled, channel.Inflow, channel.BaseLevel, SizeX),
            gouged: RiverSlopes.CutBanks(channel.Cells, channel.Receiver, channel.Filled, channel.Discharge, channel.BaseLevel, SizeX));
        var ledger = new DepositLedger();
        // The still water's floor lies 2 m under its surface (P29: a floor at the surface has no room under the depth at which a
        // mouth bar stalls, and the jet would lay nothing).
        var natural = (float[])channel.Filled.Clone();
        if (channel.BaseLevel != null)
        {
            for (int i = 0; i < natural.Length; i++)
                if (channel.BaseLevel[i])
                    natural[i] -= 2f;
        }
        LayTotals t = Sediment.Spread(channel.Cells, channel.Receiver, null, deposit, grain, channel.Width, channel.Filled, natural,
            SizeX, SizeZ, p, ledger, out float[] alluvium, out float[] grainSize, channel.Discharge, channel.BaseLevel, grains: grains);
        Assert.Equal(total, gotTotal, 2);
        Assert.Equal(atBase, gotAtBase, 2);
        Assert.Equal(eroded, gotEroded, 2);
        Assert.Equal(exits, gotExits, 2);
        Assert.Equal(kappa, ledger.Kappa, 2);
        int[] cells = { Row * SizeX + 6, Row * SizeX + 12, Row * SizeX + 18, Row * SizeX + 23 };
        int[] spots = { Row * SizeX + 6, (Row + 1) * SizeX + 6, (Row + 4) * SizeX + 6, Row * SizeX + 23 };
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(dep[i], deposit[cells[i]], 4);
            Assert.Equal(grn[i], grain[cells[i]], 4);
            Assert.Equal(all[i], alluvium[spots[i]], 4);
            Assert.Equal(gs[i], grainSize[spots[i]], 4);
        }
        Assert.Equal(offered, t.Offered, 2);
        Assert.Equal(laid, t.Laid, 2);
        Assert.Equal(trace, t.Trace, 2);
        Assert.Equal(sea, t.Sea, 2);
        Assert.Equal(lake, t.Lake, 2);
        Assert.Equal(exit, t.Exit, 2);
        Assert.Equal(offered, t.Laid + t.Sea + t.Lake + t.Exit + t.Unplaced + t.Washload, 2); // the ledger closes: nothing is cut off
        Assert.Equal(unplaced, t.Unplaced, 2);
        Assert.Equal(washload, t.Washload, 2); // what the jet could not lay leaves the map where the still water touches its edge
    }

    /// <summary>
    /// Invariant 9 (DevTools): grain along a river's deposits fines downstream. A hand-made 6-cell river whose deposits fine
    /// passes; one whose deposits coarsen by 0.5 grain-index units from source to mouth fails. The rule is the running mean of
    /// the deposit grain index walking downstream: it may not climb above the lowest mean already passed by more than
    /// <see cref="SedimentSettings.coarsenTolerance"/>.
    /// </summary>
    [Fact]
    public void InvariantNinePassesAFiningRiverAndFailsACoarseningOne()
    {
        float tolerance = new SedimentSettings().coarsenTolerance;
        var cells = new List<int>();
        for (int x = 0; x < 6; x++)
            cells.Add(Row * SizeX + x);
        var deposit = new float[SizeX * SizeZ];
        var grain = new float[SizeX * SizeZ];
        foreach (int c in cells)
            deposit[c] = 1f;

        // Fining downstream: gravel at the source, fines at the mouth (the grain table's own indices, coarsest first).
        float[] finer = { 0.8f, 0.65f, 0.5f, 0.42f, 0.3f, 0.15f };
        for (int x = 0; x < 6; x++)
            grain[cells[x]] = finer[x];
        float rise = GrainLoads.WorstDownstreamCoarsening(cells, grain, deposit);
        Assert.True(rise <= tolerance, $"a fining river must pass, measured a running-mean climb of {rise:F3} over the tolerance {tolerance:F2}");

        // Coarsening by 0.5: the mouth's deposit is half a grain-index unit coarser than the source's.
        float[] coarser = { 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f };
        for (int x = 0; x < 6; x++)
            grain[cells[x]] = coarser[x];
        rise = GrainLoads.WorstDownstreamCoarsening(cells, grain, deposit);
        Assert.True(rise > tolerance, $"a river coarsening by 0.5 must fail, measured only {rise:F3}");

        // A river that deposits in fewer than two cells has nothing to measure.
        var bare = new float[SizeX * SizeZ];
        Assert.True(float.IsNaN(GrainLoads.WorstDownstreamCoarsening(cells, grain, bare)));
    }

    private const int PlainCells = 40; // the plain's length in cells (row 1)
    private const int JunctionX = 6;   // where the gravel tributary joins the plain

    /// <summary>
    /// C1 (#186): the junction fixture for invariant 9. A river runs a long gentle plain (row 1, <see cref="PlainCells"/> cells, soft
    /// gouged source at x=0 on flat ground, so its own supply is fines by <see cref="Sediment.SupplyGrain"/>) and fines downstream;
    /// a steep gravel tributary (cell <see cref="JunctionX"/>, gouged on steep ground, mix ~0.7 = gravel) joins it there. The joined
    /// load is the model's own arithmetic (the per-class loads add at the receiver, Sediment.Grains.cs:321-322), so below the
    /// junction the deposit is coarser than above it - physically right: a gravel tributary onto a fines plain makes the bed gravel
    /// there, as in the failing flat-map cases. Returns the whole-stem climb of the running mean WITHOUT junction knowledge (the
    /// C1 measurement); the caller also walks it with the junction cell marked as inflow, the corrected check (C2).
    /// </summary>
    private static float FinePlainWithGravelTributary(bool tributary, out float[] deposit, out float[] grain, out List<int> mainStem)
    {
        const int SX = PlainCells, SZ = 3, N = SX * SZ;
        // Topological walk: the main stem above the junction, then the tributary, then the joined stem below it.
        var cells = new List<int>();
        for (int x = 0; x < JunctionX; x++)
            cells.Add(SX + x);
        cells.Add(JunctionX);
        for (int x = JunctionX; x < SX; x++)
            cells.Add(SX + x);
        var receiver = new int[N];
        for (int i = 0; i < N; i++)
            receiver[i] = -1;
        for (int x = 0; x < SX - 1; x++)
            receiver[SX + x] = SX + x + 1;
        receiver[JunctionX] = SX + JunctionX; // the tributary joins the plain at x = JunctionX
        var filled = new float[N];
        for (int x = 0; x < SX; x++)
        {
            float t = (float)x / (SX - 1);
            filled[SX + x] = 0.40f * (1f - t) * (1f - t); // a flat concave plain: ~0.02 m per cell at the head, less below
        }
        filled[JunctionX] = 1.5f; // steep ground above the plain
        var discharge = new float[N];
        for (int x = 0; x < SX; x++)
            discharge[SX + x] = 10f;
        discharge[JunctionX] = tributary ? 4f : 0f;
        var gouged = new float[N];
        gouged[SX] = 0.6f; // the plain's own soft source: flat ground, so fines
        if (tributary)
            gouged[JunctionX] = 1.5f; // the mountain's gravel
        var p = Classes();
        var speed = new float[N];
        var depth = new float[N];
        for (int i = 0; i < N; i++)
        {
            speed[i] = 1.2f;
            depth[i] = 1f;
        }
        Sediment.Deposits(cells, receiver, discharge, 1f, filled, new float[N], null, null, SX, p,
            out deposit, out grain, out _, out _, out _, out _, gouged: gouged, grains: new GrainLoads(p, speed, depth));
        mainStem = new List<int>();
        for (int x = 0; x < SX; x++)
            mainStem.Add(SX + x);
        return GrainLoads.WorstDownstreamCoarsening(mainStem, grain, deposit);
    }

    /// <summary>
    /// C1-C2 (#186): invariant 9 must pass a legitimate junction. The lone fines plain river fines and passes (climb 0); with a
    /// gravel tributary joining mid-plain the whole-stem walk WITHOUT junction knowledge climbs above
    /// <see cref="SedimentSettings.coarsenTolerance"/> (C1's measurement: 0.296 against 0.15, while each reach between inflows
    /// fines, both climbs ~0): the climb is the one step of coarser grain AT the junction cell, where the tributary's gravel
    /// joins the load - correct sedimentology, not a river coarsening towards its own mouth. The corrected check restarts the
    /// running mean at the junction cell (the inflow), and the same joined river passes (measured 0.000): the reach from the
    /// junction to the mouth still fines, from the mixed load (0.775 at the junction) to 0.454 at the mouth.
    /// </summary>
    [Fact]
    public void InvariantNinePassesALegitimateGravelTributaryOnAFinePlain()
    {
        float tolerance = new SedimentSettings().coarsenTolerance;
        float lone = FinePlainWithGravelTributary(false, out float[] depositLone, out float[] grainLone, out List<int> stem);
        float joinedBlind = FinePlainWithGravelTributary(true, out float[] depositJoined, out float[] grainJoined, out _);
        // The corrected walk: the same stem, with the junction cell marked as receiving load from the tributary.
        var inflow = new bool[depositJoined.Length];
        inflow[stem[JunctionX]] = true;
        float joined = GrainLoads.WorstDownstreamCoarsening(stem, grainJoined, depositJoined, inflow);
        Assert.True(lone <= tolerance,
            $"the lone fine river must pass: measured a running-mean climb of {lone:F3} over the tolerance {tolerance:F2}");
        Assert.True(joinedBlind > tolerance,
            $"the junction's rise must be there to be excused, or the fixture proves nothing: measured only {joinedBlind:F3}");
        Assert.True(joined <= tolerance,
            $"the corrected check must pass the legitimate junction: measured a climb of {joined:F3} over the tolerance " +
            $"{tolerance:F2}");
        Assert.True(grainJoined[PlainCells + JunctionX] > grainLone[PlainCells + JunctionX] + 0.2f,
            $"the tributary's gravel must reach the plain below the junction: " +
            $"{grainJoined[PlainCells + JunctionX]:F2} against {grainLone[PlainCells + JunctionX]:F2}");
        Assert.True(depositJoined[PlainCells + JunctionX] > 0f && depositJoined[2 * PlainCells - 1] > 0f,
            "the joined river deposits to its mouth");
    }

    /// <summary>
    /// C2 (#186): the junction reset must not hide real coarsening. A fines reach ends at a junction (an inflow at x=2); the
    /// reach below coarsens from 0.4 to 1.0 - the running mean restarts at the first cell below the junction cell (L17: the
    /// junction cell is counted in neither reach) and still climbs 0.300 over the tolerance 0.15, so the check fails it. The same
    /// cells fining below the junction pass. (Before L17 the restart was on the junction cell, so the junction sat at x=3 to
    /// measure the same reach x=3..5; the reach and its climb are unchanged.)
    /// </summary>
    [Fact]
    public void InvariantNineStillFailsAReachThatCoarsensBelowAJunction()
    {
        float tolerance = new SedimentSettings().coarsenTolerance;
        var cells = new List<int>();
        for (int x = 0; x < 6; x++)
            cells.Add(Row * SizeX + x);
        var deposit = new float[SizeX * SizeZ];
        var grain = new float[SizeX * SizeZ];
        foreach (int c in cells)
            deposit[c] = 1f;
        var inflow = new bool[SizeX * SizeZ];
        inflow[cells[2]] = true; // a tributary brings its load in at x=2; the reach below starts at x=3

        float[] coarser = { 0.8f, 0.6f, 0.5f, 0.4f, 0.7f, 1.0f };
        for (int x = 0; x < 6; x++)
            grain[cells[x]] = coarser[x];
        float rise = GrainLoads.WorstDownstreamCoarsening(cells, grain, deposit, inflow);
        Assert.True(rise > tolerance,
            $"a reach below a junction that coarsens must still fail: measured {rise:F3} over the tolerance {tolerance:F2}");

        float[] finer = { 0.8f, 0.6f, 0.5f, 0.4f, 0.3f, 0.2f };
        for (int x = 0; x < 6; x++)
            grain[cells[x]] = finer[x];
        rise = GrainLoads.WorstDownstreamCoarsening(cells, grain, deposit, inflow);
        Assert.True(rise <= tolerance,
            $"a junction followed by a fining reach must pass: measured {rise:F3} over the tolerance {tolerance:F2}");
    }

    /// <summary>
    /// C2 follow-up (#186): a confluence scours its own hole, so the junction cell can hold no deposit - the reset must then
    /// wait for the next cell that deposits anything. Upstream fines (0.4 -> 0.2), x=3 is the scoured junction (inflow, no
    /// deposit), x=4..7 hold the tributary's coarse bar (0.9). Measured straight across the junction the bar climbs the running
    /// mean 0.34 over the tolerance 0.15 - this is what failed f1/f3/f8 in the battery; restarting where the mixed load first
    /// lands, the bar is the new reach's own bed and the river passes (climb 0). Genuine coarsening below a scoured junction
    /// (0.3 -> 0.9) still fails, so the waiting reset does not hide real coarsening.
    /// </summary>
    [Fact]
    public void InvariantNineResetsBelowAScouredJunctionCell()
    {
        float tolerance = new SedimentSettings().coarsenTolerance;
        var cells = new List<int>();
        for (int x = 0; x < 8; x++)
            cells.Add(Row * SizeX + x);
        var deposit = new float[SizeX * SizeZ];
        var grain = new float[SizeX * SizeZ];
        foreach (int c in cells)
            deposit[c] = 1f;
        int junction = cells[3];
        deposit[junction] = 0f; // the confluence scours: the junction cell deposits nothing
        var inflow = new bool[SizeX * SizeZ];
        inflow[junction] = true;

        float[] bar = { 0.4f, 0.3f, 0.2f, 0f, 0.9f, 0.9f, 0.9f, 0.9f };
        for (int x = 0; x < 8; x++)
            grain[cells[x]] = bar[x];
        float blind = GrainLoads.WorstDownstreamCoarsening(cells, grain, deposit);
        Assert.True(blind > tolerance,
            $"the bar across a scoured junction must be a rise worth excusing, or the fixture proves nothing: measured {blind:F3}");
        float joined = GrainLoads.WorstDownstreamCoarsening(cells, grain, deposit, inflow);
        Assert.True(joined <= tolerance,
            $"the reset must wait for the first deposit below the scoured junction: measured {joined:F3} over the tolerance " +
            $"{tolerance:F2}");

        float[] coarser = { 0.4f, 0.3f, 0.2f, 0f, 0.3f, 0.5f, 0.7f, 0.9f };
        for (int x = 0; x < 8; x++)
            grain[cells[x]] = coarser[x];
        float rise = GrainLoads.WorstDownstreamCoarsening(cells, grain, deposit, inflow);
        Assert.True(rise > tolerance,
            $"a reach coarsening below a scoured junction must still fail: measured {rise:F3} over the tolerance {tolerance:F2}");
    }

    /// <summary>
    /// C2 (#186): the second failure signature, as measured on maps (f1 channel 131: grain 0.76 peaking 44 cells above its mouth of 65,
    /// 22 cells from the nearest tributary; f8 channel 4: the same, 23 cells from the head and 23 above its one junction). A lone creek
    /// with no tributary near the climb lays fines in its head cells and gravel a few dozen cells down, then fines again. This fixture is
    /// the obvious suspect - a flat head, a steep break, a gentler reach to the mouth, one source (the ground it erodes as it goes) and
    /// no junction - and it shows the suspect is NOT guilty: the flat head erodes nothing (no slope, no capacity), the break sheds
    /// gravel (grain 0.72 at x=12, where the fresh supply is coarse: grainSupply follows the local slope, Sediment.Grains.cs:279), and
    /// from that first coarse cell the bed fines to the mouth (0.64), so the running mean never climbs (measured 0.000). A slope break
    /// therefore cannot be what makes a lone map river coarsen: the fines above the gravel must arrive from off the walk (hillslope
    /// inflow, another channel's cells) and the gravel be carried from somewhere the walk does not see. Guarded here so a real fix is
    /// not mistaken for this; the map profile (invariant 9's new "profile of chN" line) names the actual source.
    /// </summary>
    [Fact]
    public void ALoneRiverOverASlopeBreakStillFinesDownstream()
    {
        const int n = 24;
        var cells = new List<int>();
        var receiver = new int[n];
        var filled = new float[n];
        var discharge = new float[n];
        var speed = new float[n];
        var depth = new float[n];
        for (int i = 0; i < n; i++)
        {
            receiver[i] = i < n - 1 ? i + 1 : -1;
            cells.Add(i);
            discharge[i] = 10f;
            speed[i] = 1.2f;
            depth[i] = 1f;
        }
        // Ground: 0.001 m per cell for the first ten (a flat head), a break of 0.25 m per cell at x=10..11, 0.01 m per cell below.
        float height = 1.2f;
        for (int x = 0; x < n; x++)
        {
            filled[x] = height;
            height -= x < 10 ? 0.001f : x < 12 ? 0.25f : 0.01f;
        }
        var p = Classes();
        Sediment.Deposits(cells, receiver, discharge, 1f, filled, new float[n], null, null, n, p,
            out float[] deposit, out float[] grain, out _, out _, out _, out _,
            grains: new GrainLoads(p, speed, depth));

        int coarsest = 10;
        for (int x = 11; x < n; x++)
            if (deposit[x] > 0f && grain[x] > grain[coarsest])
                coarsest = x;
        Assert.True(deposit[2] < 0.001f,
            $"the flat head erodes and lays nothing, so it cannot start the running mean fine: laid {deposit[2]:F4} m of grain " +
            $"{grain[2]:F2}");
        Assert.True(coarsest <= 13 && grain[coarsest] > 0.6f,
            $"the break must shed its gravel just below itself: coarsest bed is grain {grain[coarsest]:F2} at x={coarsest}");
        Assert.True(grain[coarsest] > grain[n - 2] + 0.05f,
            $"the bed must fine from the break to the mouth: {grain[coarsest]:F2} at x={coarsest} against {grain[n - 2]:F2} at " +
            $"x={n - 2}");
        float climb = GrainLoads.WorstDownstreamCoarsening(cells, grain, deposit);
        float tolerance = new SedimentSettings().coarsenTolerance;
        Assert.True(climb <= tolerance,
            $"a lone river over a slope break must pass invariant 9: measured a running-mean climb of {climb:F3} over the tolerance " +
            $"{tolerance:F2} (grain {string.Join(" ", System.Linq.Enumerable.Select(cells, x => deposit[x] > 0f ? grain[x].ToString("F2") : "-"))})");
    }

    /// <summary>
    /// A straight channel of <paramref name="n"/> cells, 10 m3/s at 1.2 m/s in 1 m of water, walking over loose alluvium the whole way
    /// (<c>sand</c>: the flow takes up as much as it can carry, Sediment.Grains.cs:277-278), so it aggrades and lays a bed on every
    /// cell - the state the channels invariant 9 (the bed must not coarsen downstream) flags on maps are in. The ground drops
    /// <paramref name="drop"/>[x] metres between cell x and its receiver. Note that the slope the model runs on is not
    /// <paramref name="drop"/>[x]: it is the reach slope over the next <see cref="Hydraulics.TransportSteps"/> cells
    /// (<see cref="Hydraulics.ReachSlope"/>), so a steepening shows up in the budget five cells before it reaches the ground.
    /// </summary>
    private static void AggradingReach(int n, float[] drop, out List<int> cells, out int[] receiver, out float[] filled,
        out float[] discharge, out float[] deposit, out float[] grain, out SedimentSettings p)
    {
        var speed = new float[n];
        var depth = new float[n];
        var sand = new bool[n];
        cells = new List<int>();
        receiver = new int[n];
        filled = new float[n];
        discharge = new float[n];
        float height = 3f;
        for (int x = 0; x < n; x++)
        {
            receiver[x] = x < n - 1 ? x + 1 : -1;
            cells.Add(x);
            discharge[x] = 10f;
            speed[x] = 1.2f;
            depth[x] = 1f;
            sand[x] = true;
            filled[x] = height;
            height -= drop[x];
        }
        p = Classes();
        Sediment.Deposits(cells, receiver, discharge, 1f, filled, new float[n], null, null, n, p,
            out deposit, out grain, out _, out _, out _, out _,
            sand: sand, grains: new GrainLoads(p, speed, depth));
    }

    /// <summary>The mix the valley hands the river at each cell, by the model's own rule (<see cref="Sediment.SupplyGrain"/>) on the
    /// reach slope it walks on and the default rock strength (0.5, used when the caller passes none, Sediment.Grains.cs:263).</summary>
    private static float[] ValleySupply(int n, int[] receiver, float[] filled, SedimentSettings p)
    {
        var supply = new float[n];
        for (int x = 0; x < n; x++)
            supply[x] = Sediment.SupplyGrain(Hydraulics.ReachSlope(x, receiver, filled, n), 0.5f, p.coarseSlope);
        return supply;
    }

    /// <summary>The running-mean rule of <see cref="GrainLoads.WorstDownstreamCoarsening"/> applied to the bed's grain measured
    /// against the mix the valley hands the river at the same cell: does the river lay a bed coarser than the one it is handed, and
    /// does that excess fine downstream? (#186: the candidate definition, measured here before it is chosen.)</summary>
    private static float WorstSupplyRelativeClimb(List<int> cells, float[] grain, float[] deposit, float[] supply)
    {
        float sum = 0f, lowest = float.MaxValue, worst = 0f;
        int seen = 0;
        foreach (int x in cells)
        {
            if (deposit[x] <= 0f)
                continue;
            sum += grain[x] - supply[x];
            seen++;
            float mean = sum / seen;
            if (mean < lowest)
                lowest = mean;
            worst = Mathf.Max(worst, mean - lowest);
        }
        return worst;
    }

    /// <summary>Writes the per-cell profile the #186 diagnosis reads: the reach slope the model actually runs on, the mix the valley
    /// hands it, what it laid and how coarse, and both running-mean climbs.</summary>
    private static void WriteGrainProfile(string file, List<int> cells, int[] receiver, float[] filled, float[] deposit, float[] grain,
        float[] supply, float climb, float relative, float tolerance)
    {
        int n = cells.Count;
        System.IO.File.WriteAllText(file,
            $"climb {climb:F3}  supply-relative {relative:F3}  tol {tolerance:F2}\n" +
            " x  reachSlope  supply   deposit    grain\n" +
            string.Join("\n", System.Linq.Enumerable.Select(cells, x =>
                $"{x,2}  {Hydraulics.ReachSlope(x, receiver, filled, n),9:F4}  {supply[x],6:F3}  {deposit[x],8:F5}  " +
                $"{(deposit[x] > 0f ? grain[x].ToString("F3") : "  -  ")}")));
    }

    /// <summary>
    /// C2 (#186): the rule invariant 9 (the bed must not coarsen downstream) rests on - a river handed the same mix of sediment all the
    /// way down lays a bed that stays fine or fines further, because the coarse classes drop out first (gravel falls at 4 times sand's
    /// speed and fines at a quarter, Sediment.cs:105-107, so its settling length is 4x shorter and 16x longer: Sediment.Grains.cs:125-126)
    /// and the fines are carried to the mouth. Fixture: a straight aggrading channel over ground dropping 0.01 m per cell everywhere, so
    /// the reach slope the model walks on and the mix the valley hands it (Sediment.SupplyGrain) are the same at every cell - there is
    /// nothing downstream that could make the bed coarsen. Measured (grainfix-uniform-reach-probe.txt): the reach slope is 0.0100 and
    /// the supply mix 0.215 at every cell, the bed lays grain 0.301 at x=1 and fines every cell after it to 0.291 at the mouth; the
    /// running mean climbs 0.000 (0.001 against the supply), well under the 0.15 tolerance. So a uniform aggrading reach is NOT what
    /// fails on maps - the model sorts correctly when nothing changes under it. The map signature is a reach that steepens, below.
    /// </summary>
    [Fact]
    public void AnAggradingChannelOnAUniformReachFinesItsBedDownstream()
    {
        const int n = 26;
        var drop = new float[n];
        for (int x = 0; x < n; x++)
            drop[x] = 0.01f;
        AggradingReach(n, drop, out List<int> cells, out int[] receiver, out float[] filled, out float[] discharge,
            out float[] deposit, out float[] grain, out SedimentSettings p);

        float tolerance = new SedimentSettings().coarsenTolerance;
        float climb = GrainLoads.WorstDownstreamCoarsening(cells, grain, deposit);
        float[] supply = ValleySupply(n, receiver, filled, p);
        WriteGrainProfile("grainfix-uniform-reach-probe.txt", cells, receiver, filled, deposit, grain, supply, climb,
            WorstSupplyRelativeClimb(cells, grain, deposit, supply), tolerance);

        // 1. The reach must lay a bed in its head, or the running mean starts nowhere and the fixture proves nothing.
        Assert.True(deposit[5] > 0f && grain[5] < 0.45f,
            $"the aggrading head must lay a bed of the mix it is handed (supply {supply[5]:F2}): laid {deposit[5]:F4} m of grain " +
            $"{grain[5]:F2}");
        // 2. And that bed must not coarsen anywhere on the way to the mouth.
        Assert.True(climb <= tolerance,
            $"a river handed the same mix all the way down must not coarsen its bed: measured a running-mean climb of {climb:F3} " +
            $"over the tolerance {tolerance:F2} (grain " +
            $"{string.Join(" ", System.Linq.Enumerable.Select(cells, x => deposit[x] > 0f ? grain[x].ToString("F2") : "-"))})");
    }

    /// <summary>
    /// C2 (#186): the map's failure signature, reproduced. The channels invariant 9 (the bed must not coarsen downstream) flags
    /// (f1 ch131, f3 ch52, f8 ch4 in battery mcp-20261110-011823) read fine in the head, then gravel, then fines, with no tributary
    /// near the climb. The fixture is the same river over ground that steepens: 0.01 m per cell to x=9, 0.20 m per cell at x=10..13,
    /// 0.01 below. Measured (grainfix-aggrading-break-probe.txt): the head lays grain 0.30, the bed jumps to gravel (0.80) at x=7 and
    /// stays coarse to x=10, then fines to 0.63 at the mouth - a climb of 0.293, which the check flags. It is not a break in the
    /// ground at x=7: the slope the model runs on is the reach slope over the next five cells (Hydraulics.TransportSteps = 5,
    /// Hydraulics.cs:23,63-74), which already sees the steep stretch from x=6 (0.048) and reaches 0.086 at x=7, and the mix the valley
    /// hands the river follows that slope (0.215 at x=5, 0.560 at x=7).
    ///
    /// This test pins the MODEL bug, not a legitimate process. Measured against the mix it is handed at each cell the river still
    /// lays a bed that coarsens (supply-relative climb 0.125 with real fall speeds before L19, 0.086 after it, 0.069 since issue 422, under the 0.15 tolerance; at x=7 the bed is 0.80
    /// against a mix of 0.560), so "the valley steepened under it" does not explain it. The cause is in the scour: over loose alluvium the flow takes up as
    /// much as its capacity allows (Sediment.Grains.cs:277-278, capacity proportional to slope, :262) and the mix it takes is graded
    /// by slope alone (:279), but what it can keep is decided by its speed (GrainLoads.Excess, :100-117). On the steep stretch the
    /// slope says gravel and the speed (1.2 m/s) cannot move gravel, so the river digs coarse material out of the valley and drops it
    /// again on the same cell. Load arriving from the world map is graded by that same speed (Sediment.EntryMix, :136-153, used at
    /// :282-284); the scour is not (:288 uses the raw mix) - one rule, two definitions. The fix must grade the scoured mix by
    /// competence too; when it does, asserts 2, 4 and 5 below flip and this test becomes the one that a lone river fines even where
    /// its reach steepens.
    ///
    /// L19 (line numbers above are from before it): the fixture hands its loose alluvium to the walk as beach sand (the sand
    /// parameter). Since L19 that loose-sand top-up is booked all to the sand class (a grain keeps its size when it is picked up);
    /// only the bed erosion still takes the slope-graded mix. That is why the supply-relative excess fell from 0.125 to 0.086.
    /// </summary>
    [Fact]
    public void AnAggradingChannelCoarsensItsBedWhereTheReachSteepens()
    {
        const int n = 26;
        var drop = new float[n];
        for (int x = 0; x < n; x++)
            drop[x] = x < 10 ? 0.01f : x < 14 ? 0.20f : 0.01f;
        AggradingReach(n, drop, out List<int> cells, out int[] receiver, out float[] filled, out float[] discharge,
            out float[] deposit, out float[] grain, out SedimentSettings p);

        float tolerance = new SedimentSettings().coarsenTolerance;
        float climb = GrainLoads.WorstDownstreamCoarsening(cells, grain, deposit);
        float[] supply = ValleySupply(n, receiver, filled, p);
        float relative = WorstSupplyRelativeClimb(cells, grain, deposit, supply);
        WriteGrainProfile("grainfix-aggrading-break-probe.txt", cells, receiver, filled, deposit, grain, supply, climb, relative,
            tolerance);

        // 1. The head lays fines, so the climb is a climb and not the running mean starting at the gravel.
        Assert.True(deposit[5] > 0f && grain[5] < 0.45f,
            $"the aggrading head must lay fines: at x=5 laid {deposit[5]:F4} m of grain {grain[5]:F2}");
        int coarsest = 0;
        for (int x = 1; x < n; x++)
            if (deposit[x] > 0f && grain[x] > grain[coarsest])
                coarsest = x;
        // 2. The bed coarsens exactly where the model's reach slope has risen: the scour is graded by slope, not by speed.
        float headSlope = Hydraulics.ReachSlope(5, receiver, filled, n);
        Assert.True(grain[coarsest] > grain[5] + 0.15f && Hydraulics.ReachSlope(coarsest, receiver, filled, n) > 3f * headSlope,
            $"the coarse bed must sit where the model's reach slope has risen, not on the uniform head: grain {grain[coarsest]:F2} " +
            $"at x={coarsest} (reach slope {Hydraulics.ReachSlope(coarsest, receiver, filled, n):F4}) against {grain[5]:F2} at x=5 " +
            $"(reach slope {headSlope:F4})");
        // 3. Below the steep stretch the bed fines again.
        Assert.True(grain[n - 2] < grain[coarsest] - 0.05f,
            $"the bed must fine from the steep stretch to the mouth: {grain[coarsest]:F2} at x={coarsest} against " +
            $"{grain[n - 2]:F2} at x={n - 2}");
        // 4. The check as written flags it: the map failure, reproduced in a fixture.
        Assert.True(climb > tolerance,
            $"this fixture must reproduce the map failure (invariant 9 flagging a bed the slope-graded scour coarsened): measured a " +
            $"climb of {climb:F3} against the tolerance {tolerance:F2}");
        // 5. And it is the river, not the valley: somewhere on the steep stretch the bed is coarser than the mix handed at the same
        // cell. (Layer 14 review: with the threshold of motion on, the scour is graded per class by the bed stress, and the bed at the
        // steepest cells, x=9 and 10, is now finer than the mix there (0.80 against 0.85); the bed at x=7 is still 0.80 against a
        // mix of 0.56, so the bug is still here, at the head of the steep stretch. The cell is found by the largest excess over the
        // mix, not by the coarsest grain, which ties at 0.80 over x=7..9.)
        int worstExcessAt = 0;
        for (int x = 1; x < n; x++)
            if (deposit[x] > 0f && grain[x] - supply[x] > grain[worstExcessAt] - supply[worstExcessAt])
                worstExcessAt = x;
        Assert.True(grain[worstExcessAt] > supply[worstExcessAt] + tolerance,
            $"the bug this pins: laid {grain[worstExcessAt]:F2} at x={worstExcessAt} against a mix of {supply[worstExcessAt]:F2}");
        // The excess also grows downstream. With real fall speeds it measures 0.125, under the tolerance (0.197, over it, with the
        // former relative fall speeds); pinned so that a change in the model shows up here. L19: the fixture walks over loose sand
        // the whole way, and the sand the flow takes up there is now booked as the sand class (a grain keeps its size when picked up),
        // not with the valley's mix, so the excess fell from 0.125 to 0.086; asserts 1-5 above are unchanged. Same band width (0.03).
        // Issue 422 (owner, 2026-12-28): the bed supplies only water with room for more, so the loaded river digs less slope-graded
        // gravel on the steep stretch and the excess fell from 0.086 to 0.069. Same band width.
        Assert.InRange(relative, 0.054f, 0.084f);
    }

    /// <summary>
    /// Invariant 9 ignores the thin lag at the edge of a bar (#186): 5 cm of fines laid just before 3 m of gravel starts the running
    /// mean 0.3 below the bar and reads as coarsening (measured on f1 ch131). With the share floor the same river passes; a real
    /// coarsening between thick deposits still fails.
    /// </summary>
    [Fact]
    public void InvariantNineIgnoresAThinLagButNotRealCoarsening()
    {
        var cells = new List<int> { 0, 1, 2, 3, 4, 5 };
        var deposit = new float[] { 0.05f, 0.2f, 3f, 3f, 3f, 3f };
        var grain = new float[] { 0.30f, 0.60f, 0.70f, 0.70f, 0.68f, 0.66f };
        float tol = new SedimentSettings().coarsenTolerance, share = new SedimentSettings().minDepositShare;
        Assert.True(GrainLoads.WorstDownstreamCoarsening(cells, grain, deposit) > tol, "without the floor the thin lag starts the mean low");
        Assert.True(GrainLoads.WorstDownstreamCoarsening(cells, grain, deposit, null, out _, share) <= tol, "with the floor the river fines");
        // Real coarsening between thick deposits still fails.
        var thick = new float[] { 3f, 3f, 3f, 3f, 3f, 3f };
        var coarsening = new float[] { 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f };
        Assert.True(GrainLoads.WorstDownstreamCoarsening(cells, coarsening, thick, null, out _, share) > tol);
    }

    /// <summary>A gap of five cells with no deposit ends the depositional reach for invariant 9 (#186): the gravel bar laid after the gap
    /// is a new bar, not the same river coarsening; the same coarsening with no gap still fails.</summary>
    [Fact]
    public void InvariantNineMeasuresTheBarAfterADepositionGapOnItsOwn()
    {
        const int n = 14;
        var cells = new List<int>();
        var deposit = new float[n];
        var grain = new float[n];
        for (int x = 0; x < n; x++)
        {
            cells.Add(x);
            bool gap = x >= 4 && x < 9;
            deposit[x] = gap ? 0f : 3f;
            grain[x] = x < 4 ? 0.2f : 0.6f;
        }
        var s = new SedimentSettings();
        Assert.True(GrainLoads.WorstDownstreamCoarsening(cells, grain, deposit, null, out _, s.minDepositShare, s.depositGapCells) <= s.coarsenTolerance);
        Assert.True(GrainLoads.WorstDownstreamCoarsening(cells, grain, deposit, null, out _, s.minDepositShare, 0) > s.coarsenTolerance);
    }
    /// <summary>
    /// Overbank floods (we-8, #275 #186): the share a flood leaves on one cell's floodplain is floodShare x (1 - exp(-w A / Q)):
    /// between 0 and floodShare, 0 when floodShare is 0, more with more floodable ground, less with more water passing.
    /// </summary>
    [Fact]
    public void TheFloodShareLiesBetweenNoneAndFloodShareAndFollowsAreaAndDischarge()
    {
        const float w = 0.00078f;
        foreach (float floodShare in new[] { 0.25f, 0.5f, 1f })
        {
            foreach (float area in new[] { 0f, 10f, 1000f, 1e7f })
            {
                foreach (float q in new[] { 0.1f, 1f, 100f })
                {
                    float share = GrainLoads.OverbankShare(floodShare, w, area, q);
                    Assert.InRange(share, 0f, floodShare);
                    Assert.Equal(0f, GrainLoads.OverbankShare(0f, w, area, q));
                }
            }
            Assert.True(GrainLoads.OverbankShare(floodShare, w, 200f, 2f) > GrainLoads.OverbankShare(floodShare, w, 50f, 2f), "more floodable ground keeps more");
            Assert.True(GrainLoads.OverbankShare(floodShare, w, 200f, 20f) < GrainLoads.OverbankShare(floodShare, w, 200f, 2f), "more water passing keeps less");
        }
    }

    /// <summary>
    /// Overbank floods keep the books: every class's supply is what the channel dropped plus what floods left plus what left at the
    /// network's end; only grains the river holds in suspension flood (a creek this small: the fines); the spread lays them (offered = laid + trace + sea + lake + exit + unplaced + washload).
    /// </summary>
    [Fact]
    public void FloodsKeepTheSedimentBooks()
    {
        var channel = new Channel(true);
        var p = Classes();
        p.floodShare = 1f;
        p.minThickness = 0f;
        GrainLoads grains = channel.Grains(p);
        grains.Floods(channel.Filled, channel.Width, null, SizeZ);
        channel.Deposits(p, grains, out float[] deposit, out float[] grain, out float total, out _, out float eroded, out float exits);
        int fines = grains.Count - 1;
        Assert.True(grains.Overbanked[fines] > 0f, "the fines flood");
        for (int k = 0; k < fines; k++)
            Assert.Equal(0f, grains.Overbanked[k]);
        Assert.Equal(grains.Overbanked[fines], Sum(grains.Overbank[fines]), 3);
        for (int k = 0; k < grains.Count; k++)
        {
            AssertClose(grains.Supplied[k], grains.Deposited[k] + grains.Overbanked[k] + grains.Exits[k], $"class {k} books with floods");
            Assert.Equal(grains.Deposited[k], Sum(grains.Deposit[k]), 3);
        }
        AssertClose(eroded, total + grains.Overbanked[fines] + exits, "the walk's total books with floods");
        var ledger = new DepositLedger();
        LayTotals totals = Sediment.Spread(channel.Cells, channel.Receiver, null, deposit, grain, channel.Width, channel.Filled, channel.Filled, SizeX, SizeZ, p,
            ledger, out float[] alluvium, out float[] grainSize, channel.Discharge, channel.BaseLevel, grains: grains);
        AssertClose((total + grains.Overbanked[fines]) * ledger.Kappa, totals.Offered, "the spread is offered the flood mud too");
        AssertClose(totals.Offered, totals.Laid + totals.Sea + totals.Lake + totals.Exit + totals.Unplaced + totals.Washload, "offered = laid + sea + lake + exit + unplaced + washload");
        // Ground beside the channel (off its row): the same channel with floodShare 0 is the baseline, so the flood mud (not the ordinary
        // spread) is what makes the ground finer or adds ground.
        float finest = FinestBesideTheChannel(alluvium, grainSize);
        var dry = Classes();
        dry.floodShare = 0f;
        dry.minThickness = 0f;
        var dryChannel = new Channel(true);
        GrainLoads dryGrains = dryChannel.Grains(dry);
        dryGrains.Floods(dryChannel.Filled, dryChannel.Width, null, SizeZ);
        dryChannel.Deposits(dry, dryGrains, out float[] dryDeposit, out float[] dryGrain, out _, out _, out _, out _);
        Sediment.Spread(dryChannel.Cells, dryChannel.Receiver, null, dryDeposit, dryGrain, dryChannel.Width, dryChannel.Filled, dryChannel.Filled, SizeX, SizeZ, dry,
            new DepositLedger(), out float[] dryAlluvium, out float[] dryGrainSize, dryChannel.Discharge, dryChannel.BaseLevel, grains: dryGrains);
        Assert.True(finest < FinestBesideTheChannel(dryAlluvium, dryGrainSize) || Sum(alluvium) > Sum(dryAlluvium),
            "flood mud makes the ground beside the channel finer or thicker than the same channel without floods");
    }

    /// <summary>The finest grain index of ground off the channel's row that carries alluvium (1 when there is none).</summary>
    private static float FinestBesideTheChannel(float[] alluvium, float[] grainSize)
    {
        float finest = 1f;
        for (int i = 0; i < alluvium.Length; i++)
        {
            if (i / SizeX != Row && alluvium[i] > 0f)
                finest = Math.Min(finest, grainSize[i]);
        }
        return finest;
    }

    /// <summary>
    /// The ground a river cell floods: none under still water or above the height floods build to, half where one side of the river is
    /// high, and connected: ground behind a ridge is not reached however low it lies.
    /// </summary>
    [Fact]
    public void TheFloodedAreaFollowsTheGroundTheWaterCanReach()
    {
        int mid = Row * SizeX + SizeX / 2;
        var level = new float[SizeX * SizeZ];
        int reached = 0;
        float Area(float[] ground, bool[] still)
        {
            var channel = new Channel(false);
            Array.Copy(level, channel.Filled, level.Length);
            var p = Classes();
            GrainLoads grains = channel.Grains(p);
            grains.Floods(ground, channel.Width, null, SizeZ);
            grains.PrepareFloods(channel.Cells, channel.Receiver, channel.Filled, null, SizeX);
            grains.Plains.Carries(mid, k => 1f);
            var network = new bool[SizeX * SizeZ];
            foreach (int c in channel.Cells)
                network[c] = true;
            // Each cell counts by the share of the grain still in the water over it, so on open ground the area is that sum.
            float inWater = 0f;
            foreach ((_, float fromBank) in grains.Plains.Beside(mid))
                inWater += grains.Plains.Thins(mid, p.grains.Count - 1, fromBank);
            reached = grains.Plains.Beside(mid).Count;
            float area = grains.FloodedArea(mid, p.grains.Count - 1, 0f, network, still);
            Assert.True(still != null || Math.Abs(area - inWater) < 1e-4f, $"area {area}, grain in the water {inWater}");
            return area;
        }
        float[] Ground(Func<int, float> byRow)
        {
            var ground = new float[SizeX * SizeZ];
            for (int i = 0; i < ground.Length; i++)
                ground[i] = byRow(i / SizeX);
            return ground;
        }
        float flat = Area(Ground(_ => 0f), null);
        Assert.Equal(SizeZ - 3, reached); // its own column, less the river's bed
        Assert.InRange(flat, 1f, reached);
        Assert.Equal(0f, Area(Ground(z => z == Row ? 0f : 50f), null));
        // One side high: half the ground, under deeper floods (the same water over a narrower plain), so the grain gets a little farther.
        Assert.InRange(Area(Ground(z => z < Row ? 50f : 0f), null), flat / 2f, 0.75f * flat);
        Assert.Equal((SizeZ - 3) / 2, reached);
        Area(Ground(z => z == Row + 2 ? 50f : 0f), null);
        Assert.Equal((SizeZ - 3) / 2, reached); // none of the ground behind a ridge
        var still = new bool[SizeX * SizeZ];
        Array.Fill(still, true);
        Assert.Equal(0f, Area(Ground(_ => 0f), still));
    }

    /// <summary>Overbank floods with floodShare 0 give exactly the grain path without floods: every array and total, and the layers.</summary>
    [Fact]
    public void FloodShareZeroIsTheGrainPathWithoutFloods()
    {
        var channel = new Channel(true);
        var p = Classes();
        p.floodShare = 0f;
        GrainLoads plain = channel.Grains(p), flooded = channel.Grains(p);
        flooded.Floods(channel.Filled, channel.Width, null, SizeZ);
        channel.Deposits(p, plain, out float[] d0, out float[] g0, out float t0, out float b0, out float e0, out float x0);
        channel.Deposits(p, flooded, out float[] d1, out float[] g1, out float t1, out float b1, out float e1, out float x1);
        Assert.Equal(d0, d1);
        Assert.Equal(g0, g1);
        Assert.Equal(t0, t1);
        Assert.Equal(b0, b1);
        Assert.Equal(e0, e1);
        Assert.Equal(x0, x1);
        Assert.Null(flooded.Overbank);
        for (int k = 0; k < plain.Count; k++)
        {
            Assert.Equal(plain.Deposit[k], flooded.Deposit[k]);
            Assert.Equal(plain.Exits[k], flooded.Exits[k]);
            Assert.Equal(0f, flooded.Overbanked[k]);
        }
        Sediment.Spread(channel.Cells, channel.Receiver, null, d0, g0, channel.Width, channel.Filled, channel.Filled, SizeX, SizeZ, p, new DepositLedger(),
            out float[] a0, out float[] s0, channel.Discharge, channel.BaseLevel, grains: plain);
        Sediment.Spread(channel.Cells, channel.Receiver, null, d1, g1, channel.Width, channel.Filled, channel.Filled, SizeX, SizeZ, p, new DepositLedger(),
            out float[] a1, out float[] s1, channel.Discharge, channel.BaseLevel, grains: flooded);
        Assert.Equal(a0, a1);
        Assert.Equal(s0, s1);
    }

    // grain-6 (#186): the grain loads are the only sediment path, so the walk and the spread refuse to run without them.

    [Fact]
    public void TheDeletedOneLoadSwitchesAreNotSettingsAnyMore()
    {
        foreach (string gone in new[] { "settleShare", "grainClasses", "settlingLength", "jetClasses", "finingWidths", "jetSettleWidths", "jetReachLengths" })
            Assert.Null(typeof(SedimentSettings).GetField(gone));
    }

    [Fact]
    public void TheDepositWalkRefusesToRunWithoutGrainLoads()
    {
        var channel = new Channel(true);
        Assert.Throws<ArgumentNullException>(() => channel.Deposits(new SedimentSettings(), null, out _, out _, out _, out _, out _, out _));
    }

    [Fact]
    public void TheSpreadRefusesLoadsThatNoDepositWalkFilled()
    {
        var channel = new Channel(true);
        var p = Classes();
        var none = new float[SizeX * SizeZ];
        Assert.Throws<ArgumentException>(() => Sediment.Spread(channel.Cells, channel.Receiver, null, none, none, channel.Width, channel.Filled, channel.Filled,
            SizeX, SizeZ, p, new DepositLedger(), out _, out _));
        Assert.Throws<ArgumentException>(() => Sediment.Spread(channel.Cells, channel.Receiver, null, none, none, channel.Width, channel.Filled, channel.Filled,
            SizeX, SizeZ, p, new DepositLedger(), out _, out _, grains: channel.Grains(p)));
    }

    [Fact]
    public void CreateGivesLoadsForAnyValidTableAndRefusesAnEmptyOne()
    {
        var channel = new Channel(false);
        var p = Classes();
        GrainLoads grains = GrainLoads.Create(p, 0.035f, channel.Cells, channel.Receiver, null, null, channel.Discharge, channel.Filled, channel.Depth, SizeX);
        Assert.NotNull(grains);
        Assert.Equal(p.grains.Count, grains.Count);
        var empty = new SedimentSettings { grains = new List<GrainClass>() };
        Assert.Throws<ArgumentException>(() =>
            GrainLoads.Create(empty, 0.035f, channel.Cells, channel.Receiver, null, null, channel.Discharge, channel.Filled, channel.Depth, SizeX));
    }

    [Fact]
    public void ARiverEndingInlandLaysEverythingItOfferedAndLosesNoWashload()
    {
        var channel = new Channel(false);
        var p = Classes();
        p.minThickness = 0f;
        GrainLoads grains = channel.Grains(p);
        channel.Deposits(p, grains, out float[] deposit, out float[] grain, out _, out _, out _, out _);
        LayTotals totals = Sediment.Spread(channel.Cells, channel.Receiver, null, deposit, grain, channel.Width, channel.Filled, channel.Filled, SizeX, SizeZ, p,
            new DepositLedger(), out _, out _, channel.Discharge, channel.BaseLevel, grains: grains);
        Assert.True(totals.Offered > 0f);
        Assert.Equal(0f, totals.Washload);
        Assert.Equal(totals.Offered, totals.Laid + totals.Sea + totals.Lake + totals.Exit + totals.Unplaced, 2);
    }

    [Fact]
    public void FloodsKeepTheSedimentBooksOnARiverEndingInland()
    {
        var channel = new Channel(false);
        var p = Classes();
        GrainLoads grains = channel.Grains(p);
        grains.Floods(channel.Filled, channel.Width, null, SizeZ);
        channel.Deposits(p, grains, out _, out _, out _, out _, out float eroded, out float exits);
        int fines = grains.Count - 1;
        Assert.True(grains.Overbanked[fines] > 0f, "the fines flood");
        float supplied = 0f, flooded = 0f;
        for (int k = 0; k < grains.Count; k++)
        {
            Assert.Equal(grains.Supplied[k], grains.Deposited[k] + grains.Overbanked[k] + grains.Exits[k], 2);
            supplied += grains.Supplied[k];
            flooded += grains.Overbanked[k];
        }
        Assert.Equal(eroded, supplied, 2);
        Assert.True(exits >= 0f && flooded > 0f);
    }
}

/// <summary>
/// Pins <see cref="Principles.SedimentTransport.ClassShareFloat"/>, extracted verbatim from the share line of
/// GrainLoads.Excess (Sediment.Grains.cs:114, issue #262). The expected values are hand-computed from the same
/// single-precision expression; any change to one must show up against the other.
/// </summary>
public class ClassShareFloatTests
{
    [Fact]
    public void HandComputedShares()
    {
        // 0.25 * 3 / 6 = 0.125 of a usable capacity of 2 * 0.5 = 1 -> 0.125.
        Assert.Equal(0.125f, Principles.SedimentTransport.ClassShareFloat(2f, 0.5f, 0.25f, 3f, 6f));
        // A class as competent as the best one, carrying half the competence-weighted load (1 * 2 / 4), gets half the capacity.
        Assert.Equal(0.5f, Principles.SedimentTransport.ClassShareFloat(1f, 1f, 1f, 2f, 4f), 6);
        // No competence, no share; no load, no share.
        Assert.Equal(0f, Principles.SedimentTransport.ClassShareFloat(1f, 1f, 0f, 2f, 4f));
        Assert.Equal(0f, Principles.SedimentTransport.ClassShareFloat(1f, 1f, 0.5f, 0f, 4f));
    }

    [Fact]
    public void MatchesTheOldExpressionBitForBit()
    {
        foreach (float capacity in new[] { 0f, 1f, 1.5f, 7.3f })
            foreach (float best in new[] { 0f, 0.3f, 1f })
                foreach (float competence in new[] { 0f, 0.05f, 0.5f, 1f })
                    foreach (float load in new[] { 0f, 0.7f, 3f })
                    {
                        float sum = 0.4f;
                        // The expression as it stood in GrainLoads.Excess before the extraction (Sediment.Grains.cs:114).
                        float old = capacity * best * (competence * load / sum);
                        Assert.Equal(old, Principles.SedimentTransport.ClassShareFloat(capacity, best, competence, load, sum));
                    }
    }
}
