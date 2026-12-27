using System.Linq;
using LivingLandscapes.Geology;
using Xunit;
using System.Collections.Generic;

namespace LivingLandscapes.Tests;

public class RiverBedTests
{
    [Theory]
    [InlineData(new float[] { 10, 9, 8, 7, 6 })]        // falling ground
    [InlineData(new float[] { 5, 6, 7, 8, 9 })]         // rising ground
    [InlineData(new float[] { 8, 3, 9, 2, 10, 1, 7 })]  // bumpy ground
    public void BedNeverClimbsNeverLiesAboveTheGroundAndEndsAtTheBaseLevel(float[] ground)
    {
        float[] bed = RiverBed.Grade(ground, 0.5f, 0f);
        for (int k = 1; k < bed.Length; k++)
            Assert.True(bed[k] <= bed[k - 1] + 1e-6f, $"bed climbs at {k}");
        for (int k = 0; k < ground.Length; k++)
        {
            Assert.True(bed[k] <= ground[k] - 0.5f + 1e-5f || bed[k] <= 1e-5f);
            Assert.True(bed[k] >= -1e-6f, "bed below its outlet's base level");
        }
        Assert.Equal(0f, bed[bed.Length - 1], 5);
    }

    [Fact]
    public void BedNeverSinksBelowTheOutletOnALongFlatCourse()
    {
        // 200 cells over ground 1 m above the outlet: an even fall of a fixed amount per cell would end far below base level.
        float[] bed = RiverBed.Grade(Enumerable.Repeat(1f, 200).ToArray(), 0.1f, 0f);
        Assert.True(bed.Min() >= 0f);
        Assert.Equal(0f, bed[199], 5);
        Assert.True(bed[0] > bed[100] && bed[100] > bed[198]);
    }

    [Fact]
    public void GroundLowerThanTheOutletGivesAFlatBedAtTheBaseLevel()
    {
        float[] bed = RiverBed.Grade(new float[] { 0.2f, 0.1f, 0f, 0f }, 0.3f, 1f);
        Assert.All(bed, b => Assert.Equal(1f, b, 5));
    }

    [Fact]
    public void AlsoWorksWithABaseLevelAboveZeroAndOneCell()
    {
        float[] bed = RiverBed.Grade(new float[] { 12, 11, 10 }, 1f, 4f);
        Assert.Equal(4f, bed[2], 5);
        Assert.True(bed[0] <= 11f && bed[0] > bed[1]);
        Assert.Equal(4f, RiverBed.Grade(new float[] { 9 }, 1f, 4f)[0], 5);
    }
}

public class PrescribedCourseTests
{
    private static int[] Receivers(int n, params int[][] legs) => PrescribedCourse.PrescribedReceivers(n, legs);

    /// <summary>A 7 x 5 plain at 10 m with a course along the middle row (z = 2), flowing toward higher x, already cut to fall 0.1 m a cell.</summary>
    private static float[] PlainWithCourse(out int[] receivers)
    {
        const int sizeX = 7, sizeZ = 5;
        var ground = new float[sizeX * sizeZ];
        for (int i = 0; i < ground.Length; i++)
            ground[i] = 10f;
        var leg = new int[sizeX];
        for (int x = 0; x < sizeX; x++)
        {
            leg[x] = 2 * sizeX + x;
            ground[leg[x]] = 8f - 0.1f * x;
        }
        receivers = Receivers(sizeX * sizeZ, leg);
        return ground;
    }

    [Fact]
    public void CutAcrossWidthBringsTheCellsInsideTheRiverDownToItsLevel()
    {
        float[] g = PlainWithCourse(out int[] receivers);
        int lowered = PrescribedCourse.CutAcrossWidth(g, 7, 5, receivers, c => 1f, tilt: 0f);
        // Half a width of 1 reaches the rows beside the course (z = 1 and 3), not the outer rows.
        for (int x = 0; x < 7; x++)
        {
            // Beside the course a cell is as high as the highest course cell it touches: the one a step upstream.
            float beside = 8f - 0.1f * System.Math.Max(0, x - 1);
            Assert.Equal(beside, g[1 * 7 + x], 5);
            Assert.Equal(beside, g[3 * 7 + x], 5);
            Assert.Equal(10f, g[0 * 7 + x]);
            Assert.Equal(10f, g[4 * 7 + x]);
            Assert.Equal(8f - 0.1f * x, g[2 * 7 + x], 5);
        }
        Assert.Equal(14, lowered);
    }

