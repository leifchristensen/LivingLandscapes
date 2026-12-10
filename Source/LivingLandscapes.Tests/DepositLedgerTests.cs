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
                out exits, grains: Grains);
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
        // Linearity of the conversion is the point: the room under the flood surface (a cap like maxThickness) is left out.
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
            if (first[i] > 0f && first[i] < p.maxThickness && quarter[i] >= p.minThickness)
                Assert.Equal(first[i] * 0.25f, quarter[i], 4);
        }
    }

    [Fact]
    public void KappaIsTheRealUnitConversionAndTheSameWhateverTheDeposit()
    {
        // Real units (owner 2026-12-10): kappa = e x share x T / (R k M (1 - p) A), with T in seconds. The shipped settings:
        // 0.01 x 1.7e-5 x 11700 yr x 31,557,600 s/yr / (1.65 x 1 x 4000 x 0.6 x 1 m^2) = 15.85 m per budget unit.
        var p = new SedimentSettings();
        double expected = 0.01 * 1.7e-5 * 11700 * 365.25 * 24 * 3600 / (1.65 * 1 * 4000 * 0.6 * 1);
        Assert.Equal(expected, DepositLedger.KappaOf(p), 2);
        Assert.Equal(15.85, DepositLedger.KappaOf(p), 2);
        // A small deposit and a large one convert at the same kappa: nothing is scaled per map or per call. With no cap and no
        // accommodation, every cell of a deposit 1000 times larger is 1000 times thicker (the old per-map scale fixed the 90th
        // percentile at 1 m, so both would have come out the same thickness).
        var channel = new Channel(true);
        var wide = new SedimentSettings { maxThickness = 1e6f, minThickness = 0f, accommodation = false };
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

    [Fact]
    public void ADepositCannotBuildAboveTheFloodSurfaceThatLaidIt()
    {
        // Accommodation: with a flood surface (top) over the ground, the thickness is at most top - ground; the rest is clipped
        // and booked, never lost.
        var p = new SedimentSettings { maxThickness = 100f, minThickness = 0.05f };
        var ledger = new DepositLedger(p);
        float[] raw = { 1f, 1f, 1f, 1f };
        float[] grainSum = { 0.5f, 0.5f, 0.5f, 0.5f };
        float[] ground = { 0f, 0f, 0f, 0f };
        float[] top = { 0.5f, 2f, 1e6f, float.NaN };
        ledger.Lay(raw, grainSum, p, 0f, 4f, out float[] alluvium, out _, out LayTotals totals, top, ground);
        Assert.Equal(0.5f, alluvium[0]);
        Assert.Equal(2f, alluvium[1]);
        Assert.Equal(ledger.Kappa, alluvium[2], 3);
        Assert.Equal(ledger.Kappa, alluvium[3], 3); // no flood surface known: only maxThickness applies
        Assert.Equal(totals.Offered, totals.Laid + totals.Clipped + totals.Unplaced, 2);
    }

    [Fact]
    public void VolumeIsLaidClippedOrUnplacedNeverLost()
    {
        var channel = new Channel(true);
        var p = new SedimentSettings { maxThickness = 0.8f, minThickness = 0.05f };
        channel.Deposits(p, out float[] deposit, out float[] grain, out _, out _, out _, out _);
        LayTotals totals = channel.Spread(deposit, grain, p, new DepositLedger(), out float[] alluvium, out _);
        Assert.Equal(Sum(alluvium), totals.Laid, 3);
        Assert.True(totals.Clipped > 0f, "the thick deposits at the base level are cut at maxThickness");
        Assert.Equal(totals.Offered, totals.Laid + totals.Clipped + totals.Unplaced, 2);
    }

    [Fact]
    public void ADepositWithNoGroundToSettleOnIsBookedAsUnplaced()
    {
        var channel = new Channel(true);
        var p = new SedimentSettings();
        channel.Deposits(p, out float[] deposit, out float[] grain, out _, out _, out _, out _);
        // Every cell of the map lies far above its channel's water: the floodplain kernel has no ground at all.
        var high = new float[channel.Filled.Length];
        for (int i = 0; i < high.Length; i++)
            high[i] = 100f;
        LayTotals totals = Sediment.Spread(channel.Cells, channel.Receiver, null, deposit, grain, channel.Width, channel.Filled, high, SizeX, SizeZ, p,
            new DepositLedger(), out float[] alluvium, out _, grains: channel.Grains);
        Assert.Equal(0f, Sum(alluvium));
        Assert.True(totals.Unplaced > 0f);
        Assert.Equal(totals.Offered, totals.Unplaced, 3);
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
            out float[] deposit, out float[] grain, out float total, out _, out _, out _, grains: grains);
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
}
