using System.Collections.Generic;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// L17 (owner decision 2026-12-12): invariant 9 (grain does not coarsen downstream) tests what each river itself lays, not the
/// finished bed that mixes every channel's deposits, and its running mean restarts at the first cell below a junction cell.
/// Guards: a coarse neighbour's deposit on the bed no longer fails a river that fines; a river's own coarsening still fails; a
/// deposit laid upstream of where the river dropped it still fails; the restart skips the junction cell.
/// </summary>
public class InvariantNineOwnDepositTests
{
    private const int SizeX = 40, SizeZ = 9, RowA = 4, RowB = 5, Length = 30;

    /// <summary>
    /// Two parallel channels side by side (rows <see cref="RowA"/> and <see cref="RowB"/>, <see cref="Length"/> cells each, 2 cells
    /// wide, on the same gentle slope), laid by the real <see cref="Sediment.Spread"/> with each cell's channel given. Channel A drops
    /// <paramref name="headUnits"/> of class <paramref name="aHead"/> a cell in its first four cells and <paramref name="tailUnits"/>
    /// of class <paramref name="aTail"/> below (grain class indices, budget units); channel B drops <paramref name="bGravel"/> units of
    /// gravel a cell from x=4 down. Accommodation off: every cell takes what it is offered,
    /// so the fixture is about who laid what, not room.
    /// </summary>
    private static void TwoChannels(int aHead, float headUnits, int aTail, float tailUnits, float bGravel, out List<int> walkA, out float[] mixedGrain, out float[] mixedAlluvium,
        out ChannelDeposit own, out SedimentSettings p, bool record = true)
    {
        p = new SedimentSettings { accommodation = false };
        int n = SizeX * SizeZ, classes = p.grains.Count;
        var receiver = new int[n];
        var filled = new float[n];
        var width = new float[n];
        var speed = new float[n];
        var depth = new float[n];
        var channelOf = new int[n];
        var deposit = new float[n];
        for (int i = 0; i < n; i++)
        {
            receiver[i] = -1;
            filled[i] = 10f - 0.01f * (i % SizeX);
            width[i] = 2f;
            speed[i] = 1f;
            depth[i] = 1f;
            channelOf[i] = -1;
        }
        var grains = new GrainLoads(p, speed, depth) { Deposit = new float[classes][] };
        for (int k = 0; k < classes; k++)
            grains.Deposit[k] = new float[n];
        var cells = new List<int>();
        walkA = new List<int>();
        for (int x = 0; x < Length; x++)
        {
            int a = RowA * SizeX + x, b = RowB * SizeX + x;
            cells.Add(a);
            cells.Add(b);
            walkA.Add(a);
            channelOf[a] = 0;
            channelOf[b] = 1;
            receiver[a] = x < Length - 1 ? a + 1 : -1;
            receiver[b] = x < Length - 1 ? b + 1 : -1;
            int classA = x < 4 ? aHead : aTail;
            float unitsA = x < 4 ? headUnits : tailUnits;
            grains.Deposit[classA][a] = unitsA;
            deposit[a] = unitsA;
            if (x >= 4 && bGravel > 0f)
            {
                grains.Deposit[0][b] = bGravel; // gravel, the coarsest class
                deposit[b] = bGravel;
            }
        }
        own = new ChannelDeposit { ChannelOf = channelOf };
        Sediment.Spread(cells, receiver, null, deposit, new float[n], width, filled, filled, SizeX, SizeZ, p, new DepositLedger(p),
            out mixedAlluvium, out mixedGrain, grains: grains, byChannel: record ? own : null);
    }

    private static string Profile(List<int> walk, float[] grain, float[] alluvium) =>
        string.Join(" ", System.Linq.Enumerable.Select(walk, c => $"{grain[c]:F2}/{alluvium[c]:F2}"));