    [Fact]
    public void CutAcrossWidthTiltsTheSurfaceTowardTheCourse()
    {
        float[] g = PlainWithCourse(out int[] receivers);
        // A level course, so only the tilt shows.
        for (int x = 0; x < 7; x++)
            g[2 * 7 + x] = 8f;
        PrescribedCourse.CutAcrossWidth(g, 7, 5, receivers, c => 2f, tilt: 0.01f);
        for (int x = 0; x < 7; x++)
        {
            // Each row out from the course lies a little higher than the row inside it, so water runs to the course.
            Assert.Equal(8.01f, g[1 * 7 + x], 5);
            Assert.Equal(8.02f, g[0 * 7 + x], 5);
        }
    }

    /// <summary>The river's own water must have no lower way beside its course (the first build of issue 403 gave it one, and the river split into the cut).</summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(0.01f)]
    [InlineData(0.1f)]
    public void CutAcrossWidthLeavesNoCellThatTouchesTheCourseBelowACourseCellItTouches(float tilt)
    {
        float[] g = PlainWithCourse(out int[] receivers);
        PrescribedCourse.CutAcrossWidth(g, 7, 5, receivers, c => 2f, tilt);
        for (int x = 0; x < 7; x++)
        {
            foreach (int z in new[] { 1, 3 })
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (x + dx >= 0 && x + dx < 7)
                        Assert.True(g[z * 7 + x] >= g[2 * 7 + x + dx], $"the cell ({x}, {z}) at {g[z * 7 + x]} lies below the course cell at x = {x + dx}");
                }
            }
        }
    }

    [Fact]
    public void CutAcrossWidthTakesTheNearestCourseCellFartherOut()
    {
        float[] g = PlainWithCourse(out int[] receivers);
        PrescribedCourse.CutAcrossWidth(g, 7, 5, receivers, c => 2f, tilt: 0f);
        // Two rows out, a cell lies in the cross-section of the course cell straight across from it.
        Assert.Equal(8f - 0.1f * 3, g[0 * 7 + 3], 5);
    }

    [Fact]
    public void CutAcrossWidthNeverRaisesGroundAndLeavesTheCourseAlone()
    {
        float[] g = PlainWithCourse(out int[] receivers);
        g[1 * 7 + 3] = 5f; // lower ground beside the course stays as it is
        float[] before = (float[])g.Clone();
        PrescribedCourse.CutAcrossWidth(g, 7, 5, receivers, c => 3f, tilt: 0.01f);
        for (int i = 0; i < g.Length; i++)
            Assert.True(g[i] <= before[i]);
        Assert.Equal(5f, g[1 * 7 + 3]);
        for (int x = 0; x < 7; x++)
            Assert.Equal(before[2 * 7 + x], g[2 * 7 + x]);
    }

    [Fact]
    public void CutAcrossWidthFollowsTheRiverUpAgainButNeverAboveTheLand()
    {
        float[] land = PlainWithCourse(out int[] receivers);
        float[] g = (float[])land.Clone();
        PrescribedCourse.CutAcrossWidth(g, 7, 5, receivers, c => 1f, tilt: 0f, land);
        // The river's deposits raise its course by 0.5 m; beside it the land is 10 m, except one cell of low ground at 8.2 m.
        for (int x = 0; x < 7; x++)
            g[2 * 7 + x] += 0.5f;
        land[1 * 7 + 3] = 8.2f;
        PrescribedCourse.CutAcrossWidth(g, 7, 5, receivers, c => 1f, tilt: 0f, land);
        for (int x = 0; x < 7; x++)
        {
            float beside = 8.5f - 0.1f * System.Math.Max(0, x - 1);
            Assert.Equal(beside, g[3 * 7 + x], 5);
            if (x != 3)
                Assert.Equal(beside, g[1 * 7 + x], 5);
        }
        // The low cell would have to rise above its own land to reach the river's level: it is left for the fill.
        Assert.Equal(8f - 0.1f * 2, g[1 * 7 + 3], 5);
    }

    [Fact]
    public void CutAcrossWidthWithoutTheLandOnlyLowers()
    {
        float[] g = PlainWithCourse(out int[] receivers);
        PrescribedCourse.CutAcrossWidth(g, 7, 5, receivers, c => 1f, tilt: 0f);
        float[] after = (float[])g.Clone();
        for (int x = 0; x < 7; x++)
            g[2 * 7 + x] += 0.5f;
        Assert.Equal(0, PrescribedCourse.CutAcrossWidth(g, 7, 5, receivers, c => 1f, tilt: 0f));
        for (int x = 0; x < 7; x++)
            Assert.Equal(after[1 * 7 + x], g[1 * 7 + x]);
    }

    [Fact]
    public void CutAcrossWidthDoesNothingWhereTheRiverHasNoWidth()
    {
        float[] g = PlainWithCourse(out int[] receivers);
        float[] before = (float[])g.Clone();
        Assert.Equal(0, PrescribedCourse.CutAcrossWidth(g, 7, 5, receivers, c => 0f, tilt: 0.01f));
        Assert.Equal(before, g);
    }

    [Fact]
    public void CutDownhillWithAFallLeavesEveryCellStrictlyBelowTheOneBefore()
    {
        float[] g = { 5f, 5f, 6f, 1f };
        PrescribedCourse.CutDownhill(g, Receivers(4, new[] { 0, 1, 2, 3 }), 0.5f);
        Assert.Equal(new[] { 5f, 4.5f, 4f, 1f }, g);
    }

    [Fact]
    public void CutDownhillLowersAClimbingCellToItsUpstreamNeighbour()
    {
        float[] g = { 5f, 3f, 4f, 2f };
        int lowered = PrescribedCourse.CutDownhill(g, Receivers(4, new[] { 0, 1, 2, 3 }));
        Assert.Equal(new[] { 5f, 3f, 3f, 2f }, g);
        Assert.Equal(1, lowered);
    }

    [Fact]
    public void CutDownhillSettlesWhereLegsShareACell()
    {
        // Leg B joins at cell 2 from a lower cell 4; leg A's next cell 3 must then not exceed the lowered cell 2.
        float[] g = { 5f, 4f, 4f, 4f, 1f };
        PrescribedCourse.CutDownhill(g, Receivers(5, new[] { 0, 1, 2, 3 }, new[] { 4, 2 }));
        Assert.Equal(new[] { 5f, 4f, 1f, 1f, 1f }, g);
    }

    [Fact]
    public void CutDownhillFollowsTheBoundTreeWhereTwoLegsCrossCellsInOppositeOrder()
    {
        // Leg B passes cells 1 and 2 the other way round; the first leg decides (1 -> 2), so cell 2 ends below cell 1 and
        // every bound step falls.
        float[] g = { 9f, 5f, 6f, 8f, 1f };
        int[] r = Receivers(5, new[] { 0, 1, 2, 4 }, new[] { 3, 2, 1, 4 });
        PrescribedCourse.CutDownhill(g, r, 0.1f);
        for (int c = 0; c < 5; c++)
        {
            if (r[c] >= 0)
                Assert.True(g[r[c]] < g[c], $"cell {c} -> {r[c]}: {g[c]} then {g[r[c]]}");
        }
    }

    [Fact]
    public void ALegThatReturnsToACellItPassedLeavesNoCellWithoutAReceiver()
    {
        // The leg runs 0 1 2 3, back to 1, then on to 4 and the exit 5: cells 2 and 3 are a loop. Bound with the loop left in, cell 3
        // is bound to nothing and the river ends there; with the loop cut the water runs 0 1 4 5.
        int[] r = Receivers(6, new[] { 0, 1, 2, 3, 1, 4, 5 });
        Assert.Equal(1, r[0]);
        Assert.Equal(4, r[1]);
        Assert.Equal(5, r[4]);
        Assert.Equal(-1, r[5]);
        for (int c = 0, step = 0; c != 5; c = r[c], step++)
            Assert.True(r[c] >= 0 && step < 6, $"cell {c} is bound to nothing before the exit");
    }

    /// <summary>Eight cells in a row: hollow 0 is cells 1 to 4 with two pools (1 and 4, dry ground 2 and 3 between), hollow 1 is cell 6.</summary>
    private static (int[] basin, bool[] sink, float[] level) TwoHollows() => (
        new[] { -1, 0, 0, 0, 0, -1, 1, -1 },
        new[] { false, true, false, false, true, false, true, false },
        new[] { float.NaN, 2f, float.NaN, float.NaN, 2f, float.NaN, 7f, 0f });

    [Theory]
    [InlineData(1)] // through one pool: the hollow's other pool opens too
    [InlineData(2)] // over the hollow's dry ground, touching no pool
    public void AHollowTheCourseRunsThroughIsOpenedWhole(int crossed)
    {
        (int[] basin, bool[] sink, float[] level) = TwoHollows();
        Assert.Equal(1, PrescribedCourse.OpenBasinsOnCourse(basin, sink, level, new[] { new[] { 0, crossed, 5 } }));
        Assert.False(sink[1] || sink[4]);
        Assert.True(float.IsNaN(level[1]) && float.IsNaN(level[4]));
        Assert.True(sink[6]);
        Assert.Equal(7f, level[6]);
    }

    [Fact]
    public void HollowsOffEveryCourseAndTheExitsBaseLevelStay()
    {
        (int[] basin, bool[] sink, float[] level) = TwoHollows();
        Assert.Equal(0, PrescribedCourse.OpenBasinsOnCourse(basin, sink, level, new[] { new[] { 0, 5, 7 }, new[] { 5, 7 } }));
        Assert.True(sink[1] && sink[4] && sink[6]);
        Assert.Equal(0f, level[7]);
    }

    [Fact]
    public void LegsAreBoundCellToNextCell()
    {
        int[] r = Receivers(10, new[] { 1, 2, 3 });
        Assert.Equal(new[] { -1, 2, 3, -1 }, new[] { r[0], r[1], r[2], r[3] });
    }

    [Fact]
    public void TributariesJoinTheExitLegAtTheSharedMeetingCell()
    {
        // exit leg 5 -> 6 -> 7; tributaries 1 -> 2 -> 5 and 3 -> 4 -> 5
        int[] r = Receivers(10, new[] { 5, 6, 7 }, new[] { 1, 2, 5 }, new[] { 3, 4, 5 });
        Assert.Equal(6, r[5]);
        Assert.Equal(2, r[1]);
        Assert.Equal(5, r[2]);
        Assert.Equal(5, r[4]);
        Assert.Equal(-1, r[7]);
        foreach (int start in new[] { 1, 3 })
        {
            int c = start;
            while (r[c] >= 0) c = r[c];
            Assert.Equal(7, c);
        }
    }

    [Fact]
    public void WhereLegsShareACellTheFirstLegDecides()
    {
        // the tributary also passes 6 but would go on to 8; the exit leg's 6 -> 7 stands
        int[] r = Receivers(10, new[] { 5, 6, 7 }, new[] { 1, 6, 8 });
        Assert.Equal(7, r[6]);
        Assert.Equal(6, r[1]);
    }

    [Fact]
    public void AStepThatWouldCloseALoopIsSkipped()
    {
        int[] r = Receivers(10, new[] { 1, 2, 3 }, new[] { 3, 1 });
        Assert.Equal(-1, r[3]);
    }

    [Fact]
    public void CourseFlowCountsEachRiverOnceWhereATributarysLegRunsBackAlongTheExitRiver()
    {
        // Issue #377 (seen on test map c4). Exit river 5 -> 6 -> 7 -> 8 -> 9, meeting at 5. Tributary A: 1 -> 5. Tributary B is drawn
        // 12 -> 8 -> 7 -> 6 -> 5: it reaches the exit river at 8 and its drawn leg runs back up the river to the meeting. Its
        // water joins at 8; counted along the drawn leg and then down the exit river, it was added twice at 8, 7 and 6.
        int[] r = Receivers(13, new[] { 5, 6, 7, 8, 9 }, new[] { 1, 5 }, new[] { 12, 8, 7, 6, 5 });
        float[] flow = PrescribedCourse.CourseFlow(r, new[] { 1, 12 }, new[] { 10f, 4f });
        Assert.Equal(new[] { 10f, 10f, 10f, 10f, 14f, 14f, 4f }, new[] { flow[1], flow[5], flow[6], flow[7], flow[8], flow[9], flow[12] });
        for (int c = 0; c < r.Length; c++)
        {
            if (r[c] >= 0)
                Assert.True(flow[r[c]] >= flow[c], $"drainage area falls downstream from cell {c} to {r[c]}: {flow[c]} then {flow[r[c]]}");
        }
        Assert.Equal(0f, flow[0]);
    }

    [Fact]
    public void CourseFlowAddsTheRiversWhereTheyMeet()
    {
        int[] r = Receivers(10, new[] { 5, 6, 7 }, new[] { 1, 2, 5 }, new[] { 3, 4, 5 });
        float[] flow = PrescribedCourse.CourseFlow(r, new[] { 1, 3 }, new[] { 2f, 3f });
        Assert.Equal(new[] { 2f, 2f, 3f, 3f, 5f, 5f, 5f }, new[] { flow[1], flow[2], flow[3], flow[4], flow[5], flow[6], flow[7] });
    }

    [Fact]
    public void CourseFlowLeavesOutSkippedCells()
    {
        int[] r = Receivers(4, new[] { 0, 1, 2, 3 });
        float[] flow = PrescribedCourse.CourseFlow(r, new[] { 0 }, new[] { 7f }, new[] { false, false, true, false });
        Assert.Equal(new[] { 7f, 7f, 0f, 7f }, flow);
    }

    [Fact]
    public void DedupeDropsRepeatedNeighbours() =>
        Assert.Equal(new[] { 1, 2, 3 }, PrescribedCourse.Dedupe(new[] { 1, 1, 2, 2, 3 }).ToArray());

    private static System.Collections.Generic.IReadOnlyList<System.Collections.Generic.IReadOnlyList<(float x, float z)>> Paths(params (float x, float z)[][] paths) =>
        paths.Select(p => (System.Collections.Generic.IReadOnlyList<(float x, float z)>)p).ToList();

    [Fact]
    public void NearestOnPathsIsTheFootOnTheNearestSegment()
    {
        var paths = Paths(new[] { (0f, 0f), (10f, 0f), (10f, 10f) });
        Assert.True(PrescribedCourse.NearestOnPaths(paths, 4f, 3f, out float x, out float z));
        Assert.Equal(4f, x, 3);
        Assert.Equal(0f, z, 3);
    }

    [Fact]
    public void NearestOnPathsStopsAtTheEndOfAPath()
    {
        var paths = Paths(new[] { (0f, 0f), (10f, 0f) });
        Assert.True(PrescribedCourse.NearestOnPaths(paths, 15f, 5f, out float x, out float z));
        Assert.Equal(10f, x, 3);
        Assert.Equal(0f, z, 3);
    }

    [Fact]
    public void NearestOnPathsPicksTheNearerOfTwoPaths()
    {
        var paths = Paths(new[] { (0f, 0f), (10f, 0f) }, new[] { (0f, 8f), (10f, 8f) });
        Assert.True(PrescribedCourse.NearestOnPaths(paths, 5f, 6f, out _, out float z));
        Assert.Equal(8f, z, 3);
    }

    [Fact]
    public void NearestOnPathsHasNothingWithoutAPath()
    {
        Assert.False(PrescribedCourse.NearestOnPaths(Paths(), 5f, 6f, out float x, out float z));
        Assert.Equal(5f, x);
        Assert.Equal(6f, z);
    }
}

