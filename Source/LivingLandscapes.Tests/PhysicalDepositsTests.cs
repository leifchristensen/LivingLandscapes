using System;
using System.Collections.Generic;
using LivingLandscapes.Geology;
using LivingLandscapes.Principles;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// Layer 14 (owner decisions 2026-12-10): deposits in real units. Guards the new shared laws (threshold of motion, bed stress, the
/// grain-size Shields number, flood stage and reach, the unit conversion), how the sediment model uses them, and the rich soil cap.
/// </summary>
public class PhysicalDepositsTests
{
    // ---- Threshold of motion: zero below, continuous above ----

    [Fact]
    public void ExcessShearFactor_IsZeroUpToTheThreshold()
    {
        foreach (double tau in new[] { 0.0, 0.5, 1.0, 9.999, 10.0 })
            Assert.Equal(0.0, SedimentTransport.ExcessShearFactor(tau, 10.0));
        Assert.Equal(0f, SedimentTransport.ExcessShearFactorFloat(10f, 10f));
        Assert.Equal(0f, SedimentTransport.ExcessShearFactorFloat(3f, 10f));
    }

    [Fact]
    public void ExcessShearFactor_RisesContinuouslyFromZeroAboveTheThreshold()
    {
        // Just above the threshold the factor is just above 0 (no jump), it grows with the stress, and tends to 1.
        Assert.InRange(SedimentTransport.ExcessShearFactor(10.0 + 1e-6, 10.0), 0.0, 1e-6);
        double previous = 0;
        for (double tau = 10.5; tau < 1000; tau *= 1.5)
        {
            double f = SedimentTransport.ExcessShearFactor(tau, 10.0);
            Assert.True(f > previous, $"the factor must grow with the stress: {f} at {tau} Pa after {previous}");
            Assert.Equal(1 - 10.0 / tau, f, 12);
            previous = f;
        }
        Assert.True(SedimentTransport.ExcessShearFactor(1e6, 10.0) > 0.9999);
        // A stress that is not a number (a NaN depth) moves nothing.
        Assert.Equal(0.0, SedimentTransport.ExcessShearFactor(double.NaN, 10.0));
        Assert.Equal(0f, SedimentTransport.ExcessShearFactorFloat(float.NaN, 10f));
        // The two sides of a junction: stress scales with the speed squared (tau = rho Cf u^2); a negative ratio counts as 0.
        Assert.Equal(40.0, SedimentTransport.StressAtSpeedRatio(10.0, 2.0), 12);
        Assert.Equal(2.5, SedimentTransport.StressAtSpeedRatio(10.0, 0.5), 12);
        Assert.Equal(0.0, SedimentTransport.StressAtSpeedRatio(10.0, -1.0));
    }

    [Fact]
    public void ExcessShearFactor_NoThresholdIsTheRateAsItWas()
    {
        Assert.Equal(1.0, SedimentTransport.ExcessShearFactor(0.0, 0.0));
        Assert.Equal(1.0, SedimentTransport.ExcessShearFactor(5.0, -1.0));
        Assert.Equal(1f, SedimentTransport.ExcessShearFactorFloat(5f, 0f));
    }

    [Fact]
    public void ExcessShearFactor_FloatTwinMatchesTheLaw()
    {
        foreach (float tauC in new[] { 0.08f, 0.25f, 14.4f })
            foreach (float tau in new[] { 0f, 0.05f, 0.3f, 1.47f, 9.81f, 44f, 300f })
                Assert.Equal(SedimentTransport.ExcessShearFactor(tau, tauC), SedimentTransport.ExcessShearFactorFloat(tau, tauC), 6);
    }

    [Fact]
    public void BedShearStress_IsTheDepthSlopeProduct()
    {
        // 1 m of water on a slope of 1 in 1000: rho g d S = 1000 x 9.81 x 1 x 0.001 = 9.81 Pa.
        Assert.Equal(9.81, SedimentTransport.BedShearStress(1.0, 0.001), 9);
        Assert.Equal(0.0, SedimentTransport.BedShearStress(1.0, -0.01));
        Assert.Equal(2 * SedimentTransport.BedShearStress(0.3, 0.002), SedimentTransport.BedShearStress(0.6, 0.002), 12);
    }

