using System;
using LivingLandscapes.Geology;
using LivingLandscapes.Principles;
using UnityEngine;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// Layer 22: water, sediment, terrain, rock and soil equations that were copied in game code now come from Principles.cs.
/// Each test holds the old inline form (copied verbatim from before the change) against the shared single-precision function
/// and demands the same bits, so no map changes (issue 262). The new functions are also held against their double forms.
/// </summary>
public class SharedEquationsPhysicalTests
{
    private static int Bits(float v) => BitConverter.SingleToInt32Bits(v);

    private static void Same(float old, float now) => Assert.Equal(Bits(old), Bits(now));

    private static float R(System.Random r, float lo, float hi) => lo + (float)r.NextDouble() * (hi - lo);

    [Fact]
    public void RunoffShareFloat_MatchesTheOldRunoffAndCellRunoff()
    {
        var r = new System.Random(1);
        for (int i = 0; i < 100_000; i++)
        {
            float climate = R(r, -0.2f, 1.3f), a = R(r, 0f, 1.1f);
            Same(Mathf.Clamp01((climate - a) / Mathf.Max(1f - a, 0.05f)), WaterBalance.RunoffShareFloat(climate, a));
            Same(Mathf.Clamp01((climate - a) / Mathf.Max(1f - a, 0.05f)), GroundRunoff.CellRunoff(climate, a, 1f));
        }
    }

    [Fact]
    public void RunoffShareFloat_FollowsTheDoubleLaw()
    {
        Assert.Equal(WaterBalance.RunoffShare(0.6, 0.3), WaterBalance.RunoffShareFloat(0.6f, 0.3f), 5);
        Assert.Equal(0f, WaterBalance.RunoffShareFloat(0.1f, 0.3f));
    }

    [Fact]
    public void ClosedBasinLakeAreaFloat_MatchesTheOldLakeShare()
    {
        var r = new System.Random(2);
        for (int i = 0; i < 100_000; i++)
        {
            float runoff = R(r, 0f, 1f), rain = R(r, 0f, 3000f), evap = R(r, 100f, 2500f), seep = R(r, 0f, 800f);
            float netLoss = evap - rain + seep;
            float old = netLoss <= 0f ? float.PositiveInfinity : runoff * rain / netLoss;
            Same(old, WaterBalanceMath.LakeShare(runoff, rain, evap, seep));
        }
    }

    [Fact]
    public void ClosedBasinLakeAreaFloat_FollowsTheDoubleLaw()
    {
        Assert.Equal(WaterBalance.ClosedBasinLakeArea(0.5, 400, 7, 900, 20), WaterBalance.ClosedBasinLakeAreaFloat(0.5f, 400f, 7f, 900f, 20f), 3);
        Assert.True(float.IsPositiveInfinity(WaterBalance.ClosedBasinLakeAreaFloat(0.5f, 1200f, 7f, 900f, 20f)));
    }

    [Fact]
    public void RechargeFloat_MatchesTheOldRecharge_AndTheLaw()
    {
        var r = new System.Random(3);
        for (int i = 0; i < 100_000; i++)
        {
            float runoff = R(r, 0f, 1f), rain = R(r, 0f, 3000f), evap = R(r, 100f, 2500f);
            Same((1f - runoff) * Mathf.Max(0f, rain - evap), WaterBalanceMath.Recharge(runoff, rain, evap));
        }
        Assert.Equal(0.7 * 300, WaterBalance.Recharge(0.3, 900, 600), 9);
        Assert.Equal(0.0, WaterBalance.Recharge(0.3, 500, 600), 9);
    }

    [Fact]
    public void LakeOutflowFloat_MatchesTheOldPassedOn()
    {
        var r = new System.Random(4);
        for (int i = 0; i < 100_000; i++)
        {
            float inflow = R(r, 0f, 5000f), loss = R(r, 0f, 6000f);
            Same(Mathf.Max(0f, inflow - loss), WaterBalanceMath.PassedOn(inflow, loss));
        }
        Assert.Equal(WaterBalance.LakeOutflow(10, 3, 5), WaterBalance.LakeOutflowFloat(10f, 3f, 5f), 5);
    }

