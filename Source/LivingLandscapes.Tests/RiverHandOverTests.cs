using System;
using System.Collections.Generic;
using System.Linq;
using LivingLandscapes.Geology;
using UnityEngine;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// Issue #403: a river is one level body of water across its width. A channel that lies in it is handed over at the bank, and a
/// river leaves its bed over its bank by how far its water stands above the ground outside.
/// </summary>
public class RiverHandOverTests
{
    private const int Size = 11;

    private static int At(int x, int z) => z * Size + x;

    /// <summary>
    /// A river running east along z = 5 (level 5.0 falling 0.1 a cell) and a creek running south along x = 5 from z = 0 to it, on
    /// ground at 9; stream 0 is the river, stream 1 the creek.
    /// </summary>
    private static void RiverAndCreek(out float[] ground, out int[] receiver, out int[] stream, out List<int> cells)
    {
        ground = Enumerable.Repeat(9f, Size * Size).ToArray();
        receiver = Enumerable.Repeat(-1, Size * Size).ToArray();
        stream = Enumerable.Repeat(-1, Size * Size).ToArray();
        cells = new List<int>();
        for (int z = 0; z < 5; z++)
        {
            ground[At(5, z)] = 7f - 0.1f * z;
            receiver[At(5, z)] = At(5, z + 1);
            stream[At(5, z)] = 1;
            cells.Add(At(5, z));
        }
        for (int x = 0; x < Size; x++)
        {
            ground[At(x, 5)] = 5f - 0.1f * x;
            receiver[At(x, 5)] = x + 1 < Size ? At(x + 1, 5) : -1;
            stream[At(x, 5)] = 0;
            cells.Add(At(x, 5));
        }
    }

    private static int[] HostsAt(List<int> cells, int[] stream, float riverWidth) =>
        ChannelReach.Hosts(cells, stream, WidthsOf(stream, riverWidth), c => WidthsOf(stream, riverWidth)[c] * 0.5f, null, Size, Size);

    private static float[] WidthsOf(int[] stream, float riverWidth) => stream.Select(s => s == 0 ? riverWidth : s == 1 ? 1f : 0f).ToArray();

    private static RiverBodies NoBodies(int[] stream) => new RiverBodies(Enumerable.Repeat(-1, Size * Size).ToArray(), Size, Size, stream);

    [Fact]
    public void AChannelTheRiversWaterCoversIsHandedOverAtTheRiversLevelAndNothingElseMoves()
    {
        RiverAndCreek(out float[] ground, out int[] receiver, out int[] stream, out List<int> cells);
        var before = (float[])ground.Clone();
        var ran = (int[])receiver.Clone();
        RiverBodies bodies = NoBodies(stream);
        int[] host = HostsAt(cells, stream, 5f);

        int handed = bodies.HandOver(host, stream, ground, receiver);

        Assert.Equal(host.Count(h => h >= 0), handed);
        for (int i = 0; i < ground.Length; i++)
        {
            Assert.Equal(host[i] >= 0, bodies.Bound[i]);
            Assert.Equal(host[i] >= 0 ? before[host[i]] : before[i], ground[i]);
            Assert.Equal(host[i] >= 0 ? host[i] : ran[i], receiver[i]);
        }
        Assert.True(bodies.Bound[At(5, 3)]);
        Assert.False(bodies.Bound[At(5, 2)]);
    }

    [Fact]
    public void NoChannelBeginsInTheRiversWaterUnlessItComesOverTheBankOrWaterEntersThere()
    {
        RiverAndCreek(out float[] ground, out int[] receiver, out int[] stream, out List<int> cells);
        RiverBodies bodies = NoBodies(stream);
        bodies.HandOver(HostsAt(cells, stream, 5f), stream, ground, receiver);
        var secondary = Enumerable.Repeat(-1, Size * Size).ToArray();
        var inflow = new float[Size * Size];

        // (5, 3) is where the creek comes over the bank; (5, 4) lies in the river and no channel feeds it any more.
        List<int> kept = bodies.ChannelsOutside(cells, receiver, secondary, inflow);
        Assert.Equal(cells.Where(c => c != At(5, 4)), kept);

        // Water that enters the map at (5, 4) brings a load of its own, so its channel stays.
        inflow[At(5, 4)] = 1f;
        Assert.Equal(cells, bodies.ChannelsOutside(cells, receiver, secondary, inflow));
    }

