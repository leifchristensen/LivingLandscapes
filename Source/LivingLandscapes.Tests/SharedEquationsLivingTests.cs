using System;
using LivingLandscapes.Principles;
using UnityEngine;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// Layer 23: plant, ecology and canopy equations that were copied in game code now come from Principles.cs. Each test holds
/// the old inline form (copied verbatim from before the change) against the shared single-precision function and demands the
/// same bits, so no plant map changes (issue 262). The new functions are also held against their double forms.
/// </summary>
public class SharedEquationsLivingTests
{
    private static int Bits(float v) => BitConverter.SingleToInt32Bits(v);

    private static void Same(float old, float now) => Assert.Equal(Bits(old), Bits(now));

    private static float R(System.Random r, float lo, float hi) => lo + (float)r.NextDouble() * (hi - lo);

    [Fact]
    public void AxisFitnessFloat_MatchesTheOldHabitatCurves()
    {
        var r = new System.Random(21);
        for (int i = 0; i < 100_000; i++)
        {
            float v = R(r, -5f, 40f), opt = R(r, 0f, 30f), tol = i % 13 == 0 ? 0f : R(r, 0.01f, 12f);
            float d = (v - opt) / Mathf.Max(tol, 0.001f);
            float curve = MathF.Exp(-0.5f * d * d);
            Same(curve, NicheResponse.AxisFitnessFloat(v, opt, tol));
            Same(v >= opt ? 1f : curve, NicheResponse.AxisFitnessFloat(v, opt, tol, saturating: true));
        }
        Assert.Equal(NicheResponse.AxisFitness(4, 5, 2), NicheResponse.AxisFitnessFloat(4f, 5f, 2f), 5);
        Assert.Equal(1f, NicheResponse.AxisFitnessFloat(9f, 5f, 2f, true));
    }

    [Fact]
    public void RootRoomFloat_MatchesTheOldSampler()
    {
        var r = new System.Random(22);
        for (int i = 0; i < 100_000; i++)
        {
            float soil = R(r, 0f, 6f), root = R(r, 0.05f, 5f), e = R(r, 0.2f, 3f);
            Same(MathF.Pow(Mathf.Min(1f, soil / root), e), NicheResponse.RootRoomFloat(soil, root, e));
        }
        Assert.Equal(NicheResponse.RootRoom(0.5, 1, 2), NicheResponse.RootRoomFloat(0.5f, 1f, 2f), 5);
    }

    [Fact]
    public void ChoiceWeightFloat_MatchesTheOldPowers()
    {
        var r = new System.Random(23);
        for (int i = 0; i < 100_000; i++)
        {
            float fit = R(r, 0f, 1.5f), e = R(r, 0.2f, 4f), reference = R(r, 0.05f, 1f);
            Same(MathF.Pow(fit, e), NicheResponse.ChoiceWeightFloat(fit, e));
            Same(MathF.Pow(Mathf.Clamp01(fit / reference), e), NicheResponse.ChoiceWeightFloat(Mathf.Clamp01(fit / reference), e));
        }
        Assert.Equal(NicheResponse.ChoiceWeight(0.4, 2), NicheResponse.ChoiceWeightFloat(0.4f, 2f), 5);
    }

    [Fact]
    public void VitalityFloat_MatchesTheOldLerp()
    {
        var r = new System.Random(24);
        for (int i = 0; i < 100_000; i++)
        {
            float fit = R(r, 0f, 1f), lo = R(r, 0.1f, 1f), hi = lo + R(r, 0f, 1f);
            Same(Mathf.Lerp(lo, hi, Mathf.Sqrt(fit)), NicheResponse.VitalityFloat(Mathf.Sqrt(fit), lo, hi));
        }
        Assert.Equal(NicheResponse.Vitality(0.5, 0.4, 1.2), NicheResponse.VitalityFloat(0.5f, 0.4f, 1.2f), 5);
    }

    [Fact]
    public void HydrochoryDensityFloat_MatchesTheOldKernelTable_AndTheLaw()
    {
        var r = new System.Random(25);
        for (int i = 0; i < 100_000; i++)
        {
            float a = R(r, -20f, 20f), c = R(r, -20f, 20f), along = R(r, 0.5f, 12f), across = R(r, 0.5f, 8f);
            Same(MathF.Exp(-(a * a) / (2f * along * along) - (c * c) / (2f * across * across)),
                DispersalKernel.HydrochoryDensityFloat(a, c, along, across));
        }
        Assert.Equal(DispersalKernel.HydrochoryDensity(3, 1, 2, 2.5, 0.5), DispersalKernel.HydrochoryDensityFloat(3f, 1f, 5f, 1f), 5);
    }