public class ChannelTreeTests
{
    [Fact]
    public void ACellWhoseDonorHasALargerAreaStaysOnItsOwnRiver()
    {
        // Issue #377. Cell 0 is an unrelated one-cell stream, the smallest in the region. The river runs 1 -> 2 -> 3 -> 4, and
        // cell 2's drainage area is too large (a river counted twice), so the area falls from cell 2 to cell 3. Taken in order of
        // area, cell 3 came before its donor and was attached to the unrelated stream.
        int[] receiver = { -1, 2, 3, 4, -1 };
        float[] area = { 1f, 100f, 300f, 200f, 250f };
        ChannelTree.Channels channels = ChannelTree.Assign(receiver, area, c => true);
        Assert.Equal(2, channels.Courses.Count);
        Assert.Contains(channels.Courses, course => course.SequenceEqual(new[] { 0 }));
        Assert.Contains(channels.Courses, course => course.SequenceEqual(new[] { 1, 2, 3, 4 }));
    }

    [Fact]
    public void UpstreamFirstKeepsEveryDonorBeforeItsReceiverWhateverTheAreas()
    {
        // 0 -> 1 -> 2 -> 3 and 4 -> 2, with areas that fall downstream in two places.
        int[] receiver = { 1, 2, 3, -1, 2 };
        float[] area = { 50f, 10f, 5f, 1f, 7f };
        List<int> order = ChannelTree.UpstreamFirst(receiver, area, c => true);
        Assert.Equal(5, order.Count);
        for (int c = 0; c < receiver.Length; c++)
        {
            if (receiver[c] >= 0)
                Assert.True(order.IndexOf(c) < order.IndexOf(receiver[c]), $"cell {c} comes after its receiver {receiver[c]}");
        }
    }