    [Fact]
    public void HandingOverAgainOnTheSameWidthsChangesNothing()
    {
        RiverAndCreek(out float[] ground, out int[] receiver, out int[] stream, out List<int> cells);
        RiverBodies bodies = NoBodies(stream);
        bodies.HandOver(HostsAt(cells, stream, 5f), stream, ground, receiver);
        var level = (float[])ground.Clone();

        Assert.Equal(0, bodies.HandOver(HostsAt(cells, stream, 5f), stream, ground, receiver));
        Assert.Equal(level, ground);
    }

    [Fact]
    public void ACellStaysHandedOverWhenTheRiverComesOutNarrower()
    {
        RiverAndCreek(out float[] ground, out int[] receiver, out int[] stream, out List<int> cells);
        RiverBodies bodies = NoBodies(stream);
        bodies.HandOver(HostsAt(cells, stream, 5f), stream, ground, receiver);

        Assert.Equal(0, bodies.HandOver(HostsAt(cells, stream, 2f), stream, ground, receiver));
        Assert.True(bodies.Bound[At(5, 3)]);
    }

    [Fact]
    public void AChannelLowerThanTheRiverIsNotHandedUpToIt()
    {
        RiverAndCreek(out float[] ground, out int[] receiver, out int[] stream, out List<int> cells);
        ground[At(5, 4)] = 1f;
        RiverBodies bodies = NoBodies(stream);
        bodies.HandOver(HostsAt(cells, stream, 5f), stream, ground, receiver);

        Assert.False(bodies.Bound[At(5, 4)]);
        Assert.Equal(1f, ground[At(5, 4)]);
        // Beyond it, seen from the river, the creek is cut off from the river too.
        Assert.False(bodies.Bound[At(5, 3)]);
    }

    [Fact]
    public void AHandedOverCellGoesToAnotherStretchOnlyWhereThatRunsLower()
    {
        RiverAndCreek(out float[] ground, out int[] receiver, out int[] stream, out List<int> cells);
        RiverBodies bodies = NoBodies(stream);
        int cell = At(5, 4);
        int[] To(int host)
        {
            int[] hosts = Enumerable.Repeat(-1, Size * Size).ToArray();
            hosts[cell] = host;
            return hosts;
        }
        bodies.HandOver(To(At(5, 5)), stream, ground, receiver);

        Assert.Equal(0, bodies.HandOver(To(At(4, 5)), stream, ground, receiver));
        Assert.Equal(At(5, 5), receiver[cell]);
        Assert.Equal(1, bodies.HandOver(To(At(6, 5)), stream, ground, receiver));
        Assert.Equal(At(6, 5), receiver[cell]);
        Assert.Equal(ground[At(6, 5)], ground[cell]);
    }

    [Fact]
    public void ARiverHandedOverTakesTheCellsItHoldsDownWithIt()
    {
        RiverAndCreek(out float[] ground, out int[] receiver, out int[] stream, out List<int> cells);
        int[] first = Enumerable.Repeat(-1, Size * Size).ToArray(), then = (int[])first.Clone();
        first[At(6, 4)] = At(5, 4);
        then[At(5, 4)] = At(5, 5);
        RiverBodies bodies = NoBodies(stream);
        bodies.HandOver(first, stream, ground, receiver);
        bodies.HandOver(then, stream, ground, receiver);

        Assert.Equal(ground[At(5, 5)], ground[At(5, 4)]);
        Assert.Equal(ground[At(5, 5)], ground[At(6, 4)]);
        Assert.Equal(2, bodies.Rank[At(6, 4)]);
        Assert.Equal(At(5, 5), bodies.River[At(6, 4)]);
    }

