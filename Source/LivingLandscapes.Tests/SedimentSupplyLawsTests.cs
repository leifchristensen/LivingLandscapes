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

    [Fact]
    public void SupplyGrain_FloorIsUsedForAZeroCoarseSlope()
    {
        // coarseSlope 0: slope / floor; with the game's 1e-4 a slope of 5e-5 is half way to coarse.
        Assert.Equal(PrincipleMath.Lerp(0.2, 1, 0.5), SedimentTransport.SupplyGrain(5e-5, 0, 1, 1e-4), 9);
    }
}
