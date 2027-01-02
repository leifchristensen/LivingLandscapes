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

    [Fact]
    public void CutDownhillWithAFallLeavesEveryCellStrictlyBelowTheOneBefore()
    {
        float[] g = { 5f, 5f, 6f, 1f };
        PrescribedCourse.CutDownhill(g, Receivers(4, new[] { 0, 1, 2, 3 }), 0.5f);
        Assert.Equal(new[] { 5f, 4.5f, 4f, 1f }, g);
    }

    /// <summary>A small river (cells 0, 1) keeps its own steep slope down to the large one (3, 4) it joins at 4, which falls gently (issue 399).</summary>
    [Fact]
    public void EachRiverFallsAtItsOwnSlopeUpToWhereTheyJoin()
    {
        int[] r = Receivers(6, new[] { 3, 4, 5 }, new[] { 0, 1, 4 });
        float[] flow = PrescribedCourse.CourseFlow(r, new[] { 3, 0 }, new[] { 9f, 1f }), fall = System.Array.ConvertAll(flow, q => q > 5f ? 0.125f : 0.5f);
        float[] g = { 5f, 5f, 0f, 4f, 5f, 5f };
        PrescribedCourse.CutDownhill(g, r, fall);
        Assert.Equal(new[] { 5f, 4.5f, 0f, 4f, 3.875f, 3.75f }, g);
        float[] low = new float[6];
        PrescribedCourse.RaiseToSea(low, r, new[] { false, false, false, false, false, true }, 1f, fall, 6);
        Assert.Equal(1.125f, low[4], 5);
        Assert.Equal(1.25f, low[3], 5);
        Assert.True(low[0] - low[1] >= 0.5f && low[1] - low[4] >= 0.5f);
    }

    /// <summary>
    /// A creek that rises on the map comes up over many cells, most of them beside its course: it falls at the slope of all its water, not of the
    /// one spring on its line (issue 399; a creek on flat land had cut itself a gorge 5 m deep).
    /// </summary>
    [Fact]
    public void ARiverThatRisesOnTheMapBringsAllItsSpringsToTheHeadOfItsCourse()
    {
        // The course runs 0 -> 1 -> 2 -> 3. Springs rise at 1 (on it) and at 4, 5 and 6 (beside it).
        int[] r = Receivers(8, new[] { 0, 1, 2, 3 });
        bool[] source = { false, true, false, false, true, true, true, false };
        float[] inflow = { 0f, 2f, 0f, 0f, 2f, 2f, 2f, 9f };
        var sources = PrescribedCourse.Sources(source, inflow, 0, _ => false);
        float[] flow = PrescribedCourse.CourseFlow(r, sources.ConvertAll(s => s.cell), sources.ConvertAll(s => s.flow));
        Assert.Equal(new[] { 8f, 8f, 8f, 8f, 0f, 0f, 0f, 0f }, flow);
        // Rivers from beyond the map keep the edge cells they enter by.
        Assert.Equal(new[] { (1, 2f), (4, 2f), (5, 2f), (6, 2f) }, PrescribedCourse.Sources(source, inflow, 0, _ => true).ToArray());
    }

    [Fact]
    public void ACourseNeverLiesBelowTheSeaAndClimbsInlandAtItsOwnSlope()
    {
        // Cell 4 is the sea, whose bed is left alone. Cells 1 to 3 lie too low; cell 0 stands higher than it must and stays.
        float[] g = { 3f, -2f, 0.1f, 0.2f, -5f };
        int[] r = Receivers(5, new[] { 0, 1, 2, 3, 4 });
        Assert.Equal(3, PrescribedCourse.RaiseToSea(g, r, new[] { false, false, false, false, true }, 0f, 0.25f, 5));
        Assert.Equal(new[] { 3f, 0.75f, 0.5f, 0.25f, -5f }, g);
    }

    [Fact]
    public void ADipUpstreamCannotPullTheCourseBelowTheSea()
    {
        // Without the bound the dip at cell 1 would cut cells 2 and 3 to -2.25 and -2.5.
        float[] g = { 3f, -2f, 2f, 2f, -5f };
        int[] r = Receivers(5, new[] { 0, 1, 2, 3, 4 });
        PrescribedCourse.RaiseToSea(g, r, new[] { false, false, false, false, true }, 0f, 0.25f, 5);
        PrescribedCourse.CutDownhill(g, r, 0.25f);
        Assert.Equal(new[] { 3f, 0.75f, 0.5f, 0.25f, -5f }, g);
    }

    [Fact]
    public void ACourseThatLeavesBesideTheSeaEndsNoLowerThanTheSea()
    {
        float[] g = { 4f, 1f, 1f };
        PrescribedCourse.RaiseToSea(g, Receivers(3, new[] { 0, 1, 2 }), new bool[3], 2f, 0.5f, 3);
        Assert.Equal(new[] { 4f, 2.5f, 2f }, g);
    }

    [Fact]
    public void WithoutASeaACourseIsLeftAsItIs()
    {
        float[] g = { 1f, -3f, -9f };
        Assert.Equal(0, PrescribedCourse.RaiseToSea(g, Receivers(3, new[] { 0, 1, 2 }), new bool[3], float.NaN, 0.5f, 3));
        Assert.Equal(new[] { 1f, -3f, -9f }, g);
    }

    [Fact]
    public void LandTheCourseReachesBeyondTheSeaIsNotCutToTheSeaBed()
    {
        // Land, land, sea, land, exit: the course crosses a bay and leaves over the far shore.
        float[] g = { 3f, 1f, -5f, 1f, -1f };
        bool[] sea = { false, false, true, false, false };
        int[] r = Receivers(5, new[] { 0, 1, 2, 3, 4 });
        PrescribedCourse.RaiseToSea(g, r, sea, 0f, 0.25f, 5);
        PrescribedCourse.CutDownhill(g, r, 0.25f, sea);
        Assert.Equal(new[] { 3f, 1f, -5f, 1f, 0f }, g);
    }

    [Fact]
    public void ADiagonalStepClimbsByItsOwnLength()
    {
        // Two by two cells: cell 0 drains diagonally to cell 3, the sea.
        float[] g = { -1f, 0f, 0f, -5f };
        PrescribedCourse.RaiseToSea(g, Receivers(4, new[] { 0, 3 }), new[] { false, false, false, true }, 0f, 0.5f, 2);
        Assert.Equal(0.5f * 1.414f, g[0], 5);
    }

    [Fact]
    public void ACourseThatEndsOnLandInsideTheMapStillFallsToTheSeaBesideIt()
    {
        // Three by three cells: the course runs from cell 3 to the middle cell 4 and stops there, beside the sea at cell 5. At the
        // sea's own level the last cell would have no lower neighbour, and the river would end on land.
        var g = new float[9];
        g[3] = g[4] = -1f;
        PrescribedCourse.RaiseToSea(g, Receivers(9, new[] { 3, 4 }), new[] { false, false, false, false, false, true, false, false, false }, 0f, 0.25f, 3);
        Assert.Equal(0.25f, g[4]);
        Assert.Equal(0.5f, g[3]);
    }

    [Fact]
    public void ACourseThatEndsInlandStandsTheFallOverItsWayToTheSeaAboveIt()
    {
        // Six by three cells, the sea at cell 10: the course ends at cell 7, three cells from it.
        var g = new float[18];
        g[6] = g[7] = -1f;
        var sea = new bool[18];
        sea[10] = true;
        PrescribedCourse.RaiseToSea(g, Receivers(18, new[] { 6, 7 }), sea, 0f, 0.25f, 6);
        Assert.Equal(0.75f, g[7]);
        Assert.Equal(1f, g[6]);
    }

    [Fact]
    public void OnlyCellsOfTheCourseAreRaisedToTheSea()
    {
        float[] g = { -1f, -1f, -1f, -1f };
        PrescribedCourse.RaiseToSea(g, Receivers(4, new[] { 0, 1 }), new[] { false, true, false, false }, 0f, 0.5f, 4);
        Assert.Equal(new[] { 0.5f, -1f, -1f, -1f }, g);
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
        int[] host = ChannelReach.Hosts(cells, stream, width, c => width[c] * 0.5f, null, 11, 11);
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
        int[] host = ChannelReach.Hosts(cells, stream, width, c => width[c] * 0.5f, null, 11, 11);
        // No channel cell lies in another channel's water (ground that is no channel does: see the test of ground beside a river).
        Assert.All(cells, c => Assert.Equal(-1, host[c]));
    }

    [Fact]
    public void WaterWithNoReachHoldsNothing()
    {
        RiverWithTributary(out List<int> cells, out int[] receiver, out int[] main, out float[] width, 7f, 1f);
        int[] stream = ChannelReach.Streams(cells, receiver, main);
        int[] host = ChannelReach.Hosts(cells, stream, width, c => 0f, null, 11, 11);
        Assert.All(host, h => Assert.Equal(-1, h));
    }

    [Fact]
    public void GroundBesideARiverLiesInTheNearestRiverCellsWater()
    {
        RiverWithTributary(out List<int> cells, out int[] receiver, out int[] main, out float[] width, 7f, 1f);
        int[] stream = ChannelReach.Streams(cells, receiver, main);
        int[] host = ChannelReach.Hosts(cells, stream, width, c => width[c] * 0.5f, null, 11, 11);
        // A cell that is no channel, 2 cells off the river at x = 2: in the water of the river cell straight across from it.
        Assert.Equal(5 * 11 + 2, host[3 * 11 + 2]);
        // 4 cells off: outside the reach of 3.5 plus half a cell.
        Assert.Equal(-1, host[1 * 11 + 2]);
        // A held cell (an outlet, a prescribed course) lies in nobody's water.
        int[] kept = ChannelReach.Hosts(cells, stream, width, c => width[c] * 0.5f, null, 11, 11, i => i == 3 * 11 + 2);
        Assert.Equal(-1, kept[3 * 11 + 2]);
    }

    [Fact]
    public void AChannelCellInTheSeaHoldsNoLandAsItsWater()
    {
        // A river runs along z = 5 to the sea at x = 8; a second wide channel cell lies in the sea beside its end, at (8, 3).
        var cells = new List<int>();
        var stream = Enumerable.Repeat(-1, 121).ToArray();
        var width = new float[121];
        var sea = new bool[121];
        for (int i = 0; i < 121; i++)
            sea[i] = i % 11 >= 8;
        for (int x = 0; x <= 8; x++)
        {
            cells.Add(5 * 11 + x);
            stream[5 * 11 + x] = 0;
            width[5 * 11 + x] = 7f;
        }
        int inSea = 3 * 11 + 8;
        cells.Add(inSea);
        stream[inSea] = 1;
        width[inSea] = 9f;

        // Without the sea it takes the land beside the river's last stretch as its own water.
        int[] before = ChannelReach.Hosts(cells, stream, width, c => width[c] * 0.5f, null, 11, 11);
        Assert.Equal(inSea, before[4 * 11 + 6]);
        int[] host = ChannelReach.Hosts(cells, stream, width, c => width[c] * 0.5f, sea, 11, 11);
        Assert.DoesNotContain(host, h => h >= 0 && sea[h]);
        // That land lies in the water of the river's own stretch, straight across from it.
        Assert.Equal(5 * 11 + 6, host[4 * 11 + 6]);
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
        return new RiverBodies(ChannelReach.Hosts(cells, stream, width, c => w[c] * 0.5f, null, 11, 11), 11, 11, stream);
    }

    [Fact]
    public void ARiversBodyIsLevelAcrossItsWidthAndHandsItsWaterToTheRiver()
    {
        RiverBodies bodies = BodiesOnAPlain(out float[] ground, out int[] receiver, out _);
        Assert.True(bodies.Level(ground) > 0);
        Assert.True(bodies.Bind(ground, receiver) > 0);
        // Across from the river cell at x = 2: each cell takes that cell's level exactly and hands its water straight to it.
        for (int z = 2; z <= 8; z++)
        {
            if (z == 5)
                continue;
            const int with = 5 * 11 + 2;
            Assert.Equal(ground[with], ground[z * 11 + 2]);
            Assert.Equal(with, receiver[z * 11 + 2]);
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
    public void GroundBelowTheRiversLevelInsideItsWidthIsUnderTheRiversWater()
    {
        RiverBodies bodies = BodiesOnAPlain(out float[] ground, out int[] receiver, out _);
        int low = 3 * 11 + 2;
        ground[low] = 1f;
        receiver[low] = 2 * 11 + 2;
        // Before the fill the low ground is already under the river's water, so the fill sees it there.
        bodies.Level(ground);
        Assert.Equal(ground[5 * 11 + 2], ground[low]);
        bodies.Bind(ground, receiver);
        // The river's bed there: the water stands at the river's level over it, and it is the river's water.
        Assert.Equal(ground[5 * 11 + 2], ground[low]);
        Assert.Equal(5 * 11 + 2, receiver[low]);
        Assert.True(bodies.Bound[low]);
    }

    [Fact]
    public void AChannelBelowTheRiversLevelIsNotInItsBodyNorTheGroundBeyondIt()
    {
        RiverBodies bodies = BodiesOnAPlain(out float[] ground, out int[] receiver, out _);
        // The tributary's cell next to the river at x = 5 lies below the river: water does not run uphill into a river, and
        // the tributary's cells beyond it, though within reach, are cut off from the river.
        int low = 6 * 11 + 5, beyond = 7 * 11 + 5, farther = 8 * 11 + 5;
        ground[low] = 1f;
        receiver[low] = 6 * 11 + 4;
        bodies.Level(ground);
        bodies.Bind(ground, receiver);
        Assert.False(bodies.Bound[low]);
        Assert.Equal(1f, ground[low]);
        Assert.Equal(6 * 11 + 4, receiver[low]);
        Assert.False(bodies.Bound[beyond]);
        Assert.False(bodies.Bound[farther]);
        // The other bank is untouched by it.
        Assert.True(bodies.Bound[4 * 11 + 5]);
        Assert.True(bodies.Bound[3 * 11 + 5]);
    }

    [Fact]
    public void ACellTheFillLeavesBelowItsHostLeavesTheBodyAndNothingIsRaisedAfterTheFill()
    {
        RiverBodies bodies = BodiesOnAPlain(out float[] ground, out int[] receiver, out _);
        bodies.Level(ground);
        // As after a fill that left this cell lower than the river cell it lies with (a filled hollow falling to its spill).
        int cell = 4 * 11 + 2;
        ground[cell] -= 0.05f;
        receiver[cell] = 4 * 11 + 3;
        float left = ground[cell];
        bodies.Bind(ground, receiver);
        Assert.False(bodies.Bound[cell]);
        Assert.Equal(left, ground[cell]);
        Assert.Equal(4 * 11 + 3, receiver[cell]);
        // Every cell that hands over lies exactly at the level of the cell it hands to: no cell drains to a higher one.
        for (int i = 0; i < 121; i++)
        {
            if (bodies.Bound[i])
                Assert.Equal(ground[bodies.Host[i]], ground[i]);
        }
    }

    [Fact]
    public void WhetherACellIsInABodyDoesNotDependOnAChainOfHostsNearerTheRiver()
    {
        // The tributary's water (its cell two off the river) holds the cell beside it, a chain of two hosts; the cell beyond that one
        // lies straight with the river. It is joined to the river whichever of the two is looked at first.
        RiverWithTributary(out List<int> cells, out int[] receiver, out int[] main, out _, 7f, 1f);
        int[] stream = ChannelReach.Streams(cells, receiver, main);
        var ground = Enumerable.Repeat(10f, 121).ToArray();
        for (int x = 0; x <= 10; x++)
            ground[5 * 11 + x] = 4f;
        int river = 5 * 11 + 5, tributary = 6 * 11 + 5, between = 6 * 11 + 6, beyond = 7 * 11 + 6;
        var host = Enumerable.Repeat(-1, 121).ToArray();
        host[tributary] = river;
        host[between] = tributary;
        host[beyond] = river + 1;
        var bodies = new RiverBodies(host, 11, 11, stream);
        bodies.Level(ground);
        Assert.True(bodies.Bound[tributary]);
        Assert.True(bodies.Bound[between]);
        Assert.True(bodies.Bound[beyond]);
        Assert.Equal(river, bodies.River[between]);
    }

    [Fact]
    public void ABoundCellIsWorkedBeforeTheCellItHandsTo()
    {
        RiverBodies bodies = BodiesOnAPlain(out float[] ground, out int[] receiver, out _);
        bodies.Level(ground);
        bodies.Bind(ground, receiver);
        int river = 5 * 11 + 2, beside = 4 * 11 + 2;
        Assert.Equal(river, bodies.Host[beside]);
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
        var on = bodies.WaysOn(river);
        // The cells next to the line are in the body: no way on. The river's own line up and down is.
        Assert.DoesNotContain(4 * 11 + 2, on);
        Assert.DoesNotContain(6 * 11 + 2, on);
        Assert.Contains(5 * 11 + 1, on);
        Assert.Contains(5 * 11 + 3, on);
        // But running on down its own line is no division of the river.
        Assert.DoesNotContain(5 * 11 + 1, bodies.SecondWays(river));
        Assert.DoesNotContain(5 * 11 + 3, bodies.SecondWays(river));
        // The first cells of the plain beyond the body, on both sides, are its banks; no cell of the body or of the river's line is.
        var bank = bodies.BankCells(river);
        Assert.Contains(1 * 11 + 2, bank);
        Assert.Contains(9 * 11 + 2, bank);
        Assert.All(bank, j => Assert.False(bodies.Bound[j]));
        Assert.All(bank, j => Assert.NotEqual(5, j / 11));
        Assert.Equal(bank.Count, bank.Distinct().Count());
        // A cell handed over to the river has no way of its own: its water is the river's.
        Assert.Empty(bodies.WaysOn(4 * 11 + 2));
        Assert.Empty(bodies.BankCells(4 * 11 + 2));
    }

    [Fact]
    public void AChannelWithNoBodyKeepsItsEightNeighboursAsWaysOut()
    {
        var bodies = new RiverBodies(Enumerable.Repeat(-1, 121).ToArray(), 11, 11);
        Assert.Equal(8, bodies.WaysOn(5 * 11 + 5).Count);
        Assert.Equal(3, bodies.WaysOn(0).Count);
    }
}