    [Fact]
    public void GroundInTheWaterOfTwoStreamsLiesInTheWiderOnesHoweverNearTheOther()
    {
        RiverAndCreek(out _, out _, out int[] stream, out List<int> cells);
        float[] width = WidthsOf(stream, 7f).Select(w => w == 1f ? 3f : w).ToArray();
        // (6, 3) is next to the creek and two cells from the river.
        int[] host = ChannelReach.Hosts(cells, stream, width, c => width[c] * 0.5f, null, Size, Size);
        Assert.Equal(0, stream[host[At(6, 3)]]);
        Assert.Equal(At(6, 5), host[At(6, 3)]);
        // Out of the river's reach it is the creek's.
        Assert.Equal(1, stream[host[At(6, 0)]]);
    }

    [Fact]
    public void WaterALittleLowerThanTheNearestStretchLiesWithTheStretchItIsLevelWith()
    {
        RiverAndCreek(out float[] ground, out _, out int[] stream, out List<int> cells);
        float[] width = WidthsOf(stream, 7f);
        int beside = At(3, 4), below = At(3, 3);
        // The river falls 0.1 a cell: 4.7 at x = 3, 4.6 at x = 4.
        ground[beside] = 4.65f;
        ground[below] = 1f;
        int[] host = ChannelReach.Hosts(cells, stream, width, c => width[c] * 0.5f, null, Size, Size, null, ground);
        Assert.Equal(At(4, 5), host[beside]);
        // Lower than every stretch that reaches it: in none's water.
        Assert.Equal(-1, host[below]);
        // Without levels it is the nearest stretch.
        Assert.Equal(At(3, 5), ChannelReach.Hosts(cells, stream, width, c => width[c] * 0.5f, null, Size, Size)[beside]);
    }

    [Fact]
    public void TheGroundOutsideIsKeptAsItStoodBeforeTheRiversWereLevelled()
    {
        RiverAndCreek(out float[] ground, out _, out int[] stream, out List<int> cells);
        var before = (float[])ground.Clone();
        var bodies = new RiverBodies(HostsAt(cells, stream, 5f), Size, Size, stream);
        bodies.Level(ground);

        Assert.NotEqual(before, ground);
        Assert.Equal(before, bodies.Outside);
    }

    /// <summary>A river 7 cells wide running north along x = 2 at level 10 on a plain at 9.99, with its body of water.</summary>
    private static RiverBodies RiverOnAPlain(out float[] ground, out int[] stream, int[] within = null, float plain = 9.99f, params int[] never)
    {
        ground = Enumerable.Repeat(plain, Size * Size).ToArray();
        stream = Enumerable.Repeat(-1, Size * Size).ToArray();
        int[] host = Enumerable.Repeat(-1, Size * Size).ToArray();
        for (int z = 0; z < Size; z++)
        {
            for (int x = 0; x <= 5; x++)
            {
                stream[At(x, z)] = x == 2 ? 0 : -1;
                ground[At(x, z)] = 10f;
                if (x != 2)
                    host[At(x, z)] = At(2, z);
            }
        }
        foreach (int i in never)
            host[i] = -1;
        return new RiverBodies(host, Size, Size, stream, within);
    }

    [Theory]
    [InlineData(5f, 9.99f)] // a lake five metres deep beside the river, its surface 1 cm below the river's
    [InlineData(9.5f, 9.99f)]
    public void ARiverKeepsItsBedBesideWaterThatStandsNearlyLevelWithIt(float bottom, float spill)
    {
        RiverBodies bodies = RiverOnAPlain(out float[] ground, out _);
        int lake = At(6, 4);
        ground[lake] = bottom;
        float[] outlets = Enumerable.Repeat(float.NaN, Size * Size).ToArray();
        outlets[At(Size - 1, 0)] = spill;
        bodies.Level(ground);
        bodies.Outside[At(Size - 1, 0)] = spill;
        GridMath.FillDepressions(bodies.Outside, Size, Size, i => !float.IsNaN(outlets[i]), 0f, includeEdges: false);

        Assert.Equal(spill, bodies.Outside[lake], 3);
        // Depth 1 m: over the dry bottom the river would stand far more than a depth high; over the water it does not.
        Assert.Equal(0f, RiverBodies.ShareOverBank(10f, 1f, 9.99f, 1f, bodies.Outside[lake], 4f, 1f));
        if (bottom <= 9f)
            Assert.True(RiverBodies.ShareOverBank(10f, 1f, 9.99f, 1f, bottom, 4f, 1f) > 0.5f);
    }

