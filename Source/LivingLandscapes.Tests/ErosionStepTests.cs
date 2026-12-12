using System;
using System.Collections.Generic;
using System.Linq;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// L15 round 3 (#305): a river exit the sea fill walls in with new land is a pit, not open sea. The erosion model's own routing then
/// fills it to its spill level and sends the river over the lowest gap of its rim, and the same stream-power step that cuts every
/// channel (<see cref="ErosionStep.Incise"/>) incises that gap with the river's whole drainage area until the water leaves graded
/// to the sea. With the exit still treated as sea level (the old base level), the river ends in the pit and the gap is barely cut.
/// </summary>
public class ErosionStepTests
{
    private const int GX = 40, GZ = 31;
    private const float K = 0.001f, M = 0.5f, RiverInflow = 10000f;
    private static readonly int Exit = 15 * GX + 12;

    /// <summary>
    /// Land west of column 12 (height 3, the river entering at its west edge along row 15), sea east of it. The sea fill has made
    /// new land (height 0.6) over x 12..18, z 8..22 around the exit, leaving a lower gap (0.2) north along the old shore to the open
    /// sea at z 7. The exit itself stays sea at 0.
    /// </summary>
    private static (SeaState sea, float[] h, float[] inflow) PitBehindNewLand()
    {
        var depths = new float[GX * GZ];
        for (int z = 0; z < GZ; z++)
        {
            for (int x = 12; x < GX; x++)
                depths[z * GX + x] = 1f;
        }
        var sea = new SeaState(GX, GZ, depths);
        for (int z = 8; z <= 22; z++)
        {
            for (int x = 12; x <= 18; x++)
            {
                if (z * GX + x != Exit)
                    sea.Promote(z * GX + x, keep: Exit);
            }
        }
        var h = new float[GX * GZ];
        for (int i = 0; i < h.Length; i++)
            h[i] = sea.Sea[i] ? 0f : (i % GX < 12 ? 3f : 0.6f);
        for (int z = 8; z <= 14; z++)
            h[z * GX + 12] = 0.2f;
        var inflow = new float[GX * GZ];
        inflow[15 * GX] = RiverInflow;
        return (sea, h, inflow);
    }

    /// <summary>
    /// The erosion model's loop without uplift, deposit or creep: base levels (sea level on the sea; the exit only while it is not
    /// walled in, when <paramref name="exitFollowsOpenSea"/>), routing over the surface filled to the spill levels, a world river's
    /// fixed course (<paramref name="courseReceiver"/>, applied to non-outlet cells as the model does), the ordering with loops opened
    /// (<see cref="ErosionStep.BreakLoops"/>, unless <paramref name="openLoops"/> is false), drainage area, then the stream-power step.
    /// Returns the receivers of the last routing, the area, and how many routings had a loop before it was opened.
    /// </summary>
    private static (int[] receiver, float[] area, int routingsWithLoop) Run(SeaState sea, float[] h, float[] inflow, int iterations,
        bool exitFollowsOpenSea, int[] courseReceiver = null, bool openLoops = true)
    {
        int n = GX * GZ;
        var baseLevel = new float[n];
        var outlet = new bool[n];
        var filled = new float[n];
        var receiver = new int[n];
        var receiverDist = new float[n];
        var area = new float[n];
        var stack = new int[n];
        var donorCount = new int[n];
        var donorStart = new int[n + 1];
        var donors = new int[n];
        var rockK = Enumerable.Repeat(1f, n).ToArray();
        var eroded = new float[n];
        var deposited = new float[n];
        bool[] open = SeaExit.OpenSea(sea);
        int routingsWithLoop = 0;
        for (int it = 0; it < iterations; it++)
        {
            for (int i = 0; i < n; i++)
                baseLevel[i] = sea.Sea[i] ? 0f : float.NaN;
            if (exitFollowsOpenSea && SeaExit.WalledIn(sea, Exit, open))
                baseLevel[Exit] = float.NaN;
            for (int i = 0; i < n; i++)
            {
                outlet[i] = !float.IsNaN(baseLevel[i]);
                if (outlet[i])
                    h[i] = Math.Min(h[i], baseLevel[i]);
            }
            Array.Copy(h, filled, n);
            for (int i = 0; i < n; i++)
            {
                if (outlet[i])
                    filled[i] = Math.Max(filled[i], baseLevel[i]);
            }
            GridMath.FillDepressions(filled, GX, GZ, i => outlet[i], 1e-4f, includeEdges: false);
            ErosionStep.SteepestReceivers(filled, outlet, GX, GZ, receiver, receiverDist);
            if (courseReceiver != null)
            {
                for (int c = 0; c < n; c++)
                {
                    int next = courseReceiver[c];
                    if (next < 0 || outlet[c])
                        continue;
                    receiver[c] = next;
                    float dx = c % GX - next % GX, dz = c / GX - next / GX;
                    receiverDist[c] = (float)Math.Sqrt(dx * dx + dz * dz);
                }
            }
            // From base level upstream, then the drainage area from the top of each tree down.
            int count = ErosionStep.Order(receiver, donorCount, donorStart, donors, stack);
            if (count < n)
            {
                routingsWithLoop++;
                if (!openLoops)
                    return (receiver, area, routingsWithLoop);
                Assert.True(ErosionStep.BreakLoops(filled, receiver, receiverDist, stack, count, GX, GZ) > 0);
                count = ErosionStep.Order(receiver, donorCount, donorStart, donors, stack);
            }
            Assert.Equal(n, count); // every cell drains somewhere: no loop
            for (int i = 0; i < n; i++)
                area[i] = 1f + inflow[i];
            for (int k = count - 1; k >= 0; k--)
            {
                int c = stack[k];
                if (receiver[c] >= 0)
                    area[receiver[c]] += area[c];
            }
            ErosionStep.Incise(h, receiver, receiverDist, area, rockK, stack, count, K, M, eroded, deposited);
        }
        return (receiver, area, routingsWithLoop);
    }

