using System.Collections.Generic;
using LivingLandscapes.Geology;
using UnityEngine;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// The delta region's apex (issue #274): a number of river widths up the world river from the shore, and no farther than where
/// the river enters the map, found by walking up the river from the shore along its bent course.
/// </summary>
public class DeltaRegionMathTests
{
    // Engelund and Hansen: sand per metre of width = 0.05 U^5 cf^1.5 / (g^2 R^2 D). A river of 3000 m^3 / s, 400 m wide, falling 2 in 10,000.
    [Fact]
    public void ARiversSolidsAreTheSandItsOwnFlowCarries()
    {
        var p = new SedimentSettings();
        double n = Principles.FlowResistance.DefaultManningN, h = System.Math.Pow(7.5 * n / System.Math.Sqrt(2e-4), 0.6), u = 7.5 / h, g = 9.81;
        double drag = g * n * n / System.Math.Pow(h, 1.0 / 3.0), grain = p.grains[p.grains.Count / 2].diameter / 1000.0;
        double expected = 400.0 * 0.05 * System.Math.Pow(u, 5) * System.Math.Pow(drag, 1.5) / (g * g * 1.65 * 1.65 * grain);
        Assert.InRange(DeltaRegionMath.SolidsPerSecond(3000.0, 400f, 2e-4f, p) / expected, 0.98, 1.02);
    }

    private const int Size = 100;
    private static bool OnMap(Vector2 f) => Mathf.Abs(f.x) <= 0.5f && Mathf.Abs(f.y) <= 0.5f;

    // Exit course runs down from the meeting at (0, 0.3) to the shore at (0, -0.5); one entry comes in from the east.
    private static readonly List<List<Vector2>> BentCourse = new List<List<Vector2>>
    {
        new List<Vector2> { new Vector2(0.6f, 0.3f), new Vector2(0.3f, 0.3f), new Vector2(0f, 0.3f) },
        new List<Vector2> { new Vector2(0f, 0.3f), new Vector2(0f, 0f), new Vector2(0f, -0.5f) },
    };

    [Fact]
    public void UpTheCourseRunsFromTheShoreUpTheExitThenUpTheMainEntry()
    {
        List<Vector2> way = DeltaRegionMath.UpTheCourse(new Vector2(0f, -0.5f), BentCourse);
        Assert.Equal(new Vector2(0f, -0.5f), way[0]);
        Assert.Equal(new Vector2(0f, 0.3f), way[3]);
        Assert.Equal(new Vector2(0.6f, 0.3f), way[way.Count - 1]);
    }

    [Fact]
    public void AlongFollowsTheBendsAndCarriesOnPastTheEnd()
    {
        List<Vector2> way = DeltaRegionMath.UpTheCourse(new Vector2(0f, -0.5f), BentCourse);
        Vector2 atBend = DeltaRegionMath.Along(way, 0.8f);
        Assert.Equal(0f, atBend.x, 4);
        Assert.Equal(0.3f, atBend.y, 4);
        Vector2 east = DeltaRegionMath.Along(way, 1.1f);
        Assert.Equal(0.3f, east.x, 4);
        Assert.Equal(0.3f, east.y, 4);
        Vector2 past = DeltaRegionMath.Along(way, 1.6f);
        Assert.Equal(0.8f, past.x, 4);
        Assert.Equal(0.3f, past.y, 4);
    }

    [Fact]
    public void MapEntryDistance_FollowsTheBentCourseToWhereItLeavesTheMap()
    {
        List<Vector2> way = DeltaRegionMath.UpTheCourse(new Vector2(0f, -0.5f), BentCourse);
        float s = DeltaRegionMath.MapEntryDistance(d => DeltaRegionMath.Along(way, d), Size, OnMap, out bool reachesMap);
        Assert.True(reachesMap);
        Assert.InRange(s, 1.29f, 1.31f); // 0.8 up the exit, then 0.5 east along the entry to the east edge
    }

