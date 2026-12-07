using System.Collections.Generic;
using LivingLandscapes.Geology;
using UnityEngine;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// Step S2b of the hydrology unification: Impact reads the one reach slope and follows both donors at a confluence
/// (<see cref="Hydraulics.Speeds"/>, <see cref="Hydraulics.Momentum"/> with splits).
/// </summary>
public class HydraulicsOneSlopeTests
{
    private const int JoinX = 7, JoinZ = 3;
    private const float ManningN = 0.035f;

    /// <summary>
    /// A hand-made join: a slow main river along the middle row (0,1) to (6,1) and a steep tributary falling from (3,0) into the
    /// join cell (3,1). Cells are ordered highest first.
    /// </summary>
    private static (List<int> cells, int[] receiver, float[] discharge, float[] filled, float[] depth, float[] width, int join, int tributary, int mainDonor) Join()
    {
        int n = JoinX * JoinZ;
        int At(int x, int z) => z * JoinX + x;
        var receiver = new int[n];
        for (int i = 0; i < n; i++)
            receiver[i] = -1;
        for (int x = 0; x < 6; x++)
            receiver[At(x, 1)] = At(x + 1, 1);
        receiver[At(3, 0)] = At(3, 1);
        var filled = new float[n];
        for (int i = 0; i < n; i++)
            filled[i] = -100f;
        for (int x = 0; x < JoinX; x++)
            filled[At(x, 1)] = 10f - 0.002f * x;
        filled[At(3, 0)] = 14f;
        var discharge = new float[n];
        for (int x = 0; x < JoinX; x++)
            discharge[At(x, 1)] = x < 3 ? 3f : 4f;
        discharge[At(3, 0)] = 1f;
        var depth = new float[n];
        var width = new float[n];
        for (int i = 0; i < n; i++)
        {
            depth[i] = 0.5f;
            width[i] = 2f;
        }
        var cells = new List<int>();
        for (int i = 0; i < n; i++)
        {
            if (discharge[i] > 0f)
                cells.Add(i);
        }
        cells.Sort((a, b) => filled[b].CompareTo(filled[a]));
        return (cells, receiver, discharge, filled, depth, width, At(3, 1), At(3, 0), At(2, 1));
    }

    /// <summary>The momentum-balance speed of a cell that water of the given donors (discharge, speed, step length) arrives at.</summary>
    private static float Expected(float[] depth, float uniform, float manningN, params (float q, float u, float length)[] donors)
    {
        float q = 0f, qu = 0f, ql = 0f;
        foreach (var d in donors)
        {
            q += d.q;
            qu += d.q * d.u;
            ql += d.q * d.length;
        }
        float incoming = (float)Principles.FlowMomentum.JoinedSpeed(qu, q);
        float dep = Mathf.Max(depth[0], 0.01f);
        return (float)Principles.FlowMomentum.SpeedAfterStep(incoming, uniform, dep, Principles.FlowResistance.DragCoefficient(dep, manningN), ql / q);
    }

    [Fact]
    public void Speeds_AtAJoin_MixTheDonorsMomentum_ThenRelaxTowardsManning()
    {
        var (cells, receiver, discharge, filled, depth, _, join, tributary, mainDonor) = Join();
        float[] speeds = Hydraulics.Speeds(cells, receiver, null, null, discharge, filled, depth, JoinX, ManningN);
        float own = Hydraulics.Speed(depth[join], Hydraulics.ReachSlope(join, receiver, filled, JoinX), ManningN);
        Assert.True(speeds[tributary] > speeds[mainDonor], "the tributary falls steeper, so it runs faster");
        float expected = Expected(depth, own, ManningN,
            (discharge[tributary], speeds[tributary], Hydraulics.StepLength(tributary, join, JoinX)),
            (discharge[mainDonor], speeds[mainDonor], Hydraulics.StepLength(mainDonor, join, JoinX)));
        Assert.Equal(expected, speeds[join], 4);
        Assert.True(speeds[join] > speeds[mainDonor], "the faster tributary speeds the joined water up");
    }