    private static List<int> Chain(int[] receiver, int from)
    {
        var chain = new List<int>();
        int c = from;
        while (receiver[c] >= 0)
        {
            c = receiver[c];
            chain.Add(c);
            Assert.True(chain.Count <= receiver.Length, "the chain from the exit loops");
        }
        return chain;
    }

    [Fact]
    public void WalledInExit_IsAPitWhoseWaterLeavesOverTheLowestGap_AndTheGapIsIncised()
    {
        var (sea, h, inflow) = PitBehindNewLand();
        bool[] open = SeaExit.OpenSea(sea);
        Assert.True(SeaExit.WalledIn(sea, Exit, open));
        var (receiver, area, _) = Run(sea, h, inflow, 300, exitFollowsOpenSea: true);
        List<int> chain = Chain(receiver, Exit);
        int mouth = chain[chain.Count - 1];
        Assert.True(open[mouth], "the river from the walled-in exit does not reach the open sea");
        Assert.True(chain.Count >= 2, "the route should cross the new land");
        // Over the gap: every land cell of the route lies in the old shore column north of the exit, the 0.2 gap.
        foreach (int c in chain.Take(chain.Count - 1))
        {
            Assert.Equal(12, c % GX);
            Assert.InRange(c / GX, 8, 14);
            // It carries the whole river (every cell's drainage reaches the exit), so stream power acts with the river's area.
            Assert.True(area[c] >= area[Exit], "a route cell does not carry the river's drainage");
        }
        // Incised: the highest ground on the way out is a tenth of the gap's height or less, and never rises toward the sea.
        float crest = chain.Take(chain.Count - 1).Max(c => h[c]);
        Assert.True(crest <= 0.02f, $"the gap was not cut down: highest ground on the way out {crest}");
        float previous = float.MaxValue;
        foreach (int c in chain.Take(chain.Count - 1))
        {
            Assert.True(h[c] <= previous + 1e-6f, "the cut outlet rises toward the sea");
            previous = h[c];
        }
        // The rest of the new land keeps its height: the river does not cross it.
        Assert.True(h[15 * GX + 15] > 0.5f, $"new land off the route was cut down to {h[15 * GX + 15]}");
    }

    [Fact]
    public void ExitKeptAsSeaLevel_EndsTheRiverInThePit_AndLeavesTheGapUncut()
    {
        // The cause L15 round 3 removes: the walled-in exit stays an outlet at sea level, so the river ends there and the gap
        // drains only its own few cells.
        var (sea, h, inflow) = PitBehindNewLand();
        var (receiver, _, _) = Run(sea, h, inflow, 300, exitFollowsOpenSea: false);
        Assert.Equal(-1, receiver[Exit]);
        float crest = Enumerable.Range(8, 7).Max(z => h[z * GX + 12]);
        Assert.True(crest > 0.1f, $"the gap was cut without the river: {crest}");
    }