    [Fact]
    public void UpstreamFirstIsTheOrderByAreaWhereAreaGrowsDownstream()
    {
        // Two branches joining at 4, then on to 5; equal areas (3 and 4's donors) are ranked by the tree.
        int[] receiver = { 1, 4, 3, 4, 5, -1 };
        float[] area = { 2f, 6f, 1f, 6f, 13f, 14f };
        Assert.Equal(new[] { 2, 0, 1, 3, 4, 5 }, ChannelTree.UpstreamFirst(receiver, area, c => true).ToArray());
    }

    [Fact]
    public void AtAJunctionTheLargerDonorKeepsItsChannelAndTheSmallerEndsThere()
    {
        // 0 -> 1 -> 4 (large) and 2 -> 3 -> 4 (small), then 4 -> 5.
        int[] receiver = { 1, 4, 3, 4, 5, -1 };
        float[] area = { 5f, 6f, 1f, 2f, 9f, 10f };
        ChannelTree.Channels channels = ChannelTree.Assign(receiver, area, c => true);
        int large = channels.Courses.FindIndex(course => course[0] == 0), small = channels.Courses.FindIndex(course => course[0] == 2);
        Assert.Equal(new[] { 0, 1, 4, 5 }, channels.Courses[large].ToArray());
        Assert.Equal(new[] { 2, 3, 4 }, channels.Courses[small].ToArray());
        Assert.Equal(large, channels.Parents[small]);
        Assert.Equal(-1, channels.Parents[large]);
        Assert.Equal(1, channels.Orders[small]);
        Assert.Equal(2, channels.Orders[large]);
    }