    [Fact]
    public void Speeds_StartAtManning_AndMoveGraduallyTowardsItDownTheChannel()
    {
        var (cells, receiver, _, discharge, filled, depth, _) = HydraulicsTests.Network();
        float[] speeds = Hydraulics.Speeds(cells, receiver, null, null, discharge, filled, depth, HydraulicsTests.SizeX, ManningN);
        var donors = new Dictionary<int, List<int>>();
        foreach (int c in cells)
        {
            if (receiver[c] < 0)
                continue;
            if (!donors.TryGetValue(receiver[c], out List<int> list))
                donors[receiver[c]] = list = new List<int>();
            list.Add(c);
        }
        int joins = 0;
        foreach (int c in cells)
        {
            float own = Hydraulics.Speed(depth[c], Hydraulics.ReachSlope(c, receiver, filled, HydraulicsTests.SizeX), ManningN);
            if (!donors.TryGetValue(c, out List<int> from))
            {
                Assert.Equal(own, speeds[c]);
                continue;
            }
            joins += from.Count > 1 ? 1 : 0;
            var arriving = from.ConvertAll(d => (discharge[d], speeds[d], Hydraulics.StepLength(d, c, HydraulicsTests.SizeX))).ToArray();
            var one = new float[] { depth[c] };
            Assert.Equal(Expected(one, own, ManningN, arriving), speeds[c], 4);
        }
        Assert.True(joins >= 3);
    }

    [Fact]
    public void Speeds_AreDeterministic_AndHandAShareOfTheMomentumToASplitsSecondWay()
    {
        var (cells, receiver, discharge, filled, depth, _, join, tributary, mainDonor) = Join();
        var secondary = new int[filled.Length];
        for (int i = 0; i < secondary.Length; i++)
            secondary[i] = -1;
        int beside = 1 * JoinX + 4;
        secondary[tributary] = beside;
        var share = new float[filled.Length];
        share[tributary] = 0.5f;
        float[] a = Hydraulics.Speeds(cells, receiver, secondary, share, discharge, filled, depth, JoinX, ManningN);
        float[] b = Hydraulics.Speeds(cells, receiver, secondary, share, discharge, filled, depth, JoinX, ManningN);
        Assert.Equal(a, b);
        float[] without = Hydraulics.Speeds(cells, receiver, null, null, discharge, filled, depth, JoinX, ManningN);
        Assert.Equal(without[tributary], a[tributary]);
        // The join receives half the tributary's water; the cell beside the join receives the other half besides the main river.
        float ownJoin = Hydraulics.Speed(depth[join], Hydraulics.ReachSlope(join, receiver, filled, JoinX), ManningN);
        Assert.Equal(Expected(depth, ownJoin, ManningN,
            (discharge[tributary] * 0.5f, a[tributary], Hydraulics.StepLength(tributary, join, JoinX)),
            (discharge[mainDonor], a[mainDonor], Hydraulics.StepLength(mainDonor, join, JoinX))), a[join], 4);
        float ownBeside = Hydraulics.Speed(depth[beside], Hydraulics.ReachSlope(beside, receiver, filled, JoinX), ManningN);
        Assert.Equal(Expected(depth, ownBeside, ManningN,
            (discharge[tributary] * 0.5f, a[tributary], Hydraulics.StepLength(tributary, beside, JoinX)),
            (discharge[join], a[join], Hydraulics.StepLength(join, beside, JoinX))), a[beside], 4);
        Assert.NotEqual(without[join], a[join]);
        Assert.NotEqual(without[beside], a[beside]);
    }