    [Fact]
    public void ARiverLeavesItsBedOnceItStandsADepthAboveTheGroundOutside()
    {
        Assert.Equal(0f, RiverBodies.ShareOverBank(10f, 1f, 9.9f, 1f, 9.01f, 4f, 1f));
        float share = RiverBodies.ShareOverBank(10f, 1f, 9.9f, 1f, 9f, 4f, 1f);
        // Equal depths: the shares go by the square roots of the two slopes, 0.1 and 0.25.
        Assert.Equal(Math.Sqrt(0.25) / (Math.Sqrt(0.1) + Math.Sqrt(0.25)), share, 4);
        // A lower critical value lets it leave earlier.
        Assert.True(RiverBodies.ShareOverBank(10f, 1f, 9.9f, 1f, 9.4f, 4f, 0.5f) > 0f);
    }

    [Fact]
    public void AnExitWithinTheRiversOwnWidthIsItsMouthAndNotGroundOutsideItsBank()
    {
        int exit = At(4, 0), outside = At(6, 1);
        int[] within = Enumerable.Range(0, Size * Size).Select(i => i % Size <= 5 && i % Size != 2 ? At(2, i / Size) : -1).ToArray();
        RiverBodies known = RiverOnAPlain(out float[] ground, out _, within, 9.99f, exit), unknown = RiverOnAPlain(out float[] same, out _, null, 9.99f, exit);
        foreach ((RiverBodies bodies, float[] g) in new[] { (known, ground), (unknown, same) })
        {
            g[exit] = 5f;
            bodies.Level(g);
        }
        Assert.Contains(exit, unknown.BankCells(At(2, 1)));
        Assert.DoesNotContain(exit, known.BankCells(At(2, 1)));
        Assert.Contains(outside, known.BankCells(At(2, 1)));
        Assert.Equal(6, known.LowestOutside(At(2, 1), ground, Enumerable.Repeat(-1, Size * Size).ToArray(), 1f) % Size);
    }

    [Fact]
    public void ADivisionEndsWhereTheRiverTakesTheGroundItLeftOnto()
    {
        RiverBodies bodies = RiverOnAPlain(out float[] ground, out int[] stream);
        bodies.Level(ground);
        int c = At(2, 6), lower = At(2, 3), branch = At(6, 6), way = At(5, 6);
        ground[branch] = 8f;
        int[] course = Enumerable.Range(0, Size * Size).Select(i => i % Size == 2 && i >= Size ? i - Size : -1).ToArray();
        Assert.True(bodies.StillDivides(c, branch, way, ground, course, 1f));
        // The bank it left by has gone over to a lower stretch: the water would have to climb.
        float held = ground[way];
        ground[way] = 7f;
        Assert.False(bodies.StillDivides(c, branch, way, ground, course, 1f));
        ground[way] = held;
        // The river came out wider and covers the branch's first cell, with a lower stretch of its own line.
        for (int z = 0; z <= 3; z++)
            ground[At(2, z)] = 7.5f;
        int[] host = Enumerable.Repeat(-1, Size * Size).ToArray();
        host[branch] = lower;
        int[] receiver = Enumerable.Repeat(-1, Size * Size).ToArray();
        Assert.Equal(1, bodies.HandOver(host, stream, ground, receiver));
        Assert.True(ground[branch] < ground[c]);
        Assert.False(bodies.StillDivides(c, branch, way, ground, course, 1f));
    }

