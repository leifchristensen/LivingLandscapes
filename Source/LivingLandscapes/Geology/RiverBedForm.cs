using System;
using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// The bed of every running channel (issue #447): flat at the river's mean depth, rising to the bank as loose grains stand, leaning
/// deep to the outside of bends (<see cref="Principles.RiverBedShape.BendDepthRatio"/>) as far as the bend is long enough for its
/// width. The lean moves depth about inside the section; it adds and takes none. Laws in the real river's metres, laid over the
/// drawn width. No sandbars are drawn. A river
/// wide enough gets the bed its moving water and sand leave instead (<see cref="RiverBedFlow"/>, issue #446); this section stays under narrower ones.
/// </summary>
public class RiverBedForm
{
    private readonly ChannelGeometry geometry;
    /// <summary>Tangent of the angle the bed's loose grains rest at: how steeply the bed rises to the bank.</summary>
    private static readonly float GrainFriction = (float)Math.Tan(Principles.SlopeStability.ReposeAngleDegrees * Math.PI / 180.0);
    private readonly float[] width, depth;

    /// <summary>Per cell: half width over the radius the bed has taken up (positive turns left), and the lean's exponent.</summary>
    private readonly float[] bend, lean;

    /// <param name="cells">Channel cells, upstream before downstream.</param>
    /// <param name="main">The main cell flowing into each cell (-1: none).</param>
    /// <param name="direction">Unit flow direction per cell.</param>
    /// <param name="width">Drawn width (cells).</param>
    /// <param name="depth">Mean depth (m), without junction holes.</param>
    /// <param name="directionSteps">Cells up and down the river each direction is averaged over: a bend is measured no closer.</param>
    /// <param name="grainMillimetres">Grain size of the moving bed (mm): the sediment step's sand, in every river.</param>
    public RiverBedForm(List<int> cells, int[] main, Vector2[] direction, float[] width, float[] depth, int sizeX, ChannelGeometry geometry,
        int directionSteps, float grainMillimetres)
    {
        this.geometry = geometry;
        this.width = width;
        this.depth = depth;
        int n = width.Length;
        bend = new float[n];
        lean = new float[n];
        double grain = grainMillimetres / 1000.0;
        // How much the river turns at each cell (radians per cell), measured over its own width; found going up from the cell, so
        // it belongs to the middle of that reach.
        var turn = new float[n];
        foreach (int c in cells)
        {
            int half = Math.Max(directionSteps, (int)Math.Round(width[c] / 2)), up = c, middle = c;
            float length = 0f;
            for (int k = 0; k < 2 * half && main[up] >= 0; k++)
            {
                length += Step(up, main[up], sizeX);
                up = main[up];
                if (k < half)
                    middle = up;
            }
            if (length > 0f)
                turn[middle] = (float)Math.Atan2(direction[up].x * direction[c].y - direction[up].y * direction[c].x,
                    direction[up].x * direction[c].x + direction[up].y * direction[c].y) / length;
        }
        foreach (int c in cells)
        {
            if (width[c] <= 0f || depth[c] <= 0f)
                continue;
            double real = geometry.RealWidthOfMapWidth(width[c]), slope = geometry.GradedSlopeOfMapWidth(width[c]);
            double side = Principles.RiverBedShape.SideSlopeFactor(grain, depth[c], Principles.RiverBedShape.ShieldsStress(depth[c], slope, grain));
            lean[c] = (float)(Principles.RiverBedShape.SpiralFlowFactor(depth[c], geometry.Roughness(depth[c])) * side);
            float here = turn[c] * width[c] / 2f;
            int up = main[c];
            if (up < 0)
            {
                // Nothing is known of the bends above: the bed starts level and takes up the bends below as it runs.
                continue;
            }
            float step = Step(c, up, sizeX);
            // The bed follows its bends over its adaptation length, in the same widths on the map as in the real river.
            double follow = Principles.RiverBedShape.BedAdaptationLength(real, depth[c], side) / real * width[c];
            bend[c] = follow <= 0 ? here : bend[up] + (here - bend[up]) * (float)(1 - Math.Exp(-step / follow));
        }
    }

    /// <summary>
    /// Water depth (m) of the channel cell <paramref name="c"/>'s section.
    /// </summary>
    /// <param name="left">Cells to the left of the centre line, looking downstream (negative: right).</param>
    /// <param name="distance">Distance from the centre line (cells).</param>
    /// <param name="edge">Where the water ends on this side (cells from the centre line).</param>
    public float DepthAt(int c, float left, float distance, float edge)
    {
        if (edge <= 0f || distance >= edge || depth[c] <= 0f)
            return 0f;
        float across = Math.Max(-1f, Math.Min(1f, left / edge));
        float flat = depth[c] * Principles.RiverBedShape.BendDepthRatioFloat(across, bend[c], lean[c]);
        return flat * BankRatio(geometry, edge - distance, width[c], depth[c]);
    }

    /// <summary>Water depth (m) of a straight section: a flat bed that rises to its banks as loose grains rest.</summary>
    /// <param name="width">Drawn width (cells); <paramref name="depth"/>: depth of the flat bed (m).</param>
    /// <param name="distance">Distance from the centre line, and <paramref name="edge"/>, where the water ends (cells).</param>
    public static float StraightDepth(ChannelGeometry geometry, float width, float depth, float distance, float edge) =>
        distance >= edge ? 0f : depth * BankRatio(geometry, edge - distance, width, depth);