    [Fact]
    public void ShieldsParameter_FollowsSoulsbyAndWhitehouse()
    {
        // theta_c = 0.30 / (1 + 1.2 D*) + 0.055 (1 - exp(-0.020 D*)), D* = d (g R / nu^2)^(1/3).
        double dStar(double d) => d * Math.Pow(9.81 * 1.65 / 1e-12, 1.0 / 3.0);
        foreach (double d in new[] { 3e-5, 5e-4, 0.016 })
        {
            double s = dStar(d);
            Assert.Equal(0.30 / (1 + 1.2 * s) + 0.055 * (1 - Math.Exp(-0.020 * s)), BankStress.ShieldsParameter(d), 9);
        }
        // Fine grains need a higher Shields number than coarse ones; gravel tends to about 0.055.
        Assert.True(BankStress.ShieldsParameter(3e-5) > BankStress.ShieldsParameter(5e-4));
        Assert.InRange(BankStress.ShieldsParameter(0.016), 0.05, 0.06);
    }

    [Fact]
    public void GrainClasses_HaveTheirCriticalStresses()
    {
        List<GrainClass> g = new SedimentSettings().grains;
        Assert.InRange(g[0].CriticalStress, 13.5f, 15.5f); // gravel 16 mm
        Assert.InRange(g[1].CriticalStress, 0.2f, 0.3f);   // sand 0.5 mm
        Assert.InRange(g[2].CriticalStress, 0.06f, 0.1f);  // fines 0.03 mm
    }

    // ---- Flood stage and reach scale with the channel ----

    [Fact]
    public void FloodStage_ScalesWithTheBankfullDepth()
    {
        Assert.Equal(0.0, SedimentTransport.FloodStage(0, 1));
        Assert.Equal(0.3, SedimentTransport.FloodStage(0.3, 1), 12);
        Assert.Equal(5.0, SedimentTransport.FloodStage(5, 1), 12);
        Assert.Equal(2 * SedimentTransport.FloodStage(1.7, 1), SedimentTransport.FloodStage(3.4, 1), 12);
        Assert.Equal(2 * SedimentTransport.FloodStage(1.7, 1), SedimentTransport.FloodStage(1.7, 2), 12);
        // The settings' stage: one bankfull depth above the bankfull surface (Rosgen's flood-prone area).
        Assert.Equal(0.8f, Sediment.FloodStage(0.8f, new SedimentSettings()), 6);
    }

    [Fact]
    public void FloodReach_ScalesWithTheWidthWithNoFloor()
    {
        Assert.Equal(4 * 0.5 * 1, SedimentTransport.FloodReach(0.5, 4, 1), 12);
        Assert.Equal(4 * 15 * 2, SedimentTransport.FloodReach(15, 4, 2), 12);
        Assert.Equal(0.0, SedimentTransport.FloodReach(0, 4, 1));
    }

    // ---- Unit conversion ----

    [Fact]
    public void MetresPerBudgetUnit_IsBagnoldsVolumeOverTheAccumulationTime()
    {
        // kappa = e x share x T / (R k M (1 - p) A), R = 2650 / 1000 - 1 = 1.65, T in seconds.
        double year = 365.25 * 24 * 3600;
        Assert.Equal(year, SedimentBudget.SecondsPerYear, 6);
        double kappa = SedimentBudget.MetresPerBudgetUnit(0.01, 1e-5, 10000, 1, 4000, 0.4, 1);
        Assert.Equal(0.01 * 1e-5 * 10000 * year / (1.65 * 1 * 4000 * 0.6 * 1), kappa, 9);
        // One budget unit is e / (R k M) m^3/s of solids: run for one second at share 1 on 1 m^2 with no pores, it is that volume.
        Assert.Equal(0.01 / (1.65 * 4000), SedimentBudget.MetresPerBudgetUnit(0.01, 1, 1 / year, 1, 4000, 0, 1), 12);
        // A larger cell spreads the same volume thinner.
        Assert.Equal(kappa / 4, SedimentBudget.MetresPerBudgetUnit(0.01, 1e-5, 10000, 1, 4000, 0.4, 4), 9);
    }

