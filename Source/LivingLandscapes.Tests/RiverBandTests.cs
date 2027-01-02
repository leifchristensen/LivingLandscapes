using System;
using System.Collections.Generic;
using System.Linq;
using LivingLandscapes.Geology;
using UnityEngine;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// The world river's band (issue 293; design PHASE2-DESIGN.md 4.2 and 5.1): the valley width law, the bending band shape
/// and the bent centre line drawn the way vanilla bends its rivers.
/// </summary>
public class RiverBandTests
{
    // Relief (m) and landform wavelength (m) per hilliness, from EnvironmentLayers.xml.
    private static readonly (string name, double relief, double wavelength)[] Classes =
    {
        ("Flat", 4, 125), ("SmallHills", 20, 200), ("LargeHills", 70, 300), ("Mountainous", 180, 300), ("Impassable", 300, 300),
    };

    // Creek, River, LargeRiver, HugeRiver (map cells): the widths the valley width law was designed on. The game now draws
    // the classes at the landscape scale (issue 388), wider than these; the law is tested on these numbers.
    private static readonly double[] Widths = { 3, 6, 12, 24 };

    private static double G(int c) => ValleyWidth.Gradient(Classes[c].relief, Classes[c].wavelength);

    private static ValleyWidth Law() => new ValleyWidth(G(1), G(4), G(0), Widths[0], Widths[3]);

    [Fact]
    public void ChannelWidthCount_MatchesTheDesignTable_InsideTheClamp()
    {
        double[] expected = { 19.9, 12.5, 8.8, 6.0, 4.9 };
        for (int c = 0; c < Classes.Length; c++)
        {
            double n = Law().Count(G(c));
            Assert.InRange(n, expected[c] - 0.1, expected[c] + 0.1);
            Assert.InRange(n, ValleyWidth.MinCount + 0.01, ValleyWidth.MaxCount - 0.01);
        }
    }

    [Fact]
    public void WorkedTable_Within1Cell()
    {
        // Design 5.1, 250 map: half strength (map cells) per hilliness and river size.
        double[,] half =
        {
            { 32, 39, 45, 50 }, { 27, 35, 41, 46 }, { 23, 31, 38, 44 }, { 18, 27, 34, 40 }, { 12, 25, 32, 39 },
        };
        for (int c = 0; c < 5; c++)
        {
            for (int s = 0; s < 4; s++)
                Assert.InRange(Law().HalfStrength(G(c), Widths[s], 250), half[c, s] - 1, half[c, s] + 1);
        }
    }

    [Theory]
    [InlineData(200)]
    [InlineData(250)]
    [InlineData(325)]
    public void FloorAndCeiling_HoldTheSmallestAndLargestValley(double mapWidth)
    {
        ValleyWidth law = Law();
        Assert.Equal(0.05 * mapWidth, law.HalfStrength(G(4), Widths[0], mapWidth), 6);
        Assert.Equal(0.20 * mapWidth, law.HalfStrength(G(0), Widths[3], mapWidth), 6);
        for (int c = 0; c < 5; c++)
        {
            for (int s = 0; s < 4; s++)
            {
                if ((c == 4 && s == 0) || (c == 0 && s == 3))
                    continue;
                double h = law.HalfStrength(G(c), Widths[s], mapWidth);
                Assert.True(h > 0.05 * mapWidth && h < 0.20 * mapWidth, $"class {c} size {s}: {h}");
            }
        }
    }

    [Fact]
    public void ValleyWidens_WithRiverSize_AndNarrows_WithSteepness()
    {
        ValleyWidth law = Law();
        for (int c = 0; c < 5; c++)
        {
            for (int s = 1; s < 4; s++)
                Assert.True(law.HalfStrength(G(c), Widths[s], 250) > law.HalfStrength(G(c), Widths[s - 1], 250));
        }
        for (int s = 0; s < 4; s++)
        {
            for (int c = 1; c < 5; c++)
                Assert.True(law.HalfStrength(G(c), Widths[s], 250) < law.HalfStrength(G(c - 1), Widths[s], 250));
        }
        Assert.True(law.HalfStrength(G(3), Widths[3], 250) >= 1.1 * law.HalfStrength(G(3), Widths[1], 250));
    }

    [Fact]
    public void TrunkWiderThanAHugeRiver_StaysAtTheCeiling()
    {
        double trunk = Principles.HydraulicGeometry.JoinedWidth(24, 24);
        Assert.Equal(0.20 * 250, Law().HalfStrength(G(0), trunk, 250), 6);
    }

