using System;
using System.Collections.Generic;
using LivingLandscapes.Geology;
using UnityEngine;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// Layer 18: sediment moves with the water. A deposit the river drops at one cell is laid across the flow onto the floodplain and
/// on down the flow, never on ground upstream of that cell (the floodplain spread used to lay it in a circle, so gravel and sand
/// turned up 1-5 cells upstream of where the river dropped them).
/// </summary>
public class NoUpstreamSpreadTests
{
    private const int SizeX = 30, SizeZ = 15, Row = 7, Drop = 12;

    /// <summary>
    /// A straight channel along one row on flat ground (every cell under the flood surface), sand dropped at one cell only. The
    /// water runs toward +x (<paramref name="towardPlusX"/>) or toward -x. With <paramref name="useFlow"/> the flow's direction is
    /// given per cell; without it the spread takes the direction from the cell the water runs to.
    /// </summary>
    private static float[] SpreadOneDrop(bool towardPlusX, bool useFlow)
    {
        int n = SizeX * SizeZ;
        var cells = new List<int>();
        var receiver = new int[n];
        var filled = new float[n];
        var width = new float[n];
        var speed = new float[n];
        var depth = new float[n];
        Vector2[] flow = useFlow ? new Vector2[n] : null;
        for (int i = 0; i < n; i++)
        {
            receiver[i] = -1;
            width[i] = 2f;
            speed[i] = 1.2f;
            depth[i] = 1f;
            filled[i] = 1f;
        }
        for (int s = 0; s < SizeX; s++)
        {
            int x = towardPlusX ? s : SizeX - 1 - s;
            int c = Row * SizeX + x;
            cells.Add(c); // highest first: the walk order from the source
            int next = towardPlusX ? x + 1 : x - 1;
            receiver[c] = next >= 0 && next < SizeX ? Row * SizeX + next : -1;
            if (flow != null)
                flow[c] = new Vector2(towardPlusX ? 1f : -1f, 0f);
        }
        var p = new SedimentSettings { minThickness = 0f };
        var grains = new GrainLoads(p, speed, depth) { Deposit = new float[p.grains.Count][] };
        for (int k = 0; k < p.grains.Count; k++)
            grains.Deposit[k] = new float[n];
        var deposit = new float[n];
        int at = Row * SizeX + Drop;
        deposit[at] = 0.05f;
        grains.Deposit[1][at] = 0.03f; // sand
        grains.Deposit[2][at] = 0.02f; // mud, which its floods carry too
        grains.Overbank = TakenByFloods(at); // and as much mud taken over the bank there by its floods
        Sediment.Spread(cells, receiver, flow, deposit, new float[n], width, filled, filled, SizeX, SizeZ, p, new DepositLedger(p), out _,
            out _, out float[] onGround, grains: grains);
        return onGround;
    }

