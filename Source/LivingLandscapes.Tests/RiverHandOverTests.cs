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
        ChannelReach.Hosts(cells, stream, WidthsOf(stream, riverWidth), c => WidthsOf(stream, riverWidth)[c] * 0.5f, Size, Size);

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
        int[] host = ChannelReach.Hosts(cells, stream, width, c => width[c] * 0.5f, Size, Size);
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
        int[] host = ChannelReach.Hosts(cells, stream, width, c => width[c] * 0.5f, Size, Size, null, ground);
        Assert.Equal(At(4, 5), host[beside]);
        // Lower than every stretch that reaches it: in none's water.
        Assert.Equal(-1, host[below]);
        // Without levels it is the nearest stretch.
        Assert.Equal(At(3, 5), ChannelReach.Hosts(cells, stream, width, c => width[c] * 0.5f, Size, Size)[beside]);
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
