using System;
using System.Collections.Generic;
using LivingLandscapes.Geology;
using LivingLandscapes.Principles;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>A river's width, depth and speed carry its own flow, no more and no less (issue 275).</summary>
public class RiverFlowTests
{
    private const float N = 0.035f, MinDepth = 0.15f;
    private const int Length = 40;
    private static readonly ChannelGeometry Geometry = ChannelGeometry.TrueScale(0.04f);

    /// <summary>A straight river of <paramref name="water"/> model units, <paramref name="width"/> cells wide, on ground falling <paramref name="slope"/>.</summary>
    private static RiverFlow Straight(float water, float width, float slope, out float[] depth, out float full, out List<int> cells, out int[] receiver, out float[] filled, float seep = 0f)
    {
        cells = new List<int>();
        receiver = new int[Length];
        filled = new float[Length];
        depth = new float[Length];
        float[] widths = new float[Length], carried = new float[Length], seeps = new float[Length];
        full = Geometry.Depth(water);
        for (int c = 0; c < Length; c++)
        {
            cells.Add(c);
            receiver[c] = c + 1 < Length ? c + 1 : -1;
            filled[c] = 100f - slope * c;
            depth[c] = full;
            widths[c] = width;
            carried[c] = water;
            seeps[c] = seep;
        }
        return RiverFlow.Solve(cells, receiver, filled, carried, 1f, seeps, widths, depth, Length, Geometry, N, MinDepth);
    }

    [Theory]
    [InlineData(0.0002f)]
    [InlineData(0.002f)]
    [InlineData(0.02f)]
    public void WidthTimesDepthTimesSpeedIsTheRiversFlow(float slope)
    {
        float water = 100f * Geometry.ModelDischargePerCubicMetre, width = Geometry.MapWidth(water);
        RiverFlow flow = Straight(water, width, slope, out float[] depth, out _, out List<int> cells, out int[] receiver, out float[] filled);
        var discharge = new float[Length];
        Array.Fill(discharge, water);
        float[] speed = Hydraulics.Speeds(cells, receiver, null, null, discharge, filled, depth, Length, N, flow);
        for (int c = 0; c < Length; c++)
            Assert.InRange(width * depth[c] * speed[c], 99.5f, 100.5f);
    }

    [Fact]
    public void SteeperGroundMakesARiverShallower_AndNeverDeeperThanFull()
    {
        float water = 100f * Geometry.ModelDischargePerCubicMetre, width = Geometry.MapWidth(water);
        Straight(water, width, 0.00002f, out float[] flat, out float full, out _, out _, out _);
        Straight(water, width, 0.005f, out float[] steep, out _, out _, out _, out _);
        Straight(water, width, 0.01f, out float[] steeper, out _, out _, out _, out _);
        Assert.Equal(full, flat[10]);
        Assert.True(steep[10] < full && steeper[10] < steep[10]);
    }

    [Fact]
    public void ANarrowerStretchOfTheSameRiverRunsDeeper()
    {
        float water = 100f * Geometry.ModelDischargePerCubicMetre, width = Geometry.MapWidth(water);
        Straight(water, width, 0.01f, out float[] wide, out _, out _, out _, out _);
        Straight(water, 0.7f * width, 0.01f, out float[] narrow, out _, out _, out _, out _);
        Assert.True(narrow[10] > wide[10]);
    }

    [Fact]
    public void ATrickleIsDrawnAtTheLeastDepthAndCarriesSandAtItsOwn()
    {
        float water = 0.05f * Geometry.ModelDischargePerCubicMetre;
        RiverFlow flow = Straight(water, Geometry.MapWidth(water), 0.1f, out float[] depth, out _, out List<int> cells, out int[] receiver, out float[] filled);
        Assert.Equal(MinDepth, depth[10]);
        Assert.InRange(flow.OwnDepth[10], 0.001f, 0.1f);
        var discharge = new float[Length];
        Array.Fill(discharge, water);
        GrainLoads grains = GrainLoads.Create(new SedimentSettings(), N, cells, receiver, null, null, discharge, filled, depth, Length, flow);
        Assert.Equal(flow.OwnDepth[10], grains.Depth[10]);
        Assert.Equal(flow.PerWidth[10], grains.Depth[10] * grains.Speed[10], 4);
        Assert.Equal(MinDepth, depth[10]);
        // Deeper than drawn at least: as it stands (held back by a junction or a scour).
        Assert.Equal(0.4f, flow.CarryingDepth(10, 0.4f));
    }

    [Fact]
    public void WaterThatSeepsThroughTheGroundIsNoRiver()
    {
        RiverFlow flow = Straight(1000f, 1f, 0.01f, out float[] depth, out float full, out _, out _, out _, seep: 1000f);
        Assert.Equal(0f, flow.PerWidth[10]);
        Assert.Equal(full, depth[10]);
    }

    [Fact]
    public void TheDepthForAFlowGivesThatFlowBackThroughManning()
    {
        // A gentle slope, where the flow stays below its critical speed: q = d^(5/3) sqrt(S) / n.
        float d = FlowResistance.DepthForFlowFloat(2f, 0.001f, N);
        Assert.Equal(2.0, Math.Pow(d, 5.0 / 3.0) * Math.Sqrt(0.001) / N, 4);
        Assert.Equal(2.0, d * FlowResistance.Speed(d, 0.001, N), 3);
    }

    [Fact]
    public void OnASteepSlopeTheDepthStopsAtTheCriticalDepth()
    {
        float d = FlowResistance.DepthForFlowFloat(2f, 0.2f, N);
        Assert.Equal(Math.Pow(4.0 / PhysicalConstants.Gravity, 1.0 / 3.0), d, 5);
        Assert.Equal(Math.Sqrt(PhysicalConstants.Gravity * d), 2f / d, 4);
        Assert.Equal(0f, FlowResistance.DepthForFlowFloat(0f, 0.01f, N));
        Assert.True(float.IsPositiveInfinity(FlowResistance.DepthForFlowFloat(2f, 0f, N)));
    }

    [Fact]
    public void WhereTheRoutingDividesARiverItReadsTheSameDepthAsTheChannelGets()
    {
        float water = 100f * Geometry.ModelDischargePerCubicMetre;
        Straight(water, Geometry.MapWidth(water), 0.004f, out float[] depth, out _, out _, out _, out _);
        Assert.Equal(depth[10], RiverFlow.DepthOnSlope(water, 0.004f, Geometry, N), 3);
    }

    /// <summary>Issue 391, owner 2026-12-31: once a stream has surfaced the ground takes no more of it, so its water adds up where streams join and divide.</summary>
    [Theory]
    [InlineData(500f, 625f, false, 625f)]   // a seep: all of it in the ground
    [InlineData(700f, 625f, false, 0f)]     // the water comes up: the stream has all of it
    [InlineData(10000f, 625f, true, 0f)]    // a stream along its way
    [InlineData(500f, 10000f, true, 0f)]    // and on a flat valley floor, where no new stream would begin
    public void Ground_takes_water_only_above_the_start_of_a_stream(float water, float seepCapacity, bool runsAbove, float taken) =>
        Assert.Equal(taken, RiverFlow.TakenByGround(water, seepCapacity, runsAbove));
}