    [Fact]
    public void TheWayToTheRiverGoesRoundTheCornerOfTheLowerStretchBelowAFall()
    {
        // A river running along column 2; the cells beside it in rows 1 to 6 out to column 6 are its water, at its level.
        var ground = Enumerable.Repeat(5f, Size * Size).ToArray();
        int[] host = Enumerable.Repeat(-1, Size * Size).ToArray(), stream = Enumerable.Repeat(-1, Size * Size).ToArray();
        for (int z = 1; z <= 6; z++)
        {
            stream[At(2, z)] = 0;
            for (int x = 3; x <= 6; x++)
                host[At(x, z)] = At(2, z);
        }
        var bodies = new RiverBodies((int[])host.Clone(), Size, Size);
        bodies.HandOver(host, stream, ground, Enumerable.Repeat(-1, Size * Size).ToArray());
        int from = At(5, 2), to = At(2, 4);
        List<int> straight = bodies.Between(from, to, ground, 5f, out _);
        Assert.Equal(2, straight.Count);
        // The lower stretch's water reaches one of those cells: the way keeps to the river's level.
        ground[straight[1]] = 3.6f;
        void Joined(List<int> way)
        {
            int last = from;
            foreach (int at in way.Append(to))
            {
                Assert.True(RiverBodies.Adjacent(last, at, Size));
                last = at;
            }
            Assert.All(way, at => Assert.True(ground[at] >= 5f && (bodies.Bound[at] || stream[at] == 0)));
        }
        List<int> round = bodies.Between(from, to, ground, 5f, out _);
        Assert.DoesNotContain(straight[1], round);
        Joined(round);
        // Where that way runs under higher water, the lowest way is taken, not the shortest.
        var level = (float[])ground.Clone();
        foreach (int at in round.Where(at => at % Size != 2))
            ground[at] = 6f;
        List<int> lowest = bodies.Between(from, to, ground, 5f, out _);
        Assert.All(lowest, at => Assert.Equal(5f, ground[at]));
        Joined(lowest);
        level.CopyTo(ground, 0);
        // High dry ground on that way is not the river's water: the way goes round it too, however far.
        foreach (int at in round)
        {
            if (at % Size == 2)
                continue;
            bodies.Bound[at] = false;
            bodies.River[at] = at;
            ground[at] = 9f;
        }
        List<int> further = bodies.Between(from, to, ground, 5f, out _);
        Assert.Empty(further.Intersect(round.Where(at => at % Size != 2)));
        Joined(further);
        // A bank of dry ground from the river's edge down to row 5: the only way is round its end, further off than the two cells lie apart.
        foreach (int z in Enumerable.Range(1, 5))
        {
            bodies.Bound[At(4, z)] = false;
            bodies.River[At(4, z)] = At(4, z);
            ground[At(4, z)] = 9f;
        }
        List<int> longest = bodies.Between(from, to, ground, 5f, out bool none);
        Assert.False(none);
        Assert.Contains(longest, at => at / Size - from / Size > straight.Count + 1);
        Joined(longest);
        // Within the river's width, ground that stands above the river is dry, also on the straight line; ground level with it is not.
        var kept = (float[])ground.Clone();
        void Dry(int at, float height)
        {
            bodies.Bound[at] = false;
            bodies.River[at] = at;
            ground[at] = height;
        }
        foreach (int at in straight)
            Dry(at, 5f);
        Assert.Equal(straight, bodies.Between(from, to, ground, 5f, out _));
        foreach (int at in straight)
            Dry(at, 5.01f);
        Assert.Empty(bodies.Between(from, to, ground, 5f, out _).Intersect(straight));
        // A cell lower by no more than the routing surface's own fall over the way is level; one lower than that is not.
        var falling = new RiverBodies(Enumerable.Repeat(-1, Size * Size).ToArray(), Size, Size, Enumerable.Repeat(0, Size * Size).ToArray(), null, 0.001f);
        var nearly = Enumerable.Repeat(5f, Size * Size).ToArray();
        nearly[straight[1]] = 4.998f;
        Assert.Equal(straight, falling.Between(from, to, nearly, 5f, out _));
        nearly[straight[1]] = 4.99f;
        Assert.DoesNotContain(straight[1], falling.Between(from, to, nearly, 5f, out _));
        // Dry ground across every way: there is none.
        for (int z = 0; z < Size; z++)
            Dry(At(4, z), 9f);
        bodies.Between(from, to, ground, 5f, out bool closed);
        Assert.True(closed);
        kept.CopyTo(ground, 0);
        // Cut off by lower water on every side: the straight line stays.
        foreach (int at in Enumerable.Range(0, Size * Size).Where(i => i != from && i != to))
            ground[at] = 3.6f;
        Assert.Equal(straight, bodies.Between(from, to, ground, 5f, out bool cutOff));
        Assert.True(cutOff);
        Assert.Empty(bodies.Between(from, At(4, 3), ground, 5f, out _));
    }