    [Fact]
    public void FloorSeepageFloat_MatchesTheOldCap()
    {
        var r = new System.Random(5);
        var rules = new FloorSeepageRules();
        for (int i = 0; i < 100_000; i++)
        {
            float depth = i % 11 == 0 ? 0f : R(r, -2f, 12f);
            float disc = rules.disconnectDepth;
            float old = depth <= 0f ? 0f : depth >= disc ? 1f : depth / disc;
            Same(old, rules.Cap(depth));
        }
        Assert.Equal(WaterBalance.FloorSeepage(600, 1.5, 3), WaterBalance.FloorSeepageFloat(600f, 1.5f, 3f), 3);
    }

    [Fact]
    public void EvaporationFloat_MatchesTheOldSurfaceWaterForm_AndClimateMoisture_AndAridity()
    {
        var r = new System.Random(6);
        for (int i = 0; i < 100_000; i++)
        {
            float t = R(r, -40f, 45f);
            Same(Mathf.Max(150f, 400f + 60f * t), WaterBalance.EvaporationFloat(t));
            float ai = R(r, 0f, 5f), max = R(r, 0.1f, 1f), half = R(r, 0.1f, 1f);
            Same(max * ai / (ai + half), WaterBalance.ClimateMoistureFloat(ai, max, half));
            float rain = R(r, 0f, 3000f), evap = R(r, 150f, 2500f);
            Same(rain / evap, WaterBalance.AridityIndexFloat(rain, evap));
        }
        Assert.Equal(WaterBalance.Evaporation(12), WaterBalance.EvaporationFloat(12f), 3);
        Assert.Equal(WaterBalance.ClimateMoisture(0.8, 0.5, 0.5), WaterBalance.ClimateMoistureFloat(0.8f, 0.5f, 0.5f), 5);
        Assert.Equal(WaterBalance.AridityIndex(600, 800), WaterBalance.AridityIndexFloat(600f, 800f), 5);
    }

    [Fact]
    public void SlowZoneCapacityFloat_MatchesTheOldPow()
    {
        var r = new System.Random(7);
        for (int i = 0; i < 100_000; i++)
        {
            float x = R(r, 0f, 1.2f);
            Same(Mathf.Pow(x, 2f), ConfluenceHydraulics.SlowZoneCapacityFloat(x));
        }
    }

    [Fact]
    public void StreamPowerFloat_MatchesTheOldErosionStep()
    {
        var r = new System.Random(8);
        for (int i = 0; i < 100_000; i++)
        {
            float k = R(r, 0f, 0.5f), rockK = R(r, 0.2f, 5f), area = R(r, 1f, 5000f), m = R(r, 0.3f, 0.7f), d = i % 2 == 0 ? 1f : 1.4142135f;
            float h = R(r, 0f, 200f), hr = h - R(r, 0f, 5f);
            float fOld = k * rockK * Mathf.Pow(area, m) / d;
            float hOld = (h + fOld * hr) / (1f + fOld);
            float f = StreamPowerErosion.ImplicitStepFactorFloat(k * rockK, area, m, d);
            Same(fOld, f);
            Same(hOld, StreamPowerErosion.ImplicitStepFloat(h, hr, f));
        }
        Assert.Equal(StreamPowerErosion.ImplicitStep(10, 8, 0.4), StreamPowerErosion.ImplicitStepFloat(10f, 8f, 0.4f), 4);
    }

    [Fact]
    public void FlowWeightFloat_MatchesTheOldGridMathWeight()
    {
        var r = new System.Random(9);
        for (int i = 0; i < 100_000; i++)
        {
            float drop = R(r, 1e-4f, 30f), dist = i % 2 == 0 ? 1f : 1.4142135f, p = R(r, 0.5f, 3f);
            Same(Mathf.Pow(drop / dist, p), DrainageNetwork.FlowWeightFloat(drop, dist, p));
        }
        Assert.Equal(0f, DrainageNetwork.FlowWeightFloat(-1f, 1f, 1.1f));
    }

    [Fact]
    public void HillslopeDiffusionFloat_MatchesTheOldGeneratorStep()
    {
        var r = new System.Random(10);
        for (int i = 0; i < 100_000; i++)
        {
            float c = R(r, 0f, 300f), w = R(r, 0f, 300f), e = R(r, 0f, 300f), n = R(r, 0f, 300f), s = R(r, 0f, 300f), k = R(r, 0f, 0.24f), fac = R(r, 0f, 1.5f);
            float lapOld = w + e + n + s - 4f * c;
            float lap = HillslopeDiffusion.LaplacianFloat(c, w, e, n, s);
            Same(lapOld, lap);
            Same(c + k * fac * lapOld, HillslopeDiffusion.StepFloat(c, lap, k, fac));
        }
        Assert.Equal(HillslopeDiffusion.Laplacian(5, 1, 2, 3, 4), HillslopeDiffusion.LaplacianFloat(5f, 1f, 2f, 3f, 4f), 5);
    }

