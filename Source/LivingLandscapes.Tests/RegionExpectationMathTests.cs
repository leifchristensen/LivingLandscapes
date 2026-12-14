using System.Collections.Generic;
using System.Linq;
using LivingLandscapes.Geology;
using UnityEngine;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>The zones and measures of "did the ground come out the way the region intends" (<see cref="RegionExpectationMath"/>).</summary>
public class RegionExpectationMathTests
{
    // One row: core, rim, between, then outside up to the reach.
    private static readonly float[] Weight = { 1f, 0.8f, 0.5f, 0.2f, 0.15f, 0.1f, 0f, 0f, 0f };

    [Fact]
    public void ZonesFollowTheWeightAndTheReach()
    {
        RegionZone[] zones = RegionExpectationMath.Zones(Weight, null, Weight.Length, 1, 2f);
        Assert.Equal(new[]
        {
            RegionZone.Core, RegionZone.Core, RegionZone.Rim, RegionZone.Rim, RegionZone.None,
            // The region (weight above 0.1) ends at cell 4: cells 5 and 6 are within 2 of it, 7 and 8 are not.
            RegionZone.Outside, RegionZone.Outside, RegionZone.None, RegionZone.None,
        }, zones);
    }

    [Fact]
    public void AnotherInstanceOfTheSameFeatureIsNotOutside()
    {
        var others = new float[Weight.Length];
        others[6] = 1f;
        RegionZone[] zones = RegionExpectationMath.Zones(Weight, others, Weight.Length, 1, 2f);
        Assert.Equal(RegionZone.Outside, zones[5]);
        Assert.Equal(RegionZone.None, zones[6]);
    }

    [Fact]
    public void MeanAndRangeUseOnlyTheCellsAsked()
    {
        var values = new[] { 1f, 3f, 100f, 5f };
        var zones = new[] { RegionZone.Core, RegionZone.Core, RegionZone.Core, RegionZone.Rim };
        Assert.Equal(2f, RegionExpectationMath.Mean(values, zones, RegionZone.Core, i => i != 2));
        Assert.True(float.IsNaN(RegionExpectationMath.Mean(values, zones, RegionZone.Outside, _ => true)));
        Assert.Equal(4f, RegionExpectationMath.Range(values, i => i != 2));
        Assert.Equal(0f, RegionExpectationMath.Range(values, _ => false));
    }

    [Fact]
    public void UpliftContrastIsPositiveWhenTheGroundIsAsIntended()
    {
        // A mountain 20 m above its surroundings on 80 m of relief; a valley 20 m below them.
        Assert.Equal(0.25f, RegionExpectationMath.UpliftContrast(50f, 30f, 80f, 1));
        Assert.Equal(0.25f, RegionExpectationMath.UpliftContrast(30f, 50f, 80f, -1));
        Assert.Equal(-0.25f, RegionExpectationMath.UpliftContrast(50f, 30f, 80f, -1));
        Assert.True(float.IsNaN(RegionExpectationMath.UpliftContrast(float.NaN, 30f, 80f, 1)));
        Assert.True(float.IsNaN(RegionExpectationMath.UpliftContrast(50f, 30f, 0f, 1)));
    }

    [Fact]
    public void RimSlopeIsComparedWithTheSteeperNeighbour()
    {
        Assert.Equal(2f, RegionExpectationMath.RimSlopeRatio(0.1f, 0.4f, 0.2f));
        Assert.Equal(0.5f, RegionExpectationMath.RimSlopeRatio(0.4f, 0.2f, 0.1f));
        Assert.True(float.IsNaN(RegionExpectationMath.RimSlopeRatio(float.NaN, 0.2f, 0.1f)));
        Assert.True(float.IsNaN(RegionExpectationMath.RimSlopeRatio(0f, 0.2f, 0f)));
    }

    [Fact]
    public void ReliefSlopeIsTheRegionAgainstOutside()
    {
        Assert.Equal(2f, RegionExpectationMath.ReliefSlopeRatio(0.4f, 0.2f));
        Assert.Equal(0.5f, RegionExpectationMath.ReliefSlopeRatio(0.1f, 0.2f));
        Assert.True(float.IsNaN(RegionExpectationMath.ReliefSlopeRatio(float.NaN, 0.2f)));
        Assert.True(float.IsNaN(RegionExpectationMath.ReliefSlopeRatio(0.2f, float.NaN)));
        Assert.True(float.IsNaN(RegionExpectationMath.ReliefSlopeRatio(0.2f, 0f)));
    }

    [Fact]
    public void RockContrastIsTheCoreAgainstOutside()
    {
        Assert.Equal(0.5f, RegionExpectationMath.RockContrast(1f, 2f));
        Assert.True(float.IsNaN(RegionExpectationMath.RockContrast(float.NaN, 2f)));
        Assert.True(float.IsNaN(RegionExpectationMath.RockContrast(1f, 0f)));
    }

    [Fact]
    public void MeanWithinTakesCoreAndRimOnly()
    {
        var zones = new[] { RegionZone.Core, RegionZone.Rim, RegionZone.Outside, RegionZone.None, RegionZone.Core };
        var values = new[] { 1f, 3f, 100f, 100f, 100f };
        Assert.Equal(2f, RegionExpectationMath.MeanWithin(values, zones, i => i < 4));
        Assert.True(float.IsNaN(RegionExpectationMath.MeanWithin(values, zones, _ => false)));
    }

    [Fact]
    public void PathShareIsByLengthAndLeavesOutWhatIsOffTheMap()
    {
        // A straight course from 10 cells west of a 101-wide map to its east side; the region covers the western half.
        var course = new List<Vector2> { new Vector2(-10f, 5f), new Vector2(100f, 5f) };
        float share = RegionExpectationMath.PathShare(new[] { course }, v => v.x < 50f ? 1f : 0f, 101, 11);
        Assert.InRange(share, 0.49f, 0.51f);
        Assert.True(float.IsNaN(RegionExpectationMath.PathShare(Enumerable.Empty<IReadOnlyList<Vector2>>(), _ => 1f, 101, 11)));
    }

    [Fact]
    public void PathShareCountsEveryLegAndASharedLegOnce()
    {
        // Two rivers meet at (50, 50) and share the leg east to the exit. The region covers the eastern half: the shared
        // leg (50 cells) is inside, the two arms (50 cells each) are not.
        var meeting = new Vector2(50f, 50f);
        var exit = new Vector2(100f, 50f);
        var west = new List<Vector2> { new Vector2(0f, 50f), meeting, exit };
        var north = new List<Vector2> { new Vector2(50f, 100f), meeting, exit };
        float share = RegionExpectationMath.PathShare(new[] { west, north }, v => v.x > 50f ? 1f : 0f, 101, 101);
        Assert.InRange(share, 0.32f, 0.35f);
    }
}