    [Fact]
    public void WaterLeavingOverTheBankPassesTheEdgeOfTheReachItLeavesAndNotTheLowerOne()
    {
        // A river running north down a fall: (2, 6) stands high, (2, 5) and (2, 4) low; each holds the cells beside it.
        int high = At(2, 6), low = At(2, 5), bank = At(5, 5);
        int[] host = Enumerable.Repeat(-1, Size * Size).ToArray();
        host[At(3, 6)] = host[At(4, 6)] = high;
        host[At(3, 5)] = host[At(4, 5)] = low;
        var bodies = new RiverBodies(host, Size, Size);
        foreach (int i in new[] { At(3, 6), At(4, 6), At(3, 5), At(4, 5) })
        {
            bodies.Bound[i] = true;
            bodies.River[i] = host[i];
        }
        Assert.Equal(At(4, 6), bodies.WayOut(high, bank));
        Assert.Equal(At(4, 5), bodies.WayOut(low, bank));
        // Next to the river's own line it leaves straight from there; so it does where nothing of the body is left beside the bank.
        Assert.Equal(high, bodies.WayOut(high, At(3, 7)));
        Assert.Equal(high, bodies.WayOut(high, At(9, 9)));
    }

    [Fact]
    public void ARiverDoesNotLeaveOverABankBesideWhichItHasFallenBelowTheGroundOutside()
    {
        // The river comes down a 4 m fall from (2, 8) to (2, 7) and runs on; its wide water above the fall reaches along that bank.
        int high = At(2, 8), low = At(2, 7), next = At(2, 6), edgeAbove = At(4, 9), edgeBelow = At(4, 6), bank = At(5, 6);
        int[] host = Enumerable.Repeat(-1, Size * Size).ToArray(), receiver = Enumerable.Repeat(-1, Size * Size).ToArray();
        receiver[high] = low;
        receiver[low] = next;
        host[edgeAbove] = host[edgeBelow] = high;
        var bodies = new RiverBodies(host, Size, Size);
        float[] ground = Enumerable.Repeat(9f, Size * Size).ToArray();
        ground[high] = ground[edgeAbove] = ground[edgeBelow] = 5f;
        ground[low] = ground[next] = 1f;
        foreach (int i in new[] { edgeAbove, edgeBelow })
        {
            bodies.Bound[i] = true;
            bodies.River[i] = high;
        }
        // Nearest to the high stretch: that is the water there. Beside the stretch below the fall it is the lower water.
        Assert.Equal(5f, bodies.LevelBeside(high, edgeAbove, ground, receiver, 2.5f));
        Assert.Equal(1f, bodies.LevelBeside(high, edgeBelow, ground, receiver, 2.5f));
        // Half a metre above that water no branch can start; below it one can.
        ground[bank] = 1.5f;
        Assert.False(bodies.StillDivides(high, bank, edgeBelow, ground, receiver, 2.5f));
        ground[bank] = 0.5f;
        Assert.True(bodies.StillDivides(high, bank, edgeBelow, ground, receiver, 2.5f));
        // A bed standing clear of the lower water is the ledge the river falls from: the high water stands on it.
        Assert.Equal(5f, bodies.LevelBeside(high, edgeBelow, ground, receiver, 0.5f));
    }