    // ---- The model with the threshold ----

    [Fact]
    public void Excess_WithNoMotionKeepsNothing_AndWithFullMotionIsThePlainShare()
    {
        var p = new SedimentSettings();
        var grains = new GrainLoads(p, new float[1], new float[1]);
        float[] load = { 0.3f, 0.5f, 0.2f };
        var plain = new float[3];
        var full = new float[3];
        var none = new float[3];
        grains.Excess(load, 10f, 1.5f, plain);
        grains.Excess(load, 10f, 1.5f, new[] { 1f, 1f, 1f }, full);
        grains.Excess(load, 10f, 1.5f, new[] { 0f, 0f, 0f }, none);
        Assert.Equal(plain, full);
        Assert.Equal(load, none); // a flow that cannot move any class carries none of it
    }

    [Fact]
    public void MotionFactors_StopGravelInShallowGentleWater_AndAreOneWithTheThresholdOff()
    {
        var p = new SedimentSettings();
        var grains = new GrainLoads(p, new float[1], new float[1]);
        var factors = new float[3];
        // A rivulet: 0.2 m deep on a slope of 0.002 is about 3.9 Pa: below gravel's 14 Pa, above sand's and the fines'.
        grains.MotionFactors(GrainLoads.BedStress(0.2f, 0.002f), factors);
        Assert.Equal(0f, factors[0]);
        Assert.InRange(factors[1], 0.9f, 1f);
        Assert.InRange(factors[2], 0.95f, 1f);
        var off = new GrainLoads(new SedimentSettings { motionThreshold = false }, new float[1], new float[1]);
        off.MotionFactors(0f, factors);
        Assert.Equal(new[] { 1f, 1f, 1f }, factors);
    }

    /// <summary>
    /// A straight channel of <paramref name="length"/> cells on ground falling <paramref name="slope"/> per cell, carrying
    /// <paramref name="cubicMetres"/> m^3/s at <paramref name="depth"/> m deep, <paramref name="speed"/> m/s and <paramref name="width"/>
    /// cells wide; <paramref name="entering"/> m^3/s of it arrives at the head from upstream (loaded as a graded river whose own slope is
    /// <paramref name="upstream"/> times this reach's), and
    /// <paramref name="sand"/> makes the bed loose sand. Returns the alluvium and the per-class supply.
    /// </summary>
    private static float[] RunChannel(SedimentSettings p, float cubicMetres, float depth, float speed, float width, float slope, int length,
        float entering, bool sand, out GrainLoads grains, float upstream = 1f)
    {
        const int sizeX = 64, sizeZ = 41, row = 20;
        int n = sizeX * sizeZ;
        float q = cubicMetres * p.dischargePerCubicMetre;
        var cells = new List<int>();
        var receiver = new int[n];
        var filled = new float[n];
        var discharge = new float[n];
        var widths = new float[n];
        var speeds = new float[n];
        var depths = new float[n];
        var inflow = new float[n];
        var loose = sand ? new bool[n] : null;
        for (int i = 0; i < n; i++)
        {
            receiver[i] = -1;
            widths[i] = width;
            speeds[i] = speed;
            depths[i] = depth;
            filled[i] = 10f - slope * (i % sizeX);
            if (loose != null)
                loose[i] = true;
        }
        for (int x = 0; x < length; x++)
        {
            int c = row * sizeX + x;
            cells.Add(c);
            discharge[c] = q;
            receiver[c] = x < length - 1 ? c + 1 : -1;
        }
        inflow[row * sizeX] = entering * p.dischargePerCubicMetre;
        grains = new GrainLoads(p, speeds, depths);
        Sediment.Deposits(cells, receiver, discharge, 1f, filled, inflow, null, null, sizeX, p,
            out float[] deposit, out float[] grain, out _, out _, out _, out _, sand: loose, grains: grains, gradedSlope: q => upstream * RiverSlopes.InBalance(receiver, filled, inflow, null, sizeX)(q));
        Sediment.Spread(cells, receiver, null, deposit, grain, widths, filled, filled, sizeX, sizeZ, p, new DepositLedger(p),
            out float[] alluvium, out _, grains: grains);
        return alluvium;
    }

