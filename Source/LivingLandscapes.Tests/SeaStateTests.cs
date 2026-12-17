using System.Linq;
using System;
using System.Collections.Generic;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// Step D3 (the sea fills in the erosion model): the sea mask promotes a cell once and never back, a region-edge cell and the river's exit
/// stay sea, the beds never go above their room, the sea fill and the ledger close, and the yield divisor follows the outlets.
/// </summary>
public class SeaStateTests
{
    private const int GX = 40, GZ = 31;

    private static SeaState NewSea(float depth = 1f)
    {
        // Land on the left third, sea to the right of column 12.
        var depths = new float[GX * GZ];
        for (int z = 0; z < GZ; z++)
        {
            for (int x = 12; x < GX; x++)
                depths[z * GX + x] = depth;
        }
        return new SeaState(GX, GZ, depths);
    }

    [Fact]
    public void Promote_TurnsASeaCellIntoLandOnce()
    {
        SeaState sea = NewSea();
        int cell = 15 * GX + 20;
        Assert.True(sea.Sea[cell]);
        Assert.True(sea.Promote(cell));
        Assert.False(sea.Sea[cell]);
        Assert.Equal(1, sea.Promoted);
        int version = sea.Version;
        Assert.False(sea.Promote(cell)); // already land: refused, nothing counted twice
        Assert.Equal(1, sea.Promoted);
        Assert.Equal(version, sea.Version);
    }

    [Fact]
    public void ReleaseEnclosed_TurnsSeaCutOffByNewLandIntoLand_AndKeepsTheOpenSea()
    {
        SeaState sea = NewSea();
        bool[] before = SeaExit.OpenSea(sea);
        // A wall of promoted land at column 25 from row 5 to row 25 splits nothing yet: the sea goes round it at the top and the bottom.
        for (int z = 5; z <= 25; z++)
            Assert.True(sea.Promote(z * GX + 25));
        Assert.Equal(0, sea.ReleaseEnclosed(before));
        // Closing the wall to the region edges (rows 1 to 4 and 26 to 29; the edge rows stay sea) leaves the sea east of the wall joined to the border only by the edge rows, so it is still open.
        for (int z = 1; z <= 29; z++)
            sea.Promote(z * GX + 25);
        // The edge rows 0 and 30 are sea still, so east and west stay joined: nothing is cut off.
        Assert.Equal(0, sea.ReleaseEnclosed(before));
    }

    [Fact]
    public void ReleaseEnclosed_AnEnclosedBay_BecomesLandAndNoLongerAnOutlet()
    {
        SeaState sea = NewSea();
        bool[] before = SeaExit.OpenSea(sea);
        // A ring of promoted land round a block of sea in the middle of the open sea (columns 20 to 24, rows 10 to 14, ring one cell out).
        for (int z = 9; z <= 15; z++)
        {
            for (int x = 19; x <= 25; x++)
            {
                if (z == 9 || z == 15 || x == 19 || x == 25)
                    Assert.True(sea.Promote(z * GX + x));
            }
        }
        int inside = 12 * GX + 22;
        Assert.True(sea.Sea[inside]);
        int version = sea.Version;
        int released = sea.ReleaseEnclosed(before);
        Assert.Equal(25, released);                    // the 5 x 5 bay
        Assert.False(sea.Sea[inside]);                 // ordinary land now: not an outlet, drained and filled like any basin
        Assert.True(sea.Sea[12 * GX + 30]);            // the open sea outside the ring is untouched
        Assert.True(sea.Version > version);            // readers of the land regions look again
        Assert.Equal(0, sea.ReleaseEnclosed(before));  // idempotent
    }

    [Fact]
    public void ReleaseEnclosed_KeepsTheRiversExit()
    {
        SeaState sea = NewSea();
        bool[] before = SeaExit.OpenSea(sea);
        for (int z = 9; z <= 15; z++)
        {
            for (int x = 19; x <= 25; x++)
            {
                if (z == 9 || z == 15 || x == 19 || x == 25)
                    sea.Promote(z * GX + x);
            }
        }
        int exit = 12 * GX + 22;
        Assert.Equal(24, sea.ReleaseEnclosed(before, exit));
        Assert.True(sea.Sea[exit]); // SeaExit.Extend carries the world river on over the new land from it
    }

    [Fact]
    public void Promote_RefusesRegionEdgeLandAndTheExit()
    {
        SeaState sea = NewSea();
        Assert.False(sea.Promote(15 * GX + GX - 1)); // region edge
        Assert.False(sea.Promote(0 * GX + 20));      // region edge
        Assert.False(sea.Promote(5 * GX + 3));       // land from the start
        Assert.False(sea.Promote(15 * GX + 20, keep: 15 * GX + 20)); // the river's exit stays an outlet
        Assert.True(sea.Sea[15 * GX + 20]);
        Assert.Equal(0, sea.Promoted);
    }

    /// <summary>A river dropping 'delivered' into the sea cell at (12, 15), draining east; every other cell is empty.</summary>
    private static (float[] delivered, bool[] outlet, int[] receiver, float[] area) River(SeaState sea, float delivered)
    {
        var d = new float[GX * GZ];
        var outlet = new bool[GX * GZ];
        var receiver = new int[GX * GZ];
        var area = new float[GX * GZ];
        for (int i = 0; i < receiver.Length; i++)
        {
            receiver[i] = -1;
            area[i] = 1f;
            outlet[i] = sea.Sea[i];
        }
        int mouth = 15 * GX + 12;
        receiver[15 * GX + 11] = mouth;
        area[15 * GX + 11] = 50f;
        d[mouth] = delivered;
        return (d, outlet, receiver, area);
    }

    /// <summary>Model heights: the land (left of column 12) stands 'land' high, the sea is 0.</summary>
    private static float[] Heights(float land)
    {
        var h = new float[GX * GZ];
        for (int z = 0; z < GZ; z++)
        {
            for (int x = 0; x < 12; x++)
                h[z * GX + x] = land;
        }
        return h;
    }

    private static SeaFillPass.Settings Settings(double wave = 0.0) => new SeaFillPass.Settings
    {
        WaveShare = wave, SpreadRate = 0.12f,
        MapCellsPerModelCell = 2f, MetresPerModelCell = 2f, ManningN = 0.035f, Sediment = new SedimentSettings(), ReferenceWidthModelCells = 3f, KeepExit = -1,
    };