    [Fact]
    public void CellsBelowTheChannelThresholdAreLeftOut()
    {
        int[] receiver = { 1, 2, -1 };
        float[] area = { 1f, 5f, 6f };
        ChannelTree.Channels channels = ChannelTree.Assign(receiver, area, c => area[c] >= 5f);
        Assert.Equal(new[] { 1, 2 }, channels.Courses.Single().ToArray());
    }

    /// <summary>A river along z = 5 (x from 0 to 10) and a tributary coming down x = 5 from z = 10 to join it at (5, 5); 11 by 11 cells.</summary>
    private static void RiverWithTributary(out List<int> cells, out int[] receiver, out int[] main, out float[] width, float riverWidth, float tributaryWidth)
    {
        const int size = 11;
        receiver = Enumerable.Repeat(-1, size * size).ToArray();
        main = Enumerable.Repeat(-1, size * size).ToArray();
        width = new float[size * size];
        cells = new List<int>();
        for (int z = 10; z >= 6; z--)
        {
            int c = z * size + 5;
            cells.Add(c);
            receiver[c] = c - size;
            if (z < 10)
                main[c] = c + size;
            width[c] = tributaryWidth;
        }
        for (int x = 0; x <= 10; x++)
        {
            int c = 5 * size + x;
            cells.Add(c);
            receiver[c] = x < 10 ? c + 1 : -1;
            if (x > 0)
                main[c] = c - 1;
            width[c] = riverWidth;
        }
    }

