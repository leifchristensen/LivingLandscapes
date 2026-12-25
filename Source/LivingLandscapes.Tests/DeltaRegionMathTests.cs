using System.Collections.Generic;
using LivingLandscapes.Geology;
using UnityEngine;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// The delta region's apex (issue #274): it is where the world river leaves the high ground that holds it in, found by walking
/// up the river from the shore. With a bent course the walk follows the bends, so bluffs laid along them are found.
/// </summary>
public class DeltaRegionMathTests
{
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
    public void ApexIsWhereTheBentRiverLeavesItsBluffs()
    {
        // Bluffs either side of the east-west entry leg only (north and south of it, east of x = 0.2).
        bool High(Vector2 f) => f.x > 0.2f && Mathf.Abs(f.y - 0.3f) > 0.05f;
        List<Vector2> way = DeltaRegionMath.UpTheCourse(new Vector2(0f, -0.5f), BentCourse);
        float s = DeltaRegionMath.ConfinementExit(d => DeltaRegionMath.Along(way, d), Size, OnMap, High,
            out bool confined, out bool reachesMap);
        Assert.True(reachesMap);
        Assert.True(confined);
        Assert.InRange(s, 0.99f, 1.03f); // 0.8 up the exit, then 0.2 east to where the bluffs begin
    }

    [Fact]
    public void AStraightWalkUpTheMainRiverMissesBluffsAlongItsBends()
    {
        // The same bluffs; the straight way goes on north from the meeting instead of east along the entry.
        bool High(Vector2 f) => f.x > 0.2f && Mathf.Abs(f.y - 0.3f) > 0.05f;
        float s = DeltaRegionMath.ConfinementExit(new Vector2(0f, 0.3f), new Vector2(0f, 1f), new Vector2(0f, -0.5f), Size, OnMap, High,
            out bool confined, out _);
        Assert.False(confined);
        Assert.InRange(s, 0.99f, 1.01f); // to the north edge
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
    public void FirstAlongFindsTheCoastalPlainsInnerEdgeUpTheRiver()
    {
        // Shore at the south edge; the plain is 0.3 of the map width deep; the river runs straight north.
        List<Vector2> way = DeltaRegionMath.UpTheCourse(new Vector2(0f, -0.5f), BentCourse);
        bool found = DeltaRegionMath.FirstAlong(d => DeltaRegionMath.Along(way, d), Size, OnMap, f => f.y + 0.5f >= 0.3f, out float s);
        Assert.True(found);
        Assert.InRange(s, 0.29f, 0.31f);
    }

    [Fact]
    public void FirstAlongReportsTheMapsEdgeWhenThePlainReachesIt()
    {
        List<Vector2> way = DeltaRegionMath.UpTheCourse(new Vector2(0f, -0.5f), BentCourse);
        bool found = DeltaRegionMath.FirstAlong(d => DeltaRegionMath.Along(way, d), Size, OnMap, f => false, out float s);
        Assert.False(found);
        Assert.InRange(s, 1.29f, 1.31f); // 0.8 up the exit, then 0.5 east along the entry to the east edge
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
    public void TipDistance_IsNoFartherThanTheHighGroundOrTheMapEntry()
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
}
