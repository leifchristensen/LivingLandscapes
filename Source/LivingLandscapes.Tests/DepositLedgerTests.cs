using System;
using System.Collections.Generic;
using LivingLandscapes.Geology;
using UnityEngine;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// Step S4 of the hydrology unification (#186): the deposit ledger. Guards: the sediment budget conserves mass (supply =
/// deposited + exits), the same deposit is the same thickness in every call (one kappa), the kernel loses nothing, and the
/// aggradation pass raises the ground by exactly its share of the layer.
/// </summary>
public class DepositLedgerTests
{
    private const int SizeX = 24, SizeZ = 11, Row = 5;

    /// <summary>A channel along one row, falling in a concave profile (so its capacity eases downstream) with a graded river entering at the top.</summary>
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

        /// <summary>The grain loads of the last <see cref="Deposits"/> walk (the spread lays what they hold).</summary>
        public GrainLoads Grains;

        public Channel(bool endsInBaseLevel)
        {
            for (int i = 0; i < Receiver.Length; i++)
            {
                Receiver[i] = -1;
                Width[i] = 2f;
                Speed[i] = 1.2f;
                Depth[i] = 1f;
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

        public void Deposits(SedimentSettings p, out float[] deposit, out float[] grain, out float total, out float atBase, out float eroded, out float exits)
        {
            Grains = new GrainLoads(p, Speed, Depth);
            Sediment.Deposits(Cells, Receiver, Discharge, 1f, Filled, Inflow, null, BaseLevel, SizeX, p, out deposit, out grain, out total, out atBase, out eroded,
                out exits, grains: Grains, gradedSlope: RiverSlopes.InBalance(Receiver, Filled, Inflow, BaseLevel, SizeX));
        }

        public LayTotals Spread(float[] deposit, float[] grain, SedimentSettings p, DepositLedger ledger, out float[] alluvium, out float[] grainSize)
        {
            if (Grains == null)
            {
                // No walk was run: the classes of the given deposit are all one, the middle row of the grain table.
                Grains = new GrainLoads(p, Speed, Depth) { Deposit = new float[p.grains.Count][] };
                for (int k = 0; k < p.grains.Count; k++)
                    Grains.Deposit[k] = k == 1 ? (float[])deposit.Clone() : new float[deposit.Length];
            }
            return Sediment.Spread(Cells, Receiver, null, deposit, grain, Width, Filled, Filled, SizeX, SizeZ, p, ledger, out alluvium, out grainSize, grains: Grains);
        }
    }

    private static float Sum(float[] values)
    {
        float s = 0f;
        foreach (float v in values)
            s += v;
        return s;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SupplyIsDepositsPlusExits(bool endsInBaseLevel)
    {
        var channel = new Channel(endsInBaseLevel);
        channel.Deposits(new SedimentSettings(), out float[] deposit, out _, out float total, out float atBase, out float eroded, out float exits);
        Assert.True(eroded > 0f);
        Assert.True(total > 0f, "the profile eases downstream, so the graded load settles somewhere");
        Assert.Equal(Sum(deposit), total, 3);
        Assert.Equal(eroded, total + exits, 2);
        if (endsInBaseLevel)
        {
            Assert.Equal(0f, exits, 3);
            Assert.True(atBase > 0f);
        }
        else
            Assert.True(exits > 0f, "a channel with no receiver and no base level lets its load leave the map");
    }

    [Fact]
    public void SameDepositIsTheSameThicknessInEveryCall()
    {
        var channel = new Channel(true);
        // Linearity of the conversion is the point: the room under the flood surface (which passes load on) is left out.
        var p = new SedimentSettings { accommodation = false };
        channel.Deposits(p, out float[] deposit, out float[] grain, out _, out _, out _, out _);
        var ledger = new DepositLedger();
        channel.Spread(deposit, grain, p, ledger, out float[] first, out _);
        Assert.Equal(DepositLedger.KappaOf(p), ledger.Kappa);
        float kappa = ledger.Kappa;
        // A second call with the same deposit gives the same thickness, cell for cell.
        channel.Spread(deposit, grain, p, ledger, out float[] again, out _);
        Assert.Equal(first, again);
        // A call with a quarter of the deposit is a quarter of the thickness: nothing is renormalised per call.
        var small = new float[deposit.Length];
        for (int i = 0; i < small.Length; i++)
            small[i] = deposit[i] * 0.25f;
        channel.Spread(small, grain, p, ledger, out float[] quarter, out _);
        Assert.Equal(kappa, ledger.Kappa);
        for (int i = 0; i < first.Length; i++)
        {
            if (first[i] > 0f && quarter[i] >= p.minThickness)
                Assert.Equal(first[i] * 0.25f, quarter[i], 4);
        }
    }

    [Fact]
    public void KappaIsTheRealUnitConversionAndTheSameWhateverTheDeposit()
    {
        // Real units (owner 2026-12-10): kappa = e x share x T / (R k M (1 - p) A), with T in seconds. The shipped settings:
        // Issue 458 (owner 2026-12-31): with the Engelund and Hansen capacity the active share is 4.4e-6.
        Assert.Equal(0.01 * 4.4e-6 * 11700 * 365.25 * 24 * 3600 / (1.65 * 1 * 32400 * 0.6 * 1), DepositLedger.KappaOf(new SedimentSettings()), 4);
        // The settings before it, with the stream-power capacity:
        // 0.01 x 1.7e-5 x 11700 yr x 31,557,600 s/yr / (1.65 x 1 x 4000 x 0.6 x 1 m^2) = 15.85 m per budget unit.
        var p = new SedimentSettings { activeShare = 1.377e-4f };
        double expected = 0.01 * 1.7e-5 * 11700 * 365.25 * 24 * 3600 / (1.65 * 1 * 4000 * 0.6 * 1);
        Assert.Equal(expected, DepositLedger.KappaOf(p), 2);
        Assert.Equal(15.85, DepositLedger.KappaOf(p), 2);
        // Restated 2026-12-25 (issue 395): the water-unit number is 32,400, from the width relation, and the active share 8.1 times
        // larger with it. The line above is the pair as it was (1.7e-5 and 4000): the conversion is the same to the last digit shown.
        Assert.Equal(32400f, p.dischargePerCubicMetre);
        Assert.Equal(LivingLandscapes.Principles.HydraulicGeometry.ModelDischargePerCubicMetre(0.04), p.dischargePerCubicMetre, 6);
        Assert.Equal(0.01 * 1.377e-4 * 11700 * 365.25 * 24 * 3600 / (1.65 * 1 * 32400 * 0.6 * 1), DepositLedger.KappaOf(p), 4);
        Assert.Equal(expected, DepositLedger.KappaOf(p), 4);
        // A small deposit and a large one convert at the same kappa: nothing is scaled per map or per call. With no cap and no
        // accommodation, every cell of a deposit 1000 times larger is 1000 times thicker (the old per-map scale fixed the 90th
        // percentile at 1 m, so both would have come out the same thickness).
        var channel = new Channel(true);
        var wide = new SedimentSettings { minThickness = 0f, accommodation = false };
        channel.Deposits(wide, out float[] deposit, out float[] grain, out _, out _, out _, out _);
        var big = new float[deposit.Length];
        for (int i = 0; i < big.Length; i++)
            big[i] = deposit[i] * 1000f;
        var a = new DepositLedger(wide);
        var b = new DepositLedger(wide);
        channel.Spread(deposit, grain, wide, a, out float[] thin, out _);
        channel.Spread(big, grain, wide, b, out float[] thick, out _);
        Assert.Equal(a.Kappa, b.Kappa);
        int laid = 0;
        for (int i = 0; i < thin.Length; i++)
        {
            if (thin[i] <= 0f)
                continue;
            laid++;
            Assert.Equal(1000.0, thick[i] / thin[i], 2);
        }
        Assert.True(laid > 0, "the fixture must lay something");
    }

    [Fact]
    public void KappaFollowsEachTermOfTheConversion()
    {
        var p = new SedimentSettings();
        float kappa = DepositLedger.KappaOf(p);
        // Linear in the time and the efficiency, inverse in the discharge units and the solid fraction (1 - porosity).
        Assert.Equal(2f * kappa, DepositLedger.KappaOf(new SedimentSettings { accumulationYears = 2f * p.accumulationYears }), 3);
        Assert.Equal(2f * kappa, DepositLedger.KappaOf(new SedimentSettings { transportEfficiency = 2f * p.transportEfficiency }), 3);
        Assert.Equal(0.5f * kappa, DepositLedger.KappaOf(new SedimentSettings { dischargePerCubicMetre = 2f * p.dischargePerCubicMetre }), 3);
        Assert.Equal(kappa * 0.6f / 0.8f, DepositLedger.KappaOf(new SedimentSettings { porosity = 0.2f }), 3);
    }

    /// <summary>The terms of the ledger that say where the offered volume went (L14b: nothing is cut off).</summary>
    private static float Booked(LayTotals t) => t.Laid + t.Sea + t.Lake + t.Exit + t.Washload + t.Unplaced;

    /// <summary>
    /// A flat little map for the bypass (L14b): a channel along <see cref="Row"/> from x = 0, receivers to x + 1, with cells
    /// x &gt;= <paramref name="stillFrom"/> still water (a sea strip to the map's edge, its bed <paramref name="seaDepth"/> below the
    /// water). The channel cells before it have no flood room (bankfull depth 0, so the flood surface is their own water and the
    /// ground). Sand only, deposits as given.
    /// </summary>
    private static LayTotals FlatSpread(int lastCell, int stillFrom, float seaDepth, float width, Dictionary<int, float> sandAt, float[] discharge,
        SedimentSettings p, out float[] alluvium, out float[] natural, out bool[] still) =>
        FlatSpread(lastCell, stillFrom, seaDepth, width, sandAt, discharge, p, out alluvium, out natural, out still, out _);

    /// <summary>
    /// <see cref="FlatSpread(int,int,float,float,Dictionary{int,float},float[],SedimentSettings,out float[],out float[],out bool[])"/>
    /// with ground lowered by <paramref name="lowerBy"/> (cell, metres below the flood surface, so it has that much room) and, when
    /// <paramref name="capacity"/> is given, the walk's drop state on every channel cell: that capacity, no load of its own, so load
    /// carried in is offered to it (L14b review). <paramref name="onGround"/> is every deposit's thickness, traces included.
    /// <paramref name="movingFrom"/>, when given, makes the channel cells before that x seeps (water that does not run; L16).
    /// </summary>
    private static LayTotals FlatSpread(int lastCell, int stillFrom, float seaDepth, float width, Dictionary<int, float> sandAt, float[] discharge,
        SedimentSettings p, out float[] alluvium, out float[] natural, out bool[] still, out float[] onGround, Dictionary<int, float> lowerBy = null,
        float? capacity = null, int? movingFrom = null)
    {
        int n = SizeX * SizeZ;
        var cells = new List<int>();
        var receiver = new int[n];
        var filled = new float[n];
        natural = new float[n];
        var widths = new float[n];
        var speed = new float[n];
        var depth = new float[n];
        still = new bool[n];
        for (int i = 0; i < n; i++)
        {
            receiver[i] = -1;
            widths[i] = width;
            speed[i] = 1.2f;
        }
        for (int x = 0; x <= lastCell; x++)
        {
            int c = Row * SizeX + x;
            cells.Add(c);
            receiver[c] = x < lastCell ? c + 1 : -1;
            if (x >= stillFrom)
            {
                still[c] = true;
                depth[c] = 1f;
            }
        }
        for (int z = 0; z < SizeZ; z++)
        {
            for (int x = stillFrom; x < SizeX; x++)
            {
                still[z * SizeX + x] = true;
                natural[z * SizeX + x] = -seaDepth;
            }
        }
        if (lowerBy != null)
        {
            foreach (KeyValuePair<int, float> low in lowerBy)
                natural[low.Key] = -low.Value;
        }
        var grains = new GrainLoads(p, speed, depth) { Deposit = new float[p.grains.Count][] };
        for (int k = 0; k < p.grains.Count; k++)
            grains.Deposit[k] = new float[n];
        if (capacity != null)
        {
            grains.Walked = new bool[n];
            grains.Slope = new float[n];
            grains.DropCapacity = new float[n];
            grains.DropSlowShare = new float[n];
            grains.DropSlowCap = new float[n];
            grains.DropStep = new float[n];
            grains.DropStill = new bool[n];
            grains.DropThreshold = new bool[n];
            grains.DropLoad = new float[p.grains.Count][];
            for (int k = 0; k < p.grains.Count; k++)
                grains.DropLoad[k] = new float[n];
            foreach (int c in cells)
            {
                grains.Walked[c] = true;
                grains.DropCapacity[c] = capacity.Value;
                grains.DropStep[c] = 1f;
                grains.DropStill[c] = still[c];
            }
        }
        var deposit = new float[n];
        foreach (KeyValuePair<int, float> d in sandAt)
        {
            deposit[d.Key] = d.Value;
            grains.Deposit[1][d.Key] = d.Value;
        }
        bool[] moving = null;
        if (movingFrom != null)
        {
            moving = new bool[n];
            foreach (int c in cells)
                moving[c] = c % SizeX >= movingFrom.Value;
        }
        return Sediment.Spread(cells, receiver, null, deposit, new float[n], widths, filled, natural, SizeX, SizeZ, p, new DepositLedger(p), out alluvium,
            out _, out onGround, discharge, still, grains: grains, moving: moving);
    }

    [Fact]
    public void ASeepPassesItsDropOnToTheChannelItDrainsInto()
    {
        // L16 (owner 2026-12-12, P28): cells x = 0..12 are a seep (water that does not run), x = 13 on a running channel to the map's
        // edge. The seep's walk dropped sand at A (x = 1), whose ground has room. A seep lays nothing: the load travels on with its
        // water, enters the channel at x = 13 (beyond the channel's floodplain reach of A) and is laid or carried off there. The
        // ledger closes with nothing deleted.
        var p = new SedimentSettings { minThickness = 0f };
        int a = Row * SizeX + 1;
        var sand = new Dictionary<int, float> { [a] = 0.01f };
        var room = new Dictionary<int, float>();
        for (int z = 0; z < SizeZ; z++)
        {
            for (int x = 0; x < SizeX; x++)
                room[z * SizeX + x] = 1f;
        }
        LayTotals seep = FlatSpread(SizeX - 1, SizeX, 0f, 2f, sand, null, p, out _, out _, out _, out float[] onGround, room, movingFrom: 13);
        Assert.True(seep.Offered > 0f);
        Assert.Equal(seep.Offered, seep.SeepOffered, 4);
        Assert.Equal(seep.SeepOffered, seep.SeepToChannel, 4);
        Assert.Equal(0f, seep.SeepToStill + seep.SeepToLowPoint + seep.SeepToExit + seep.SeepUnplaced, 6);
        for (int z = 0; z < SizeZ; z++)
        {
            for (int x = 0; x < 5; x++)
                Assert.Equal(0f, onGround[z * SizeX + x]); // nothing laid at the seep, though its ground has room
        }
        Assert.True(seep.Laid > 0f, "the channel lays the seep's load where its water cannot carry it");
        Assert.Equal(seep.Offered, Booked(seep), 4);
        Assert.Equal(seep.Laid, Sum(onGround), 4);
        Assert.Equal(0f, seep.Unplaced, 6);
        // The same drop on running water is laid where it fell.
        FlatSpread(SizeX - 1, SizeX, 0f, 2f, sand, null, p, out _, out _, out _, out float[] running, room);
        Assert.True(running[a] > 0f);
    }

    [Fact]
    public void ASeepThatNeverRunsCarriesItsLoadToWhereItsWaterEnds()
    {
        // L16: a seep all the way to the map's edge (x = 0..23) has no running water to hand its load to: the load goes with the
        // seep's water off the map (exit); one ending inside the map (x = 0..6) leaves it in the low point it ends in (lake).
        var p = new SedimentSettings { minThickness = 0f };
        int a = Row * SizeX + 2;
        var sand = new Dictionary<int, float> { [a] = 0.01f };
        LayTotals toEdge = FlatSpread(SizeX - 1, SizeX, 0f, 2f, sand, null, p, out _, out _, out _, out float[] edgeGround, movingFrom: SizeX);
        Assert.Equal(toEdge.Offered, toEdge.Exit, 4);
        Assert.Equal(toEdge.Offered, toEdge.SeepToExit, 4);
        Assert.Equal(0f, Sum(edgeGround));
        LayTotals inside = FlatSpread(6, SizeX, 0f, 2f, sand, null, p, out _, out _, out _, out _, movingFrom: SizeX);
        Assert.Equal(inside.Offered, inside.Lake, 4);
        Assert.Equal(inside.Offered, inside.SeepToLowPoint, 4);
        Assert.Equal(inside.Offered, Booked(inside), 4);
    }

    [Fact]
    public void ASeepDrainingIntoStillWaterHandsItsLoadToTheStillWater()
    {
        // L16: a seep (x = 0..5) draining into still water (x = 6 on, a sea strip to the map's edge) hands its load to the still
        // water, which lays it by the still-water laws: the result is exactly what the still water lays when the same load is its
        // own deposit, so the seep itself lays nothing.
        var p = new SedimentSettings { minThickness = 0f };
        int a = Row * SizeX + 2, b = Row * SizeX + 6;
        LayTotals t = FlatSpread(6, 6, 0f, 2f, new Dictionary<int, float> { [a] = 0.01f }, null, p, out _, out _, out _, out float[] fromSeep,
            movingFrom: 6);
        LayTotals direct = FlatSpread(6, 6, 0f, 2f, new Dictionary<int, float> { [b] = 0.01f }, null, p, out _, out _, out _, out float[] atStill,
            movingFrom: 6);
        Assert.Equal(t.Offered, t.SeepToStill, 4);
        for (int i = 0; i < fromSeep.Length; i++)
            Assert.Equal(atStill[i], fromSeep[i], 6);
        Assert.Equal(direct.Laid, t.Laid, 4);
        Assert.Equal(t.Offered, Booked(t), 4);
    }

    [Fact]
    public void StillWaterThatDoesNotRunLaysItsOwnDropAsBefore()
    {
        // L16 review: still water is not a seep, even where its water does not run. Before L16 its own drop was deleted with the
        // seeps'; now Spread lays it by the still-water laws, exactly as when no moving mask is given, and nothing is booked as seep.
        var p = new SedimentSettings { minThickness = 0f };
        int b = Row * SizeX + 8;
        var sand = new Dictionary<int, float> { [b] = 0.01f };
        LayTotals notRunning = FlatSpread(SizeX - 1, 6, 0f, 2f, sand, null, p, out _, out _, out _, out float[] withMask, movingFrom: SizeX);
        LayTotals plain = FlatSpread(SizeX - 1, 6, 0f, 2f, sand, null, p, out _, out _, out _, out float[] noMask);
        Assert.True(notRunning.Offered > 0f);
        Assert.Equal(0f, notRunning.SeepOffered);
        for (int i = 0; i < withMask.Length; i++)
            Assert.Equal(noMask[i], withMask[i], 6);
        Assert.Equal(plain.Laid, notRunning.Laid, 4);
        Assert.Equal(notRunning.Offered, Booked(notRunning), 4);
    }

    [Fact]
    public void ACellWithSomeRoomFillsExactlyToItsFloodSurfaceAndPassesTheRestOn()
    {
        // L14b review: cell A (x = 2) lies 2 cm under its flood surface (its own water, bankfull depth 0); the ground around it lies
        // at the surface. A's deposit is far more than 2 cm: A fills exactly to the surface, the ground near it takes nothing, and
        // the rest goes on down the channel to the still water at x = 12 (whose own flood surface, 1 m up, reaches back to x = 4).
        var p = new SedimentSettings { minThickness = 0f };
        int a = Row * SizeX + 2;
        // The still water is 2 m deep (P29: a floor at its surface would have no room under the depth at which a mouth bar stalls), and
        // the channel carries water (discharge), so it enters the sea as a jet: the open sea is no floodplain.
        LayTotals t = FlatSpread(12, 12, 2f, 2f, new Dictionary<int, float> { [a] = 1f }, RowDischarge(), p, out _, out float[] natural, out _,
            out float[] onGround, new Dictionary<int, float> { [a] = 0.02f });
        Assert.Equal(0.02f, onGround[a], 5);
        Assert.Equal(0f, natural[a] + onGround[a], 5); // no higher than the flood surface that laid it
        for (int z = 0; z < SizeZ; z++)
        {
            for (int x = 0; x <= 3; x++)
            {
                int i = z * SizeX + x;
                if (i != a)
                    Assert.Equal(0f, onGround[i]);
            }
        }
        Assert.True(t.RoomCells > 0);
        Assert.True(t.Laid > 0.5f * t.Offered, $"the rest settled downstream: laid {t.Laid} of {t.Offered}, sea {t.Sea}, washload {t.Washload}, exit {t.Exit}, lake {t.Lake}, unplaced {t.Unplaced}");
        Assert.Equal(t.Offered, Booked(t), 2); // float sums of about 16 m3
        Assert.Equal(t.Laid, Sum(onGround), 2);
    }

    [Fact]
    public void LoadCarriedOnSettlesOnlyWhereTheWaterCannotCarryIt()
    {
        // L14b review: A (x = 2) has no room, so its load goes on down a land channel; the ground from x = 11 on, beyond the reach of
        // A's own floodplain kernel (8 cells), has room (1 m below the flood surface). Where the water has spare capacity for it (the walk's capacity, offered the carried load) none settles and it
        // all leaves at the map's edge; where the water has no capacity, the settling law drops the share 1 - exp(-dx / ell) on the
        // first cell with room.
        var p = new SedimentSettings { minThickness = 0f };
        int a = Row * SizeX + 2;
        var room = new Dictionary<int, float>();
        for (int z = 0; z < SizeZ; z++)
        {
            for (int x = 11; x < SizeX; x++)
                room[z * SizeX + x] = 1f;
        }
        var sand = new Dictionary<int, float> { [a] = 0.01f };
        LayTotals competent = FlatSpread(SizeX - 1, SizeX, 0f, 2f, sand, null, p, out _, out _, out _, out float[] carriedOn, room, capacity: 1e6f);
        Assert.Equal(0f, Sum(carriedOn));
        Assert.Equal(competent.Offered, competent.Exit, 4);
        LayTotals choked = FlatSpread(SizeX - 1, SizeX, 0f, 2f, sand, null, p, out _, out _, out _, out float[] settled, room, capacity: 0f);
        Assert.True(Sum(settled) > 0f, "with no capacity the carried load settles where there is room");
        Assert.Equal(choked.Offered, Booked(choked), 4);
        Assert.True(choked.Exit < competent.Exit);
    }

    [Fact]
    public void AChannelEndingInsideTheMapKeepsItsLoadInTheLake()
    {
        // L14b review: a channel with no room that ends inside the map (not at the edge, not in still water) cannot carry its load off
        // the map: it is held in the low point it ends in, booked as lake, not exit.
        var p = new SedimentSettings { minThickness = 0f };
        int a = Row * SizeX + 2;
        LayTotals t = FlatSpread(6, SizeX, 0f, 2f, new Dictionary<int, float> { [a] = 0.01f }, null, p, out _, out _, out _, out _);
        Assert.Equal(0f, t.Exit);
        Assert.Equal(t.Offered, t.Lake, 4);
        Assert.Equal(t.Offered, Booked(t), 4);
    }

    [Fact]
    public void AReachWithNoRoomPassesAllItsLoadToTheNextCell()
    {
        // L14b bypass (P28): cell A's flood surface is at the ground, so it has no room; its whole load goes on to B (still water,
        // where everything settles), and the result is exactly what B lays when the same load is B's own deposit.
        var p = new SedimentSettings { minThickness = 0f };
        int a = Row * SizeX + 5, b = a + 1;
        // B's still water is 2 m deep (P29: a floor at its surface would have no room under the depth at which a mouth bar stalls), and
        // the channel carries water (discharge), so it enters the sea as a jet: the open sea is no floodplain.
        LayTotals passed = FlatSpread(6, 6, 2f, 2f, new Dictionary<int, float> { [a] = 0.01f }, RowDischarge(), p, out float[] fromA, out _, out _);
        LayTotals direct = FlatSpread(6, 6, 2f, 2f, new Dictionary<int, float> { [b] = 0.01f }, RowDischarge(), p, out float[] atB, out _, out _);
        Assert.True(passed.RoomCells > 0, $"A's ground had no room (room cells {passed.RoomCells}, direct {direct.RoomCells})");
        Assert.True(Sum(atB) > 0f, "B has room under its flood surface");
        for (int i = 0; i < fromA.Length; i++)
            Assert.Equal(atB[i], fromA[i], 6);
        Assert.Equal(direct.Laid, passed.Laid, 4);
        Assert.Equal(passed.Offered, Booked(passed), 4);
        Assert.Equal(0f, passed.Exit + passed.Unplaced + passed.Sea + passed.Lake, 6);
    }

    /// <summary>Discharge 10 along <see cref="Row"/>: the fixture channel carries water, so its mouth in still water is a jet.</summary>
    private static float[] RowDischarge()
    {
        var discharge = new float[SizeX * SizeZ];
        for (int x = 0; x < SizeX; x++)
            discharge[Row * SizeX + x] = 10f;
        return discharge;
    }

    private const int PondFromX = 10, PondToX = 14, PondFromZ = 3, PondToZ = 7;
    private const float PondBed = 0.05f;

    /// <summary>
    /// L14c (#302): a channel along <see cref="Row"/> from x = 0 runs into still water enclosed inside the map (x 10..14, z 3..7, its
    /// bed under the water, not touching the map's edge). With <paramref name="outlet"/> the channel leaves the
    /// pond at x = 15 and runs on to the map's edge (x = 23); without it the channel ends in the pond (x = 14 has no receiver: a sink).
    /// The land has no flood room (bankfull depth 0). A large sand deposit at x = 9 overfills the pond. <paramref name="level"/> is
    /// the level the jet fills the pond to (a mouth bar's stall depth under its water); the pond's even bed lies as far under it as it
    /// lay under the old flood surface. With <paramref name="deepCentre"/> the bed is uneven (L14c review): the pond's outer
    /// ring lies <paramref name="shoreRoom"/> metres under the flood surface and its centre <paramref name="deepCentre"/> metres under
    /// it; <paramref name="load"/> is the deposit in budget units.
    /// </summary>
    private static LayTotals PondSpread(bool outlet, out float[] onGround, out float[] natural, out bool[] still, out float level,
        float deepCentre = 0f, float shoreRoom = 0f, float load = 10f)
    {
        var p = new SedimentSettings { minThickness = 0f, activeShare = 1.377e-4f }; // the loads are written for 15.85 m a unit (the share before issue 458)
        // The level the jet fills still water to: the depth at which a mouth bar stalls, below the water (P29; in a lake as in the sea,
        // owner 2026-12-17). It was one flood depth above the water; the beds below keep the room under it they had then.
        float roomBefore = Sediment.FloodStage(Mathf.Max(1f, p.dMin), p) + PondBed;
        level = -Principles.MouthAndShore.BarStagnationDepthFloat(Mathf.Max(1f, p.dMin));
        int n = SizeX * SizeZ, lastCell = outlet ? SizeX - 1 : PondToX;
        var cells = new List<int>();
        var receiver = new int[n];
        var filled = new float[n];
        natural = new float[n];
        var widths = new float[n];
        var speed = new float[n];
        var depth = new float[n];
        var discharge = new float[n];
        still = new bool[n];
        for (int i = 0; i < n; i++)
        {
            receiver[i] = -1;
            widths[i] = 2f;
            speed[i] = 1.2f;
        }
        for (int z = PondFromZ; z <= PondToZ; z++)
        {
            for (int x = PondFromX; x <= PondToX; x++)
            {
                still[z * SizeX + x] = true;
                bool shore = x == PondFromX || x == PondToX || z == PondFromZ || z == PondToZ;
                natural[z * SizeX + x] = deepCentre <= 0f ? level - roomBefore : shore ? level - shoreRoom : level - deepCentre;
                depth[z * SizeX + x] = 1f;
            }
        }
        for (int x = 0; x <= lastCell; x++)
        {
            int c = Row * SizeX + x;
            cells.Add(c);
            receiver[c] = x < lastCell ? c + 1 : -1;
            discharge[c] = 10f;
        }
        var grains = new GrainLoads(p, speed, depth) { Deposit = new float[p.grains.Count][] };
        for (int k = 0; k < p.grains.Count; k++)
            grains.Deposit[k] = new float[n];
        var deposit = new float[n];
        int source = Row * SizeX + PondFromX - 1;
        deposit[source] = load;
        grains.Deposit[1][source] = load;
        return Sediment.Spread(cells, receiver, null, deposit, new float[n], widths, filled, natural, SizeX, SizeZ, p, new DepositLedger(p), out _,
            out _, out onGround, discharge, still, grains: grains);
    }

    [Fact]
    public void AFullPondPassesWhatItCannotHoldOnThroughItsOutlet()
    {
        // L14c (#302; P28 with accommodation): the pond lays the load up to the room under its flood surface; the rest leaves with the
        // water by its outlet (x = 15) and the channel below receives it. None of it is booked as lake.
        LayTotals t = PondSpread(true, out float[] onGround, out float[] natural, out bool[] still, out float level);
        Assert.Equal(0f, t.Lake);
        Assert.True(t.ThroughOutlets > 0f, "the pond had no room for all of it, so some must leave by the outlet");
        Assert.Equal(1, t.OutletRegions);
        Assert.True(t.Exit > 0f, "the channel below the outlet carries the load on to the map's edge");
        for (int i = 0; i < onGround.Length; i++)
        {
            if (still[i])
                Assert.True(natural[i] + onGround[i] <= level + 1e-4f, $"the pond bed at {i} is built above its flood surface");
        }
        Assert.Equal(t.Offered, Booked(t), 3);
        Assert.Equal(0f, t.Unplaced, 6);
    }

    [Fact]
    public void ASinkKeepsOnlyItsRoomAndReportsTheOverfill()
    {
        // L14c (#302): with no outlet (the channel ends in the pond) the pond is a sink. It holds what fits under its flood surface,
        // filled to it; what does not fit is reported as the sink's overfill (lake, by the jet), not passed anywhere. The overfill
        // is exactly what the same pond sends through its outlet when it has one.
        LayTotals sink = PondSpread(false, out float[] onGround, out float[] natural, out bool[] still, out float level);
        LayTotals open = PondSpread(true, out _, out _, out _, out _);
        Assert.True(sink.Lake > 0f, "the overfill is reported");
        Assert.Equal(sink.Lake, sink.LakeByJet, 3);
        Assert.Equal(1, sink.SinkRegions);
        Assert.Equal(0f, sink.ThroughOutlets);
        Assert.Equal(0f, sink.Exit);
        for (int i = 0; i < onGround.Length; i++)
        {
            if (still[i])
                Assert.Equal(level, natural[i] + onGround[i], 3); // the sink is full: it keeps exactly its room
        }
        Assert.Equal(open.ThroughOutlets, sink.Lake, 2);
        Assert.Equal(sink.Offered, Booked(sink), 3);
    }

    [Fact]
    public void AnUnevenPondWithRoomLeftSendsNothingThroughItsOutlet()
    {
        // L14c review (#302; P28 with accommodation): still water fills by room. A pond whose shore ring has almost no room and whose
        // centre is deep (9 cells, 40 m under the flood surface: 360 m of room, more than the 10 units of load at kappa ~16 m) holds
        // all of it. Nothing may leave by the outlet while any cell is below the flood surface: the shallow shore filling up first
        // is not the pond being full.
        LayTotals t = PondSpread(true, out float[] onGround, out float[] natural, out bool[] still, out float level, deepCentre: 40f, shoreRoom: 0.01f);
        Assert.Equal(0f, t.ThroughOutlets);
        Assert.Equal(0, t.OutletRegions);
        Assert.Equal(0f, t.Lake);
        Assert.Equal(0f, t.Exit, 6);
        Assert.Equal(t.Offered, Booked(t), 3);
    }

    [Fact]
    public void AnUnevenSinkFillsEveryCellToItsFloodSurfaceBeforeReportingOverfill()
    {
        // L14c review (#302): an uneven sink (shore ring 0.01 m, centre 5 m under the flood surface: about 45 m of room) offered 6 units (about 95 m) fills
        // every cell, shallow and deep, exactly to the flood surface; only then is the rest reported as the sink's overfill.
        LayTotals sink = PondSpread(false, out float[] onGround, out float[] natural, out bool[] still, out float level, deepCentre: 5f, shoreRoom: 0.01f, load: 6f);
        Assert.True(sink.Lake > 0f, "the overfill is reported");
        for (int i = 0; i < onGround.Length; i++)
        {
            if (still[i])
                Assert.Equal(level, natural[i] + onGround[i], 3);
        }
        Assert.Equal(sink.Offered, Booked(sink), 3);
    }

    [Fact]
    public void AChainEndingAtTheSeaDeliversWhatTheUpperCellsCouldNotHold()
    {
        // L14b bypass (P28): a narrow channel (x = 0..11) with no flood room above a sea strip (x >= 12, 2 m deep, open to the map's
        // edge). The deposits laid upstream find no room on land: all of it travels on and ends in the sea, laid on the sea bed by
        // the jet, or carried on into the open sea or off as washload. None of it is cut off and none is laid on land.
        var p = new SedimentSettings { minThickness = 0f };
        int n = SizeX * SizeZ;
        var discharge = new float[n];
        for (int x = 0; x < SizeX; x++)
            discharge[Row * SizeX + x] = 10f;
        var sand = new Dictionary<int, float> { [Row * SizeX + 2] = 0.02f, [Row * SizeX + 3] = 0.02f, [Row * SizeX + 5] = 0.02f };
        LayTotals t = FlatSpread(SizeX - 1, 12, 2f, 0.25f, sand, discharge, p, out float[] alluvium, out float[] natural, out bool[] still);
        float onLand = 0f;
        for (int i = 0; i < n; i++)
        {
            if (!still[i])
                onLand += alluvium[i];
        }
        Assert.Equal(0f, onLand);
        Assert.True(t.Laid > 0f, "the sea bed takes what the land could not hold");
        Assert.Equal(t.Laid, t.LaidInStillWater, 4);
        Assert.Equal(0f, t.Exit + t.Lake + t.Unplaced, 6);
        Assert.Equal(t.Offered, Booked(t), 4);
        Assert.Equal(0.06f * new DepositLedger(p).Kappa, t.Offered, 3);
    }

    [Fact]
    public void VolumeIsLaidOrCarriedOnNeverLost()
    {
        // With the default settings the fixture's deposits fill the room under the flood surface on some cells; what has no room
        // travels on, and the ledger closes term by term.
        var channel = new Channel(true);
        var p = new SedimentSettings();
        channel.Deposits(p, out float[] deposit, out float[] grain, out _, out _, out _, out _);
        LayTotals totals = channel.Spread(deposit, grain, p, new DepositLedger(), out float[] alluvium, out _);
        Assert.Equal(Sum(alluvium) + totals.Trace, totals.Laid, 3); // the layer shows what is at least minThickness; traces are laid too
        Assert.True(totals.RoomCells > 0, "the thick deposits fill the room under the flood surface somewhere");
        Assert.Equal(totals.Offered, Booked(totals), 2);
        Assert.Equal(0f, totals.Unplaced, 4);
    }

    [Fact]
    public void ADepositWithNoGroundToSettleOnTravelsToTheExit()
    {
        var channel = new Channel(true);
        var p = new SedimentSettings();
        channel.Deposits(p, out float[] deposit, out float[] grain, out _, out _, out _, out _);
        // Every cell of the map lies far above its channel's water: the floodplain kernel has no ground at all, so the load stays in
        // the water down to the channel's end (no still water is given, so that end is the map exit).
        var high = new float[channel.Filled.Length];
        for (int i = 0; i < high.Length; i++)
            high[i] = 100f;
        LayTotals totals = Sediment.Spread(channel.Cells, channel.Receiver, null, deposit, grain, channel.Width, channel.Filled, high, SizeX, SizeZ, p,
            new DepositLedger(), out float[] alluvium, out _, grains: channel.Grains);
        Assert.Equal(0f, Sum(alluvium));
        Assert.True(totals.Exit > 0f);
        Assert.Equal(0f, totals.Unplaced);
        Assert.Equal(totals.Offered, totals.Exit, 3);
    }

    [Fact]
    public void AggradationIsTheShareOfTheLayerSum()
    {
        var channel = new Channel(true);
        var p = new SedimentSettings();
        channel.Deposits(p, out float[] deposit, out float[] grain, out _, out _, out _, out _);
        var ledger = new DepositLedger();
        channel.Spread(deposit, grain, p, ledger, out float[] alluvium, out _);
        float[] rise = ledger.Raise(alluvium, 0.6f, out float volume);
        Assert.Equal(0.6f * Sum(alluvium), volume, 3);
        Assert.Equal(volume, Sum(rise), 3);
        // A second pass accumulates in the ledger's own copy; the layer itself is not touched.
        ledger.Raise(alluvium, 0.6f, out float again);
        Assert.Equal(volume + again, Sum(ledger.Aggraded), 3);
        Assert.Equal(volume + again, ledger.AggradedVolume, 3);
    }

    [Fact]
    public void Raise_with_room_caps_and_books_the_capped_rise()
    {
        // D5 (issue #186): a standing cell cannot rise past its room, and the ledger must book what actually rose, not what was offered.
        var ledger = new DepositLedger();
        float[] alluvium = { 1f, 2f, 4f, 0f };
        float[] room = { 0.2f, 10f, 1.5f, 0f };
        float[] rise = ledger.Raise(alluvium, 0.5f, room, out float volume);
        Assert.Equal(new float[] { 0.2f, 1f, 1.5f, 0f }, rise);
        Assert.Equal(2.7f, volume, 4);
        Assert.Equal(volume, Sum(ledger.Aggraded), 4);
        Assert.Equal(volume, ledger.AggradedVolume, 4);
    }

    [Fact]
    public void Raise_without_room_is_unchanged()
    {
        float[] alluvium = { 1f, 2f, 4f, 0f };
        var capped = new DepositLedger();
        var plain = new DepositLedger();
        float[] rise = capped.Raise(alluvium, 0.5f, null, out float volume);
        float[] asBefore = plain.Raise(alluvium, 0.5f, out float volumeBefore);
        Assert.Equal(asBefore, rise);
        Assert.Equal(volumeBefore, volume, 4);
        Assert.Equal(0.5f * Sum(alluvium), volume, 4);
        Assert.Equal(Sum(asBefore), Sum(plain.Aggraded), 4);
    }

    [Fact]
    public void Raise_with_zero_room_books_nothing()
    {
        var ledger = new DepositLedger();
        float[] alluvium = { 1f, 2f, 4f };
        float[] rise = ledger.Raise(alluvium, 0.5f, new float[3], out float volume);
        Assert.Equal(0f, volume);
        Assert.Equal(0f, Sum(rise));
        Assert.Equal(0f, ledger.AggradedVolume);
        Assert.Equal(0f, Sum(ledger.Aggraded));
    }

    [Fact]
    public void NoDepositsLeaveKappaAtItsConversionWithoutNaN()
    {
        var channel = new Channel(true);
        var p = new SedimentSettings();
        var none = new float[channel.Filled.Length];
        var ledger = new DepositLedger();
        LayTotals totals = channel.Spread(none, none, p, ledger, out float[] alluvium, out float[] grainSize);
        Assert.Equal(DepositLedger.KappaOf(p), ledger.Kappa);
        Assert.False(float.IsNaN(ledger.Kappa));
        Assert.Equal(0f, Sum(alluvium));
        Assert.Equal(0f, Sum(grainSize));
        Assert.Equal(0f, totals.Offered);
    }

    [Fact]
    public void KappaIsTheSameForEveryLedgerOfTheSameSettings()
    {
        // The old per-map kappa (rule R24) depended on the first pass's deposits; the real-unit kappa depends on the settings alone.
        var p = new SedimentSettings();
        Assert.Equal(new DepositLedger(p).Kappa, new DepositLedger().Kappa);
        Assert.Equal(new DepositLedger(p).Kappa, new DepositLedger(new SedimentSettings()).Kappa);
    }

    // D5 measurement (#186, step W1b, measured here instead of on a map because map tests cannot get memory today): does the
    // sediment budget's layer reach standing water at all? The accommodation cap only means something if it does. This runs the
    // two real steps of a feedback pass exactly as TerrainChannels.Feedback.cs:59-68 runs them - Sediment.Deposits, then
    // Sediment.Spread with the BED as the ground the kernel may lay on and lakes NOT marked base level (Feedback.cs:45-49) -
    // over a river falling into a closed flat lake, and measures where the alluvium lands.

    private const int LakeFrom = 12, LakeTo = 17;
    private const float ChannelDepth = 0.5f, MinDepth = 0.5f, StandingTolerance = 0.05f;

    /// <summary>
    /// A river along one row falling into a closed lake (x = <paramref name="LakeFrom"/>..<see cref="LakeTo"/>, no outlet). The
    /// water surface is flat over the lake, so the budget's capacity there is nil (Sediment.cs:178-180: capacity is discharge
    /// times the slope of the water surface) and the load it carried settles. The lake is 1.8 m deep against a channel that is
    /// 0.5 m deep, so <see cref="Standing.Is"/> calls it standing water and the river cells not.
    /// </summary>
    private sealed class LakeProfile
    {
        public readonly List<int> Cells = new List<int>();
        public readonly int[] Receiver = new int[SizeX * SizeZ];
        public readonly float[] Discharge = new float[SizeX * SizeZ];
        public readonly float[] Inflow = new float[SizeX * SizeZ];
        public readonly float[] Width = new float[SizeX * SizeZ];
        public readonly float[] Bed = new float[SizeX * SizeZ];
        public readonly float[] Filled = new float[SizeX * SizeZ];
        public readonly float[] Speed = new float[SizeX * SizeZ], Depth = new float[SizeX * SizeZ];
        public readonly bool[] BaseLevel = new bool[SizeX * SizeZ]; // all false, as in the feedback pass
        public readonly Standing Standing;

        public LakeProfile()
        {
            for (int i = 0; i < Receiver.Length; i++)
            {
                Receiver[i] = -1;
                Width[i] = 2f;
                Speed[i] = 1.2f;
                Depth[i] = 1f;
            }
            float lakeSurface = 14f - 0.7f * (LakeFrom - 1) + ChannelDepth;
            for (int x = 0; x < SizeX; x++)
            {
                int c = Row * SizeX + x;
                Filled[c] = x < LakeFrom ? 14f - 0.7f * x + ChannelDepth : lakeSurface;
                Bed[c] = x < LakeFrom ? Filled[c] - ChannelDepth : Filled[c] - 1.8f;
                Discharge[c] = 10f;
                if (x <= LakeTo)
                {
                    Cells.Add(c);
                    Receiver[c] = x < LakeTo ? c + 1 : -1; // closed: the lake has no outlet
                }
            }
            // The ground beside the row: the same profile, so the kernels see a plain with a trench across it, not a cliff.
            for (int z = 0; z < SizeZ; z++)
            {
                if (z == Row)
                    continue;
                for (int x = 0; x < SizeX; x++)
                {
                    Filled[z * SizeX + x] = Filled[Row * SizeX + x];
                    Bed[z * SizeX + x] = Bed[Row * SizeX + x];
                }
            }
            Inflow[Row * SizeX] = 10f;
            Standing = new Standing(Filled, null, MinDepth, StandingTolerance, 0.5f);
        }

        public bool IsLake(int i) => i / SizeX == Row && i % SizeX >= LakeFrom && i % SizeX <= LakeTo;
    }

    [Fact]
    public void The_budget_lays_its_layer_on_the_standing_water_a_channel_flows_into()
    {
        var lake = new LakeProfile();
        for (int x = LakeFrom; x <= LakeTo; x++)
            Assert.True(lake.Standing.Is(Row * SizeX + x, lake.Bed[Row * SizeX + x], ChannelDepth), $"the lake cell x={x} is not standing water");
        Assert.False(lake.Standing.Is(Row * SizeX + LakeFrom - 1, lake.Bed[Row * SizeX + LakeFrom - 1], ChannelDepth), "the river cell above the lake is standing water");

        var p = new SedimentSettings();
        var grains = new GrainLoads(p, lake.Speed, lake.Depth);
        Sediment.Deposits(lake.Cells, lake.Receiver, lake.Discharge, 1f, lake.Filled, lake.Inflow, null, lake.BaseLevel, SizeX, p,
            out float[] deposit, out float[] grain, out float total, out _, out _, out _, grains: grains, gradedSlope: RiverSlopes.InBalance(lake.Receiver, lake.Filled, lake.Inflow, lake.BaseLevel, SizeX));
        Assert.True(total > 0f, "the river erodes nothing on its fall, so there is no load to follow");

        float supplyInLake = 0f;
        foreach (int c in lake.Cells)
            if (lake.IsLake(c))
                supplyInLake += deposit[c];
        Assert.True(supplyInLake > 0f, "the budget keeps its load in flat water instead of dropping it there");

        // The same Spread call the pass makes (Feedback.cs:67): natural = the bed, still = base level (lakes excluded).
        Sediment.Spread(lake.Cells, lake.Receiver, null, deposit, grain, lake.Width, lake.Filled, lake.Bed, SizeX, SizeZ, p,
            new DepositLedger(), out float[] alluvium, out _, lake.Discharge, lake.BaseLevel, grains: grains);

        float onStanding = 0f, onLakeCells = 0f;
        int standingCells = 0;
        for (int i = 0; i < alluvium.Length; i++)
        {
            if (alluvium[i] <= 0f || !lake.Standing.Is(i, lake.Bed[i], ChannelDepth))
                continue;
            onStanding += alluvium[i];
            standingCells++;
            if (lake.IsLake(i))
                onLakeCells += alluvium[i];
        }
        Assert.True(standingCells > 0 && onStanding > 0f, "the layer lands on no standing cell: a room cap would cap nothing");
        Assert.True(onLakeCells > 0f, "the layer misses the lake cells themselves: only their banks get it");
        // So the room cap of the accommodation pass has something to cap: the budget already delivers to standing water, and no
        // separate delivery step is needed (the map probe of step W1 says the same thing on real maps, with real numbers).
        Assert.True(Sum(alluvium) > onStanding, "nothing is laid outside standing water: the profile is all lake");
    }

    [Fact]
    public void TheAggradationPassesTogetherLayTheLoadOnce()
    {
        // Each pass stands for an even share of the accumulation time, so the passes lay one load between them, however many there are.
        var p = new SedimentSettings();
        float whole = new DepositLedger(p).Metres(2f);
        foreach (int passes in new[] { 1, 3, 7 })
        {
            float sum = 0f, share = new FeedbackSettings { passes = passes }.PassShare;
            for (int i = 0; i < passes; i++)
                sum += new DepositLedger(p, share).Metres(2f);
            Assert.Equal(whole, sum, 3);
        }
        Assert.Equal(0f, new FeedbackSettings { passes = 0 }.PassShare);
    }

    /// <summary>One pass laid on three cells: 4, 2 and 1 budget units of grain 0.8, 0.4 and 0.15; the first cell's own channel laid half of it.</summary>
    private static ChannelDeposit ThreeCells() => new ChannelDeposit
    {
        Raw = new[] { 4f, 2f, 1f }, GrainSum = new[] { 3.2f, 0.8f, 0.15f },
        OwnRaw = new[] { 2f, 2f, 0f }, OwnGrainSum = new[] { 0.8f, 0.8f, 0f },
    };

    [Fact]
    public void TheRecordKeepsWhatThePassesLaidWithItsGrain_AndTheLayersAreReadFromIt()
    {
        // One laying, one record (owner 2026-12-17): the ground rises by what a pass lays, and the alluvium and grain layers are that
        // record. Two equal passes of half the time each lay the whole load between them.
        var p = new SedimentSettings();
        var ledger = new DepositLedger(p);
        var pass = new DepositLedger(p, 0.5f);
        for (int round = 0; round < 2; round++)
        {
            ChannelDeposit laid = ThreeCells();
            var rises = new float[3];
            for (int i = 0; i < 3; i++)
                rises[i] = laid.Raw[i] * pass.Kappa;
            ledger.Keep(rises, laid, pass, new LayTotals { Offered = 7f * pass.Kappa, Laid = 7f * pass.Kappa });
        }
        ledger.Layers(3, p, out float[] alluvium, out float[] grain, out float[] own, out float[] ownGrain);
        Assert.Equal(4f * ledger.Kappa, alluvium[0], 3);
        Assert.Equal(0.8f, grain[0], 4);
        Assert.Equal(0.4f, grain[1], 4);
        Assert.Equal(0.15f, grain[2], 4);
        Assert.Equal(alluvium, ledger.Aggraded);
        // The first cell's own channel laid half of it, of grain 0.4; the third cell's laid none.
        Assert.Equal(alluvium[0] / 2f, own[0], 3);
        Assert.Equal(0.4f, ownGrain[0], 4);
        Assert.Equal(0f, own[2]);
        Assert.Equal(7f * ledger.Kappa, ledger.Totals.Laid, 2);
        Assert.Equal(0f, ledger.Totals.HeldBack, 3);
        Assert.Equal(2, ledger.Passes);
    }

    [Fact]
    public void WhatAPassesCapsHoldBackIsBookedNotLost_AndTheRiseKeepsTheDepositsGrain()
    {
        var p = new SedimentSettings();
        var ledger = new DepositLedger(p);
        ChannelDeposit laid = ThreeCells();
        float k = ledger.Kappa;
        // The first cell may rise by only a quarter of what was laid on it; the third by nothing.
        var rises = new[] { 1f * k, 2f * k, 0f };
        float risen = ledger.Keep(rises, laid, ledger, new LayTotals { Offered = 7f * k, Laid = 7f * k });
        Assert.Equal(3f * k, risen, 3);
        LayTotals t = ledger.Totals;
        Assert.Equal(3f * k, t.Laid, 3);
        Assert.Equal(4f * k, t.HeldBack, 3);
        Assert.Equal(t.Offered, t.Laid + t.HeldBack, 3);
        ledger.Layers(3, p, out float[] alluvium, out float[] grain, out float[] own, out _);
        Assert.Equal(1f * k, alluvium[0], 3);
        Assert.Equal(0.8f, grain[0], 4);     // a quarter of the deposit, the same mix
        Assert.Equal(0.5f * k, own[0], 3);   // and the same own share
        Assert.Equal(0f, alluvium[2]);
        Assert.Equal(0f, grain[2]);
    }

    [Theory]
    [InlineData(6f)]   // more piled up than dug: the rest came in as sand
    [InlineData(4f)]   // less: the rest left with the water
    public void WhatARiverMovesOnItsBedComesOffWhereItDugAndGoesOnTheBarInTheDugUpMix(float bar)
    {
        var p = new SedimentSettings();
        var ledger = new DepositLedger(p);
        // 2 m of gravel, 1 m of fines, nothing, and a cell the river leaves alone.
        var laid = new ChannelDeposit { Raw = new[] { 2f, 1f, 0f, 1f }, GrainSum = new[] { 1.6f, 0.15f, 0f, 0.8f } };
        ledger.Keep(new[] { 2f, 1f, 0f, 1f }, laid, ledger, default);
        const float sand = 0.42f;
        // 1 m off the gravel; 4 m off the fines, 3 of them from the ground below; a bar on the bare cell.
        ledger.Rework(new[] { (0, -1f), (1, -4f), (2, bar) }, sand);
        Assert.Equal(new[] { 1f, 0f, bar, 1f }, ledger.Aggraded);
        Assert.Equal(2f, ledger.BedDugDeposit, 4);
        Assert.Equal(3f, ledger.BedDugGround, 4);
        Assert.Equal(bar - 5f, ledger.BedThroughEnds, 4);
        Assert.Equal(ledger.BedPiled, ledger.BedDugDeposit + ledger.BedDugGround + ledger.BedThroughEnds, 4);
        Assert.Equal(Sum(ledger.Aggraded), ledger.AggradedVolume, 4);
        float dug = 0.8f + 0.15f + 3f * sand, mix = bar > 5f ? (dug + (bar - 5f) * sand) / bar : dug / 5f;
        Assert.Equal(0.8f, ledger.GrainSum[0] / ledger.Aggraded[0], 4);
        Assert.Equal(mix, ledger.GrainSum[2] / ledger.Aggraded[2], 4);
        Assert.Equal(0.8f, ledger.GrainSum[3], 4);
    }

    [Fact]
    public void TheAlluviumLayerLeavesOutTracesButTheRecordKeepsThem()
    {
        var p = new SedimentSettings();
        var ledger = new DepositLedger(p);
        var laid = new ChannelDeposit { Raw = new[] { 1f, 1f }, GrainSum = new[] { 0.4f, 0.4f } };
        ledger.Keep(new[] { p.minThickness * 0.5f, p.minThickness * 2f }, laid, ledger, default);
        ledger.Layers(2, p, out float[] alluvium, out float[] grain, out float[] own, out _);
        Assert.Equal(0f, alluvium[0]);
        Assert.Equal(p.minThickness * 0.5f, ledger.Aggraded[0], 5);
        Assert.Equal(p.minThickness * 2f, alluvium[1], 5);
        Assert.Equal(0.4f, grain[1], 4);
        Assert.Null(own); // no channels recorded
    }

    [Fact]
    public void ADepositThatWouldStandAboveTheBedUpstreamTravelsOnInsteadOfBeingCutOff()
    {
        // A level channel: the cell at x = 2 drops sand, and so much of its kernel falls on the cells below it that they would stand
        // higher than x = 2 itself. With the graded-bed limit on, no channel cell ends above the cell that runs into it, and what did
        // not fit is in the ledger (laid farther on, or carried to the sea): nothing is cut off afterwards.
        var p = new SedimentSettings { minThickness = 0f, accommodation = false };
        int n = SizeX * SizeZ, classes = p.grains.Count;
        var cells = new List<int>();
        var receiver = new int[n];
        var filled = new float[n];
        var width = new float[n];
        var speed = new float[n];
        var depth = new float[n];
        var deposit = new float[n];
        var still = new bool[n];
        for (int i = 0; i < n; i++)
        {
            receiver[i] = -1;
            width[i] = 1f;
            speed[i] = 1f;
            depth[i] = 1f;
            filled[i] = i / SizeX == Row ? 0f : 100f; // only the channel's own row can take deposit
        }
        for (int x = 0; x < SizeX; x++)
        {
            cells.Add(Row * SizeX + x);
            receiver[Row * SizeX + x] = x < SizeX - 1 ? Row * SizeX + x + 1 : -1;
        }
        var grains = new GrainLoads(p, speed, depth) { Deposit = new float[classes][] };
        for (int k = 0; k < classes; k++)
            grains.Deposit[k] = new float[n];
        int a = Row * SizeX + 2;
        grains.Deposit[1][a] = 1f;
        deposit[a] = 1f;
        var ledger = new DepositLedger(p);
        LayTotals free = Sediment.Spread(cells, receiver, null, deposit, new float[n], width, filled, (float[])filled.Clone(), SizeX, SizeZ, p, ledger,
            out _, out _, out float[] loose, grains: grains);
        LayTotals graded = Sediment.Spread(cells, receiver, null, deposit, new float[n], width, filled, (float[])filled.Clone(), SizeX, SizeZ, p, ledger,
            out _, out _, out float[] onGround, grains: grains, gradeBedsNotUnder: still);
        bool looseClimbs = false;
        for (int x = 1; x < SizeX; x++)
        {
            int c = Row * SizeX + x;
            looseClimbs |= loose[c] > loose[c - 1] + 1e-5f;
            Assert.True(onGround[c] <= onGround[c - 1] + 1e-4f, $"the bed at x = {x} stands above the bed upstream: {onGround[c]} over {onGround[c - 1]}");
        }
        Assert.True(looseClimbs, "without the limit the deposit stands above the bed upstream, or the fixture proves nothing");
        Assert.Equal(graded.Offered, Booked(graded), 2);
        Assert.Equal(free.Offered, graded.Offered, 3);
        Assert.Equal(graded.Laid, Sum(onGround), 2);
    }

    [Fact]
    public void WhatALakeBedHasNoRoomForTravelsOnWithTheWater()
    {
        // The channel along the row drops sand at x = 3; the cells at x = 3 and 4 may rise by only 1 cm (a lake bed's room). With the
        // cap given to the spread they take no more than that, and the rest is in the ledger's other terms: nothing is cut off afterwards.
        var p = new SedimentSettings { minThickness = 0f, accommodation = false };
        int n = SizeX * SizeZ, classes = p.grains.Count;
        var cells = new List<int>();
        var receiver = new int[n];
        var filled = new float[n];
        var width = new float[n];
        var speed = new float[n];
        var depth = new float[n];
        var deposit = new float[n];
        var cap = new float[n];
        for (int i = 0; i < n; i++)
        {
            receiver[i] = -1;
            width[i] = 1f;
            speed[i] = 1f;
            depth[i] = 1f;
            filled[i] = i / SizeX == Row ? 0f : 100f;
            cap[i] = float.PositiveInfinity;
        }
        for (int x = 0; x < SizeX; x++)
        {
            cells.Add(Row * SizeX + x);
            receiver[Row * SizeX + x] = x < SizeX - 1 ? Row * SizeX + x + 1 : -1;
        }
        cap[Row * SizeX + 3] = cap[Row * SizeX + 4] = 0.01f;
        var grains = new GrainLoads(p, speed, depth) { Deposit = new float[classes][] };
        for (int k = 0; k < classes; k++)
            grains.Deposit[k] = new float[n];
        int a = Row * SizeX + 3;
        grains.Deposit[1][a] = 1f;
        deposit[a] = 1f;
        var ledger = new DepositLedger(p);
        Sediment.Spread(cells, receiver, null, deposit, new float[n], width, filled, (float[])filled.Clone(), SizeX, SizeZ, p, ledger,
            out _, out _, out float[] free, grains: grains);
        LayTotals t = Sediment.Spread(cells, receiver, null, deposit, new float[n], width, filled, (float[])filled.Clone(), SizeX, SizeZ, p, ledger,
            out _, out _, out float[] onGround, grains: grains, riseCap: cap);
        Assert.True(free[Row * SizeX + 3] > 0.01f, "without the cap the cell takes more than its room, or the fixture proves nothing");
        Assert.Equal(0.01f, onGround[Row * SizeX + 3], 4);
        Assert.True(onGround[Row * SizeX + 4] <= 0.01f + 1e-5f);
        Assert.Equal(t.Offered, Booked(t), 2);
        Assert.Equal(t.Laid, Sum(onGround), 2);
        // The rises a pass would now compute from this laying trim nothing.
        float[] rises = DepositLedger.Rises(onGround, 1f, cap);
        Assert.Equal(Sum(onGround), Sum(rises), 3);
    }
}
