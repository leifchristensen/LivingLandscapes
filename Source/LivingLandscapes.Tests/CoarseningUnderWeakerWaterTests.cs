using System.Collections.Generic;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// The trial beside invariant 9 (owner 2026-12-18): a deposit that coarsens downstream counts as a fault only where the water was
/// no stronger than where the finer deposit lies (<see cref="GrainLoads.WorstCoarseningUnderWeakerWater"/>).
/// </summary>
public class CoarseningUnderWeakerWaterTests
{
    private const float Tolerance = 0.15f;

    private static float Trial(float[] grainAlong, float[] speedAlong, bool[] inflowAlong = null)
    {
        int n = grainAlong.Length;
        var cells = new List<int>();
        var deposit = new float[n];
        for (int i = 0; i < n; i++)
        {
            cells.Add(i);
            deposit[i] = 1f;
        }
        return GrainLoads.WorstCoarseningUnderWeakerWater(cells, grainAlong, deposit, inflowAlong, speedAlong, out _, 0f, 0);
    }

    [Fact]
    public void CoarserUnderStrongerWater_IsNotAFault()
    {
        // The river speeds up all the way and its deposit coarsens with it: correct sorting.
        float rise = Trial(new[] { 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f }, new[] { 1.0f, 1.1f, 1.2f, 1.3f, 1.4f, 1.5f });
        Assert.True(rise <= Tolerance, $"coarsening under water that speeds up must be clear, measured {rise:F3}");
    }

    [Fact]
    public void CoarserUnderWeakerWater_IsAFault()
    {
        // The same deposits under water that slows down: nothing explains the coarser bed.
        float rise = Trial(new[] { 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f }, new[] { 1.5f, 1.4f, 1.3f, 1.2f, 1.1f, 1.0f });
        Assert.True(rise > Tolerance, $"coarsening under water that slows down must be flagged, measured only {rise:F3}");
    }

    [Fact]
    public void CoarserUnderEqualWater_IsAFault()
    {
        float rise = Trial(new[] { 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f }, new[] { 1f, 1f, 1f, 1f, 1f, 1f });
        Assert.True(rise > Tolerance, $"coarsening under water of the same strength must be flagged, measured only {rise:F3}");
    }

    [Fact]
    public void FiningDownstream_IsClear_WhateverTheWaterDoes()
    {
        float[] finer = { 0.8f, 0.65f, 0.5f, 0.42f, 0.3f, 0.15f };
        Assert.True(Trial(finer, new[] { 1.5f, 1.4f, 1.3f, 1.2f, 1.1f, 1.0f }) <= Tolerance);
        Assert.True(Trial(finer, new[] { 1.0f, 1.1f, 1.2f, 1.3f, 1.4f, 1.5f }) <= Tolerance);
    }

    [Fact]
    public void ASecondInflow_StartsANewReach()
    {
        // Fines, then a cell where a second load arrives, then gravel under slower water: a new source, measured on its own.
        float[] grain = { 0.15f, 0.15f, 0.15f, 0.5f, 0.8f, 0.8f, 0.8f };
        float[] speed = { 1.5f, 1.4f, 1.3f, 1.2f, 1.1f, 1.0f, 0.9f };
        var inflow = new bool[7];
        Assert.True(Trial(grain, speed, inflow) > Tolerance, "without the inflow the gravel under slower water is flagged");
        inflow[3] = true;
        Assert.True(Trial(grain, speed, inflow) <= Tolerance, "below a second inflow the reach starts again");
    }

    [Fact]
    public void CellsTheBudgetDidNotWalk_AreLeftOut()
    {
        // The coarse cell has no strength (not walked): it cannot be judged, and the rest fines downstream.
        float rise = Trial(new[] { 0.5f, 0.4f, 0.9f, 0.3f, 0.2f }, new[] { 1.5f, 1.4f, float.NaN, 1.2f, 1.1f });
        Assert.True(rise <= Tolerance, $"a cell without a strength must be left out, measured {rise:F3}");
    }

    [Fact]
    public void FewerThanTwoMeasuredCells_IsNotMeasured()
    {
        Assert.True(float.IsNaN(Trial(new[] { 0.5f }, new[] { 1f })));
    }
}