    [Fact]
    public void ACoarseNeighbourLaysNothingOnTheBedOfARiverThatFines()
    {
        int fines = new SedimentSettings().grains.Count - 1;
        // A: sand, then fines (one unit a cell); B: one unit of gravel a cell beside A's fines.
        TwoChannels(1, 1f, fines, 1f, 1f, out List<int> walk, out float[] mixedGrain, out float[] mixedAlluvium, out ChannelDeposit own, out SedimentSettings p);
        float tolerance = p.coarsenTolerance;
        float mixed = GrainLoads.WorstDownstreamCoarsening(walk, mixedGrain, mixedAlluvium, null, out _, p.minDepositShare, p.depositGapCells);
        float ownClimb = GrainLoads.WorstDownstreamCoarsening(walk, own.GrainSize, own.Alluvium, null, out _, p.minDepositShare, p.depositGapCells);
        // Each river's drop stays in its own bed or goes over its own bank (#447); it used to spread over the neighbour's bed too.
        Assert.True(mixed <= tolerance,
            $"the neighbour's gravel must not land on A's bed: measured {mixed:F3} " + Profile(walk, mixedGrain, mixedAlluvium) + " OWN " + Profile(walk, own.GrainSize, own.Alluvium));
        Assert.True(ownClimb <= tolerance,
            $"what river A laid itself (sand, then fines) fines downstream and must pass: measured a climb of {ownClimb:F3} over the " +
            $"tolerance {tolerance:F2}");
        // The own deposit is part of the bed, never more.
        foreach (int c in walk)
            Assert.True(own.Alluvium[c] <= mixedAlluvium[c] + 1e-4f, $"own deposit {own.Alluvium[c]} exceeds the bed {mixedAlluvium[c]} at {c}");

        // The check itself, on a bed that holds another river's gravel all the same (laid before the river moved there): the whole
        // bed climbs, and what river A laid passes.
        foreach (int c in walk)
        {
            if (own.GrainSize[c] < 0.4f)
            {
                mixedGrain[c] = (own.GrainSize[c] * own.Alluvium[c] + 0.8f * 4f * own.Alluvium[c]) / (5f * own.Alluvium[c]);
                mixedAlluvium[c] = 5f * own.Alluvium[c];
            }
        }
        Assert.True(GrainLoads.WorstDownstreamCoarsening(walk, mixedGrain, mixedAlluvium, null, out _, p.minDepositShare, p.depositGapCells) > tolerance,
            "a bed with a neighbour's gravel on it climbs, so the river is judged by its own deposit");
    }

    /// <summary>
    /// Recording each channel's own deposit is measurement only: the bed the spread lays (alluvium and grain on every cell) is the
    /// same with and without the record.
    /// </summary>
    [Fact]
    public void RecordingTheOwnDepositChangesNothingLaid()
    {
        int fines = new SedimentSettings().grains.Count - 1;
        TwoChannels(1, 1f, fines, 1f, 1f, out _, out float[] grainWith, out float[] alluviumWith, out _, out _);
        TwoChannels(1, 1f, fines, 1f, 1f, out _, out float[] grainWithout, out float[] alluviumWithout, out _, out _, record: false);
        for (int c = 0; c < grainWith.Length; c++)
        {
            Assert.Equal(alluviumWithout[c], alluviumWith[c]);
            Assert.Equal(grainWithout[c], grainWith[c]);
        }
    }

    /// <summary>
    /// With one channel laying anything, the whole bed on its cells is its own deposit, wherever the spread laid it: upstream of
    /// where it was dropped too (the fault order L18 fixes). So the record keeps a channel's own spread laid upstream of its drop,
    /// and invariant 9 sees it.
    /// </summary>
    [Fact]
    public void TheOwnRecordKeepsTheChannelsWholeSpreadUpstreamOfTheDropToo()
    {
        // A drops nothing in its first four cells and gravel below; B lays nothing.
        TwoChannels(0, 0f, 0, 1f, 0f, out List<int> walk, out float[] mixedGrain, out float[] mixedAlluvium, out ChannelDeposit own, out _);
        foreach (int c in walk)
        {
            Assert.Equal(mixedAlluvium[c], own.Alluvium[c], 4);
            if (mixedAlluvium[c] > 0f)
                Assert.Equal(mixedGrain[c], own.GrainSize[c], 4);
        }
    }

    [Fact]
    public void ARiversOwnCoarseningStillFails()
    {
        int fines = new SedimentSettings().grains.Count - 1;
        // A: fines (five units a cell, as thick a bed as the gravel's), then gravel; B lays nothing.
        TwoChannels(fines, 5f, 0, 1f, 0f, out List<int> walk, out _, out _, out ChannelDeposit own, out SedimentSettings p);
        float ownClimb = GrainLoads.WorstDownstreamCoarsening(walk, own.GrainSize, own.Alluvium, null, out _, p.minDepositShare, p.depositGapCells);
        Assert.True(ownClimb > p.coarsenTolerance,
            $"river A drops fines and then gravel itself: its own deposit coarsens and must fail, measured only {ownClimb:F3} " + Profile(walk, own.GrainSize, own.Alluvium));
    }

