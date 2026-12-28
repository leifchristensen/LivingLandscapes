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
    public void TheTrenchOfAMovedBendRisesFromTheWaterLineItIsGiven()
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
    public void AStreamFullOfGravelLiftsFinerGrainsWhereItDropsGravelAndCarriesNoMoreForIt()
    {
        // Steep, then gentle: the load of the steep reach fills the gentle one, whose bed is finer.
        GrainLoads g = Walk(Falling(80, i => i <= 20 ? 0.1f : 0.02f), graded: 0.1f);
        float swapped = 0f;
        for (int c = 24; c < 79; c++)
        {
            float arrived = 0f, left = 0f, dropped = 0f;
            for (int k = 0; k < g.Count; k++)
            {
                arrived += g.DropLoad[k][c] - g.Added[k][c];
                left += g.Onward[k][c];
                dropped += g.Deposit[k][c];
            }
            if (arrived < g.DropCapacity[c])
                continue;
            Assert.True(left <= arrived * 1.0001f, $"cell {c}: {arrived} came in and {left} went on");
            Assert.True(g.Added[0][c] <= g.Added[1][c] + g.Added[2][c], $"cell {c}: gravel lifted {g.Added[0][c]}");
            swapped += g.Added[1][c] + g.Added[2][c];
        }
        Assert.True(swapped > 0f);
    }

    [Fact]
    public void AStreamFullOfSandOnASteepBedLiftsGravelAndCarriesNoMoreForIt()
    {
        // The exchange works both ways (owner 2026-12-28): far more sand than the flow can carry comes onto a steep bed of gravel.
        GrainLoads g = Walk(Falling(40, i => i <= 1 ? 0.005f : 0.1f), graded: 0.4f);
        float gravel = 0f;
        for (int c = 2; c < 39; c++)
        {
            float arrived = 0f, left = 0f;
            for (int k = 0; k < g.Count; k++)
            {
                arrived += g.DropLoad[k][c] - g.Added[k][c];
                left += g.Onward[k][c];
            }
            if (arrived < g.DropCapacity[c])
                continue;
            Assert.True(left <= arrived * 1.0001f, $"cell {c}: {arrived} came in and {left} went on");
            gravel += g.Added[0][c];
        }
        Assert.True(gravel > 0f);
    }

    [Theory]
    [InlineData(3f, 4f, 8f, 3f)]   // more settles than the flow would lift: it lifts what it wants
    [InlineData(3f, 4f, 2f, 1.5f)] // less settles: all sizes together lift that much
    [InlineData(3f, 4f, 0f, 0f)]   // nothing settles, nothing is exchanged
    [InlineData(0f, 0f, 2f, 0f)]
    public void TheBedGivesUpAtMostWhatSettles(float wanted, float all, float settling, float lifted) =>
        Assert.Equal(lifted, Principles.SedimentTransport.BedExchangeFloat(wanted, all, settling), 5);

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
