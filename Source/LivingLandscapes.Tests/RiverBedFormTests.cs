using System;
using System.Collections.Generic;
using System.Linq;
using LivingLandscapes.Geology;
using UnityEngine;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>The bed drawn under a river (issue #447): the water of a section is moved about by bends and bars, never added to.</summary>
public class RiverBedFormTests
{
    private const int Size = 200;

    private static RiverBedForm Bed(Func<int, Vector2> path, int count, float cellsWide, BedFormSettings settings, out List<int> cells, out ChannelGeometry geometry)
    {
        geometry = ChannelGeometry.TrueScale(0.04f);
        var line = new List<Vector2>();
        cells = new List<int>();
        for (int k = 0; k < count; k++)
        {
            Vector2 v = path(k);
            int c = (int)v.y * Size + (int)v.x;
            if (cells.Contains(c)) continue;
            cells.Add(c);
            line.Add(v);
        }
        var main = Enumerable.Repeat(-1, Size * Size).ToArray();
        var direction = new Vector2[Size * Size];
        float[] width = new float[Size * Size], depth = new float[Size * Size];
        for (int k = 0; k < cells.Count; k++)
        {
            if (k > 0) main[cells[k]] = cells[k - 1];
            Vector2 a = line[Math.Max(0, k - 3)], b = line[Math.Min(line.Count - 1, k + 3)];
            float dx = b.x - a.x, dy = b.y - a.y, l = (float)Math.Sqrt(dx * dx + dy * dy);
            direction[cells[k]] = new Vector2(dx / l, dy / l);
            width[cells[k]] = cellsWide;
            depth[cells[k]] = geometry.DepthOfMapWidth(cellsWide);
        }
        return new RiverBedForm(cells, main, direction, width, depth, Size, geometry, 0.035f, 3, settings);
    }

    [Fact]
    public void AStraightBed_IsFlat_AndRisesOnlyAtTheBank()
    {
        RiverBedForm bed = Bed(k => new Vector2(10 + k, 100), 150, 30, new BedFormSettings(), out List<int> cells, out ChannelGeometry g);
        int c = cells[75];
        float h = g.DepthOfMapWidth(30);
        for (int n = -10; n <= 10; n++)
            Assert.Equal(h, bed.DepthAt(c, n, Math.Abs(n), 15), 4);
        Assert.InRange(bed.DepthAt(c, 14.9f, 14.9f, 15), 0f, 0.3f * h);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void ABend_IsDeepOutside_AndShallowInside_WithTheSameMean(int turn)
    {
        // A circle of 60 cells radius around the map's middle; counter-clockwise turns left, so its outside is to the right.
        RiverBedForm bed = Bed(k => new Vector2(100 + 60 * (float)Math.Cos(turn * k * 0.01), 100 + 60 * (float)Math.Sin(turn * k * 0.01)), 500, 10, new BedFormSettings(),
            out List<int> cells, out ChannelGeometry g);
        int c = cells[cells.Count * 3 / 4];
        Assert.Equal(turn, Math.Sign(bed.BendAt(c)));
        Assert.True(bed.DepthAt(c, -3 * turn, 3, 5) > 1.2f * bed.DepthAt(c, 3 * turn, 3, 5));
        double mean = Enumerable.Range(-99, 199).Average(i => (double)Principles.RiverBedShape.BendDepthRatio(i / 99.0, bed.BendAt(c), 8));
        Assert.InRange(mean, 0.98, 1.02);
    }

    [Fact]
    public void AWideRiver_LeansLessThanItsBend_AndNotAtAllWhereItsLineBegins()
    {
        // The same bend for its width (radius 6 widths) at two sizes: the wide river's bed has not caught up.
        RiverBedForm Of(float w, out List<int> cells) => Bed(k => new Vector2(100 + 6 * w * (float)Math.Cos(k * 0.005), 100 + 6 * w * (float)Math.Sin(k * 0.005)), 600, w, new BedFormSettings(), out cells, out _);
        RiverBedForm small = Of(5, out List<int> a), wide = Of(15, out List<int> b);
        Assert.Equal(0f, wide.BendAt(b[0]));
        Assert.InRange(small.BendAt(a[a.Count - 20]), 0.05f, 0.12f);
        // Four widths into the bend each has taken up the share of its own settled lean that its adaptation length gives.
        double Share(float w)
        {
            ChannelGeometry g = ChannelGeometry.TrueScale(0.04f);
            double real = g.RealWidthOfMapWidth(w), d = g.DepthOfMapWidth(w), slope = g.GradedSlopeOfMapWidth(w, 0.035);
            double f = Principles.RiverBedShape.SideSlopeFactor(0.0005, d, Principles.RiverBedShape.ShieldsStress(d, slope, 0.0005));
            return 1 - Math.Exp(-4 * w / (Principles.RiverBedShape.BedAdaptationLength(real, d, f) / real * w));
        }
        Assert.True(wide.BendAt(b[60]) < small.BendAt(a[20]));
        double lag = wide.BendAt(b[60]) / wide.BendAt(b[b.Count - 20]) / (small.BendAt(a[20]) / small.BendAt(a[a.Count - 20]));
        Assert.InRange(lag / (Share(15) / Share(5)), 0.9, 1.1);
    }

    [Fact]
    public void ASideStream_EndsWhereItJoins_AndTheMainRiverGoesOn()
    {
        // 0 -> 1 -> 2 -> 3 is the river; 5 -> 6 runs into 2, whose main cell is 1.
        var main = new[] { -1, 0, 1, 2, -1, -1, 5 };
        int[] river = TerrainChannels.RiverOf(new List<int> { 0, 5, 1, 6, 2, 3 }, main, main.Length);
        Assert.Equal(new[] { 0, 0, 0, 0 }, river.Take(4));
        Assert.Equal(new[] { 5, 5 }, river.Skip(5));
    }

    [Fact]
    public void AWideStraightRiver_HasNoDrawnPattern()
    {
        RiverBedForm bed = Bed(k => new Vector2(10 + k, 100), 180, 40, new BedFormSettings(), out List<int> cells, out ChannelGeometry g);
        float h = g.DepthOfMapWidth(40);
        foreach (int c in cells.Skip(10))
            for (int n = -17; n <= 17; n++)
                Assert.Equal(h, bed.DepthAt(c, n, Math.Abs(n), 20), 4);
    }
}
