using System;
using System.Collections.Generic;
using System.Linq;
using LivingLandscapes.Geology;
using UnityEngine;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>The bed drawn under a river (issue #447): the water of a section is moved about by bends, never added to.</summary>
public class RiverBedFormTests
{
    private const int Size = 200;

    /// <summary>Rivers sized by their flow alone (false), or as in the game by gravel and banks.</summary>
    private static ChannelGeometry Geometry(bool banks) => new ChannelGeometry(0.04f, 1f, 0, 1, 0, bankStress: banks ? 10 : 0, bedGrain: banks ? 0.03 : 0);

    private static RiverBedForm Bed(bool banks, Func<int, Vector2> path, int count, float cellsWide, out List<int> cells, out ChannelGeometry geometry)
    {
        geometry = Geometry(banks);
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
        return new RiverBedForm(cells, main, direction, width, depth, Size, geometry, 3, 0.5f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStreamOverABar_HasTheSameBedAsBeforeIt(bool banks)
    {
        RiverBedForm bed = Bed(banks, k => new Vector2(10 + k, 100), 150, 3, out List<int> cells, out ChannelGeometry g);
        float h = g.DepthOfMapWidth(3);
        for (float r = 0f; r < 1.6f; r += 0.1f)
            Assert.Equal(bed.DepthAt(cells[75], r, r, 1.5f), RiverBedForm.StraightDepth(g, 3, h, r, 1.5f), 4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStraightBed_IsFlat_AndRisesOnlyAtTheBank(bool banks)
    {
        RiverBedForm bed = Bed(banks, k => new Vector2(10 + k, 100), 150, 30, out List<int> cells, out ChannelGeometry g);
        int c = cells[75];
        float h = g.DepthOfMapWidth(30);
        for (int n = -10; n <= 10; n++)
            Assert.Equal(h, bed.DepthAt(c, n, Math.Abs(n), 15), 4);
        Assert.InRange(bed.DepthAt(c, 14.9f, 14.9f, 15), 0f, 0.3f * h);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(-1, false)]
    [InlineData(1, true)]
    [InlineData(-1, true)]
    public void ABend_IsDeepOutside_AndShallowInside_WithTheSameMean(int turn, bool banks)
    {
        // A circle of 60 cells radius around the map's middle; counter-clockwise turns left, so its outside is to the right.
        RiverBedForm bed = Bed(banks, k => new Vector2(100 + 60 * (float)Math.Cos(turn * k * 0.01), 100 + 60 * (float)Math.Sin(turn * k * 0.01)), 500, 10,
            out List<int> cells, out ChannelGeometry g);
        int c = cells[cells.Count * 3 / 4];
        Assert.Equal(turn, Math.Sign(bed.BendAt(c)));
        Assert.True(bed.DepthAt(c, -3 * turn, 3, 5) > 1.2f * bed.DepthAt(c, 3 * turn, 3, 5));
        double mean = Enumerable.Range(-99, 199).Average(i => (double)Principles.RiverBedShape.BendDepthRatio(i / 99.0, bed.BendAt(c), 8));
        Assert.InRange(mean, 0.98, 1.02);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARiver_TakesUpItsBendAtItsOwnPace_AndNotAtAllWhereItsLineBegins(bool banks)
    {
        // The same bend for its width (radius 6 widths) at two sizes: the wide river's bed has not caught up.
        RiverBedForm Of(float w, out List<int> cells) => Bed(banks, k => new Vector2(100 + 6 * w * (float)Math.Cos(k * 0.005), 100 + 6 * w * (float)Math.Sin(k * 0.005)), 600, w, out cells, out _);
        RiverBedForm small = Of(5, out List<int> a), wide = Of(15, out List<int> b);
        Assert.Equal(0f, wide.BendAt(b[0]));
        Assert.InRange(small.BendAt(a[a.Count - 20]), 0.05f, 0.12f);
        // Four widths into the bend each has taken up the share of its own settled lean that its adaptation length gives.
        double Share(float w)
        {
            ChannelGeometry g = Geometry(banks);
            double real = g.RealWidthOfMapWidth(w), d = g.DepthOfMapWidth(w), slope = g.GradedSlopeOfMapWidth(w);
            double f = Principles.RiverBedShape.SideSlopeFactor(0.0005, d, Principles.RiverBedShape.ShieldsStress(d, slope, 0.0005));
            return 1 - Math.Exp(-4 * w / (Principles.RiverBedShape.BedAdaptationLength(real, d, f) / real * w));
        }
        // Sized by their flow alone, wide rivers are much shallower for their width and lag behind. Held by gravel and banks, width and depth grow
        // nearly together, so both take up the bend about equally fast. Either way the one the law says is ahead is ahead.
        Assert.Equal(Share(15) < Share(5), wide.BendAt(b[60]) < small.BendAt(a[20]));
        Assert.True(banks || wide.BendAt(b[60]) < small.BendAt(a[20]));
        double lag = wide.BendAt(b[60]) / wide.BendAt(b[b.Count - 20]) / (small.BendAt(a[20]) / small.BendAt(a[a.Count - 20]));
        Assert.InRange(lag / (Share(15) / Share(5)), 0.9, 1.1);
    }

    [Fact]
    public void ASideStream_EndsWhereItJoins_AndTheMainRiverGoesOn()
    {
        // 0 -> 1 -> 2 -> 3 is the river; 5 -> 6 runs into 2, whose main cell is 1.
        var main = new[] { -1, 0, 1, 2, -1, -1, 5 };
        int[] river = RiverBedForm.RiverOf(new List<int> { 0, 5, 1, 6, 2, 3 }, main, main.Length);
        Assert.Equal(new[] { 0, 0, 0, 0 }, river.Take(4));
        Assert.Equal(new[] { 5, 5 }, river.Skip(5));
    }

    [Theory]
    [InlineData(0.9f, true)]
    [InlineData(0.2f, false)]
    public void WhereARiverDivides_ItIsFollowedByItsWater(float share, bool armIsTheRiver)
    {
        // 0 -> 1 -> 2 -> 5 is the old line; an arm leaves at 1 by way of 3 -> 4 and comes back at 5.
        var cells = new List<int> { 0, 1, 2, 3, 4, 5 };
        int[] receiver = { 1, 2, 5, 4, 5, -1 }, main = { -1, 0, 1, -1, 3, armIsTheRiver ? 4 : 2 }, branchFrom = { -1, -1, -1, 1, -1, -1 };
        float[] shares = { 0f, share, 0f, 0f, 0f, 0f }, flow = { 10f, 10f, 10f * (1f - share), 10f * share, 10f * share, 10f };
        RiverBedForm.FollowTheWater(cells, main, receiver, branchFrom, shares, flow, out int[] stem, out int[] on);
        int[] river = RiverBedForm.RiverOf(cells, stem, 6);
        Assert.Equal(armIsTheRiver ? 3 : 2, on[1]);
        Assert.Equal(armIsTheRiver ? 0 : 3, river[4]);
        Assert.Equal(armIsTheRiver ? 2 : 0, river[2]);
        Assert.Equal(0, river[5]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWideStraightRiver_HasNoDrawnPattern(bool banks)
    {
        RiverBedForm bed = Bed(banks, k => new Vector2(10 + k, 100), 180, 40, out List<int> cells, out ChannelGeometry g);
        float h = g.DepthOfMapWidth(40);
        // Flat up to where the banks begin: loose sand slopes up over a distance of pi / 2 depths over its friction (33 degrees).
        int flat = (int)(20 - h * Math.PI / 2 / Math.Tan(33 * Math.PI / 180));
        Assert.True(flat >= (banks ? 16 : 17));
        foreach (int c in cells.Skip(10))
            for (int n = -flat; n <= flat; n++)
                Assert.Equal(h, bed.DepthAt(c, n, Math.Abs(n), 20), 4);
    }

    [Theory]
    [InlineData(0.0f, 2)] // the bed beside the fall lies under the lower water: it takes that water's level
    [InlineData(3.5f, 1)] // the bed stands clear of the lower water: the fall itself, the upper water keeps it
    public void BesideAFall_ACellTakesTheLowerWaterThatLiesAsNear(float cut, int expected)
    {
        // A channel along x, row 1 of a map 4 wide; the water drops from 5 m to 2 m between x = 1 and x = 2.
        const int sizeX = 4;
        var receiver = new int[12];
        Array.Fill(receiver, -1);
        receiver[4] = 5; receiver[5] = 6; receiver[6] = 7;
        var moving = new bool[12];
        var plan = new int[12];
        Array.Fill(plan, -1);
        for (int c = 4; c < 8; c++) { moving[c] = true; plan[c] = 0; }
        var filled = new float[] { 0, 0, 0, 0, 5, 5, 2, 2, 0, 0, 0, 0 };
        var depth = new float[12];
        Array.Fill(depth, 1f);
        // The cell above x = 2 was laid by the wider section at x = 1, though the lower water is nearer.
        Assert.Equal(4 + expected, RiverBedForm.LowestAsNear(5, 2, cut, receiver, moving, plan, filled, depth, sizeX));
    }

    [Fact]
    public void BesideAFall_AChannelsOwnCellKeepsTheUpperWater_ThoughTooLittleToRun()
    {
        // As above, but x = 2 is a branch's last cell, handed over to the river just above the fall (test map rwxyuxs): the water runs on from it over
        // the river's cell at 5 m, so it may not stand at the 2 m below the fall.
        const int sizeX = 4;
        var receiver = new int[12];
        Array.Fill(receiver, -1);
        receiver[2] = 5; receiver[4] = 5; receiver[5] = 6; receiver[6] = 7;
        var moving = new bool[12];
        var plan = new int[12];
        Array.Fill(plan, -1);
        for (int c = 4; c < 8; c++) { moving[c] = true; plan[c] = 0; }
        plan[2] = 0;
        var filled = new float[] { 0, 0, 5, 0, 5, 5, 2, 2, 0, 0, 0, 0 };
        var depth = new float[12];
        Array.Fill(depth, 1f);
        Assert.Equal(5, RiverBedForm.LowestAsNear(5, 2, 0f, receiver, moving, plan, filled, depth, sizeX));
    }
}
