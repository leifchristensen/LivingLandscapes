using System;
using LivingLandscapes.Principles;
using UnityEngine;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// Sediment supply, carrying capacity and grain size laws the sediment budget calls from Principles.cs (issue 262, work order 16).
/// The new optional parameters keep today's results at their defaults, and the float twins give exactly what the sediment code
/// computed in float before it called the shared file, so maps do not change.
/// </summary>
public class SedimentSupplyLawsTests
{
    // ---- New optional parameters: their defaults give the results the laws gave before they were added ----

    [Fact]
    public void Competence_DefaultFloorIsTheOld005()
    {
        foreach (double u in new[] { 0.0, 0.03, 0.2, 0.9, 2.5 })
            foreach (double uc in new[] { 0.0, 0.01, 0.05, 0.1, 0.4, 0.9 })
            {
                double old = 1 / (1 + Math.Exp(-6 * (u - uc) / Math.Max(uc, 0.05)));
                Assert.Equal(old, SedimentTransport.Competence(u, uc));
                Assert.Equal(old, SedimentTransport.Competence(u, uc, 6, 0.05));
            }
    }

    [Fact]
    public void Competence_FloorIsUsedForTinyCriticalSpeeds()
    {
        // A class that starts to move at no speed: the floor sets the width of the step.
        Assert.Equal(1 / (1 + Math.Exp(-6 * 0.1 / 0.2)), SedimentTransport.Competence(0.1, 0, 6, 0.2), 12);
    }

    [Fact]
    public void RemainingGrain_DefaultNegligibleIsTheOld1e12()
    {
        Assert.Equal(0.4, SedimentTransport.RemainingGrain(0.4, 1, 0.9, 1 - 1e-13));
        Assert.Equal((0.4 * 1 - 0.9 * 0.5) / 0.5, SedimentTransport.RemainingGrain(0.4, 1, 0.9, 0.5));
        // 1e-7 remains: above the default 1e-12, at or below 1e-6.
        Assert.NotEqual(0.4, SedimentTransport.RemainingGrain(0.4, 1, 0.5, 1 - 1e-7));
        Assert.Equal(0.4, SedimentTransport.RemainingGrain(0.4, 1, 0.5, 1 - 1e-7, 1e-6));
    }

    [Fact]
    public void SupplyGrain_DefaultFloorGivesTodaysResults()
    {
        foreach (double slope in new[] { 0.0, 0.01, 0.075, 0.15, 0.3, 2.0 })
            foreach (double rock in new[] { 0.0, 0.5, 1.0 })
            {
                double old = PrincipleMath.Clamp01(PrincipleMath.Lerp(0.2, 1, Math.Min(1, slope / Math.Max(0.15, 1e-9)))
                    * PrincipleMath.Lerp(0.7, 1, rock));
                Assert.Equal(old, SedimentTransport.SupplyGrain(slope, 0.15, rock));
                Assert.Equal(old, SedimentTransport.SupplyGrain(slope, 0.15, rock, 1e-9));
            }
    }

    [Fact]
    public void SupplyGrain_FlatGroundOnHardRockIsAFifth()
    {
        Assert.Equal(0.2, SedimentTransport.SupplyGrain(0f, 0.05f, 1f), 12);
    }

    // ---- Float twins: exactly the old float arithmetic of the sediment budget ----

    private static float LogUniform(System.Random r, float lo, float hi) =>
        (float)Math.Exp(Math.Log(lo) + r.NextDouble() * (Math.Log(hi) - Math.Log(lo)));

    [Fact]
    public void SupplyGrainFloat_MatchesTheOldFloatLineBitForBit()
    {
        var r = new System.Random(16);
        for (int i = 0; i < 200_000; i++)
        {
            float slope = i % 20 == 0 ? 0f : LogUniform(r, 1e-6f, 3f);
            float rock = i % 17 == 0 ? 0.5f : (float)r.NextDouble();
            float coarse = i % 13 == 0 ? 0f : 0.15f;
            float old = Mathf.Clamp01(Mathf.Lerp(0.2f, 1f, slope / Mathf.Max(coarse, 1e-4f)) * Mathf.Lerp(0.7f, 1f, rock));
            Assert.Equal(old, SedimentTransport.SupplyGrainFloat(slope, coarse, rock, 1e-4f));
            Assert.Equal(old, Geology.Sediment.SupplyGrain(slope, rock, coarse));
        }
    }