    /// <summary>
    /// The world river's fixed course along row 15 (incised to sea level, x 0..11) ends at the walled-in exit. The lowest gap of the
    /// new land does not touch the exit: it leaves the course at (10,15), runs north up column 10 (z 8..14) and east along row 7 to the
    /// open sea at (12,7), all at 0.2. So on the filled surface the exit's lowest neighbour is the course cell (11,15) that the course
    /// forces back into the exit: without opening that loop the river would circle there and never reach the gap.
    /// </summary>
    private static (SeaState sea, float[] h, float[] inflow, int[] course) PitWithTheGapBesideTheCourse()
    {
        var (sea, h, _) = PitBehindNewLand();
        for (int i = 0; i < h.Length; i++)
        {
            if (!sea.Sea[i] && i % GX < 12)
                h[i] = 3f;
        }
        for (int z = 8; z <= 14; z++)
            h[z * GX + 12] = 0.6f; // the old gap along the shore is ordinary new land here
        for (int z = 8; z <= 14; z++)
            h[z * GX + 10] = 0.2f;
        h[7 * GX + 10] = 0.2f;
        h[7 * GX + 11] = 0.2f;
        var course = Enumerable.Repeat(-1, GX * GZ).ToArray();
        for (int x = 0; x <= 11; x++)
        {
            h[15 * GX + x] = 0f;
            course[15 * GX + x] = 15 * GX + x + 1; // the last one, (11,15), drains into the exit
        }
        var inflow = new float[GX * GZ];
        inflow[15 * GX] = RiverInflow;
        return (sea, h, inflow, course);
    }

    [Fact]
    public void WalledInExit_DrainingBackIntoItsCourse_WouldLoop()
    {
        // The review's case: the course's fixed steps and the walled-in exit's steepest descent close a loop.
        var (sea, h, inflow, course) = PitWithTheGapBesideTheCourse();
        var (receiver, _, loops) = Run(sea, h, inflow, 1, exitFollowsOpenSea: true, courseReceiver: course, openLoops: false);
        Assert.Equal(1, loops);
        Assert.Equal(15 * GX + 11, receiver[Exit]);
        Assert.Equal(Exit, receiver[15 * GX + 11]);
    }

    [Fact]
    public void WalledInExit_LoopWithItsCourse_IsOpenedOverTheLowestWayOut_AndTheGapIsIncised()
    {
        var (sea, h, inflow, course) = PitWithTheGapBesideTheCourse();
        bool[] open = SeaExit.OpenSea(sea);
        var (receiver, area, loops) = Run(sea, h, inflow, 300, exitFollowsOpenSea: true, courseReceiver: course);
        Assert.True(loops > 0, "the fixture should close the loop at least once");
        // The river, from where it enters, reaches the open sea, carrying its whole inflow.
        List<int> chain = Chain(receiver, 15 * GX);
        int mouth = chain[chain.Count - 1];
        Assert.True(open[mouth], "the world river does not reach the open sea");
        foreach (int c in chain.Take(chain.Count - 1))
            Assert.True(area[c] >= RiverInflow, "a cell on the river's way out does not carry the river");
        // Over the gap, and the gap is cut down by stream power to a tenth of its height or less.
        var gap = Enumerable.Range(8, 7).Select(z => z * GX + 10).Concat(new[] { 7 * GX + 10, 7 * GX + 11 }).ToList();
        Assert.Contains(chain, c => gap.Contains(c));
        float crest = chain.Take(chain.Count - 1).Max(c => h[c]);
        Assert.True(crest <= 0.02f, $"the gap was not cut down: highest ground on the way out {crest}");
        // The exit drains too (into the river), and the new land off the route keeps its height.
        Assert.True(open[Chain(receiver, Exit).Last()], "the walled-in exit does not drain to the open sea");
        Assert.True(h[15 * GX + 15] > 0.5f, $"new land off the route was cut down to {h[15 * GX + 15]}");
    }

    [Fact]
    public void ExitInTheOpenSea_StaysAnOutlet()
    {
        var depths = new float[GX * GZ];
        for (int i = 0; i < depths.Length; i++)
            depths[i] = i % GX >= 12 ? 1f : 0f;
        var sea = new SeaState(GX, GZ, depths);
        Assert.False(SeaExit.WalledIn(sea, Exit, SeaExit.OpenSea(sea))); // no new land
        sea.Promote(15 * GX + 20);
        Assert.False(SeaExit.WalledIn(sea, Exit, SeaExit.OpenSea(sea))); // new land, but the open sea still reaches the exit
        Assert.False(SeaExit.WalledIn(sea, 15 * GX + 5, SeaExit.OpenSea(sea))); // an exit on land keeps its world-map exit
        Assert.False(SeaExit.WalledIn(sea, -1, SeaExit.OpenSea(sea)));
    }
}