    /// <summary>Depth over that of the flat bed, by the cells from the water's edge in the real river's metres.</summary>
    private static float BankRatio(ChannelGeometry geometry, float fromEdge, float width, float depth) => Principles.RiverBedShape.BankDepthRatioFloat(
        fromEdge * geometry.RealWidthOfMapWidth(width) / Math.Max(width, 1e-3f), depth, GrainFriction);

    /// <summary>Half the river's width over the radius of the bend its bed has taken up at a cell; positive turns left. For checks.</summary>
    public float BendAt(int c) => bend[c];

    /// <summary>
    /// A river is followed by its water: where it divides and the arm that leaves it takes most of the water, that arm is the river, and what goes on
    /// along the old line is the side arm. (Where two rivers join, <paramref name="main"/> follows the most water already.)
    /// </summary>
    /// <param name="branchFrom">For the first cell of an arm: the cell it leaves (-1: no such cell).</param>
    /// <param name="branchShare">Share of a cell's water that leaves by the arm.</param>
    /// <param name="flow">Water in each cell (m^3 / s).</param>
    /// <param name="stem">The cell the river comes from, per cell; <paramref name="on"/>: the cell it goes on to.</param>
    internal static void FollowTheWater(List<int> cells, int[] main, int[] receiver, int[] branchFrom, float[] branchShare, float[] flow, out int[] stem, out int[] on)
    {
        stem = (int[])main.Clone();
        on = (int[])receiver.Clone();
        if (branchFrom == null || branchShare == null)
            return;
        foreach (int c in cells)
        {
            int from = branchFrom[c];
            if (from < 0 || branchShare[from] <= 0.5f || (main[c] >= 0 && flow[main[c]] >= branchShare[from] * flow[from]))
                continue;
            int old = receiver[from];
            if (old >= 0 && stem[old] == from)
                stem[old] = -1;
            stem[c] = from;
            on[from] = c;
        }
    }

    /// <summary>
    /// Where the lesser part of a dividing river's water goes, once the river has been followed by its water (<see cref="FollowTheWater"/>): the arm
    /// that leaves it, or the old line where the arm took most of the water.
    /// </summary>
    /// <param name="side">That way's first cell, per cell (-1: the river does not divide there); <paramref name="sideShare"/>: its share of the water.</param>
    internal static void SideArms(List<int> cells, int[] receiver, int[] on, int[] branchFrom, float[] branchShare, out int[] side, out float[] sideShare)
    {
        side = new int[on.Length];
        sideShare = new float[on.Length];
        Array.Fill(side, -1);
        if (branchFrom == null || branchShare == null)
            return;
        foreach (int c in cells)
        {
            int from = branchFrom[c];
            if (from < 0 || branchShare[from] <= 0f)
                continue;
            bool river = on[from] == c;
            side[from] = river ? receiver[from] : c;
            sideShare[from] = river ? 1f - branchShare[from] : branchShare[from];
        }
    }

    /// <summary>
    /// The last cell down the channel that lies as near to cell <paramref name="i"/> as its own channel cell <paramref name="c"/> does: beside a fall
    /// the water has run down already. The owner is chosen by distance over the channel's width, so a wider section above a fall would else hold
    /// its water up beside the lower. A channel's own cells keep their own level, also where they carry too little water to run (a branch's
    /// last cell, handed over to the river just above a fall). Not past a cell whose water leaves the cut bed clear of it: that is
    /// the fall itself.
    /// </summary>
    /// <param name="cut">The bed of cell <paramref name="i"/> as the water of <paramref name="c"/> cuts it.</param>
    internal static int LowestAsNear(int c, int i, float cut, int[] receiver, bool[] moving, int[] planOf, float[] filled, float[] depth, int sizeX)
    {
        if (planOf[i] >= 0)
            return c;
        int near = Apart(c, i, sizeX);
        for (int next = receiver[c]; next >= 0 && moving[next] && planOf[next] == planOf[c] && Apart(next, i, sizeX) <= near; next = receiver[c])
        {
            if (cut > filled[next] + depth[next])
                break;
            c = next;
            near = Apart(c, i, sizeX);
        }
        return c;
    }

    /// <summary>The distance between two cells, squared (cells).</summary>
    internal static int Apart(int a, int b, int sizeX)
    {
        int dx = a % sizeX - b % sizeX, dz = a / sizeX - b / sizeX;
        return dx * dx + dz * dz;
    }

    /// <summary>The river each channel cell belongs to, named by its first cell: a cell carries on the river of the main cell flowing into it, so
    /// a side stream ends where it joins and both arms of a divided river stay one river.</summary>
    /// <param name="cells">Channel cells, upstream before downstream.</param>
    /// <param name="main">The main cell flowing into each cell (-1: none).</param>
    internal static int[] RiverOf(List<int> cells, int[] main, int count)
    {
        var river = new int[count];
        foreach (int c in cells)
            river[c] = main[c] >= 0 ? river[main[c]] : c;
        return river;
    }

    private static float Step(int a, int b, int sizeX) => a % sizeX != b % sizeX && a / sizeX != b / sizeX ? 1.41421356f : 1f;
}