    [Fact]
    public void StreamPowerCapacity_AtTheShippedCoefficientMatchesTheOldFloatLine()
    {
        // capacityPerPower is 1 in the shipped settings: 1 x q is exact, and q x S is exact in double, so the double law rounded
        // to float is the old float product exactly.
        var r = new System.Random(2);
        float k = new Geology.SedimentSettings().capacityPerPower;
        Assert.Equal(1f, k);
        for (int i = 0; i < 200_000; i++)
        {
            float q = LogUniform(r, 1e-4f, 1e5f);
            float slope = i % 20 == 0 ? 0f : LogUniform(r, 1e-6f, 3f);
            Assert.Equal(k * q * slope, (float)SedimentTransport.StreamPowerCapacity(k, q, slope));
        }
    }

    [Fact]
    public void SupplyFloat_MatchesTheOldFloatLineBitForBit()
    {
        var r = new System.Random(3);
        foreach (float e in new[] { new Geology.SedimentSettings().erosionPerPower, 0.03f, 0.5f })
            for (int i = 0; i < 100_000; i++)
            {
                float q = LogUniform(r, 1e-4f, 1e5f);
                float slope = i % 20 == 0 ? 0f : LogUniform(r, 1e-6f, 3f);
                float rock = i % 17 == 0 ? 0.5f : (float)r.NextDouble();
                Assert.Equal(e * (1f - rock) * q * slope, SedimentTransport.SupplyFloat(e, rock, q, slope));
            }
    }

    [Fact]
    public void SupplyFloat_AgreesWithTheDoubleLaw()
    {
        Assert.Equal(SedimentTransport.Supply(0.08, 0.3, 12.5, 0.02), SedimentTransport.SupplyFloat(0.08f, 0.3f, 12.5f, 0.02f), 6);
        Assert.Equal(0f, SedimentTransport.SupplyFloat(0.08f, 0.3f, 12.5f, -0.02f));
    }

    [Fact]
    public void GradedEntryLoad_AtTheShippedSettingsMatchesTheOldFloatLine()
    {
        // entryGrade and capacityPerPower are 1 in the shipped settings: the old line rounded inflow x scale, then x S; the call
        // rounds inflow x scale in float and the double law rounds the exact product with S once.
        var settings = new Geology.SedimentSettings();
        float eg = settings.entryGrade, k = settings.capacityPerPower;
        Assert.Equal(1f, eg);
        Assert.Equal(1f, k);
        var r = new System.Random(4);
        for (int i = 0; i < 200_000; i++)
        {
            float inflow = LogUniform(r, 1e-3f, 1e4f), scale = LogUniform(r, 1e-3f, 10f);
            float slope = i % 20 == 0 ? 0f : LogUniform(r, 1e-6f, 3f);
            Assert.Equal(eg * k * inflow * scale * slope, (float)SedimentTransport.GradedEntryLoad(k, inflow * scale, slope, eg));
        }
    }

    [Fact]
    public void CoarsestFirstKeptGrainFloat_MatchesTheOldFloatLineBitForBit()
    {
        var r = new System.Random(5);
        for (int i = 0; i < 200_000; i++)
        {
            float grain = (float)r.NextDouble();
            float share = i % 10 == 0 ? 1f : (float)(r.NextDouble() * 1.3);
            Assert.Equal(Mathf.Lerp(1f, grain, share), SedimentTransport.CoarsestFirstKeptGrainFloat(grain, Mathf.Min(share, 1f)));
        }
        Assert.Equal(SedimentTransport.CoarsestFirstKeptGrain(0.3, 0.4), SedimentTransport.CoarsestFirstKeptGrainFloat(0.3f, 0.4f), 6);
    }

