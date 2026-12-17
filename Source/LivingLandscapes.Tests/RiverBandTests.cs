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

    private static readonly double[] Widths = { 3, 6, 12, 24 }; // Creek, River, LargeRiver, HugeRiver (map cells)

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

    [Theory]
    [InlineData(4f, 3f)]
    [InlineData(30f, 24f)]
    public void BentLeg_KeepsItsEnds_AndNoBendTighterThanTheLaw(float widthOnMap, float channel)
    {
        Vector2 a = new Vector2(10f, 20f), b = new Vector2(180f, 140f);
        List<Vector2> line = WorldRiverCourse.Bend(a, b, widthOnMap, channel, Noise(3), out _, out _);
        Assert.Equal(a, line[0]);
        Assert.Equal(b, line[line.Count - 1]);
        Assert.True(WorldRiverCourse.TightestRadius(line) >= Principles.FlowMomentum.MinBendRadius(channel, 2.5));
        for (int k = 1; k < line.Count; k++)
            Assert.InRange((line[k] - line[k - 1]).magnitude, 0.5f, 3f); // samples about one map cell apart
    }

    [Fact]
    public void BentLeg_SameSeedSameCourse()
    {
        Vector2 a = new Vector2(0f, 0f), b = new Vector2(200f, 50f);
        List<Vector2> one = WorldRiverCourse.Bend(a, b, 14f, 12f, Noise(5), out _, out _);
        List<Vector2> two = WorldRiverCourse.Bend(a, b, 14f, 12f, Noise(5), out _, out _);
        Assert.Equal(one, two);
    }

    [Fact]
    public void BentLeg_AHugeRiverBendsMoreGentlyThanACreek()
    {
        Vector2 a = new Vector2(0f, 0f), b = new Vector2(240f, 0f);
        double creek = WorldRiverCourse.TightestRadius(WorldRiverCourse.Bend(a, b, 4f, 3f, Noise(7), out _, out _));
        double huge = WorldRiverCourse.TightestRadius(WorldRiverCourse.Bend(a, b, 30f, 24f, Noise(7), out _, out _));
        Assert.True(huge > creek, $"huge {huge} creek {creek}");
    }

    [Fact]
    public void BentLeg_TooTight_IsHalvedThenStraight()
    {
        Vector2 a = new Vector2(0f, 0f), b = new Vector2(100f, 0f);
        // A very fast wiggle cannot be bent gently enough at any amplitude above the last halving.
        Func<float, float> fast = x => (float)Math.Sin(x * 3.0);
        List<Vector2> line = WorldRiverCourse.Bend(a, b, 1f, 400f, fast, out int halvings, out string reason);
        // No amplitude is gentle enough: after the last halving the leg is drawn straight.
        Assert.Equal(WorldRiverCourse.MaxHalvings + 1, halvings);
        Assert.Equal("bend radius", reason);
        Assert.True(double.IsPositiveInfinity(WorldRiverCourse.TightestRadius(line)));
        Assert.All(line, q => Assert.Equal(0f, q.y, 4));
    }

    [Fact]
    public void BentLeg_RunningCloseAlongTheMapEdge_NeverLeavesTheMap()
    {
        // An entry on the right edge with the meeting just inside: vanilla's full bend would swing the leg off the map.
        Vector2 entry = new Vector2(249f, 216f), meeting = new Vector2(120f, 240f);
        Func<Vector2, bool> onMap = q => q.x >= -0.5f && q.y >= -0.5f && q.x <= 249.5f && q.y <= 249.5f;
        Func<float, float> pushOut = x => -1f; // across the leg toward the top edge
        Assert.False(WorldRiverCourse.StaysOn(WorldRiverCourse.Displaced(entry, meeting, 14f, pushOut, 40f), onMap));
        List<Vector2> line = WorldRiverCourse.Bend(entry, meeting, 14f, 12f, pushOut, out int halvings, out string reason, onMap: onMap);
        Assert.True(halvings > 0);
        Assert.Contains("map edge", reason);
        Assert.True(WorldRiverCourse.StaysOn(line, onMap));
        Assert.Equal(entry, line[0]);
        Assert.Equal(meeting, line[line.Count - 1]);
    }

    [Fact]
    public void EndsJustOffTheMap_DoNotStraightenTheLeg()
    {
        // An entry on a model cell centre about one map cell beyond the east edge: the first samples are off the map at every
        // amplitude, so without leaving out the points next to the ends the leg would always be drawn straight.
        Vector2 entry = new Vector2(250.4f, 120f), meeting = new Vector2(120f, 125f);
        Func<Vector2, bool> onMap = q => q.x >= -0.5f && q.y >= -0.5f && q.x <= 249.5f && q.y <= 249.5f;
        List<Vector2> line = WorldRiverCourse.Bend(entry, meeting, 14f, 3f, Noise(2), out int halvings, out _, onMap: onMap, endReach: 2.5f);
        Assert.True(halvings <= WorldRiverCourse.MaxHalvings);
        Assert.False(double.IsPositiveInfinity(WorldRiverCourse.TightestRadius(line)));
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