    /// <summary>
    /// The model fault L18 will fix (deposit laid upstream of where the river dropped it) must still fail the check. The river drops
    /// fines above a junction (x=0..2; nothing at x=3..4) and gravel below it (x=6..9, fining); the junction
    /// cell is x=5. Laid as dropped, each reach fines and the river passes. If the spread lays the gravel dropped below the junction on
    /// x=3..4, upstream of where it was dropped, the reach above the junction climbs from fines to gravel and the check fails. This
    /// guards the check, not the spread: until L18 lands, maps where the spread does this keep failing invariant 9.
    /// </summary>
    [Fact]
    public void ADepositLaidUpstreamOfItsDropStillFails()
    {
        float tolerance = new SedimentSettings().coarsenTolerance;
        var cells = new List<int>();
        for (int x = 0; x < 10; x++)
            cells.Add(x);
        var inflow = new bool[10];
        inflow[5] = true;
        var deposit = new float[10];
        var grain = new float[10];
        float[] asDropped = { 0.15f, 0.15f, 0.15f, 0f, 0f, 0.15f, 0.8f, 0.75f, 0.7f, 0.65f };
        for (int x = 0; x < 10; x++)
        {
            grain[x] = asDropped[x];
            deposit[x] = asDropped[x] > 0f ? 1f : 0f;
        }
        float dropped = GrainLoads.WorstDownstreamCoarsening(cells, grain, deposit, inflow);
        Assert.True(dropped <= tolerance, $"laid where it was dropped, the river fines in each reach: measured {dropped:F3}");

        grain[3] = grain[4] = 0.8f; // the gravel dropped at x=6..7, laid upstream of the junction
        deposit[3] = deposit[4] = 1f;
        float laidUpstream = GrainLoads.WorstDownstreamCoarsening(cells, grain, deposit, inflow);
        Assert.True(laidUpstream > tolerance,
            $"gravel laid upstream of where it was dropped must fail the check: measured only {laidUpstream:F3}");
    }

    /// <summary>
    /// The junction cell still holds the finer bed from above the junction (on maps g2 0.31, f7 0.30, f14 0.40 where the mixed load
    /// lands below it). The running mean restarts at the first cell below it, so the mixed load's fining reach passes; restarting on the
    /// junction cell, as before L17, measured a climb from the finer junction cell to the mixed load. Real coarsening below the
    /// junction still fails.
    /// </summary>
    [Fact]
    public void TheRestartBeginsBelowTheJunctionCell()
    {
        float tolerance = new SedimentSettings().coarsenTolerance;
        var cells = new List<int>();
        for (int x = 0; x < 8; x++)
            cells.Add(x);
        var deposit = new float[8];
        var grain = new float[8];
        for (int x = 0; x < 8; x++)
            deposit[x] = 1f;
        var inflow = new bool[8];
        inflow[3] = true;
        float[] bed = { 0.4f, 0.3f, 0.2f, 0.2f, 0.6f, 0.55f, 0.5f, 0.45f };
        for (int x = 0; x < 8; x++)
            grain[x] = bed[x];
        // Restarting on the junction cell (x=3, still the finer bed from above): what the check measured before L17.
        var onJunction = new bool[8];
        onJunction[2] = true; // marking x=2 makes the new rule restart at x=3, the old rule's start
        float old = GrainLoads.WorstDownstreamCoarsening(cells, grain, deposit, onJunction);
        Assert.True(old > tolerance, $"from the junction cell the mixed load reads as a climb, or the fixture proves nothing: {old:F3}");
        float below = GrainLoads.WorstDownstreamCoarsening(cells, grain, deposit, inflow);
        Assert.True(below <= tolerance, $"the reach below the junction cell fines and must pass: measured {below:F3}");

        float[] coarser = { 0.4f, 0.3f, 0.2f, 0.2f, 0.3f, 0.5f, 0.7f, 0.9f };
        for (int x = 0; x < 8; x++)
            grain[x] = coarser[x];
        float rise = GrainLoads.WorstDownstreamCoarsening(cells, grain, deposit, inflow);
        Assert.True(rise > tolerance, $"a reach coarsening below the junction must still fail: measured {rise:F3}");
    }
}