    [Fact]
    public void RemainingGrainFloat_MatchesTheOldFloatLineBitForBit()
    {
        var r = new System.Random(6);
        for (int i = 0; i < 200_000; i++)
        {
            float grain = (float)r.NextDouble();
            float available = LogUniform(r, 1e-7f, 1e4f);
            float share = i % 10 == 0 ? 1f : (float)r.NextDouble();
            float dropped = available * share;
            float kept = Mathf.Lerp(1f, grain, share);
            float old = available - dropped > 1e-6f ? Mathf.Clamp01((grain * available - kept * dropped) / (available - dropped)) : grain;
            float now = available - dropped > 1e-6f
                ? Mathf.Clamp01(SedimentTransport.RemainingGrainFloat(grain, available, kept, dropped, 1e-6f))
                : grain;
            Assert.Equal(old, now);
            if (available - dropped > 1e-6f)
                Assert.Equal((grain * available - kept * dropped) / (available - dropped), SedimentTransport.RemainingGrainFloat(grain, available, kept, dropped, 1e-6f));
            else
                Assert.Equal(grain, SedimentTransport.RemainingGrainFloat(grain, available, kept, dropped, 1e-6f));
        }
        Assert.Equal(SedimentTransport.RemainingGrain(0.4, 2, 0.9, 0.5), SedimentTransport.RemainingGrainFloat(0.4f, 2f, 0.9f, 0.5f), 6);
    }

    [Fact]
    public void CompetenceFloat_MatchesTheOldFloatLineBitForBit()
    {
        var settings = new Geology.SedimentSettings();
        var r = new System.Random(7);
        for (int i = 0; i < 200_000; i++)
        {
            float u = (float)(r.NextDouble() * 4), uc = i % 9 == 0 ? 0f : (float)(r.NextDouble() * 1.2);
            float s = settings.competenceSharpness, floor = settings.uMin;
            float old = 1f / (1f + Mathf.Exp(-s * (u - uc) / Mathf.Max(uc, floor)));
            Assert.Equal(old, SedimentTransport.CompetenceFloat(u, uc, s, floor));
        }
        Assert.Equal(SedimentTransport.Competence(0.6, 0.4), SedimentTransport.CompetenceFloat(0.6f, 0.4f), 6);
    }

    [Fact]
    public void GaussianFloat_MatchesTheOldFloodplainSpreadBitForBit()
    {
        // The floodplain spread weighs a cell at whole-cell offsets dx, dz from the channel, sigma at least 1.
        var r = new System.Random(8);
        for (int i = 0; i < 200_000; i++)
        {
            int dx = r.Next(-40, 41), dz = r.Next(-40, 41);
            float d = Mathf.Sqrt(dx * dx + dz * dz);
            float sigma = Mathf.Max((float)(r.NextDouble() * 40), 1f);
            Assert.Equal(Mathf.Exp(-d * d / (2f * sigma * sigma)), PrincipleMath.GaussianFloat(d, sigma));
        }
        Assert.Equal(PrincipleMath.Gaussian(3, 2.5), PrincipleMath.GaussianFloat(3f, 2.5f), 6);
        Assert.Equal(1f, PrincipleMath.GaussianFloat(0f, 0f));
        Assert.Equal(0f, PrincipleMath.GaussianFloat(1f, 0f));
    }

    [Fact]
    public void GaussianFloat_MatchesTheOldSkyViewBlurBitForBit()
    {
        // The flora sky-view blur weighed whole-cell offsets d (an int) with Mathf.Exp(-d * d / (2f * r * r)).
        foreach (float r in new[] { 0.5f, 1f, 2.2f, 3f, 7.5f })
            for (int d = -40; d <= 40; d++)
                Assert.Equal(Mathf.Exp(-d * d / (2f * r * r)), PrincipleMath.GaussianFloat(d, r));
    }

    [Fact]
    public void SupplyGrainFloat_AgreesWithTheDoubleLaw()
    {
        foreach (float slope in new[] { 0f, 0.01f, 0.075f, 0.15f, 0.4f })
            foreach (float rock in new[] { 0f, 0.3f, 1f })
                Assert.Equal(SedimentTransport.SupplyGrain(slope, 0.15, rock, 1e-4), SedimentTransport.SupplyGrainFloat(slope, 0.15f, rock, 1e-4f), 5);
    }

    [Fact]
    public void SupplyGrain_FloorIsUsedForAZeroCoarseSlope()
    {
        // coarseSlope 0: slope / floor; with the game's 1e-4 a slope of 5e-5 is half way to coarse.
        Assert.Equal(PrincipleMath.Lerp(0.2, 1, 0.5), SedimentTransport.SupplyGrain(5e-5, 0, 1, 1e-4), 9);
    }
}