    [Fact]
    public void AStreamRunsThroughTheJunctionsWhereItIsTheMainDonor()
    {
        RiverWithTributary(out List<int> cells, out int[] receiver, out int[] main, out _, 7f, 1f);
        int[] stream = ChannelReach.Streams(cells, receiver, main);
        int tributary = stream[10 * 11 + 5], river = stream[5 * 11];
        Assert.NotEqual(tributary, river);
        for (int z = 6; z <= 10; z++)
            Assert.Equal(tributary, stream[z * 11 + 5]);
        // The junction cell and everything below it belong to the river: the tributary is not its main donor.
        for (int x = 0; x <= 10; x++)
            Assert.Equal(river, stream[5 * 11 + x]);
        Assert.Equal(-1, stream[0]);
    }

    [Fact]
    public void ATributaryLiesInsideTheWiderRiverAsFarAsTheRiversWaterReaches()
    {
        RiverWithTributary(out List<int> cells, out int[] receiver, out int[] main, out float[] width, 7f, 1f);
        int[] stream = ChannelReach.Streams(cells, receiver, main);
        int[] host = ChannelReach.Hosts(cells, stream, width, c => width[c] * 0.5f, 11, 11);
        // Reach 3.5 plus half a cell: the cells 1, 2 and 3 away lie inside, the cell 4 away is the bank.
        for (int z = 6; z <= 8; z++)
            Assert.Equal(5 * 11 + 5, host[z * 11 + 5]);
        Assert.Equal(-1, host[9 * 11 + 5]);
        Assert.Equal(-1, host[10 * 11 + 5]);
        // The river lies inside nothing: the tributary is narrower, and its own cells never hold each other.
        for (int x = 0; x <= 10; x++)
            Assert.Equal(-1, host[5 * 11 + x]);
    }