    /// <summary>
    /// A river drawn narrower than it is carries the real river's water through its drawn width (issue 388): the sediment walk
    /// works capacity, supply and the load a river brings in out from that water. On hard ground the supply is the stream power
    /// times the ground's weakness, so three times the water through the same channel takes up three times the sediment; and a
    /// channel at its real size (the water left as it is) is the walk as it was.
    /// </summary>
    [Fact]
    public void TheSedimentWalkWorksFromTheRealRiversWaterThroughTheDrawnWidth()
    {
        float Eroded(Func<float, float> realWater)
        {
            var p = new SedimentSettings();
            const int sizeX = 64, sizeZ = 41, row = 20, length = 30;
            int n = sizeX * sizeZ;
            var cells = new List<int>();
            var receiver = new int[n];
            var filled = new float[n];
            var discharge = new float[n];
            var speeds = new float[n];
            var depths = new float[n];
            var rock = new float[n];
            for (int i = 0; i < n; i++)
            {
                receiver[i] = -1;
                speeds[i] = 1f;
                depths[i] = 2f;
                rock[i] = 0.5f;
                filled[i] = 10f - 0.002f * (i % sizeX);
            }
            for (int x = 0; x < length; x++)
            {
                int c = row * sizeX + x;
                cells.Add(c);
                discharge[c] = 50f * p.dischargePerCubicMetre;
                receiver[c] = x < length - 1 ? c + 1 : -1;
            }
            Sediment.Deposits(cells, receiver, discharge, 1f, filled, new float[n], rock, null, sizeX, p,
                out _, out _, out _, out _, out float eroded, out _, grains: new GrainLoads(p, speeds, depths), realWater: realWater);
            return eroded;
        }
        float plain = Eroded(null);
        Assert.True(plain > 0f);
        Assert.Equal(plain, Eroded(q => q));
        Assert.Equal(3f * plain, Eroded(q => 3f * q), 3f * plain * 1e-3f);
    }

    private static float Thickest(float[] alluvium)
    {
        float thickest = 0f;
        foreach (float a in alluvium)
            thickest = Math.Max(thickest, a);
        return thickest;
    }

    /// <summary>
    /// A short rivulet on gentle ground (0.01 m^3/s, 0.2 m deep, 1 in 500, one cell wide, twelve cells, no water from upstream) lays
    /// nothing that reaches the visible deposit line, so the ground beside it stays the ground it was. The control: a large lowland
    /// river on the same ground (50 m^3/s, 2 m deep, 10 cells wide, arriving from upstream with the load of a slope twice this one, so it
    /// must drop some: a river in balance with its reach lays little) does lay visible ground, so the
    /// rivulet's result is not a fixture that lays nothing at all. What keeps the rivulet invisible is the real-unit amount, not the
    /// threshold: its bed stress (about 3.9 Pa) is below gravel's critical stress (14 Pa) but above sand's (0.25 Pa) and the fines'
    /// (0.08 Pa), so it still moves a little sand and mud (the next test shows what the threshold itself stops).
    /// </summary>
    [Fact]
    public void AShortRivuletOnGentleGroundLaysNoVisibleDeposit_WhileALowlandRiverDoes()
    {
        var p = new SedimentSettings();
        float[] rivulet = RunChannel(p, 0.01f, 0.2f, 0.2f, 1f, 0.002f, 12, 0f, false, out GrainLoads rivuletGrains);
        Assert.True(Thickest(rivulet) < p.visibleThickness, $"a gentle rivulet must lay no visible ground: thickest {Thickest(rivulet):F3} m");
        Assert.Equal(0f, rivuletGrains.Supplied[0]); // and it picks up no gravel at all: its bed stress is below gravel's threshold

        float[] river = RunChannel(p, 50f, 2f, 1f, 10f, 0.002f, 40, 50f, false, out _, upstream: 2f);
        Assert.True(Thickest(river) >= p.visibleThickness,
            $"the control, a large lowland river arriving loaded, must lay visible ground: thickest {Thickest(river):F3} m");
    }