    [Fact]
    public void ClusterRateFloat_MatchesTheOldClusterPull()
    {
        var r = new System.Random(26);
        for (int i = 0; i < 100_000; i++)
        {
            float outside = R(r, 0f, 1.5f), inside = R(r, 0f, 8f), density = R(r, 0f, 6f), gain = R(r, 0f, 2f);
            float crowding = density * gain;
            Same(outside + (inside - outside) * (1f - MathF.Exp(-crowding)), DispersalKernel.ClusterRateFloat(outside, inside, density, gain));
        }
        Assert.Equal(DispersalKernel.ClusterRate(0.2, 4, 1.5, 0.7), DispersalKernel.ClusterRateFloat(0.2f, 4f, 1.5f, 0.7f), 5);
    }

    [Fact]
    public void NewcomerWeightFloat_MatchesTheOldThinning()
    {
        var r = new System.Random(27);
        for (int i = 0; i < 100_000; i++)
        {
            float crowding = R(r, 0f, 12f), s = R(r, 0f, 3f), dom = R(r, 0f, 2f);
            float crowded = crowding / Mathf.Max(dom, 0.1f);
            Same(MathF.Exp(-s * crowded), Competition.NewcomerWeightFloat(crowding, s, dom, 0.1f));
        }
        Assert.Equal(Competition.NewcomerWeight(2, 0.5, 1), Competition.NewcomerWeightFloat(2f, 0.5f, 1f), 5);
    }

    [Fact]
    public void CarryingShareFloat_MatchesTheOldShare()
    {
        var r = new System.Random(28);
        for (int i = 0; i < 100_000; i++)
        {
            float cap = R(r, 0f, 2f), reference = R(r, 0.2f, 1.5f), floor = R(r, 0f, 0.5f), k = R(r, 0.3f, 3f);
            Same(Mathf.Lerp(floor, 1f, MathF.Pow(Mathf.Clamp01(cap / reference), k)), ResourceLimitation.CarryingShareFloat(cap, reference, floor, k));
        }
        Assert.Equal(ResourceLimitation.CarryingShare(0.5, 1, 0.1, 2), ResourceLimitation.CarryingShareFloat(0.5f, 1f, 0.1f, 2f), 5);
    }

    [Fact]
    public void PatchSizeFromUniformFloat_MatchesTheOldDraw()
    {
        var r = new System.Random(29);
        for (int i = 0; i < 100_000; i++)
        {
            float beta = R(r, 0.3f, 2.5f), u = (float)r.NextDouble();
            int min = 1 + r.Next(5), max = min + 1 + r.Next(2000);
            float a = MathF.Pow(min, -beta), b = MathF.Pow(max, -beta);
            Same(MathF.Pow(a - u * (a - b), -1f / beta), Succession.PatchSizeFromUniformFloat(u, beta, min, max));
        }
        Assert.Equal(Succession.PatchSizeFromUniform(0.4, 1.2, 4, 400), Succession.PatchSizeFromUniformFloat(0.4f, 1.2f, 4f, 400f), 2);
    }

    [Fact]
    public void EstablishmentWeightFloat_MatchesTheOldSuccessionFactor()
    {
        var r = new System.Random(30);
        for (int i = 0; i < 100_000; i++)
        {
            float m = R(r, 0f, 1f), boost = R(r, 0f, 5f), pace = R(r, 0f, 1f);
            Same(1f + boost * (1f - m) * pace, Succession.EstablishmentWeightFloat(m, true, pace, boost));
            Same(m, Succession.EstablishmentWeightFloat(m, false, pace, boost));
        }
        Assert.Equal(Succession.EstablishmentWeight(0.3, true, 0.5, 2), Succession.EstablishmentWeightFloat(0.3f, true, 0.5f, 2f), 5);
    }

    [Fact]
    public void SeasonFactorFloat_MatchesTheOldGrowingSeason()
    {
        var r = new System.Random(31);
        for (int i = 0; i < 100_000; i++)
        {
            float g = r.Next(13) / 12f, lo = R(r, 0f, 0.6f), hi = i % 17 == 0 ? lo : lo + R(r, 0f, 0.8f);
            Same(Mathf.Clamp01((g - lo) / Mathf.Max(hi - lo, 0.01f)), GrowingSeason.SeasonFactorFloat(g, lo, hi, 0.01f));
        }
        Assert.Equal(GrowingSeason.SeasonFactor(0.5, 0.2, 0.8), GrowingSeason.SeasonFactorFloat(0.5f, 0.2f, 0.8f), 5);
    }

    [Fact]
    public void SaturatedDepth_IsTheOldCanopyCeiling_AndFollowsTheLaw()
    {
        var r = new System.Random(32);
        for (int i = 0; i < 100_000; i++)
        {
            float stacked = R(r, 0f, 30f), max = R(r, 0.5f, 12f);
            Same(max * (1f - MathF.Exp(-stacked / max)), LightTransmission.SaturatedDepthFloat(stacked, max));
        }
        Assert.Equal(0.0, LightTransmission.SaturatedDepth(0, 4), 9);
        Assert.Equal(4 * (1 - Math.Exp(-1.0)), LightTransmission.SaturatedDepth(4, 4), 9);
        Assert.True(LightTransmission.SaturatedDepth(1000, 4) < 4.0 + 1e-9);
    }
}