    [Fact]
    public void OuterExtent_PutsHalfStrengthAt60Percent()
    {
        double h = Law().HalfStrength(G(1), 12, 250);
        Assert.Equal(h / 0.6, Law().OuterExtent(G(1), 12, 250), 6);
    }

    [Fact]
    public void LocalGradient_HardOrRisingLand_GivesANarrowerValley()
    {
        double tile = G(1);
        double hard = ValleyWidth.LocalGradient(tile, 1.0, 0.5, 1.0, 1.0); // half as erodible: steeper
        double soft = ValleyWidth.LocalGradient(tile, 1.0, 2.0, 1.0, 1.0);
        Assert.True(hard > tile && soft < tile);
        Assert.True(Law().HalfStrength(hard, 12, 250) < Law().HalfStrength(soft, 12, 250));
        Assert.Equal(tile, ValleyWidth.LocalGradient(tile, 0, 1, 1, 1)); // no uplift here (U <= 0): the tile's gradient
    }

    [Fact]
    public void Polyline_IsWideWhereItsVertexIsWide_AndSlimWhereSlim()
    {
        var line = new List<Vector2> { new Vector2(0f, 0f), new Vector2(1f, 0f) };
        var sizes = new List<float> { 0.02f, 0.10f };
        var edges = new List<float> { 0.01f, 0.05f };
        // 0.06 off the line: outside the slim end's reach, inside the wide end's core.
        Assert.Equal(0f, FeatureShapeMath.PolylineWeight(new Vector2(0f, 0.06f), line, sizes, edges));
        Assert.Equal(1f, FeatureShapeMath.PolylineWeight(new Vector2(1f, 0.04f), line, sizes, edges));
        Assert.Equal(1f, FeatureShapeMath.PolylineWeight(new Vector2(0.5f, 0f), line, sizes, edges));
    }