    /// <summary>Mud the floods took over the bank at one river cell (a creek this small holds no sand in suspension).</summary>
    private static float[][] TakenByFloods(int at)
    {
        var over = new float[3][];
        for (int k = 0; k < over.Length; k++)
            over[k] = new float[SizeX * SizeZ];
        over[2][at] = 0.05f;
        return over;
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void ADropLaysNothingUpstreamOfItself(bool towardPlusX, bool useFlow)
    {
        float[] laid = SpreadOneDrop(towardPlusX, useFlow);
        float upstream = 0f, across = 0f, downstream = 0f;
        for (int z = 0; z < SizeZ; z++)
        {
            for (int x = 0; x < SizeX; x++)
            {
                float a = laid[z * SizeX + x];
                int along = towardPlusX ? x - Drop : Drop - x; // cells down the flow from the drop
                if (along < 0)
                    upstream += a;
                else if (along == 0 && z != Row)
                    across += a;
                else if (along > 0)
                    downstream += a;
            }
        }
        Assert.True(upstream == 0f, $"up {upstream} across {across} down {downstream}");
        Assert.True(across > 0f, "the deposit spreads across the flow onto the floodplain beside the drop");
        Assert.True(downstream > 0f, "the deposit spreads on down the flow");
    }

    /// <summary>
    /// A tight bend (a meander neck): the river runs toward +x along row <c>UpperArm</c>, turns down <paramref name="apart"/> cells at x = 20 and runs back
    /// toward -x along row <c>Row</c>, so the two arms pass that far apart. Sand is dropped at x = 12 on the lower arm. The upper
    /// arm's bed beside it lies across the drop's own flow (the line through the drop rules nothing out there) and its bed is as
    /// low as the drop's, but its water surface falls 0.1 m per cell along the river, so the upper arm's water stands more than
    /// one flood stage (1 m here) above the drop's: the drop's flood water cannot rise to it, and nothing may land on it. The
    /// ground beside the drop's own bank, under the flood surface, takes its share where there is any between the arms (six cells
    /// apart; two cells apart all of it is the arms' beds, 2 cells wide). (An upper arm within one flood stage of the drop's
    /// water is not covered by the head: see the layer 18 notes.)
    /// </summary>
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 6)]
    [InlineData(true, 6)]
    public void ADropLaysNothingOnTheUpstreamArmOfABend(bool useFlow, int apart)
    {
        const int Turn = 20;
        int UpperArm = Row - apart;
        int n = SizeX * SizeZ;
        var cells = new List<int>();
        var receiver = new int[n];
        var filled = new float[n];
        var natural = new float[n];
        var width = new float[n];
        var speed = new float[n];
        var depth = new float[n];
        Vector2[] flow = useFlow ? new Vector2[n] : null;
        for (int i = 0; i < n; i++)
        {
            receiver[i] = -1;
            width[i] = 2f;
            speed[i] = 1.2f;
            depth[i] = 1f;
            filled[i] = 0.5f;
            natural[i] = 0.5f;
        }
        int PathLength = 2 * Turn + 1 + apart;
        void Add(int x, int z, int nx, int nz, Vector2 dir)
        {
            int c = z * SizeX + x;
            filled[c] = 1f + 0.1f * (PathLength - cells.Count); // the water surface falls 0.1 m per cell down the river
            cells.Add(c);
            receiver[c] = nx >= 0 && nx < SizeX ? nz * SizeX + nx : -1;
            if (flow != null)
                flow[c] = dir;
        }
        for (int x = 0; x < Turn; x++)
            Add(x, UpperArm, x + 1, UpperArm, new Vector2(1f, 0f));
        Add(Turn, UpperArm, Turn, UpperArm + 1, new Vector2(0f, 1f));
        for (int z = UpperArm + 1; z < Row; z++)
            Add(Turn, z, Turn, z + 1, new Vector2(0f, 1f));
        for (int x = Turn; x >= 0; x--)
            Add(x, Row, x - 1, Row, new Vector2(-1f, 0f));
        var p = new SedimentSettings { minThickness = 0f };
        var grains = new GrainLoads(p, speed, depth) { Deposit = new float[p.grains.Count][] };
        for (int k = 0; k < p.grains.Count; k++)
            grains.Deposit[k] = new float[n];
        var deposit = new float[n];
        int at = Row * SizeX + Drop;
        deposit[at] = 0.05f;
        grains.Deposit[1][at] = 0.03f; // sand
        grains.Deposit[2][at] = 0.02f; // mud, which its floods carry too
        grains.Overbank = TakenByFloods(at); // and as much mud taken over the bank there by its floods
        Sediment.Spread(cells, receiver, flow, deposit, new float[n], width, filled, natural, SizeX, SizeZ, p, new DepositLedger(p), out _,
            out _, out float[] laid, grains: grains);
        float upperArm = 0f, between = 0f;
        for (int x = 0; x <= Turn; x++)
            upperArm += laid[UpperArm * SizeX + x];
        for (int x = 0; x <= Drop; x++)
            between += laid[(Row - 2) * SizeX + x];
        Assert.Equal(0f, upperArm);
        if (apart > 2)
            Assert.True(between > 0f, "the ground between the arms, across the drop's flow, takes its share");
    }

    /// <summary>
    /// Hydraulic head: ground under the flood surface but holding water that stands above it (a hollow filled to its spill level
    /// higher than the drop's flood surface) cannot be reached by the drop's water, so nothing is laid there.
    /// </summary>
    [Fact]
    public void ADropLaysNothingWhereWaterStandsAboveItsFloodSurface()
    {
        int n = SizeX * SizeZ;
        var cells = new List<int>();
        var receiver = new int[n];
        var filled = new float[n];
        var natural = new float[n];
        var width = new float[n];
        var speed = new float[n];
        var depth = new float[n];
        for (int i = 0; i < n; i++)
        {
            receiver[i] = -1;
            width[i] = 2f;
            speed[i] = 1.2f;
            depth[i] = 1f;
            filled[i] = 1f;
            natural[i] = 1f;
        }
        for (int x = 0; x < SizeX; x++)
        {
            int c = Row * SizeX + x;
            cells.Add(c);
            receiver[c] = x + 1 < SizeX ? c + 1 : -1;
        }
        // A hollow on the bank just below the drop, and one within the river's width beside it: its ground is low, its water stands 100 m up (far above any flood stage).
        int hollow = (Row + 2) * SizeX + Drop + 1, inBed = (Row - 1) * SizeX + Drop;
        natural[hollow] = natural[inBed] = 0.5f;
        filled[hollow] = filled[inBed] = 101f;
        var p = new SedimentSettings { minThickness = 0f };
        var grains = new GrainLoads(p, speed, depth) { Deposit = new float[p.grains.Count][] };
        for (int k = 0; k < p.grains.Count; k++)
            grains.Deposit[k] = new float[n];
        var deposit = new float[n];
        int at = Row * SizeX + Drop;
        deposit[at] = 0.05f;
        grains.Deposit[1][at] = 0.03f; // sand
        grains.Deposit[2][at] = 0.02f; // mud, which its floods carry too
        grains.Overbank = TakenByFloods(at); // and as much mud taken over the bank there by its floods
        Sediment.Spread(cells, receiver, null, deposit, new float[n], width, filled, natural, SizeX, SizeZ, p, new DepositLedger(p), out _,
            out _, out float[] laid, grains: grains);
        Assert.Equal(0f, laid[hollow]);
        Assert.Equal(0f, laid[inBed]);
        Assert.True(laid[hollow + 1] > 0f, "the bank beside the hollow, under the flood surface, still takes its share");
    }

    [Fact]
    public void TheFloodplainLawsFloatTwinIsTheSpreadsOldKernel()
    {
        // The spread used GaussianFloat(d, reach x 0.5); it now calls FloodplainDepositFloat(d, reach, 1), which must be the same
        // float for every input (#262), and the double law within float rounding.
        foreach (float reach in new[] { 0.37f, 1f, 2.5f, 7.9f, 13.3f, 30f })
        {
            for (float d = 0f; d <= reach; d += 0.173f)
            {
                float old = Principles.PrincipleMath.GaussianFloat(d, reach * 0.5f);
                Assert.Equal(old, Principles.SedimentTransport.FloodplainDepositFloat(d, reach, 1f));
                double law = Principles.SedimentTransport.FloodplainDeposit(d, reach, 1.0);
                Assert.True(Math.Abs(law - Principles.SedimentTransport.FloodplainDepositFloat(d, reach, 1f)) < 1e-6, $"d {d}, reach {reach}");
            }
        }
    }
}