    [Fact]
    public void AChannelIsNeverInsideOneNoWiderThanItself()
    {
        RiverWithTributary(out List<int> cells, out int[] receiver, out int[] main, out float[] width, 7f, 7f);
        int[] stream = ChannelReach.Streams(cells, receiver, main);
        int[] host = ChannelReach.Hosts(cells, stream, width, c => width[c] * 0.5f, 11, 11);
        // No channel cell lies in another channel's water (ground that is no channel does: see the test of ground beside a river).
        Assert.All(cells, c => Assert.Equal(-1, host[c]));
    }

    [Fact]
    public void WaterWithNoReachHoldsNothing()
    {
        RiverWithTributary(out List<int> cells, out int[] receiver, out int[] main, out float[] width, 7f, 1f);
        int[] stream = ChannelReach.Streams(cells, receiver, main);
        int[] host = ChannelReach.Hosts(cells, stream, width, c => 0f, 11, 11);
        Assert.All(host, h => Assert.Equal(-1, h));
    }

    [Fact]
    public void GroundBesideARiverLiesInTheNearestRiverCellsWater()
    {
        RiverWithTributary(out List<int> cells, out int[] receiver, out int[] main, out float[] width, 7f, 1f);
        int[] stream = ChannelReach.Streams(cells, receiver, main);
        int[] host = ChannelReach.Hosts(cells, stream, width, c => width[c] * 0.5f, 11, 11);
        // A cell that is no channel, 2 cells off the river at x = 2: in the water of the river cell straight across from it.
        Assert.Equal(5 * 11 + 2, host[3 * 11 + 2]);
        // 4 cells off: outside the reach of 3.5 plus half a cell.
        Assert.Equal(-1, host[1 * 11 + 2]);
        // A held cell (an outlet, a prescribed course) lies in nobody's water.
        int[] kept = ChannelReach.Hosts(cells, stream, width, c => width[c] * 0.5f, 11, 11, i => i == 3 * 11 + 2);
        Assert.Equal(-1, kept[3 * 11 + 2]);
    }

    /// <summary>The river and tributary of <see cref="RiverWithTributary"/> on a plain 10 m high, the river's line cut to 4 m falling 0.01 m per cell.</summary>
    private static RiverBodies BodiesOnAPlain(out float[] ground, out int[] receiver, out List<int> cells)
    {
        RiverWithTributary(out cells, out receiver, out int[] main, out float[] width, 7f, 1f);
        ground = Enumerable.Repeat(10f, 121).ToArray();
        for (int x = 0; x <= 10; x++)
            ground[5 * 11 + x] = 4f - 0.01f * x;
        int[] stream = ChannelReach.Streams(cells, receiver, main);
        float[] w = width;
        return new RiverBodies(ChannelReach.Hosts(cells, stream, width, c => w[c] * 0.5f, 11, 11), 11, 11);
    }

