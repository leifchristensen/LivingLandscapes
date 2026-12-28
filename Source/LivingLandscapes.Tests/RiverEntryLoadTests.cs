using System;
using System.Collections.Generic;
using System.Linq;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>What a river carries when it enters the map, and what it takes from its bed on the way (issue 422, owner 2026-12-28).</summary>
public class RiverEntryLoadTests
{
    private const float River = 1000f, Graded = 0.002f;

    /// <summary>A river down one row whose water stands at <paramref name="level"/>; it enters at the first cell and leaves at the last.</summary>
    private static GrainLoads Walk(float[] level, float graded = Graded, bool threshold = false)
    {
        int n = level.Length;
        var cells = Enumerable.Range(0, n).ToList();
        int[] receiver = Enumerable.Range(0, n).Select(i => i + 1 < n ? i + 1 : -1).ToArray();
        float[] discharge = Enumerable.Repeat(River, n).ToArray(), depth = Enumerable.Repeat(1f, n).ToArray(), inflow = new float[n];
        inflow[0] = River;
        // Without the threshold of motion the entry load is the law's alone; the game runs with it on.
        var p = new SedimentSettings { motionThreshold = threshold };
        GrainLoads grains = GrainLoads.Create(p, 0.035f, cells, receiver, null, null, discharge, level, depth, n);
        Sediment.Deposits(cells, receiver, discharge, 1f, level, inflow, null, null, n, p, out _, out _, out _, out _, out _, out _,
            grains: grains, gradedSlope: _ => graded);
        return grains;
    }

    private static float[] Falling(int n, Func<int, float> slope)
    {
        var level = new float[n];
        for (int i = 1; i < n; i++)
            level[i] = level[i - 1] - slope(i);
        return level;
    }

    [Fact]
    public void TheLoadARiverBringsDoesNotDependOnTheGroundItEnters()
    {
        float gentle = Walk(Falling(60, _ => Graded)).SuppliedByEntry;
        float cliffBelow = Walk(Falling(60, i => i == 40 ? 5f : Graded)).SuppliedByEntry;
        Assert.Equal(River * Graded, gentle, 3);
        Assert.Equal(gentle, cliffBelow);
    }

    [Fact]
    public void ARiverOnItsOwnSlopeTakesNothingFromItsBedAndIsNeverOverloaded()
    {
        GrainLoads g = Walk(Falling(60, _ => Graded));
        // Rounding of the level leaves a trace of room; without the law the bed supplied 4% of the load in every cell.
        Assert.True(g.SuppliedByBed < 0.01f * g.SuppliedByEntry, $"bed {g.SuppliedByBed} of an entry load {g.SuppliedByEntry}");
    }

    [Fact]
    public void WithTheThresholdOfMotionOnAsInTheGameARiverOnItsOwnSlopeStillEntersLoadedAndLeavesItsBedAlone()
    {
        GrainLoads g = Walk(Falling(60, _ => Graded), threshold: true);
        // The threshold keeps back only the sizes the flow cannot move, so the river enters with some of the graded load, never more.
        Assert.InRange(g.SuppliedByEntry, 0.5f * River * Graded, River * Graded);
        Assert.True(g.SuppliedByBed < 0.04f * g.SuppliedByEntry, $"bed {g.SuppliedByBed} of an entry load {g.SuppliedByEntry}");
        Assert.Equal(g.SuppliedByEntry, Walk(Falling(60, i => i == 40 ? 5f : Graded), threshold: true).SuppliedByEntry);
    }

    [Fact]
    public void TheSlopeARiverIsLoadedOnIsThatOfTheWidthItsWaterDraws()
    {
        var g = new ChannelGeometry(0.04f, 1f, 30000, 30, 8);
        foreach (float q in new[] { 100f, 5000f, 200000f })
            Assert.Equal(g.GradedSlopeOfMapWidth(g.MapWidth(q), Principles.FlowResistance.DefaultManningN), g.GradedSlope(q));
    }

    [Fact]
    public void AMovedBendIsNeverDugBelowTheOldWaterLine()
    {
        Assert.Equal(12f, MeanderGrowth.TrenchLevel(12f, 0f));
        for (float across = 0f; across <= 1f; across += 0.1f)
            Assert.True(MeanderGrowth.TrenchLevel(12f, across) >= 12f);
    }

    [Fact]
    public void AHungryRiverTakesUpSedimentTowardItsCapacityAndNoFurther()
    {
        const float steep = 4f * Graded;
        GrainLoads g = Walk(Falling(400, _ => steep));
        Assert.True(g.SuppliedByBed > 0f);
        float carried = g.CarriedIn[390], capacity = River * steep;
        Assert.InRange(carried, 0.9f * capacity, 1.001f * capacity);
    }

    [Fact]
    public void WaterEnteringWithoutASlopeToLoadItOnIsRefused() =>
        Assert.Throws<ArgumentNullException>(() =>
        {
            var p = new SedimentSettings();
            var cells = new List<int> { 0, 1 };
            int[] receiver = { 1, -1 };
            float[] q = { 1f, 1f }, level = { 1f, 0f }, depth = { 1f, 1f };
            Sediment.Deposits(cells, receiver, q, 1f, level, new[] { 1f, 0f }, null, null, 2, p, out _, out _, out _, out _, out _, out _,
                grains: GrainLoads.Create(p, 0.035f, cells, receiver, null, null, q, level, depth, 2));
        });

    [Theory]
    [InlineData(0f, 10f, 1f)]
    [InlineData(5f, 10f, 0.5f)]
    [InlineData(10f, 10f, 0f)]
    [InlineData(25f, 10f, 0f)]
    [InlineData(0f, 0f, 0f)]
    public void SparePickupShareFallsFromOneToNoneAsTheLoadFillsTheCapacity(float load, float capacity, float share) =>
        Assert.Equal(share, Principles.SedimentTransport.SparePickupShareFloat(load, capacity));
}