    /// <summary>A straight channel of the given bed heights (one cell each, water level = bed), all the same depth and discharge.</summary>
    private static float[] Chain(float[] bed, float depthHere, out float[] uniform)
    {
        int n = bed.Length;
        var receiver = new int[n];
        var depth = new float[n];
        var discharge = new float[n];
        var cells = new List<int>();
        for (int i = 0; i < n; i++)
        {
            receiver[i] = i + 1 < n ? i + 1 : -1;
            depth[i] = depthHere;
            discharge[i] = 10f;
            cells.Add(i);
        }
        uniform = new float[n];
        for (int i = 0; i < n; i++)
            uniform[i] = Hydraulics.Speed(depth[i], Hydraulics.ReachSlope(i, receiver, bed, n), ManningN);
        return Hydraulics.Speeds(cells, receiver, null, null, discharge, bed, depth, n, ManningN);
    }

    [Fact]
    public void Speeds_SpeedUpGraduallyOnASteeperReach_WithoutOvershootingManning()
    {
        // Gentle for six cells, then steep: the speed rises along the steep reach but stays between the incoming and the Manning speed.
        var bed = new float[14];
        for (int i = 0; i < bed.Length; i++)
            bed[i] = i < 6 ? 10f - 0.01f * i : 10f - 0.06f - 0.5f * (i - 6);
        float[] speeds = Chain(bed, 0.5f, out float[] uniform);
        int first = 8;
        Assert.True(uniform[first] > speeds[5], "the steep reach has a higher uniform speed");
        for (int i = first; i < bed.Length - 2; i++)
        {
            Assert.True(speeds[i] > speeds[i - 1], "still speeding up at " + i);
            Assert.True(speeds[i] < uniform[i] + 1e-4f, "never past the Manning speed at " + i);
        }
    }

    [Fact]
    public void Speeds_DeepWater_KeepsMoreOfItsExcessSpeedOverTheSameDistanceThanShallowWater()
    {
        // A fast reach runs onto a flat one; the share of the excess speed (squared, the momentum flux) still left four cells on
        // is larger for deep water: the relaxation length is d / (2 Cf), depth in the numerator.
        float Kept(float depthHere)
        {
            var bed = new float[12];
            for (int i = 0; i < bed.Length; i++)
                bed[i] = i < 3 ? 10f - 0.5f * i : 9f - 0.001f * i;
            float[] speeds = Chain(bed, depthHere, out float[] uniform);
            float target = uniform[8] * uniform[8];
            return (speeds[8] * speeds[8] - target) / (speeds[3] * speeds[3] - target);
        }
        float deep = Kept(2f), shallow = Kept(0.3f);
        Assert.True(shallow > 0f && shallow < 1f);
        Assert.True(deep > shallow, $"deep {deep} should keep more than shallow {shallow}");
    }

    [Fact]
    public void Momentum_WithoutSplits_StillEqualsTheOldSpreadMomentum()
    {
        var (cells, receiver, _, discharge, filled, _, _) = HydraulicsTests.Network();
        var secondary = new int[filled.Length];
        for (int i = 0; i < secondary.Length; i++)
            secondary[i] = -1;
        Vector2[] old = HydraulicsTests.LegacyMomentum(cells, receiver, discharge, HydraulicsTests.SizeX, filled.Length);
        Vector2[] now = Hydraulics.Momentum(cells, receiver, discharge, HydraulicsTests.SizeX, secondary, new float[filled.Length]);
        for (int i = 0; i < old.Length; i++)
        {
            Assert.Equal(old[i].x, now[i].x);
            Assert.Equal(old[i].y, now[i].y);
        }
    }

    [Fact]
    public void Momentum_AtAJoin_IsTheDischargeWeightedSumOfBothDonors()
    {
        var (cells, receiver, discharge, _, _, _, join, _, _) = Join();
        Vector2[] p = Hydraulics.Momentum(cells, receiver, discharge, JoinX);
        // The main river (Q 3) arrives running east; the tributary (Q 1) arrives running along the grid's z.
        Assert.Equal(3f, p[join].x, 3);
        Assert.Equal(1f, p[join].y, 3);
    }