    [Fact]
    public void ARiversBodyIsLevelAcrossItsWidthAndHandsItsWaterToTheRiver()
    {
        RiverBodies bodies = BodiesOnAPlain(out float[] ground, out int[] receiver, out _);
        Assert.True(bodies.Level(ground) > 0);
        Assert.True(bodies.Bind(ground, receiver) > 0);
        // Straight across from the river cell at x = 2: exactly its level, and its water goes straight to it.
        for (int z = 2; z <= 8; z++)
        {
            if (z == 5)
                continue;
            Assert.Equal(ground[5 * 11 + 2], ground[z * 11 + 2]);
            Assert.Equal(5 * 11 + 2, receiver[z * 11 + 2]);
            Assert.True(bodies.Bound[z * 11 + 2]);
        }
        // The plain outside the reach keeps its height, and the river's own line its fall.
        Assert.Equal(10f, ground[0 * 11 + 2]);
        Assert.Equal(4f - 0.01f * 3, ground[5 * 11 + 3]);
        // The tributary's cells inside the river's water hand over like any other cell there.
        Assert.Equal(5 * 11 + 5, receiver[7 * 11 + 5]);
        Assert.False(bodies.Bound[9 * 11 + 5]);
    }

    [Fact]
    public void GroundBelowTheRiversLevelIsNotInItsBody()
    {
        RiverBodies bodies = BodiesOnAPlain(out float[] ground, out int[] receiver, out _);
        int low = 3 * 11 + 2;
        ground[low] = 1f;
        receiver[low] = 2 * 11 + 2;
        bodies.Level(ground);
        bodies.Bind(ground, receiver);
        Assert.Equal(1f, ground[low]);
        Assert.Equal(2 * 11 + 2, receiver[low]);
        Assert.False(bodies.Bound[low]);
    }

    [Fact]
    public void ABoundCellIsWorkedBeforeTheCellItHandsTo()
    {
        RiverBodies bodies = BodiesOnAPlain(out float[] ground, out int[] receiver, out _);
        bodies.Level(ground);
        bodies.Bind(ground, receiver);
        int river = 5 * 11 + 2, beside = 4 * 11 + 2;
        Assert.Equal(ground[river], ground[beside]);
        Assert.True(RiverBodies.HighestFirst(ground, bodies, beside, river) < 0);
        Assert.True(RiverBodies.HighestFirst(ground, bodies, river, beside) > 0);
        // Different heights: height alone decides, with or without bodies.
        Assert.True(RiverBodies.HighestFirst(ground, bodies, 0, river) < 0);
        Assert.Equal(RiverBodies.HighestFirst(ground, null, 0, river), RiverBodies.HighestFirst(ground, bodies, 0, river));
    }

    [Fact]
    public void ARiverCanLeaveItsBodyOnlyAtItsEdge()
    {
        RiverBodies bodies = BodiesOnAPlain(out float[] ground, out int[] receiver, out _);
        bodies.Level(ground);
        bodies.Bind(ground, receiver);
        int river = 5 * 11 + 2;
        var ways = bodies.WaysOut(river);
        // The cells next to the line are in the body: no way out. The river's own line up and down is.
        Assert.DoesNotContain(4 * 11 + 2, ways);
        Assert.DoesNotContain(6 * 11 + 2, ways);
        Assert.Contains(5 * 11 + 1, ways);
        Assert.Contains(5 * 11 + 3, ways);
        // The first cells of the plain beyond the body, on both sides, are.
        Assert.Contains(1 * 11 + 2, ways);
        Assert.Contains(9 * 11 + 2, ways);
        Assert.All(ways, j => Assert.False(bodies.Bound[j] && bodies.River[j] == river));
    }

    [Fact]
    public void AChannelWithNoBodyKeepsItsEightNeighboursAsWaysOut()
    {
        var bodies = new RiverBodies(Enumerable.Repeat(-1, 121).ToArray(), 11, 11);
        Assert.Equal(8, bodies.WaysOut(5 * 11 + 5).Count);
        Assert.Equal(3, bodies.WaysOut(0).Count);
    }
}