    [Fact]
    public void RockMechanicsFloat_MatchesTheOldRockStrataForms()
    {
        var r = new System.Random(11);
        for (int i = 0; i < 100_000; i++)
        {
            float strength = R(r, 0f, 1f), mean = R(r, 0.2f, 0.9f), contrast = R(r, 0.5f, 3f);
            Same(Mathf.Pow(mean / Mathf.Max(0.05f, strength), contrast), RockMechanics.ErodibilityFloat(strength, mean, contrast));
            float bed = R(r, 0f, 1f), weak = R(r, 0f, 1f), joint = R(r, 0f, 1f);
            Same(bed * (1f - weak * joint), RockMechanics.JointedStrengthFloat(bed, weak, joint));
            float from = R(r, 0f, 40f), width = Mathf.Max(0.5f, R(r, 0f, 12f));
            float w = from / width;
            Same(Mathf.Exp(-w * w), RockMechanics.JointIntensityFloat(from, width));
        }
        Assert.Equal(RockMechanics.JointIntensity(2, 4), RockMechanics.JointIntensityFloat(2f, 4f), 5);
        Assert.Equal(RockMechanics.JointedStrength(0.8, 0.5, 0.5), RockMechanics.JointedStrengthFloat(0.8f, 0.5f, 0.5f), 5);
        Assert.Equal(RockMechanics.Erodibility(0.3, 0.5, 2), RockMechanics.ErodibilityFloat(0.3f, 0.5f, 2f), 4);
    }

    [Fact]
    public void SoilFloat_MatchesTheOldSoilDepth()
    {
        var r = new System.Random(12);
        for (int i = 0; i < 100_000; i++)
        {
            float area = i % 7 == 0 ? 1f : R(r, 1f, 20000f);
            float convOld = Mathf.Clamp01((float)Math.Log10(area) / 3f);
            Same(convOld, SoilProduction.ConvergenceFloat(area, 3f));
            float baseDepth = R(r, 0.5f, 3f), hollow = R(r, 0f, 1.5f), crest = R(r, 0f, 0.8f), grade = R(r, 0f, 1.5f), bare = R(r, 0.2f, 2f), rock = R(r, 0.3f, 1.5f);
            float landform = 1f + hollow * convOld - crest * (1f - convOld);
            float steep = Mathf.Clamp01(1f - grade / bare);
            Same(Mathf.Max(0f, baseDepth * landform * steep * rock), SoilProduction.StandInDepthFloat(baseDepth, convOld, hollow, crest, grade, bare, rock));
        }
        Assert.Equal(SoilProduction.Convergence(100, 3), SoilProduction.ConvergenceFloat(100f, 3f), 5);
        Assert.Equal(SoilProduction.StandInDepth(1, 0.5, 1, 0.5, 0.2, 1, 1), SoilProduction.StandInDepthFloat(1f, 0.5f, 1f, 0.5f, 0.2f, 1f, 1f), 5);
    }

    [Fact]
    public void EqualStageHeightFloat_MatchesTheOldTerraceStageHeight()
    {
        var r = new System.Random(13);
        for (int i = 0; i < 100_000; i++)
        {
            float min = R(r, 0f, 50f), max = min + R(r, 0f, 400f), across = R(r, 0f, 12f), floor = R(r, 0f, 8f);
            Same(Mathf.Max(floor, (max - min) / Mathf.Max(1f, across)), SlopeStability.EqualStageHeightFloat(max - min, across, floor));
        }
        Assert.Equal(SlopeStability.EqualStageHeight(60, 6, 2), SlopeStability.EqualStageHeightFloat(60f, 6f, 2f), 5);
    }

    [Fact]
    public void DebrisComesToRest_IsTheNegationOfTheOldLoopCondition()
    {
        var r = new System.Random(14);
        for (int i = 0; i < 100_000; i++)
        {
            float slope = R(r, 0f, 3f), cell = R(r, 0.5f, 2f), rest = R(r, 0.1f, 0.6f);
            Assert.Equal(slope / cell >= rest, !SlopeStability.DebrisComesToRest(slope / cell, rest));
        }
    }
}