    /// <summary>
    /// What the threshold of motion itself stops: a film-thin rivulet on a steep bed (0.01 m deep, 1 in 10, about 9.8 Pa, below
    /// gravel's 14 Pa) whose ground supplies a gravelly mix (about half gravel at that slope). With the threshold on it takes up no gravel, from its bed or from loose
    /// sand (Shields is the criterion for loose grains too: the loose-sand top-up obeys it); switched off, the same rivulet takes up
    /// gravel from both.
    /// </summary>
    [Fact]
    public void BelowGravelsThresholdNoGravelMoves_FromTheBedOrFromLooseSand_AndItDoesWithTheThresholdOff()
    {
        var on = new SedimentSettings();
        var off = new SedimentSettings { motionThreshold = false };
        foreach (bool sand in new[] { false, true })
        {
            RunChannel(on, 0.02f, 0.01f, 0.4f, 1f, 0.1f, 12, 0f, sand, out GrainLoads withThreshold);
            RunChannel(off, 0.02f, 0.01f, 0.4f, 1f, 0.1f, 12, 0f, sand, out GrainLoads withoutThreshold);
            Assert.Equal(0f, withThreshold.Supplied[0]);
            Assert.True(withoutThreshold.Supplied[0] > 0f,
                $"the contrast (sand {sand}): with the threshold off the same flow must take up gravel, got {withoutThreshold.Supplied[0]}");
            Assert.True(withThreshold.Supplied[1] > 0f, $"sand still moves at this stress (sand bed {sand})");
        }
    }

    // ---- Rich soil cap ----

    [Fact]
    public void RichSoilCap_KeepsTheThickestDeposits_AndMovesTheRestToTheNextRule()
    {
        // Rules: 0 alluvial soil (rich), 1 wash (holds where wet), 2 default soil.
        bool[] isRich = { true, false, false };
        const int n = 100;
        var alluvium = new float[n];
        var rule = new int[n];
        for (int i = 0; i < n; i++)
            rule[i] = 2;
        for (int i = 0; i < 30; i++)
        {
            alluvium[i] = 0.3f + 0.01f * i; // 30 rich soil cells: the thickest are 20..29
            rule[i] = 0;
        }
        bool Matches(int r, int i) => r == 2 || (r == 1 && i == 0) || (r == 0 && alluvium[i] >= 0.25f);
        int moved = RichSoilCap.Apply(rule, isRich, i => alluvium[i], n, 0.1f, Matches);
        Assert.Equal(20, moved);
        for (int i = 0; i < 20; i++)
            Assert.Equal(i == 0 ? 1 : 2, rule[i]); // cell 0 matches the wash rule, the others fall to the default
        for (int i = 20; i < 30; i++)
            Assert.Equal(0, rule[i]);
        int rich = 0;
        foreach (int r in rule)
            rich += r == 0 ? 1 : 0;
        Assert.Equal(10, rich); // exactly the owner's tenth of the map
        // Under the cap nothing moves.
        Assert.Equal(0, RichSoilCap.Apply(rule, isRich, i => alluvium[i], n, 0.5f, Matches));
    }
}