    [Fact]
    public void MapEntryDistance_StartsWhereTheWayFirstLiesOnTheMap_AndSaysWhenItNeverDoes()
    {
        // The shore lies 0.2 beyond the south edge; the way runs straight north across the map.
        Vector2 North(float d) => new Vector2(0f, -0.7f + d);
        float s = DeltaRegionMath.MapEntryDistance(North, Size, OnMap, out bool reachesMap);
        Assert.True(reachesMap);
        Assert.InRange(s, 1.19f, 1.21f);
        DeltaRegionMath.MapEntryDistance(d => new Vector2(2f, d), Size, OnMap, out bool never);
        Assert.False(never);
    }

    [Fact]
    public void ARegionGivesWayWhereAnotherTakesOver()
    {
        // A disc of weight 1; another region takes over east of x = 0: the disc keeps its weight west of it and has none east.
        var disc = new RegionShape { kind = ShapeKind.Area, size = 0.3f, edge = 0.01f, reach = (at, warp) => at.x < 0f ? 1f : 0f };
        Assert.Equal(1f, FeatureShapeMath.WarpedWeight(disc, new Vector2(-0.1f, 0f), Vector2.zero), 3);
        Assert.Equal(0f, FeatureShapeMath.WarpedWeight(disc, new Vector2(0.1f, 0f), Vector2.zero), 3);
        Assert.Equal(0f, FeatureShapeMath.Reach(disc, new Vector2(0.1f, 0f), Vector2.zero));
    }

    [Fact]
    public void UpliftShare_FadesInsideAndOutsideRatesAlikeWhereAnotherRegionTakesOver()
    {
        // A valley: -0.5 inside, 0.8 outside. Whole where nothing takes over; half of each at half reach; nothing at none.
        Assert.Equal(-0.5f, FeatureShapeMath.UpliftShare(-0.5f, 0.8f, weight: 1f, reach: 1f), 5);
        Assert.Equal(0.8f, FeatureShapeMath.UpliftShare(-0.5f, 0.8f, weight: 0f, reach: 1f), 5);
        Assert.Equal(-0.25f, FeatureShapeMath.UpliftShare(-0.5f, 0.8f, weight: 1f, reach: 0.5f), 5);
        Assert.Equal(0f, FeatureShapeMath.UpliftShare(-0.5f, 0.8f, weight: 0.3f, reach: 0f), 5);
    }

    [Fact]
    public void ARegionsRockWeightIsWholeWhereItsUpliftGivesWay()
    {
        // The weight read without the reach is what a region's rock is laid with: unchanged inside a delta.
        var plateau = new RegionShape { kind = ShapeKind.Area, size = 0.3f, edge = 0.01f, reach = (at, warp) => 0f };
        Assert.Equal(1f, FeatureShapeMath.WarpedWeight(plateau, new Vector2(0.1f, 0f), Vector2.zero, withReach: false), 3);
        Assert.Equal(0f, FeatureShapeMath.WarpedWeight(plateau, new Vector2(0.1f, 0f), Vector2.zero), 3);
    }

    [Fact]
    public void TakesOverFrom_OnlyItsOwnAndEarlierStages()
    {
        // A delta (stage 1) takes over from the broad landforms (0) and its own stage, not from isolated hills laid after it (2).
        Assert.True(FeatureShapeMath.TakesOverFrom(taker: 1, other: 0));
        Assert.True(FeatureShapeMath.TakesOverFrom(taker: 1, other: 1));
        Assert.False(FeatureShapeMath.TakesOverFrom(taker: 1, other: 2));
    }

    [Fact]
    public void ARegionsMaskBoundsItsWeight()
    {
        // The delta's fan, land and map margin reach the weight through the mask: half kept where the mask says half.
        var fan = new RegionShape { kind = ShapeKind.Area, size = 0.3f, edge = 0.01f, mask = (at, warp) => at.y < 0f ? 0.5f : 0f };
        Assert.Equal(0.5f, FeatureShapeMath.WarpedWeight(fan, new Vector2(0f, -0.1f), Vector2.zero), 3);
        Assert.Equal(0f, FeatureShapeMath.WarpedWeight(fan, new Vector2(0f, 0.1f), Vector2.zero), 3);
    }