    [Fact]
    public void Run_MassClosesAndBedsNeverExceedTheirRoom()
    {
        SeaState sea = NewSea(0.5f);
        var (delivered, outlet, receiver, area) = River(sea, 400f);
        var landHeight = new float[GX * GZ];
        SeaPassResult r = SeaFillPass.Run(sea, delivered, outlet, receiver, area, Heights(5f), 1f, Settings(0.3), landHeight);
        Assert.Equal(400.0, r.Retained + r.RemovedByWaves + r.Washload + r.NoRoom + r.PastMapEdge, 6);
        Assert.Equal(r.Delivered, r.Retained + r.RemovedByWaves + r.Washload + r.NoRoom + r.PastMapEdge, 6);
        // Room is never negative: a bed rises only to its own top (at most the mouth's depth), never past it by more than float rounding.
        float depth = Math.Max(SeaFillPass.MinMouthDepth, SeaFillPass.MouthDepthPerRootWidth * (float)Math.Sqrt(3f * 2f));
        for (int i = 0; i < sea.Bed.Length; i++)
        {
            Assert.True(sea.Bed[i] <= depth + 1e-4f, $"bed {sea.Bed[i]} above the promotion height {depth}");
            if (!sea.Sea[i] && i % GX >= 12)
                Assert.True(sea.Bed[i] >= SeaFillPass.MinMouthDepth * SeaFillPass.MinCeilingShare - 1e-4f, "a promoted cell reached at least the least bar height");
        }
        Assert.True(r.PromotedCells > 0);
        foreach (int c in r.Cells)
            Assert.True(landHeight[c] > 0f);
    }

    /// <summary>Promotes every sea cell in the box but the exit, so new land walls the exit in.</summary>
    private static void WallIn(SeaState sea, int exit, int x0, int x1, int z0, int z1)
    {
        for (int z = z0; z <= z1; z++)
        {
            for (int x = x0; x <= x1; x++)
            {
                if (z * GX + x != exit)
                    sea.Promote(z * GX + x, keep: exit);
            }
        }
    }

    /// <summary>Follows receivers from the exit; fails on a loop. Returns the chain after the exit.</summary>
    private static List<int> Chain(int[] receiver, int exit)
    {
        var chain = new List<int>();
        int c = exit;
        while (receiver[c] >= 0)
        {
            c = receiver[c];
            chain.Add(c);
            Assert.True(chain.Count <= receiver.Length, "the chain from the exit loops");
        }
        return chain;
    }

    [Fact]
    public void Exit_RunsOnAcrossNewLandToTheFirstOpenSea()
    {
        SeaState sea = NewSea();
        var (_, _, receiver, area) = River(sea, 1f);
        int exit = 15 * GX + 12;
        WallIn(sea, exit, 12, 16, 14, 16);
        bool[] open = SeaExit.OpenSea(sea);
        Assert.False(open[exit]);
        var walked = new List<int>();
        int built = SeaExit.Extend(sea, receiver, area, Heights(0f).Select((_, i) => sea.Sea[i] ? 0f : 0.3f).ToArray(), exit, walked);
        // The land is level, so the river crosses the narrowest strip: one cell of new land, then the open sea.
        Assert.True(open[built]);
        Assert.Single(walked);
        Assert.Equal(walked.Concat(new[] { built }).ToList(), Chain(receiver, exit));
    }

    [Fact]
    public void Exit_FollowsTheLowestGroundNotAStraightLine()
    {
        SeaState sea = NewSea();
        var (_, _, receiver, area) = River(sea, 1f);
        int exit = 15 * GX + 12;
        WallIn(sea, exit, 12, 16, 13, 17);
        // New land 0.3 high everywhere except a gully one row up (z = 14) at 0.05: the river takes it, not the straight line east along z = 15.
        var height = new float[GX * GZ];
        for (int i = 0; i < height.Length; i++)
            height[i] = sea.Sea[i] ? 0f : 0.3f;
        for (int x = 13; x <= 16; x++)
            height[14 * GX + x] = 0.05f;
        var walked = new List<int>();
        int built = SeaExit.Extend(sea, receiver, area, height, exit, walked);
        Assert.True(SeaExit.OpenSea(sea)[built]);
        Assert.Contains(14 * GX + 14, walked);
        Assert.All(walked, c => Assert.Equal(0.05f, height[c]));
        Assert.Equal(walked.Count, walked.Distinct().Count());
        Assert.Equal(walked.Concat(new[] { built }).ToList(), Chain(receiver, exit));
    }

    /// <summary>
    /// A cell of new land that already drains into the exit (a tributary of the pit) and lies on the lowest way out is crossed: every cell
    /// of the route gets the next cell of the route as its receiver, so its old receiver (the exit) is replaced and no loop closes.
    /// </summary>
    [Fact]
    public void Exit_CrossesGroundThatDrainsToIt_AndNeverClosesALoop()
    {
        SeaState sea = NewSea();
        var (_, _, receiver, area) = River(sea, 1f);
        int exit = 15 * GX + 12;
        WallIn(sea, exit, 12, 16, 14, 16);
        receiver[15 * GX + 13] = exit;
        area[15 * GX + 13] = 9f;
        var height = new float[GX * GZ];
        for (int i = 0; i < height.Length; i++)
            height[i] = sea.Sea[i] ? 0f : 0.3f;
        for (int x = 13; x <= 16; x++)
            height[15 * GX + x] = 0.0f; // the lowest ground is the tributary's line straight east
        var walked = new List<int>();
        int built = SeaExit.Extend(sea, receiver, area, height, exit, walked);
        Assert.Contains(15 * GX + 13, walked);
        Assert.Equal(17, built % GX);
        Assert.Equal(walked.Concat(new[] { built }).ToList(), Chain(receiver, exit));
        Assert.Equal(15 * GX + 14, receiver[15 * GX + 13]);
    }

    /// <summary>
    /// L15 round 2 (#305): the exit sits in a pit behind a barrier of new land. Straight ahead the ground is lowest next to the exit (a
    /// trough at 0.01) but the trough ends against a high ridge (2.0); off to the north a gap in the barrier is at 0.2 all the way to the
    /// sea. A walk that takes the lowest next cell goes down the trough and must then climb the ridge; the water fills the pit to its spill
    /// level and leaves over the gap. The route's highest point is the gap's 0.2 (the pit's spill level), and the filled surface never rises
    /// along it.
    /// </summary>
    [Fact]
    public void Exit_InAPitLeavesOverTheBarriersLowestGap_NotTheLowestNextCell()
    {
        SeaState sea = NewSea();
        var (_, _, receiver, area) = River(sea, 1f);
        int exit = 15 * GX + 12;
        WallIn(sea, exit, 12, 18, 8, 22);
        var height = new float[GX * GZ];
        for (int i = 0; i < height.Length; i++)
            height[i] = sea.Sea[i] ? 0f : (i % GX < 12 ? 3f : 0.6f);
        for (int x = 13; x <= 16; x++)
            height[15 * GX + x] = 0.01f;       // the trough straight ahead
        for (int z = 12; z <= 18; z++)
        {
            for (int x = 17; x <= 18; x++)
                height[z * GX + x] = 2f;       // the ridge it ends against
        }
        for (int z = 8; z <= 14; z++)
            height[z * GX + 12] = 0.2f;        // the gap north along the old shore, to the sea at z = 7
        var walked = new List<int>();
        int built = SeaExit.Extend(sea, receiver, area, height, exit, walked);
        bool[] open = SeaExit.OpenSea(sea);
        Assert.True(open[built]);
        Assert.Equal(7, built / GX);
        Assert.Equal(0.2f, walked.Max(c => height[c]));
        Assert.DoesNotContain(15 * GX + 16, walked);
        int[] next = SeaExit.SpillRoutes(height, open, GX, GZ, out float[] level);
        Assert.Equal(0.2f, level[exit]);
        List<int> chain = Chain(receiver, exit);
        Assert.Equal(walked.Concat(new[] { built }).ToList(), chain);
        float previous = level[exit];
        foreach (int c in chain)
        {
            Assert.True(level[c] <= previous, "the filled surface rises along the route");
            previous = level[c];
        }
        foreach (int c in walked)
            Assert.True(area[c] >= area[exit]);
    }