    [Fact]
    public void Momentum_OfOpposingDonors_CancelsAndTheNextCellFallsBackToItsOwnStep()
    {
        // Row 0: 0 -> 1 -> 2 <- 3 <- 4, two equal rivers meeting head on; the join drains down the grid (2 -> 7).
        const int sizeX = 5;
        var receiver = new[] { 1, 2, 7, 2, 3, -1, -1, -1, -1, -1 };
        var discharge = new float[10];
        for (int i = 0; i < 5; i++)
            discharge[i] = 1f;
        discharge[2] = 4f;
        Vector2[] p = Hydraulics.Momentum(new List<int> { 0, 4, 1, 3, 2 }, receiver, discharge, sizeX);
        Assert.True(p[2].magnitude < 1e-4f, "the opposing momenta cancel");
        Assert.Equal(0f, p[7].normalized.x, 4);
        Assert.Equal(1f, p[7].normalized.y, 4);
    }

    [Fact]
    public void Momentum_AtASplit_SendsEachWayItsShare_ReAimedAlongItsOwnStep()
    {
        const int sizeX = 4;
        // Cell 0 runs east into 1; cell 1 splits: its receiver is 2 (east), its second way 5 (south-east); 25% takes the second way.
        var receiver = new[] { 1, 2, -1, -1, -1, -1, -1, -1 };
        var secondary = new[] { -1, 5, -1, -1, -1, -1, -1, -1 };
        var share = new float[8];
        share[1] = 0.25f;
        var discharge = new float[8];
        discharge[0] = 1f;
        discharge[1] = 8f;
        var cells = new List<int> { 0, 1 };
        Vector2[] p = Hydraulics.Momentum(cells, receiver, discharge, sizeX, secondary, share);
        Assert.Equal(6f, p[2].magnitude, 3);
        Assert.Equal(2f, p[5].magnitude, 3);
        Assert.True(p[5].y > 0f && p[2].y == 0f, "the second way is re-aimed along its own (diagonal) step");
        // Without the split the one way keeps all of its water.
        Vector2[] whole = Hydraulics.Momentum(cells, receiver, discharge, sizeX);
        Assert.Equal(8f, whole[2].magnitude, 3);
        Assert.Equal(Vector2.zero, whole[5]);
    }

    [Fact]
    public void Momentum_IsDeterministic()
    {
        var (cells, receiver, _, discharge, filled, _, _) = HydraulicsTests.Network();
        var secondary = new int[filled.Length];
        var share = new float[filled.Length];
        for (int i = 0; i < secondary.Length; i++)
            secondary[i] = -1;
        Vector2[] a = Hydraulics.Momentum(cells, receiver, discharge, HydraulicsTests.SizeX, secondary, share);
        Vector2[] b = Hydraulics.Momentum(cells, receiver, discharge, HydraulicsTests.SizeX, secondary, share);
        Assert.Equal(a, b);
    }

    [Fact]
    public void JoinPush_IsTheTributarysCrossMomentum_AndZeroWhereNothingJoins()
    {
        var (cells, receiver, discharge, filled, _, _, join, tributary, mainDonor) = Join();
        var main = new int[filled.Length];
        for (int i = 0; i < main.Length; i++)
            main[i] = -1;
        for (int x = 1; x < 7; x++)
            main[1 * JoinX + x] = 1 * JoinX + x - 1;
        main[join] = mainDonor;
        Vector2[] total = Hydraulics.Momentum(cells, receiver, discharge, JoinX);
        Vector2[] push = Hydraulics.JoinPush(cells, receiver, main, discharge, JoinX, null, null, total, out Vector2[] stem);
        // The main river runs east; the tributary (Q 1) arrives along the grid z, wholly across it.
        Assert.Equal(1f, stem[join].x, 3);
        Assert.Equal(0f, push[join].x, 3);
        Assert.Equal(1f, push[join].y, 3);
        foreach (int c in cells)
        {
            if (c != join)
                Assert.Equal(Vector2.zero, push[c]);
        }
        Vector2[] again = Hydraulics.JoinPush(cells, receiver, main, discharge, JoinX, null, null, total, out _);
        Assert.Equal(push, again);
        Assert.True(tributary >= 0);
    }
}