    [Fact]
    public void LobeReachIsFiniteBesideADirectionWithNoSea()
    {
        // Sea only to the south, 0.3 away; every other direction has none (infinite distance).
        var rays = new float[DeltaRegionMath.RayCount];
        for (int k = 0; k < rays.Length; k++)
            rays[k] = float.PositiveInfinity;
        int south = DeltaRegionMath.RayCount * 3 / 4;
        rays[south] = 0.3f;
        float straight = DeltaRegionMath.LobeReach(rays, Vector2.zero, new Vector2(0f, -0.1f), 0.3f, 0.03f);
        Assert.Equal(1f, straight, 4);
        float beside = DeltaRegionMath.LobeReach(rays, Vector2.zero, new Vector2(0.001f, -0.1f), 0.3f, 0.03f);
        Assert.False(float.IsNaN(beside));
        Assert.InRange(beside, 0f, 1f);
        float north = DeltaRegionMath.LobeReach(rays, Vector2.zero, new Vector2(0f, 0.1f), 0.3f, 0.03f);
        Assert.Equal(0f, north, 4);
    }

    [Fact]
    public void NoCourseGivesNoWay()
    {
        Assert.Null(DeltaRegionMath.UpTheCourse(Vector2.zero, null));
        Assert.Null(DeltaRegionMath.UpTheCourse(Vector2.zero, new List<List<Vector2>>()));
    }

    [Fact]
    public void TipDistance_IsTheRiverWidthsAsAShareOfTheMap()
    {
        Assert.Equal(0.48f, DeltaRegionMath.TipDistance(10f, 12f, 250, limit: 1f), 5);
        Assert.Equal(0.12f, DeltaRegionMath.TipDistance(10f, 3f, 250, limit: 1f), 5);
    }

    [Fact]
    public void TipDistance_IsNoFartherThanTheMapEntry()
    {
        Assert.Equal(0.2f, DeltaRegionMath.TipDistance(10f, 24f, 250, limit: 0.2f), 5);
    }

    [Fact]
    public void TipDistance_IsAtTheShoreWithNoWidthsOrNoRiver()
    {
        Assert.Equal(0f, DeltaRegionMath.TipDistance(0f, 12f, 250, limit: 1f));
        Assert.Equal(0f, DeltaRegionMath.TipDistance(10f, 0f, 250, limit: 1f));
    }

    [Fact]
    public void UpTheCourse_IsNoWayWhenTheShoreLiesOnTheCoursesOnlyUpstreamPoint()
    {
        // Test map d03: the rivers meet in the sea, so the shore is the exit course's first point and nothing lies upstream of it.
        var shore = new Vector2(0.19f, 0.11f);
        var course = new List<List<Vector2>> { new List<Vector2> { shore, new Vector2(0.11f, 1.25f) } };
        Assert.Null(DeltaRegionMath.UpTheCourse(shore, course));
    }

    [Fact]
    public void LobeReach_AWiderReachTakesInMoreOfTheCoast()
    {
        // A straight coast 0.2 south of the apex: a point 60 degrees off the straight way lies on a lobe 0.4 long.
        float[] rays = DeltaRegionMath.SeaAlongRays(Vector2.zero, Size, 1f, f => f.y <= -0.2f);
        var at = new Vector2(0.1f * Mathf.Sin(60f * Mathf.Deg2Rad), -0.1f * Mathf.Cos(60f * Mathf.Deg2Rad));
        Assert.Equal(0f, DeltaRegionMath.LobeReach(rays, Vector2.zero, at, 0.2f, 0.01f, lobeReach: 1.5f), 3);
        Assert.Equal(1f, DeltaRegionMath.LobeReach(rays, Vector2.zero, at, 0.2f, 0.01f, lobeReach: 2.5f), 3);
    }

    [Fact]
    public void TipDistance_StopsAtTheCeilingOnLengthsThatFollowRiverWidth()
    {
        // A huge river drawn 41 cells wide: 10 widths are 410 cells, the ceiling is 150 of a 250-cell map.
        Assert.Equal(150f / 250f, DeltaRegionMath.TipDistance(10f, 41f, 250, limit: 0.9f, ceilingCells: 150f), 5);
        // Below the ceiling nothing changes, and the map entry still limits it.
        Assert.Equal(104f / 250f, DeltaRegionMath.TipDistance(10f, 10.4f, 250, limit: 0.9f, ceilingCells: 150f), 5);
        Assert.Equal(0.3f, DeltaRegionMath.TipDistance(10f, 41f, 250, limit: 0.3f, ceilingCells: 150f), 5);
    }
}
