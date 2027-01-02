using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// One account of the water of every river cell (issue 275, owner 2026-12-31): its flow is its width times its depth times its speed. The
/// width is the river's own (hydraulic geometry); the depth is what the flow needs on the fall of its surface
/// (<see cref="ChannelGeometry.DepthForFlow"/>), no deeper than the river's size gives, which is the depth it runs at when it is
/// about full to its banks; the speed is what is left. Before, the depth came from the river's size alone and the speed from depth and
/// slope, so a river on a steep stretch ran with more water than it has. Solved once the widths are final. Game-free.
/// </summary>
public sealed class RiverFlow
{
    /// <summary>Per river cell, the real river's water per metre of its width (m^2 / s); 0 where no river runs (seeps, land).</summary>
    public readonly float[] PerWidth;

    /// <summary>Per river cell, the real river's water (m^3 / s); 0 where no river runs.</summary>
    public readonly float[] Water;

    /// <summary>Per river cell, the depth (m) the river's size gives at its width, running full: the water stands no deeper.</summary>
    public readonly float[] FullDepth;

    /// <summary>Per river cell, the depth (m) its own water takes, before the least depth the map draws (<see cref="OwnDepthOn"/>): what it carries sand with.</summary>
    public readonly float[] OwnDepth;

    private readonly float minDepth;
    private readonly ChannelGeometry geometry;

    private RiverFlow(int n, ChannelGeometry geometry, float minDepth)
    {
        PerWidth = new float[n];
        Water = new float[n];
        FullDepth = new float[n];
        OwnDepth = new float[n];
        this.geometry = geometry;
        this.minDepth = minDepth;
    }

    /// <summary>
    /// The flow of the river cells <paramref name="cells"/>; <paramref name="depth"/> holds the depth each river's size gives and is set to
    /// the depth its flow takes.
    /// </summary>
    /// <param name="carried">Water each cell carries after its losses (relative; times <paramref name="dischargeScale"/> model units).</param>
    /// <param name="seepCapacity">Water that moves through the ground there and is no river (model units).</param>
    /// <param name="width">Final width of each cell (cells).</param>
    /// <param name="geometry">What size of real river each channel is drawn from.</param>
    /// <param name="minDepth">Least depth (m) a channel is given.</param>
    public static RiverFlow Solve(List<int> cells, int[] receiver, float[] filled, float[] carried, float dischargeScale, float[] seepCapacity,
        float[] width, float[] depth, int sizeX, ChannelGeometry geometry, float minDepth)
    {
        var flow = new RiverFlow(filled.Length, geometry, minDepth);
        foreach (int c in cells)
        {
            float across = geometry.RealWidthOfMapWidth(width[c]), water = Mathf.Max(0f, carried[c] * dischargeScale - seepCapacity[c]);
            if (across <= 0f || water <= 0f)
                continue;
            flow.Water[c] = geometry.FlowOfRealWidth(geometry.RealWidth(water));
            flow.PerWidth[c] = flow.Water[c] / across;
            flow.FullDepth[c] = depth[c];
            flow.OwnDepth[c] = flow.OwnDepthOn(c, Hydraulics.ReachSlope(c, receiver, filled, sizeX));
            depth[c] = Mathf.Max(minDepth, flow.OwnDepth[c]);
        }
        return flow;
    }

    /// <summary>
    /// The water the ground takes of what a channel cell collects. Above a stream's start all of it moves through the saturated ground (a
    /// seep). Once the water has come up as a stream the ground takes no more (issue 391, owner 2026-12-31): what still moves under a valley
    /// floor is its section x how easily the ground lets water through x its fall (Darcy's law, as Ward and others 2019 use it, Hydrology and Earth
    /// System Sciences 23, 5199, equation 2, read as far as section 4.1), worked out here at some litres a second for common gravels, and is left out.
    /// What a stream leaks into dry ground along its way is a loss of its own (<see cref="Principles.WaterBalance.TransmissionLossFloat"/>).
    /// </summary>
    /// <param name="water">Water collected at the cell.</param>
    /// <param name="seepCapacity">Water that must be exceeded for a stream to begin there.</param>
    /// <param name="runsAbove">Whether a stream already runs into the cell.</param>
    public static float TakenByGround(float water, float seepCapacity, bool runsAbove) => runsAbove || water > seepCapacity ? 0f : seepCapacity;

    /// <summary>A stream that runs at cell <paramref name="c"/> runs on in the cell it drains to and, where it divides, in the first cell of its side arm.</summary>
    public static void RunsOn(int c, int[] receiver, int[] secondary, bool[] moving)
    {
        if (!moving[c])
            return;
        if (receiver[c] >= 0)
            moving[receiver[c]] = true;
        if (secondary != null && secondary[c] >= 0)
            moving[secondary[c]] = true;
    }

    /// <summary>The depth (m) the water of river cell <paramref name="c"/> takes where its surface falls <paramref name="slope"/>.</summary>
    public float DepthOn(int c, float slope) => Mathf.Max(minDepth, OwnDepthOn(c, slope));

    /// <summary>
    /// <see cref="DepthOn"/> before the least depth the map draws. A trickle on a steep slope is a few centimetres deep and quick; drawn
    /// deeper it is slower, but it still carries sand as the trickle it is.
    /// </summary>
    public float OwnDepthOn(int c, float slope) =>
        Mathf.Min(FullDepth[c], geometry.DepthForFlow(PerWidth[c], slope));

    /// <summary>The depth (m) river cell <paramref name="c"/> carries its sand at: as drawn, or its own where only the map's least depth draws it deeper.</summary>
    public float CarryingDepth(int c, float drawn) => PerWidth[c] > 0f && drawn <= minDepth ? OwnDepth[c] : drawn;

    /// <summary>How rough the rivers' beds are at this depth (m).</summary>
    public float Roughness(float depth) => geometry.Roughness(depth);

    /// <summary>The speed (m / s) of river cell <paramref name="c"/>'s own water at this depth.</summary>
    public float SpeedAt(int c, float depth) => PerWidth[c] / Mathf.Max(depth, 0.01f);

    /// <summary>
    /// The depth (m) of a river of this discharge (model units) at its own width on this slope: for the routing, which decides where a river
    /// divides before the channels have their widths.
    /// </summary>
    public static float DepthOnSlope(float discharge, float slope, ChannelGeometry geometry)
    {
        float width = geometry.RealWidth(Mathf.Max(discharge, 0f)), full = geometry.Depth(Mathf.Max(discharge, 0f));
        return width <= 0f ? full : Mathf.Min(full, geometry.DepthForFlow(geometry.FlowOfRealWidth(width) / width, slope));
    }
}
