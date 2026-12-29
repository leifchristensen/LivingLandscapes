using System;
using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>What a river's bed is made of and how its bars lie, where the laws leave a number open (issue #447).</summary>
public class BedFormSettings
{
    /// <summary>Grain size of the moving bed (mm): the model's sand (<see cref="SedimentSettings"/>).</summary>
    public float grainDiameter = 0.5f;

    /// <summary>How fast the bed's transport grows with the water's speed: 4 for sand, 10 for gravel (Crosato and Mosselman 2009).</summary>
    public float transportExponent = 4f;

    /// <summary>Length of alternating bars in river widths: 3 to 6 measured for free bars (Branß et al. 2023); between them, an assumption.</summary>
    public float barLengthWidths = 4.5f;

    /// <summary>Tangent of the angle loose grains rest at: how steeply the bed rises to the bank.</summary>
    public float grainFriction = 0.7f;
}

/// <summary>
/// The bed of every running channel (issue #447): flat at the river's mean depth, rising to the bank as loose grains stand, leaning
/// deep to the outside of bends (<see cref="Principles.RiverBedShape.BendDepthRatio"/>) as far as the bend is long enough for its
/// width, and broken into sandbars where the river is wide for its depth (<see cref="Principles.RiverBedShape.BarMode"/>). Lean and
/// bars move depth about inside the section; they add and take none. Laws in the real river's metres, laid over the drawn width.
/// </summary>
public class RiverBedForm
{
    private readonly ChannelGeometry geometry;
    private readonly BedFormSettings settings;
    private readonly float[] width, depth;

    /// <summary>Per cell: half width over the radius the bed has taken up (positive turns left), the lean's exponent, the bars'
    /// place along their wave (radians), their wave number (radians per cell) and the number of half waves across.</summary>
    private readonly float[] bend, lean, phase, wave, mode;

    /// <param name="cells">Channel cells, upstream before downstream.</param>
    /// <param name="main">The main cell flowing into each cell (-1: none).</param>
    /// <param name="direction">Unit flow direction per cell.</param>
    /// <param name="width">Drawn width (cells).</param>
    /// <param name="depth">Mean depth (m), without junction holes.</param>
    /// <param name="directionSteps">Cells up and down the river each direction is averaged over: a bend is measured no closer.</param>
    /// <param name="firstPhase">Where in their wave the bars of a river rising or entering at a cell begin (radians).</param>
    public RiverBedForm(List<int> cells, int[] main, Vector2[] direction, float[] width, float[] depth, int sizeX, ChannelGeometry geometry,
        float manningN, int directionSteps, BedFormSettings settings, Func<int, float> firstPhase)
    {
        this.geometry = geometry;
        this.settings = settings;
        this.width = width;
        this.depth = depth;
        int n = width.Length;
        bend = new float[n];
        lean = new float[n];
        phase = new float[n];
        wave = new float[n];
        mode = new float[n];
        double grain = settings.grainDiameter / 1000.0;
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
            double real = geometry.RealWidthOfMapWidth(width[c]), slope = geometry.GradedSlopeOfMapWidth(width[c], manningN);
            double side = Principles.RiverBedShape.SideSlopeFactor(grain, depth[c], Principles.RiverBedShape.ShieldsStress(depth[c], slope, grain));
            lean[c] = (float)(Principles.RiverBedShape.SpiralFlowFactor(depth[c], manningN) * side);
            mode[c] = (float)Principles.RiverBedShape.BarMode(real, depth[c], side, Principles.FlowResistance.DragCoefficient(depth[c], manningN), settings.transportExponent);
            wave[c] = mode[c] <= 0f ? 0f : 2f * Mathf.PI * Math.Max(1f, mode[c]) / (settings.barLengthWidths * width[c]);
            float here = turn[c] * width[c] / 2f;
            int up = main[c];
            if (up < 0)
            {
                // Nothing is known of the bends above: the bed starts level and takes up the bends below as it runs.
                phase[c] = firstPhase(c);
                continue;
            }
            float step = Step(c, up, sizeX);
            // The bed follows its bends over its adaptation length, in the same widths on the map as in the real river.
            double follow = Principles.RiverBedShape.BedAdaptationLength(real, depth[c], side) / real * width[c];
            bend[c] = follow <= 0 ? here : bend[up] + (here - bend[up]) * (float)(1 - Math.Exp(-step / follow));
            phase[c] = phase[up] + wave[c] * step;
        }
    }

    /// <summary>
    /// Water depth (m) of the channel cell <paramref name="c"/>'s section.
    /// </summary>
    /// <param name="left">Cells to the left of the centre line, looking downstream (negative: right).</param>
    /// <param name="along">Cells downstream of the channel cell.</param>
    /// <param name="distance">Distance from the centre line (cells).</param>
    /// <param name="edge">Where the water ends on this side (cells from the centre line).</param>
    public float DepthAt(int c, float left, float along, float distance, float edge)
    {
        if (edge <= 0f || distance >= edge || depth[c] <= 0f)
            return 0f;
        double across = Math.Max(-1f, Math.Min(1f, left / edge));
        double place = phase[c] + wave[c] * along;
        // Between two whole numbers of bars the bed is part of each.
        int low = (int)Math.Floor(mode[c]);
        double share = mode[c] - low;
        double bars = (1 - share) * Principles.RiverBedShape.BarDepthRatio(place, across, low) + share * Principles.RiverBedShape.BarDepthRatio(place, across, low + 1);
        double flat = depth[c] * Principles.RiverBedShape.BendDepthRatio(across, bend[c], lean[c]) * bars;
        double fromBank = (edge - distance) * geometry.RealWidthOfMapWidth(width[c]) / Math.Max(width[c], 1e-3f);
        return (float)(flat * Principles.RiverBedShape.BankDepthRatio(fromBank, depth[c], settings.grainFriction));
    }

    /// <summary>Half the river's width over the radius of the bend its bed has taken up at a cell; positive turns left. For checks.</summary>
    public float BendAt(int c) => bend[c];

    private static float Step(int a, int b, int sizeX) => a % sizeX != b % sizeX && a / sizeX != b / sizeX ? 1.41421356f : 1f;
}
