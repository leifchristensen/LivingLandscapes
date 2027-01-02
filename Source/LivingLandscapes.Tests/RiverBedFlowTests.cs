using System;
using System.Collections.Generic;
using System.Linq;
using LivingLandscapes.Geology;
using LivingLandscapes.Principles;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>The river bed made by moving water and sand (issue #446): water first over a still bed, then what the sand does.</summary>
public class RiverBedFlowTests
{
    private const float Slope = 0.00186f, RiverRoughness = 0.035f, Grain = 0.0005f;

    /// <summary>A straight river along x, <paramref name="across"/> cells wide; the bed's roughness as the settings say.</summary>
    private static RiverBedFlow Straight(int across, int along, float width, float depth, float discharge, RiverBedFlowSettings settings, out int columns, out bool[] river,
        float slope = Slope, Func<int, int, bool> island = null)
    {
        columns = along + 2 * RiverBedFlow.Margin;
        int rows = across + 2 * RiverBedFlow.Margin;
        river = new bool[columns * rows];
        var grade = new float[columns * rows];
        float cell = width / across;
        for (int y = 0; y < across; y++)
        {
            for (int x = 0; x < along; x++)
            {
                int k = (y + RiverBedFlow.Margin) * columns + x + RiverBedFlow.Margin;
                river[k] = island == null || !island(x, y);
                grade[k] = -slope * x * cell;
            }
        }
        var flow = new RiverBedFlow(river, columns, grade, cell, width, depth, discharge, Grain, settings);
        int stride = columns;
        int[] Row(int x) => Enumerable.Range(0, across).Select(y => (y + RiverBedFlow.Margin) * stride + x + RiverBedFlow.Margin).ToArray();
        flow.SetEnds(Row(0).Concat(Row(1)).ToArray(), Row(along - 1).Concat(Row(along - 2)).ToArray(),
            Row(Math.Min(along / 2, 5 * across)).Concat(Row(Math.Min(along / 2, 5 * across) + 1)).ToArray(),
            Row(along - 3).Concat(Row(along - 3)).ToArray());
        return flow;
    }

    private static float Discharge(float width, float depth, float roughness) =>
        (float)FlowResistance.ManningSpeed(depth, Slope, roughness) * width * depth;

    [Fact]
    public void Water_over_a_flat_bed_takes_the_depth_of_Mannings_law()
    {
        var settings = new RiverBedFlowSettings();
        RiverBedFlow flow = Straight(8, 80, 40f, 1.2f, Discharge(40f, 1.2f, settings.sandRoughness), settings, out int columns, out _);
        flow.RunWater(3000);
        // The water comes in standing still and piles up a little until it runs: judged from there on.
        foreach (int k in flow.Cells.Where(k => k % columns > RiverBedFlow.Margin + 3))
            Assert.InRange(flow.DepthAt(k), 1.2f * 0.98f, 1.2f * 1.02f);
    }

    [Fact]
    public void Sandbars_grow_in_a_straight_river_and_the_river_keeps_its_width()
    {
        // The river of the earlier trial, which gathered into a third of its width: 87 m wide, 1.2 m deep.
        // Judged over eight random starts (owner 2026-12-31): one start alone lies anywhere from 0.79 to 0.97 under water.
        const int starts = 8;
        var under = new double[starts];
        var relief = new float[starts];
        System.Threading.Tasks.Parallel.For(0, starts, i =>
        {
            var settings = new RiverBedFlowSettings { settledChange = 0f, longestTime = 15 };
            RiverBedFlow flow = Straight((int)settings.cellsAcross, 14 * (int)settings.cellsAcross, 87f, 1.2f, Discharge(87f, 1.2f, RiverRoughness), settings, out _, out _);
            flow.Roughen(i + 1);
            flow.Run();
            under[i] = flow.Cells.Count(k => flow.DepthAt(k) > 0.1f) / (double)flow.Cells.Count;
            relief[i] = flow.History[flow.History.Count - 1].relief;
        });
        Assert.All(relief, r => Assert.True(r > 0.3f, $"relief {r}"));
        Assert.True(under.Average() > 0.8, $"under water {string.Join(" ", under)}");
    }

    [Fact]
    public void A_river_too_weak_to_move_sand_keeps_its_bed()
    {
        RiverBedFlow flow = Straight(8, 40, 40f, 1.2f, 0f, new RiverBedFlowSettings(), out _, out _);
        flow.Run();
        Assert.True(flow.Settled);
        Assert.False(flow.Failed);
        Assert.All(flow.Cells, k => Assert.False(float.IsNaN(flow.DepthAt(k))));
    }

    [Fact]
    public void A_small_steep_stream_with_thin_water_never_runs_away()
    {
        // Bug hunt 2026-12-31: where water ran through a nearly dry cell its sand was mixed into the little that stood there before, which
        // turned the sand negative and then to no number at all (7 m wide stream, one start in five).
        const int starts = 24;
        var failed = new bool[starts];
        var worst = new float[starts];
        System.Threading.Tasks.Parallel.For(0, starts, i =>
        {
            var settings = new RiverBedFlowSettings { settledChange = 0f, longestTime = 6 };
            const float width = 7f, depth = 0.3f;
            RiverBedFlow flow = Straight(8, 40, width, depth, 3.5f, settings, out int columns, out _, slope: 0.02f);
            // Half of its water leaves on the way and comes back: the lower end runs thin.
            int[] At(int from) => flow.Cells.Where(k => k % columns - RiverBedFlow.Margin == from).ToArray();
            flow.AddSideWater(At(12), -2.5f);
            flow.AddSideWater(At(30), 2.5f);
            flow.Roughen(i + 1);
            flow.Run();
            failed[i] = flow.Failed;
            worst[i] = flow.Cells.Max(flow.DepthAt);
        });
        Assert.All(failed, f => Assert.False(f));
        Assert.All(worst, d => Assert.True(float.IsFinite(d) && d < 3f, $"deepest {d} m"));
    }

    [Fact]
    public void Sand_steeper_than_its_angle_of_repose_slides_down()
    {
        // A bed that starts with steps of up to 1 in 1: loose sand stands at 33 degrees at most (0.65).
        const float width = 7f, cell = width / 8;
        var settings = new RiverBedFlowSettings { startUnevenness = 3f };
        RiverBedFlow flow = Straight(8, 40, width, 0.3f, 1.5f, settings, out int columns, out bool[] river);
        flow.Roughen(1);
        float Steepest() => flow.Cells.SelectMany(k => new[] { k + 1, k + columns }.Where(j => river[j]).Select(j => Math.Abs(flow.RiseAt(j) - flow.RiseAt(k)) / cell)).Max();
        Assert.True(Steepest() > 0.8f);
        double before = flow.Cells.Sum(k => (double)flow.RiseAt(k));
        for (int i = 0; i < 200; i++)
            flow.Slide();
        Assert.True(Steepest() < 0.67f, $"steepest {Steepest()}");
        // None of it is lost.
        Assert.Equal(before, flow.Cells.Sum(k => (double)flow.RiseAt(k)), 3);
    }

    [Fact]
    public void The_bed_is_left_when_it_changes_less_than_the_set_share_or_the_time_is_up()
    {
        RiverBedFlow Run(float settled, float longest, int bed)
        {
            var settings = new RiverBedFlowSettings { settledChange = settled, longestTime = longest };
            RiverBedFlow flow = Straight(8, 60, 87f, 1.2f, Discharge(87f, 1.2f, RiverRoughness), settings, out _, out _);
            flow.Roughen(bed);
            flow.Run();
            return flow;
        }
        // Two beds that start uneven in their own way: one may still be changing when the time is up. Either way it stops for the right reason.
        RiverBedFlow[] beds = { Run(0.4f, 12f, 1), Run(0.4f, 12f, 2) };
        foreach (RiverBedFlow bed in beds)
        {
            Assert.All(bed.History.Take(bed.History.Count - 1), h => Assert.True(h.change >= 0.4f));
            Assert.Equal(bed.Settled, bed.History[bed.History.Count - 1].change < 0.4f);
            Assert.True(bed.Settled || bed.History.Count == 12);
        }
        Assert.Contains(beds, b => b.Settled);
        RiverBedFlow stopped = Run(0f, 2f, 1);
        Assert.False(stopped.Settled);
        Assert.Equal(2, stopped.History.Count);
        // The owner's numbers (2026-12-30).
        Assert.Equal(0.1f, new RiverBedFlowSettings().settledChange);
        Assert.Equal(12f, new RiverBedFlowSettings().longestTime);
    }

    [Fact]
    public void Water_joining_from_the_side_fills_the_river_below()
    {
        var settings = new RiverBedFlowSettings();
        float all = Discharge(40f, 1.2f, settings.sandRoughness);
        float[] Below(bool joined)
        {
            RiverBedFlow flow = Straight(8, 100, 40f, 1.2f, 0.5f * all, settings, out int columns, out _);
            int[] At(int from, int to) => flow.Cells.Where(k => k % columns - RiverBedFlow.Margin >= from && k % columns - RiverBedFlow.Margin < to).ToArray();
            if (joined)
                flow.AddSideWater(At(20, 24), 0.5f * all);
            flow.RunWater(6000);
            return At(35, 90).Select(flow.DepthAt).ToArray();
        }
        Assert.All(Below(true), d => Assert.InRange(d, 1.2f * 0.97f, 1.2f * 1.03f));
        Assert.True(Below(false).Min() < 1.2f * 0.9f);
    }

    [Fact]
    public void The_same_start_gives_the_same_bed()
    {
        float[] Once()
        {
            var settings = new RiverBedFlowSettings { longestTime = 1 };
            RiverBedFlow flow = Straight(8, 60, 87f, 1.2f, Discharge(87f, 1.2f, RiverRoughness), settings, out _, out _);
            flow.Roughen(7);
            flow.Run();
            return flow.Cells.Select(flow.DepthAt).ToArray();
        }
        Assert.Equal(Once(), Once());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Any_number_of_threads_gives_the_same_bed(bool withIsland)
    {
        // Past an island one grid line holds two runs of cells. The island is one cell long, so the last block of the first run reaches into the second.
        const int first = 50;
        Assert.NotEqual(0, first % System.Numerics.Vector<float>.Count);
        Func<int, int, bool> island = withIsland ? (x, y) => x == first && y >= 4 && y < 7 : null;
        float[] Bed(int threads)
        {
            var settings = new RiverBedFlowSettings { settledChange = 0f, longestTime = 2, threads = threads, cellsPerThread = 1 };
            RiverBedFlow flow = Straight(12, 120, 87f, 1.2f, Discharge(87f, 1.2f, RiverRoughness), settings, out _, out _, island: island);
            flow.Roughen(3);
            flow.Run();
            return flow.Cells.Select(k => flow.RiseAt(k)).ToArray();
        }
        float[] one = Bed(1);
        Assert.Contains(one, z => z != 0f);
        // To the last digit, not nearly: heights must not depend on the computer (issue #262).
        Assert.Equal(one, Bed(2));
        Assert.Equal(one, Bed(4));
        Assert.Equal(one, Bed(7));
    }

    [Fact]
    public void Threads_share_all_rows_and_each_row_once()
    {
        foreach (int threads in new[] { 1, 2, 4, 9 })
        {
            const int rows = 9;
            using var team = new RowTeam(threads, rows, r => 1 + r * r);
            var done = new int[rows];
            for (int round = 0; round < 500; round++)
            {
                team.Run((from, to) =>
                {
                    for (int r = from; r < to; r++)
                        done[r]++;
                });
            }
            Assert.All(done, times => Assert.Equal(500, times));
        }
    }

    [Fact]
    public void A_fault_on_any_thread_reaches_the_caller()
    {
        using var team = new RowTeam(3, 3, r => 1);
        Assert.Throws<InvalidOperationException>(() => team.Run((from, to) => { if (to == 3) throw new ArithmeticException(); }));
    }

    [Fact]
    public void In_a_bend_the_outer_bank_is_deep_and_the_inner_shallow()
    {
        // A quarter circle with straight ends on the map, in cells of a metre: the river turns left round (60, 60).
        const int size = 130;
        const float radius = 45f, width = 16f;
        var geometry = ChannelGeometry.TrueScale(0.04f);
        var cells = new List<int>();
        for (int x = 2; x < 60; x++)
            cells.Add((int)(60 - radius) * size + x);
        for (int a = 0; a <= 70; a++)
        {
            int x = 60 + (int)(radius * Math.Sin(a / 70.0 * Math.PI / 2)), z = 60 - (int)(radius * Math.Cos(a / 70.0 * Math.PI / 2));
            if (!cells.Contains(z * size + x))
                cells.Add(z * size + x);
        }
        for (int z = 61; z < 125; z++)
            cells.Add(z * size + 60 + (int)radius);
        int n = size * size;
        int[] main = Enumerable.Repeat(-1, n).ToArray(), receiver = Enumerable.Repeat(-1, n).ToArray(), owner = Enumerable.Repeat(-1, n).ToArray();
        float[] widths = new float[n], depths = new float[n], water = Enumerable.Repeat(
            (float)FlowResistance.ManningSpeed(geometry.DepthOfMapWidth(width), geometry.GradedSlopeOfMapWidth(width), RiverRoughness)
            * geometry.DepthOfMapWidth(width) * geometry.RealWidthOfMapWidth(width), n).ToArray();
        for (int i = 0; i < cells.Count; i++)
        {
            if (i > 0)
                main[cells[i]] = cells[i - 1];
            if (i < cells.Count - 1)
                receiver[cells[i]] = cells[i + 1];
            widths[cells[i]] = width;
            depths[cells[i]] = geometry.DepthOfMapWidth(width);
        }
        for (int i = 0; i < n; i++)
        {
            int nearest = cells.OrderBy(c => Math.Pow(c % size - i % size, 2) + Math.Pow(c / size - i / size, 2)).First();
            if (Math.Sqrt(Math.Pow(nearest % size - i % size, 2) + Math.Pow(nearest / size - i / size, 2)) < width / 2)
                owner[i] = nearest;
        }
        RiverBedReach reach = Assert.Single(RiverBedReach.Find(cells, _ => true, owner, main, receiver, widths, depths, water, size, size, geometry, Grain,
            new RiverBedFlowSettings { longestTime = 4 }));
        reach.Flow.Roughen(1);
        reach.Flow.Run();
        float Mean(double from, double to) => reach.MapCells.Where(i => i % size > 70 && i / size < 50)
            .Where(i => { double r = Math.Sqrt(Math.Pow(i % size - 60, 2) + Math.Pow(i / size - 60, 2)); return r >= from && r < to; }).Average(i => reach.DepthAt(i));
        float inner = Mean(radius - 7, radius - 3), outer = Mean(radius + 3, radius + 7);
        Assert.True(outer > 1.3f * inner, $"outer {outer}, inner {inner}");
        // A river too narrow for the grid is left to the drawn section.
        foreach (int c in cells)
            widths[c] = 4f;
        Assert.Empty(RiverBedReach.Find(cells, _ => true, owner, main, receiver, widths, depths, water, size, size, geometry, Grain, new RiverBedFlowSettings()));
    }

    [Fact]
    public void Still_water_beside_the_river_keeps_no_trace_of_the_random_start()
    {
        // A straight river 8 cells wide with a dead bay of 14 x 14 cells in its side (12 random river maps, 2026-12-31: such corners were speckled).
        const int across = 8, along = 80, bay = 14, m = RiverBedFlow.Margin, columns = along + 2 * m;
        const float width = 40f, depth = 1.2f, cell = width / across;
        var river = new bool[columns * (across + bay + 2 * m)];
        var grade = new float[river.Length];
        for (int y = 0; y < across + bay; y++)
        {
            for (int x = 0; x < along; x++)
            {
                int k = (y + m) * columns + x + m;
                river[k] = y < across || (x >= 30 && x < 30 + bay);
                grade[k] = -Slope * x * cell;
            }
        }
        var settings = new RiverBedFlowSettings { longestTime = 3 };
        var flow = new RiverBedFlow(river, columns, grade, cell, width, depth, Discharge(width, depth, RiverRoughness), Grain, settings);
        int[] Row(int x) => Enumerable.Range(0, across).Select(y => (y + m) * columns + x + m).ToArray();
        flow.SetEnds(Row(0).Concat(Row(1)).ToArray(), Row(along - 1).Concat(Row(along - 2)).ToArray(), Row(25).Concat(Row(26)).ToArray(),
            Row(along - 3).Concat(Row(along - 3)).ToArray());
        int[] back = flow.Cells.Where(k => k / columns - m >= across + bay / 2).ToArray();
        flow.Roughen(3);
        float[] start = back.Select(flow.RiseAt).ToArray();
        flow.Run();
        // How far the bed there still looks like its random start: 1 the same, 0 nothing alike. The eddy at its mouth lays a smooth slope of sand.
        double[] end = back.Select(k => (double)flow.RiseAt(k)).ToArray();
        double meanStart = start.Average(), meanEnd = end.Average();
        double alike = start.Zip(end, (a, b) => (a - meanStart) * (b - meanEnd)).Sum()
            / Math.Sqrt(start.Sum(a => (a - meanStart) * (a - meanStart)) * end.Sum(b => (b - meanEnd) * (b - meanEnd)));
        Assert.True(Math.Abs(alike) < 0.2, $"alike {alike}");
        // The river itself still grows its bars.
        Assert.True(flow.History.Last().relief > 0.1f, $"relief {flow.History.Last().relief}");
    }

    [Fact]
    public void A_still_pool_near_the_top_of_a_river_is_not_its_lower_end()
    {
        // Straight up the map; the fourth cell stands still, so the line has a gap there. The river is widest beside it.
        const int size = 120, middle = 60;
        const float width = 16f;
        var geometry = ChannelGeometry.TrueScale(0.04f);
        List<int> cells = Enumerable.Range(3, size - 6).Select(z => z * size + middle).ToList();
        int n = size * size, pool = cells[3];
        int[] main = Enumerable.Repeat(-1, n).ToArray(), receiver = Enumerable.Repeat(-1, n).ToArray(), owner = Enumerable.Repeat(-1, n).ToArray();
        float[] widths = new float[n], depths = new float[n], water = Enumerable.Repeat(
            (float)FlowResistance.ManningSpeed(geometry.DepthOfMapWidth(width), geometry.GradedSlopeOfMapWidth(width), RiverRoughness)
            * geometry.DepthOfMapWidth(width) * geometry.RealWidthOfMapWidth(width), n).ToArray();
        for (int i = 0; i < cells.Count; i++)
        {
            if (i > 0)
                main[cells[i]] = cells[i - 1];
            if (i < cells.Count - 1)
                receiver[cells[i]] = cells[i + 1];
            widths[cells[i]] = i < 3 ? width + 1f : width;
            depths[cells[i]] = geometry.DepthOfMapWidth(width);
            for (int x = middle - (int)width / 2; x < middle + (int)width / 2; x++)
                owner[cells[i] - middle + x] = cells[i];
        }
        RiverBedReach reach = Assert.Single(RiverBedReach.Find(cells, c => c != pool, owner, main, receiver, widths, depths, water, size, size, geometry,
            Grain, new RiverBedFlowSettings()));
        reach.Flow.Roughen(1);
        reach.Flow.Run();
        // Bars grow. With the pool as its lower end every cell was both end and start, and the bed stayed as it began.
        Assert.True(reach.Flow.History.Last().relief > 0.2f, $"relief {reach.Flow.History.Last().relief}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_arm_that_comes_back_is_part_of_the_river_it_left(bool returns)
    {
        // Straight up the map. A third of the water leaves for an arm three cells beside the middle, within the river's own bed; it comes back four cells on, or
        // is lost. Taken for a river of its own the arm was cut out of the bed like land (a large river at the sea, 2026-12-31).
        const int size = 120, middle = 60, at = 20;
        const float width = 16f, share = 0.33f;
        var geometry = ChannelGeometry.TrueScale(0.04f);
        List<int> line = Enumerable.Range(3, size - 6).Select(z => z * size + middle).ToList(), arm = Enumerable.Range(1, 3).Select(i => line[at + i] + 3).ToList();
        List<int> cells = line.Take(at + 1).Concat(arm).Concat(line.Skip(at + 1)).ToList();
        int n = size * size;
        int[] main = Enumerable.Repeat(-1, n).ToArray(), receiver = Enumerable.Repeat(-1, n).ToArray(), owner = Enumerable.Repeat(-1, n).ToArray(),
            branchFrom = Enumerable.Repeat(-1, n).ToArray();
        float[] widths = new float[n], depths = new float[n], water = new float[n], shares = new float[n];
        void Join(List<int> way)
        {
            for (int i = 0; i + 1 < way.Count; i++)
            {
                main[way[i + 1]] = way[i];
                receiver[way[i]] = way[i + 1];
            }
        }
        Join(line);
        Join(arm);
        branchFrom[arm[0]] = line[at];
        shares[line[at]] = share;
        receiver[arm[2]] = returns ? line[at + 4] : -1;
        foreach (int c in cells)
        {
            widths[c] = arm.Contains(c) ? 5f : width;
            depths[c] = geometry.DepthOfMapWidth(width);
            water[c] = 100f;
            if (!arm.Contains(c))
            {
                for (int x = middle - (int)width / 2; x < middle + (int)width / 2; x++)
                    owner[c - middle + x] = c;
            }
        }
        foreach (int c in arm)
        {
            water[c] = 100f * share;
            water[c - 3] = 100f * (1f - share);
            for (int x = -1; x <= 2; x++)
                owner[c + x] = c;
        }
        RiverBedForm.FollowTheWater(cells, main, receiver, branchFrom, shares, water, out int[] stem, out int[] on);
        RiverBedForm.SideArms(cells, receiver, on, branchFrom, shares, out int[] side, out float[] sideShare);
        RiverBedReach reach = Assert.Single(RiverBedReach.Find(cells, _ => true, owner, stem, on, widths, depths, water, size, size, geometry, Grain,
            new RiverBedFlowSettings(), side, sideShare));
        Assert.Equal(returns, reach.MapCells.Contains(arm[1]));
        // What leaves and comes back is no water lost: none is taken from the river, and none added.
        Assert.Equal(returns ? 0f : -100f * share, reach.Flow.SideWater.Where(w => w < 0f).Sum(), 0.5f);
        Assert.Equal(returns ? 0f : 100f * share, reach.Flow.SideWater.Where(w => w > 0f).Sum(), 0.5f);
    }

    [Fact]
    public void A_corner_at_the_top_that_leads_nowhere_does_not_draw_the_river()
    {
        // A straight river 8 cells wide; its first two columns run on 5 cells beside it, behind the bank, open to the river at one cell only.
        const int across = 8, along = 60, corner = 5, m = RiverBedFlow.Margin, columns = along + 2 * m;
        const float width = 40f, depth = 1.2f, cell = width / across;
        var river = new bool[columns * (across + corner + 2 * m)];
        var grade = new float[river.Length];
        for (int y = 0; y < across + corner; y++)
        {
            for (int x = 0; x < along; x++)
            {
                int k = (y + m) * columns + x + m;
                river[k] = y < across || x < 1 || (x < 2 && y > across);
                grade[k] = -Slope * x * cell;
            }
        }
        int[] Row(int x) => Enumerable.Range(0, across).Select(y => (y + m) * columns + x + m).ToArray();
        var flow = new RiverBedFlow(river, columns, grade, cell, width, depth, Discharge(width, depth, RiverRoughness), Grain, new RiverBedFlowSettings());
        int[] top = Enumerable.Range(0, across + corner).Select(y => (y + m) * columns + m).ToArray();
        flow.SetEnds(top, Row(along - 1).Concat(Row(along - 2)).ToArray(), Array.Empty<int>(), Row(along - 3).Concat(Row(along - 3)).ToArray());
        flow.Roughen(1);
        flow.RunWater(4000);
        float inCorner = top.Skip(across).Max(flow.DepthAt), inRiver = flow.Cells.Where(k => k % columns - m == along / 2).Average(flow.DepthAt);
        Assert.True(inCorner < 2f * inRiver, $"corner {inCorner}, river {inRiver}");
    }

    [Theory]
    // Up the map at 45 degrees from the west edge.
    [InlineData(false)]
    // Along the west edge and out over it again: its water touches the edge the whole way, though it lies on the map in its full width in two places.
    [InlineData(true)]
    public void A_river_that_crosses_the_edge_aslant_comes_in_along_the_whole_crossing(bool alongTheEdge)
    {
        const int size = 120;
        const float width = 16f;
        var geometry = ChannelGeometry.TrueScale(0.04f);
        List<int> cells = alongTheEdge ? Enumerable.Range(0, 80).Select(i => (20 + i) * size + Math.Min(i == 20 || i == 59 ? 8 : 7, Math.Min(i, 79 - i))).ToList()
            : Enumerable.Range(0, 90).Select(i => (20 + i) * size + i).ToList();
        int n = size * size;
        int[] main = Enumerable.Repeat(-1, n).ToArray(), receiver = Enumerable.Repeat(-1, n).ToArray(), owner = Enumerable.Repeat(-1, n).ToArray();
        float[] widths = new float[n], depths = new float[n], water = Enumerable.Repeat(100f, n).ToArray();
        for (int i = 0; i < cells.Count; i++)
        {
            main[cells[i]] = i > 0 ? cells[i - 1] : -1;
            receiver[cells[i]] = i < cells.Count - 1 ? cells[i + 1] : -1;
            widths[cells[i]] = width;
            depths[cells[i]] = geometry.DepthOfMapWidth(width);
        }
        for (int i = 0; i < n; i++)
        {
            int nearest = cells.OrderBy(c => Math.Pow(c % size - i % size, 2) + Math.Pow(c / size - i / size, 2)).First();
            if (Math.Sqrt(Math.Pow(nearest % size - i % size, 2) + Math.Pow(nearest / size - i / size, 2)) < width / 2)
                owner[i] = nearest;
        }
        RiverBedReach reach = Assert.Single(RiverBedReach.Find(cells, _ => true, owner, main, receiver, widths, depths, water, size, size, geometry, Grain, new RiverBedFlowSettings()));
        int touches = Enumerable.Range(0, size).Count(z => owner[z * size] >= 0);
        if (!alongTheEdge)
            Assert.InRange(reach.Flow.Top.Count, (int)(0.6f * touches), touches);
        else
        {
            Assert.True(touches > 70, $"touches the edge over {touches} cells");
            Assert.InRange(reach.Flow.Top.Count, 1, 2f * width);
        }
        Assert.NotEmpty(reach.Flow.Bottom);
        Assert.Empty(reach.Flow.Top.Intersect(reach.Flow.Bottom));
    }

    [Fact]
    public void A_river_narrower_than_a_grid_cell_in_one_place_is_still_one_river()
    {
        const int size = 120, middle = 60;
        const float width = 24f; // grid cells of 3 map cells
        var geometry = ChannelGeometry.TrueScale(0.04f);
        List<int> cells = Enumerable.Range(3, size - 6).Select(z => z * size + middle).ToList();
        int n = size * size;
        int[] main = Enumerable.Repeat(-1, n).ToArray(), receiver = Enumerable.Repeat(-1, n).ToArray(), owner = Enumerable.Repeat(-1, n).ToArray();
        float[] widths = new float[n], depths = new float[n], water = Enumerable.Repeat(100f, n).ToArray();
        for (int i = 0; i < cells.Count; i++)
        {
            if (i > 0)
                main[cells[i]] = cells[i - 1];
            if (i < cells.Count - 1)
                receiver[cells[i]] = cells[i + 1];
            widths[cells[i]] = width;
            depths[cells[i]] = geometry.DepthOfMapWidth(width);
            // Halfway its water is one map cell wide for a stretch.
            int half = i >= 50 && i < 58 ? 0 : (int)width / 2;
            for (int x = middle - half; x <= middle + half; x++)
                owner[cells[i] - middle + x] = cells[i];
        }
        RiverBedReach reach = Assert.Single(RiverBedReach.Find(cells, _ => true, owner, main, receiver, widths, depths, water, size, size, geometry,
            Grain, new RiverBedFlowSettings()));
        int below = reach.MapCells.Count(i => i / size > 65 && !float.IsNaN(reach.DepthAt(i)));
        Assert.True(below > 1000, $"{below} map cells below the neck");
    }

    [Theory]
    // Blanckaert and de Vriend 2010, figure 2b, curve 2: read from the drawing.
    [InlineData(0.3f, 0.988f)]
    [InlineData(0.5f, 0.930f)]
    [InlineData(0.8f, 0.703f)]
    [InlineData(1f, 0.530f)]
    [InlineData(1.5f, 0.256f)]
    [InlineData(2f, 0.142f)]
    [InlineData(2.5f, 0.087f)]
    public void The_spiral_flow_of_a_sharp_bend_is_weakened_as_published(float bend, float share)
    {
        var one = System.Numerics.Vector<float>.One;
        const float Depth = 3f, Friction = 0.006f;
        // Speed growing outward as in a wheel (a_s = 1): the water turns about itself twice as fast as it goes round the bend.
        float curvature = MathF.Sqrt(MathF.Pow(bend, 4f) * MathF.Pow(Friction, 1.1f) / 2f) / Depth;
        foreach (float side in new[] { 1f, -1f })
            Assert.InRange(MovingBed.SharpBendShare(Depth * one, Friction * one, side * curvature * one, side * 2f * curvature * one)[0], share - 0.004f, share + 0.004f);
        // Speed dropping outward faster than 1 / r: outside what was measured, so the gentle-curve law stands.
        Assert.Equal(1f, MovingBed.SharpBendShare(Depth * one, Friction * one, curvature * one, -curvature * one)[0], 5);
    }

    [Fact]
    public void The_laws_taken_several_at_a_time_match_the_plain_ones()
    {
        var one = System.Numerics.Vector<float>.One;
        float friction = (float)FlowResistance.DragCoefficient(1.2, 0.022);
        // Both sides of a junction carry sand by the one formula at their own speed.
        foreach (float faster in new[] { 0f, 0.2f, 1f, 2.5f })
            Assert.Equal(MovingBed.SandCarried(faster * 1.3f, friction, Grain, 0.4f) / MovingBed.SandCarried(1.3f, friction, Grain, 0.4f), MovingBed.SandAtSpeedRatio(faster), 2);
        Assert.Equal(friction, MovingBed.Friction(1.2f * one, 0.022f)[0], 5);
        Assert.Equal(1f, MovingBed.SandCarried(1.5f * one, friction * one, Grain, 0.4f)[0] / MovingBed.SandCarried(1.5f, friction, Grain, 0.4f), 4);
        // Shields stress of this flow, then the side slope law and the spiral flow of the drawn bed.
        double theta = friction * 1.5 * 1.5 / (9.81 * 1.65 * Grain);
        Assert.Equal(RiverBedShape.SideSlopeFactor(Grain, 1.2, theta), MovingBed.SideSlopeFactor(1.5f * one, 1.2f * one, friction * one, Grain)[0], 3);
        Assert.Equal(RiverBedShape.SpiralFlowFactor(1.2, 0.022) * 1.2 / 500, MovingBed.SpiralTurn(1.2f * one, friction * one, one * (1f / 500f))[0], 5);
        // Water going round a circle of radius 50 to the left at (50, 0): v = x / 50, u = -y / 50.
        Assert.Equal(1f / 50f, MovingBed.PathCurvature(System.Numerics.Vector<float>.Zero, one, one, System.Numerics.Vector<float>.Zero, -one / 50f, one / 50f,
            System.Numerics.Vector<float>.Zero)[0], 5);
    }
}