    /// <summary>
    /// The spill routes are the closed-basin fill: each cell's level equals the depression fill from the same outlets (no gradient), the
    /// next cell's level is never higher, and following the next cells always ends at an outlet.
    /// </summary>
    [Fact]
    public void SpillRoutes_AreTheDepressionFill_AndNeverRiseOrLoop()
    {
        var rng = new Random(2305);
        for (int trial = 0; trial < 50; trial++)
        {
            int n = GX * GZ;
            var height = new float[n];
            var outlet = new bool[n];
            for (int i = 0; i < n; i++)
            {
                height[i] = (float)rng.NextDouble();
                outlet[i] = i % GX >= GX - 2 || rng.NextDouble() < 0.01;
            }
            int[] next = SeaExit.SpillRoutes(height, outlet, GX, GZ, out float[] level);
            var filled = (float[])height.Clone();
            GridMath.FillDepressions(filled, GX, GZ, i => outlet[i], 0f, includeEdges: false);
            for (int i = 0; i < n; i++)
            {
                Assert.Equal(filled[i], level[i]);
                Assert.True(level[i] >= height[i]);
                int c = i, steps = 0;
                while (!outlet[c])
                {
                    Assert.True(level[next[c]] <= level[c]);
                    c = next[c];
                    Assert.True(++steps <= n, $"trial {trial}: the route from cell {i} loops");
                }
            }
        }
    }

    /// <summary>
    /// L15 round 2 review (#305): the open sea is joined side by side (OpenSea, as ReleaseEnclosed uses), so an exit that touches it only at a
    /// corner is walled in like any other. Water moves to all eight neighbours, so the way out is the one diagonal step: the exit as built
    /// moves into that open sea cell, no land is crossed, the exit's receiver is that cell, and no other receiver or area changes. (Round 2
    /// first left such an exit alone, so on d1 the river ended in a pool cut off from the sea by a pinch of new land.)
    /// </summary>
    [Fact]
    public void Exit_TouchingTheOpenSeaOnlyAtACorner_StepsIntoIt()
    {
        SeaState sea = NewSea();
        var (_, _, receiver, area) = River(sea, 1f);
        int exit = 15 * GX + 12;
        int corner = 16 * GX + 13;
        foreach (int c in new[] { 14 * GX + 12, 16 * GX + 12, 15 * GX + 13, 14 * GX + 13 })
            Assert.True(sea.Promote(c, keep: exit));
        bool[] open = SeaExit.OpenSea(sea);
        Assert.False(open[exit]);
        Assert.True(open[corner]);
        int[] receiverBefore = (int[])receiver.Clone();
        float[] areaBefore = (float[])area.Clone();
        var walked = new List<int>();
        Assert.Equal(corner, SeaExit.Extend(sea, receiver, area, Heights(0.3f), exit, walked));
        Assert.Empty(walked);
        Assert.Equal(corner, receiver[exit]);
        Assert.Equal(-1, receiver[corner]);
        for (int i = 0; i < receiver.Length; i++)
        {
            if (i != exit && i != corner)
                Assert.Equal(receiverBefore[i], receiver[i]);
        }
        Assert.Equal(areaBefore, area);
    }

    /// <summary>
    /// Invariant 7 (every world river leaves at its world-map exit): an exit on land (the river's way out never met the sea, so the exit is
    /// the region's edge cell) is not a walled-in sea cell, even when the sea fill made land elsewhere and open sea lies near. Nothing changes.
    /// </summary>
    [Fact]
    public void Exit_OnLand_KeepsItsWorldMapExit_EvenWithNewLandAndOpenSeaNear()
    {
        SeaState sea = NewSea();
        var (_, _, receiver, area) = River(sea, 1f);
        int exit = 15 * GX + 11; // land, beside the sea
        Assert.False(sea.Sea[exit]);
        Assert.True(sea.Promote(20 * GX + 20));
        int[] receiverBefore = (int[])receiver.Clone();
        float[] areaBefore = (float[])area.Clone();
        var walked = new List<int>();
        Assert.Equal(exit, SeaExit.Extend(sea, receiver, area, Heights(0.3f), exit, walked));
        Assert.Empty(walked);
        Assert.Equal(receiverBefore, receiver);
        Assert.Equal(areaBefore, area);
    }

    /// <summary>
    /// L15 (#305): the delta lobe the sea fill builds round a river's mouth closes the exit into a pit: the exit is sea at 0, the new land
    /// round it stands higher, and the land's receivers lead into the exit (the only outlet near). Every cell ahead then drains to the exit.
    /// The old walk refused those cells as a "loop" and never left the pit, so the river ended in a pool behind its own delta (c1, c2, c3, c4,
    /// d1, d2, g2, f5: all have the exit walled in with every cell of the cone draining into it). Walking over them closes no loop: each cell
    /// taken gets the next cell of the walk as its receiver, so the chain from the exit is the walk itself.
    /// </summary>
    [Fact]
    public void Exit_InAPitWalledInByNewLand_RunsOnAcrossTheLandThatDrainsToIt()
    {
        SeaState sea = NewSea();
        var (_, _, receiver, area) = River(sea, 1f);
        int exit = 15 * GX + 12;
        for (int z = 13; z <= 17; z++)
        {
            for (int x = 12; x <= 16; x++)
            {
                if (z * GX + x != exit)
                    Assert.True(sea.Promote(z * GX + x, keep: exit));
            }
        }
        bool[] open = SeaExit.OpenSea(sea);
        Assert.False(open[exit]); // enclosed: the river ends in a pool
        // The ring round the exit drains into it; the land farther out has no receiver of its own. Heights: the lobe is lowest at its front.
        var height = new float[GX * GZ];
        for (int i = 0; i < height.Length; i++)
            height[i] = sea.Sea[i] ? 0f : 0.4f - 0.02f * Math.Max(0, i % GX - 13);
        for (int z = 14; z <= 16; z++)
        {
            receiver[z * GX + 13] = exit;
            area[z * GX + 13] = 1f;
        }
        var walked = new List<int>();
        int built = SeaExit.Extend(sea, receiver, area, height, exit, walked);
        Assert.NotEqual(exit, built);
        Assert.True(open[built]);                   // the new exit is open sea
        Assert.True(walked.Count >= 1);
        Assert.Equal(walked.Count, walked.Distinct().Count());
        // The chain from the exit is the walk, ends at the new exit, and loops nowhere; the drainage area it carries is the exit's.
        int c = exit, steps = 0;
        var chain = new List<int>();
        while (receiver[c] >= 0 && steps++ < 100)
        {
            c = receiver[c];
            chain.Add(c);
        }
        Assert.True(steps < 100, "the chain from the exit loops");
        Assert.Equal(built, c);
        Assert.Equal(walked.Concat(new[] { built }).ToList(), chain);
        foreach (int cell in walked)
            Assert.True(area[cell] >= area[exit]);
    }