    [Fact]
    public void Polyline_TakesTheStrongestSegment_AndNeverJoinsTwoPieces()
    {
        var points = new List<Vector2> { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
        var sizes = Enumerable.Repeat(0.05f, 4).ToList();
        var edges = Enumerable.Repeat(0.02f, 4).ToList();
        var pieces = new List<int> { 0, 2 };
        // Between the pieces, where a segment from (1,0) to (0,1) would run, there is no band.
        Assert.Equal(0f, FeatureShapeMath.PolylineWeight(new Vector2(0.5f, 0.5f), points, sizes, edges, pieces));
        Assert.True(FeatureShapeMath.PolylineWeight(new Vector2(0.5f, 0.5f), points, sizes, edges) > 0.9f);
        Assert.Equal(1f, FeatureShapeMath.PolylineWeight(new Vector2(0.5f, 1f), points, sizes, edges, pieces));
        Assert.Equal(1f, FeatureShapeMath.PeakWeight(ShapeKind.Polyline, BandSide.Both, 0.05f, 0.02f, sizes, edges));
    }

    // A smooth stand-in for vanilla's two-octave Perlin at frequency 0.007, about -1..1.
    private static Func<float, float> Noise(int seed) =>
        x => (float)(0.6 * Math.Sin(2 * Math.PI * 0.007 * x + seed) + 0.4 * Math.Sin(2 * Math.PI * 0.014 * x + 2.1 * seed));

    private static WorldRiverCourse.Conditions Soft(Func<Vector2, float> erodibility = null, float age = 1000f) => new WorldRiverCourse.Conditions
    {
        Erodibility = erodibility ?? (_ => 0.5f), AgeInWidths = _ => age, SeedWidths = 0.3f,
        Seed = x => (float)(0.6 * Math.Sin(0.57 * x + 1.0) + 0.4 * Math.Sin(1.3 * x)),
        Growth = new MeanderGrowth.Settings { MapSizeX = 250, MapSizeZ = 250 },
    };

    private static List<Vector2> Grown(Vector2 from, Vector2 to, float width, WorldRiverCourse.Conditions conditions, out MeanderGrowth.Result result)
    {
        List<Vector2> line = WorldRiverCourse.Straight(from, to);
        return WorldRiverCourse.Grow(line, Enumerable.Repeat(width, line.Count).ToList(), -1, Vector2.zero, conditions, out _, out result);
    }

    [Theory]
    [InlineData(4f)]
    [InlineData(7.5f)]
    public void ValleyLine_KeepsItsEnds_GrowsForItsAge_AndStaysOnTheMap(float width)
    {
        // The ends may lie one model cell beyond the map.
        Vector2 a = new Vector2(-2f, 120f), b = new Vector2(251f, 130f);
        List<Vector2> line = Grown(a, b, width, Soft(), out MeanderGrowth.Result result);
        Assert.Equal(a, line[0]);
        Assert.Equal(b, line[line.Count - 1]);
        Assert.True(result.ReachedAge, $"stopped at {result.Sinuosity} after {result.Steps} steps");
        Assert.All(line.Skip(1).Take(line.Count - 2), q => Assert.True(q.x >= 0f && q.y >= 0f && q.x <= 250f && q.y <= 250f, $"{q} off the map"));
    }

    [Fact]
    public void ValleyLine_BendsAllAlong_NotOnlyWhereBendsPileUpAtTheExit()
    {
        // Tile 91886: bends travel downstream; held at the map's edge they piled up there and the rest of the river stayed straight.
        List<Vector2> line = Grown(new Vector2(140f, 250f), new Vector2(156f, 0f), 6f, Soft(), out MeanderGrowth.Result result);
        Assert.True(result.ReachedAge, $"stopped at {result.Sinuosity} after {result.Steps} steps");
        foreach ((float low, float high) in new[] { (10f, 85f), (85f, 165f), (165f, 240f) })
        {
            List<Vector2> part = line.Where(q => q.y > low && q.y < high).ToList();
            Assert.True(part.Max(q => q.x) - part.Min(q => q.x) > 10f, $"straight between {low} and {high}");
        }
    }

    [Theory]
    [InlineData(6f, 9f, 1f)]
    [InlineData(6f, 9f, 2f)]
    [InlineData(6f, 9f, 3f)]
    [InlineData(17f, 24f, 1f)]
    [InlineData(17f, 24f, 2f)]
    [InlineData(17f, 24f, 3f)]
    public void WhereRiversMeet_TheLineRunsOnUnbroken_AndTheMeetingStays(float above, float below, float seed)
    {
        // Random map riqf8tt: the line below the meeting was left where it had grown, 95 cells off, with one straight leg across the gap.
        Vector2 a = new Vector2(0f, 40f), hub = new Vector2(78f, 81f), b = new Vector2(200f, 0f);
        List<Vector2> line = WorldRiverCourse.Straight(a, hub);
        int held = line.Count - 1;
        line.AddRange(WorldRiverCourse.Straight(hub, b).Skip(1));
        List<float> width = Enumerable.Range(0, line.Count).Select(i => i < held ? above : below).ToList();
        WorldRiverCourse.Conditions conditions = Soft(age: 104f);
        conditions.Growth.LongestFollowingLength = 150f;
        conditions.Seed = x => (float)(0.6 * Math.Sin(0.57 * x + seed) + 0.4 * Math.Sin(1.3 * x + 2.1 * seed));
        List<Vector2> grown = WorldRiverCourse.Grow(line, width, held, new Vector2(1f, 0f), conditions, out int split, out MeanderGrowth.Result result);
        Assert.Equal(hub, grown[split]);
        Assert.Contains(result.Line, node => (new Vector2(node.X, node.Z) - hub).magnitude < 1f);
        for (int i = 1; i < grown.Count; i++)
            Assert.True((grown[i] - grown[i - 1]).magnitude < 4f, $"{(grown[i] - grown[i - 1]).magnitude:F1} cells in one step at {grown[i - 1]}, meeting at step {split}, here {i}");
    }

    /// <summary>Rivers joining one of 10 cells wide that runs along z = 100. Width is the root of the flow.</summary>
    private static WorldRiverCourse.Joined Rivers(params (float flow, Vector2[] line)[] others) => Rivers(q => q, others);

    private static WorldRiverCourse.Joined Rivers(Func<Vector2, Vector2> heldAt, params (float flow, Vector2[] line)[] others)
    {
        var lines = new List<List<Vector2>> { WorldRiverCourse.Straight(new Vector2(0f, 100f), new Vector2(200f, 100f)) };
        foreach ((float _, Vector2[] line) in others)
        {
            var points = new List<Vector2> { line[0] };
            for (int i = 1; i < line.Length; i++)
                points.AddRange(WorldRiverCourse.Straight(line[i - 1], line[i]).Skip(1));
            lines.Add(points);
        }
        return new WorldRiverCourse.Joined(lines, new[] { 100f }.Concat(others.Select(o => o.flow)).ToList(), flow => (float)Math.Sqrt(flow), heldAt);
    }

    [Fact]
    public void ASideRiver_EndsWhereItsWaterFirstTouchesTheOther()
    {
        WorldRiverCourse.Joined rivers = Rivers((36f, new[] { new Vector2(60f, 200f), new Vector2(60f, 0f) }));
        List<Vector2> course = rivers.Course(1);
        // 5 and 3 cells to either bank and half a cell drawn beyond each: 9 cells apart.
        int onRiver = rivers.ReachesFirstAt(1);
        Assert.Equal(60, onRiver);
        Assert.Equal(-90f, rivers.Arrives(1), 1);
        Assert.True(rivers.Settled);
        Assert.Equal(109f, course[course.Count - (201 - onRiver) - 1].y, 1);
        Assert.Equal(rivers.Course(0).Skip(onRiver), course.Skip(course.Count - (201 - onRiver)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARiverIsAsWideAsAllTheWaterThatJoinsItAbove_WhicheverIsPlacedFirst(bool wideOneFirst)
    {
        // Passes 12 cells off: clear of the first river's own 10 cells, not of the 30 cells it has below the join.
        (float, Vector2[]) passing = (4f, new[] { new Vector2(80f, 200f), new Vector2(80f, 112f), new Vector2(180f, 112f), new Vector2(180f, 100f) });
        (float, Vector2[]) above = (800f, new[] { new Vector2(20f, 200f), new Vector2(20f, 100f) });
        WorldRiverCourse.Joined rivers = wideOneFirst ? Rivers(above, passing) : Rivers(passing, above);
        Assert.Equal(80, rivers.ReachesFirstAt(wideOneFirst ? 2 : 1));
    }

    [Theory]
    [InlineData(false, 180)]
    [InlineData(true, 80)]
    public void RiversTouch_ByTheCellsTheMapHoldsThemOn(bool onCells, int joins)
    {
        // Passes 9.4 cells off, 9 touch; on a grid of 2 cells it is held 8 off.
        WorldRiverCourse.Joined rivers = Rivers(q => onCells ? new Vector2(2f * (float)Math.Floor(q.x / 2f), 2f * (float)Math.Floor(q.y / 2f)) : q,
            (36f, new[] { new Vector2(80f, 200f), new Vector2(80f, 109.4f), new Vector2(180f, 109.4f), new Vector2(180f, 100f) }));
        Assert.InRange(rivers.ReachesFirstAt(1), joins - 1, joins + 1);
    }

    [Fact]
    public void ARiverThatJoinsASideRiver_ReachesTheFirstWhereThatOneDoes()
    {
        WorldRiverCourse.Joined rivers = Rivers((36f, new[] { new Vector2(60f, 200f), new Vector2(60f, 100f) }), (4f, new[] { new Vector2(0f, 160f), new Vector2(120f, 160f) }));
        Assert.Equal(rivers.ReachesFirstAt(1), rivers.ReachesFirstAt(2));
        Assert.Equal(new Vector2(200f, 100f), rivers.Course(2).Last());
        Assert.Contains(rivers.Course(2), q => q == new Vector2(60f, 150f));
        Assert.Equal(0, rivers.ReachesFirstAt(0));
    }

    [Fact]
    public void ARiverThatTouchesNone_JoinsWhereItComesNearest()
    {
        WorldRiverCourse.Joined rivers = Rivers((4f, new[] { new Vector2(90f, 200f), new Vector2(90f, 130f) }));
        Assert.Equal(90, rivers.ReachesFirstAt(1));
        Assert.Equal(new Vector2(200f, 100f), rivers.Course(1).Last());
    }

    [Theory]
    [InlineData(3f)]
    [InlineData(16f)]
    [InlineData(34f)]
    [InlineData(60f)]
    public void ValleyLine_GrownForItsAge_EndsAtThatAge_AtAnyWidth(float width)
    {
        // A step longer than the nodes are apart folded the line over itself, and it grew without end (issue 447).
        WorldRiverCourse.Conditions conditions = Soft();
        conditions.Growth.LongestFollowingLength = 150f;
        List<Vector2> line = Grown(new Vector2(0f, 120f), new Vector2(250f, 130f), width, conditions, out MeanderGrowth.Result result);
        Assert.True(result.Steps < conditions.Growth.MaxSteps && result.Line.Count < conditions.Growth.MaxNodes, $"stopped after {result.Steps} steps, {result.Line.Count} nodes");
        Assert.True(result.Sinuosity > 1.05f, $"{result.Sinuosity}");
        Assert.All(line, q => Assert.True(q.x >= 0f && q.y >= 0f && q.x <= 250f && q.y <= 250f, $"{q} off the map"));
    }

    [Fact]
    public void ValleyLine_CloseAlongTheEdge_LeavesTheMapOnlyAtItsEnds()
    {
        List<Vector2> line = Grown(new Vector2(0f, 25f), new Vector2(250f, 40f), 6f, Soft(), out _);
        Assert.All(line.Skip(12).Take(line.Count - 24), q => Assert.True(q.x > 2f && q.x < 248f && q.y > 2f && q.y < 248f, $"({q.x}, {q.y}) at the edge"));
    }

    [Fact]
    public void ValleyLine_BendsInSoftRock_AndHardlyInHard()
    {
        Vector2 a = new Vector2(0f, 125f), b = new Vector2(250f, 125f);
        List<Vector2> line = Grown(a, b, 5f, Soft(q => q.x < 125f ? 0.02f : 0.6f), out _);
        float hard = line.Where(q => q.x > 20f && q.x < 110f).Max(q => Math.Abs(q.y - 125f));
        float soft = line.Where(q => q.x > 140f && q.x < 230f).Max(q => Math.Abs(q.y - 125f));
        Assert.True(soft > 3f * hard, $"swings {soft} in soft rock, {hard} in hard");
    }

    [Fact]
    public void ValleyLine_HoldsTheMeeting_AndLeavesItAlongTheJoinedMomentum()
    {
        Vector2 a = new Vector2(0f, 60f), hub = new Vector2(125f, 125f), b = new Vector2(250f, 125f);
        List<Vector2> line = WorldRiverCourse.Straight(a, hub);
        int held = line.Count - 1;
        line.AddRange(WorldRiverCourse.Straight(hub, b).Skip(1));
        Vector2 leaving = new Vector2(0.958f, 0.287f);
        List<Vector2> grown = WorldRiverCourse.Grow(line, Enumerable.Repeat(6f, line.Count).ToList(), held, leaving, Soft(age: 15f), out int split, out _);
        Assert.Equal(hub, grown[split]);
        Vector2 left = grown[split + 4] - grown[split];
        Assert.True((left.x * leaving.x + left.y * leaving.y) / left.magnitude > 0.9f, $"leaves along " + string.Join(" ", grown.Skip(split - 6).Take(16).Select(q => $"({q.x:F1},{q.y:F1})")));
    }

    /// <summary>
    /// The grown line is moved to pass through the world's points, which pushed reaches of it into each other's water: the river ran
    /// beside itself in one bed, half as wide as its water makes it (issue 391). Each side of the meeting is free of that.
    /// </summary>
    [Fact]
    public void ValleyLine_LaidThroughTheWorldsPoints_NowhereRunsBesideItself()
    {
        const float width = 10f;
        foreach (int k in new[] { 0, 7, 9, 11 })
        {
            var random = new System.Random(k);
            float Next(float from, float range) => from + range * (float)random.NextDouble();
            Vector2 start = new Vector2(250f, Next(20f, 210f)), hub = new Vector2(Next(90f, 70f), Next(90f, 70f)), end = new Vector2(0f, Next(20f, 210f));
            List<Vector2> line = WorldRiverCourse.Straight(start, hub);
            int held = line.Count - 1;
            line.AddRange(WorldRiverCourse.Straight(hub, end).Skip(1));
            float[] phases = Enumerable.Range(0, 12).Select(_ => Next(0f, 6.28f)).ToArray();
            WorldRiverCourse.Conditions conditions = Soft(_ => 1f, age: 104f);
            conditions.SeedWidths = 0.2f;
            conditions.Seed = x => phases.Select((phase, i) => MathF.Sin(x * 0.12f * (i + 1) + phase) / 5f).Sum();
            List<Vector2> grown = WorldRiverCourse.Grow(line, Enumerable.Repeat(width, line.Count).ToList(), held, (end - hub).normalized, conditions, out int split, out _);
            Assert.Equal(line[0], grown[0]);
            Assert.Equal(hub, grown[split]);
            Assert.Equal(line[line.Count - 1], grown[grown.Count - 1]);
            foreach (List<Vector2> side in new[] { grown.Take(split + 1).ToList(), grown.Skip(split).ToList() })
            {
                for (int i = 0; i < side.Count; i++)
                {
                    float along = 0f;
                    for (int j = i + 1; j < side.Count; j++)
                    {
                        along += (side[j] - side[j - 1]).magnitude;
                        // A cell and a half of slack: the nodes lie a cell apart.
                        Assert.True(along < 4f * width + 1.5f || (side[j] - side[i]).magnitude > width - 1.5f, $"river {k}: {side[i]} and {side[j]}, {along:F0} cells apart along it");
                    }
                }
            }
        }
    }

    // Uniform land of uplift 1 and erodibility 1 on a 40 x 40 model grid, all land unless told otherwise.
    private static LandMeans Uniform(float uplift = 1f, float erodibility = 1f, Func<int, bool> land = null) =>
        new LandMeans(Enumerable.Repeat(uplift, 1600).ToArray(), Enumerable.Repeat(erodibility, 1600).ToArray(), land ?? (i => true), 40, 40);

    [Fact]
    public void UniformLand_GivesExactlyTheTileWidth()
    {
        ValleyWidth law = Law();
        LandMeans land = Uniform();
        Assert.True(land.InBox(0, 0, 39, 39, out double u, out double k));
        for (int c = 0; c < 5; c++)
        {
            double w = land.OuterExtentAt(law, G(c), 12, 250, 20, 20, 2.5, 0.5, true, u, k);
            Assert.Equal(law.OuterExtent(G(c), 12, 250), w, 9);
        }
    }

    [Fact]
    public void MoreUpliftOrLessErodibleLand_NarrowsAMidClass_AndNeverWidensAny()
    {
        ValleyWidth law = Law();
        for (int c = 0; c < 5; c++)
        {
            for (int s = 0; s < 4; s++)
            {
                double tile = law.OuterExtent(G(c), Widths[s], 250);
                double rising = law.OuterExtent(ValleyWidth.LocalGradient(G(c), 2, 1, 1, 1), Widths[s], 250);
                double hard = law.OuterExtent(ValleyWidth.LocalGradient(G(c), 1, 0.5, 1, 1), Widths[s], 250);
                Assert.True(rising <= tile + 1e-9 && hard <= tile + 1e-9);
            }
        }
        // SmallHills River: strictly narrower.
        Assert.True(law.OuterExtent(ValleyWidth.LocalGradient(G(1), 2, 1, 1, 1), 6, 250) < law.OuterExtent(G(1), 6, 250));
        Assert.True(law.OuterExtent(ValleyWidth.LocalGradient(G(1), 1, 0.5, 1, 1), 6, 250) < law.OuterExtent(G(1), 6, 250));
    }

    [Fact]
    public void AClassOnTheFloor_StaysOnTheFloor()
    {
        ValleyWidth law = Law();
        double floor = law.OuterExtent(G(4), Widths[0], 250);
        Assert.Equal(floor, law.OuterExtent(ValleyWidth.LocalGradient(G(4), 2, 0.5, 1, 1), Widths[0], 250), 9);
    }

    [Fact]
    public void ADiscWithNoLand_KeepsTheTileWidth()
    {
        ValleyWidth law = Law();
        // Land only in the left half; a disc round (35, 20) of radius 5 holds none (the right half is sea).
        LandMeans land = Uniform(uplift: 3f, land: i => i % 40 < 20);
        Assert.True(land.InBox(0, 0, 39, 39, out double u, out double k));
        double tileWidth = law.OuterExtent(G(1), 12, 250);
        float rCells = (float)(0.5 * tileWidth / 2.5);
        Assert.False(land.InDisc(35f, 20f, Math.Min(rCells, 4f), out _, out _));
        Assert.Equal(tileWidth, land.OuterExtentAt(law, G(1), 12, 250, 39.9f, 20f, 50.0, 0.5, true, u, k), 9);
    }

    [Fact]
    public void DegenerateWidthCurve_GivesNoNaN()
    {
        var law = new ValleyWidth(G(1), G(1), G(1), 6, 6);
        double h = law.HalfStrength(G(1), 6, 250);
        Assert.False(double.IsNaN(h));
    }

    [Fact]
    public void EraseLoops_CutsALoopBackToItsFirstVisit()
    {
        List<int> cells = PrescribedCourse.EraseLoops(new[] { 1, 2, 3, 4, 2, 5 });
        Assert.Equal(new[] { 1, 2, 5 }, cells);
    }
}