    [Theory]
    [InlineData(4f, 1f, 5f, 0f)]
    [InlineData(4f, 1f, 4f, 1f)]
    [InlineData(4f, 2f, 5f, 0.5f)]
    [InlineData(4f, 0f, 1f, 0f)]
    public void SuperelevationInSinglePrecisionIsTheSameLaw(float bed, float depth, float outside, float expected)
    {
        Assert.Equal(expected, Principles.Backwater.SuperelevationFloat(bed, depth, outside), 5);
        Assert.Equal(Principles.Backwater.Superelevation(bed, depth, outside), Principles.Backwater.SuperelevationFloat(bed, depth, outside), 5);
    }

    [Theory]
    [InlineData(2f, -0.5f, 0f)]
    [InlineData(2f, 0.5f, 1f)]
    [InlineData(2f, 3f, 2f)]
    public void WaterOverTheBankIsAsDeepAsTheRiverStandsAboveItAndNoDeeperThanTheRiver(float depth, float superelevation, float expected) =>
        Assert.Equal(expected, Principles.Backwater.OverbankDepthFloat(depth, superelevation), 5);

    [Fact]
    public void AStepAcrossARiversWidthHasItsTrueLength()
    {
        Assert.Equal(1f, Hydraulics.StepLength(At(5, 4), At(5, 5), Size));
        Assert.Equal(1.414f, Hydraulics.StepLength(At(4, 4), At(5, 5), Size), 3);
        Assert.Equal(5f, Hydraulics.StepLength(At(2, 1), At(5, 5), Size), 4);
    }

    [Fact]
    public void HandedOverWaterKeepsTheDirectionItArrivedWith()
    {
        // A creek runs east for two cells and is handed over to a river three cells to the south.
        int a = At(1, 1), b = At(2, 1), river = At(2, 4);
        int[] receiver = Enumerable.Repeat(-1, Size * Size).ToArray();
        receiver[a] = b;
        receiver[b] = river;
        var discharge = new float[Size * Size];
        discharge[a] = discharge[b] = discharge[river] = 10f;
        var handOver = new bool[Size * Size];
        handOver[b] = true;

        Vector2[] momentum = Hydraulics.Momentum(new List<int> { a, b, river }, receiver, discharge, Size, handOver: handOver);

        Assert.Equal(10f, momentum[river].x, 4);
        Assert.Equal(0f, momentum[river].y, 4);
    }

    [Fact]
    public void AChannelsDirectionDoesNotTurnAlongItsHandOver()
    {
        int a = At(1, 1), b = At(2, 1), river = At(2, 4);
        int[] receiver = Enumerable.Repeat(-1, Size * Size).ToArray(), main = (int[])receiver.Clone();
        receiver[a] = b;
        receiver[b] = river;
        main[b] = a;
        var handOver = new bool[Size * Size];
        handOver[b] = true;

        Vector2[] direction = Hydraulics.Directions(new List<int> { a, b, river }, receiver, main, Size, 2, handOver);

        Assert.Equal(1f, direction[b].x, 4);
        Assert.Equal(0f, direction[b].y, 4);
    }

    [Fact]
    public void TheReachAboveTheBankLimitsTheRiversRiseAndTheHandedOverCellDoesNot()
    {
        int above = At(1, 1), bank = At(2, 1), river = At(2, 4);
        int[] receiver = Enumerable.Repeat(-1, Size * Size).ToArray();
        receiver[above] = bank;
        receiver[bank] = river;
        var surface = new float[Size * Size];
        surface[above] = 5.5f;
        surface[bank] = surface[river] = 5f;
        var rises = new float[Size * Size];
        rises[river] = 2f;
        var handOver = new bool[Size * Size];
        handOver[bank] = true;

        Hydraulics.GradeRises(new List<int> { above, bank, river }, receiver, null, surface, rises, null, handOver);

        // Not to 0, which the bank cell's own rise of 0 would allow; to the level of the reach above the bank.
        Assert.Equal(5.5f, surface[river] + rises[river], 4);
    }
}