    /// <summary>
    /// Whatever the ground and the drainage, the walk leaves every receiver chain on the grid ending (no loop anywhere), whether or not
    /// it finds a way: it only gives cells a new receiver along a chain that ends in open sea. Random heights, random receivers that always
    /// run to a lower rank (so the start is a forest), exits walled in by a lobe of new land.
    /// </summary>
    [Fact]
    public void Exit_LeavesNoLoopWhateverTheGroundAndDrainage()
    {
        var rng = new Random(305);
        int extended = 0;
        for (int trial = 0; trial < 200; trial++)
        {
            SeaState sea = NewSea();
            int exit = 15 * GX + 12;
            int reach = 1 + rng.Next(4);
            for (int z = 15 - reach; z <= 15 + reach; z++)
            {
                for (int x = 12; x <= 12 + reach; x++)
                {
                    if (z * GX + x != exit)
                        sea.Promote(z * GX + x, keep: exit);
                }
            }
            int n = GX * GZ;
            var rank = new float[n];
            var height = new float[n];
            for (int i = 0; i < n; i++)
            {
                rank[i] = (float)rng.NextDouble();
                height[i] = sea.Sea[i] ? 0f : (float)rng.NextDouble();
            }
            rank[exit] = -1f; // the exit is the lowest: the land round it drains into it
            var receiver = new int[n];
            var area = new float[n];
            for (int i = 0; i < n; i++)
            {
                area[i] = 1f;
                receiver[i] = -1;
                int x = i % GX, z = i / GX;
                int best = -1;
                for (int dz = -1; dz <= 1; dz++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, nz = z + dz;
                        if ((dx == 0 && dz == 0) || nx < 0 || nz < 0 || nx >= GX || nz >= GZ)
                            continue;
                        int j = nz * GX + nx;
                        if (rank[j] < rank[i] && (best < 0 || rank[j] < rank[best]))
                            best = j;
                    }
                }
                if (sea.Sea[i] && i != exit)
                    best = -1; // sea cells are outlets
                receiver[i] = best;
            }
            receiver[exit] = -1;
            area[15 * GX + 11] = 50f;
            if (receiver[15 * GX + 11] != exit)
                receiver[15 * GX + 11] = exit; // the river's donor, as in River()
            int built = SeaExit.Extend(sea, receiver, area, height, exit, new List<int>());
            if (built != exit)
                extended++;
            for (int i = 0; i < n; i++)
            {
                int c = i, steps = 0;
                while (receiver[c] >= 0 && steps++ <= n)
                    c = receiver[c];
                Assert.True(steps <= n, $"trial {trial}: the chain from cell {i} loops");
            }
        }
        Assert.True(extended > 0, "the trials never extended an exit");
    }

    /// <summary>
    /// A real dead end: no open sea anywhere ahead (all the sea but the exit's pit and one cell became land). The walk finds no way on, so it
    /// changes nothing: the exit, the receivers and the drainage areas stay as they were (kept from the old test of the blocked case).
    /// </summary>
    [Fact]
    public void Exit_WithNoOpenSeaAnywhere_ChangesNothing()
    {
        var depths = new float[GX * GZ];
        int exit = 15 * GX + 12;
        depths[exit] = 1f;
        depths[15 * GX + 13] = 1f;
        var sea = new SeaState(GX, GZ, depths);
        Assert.True(sea.Promote(15 * GX + 13, keep: exit));
        var (_, _, receiver, area) = River(sea, 1f);
        int[] receiverBefore = (int[])receiver.Clone();
        float[] areaBefore = (float[])area.Clone();
        var walked = new List<int>();
        int built = SeaExit.Extend(sea, receiver, area, new float[GX * GZ].Select(_ => 0.3f).ToArray(), exit, walked);
        Assert.Equal(exit, built);
        Assert.Empty(walked);
        Assert.Equal(receiverBefore, receiver);
        Assert.Equal(areaBefore, area);
    }

    [Fact]
    public void Exit_StaysWhereItIsWhenTheSeaIsOpen()
    {
        SeaState sea = NewSea();
        var (_, _, receiver, area) = River(sea, 1f);
        int exit = 15 * GX + 12;
        Assert.True(sea.Promote(14 * GX + 14, keep: exit));
        Assert.Equal(exit, SeaExit.Extend(sea, receiver, area, new float[GX * GZ], exit, new List<int>()));
    }

    // Layer 24 (#274): the sea fill lays the river's real load, converted with the model's own metres per height unit; no hand-set amount
    // per pass and no weight by the mouth's width.

    /// <summary>One pass of the river at (12, 15) delivering <paramref name="load"/> into a sea <paramref name="depth"/> deep, no waves; the beds' total rise (metres).</summary>
    private static (SeaPassResult r, double rise) Lay(float depth, float load, float metresPerHeight = 1f, double wave = 0.0)
    {
        SeaState sea = NewSea(depth);
        float[] before = (float[])sea.Bed.Clone();
        var (delivered, outlet, receiver, area) = River(sea, load);
        SeaPassResult r = SeaFillPass.Run(sea, delivered, outlet, receiver, area, Heights(5f), metresPerHeight, Settings(wave), new float[GX * GZ]);
        double rise = 0.0;
        for (int i = 0; i < sea.Bed.Length; i++)
            rise += sea.Bed[i] - before[i];
        return (r, rise);
    }

    [Fact]
    public void Run_LoadsInTheRatioOneToAThousandLaySeaFloorInThatRatio_UntilRoomRunsOut()
    {
        // A deep sea: neither load fills a cell, so the floor laid is in the ratio of the loads.
        var small = Lay(5f, 0.02f);
        var large = Lay(5f, 20f);
        Assert.True(small.rise > 0.0);
        // Beds are floats 5 m below sea level, so the small rise carries rounding of about 1e-4 of itself.
        Assert.InRange(large.rise / small.rise, 999.0, 1001.0);
        Assert.InRange(large.r.Retained / small.r.Retained, 999.0, 1001.0);
        Assert.Equal(0.0, large.r.NoRoom, 6);
        // A shallow sea: the large load runs out of room on the map (the delta front reaches the map's edge and carries the rest on to
        // the next tile), and the floor laid falls below the ratio.
        var smallShallow = Lay(0.5f, 2f);
        var largeShallow = Lay(0.5f, 2000f);
        Assert.True(largeShallow.r.PastMapEdge > 0.0, "the large load fills its room on the map");
        Assert.True(largeShallow.rise / smallShallow.rise < 1000.0, $"ratio {largeShallow.rise / smallShallow.rise}");
        Assert.True(largeShallow.r.PromotedCells > smallShallow.r.PromotedCells);
    }

    [Fact]
    public void Run_TheMouthsWidthDoesNotWeightTheLoad()
    {
        // The same load through a mouth three times as wide lays the same metres: only the load sets the amount.
        double Metres(float referenceWidth)
        {
            SeaState sea = NewSea(5f);
            var (delivered, outlet, receiver, area) = River(sea, 10f);
            var s = Settings();
            s.ReferenceWidthModelCells = referenceWidth;
            return SeaFillPass.Run(sea, delivered, outlet, receiver, area, Heights(5f), 1f, s, new float[GX * GZ]).Metres;
        }
        Assert.Equal(10.0, Metres(1f), 6);
        Assert.Equal(10.0, Metres(3f), 6);
    }

    [Fact]
    public void Run_TheLedgerClosesWithTheRealLoad()
    {
        // 7 model units at 3 m per unit: 21 m of sea floor delivered; what the beds gained is the retained part, in metres.
        var (r, rise) = Lay(0.5f, 7f, metresPerHeight: 3f, wave: 0.3);
        Assert.Equal(21.0, r.Metres, 5);
        Assert.Equal(7.0, r.Delivered, 9);
        Assert.Equal(r.Delivered, r.Retained + r.RemovedByWaves + r.Washload + r.NoRoom + r.PastMapEdge, 6);
        Assert.Equal(r.Retained * 3.0, rise, 3);
        // The waves' share is laid round the mouth (owner 2026-12-17), not removed.
        Assert.True(r.WaveSpread > 0.0);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void Run_WithNoValidUnitEverythingIsNoRoomAndNothingIsLost(float metresPerHeight)
    {
        SeaState sea = NewSea(0.5f);
        var (delivered, outlet, receiver, area) = River(sea, 40f);
        float[] before = (float[])sea.Bed.Clone();
        SeaPassResult r = SeaFillPass.Run(sea, delivered, outlet, receiver, area, Heights(5f), metresPerHeight, Settings(0.3), new float[GX * GZ]);
        Assert.Equal(40.0, r.NoRoom, 9);
        Assert.Equal(40.0, r.Delivered, 9);
        Assert.Equal(0.0, r.Retained);
        Assert.Equal(0.0, r.RemovedByWaves);
        Assert.Equal(0.0, r.Washload);
        Assert.Equal(before, sea.Bed);
        Assert.Equal(0, r.PromotedCells);
    }

    [Fact]
    public void Run_TheJetStopsShortOfTheMapEdgeAndTheReachCap()
    {
        SeaState sea = NewSea(0.5f);
        var (delivered, outlet, receiver, area) = River(sea, 3000f);
        var s = Settings(0.0);
        // The map window ends 14 cells east of the mouth; with an 8 cell margin the lobe can reach 6 cells.
        s.WindowMinX = 0; s.WindowMinZ = 0; s.WindowMaxX = 12 + 14; s.WindowMaxZ = GZ; s.WindowMargin = 8f;
        s.MaxReach = 40f;
        var landHeight = new float[GX * GZ];
        SeaPassResult r = SeaFillPass.Run(sea, delivered, outlet, receiver, area, Heights(5f), 1f, s, landHeight);
        Assert.True(r.PromotedCells > 0);
        foreach (int c in r.Cells)
            Assert.True(c % GX <= 12 + 6, $"cell at x={c % GX} promoted beyond the reach");
        // What the jet cannot place within its reach is carried over the delta's top to its front (progradation, owner decision
        // 2026-12-17): the front builds the sea floor out to the map's edge, never past it, and the rest leaves for the next tile.
        for (int i = 0; i < sea.Bed.Length; i++)
        {
            if (sea.Laid[i] > 0f)
                Assert.True(i % GX <= 12 + 14, $"sea floor laid at x={i % GX}, past the map's edge");
        }
        Assert.True(r.Prograded > 0.0, "the front did not advance");
        Assert.True(r.PastMapEdge > 0.0, "a load this large reaches the map's edge");
        Assert.Equal(r.Delivered, r.Retained + r.RemovedByWaves + r.Washload + r.NoRoom + r.PastMapEdge, 6);
    }

    [Fact]
    public void Run_PromotedCellsStayLandOverRepeatedPasses()
    {
        SeaState sea = NewSea(0.3f);
        var landHeight = new float[GX * GZ];
        var promoted = new HashSet<int>();
        int enclosed = 0;
        for (int pass = 0; pass < 6; pass++)
        {
            var (delivered, outlet, receiver, area) = River(sea, 200f);
            SeaPassResult r = SeaFillPass.Run(sea, delivered, outlet, receiver, area, Heights(5f), 1f, Settings(), landHeight);
            enclosed += r.EnclosedCells;
            foreach (int c in r.Cells)
                Assert.True(promoted.Add(c), "a cell was promoted twice");
            foreach (int c in promoted)
                Assert.False(sea.Sea[c], "a promoted cell went back to sea");
        }
        // Every land cell is one a pass promoted or one the new land cut off from the open sea (an island's lagoon), each counted once.
        Assert.Equal(promoted.Count + enclosed, sea.Promoted);
    }

    // The mouth's depth of the test river (reference width 3 model cells, 2 map cells per model cell), as SeaFillPass computes it.
    private static float TestMouthDepth() =>
        Math.Max(SeaFillPass.MinMouthDepth, SeaFillPass.MouthDepthPerRootWidth * (float)Math.Sqrt(3f * 2f));

    [Fact]
    public void Run_UnderWaterTheFloorStopsWhereAMouthBarStalls()
    {
        // The mouth-bar law (Edmonds and Slingerland 2007): the floor rises only until the water over it is 0.4 of the mouth's depth.
        // A load too small to fill the jet's reach to that depth makes shallows and no land.
        float platform = -(float)Principles.MouthAndShore.BarStagnationDepth(TestMouthDepth());
        SeaState sea = NewSea(5f);
        float[] before = (float[])sea.Bed.Clone();
        var (delivered, outlet, receiver, area) = River(sea, 20f);
        SeaPassResult r = SeaFillPass.Run(sea, delivered, outlet, receiver, area, Heights(5f), 1f, Settings(), new float[GX * GZ]);
        Assert.True(r.Retained > 0.0);
        Assert.Equal(0, r.PromotedCells);
        for (int i = 0; i < sea.Bed.Length; i++)
        {
            if (sea.Bed[i] > before[i])
                Assert.True(sea.Bed[i] <= platform + 1e-4f, $"bed {sea.Bed[i]} rose above the stalled bar's depth {platform}");
        }
    }

    [Fact]
    public void RealLoadMetres_IsTheRiversCapacityOverItsMeanSlopeToTheSea()
    {
        // A straight river along row 15 from x = 0 to the sea at x = 12, falling 1 model unit per cell; 2 m per unit, 2 m per cell:
        // mean slope 1 m/m. Its load is the graded load k q S x grade the map step gives the same river.
        int n = GX * GZ;
        var receiver = new int[n];
        var outlet = new bool[n];
        var height = new float[n];
        for (int i = 0; i < n; i++)
        {
            receiver[i] = -1;
            outlet[i] = i % GX >= 12;
        }
        for (int x = 0; x < 12; x++)
        {
            receiver[15 * GX + x] = 15 * GX + x + 1;
            height[15 * GX + x] = 12 - x;
        }
        var s = Settings();
        s.MetresPerBudgetUnit = 0.5;
        s.CapacityPerPower = 1.0;
        s.EntryGrade = 1.0;
        s.RiverSources = new[] { 15 * GX };
        s.SourceDischarge = new[] { 6.0 };
        Assert.Equal(3.0, SeaFillPass.RealLoadMetres(s, receiver, height, 2f, outlet, GX), 9);
        // Two rivers: each brings its own load.
        s.RiverSources = new[] { 15 * GX, 15 * GX + 6 };
        s.SourceDischarge = new[] { 6.0, 2.0 };
        Assert.Equal(4.0, SeaFillPass.RealLoadMetres(s, receiver, height, 2f, outlet, GX), 9);
        // A steep hill above where the water comes in adds nothing: the river carries its load from its springs down.
        height[15 * GX] = 1000f;
        s.RiverSources = new[] { 15 * GX + 6 };
        s.SourceDischarge = new[] { 2.0 };
        Assert.Equal(1.0, SeaFillPass.RealLoadMetres(s, receiver, height, 2f, outlet, GX), 9);
        // No world river: nothing reaches the sea in real units.
        s.RiverSources = new int[0];
        Assert.Equal(0.0, SeaFillPass.RealLoadMetres(s, receiver, height, 2f, outlet, GX));
    }

    [Fact]
    public void FrontAdvance_IsTheVolumeOverTheFrontsWidthAndTheWaterItFills()
    {
        // dx = V / (W (h_ahead - h_top)): 12 m^3 over a 3 m front filling from 3 m deep to 1 m deep advances 2 m.
        Assert.Equal(2.0, Principles.MouthAndShore.FrontAdvance(12.0, 3.0, 3.0, 1.0), 12);
        // Twice the depth ahead to fill: a slower front.
        Assert.True(Principles.MouthAndShore.FrontAdvance(12.0, 3.0, 5.0, 1.0) < 2.0);
        // Nothing to fill (water ahead no deeper than over the top) or nothing carried: no advance.
        Assert.Equal(0.0, Principles.MouthAndShore.FrontAdvance(12.0, 3.0, 1.0, 1.0));
        Assert.Equal(0.0, Principles.MouthAndShore.FrontAdvance(0.0, 3.0, 3.0, 1.0));
    }

    [Fact]
    public void Run_OnceTheTopIsFullTheFrontBuildsOutBeyondTheJetsReach()
    {
        // The jet's reach is capped at 6 cells; a load that fills it to the stalled-bar depth goes on over the top and builds the front
        // out into the deeper water beyond, to the stall depth and no higher, without making land there; and the band next to the
        // mouth fills before the one beyond it.
        float platform = -(float)Principles.MouthAndShore.BarStagnationDepth(TestMouthDepth());
        SeaState sea = NewSea(2f);
        float[] before = (float[])sea.Bed.Clone();
        var (delivered, outlet, receiver, area) = River(sea, 2000f);
        var s = Settings();
        s.MaxReach = 6f;
        var landHeight = new float[GX * GZ];
        SeaPassResult r = SeaFillPass.Run(sea, delivered, outlet, receiver, area, Heights(5f), 1f, s, landHeight);
        Assert.True(r.Prograded > 0.0, "the front did not advance");
        int beyond = 0;
        for (int i = 0; i < sea.Bed.Length; i++)
        {
            // Under water (the stalled bar's island inside the reach stands above it, by design).
            if (sea.Sea[i] && sea.Bed[i] > before[i])
                Assert.True(sea.Bed[i] <= platform + 1e-4f, $"bed {sea.Bed[i]} rose above the stalled bar's depth {platform}");
            if (i % GX > 12 + 6 && sea.Laid[i] > 0f)
            {
                beyond++;
                Assert.True(sea.Sea[i], "the front made land beyond the reach");
            }
        }
        Assert.True(beyond > 0, "nothing laid beyond the jet's reach");
        // Along the axis (row 15), beyond the reach, the floor is never higher farther out: the front advances a band at a time.
        for (int x = 12 + 7; x < GX - 1; x++)
            Assert.True(sea.Bed[15 * GX + x] >= sea.Bed[15 * GX + x + 1] - 1e-4f, $"the floor at x={x + 1} is above the floor at x={x}");
        Assert.Equal(r.Delivered, r.Retained + r.RemovedByWaves + r.Washload + r.NoRoom + r.PastMapEdge, 6);
    }

    [Fact]
    public void Run_OnceTheFanIsShallowTheStalledBarBecomesAnIsland()
    {
        // Enough load to bring the whole reach to the stalled-bar depth: the rest builds the bar up out of the water, and only the bar.
        float platform = -(float)Principles.MouthAndShore.BarStagnationDepth(TestMouthDepth());
        SeaState sea = NewSea(0.5f + -platform);
        var (delivered, outlet, receiver, area) = River(sea, 4000f);
        var landHeight = new float[GX * GZ];
        SeaPassResult r = SeaFillPass.Run(sea, delivered, outlet, receiver, area, Heights(5f), 1f, Settings(), landHeight);
        Assert.True(r.PromotedCells > 0, "no island");
        int shallows = 0;
        for (int i = 0; i < sea.Bed.Length; i++)
        {
            if (sea.Sea[i] && sea.Laid[i] > 0f && sea.Bed[i] <= platform + 1e-4f)
                shallows++;
        }
        Assert.True(shallows > r.PromotedCells, $"the shallow fan ({shallows} cells) should be wider than the island ({r.PromotedCells} cells)");
        Assert.Equal(r.Delivered, r.Retained + r.RemovedByWaves + r.Washload + r.NoRoom + r.PastMapEdge, 6);
    }

    [Fact]
    public void Run_RecordsWhatItLaidAndItsGrain()
    {
        SeaState sea = NewSea(3f);
        float[] before = (float[])sea.Bed.Clone();
        var (delivered, outlet, receiver, area) = River(sea, 50f);
        SeaPassResult r = SeaFillPass.Run(sea, delivered, outlet, receiver, area, Heights(5f), 1f, Settings(), new float[GX * GZ]);
        var table = new SedimentSettings().grains;
        float finest = float.MaxValue, coarsest = float.MinValue;
        foreach (var g in table)
        {
            finest = Math.Min(finest, g.index);
            coarsest = Math.Max(coarsest, g.index);
        }
        double laid = 0.0;
        for (int i = 0; i < sea.Bed.Length; i++)
        {
            Assert.Equal(sea.Bed[i] - before[i], sea.Laid[i], 4);
            laid += sea.Laid[i];
            if (sea.Laid[i] > 0f)
                Assert.InRange(sea.LaidGrain[i] / sea.Laid[i], finest - 1e-4f, coarsest + 1e-4f);
        }
        Assert.Equal(r.Retained, laid, 3);
    }

    [Fact]
    public void Run_WavesStrongerThanTheRiverSpreadItsLoadRoundTheMouth()
    {
        // Waves far stronger than the river take almost all of the jet's load (Q_r = Q_s (1 - exp(-Q_s / Q_w))), but they carry it
        // along the shore and lay it round the mouth instead of removing it (owner 2026-12-17): nearly everything that settles is
        // laid by the waves, on both sides of the mouth alike, under water, and no land is made.
        SeaState sea = NewSea(0.5f);
        float[] before = (float[])sea.Bed.Clone();
        var (delivered, outlet, receiver, area) = River(sea, 0.01f);
        var landHeight = new float[GX * GZ];
        SeaPassResult r = SeaFillPass.Run(sea, delivered, outlet, receiver, area, Heights(5f), 1f, Settings(50.0), landHeight);
        Assert.True(r.WaveSpread > 0.95 * r.Retained, $"waves laid {r.WaveSpread} of {r.Retained}");
        Assert.Equal(0.0, r.RemovedByWaves, 9);
        Assert.Equal(0, r.PromotedCells);
        Assert.Equal(r.Delivered, r.Retained + r.RemovedByWaves + r.Washload + r.NoRoom + r.PastMapEdge, 9);
        // Mirror symmetry about the river's axis (row 15).
        for (int z = 1; z < 15; z++)
        {
            for (int x = 12; x < GX; x++)
                Assert.Equal(sea.Bed[(15 - z) * GX + x] - before[(15 - z) * GX + x], sea.Bed[(15 + z) * GX + x] - before[(15 + z) * GX + x], 5);
        }
    }

    [Fact]
    public void Run_NothingDeliveredChangesNothing()
    {
        SeaState sea = NewSea();
        var (delivered, outlet, receiver, area) = River(sea, 0f);
        float[] before = (float[])sea.Bed.Clone();
        SeaPassResult r = SeaFillPass.Run(sea, delivered, outlet, receiver, area, Heights(5f), 1f, Settings(), new float[GX * GZ]);
        Assert.Equal(before, sea.Bed);
        Assert.Equal(0.0, r.Delivered);
    }

    [Fact]
    public void Run_IsDeterministic()
    {
        float[] Once()
        {
            SeaState sea = NewSea(0.4f);
            var (delivered, outlet, receiver, area) = River(sea, 200f);
            SeaFillPass.Run(sea, delivered, outlet, receiver, area, Heights(5f), 1f, Settings(0.1), new float[GX * GZ]);
            return sea.Bed;
        }
        Assert.Equal(Once(), Once());
    }

    [Fact]
    public void Ledger_ClosesWhenEverythingIsAccountedFor()
    {
        var l = new ErosionLedger { Eroded = 10, Yield = 5, Kept = 6, Lake = 1, RetainedAtSea = 3, RemovedByWaves = 2, NoRoom = 0.5, LandEdgeOutlet = 1.5, Lost = 1 };
        Assert.True(Math.Abs(1.0 - l.Closure) < 1e-5);
        l.Lost += 0.01;
        Assert.True(Math.Abs(1.0 - l.Closure) > 1e-5);
    }

    [Fact]
    public void Ledger_DroppedIsASinkAndTheErodedTermsCloseOnTheirOwn()
    {
        // The world river's yield is a million times the eroded ground, as in the real logs.
        var l = new ErosionLedger { Eroded = 1e6, Yield = 1e12, Kept = 4e5, Lake = 1e5, RetainedAtSea = 3e5, RemovedByWaves = 1e12 - 1e5, NoRoom = 5e4, LandEdgeOutlet = 3e5, Lost = 2e5, Dropped = 1e5 };
        // sinks = 4e5 + 1e5 + 3e5 + (1e12 - 1e5) + 5e4 + 3e5 + 2e5 + 1e5 = 1e12 + 1.35e6 - 1e5... computed here so the test reads the ledger, not a magic number
        double sinks = l.Kept + l.Lake + l.RetainedAtSea + l.RemovedByWaves + l.NoRoom + l.LandEdgeOutlet + l.Lost + l.Dropped;
        l.Eroded = sinks - l.Yield;
        Assert.True(Math.Abs(1.0 - l.Closure) < 1e-12);
        Assert.True(Math.Abs(1.0 - l.ErodedClosure) < 1e-9, $"eroded closure {l.ErodedClosure}");
        // Dropped counts: forget it and the eroded closure shows it.
        double dropped = l.Dropped;
        l.Dropped = 0.0;
        Assert.True(Math.Abs(1.0 - l.ErodedClosure) > 0.05, $"eroded closure {l.ErodedClosure}");
        l.Dropped = dropped;
        // An error of 1% of the eroded ground is invisible to the whole closure and plain to the eroded one.
        l.Lost += 0.01 * l.Eroded;
        Assert.True(Math.Abs(1.0 - l.Closure) < 1e-5);
        Assert.True(Math.Abs(1.0 - l.ErodedClosure) > 0.009);
    }

    [Fact]
    public void Ledger_OfASeaFillPassClosesToTheDelivery()
    {
        SeaState sea = NewSea(0.5f);
        var (delivered, outlet, receiver, area) = River(sea, 7f);
        var landHeight = new float[GX * GZ];
        SeaPassResult r = SeaFillPass.Run(sea, delivered, outlet, receiver, area, Heights(5f), 3f, Settings(0.3), landHeight);
        var l = new ErosionLedger { Eroded = 7, RetainedAtSea = r.Retained, RemovedByWaves = r.RemovedByWaves, WashloadAtSea = r.Washload, NoRoom = r.NoRoom };
        Assert.True(Math.Abs(1.0 - l.Closure) < 1e-5, $"closure {l.Closure}");
    }

    // Layer 21 (#274): the sea fill's drop distance is the settling law (P27), per grain, with the jet slowing as it spreads.

    /// <summary>Mean distance from the mouth (cells along x) of the floor the pass raised, weighted by the rise; and the total rise.</summary>
    private static (double mean, double total) RiseCentre(SeaState sea, float[] before)
    {
        double sum = 0.0, along = 0.0;
        for (int i = 0; i < sea.Bed.Length; i++)
        {
            double d = sea.Bed[i] - before[i];
            if (d <= 0.0)
                continue;
            sum += d;
            along += d * (i % GX - 12);
        }
        return (sum > 0.0 ? along / sum : 0.0, sum);
    }

    /// <summary>One pass of a river whose load has grain index <paramref name="grain"/> into a deep sea (no cell fills up), land 'land' metres high behind the mouth.</summary>
    private static (SeaPassResult r, double mean, double total) Settle(float land, float grain)
    {
        SeaState sea = NewSea(5f);
        float[] before = (float[])sea.Bed.Clone();
        var (delivered, outlet, receiver, area) = River(sea, 20f);
        var g = new float[GX * GZ];
        g[15 * GX + 12] = grain;
        SeaPassResult r = SeaFillPass.Run(sea, delivered, outlet, receiver, area, Heights(land), 1f, Settings(0.0), new float[GX * GZ], g);
        Assert.Equal(r.Delivered, r.Retained + r.RemovedByWaves + r.Washload + r.NoRoom, 6);
        var (mean, total) = RiseCentre(sea, before);
        return (r, mean, total);
    }

    [Fact]
    public void Run_ASlowerJetSettlesTheSameLoadCloserToTheMouth()
    {
        // Same river, same sand, same sea: only the drop behind the mouth differs, so the river arrives slower over the gentle coast.
        float sand = new SedimentSettings().grains[1].index;
        var fast = Settle(0.5f, sand);
        var slow = Settle(0.002f, sand);
        Assert.True(slow.r.MainSpeed < fast.r.MainSpeed, $"speed slow {slow.r.MainSpeed} fast {fast.r.MainSpeed}");
        Assert.True(slow.mean < fast.mean, $"mean settling distance slow {slow.mean} fast {fast.mean} cells");
        Assert.True(slow.r.MainSettleDistance < fast.r.MainSettleDistance);
        // The same load: what settles within reach is laid; the slower jet keeps at least as much of it on the sea floor.
        Assert.True(slow.total >= fast.total - 1e-6, $"laid slow {slow.total} fast {fast.total}");
    }

    [Fact]
    public void Run_AFinerGrainSettlesFartherAndMoreOfItLeavesSuspended()
    {
        var p = new SedimentSettings();
        var gravel = Settle(0.1f, p.grains[0].index);
        var sand = Settle(0.1f, p.grains[1].index);
        var fines = Settle(0.1f, p.grains[2].index);
        Assert.True(gravel.mean < sand.mean, $"gravel {gravel.mean} sand {sand.mean}");
        Assert.True(sand.mean < fines.mean, $"sand {sand.mean} fines {fines.mean}");
        Assert.True(gravel.r.Washload <= sand.r.Washload + 1e-9);
        Assert.True(sand.r.Washload < fines.r.Washload, $"washload sand {sand.r.Washload} fines {fines.r.Washload}");
        // Mud falls so slowly that most of it is still suspended at the reach and leaves with the sea.
        Assert.True(fines.r.MainSettlingShare < 0.5, $"fines settling share {fines.r.MainSettlingShare}");
        Assert.True(gravel.r.MainSettlingShare > 0.99, $"gravel settling share {gravel.r.MainSettlingShare}");
    }

    [Fact]
    public void Run_TheMouthSpeedIsManningsFromTheDropBehindTheMouth_AtMostCritical()
    {
        var gentle = Settle(0.002f, 0.42f);
        float depth = (float)gentle.r.MainDepth;
        double expected = (float)Principles.FlowResistance.Speed(depth, 0.002f / 2f, 0.035f);
        Assert.Equal(expected, gentle.r.MainSpeed, 5);
        var steep = Settle(5f, 0.42f);
        Assert.True(steep.r.MainSpeed <= Principles.FlowResistance.CriticalSpeed(steep.r.MainDepth) + 1e-4, $"speed {steep.r.MainSpeed} above critical");
    }

    [Fact]
    public void YieldDivisor_CountsOnlyCellsThatAreNotOutlets()
    {
        var eroded = new float[] { 1f, 2f, 3f, 4f };
        var outlet = new[] { false, false, true, true };
        Assert.Equal(1.5, ErosionLedger.YieldDivisor(eroded, outlet, out int land), 6);
        Assert.Equal(2, land);
        outlet[2] = false; // a sea cell filled to land: one more land cell shares the same eroded total
        Assert.Equal(2.0, ErosionLedger.YieldDivisor(eroded, outlet, out land), 6);
        Assert.Equal(3, land);
    }

    [Fact]
    public void ErosionDeposit_YieldFollowsTheOutletsEachPass()
    {
        // Two land cells in a row draining to a base-level cell; a world river brings 10 cells of inflow into the first.
        float[] Run(bool[] outlet)
        {
            var h = new float[] { 3f, 2f, 0f };
            var eroded = new float[] { 0.5f, 0.9f, 0f };
            var load = new float[3];
            var inflow = new float[] { 10f, 0f, 0f };
            var receiver = new[] { 1, 2, -1 };
            var area = new float[] { 11f, 12f, 13f };
            var stack = new[] { 2, 1, 0 };
            var delivered = new float[3];
            ErosionDeposit.ApplyWithLedger(h, eroded, load, inflow, receiver, area, stack, 3, outlet, new bool[3], new float[3], new float[3],
                1f, delivered, out _, out _);
            return delivered;
        }
        float a = Run(new[] { false, false, true })[2];
        float b = Run(new[] { false, true, true })[2]; // the second cell is an outlet now: fewer land cells, so a bigger yield per cell
        Assert.NotEqual(a, b);
    }
}
