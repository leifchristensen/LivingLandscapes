using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace LivingLandscapes.Geology;

/// <summary>
/// Stage 3, channel shape: what the water looks like where it runs. Width and depth from discharge (hydraulic geometry) and
/// stream power, nudged by the channel regimes the place matches, roughened by noise; flow directions; the valley floor
/// around each channel; basins a world river runs into are silted up so it crosses them as a channel.
/// </summary>
public static partial class TerrainChannels
{
    /// <summary>
    /// Closed hollows the world river runs into are filled with its load up to a few channel depths below their spill level
    /// (<see cref="TerrainChannelSettings.riverInfillDepths"/>). Returns the number of cells raised.
    /// </summary>
    private static int InfillRiverHollows(float[] height, float[] filled, List<int> cells, bool[] world, float[] depth, int sizeX, int sizeZ,
        TerrainChannelSettings p, bool[] sea = null)
    {
        int n = height.Length;
        // The sea is no closed hollow: it is the base level the river ends in, and its floor is the coast's and the rivers' deposits'. Before,
        // a world river whose course reached into the sea made the whole sea one "hollow" and raised its entire floor to one level a
        // few channel depths below the surface, so no deep water and no delta fan was left on the map.
        GridMath.LabelRegions(i => (sea == null || !sea[i]) && filled[i] - height[i] > 1e-4f, sizeX, sizeZ, out int[] labels);
        var riverDepth = new Dictionary<int, float>();
        foreach (int c in cells)
        {
            if (labels[c] >= 0 && world[c])
                riverDepth[labels[c]] = Mathf.Max(riverDepth.TryGetValue(labels[c], out float d) ? d : 0f, depth[c]);
        }
        int raised = 0;
        for (int i = 0; i < n; i++)
        {
            if (labels[i] < 0 || !riverDepth.TryGetValue(labels[i], out float d))
                continue;
            float floor = filled[i] - Mathf.Max(d, p.minDepth) * p.riverInfillDepths;
            if (height[i] < floor)
            {
                height[i] = floor;
                raised++;
            }
        }
        return raised;
    }

    /// <summary>
    /// Width and depth of each channel cell from its discharge, stream power and noise, nudged by the channel regimes
    /// its data matches (Docs/WATER-AUDIT.md, step 4). Fields: Discharge (log10), Slope (water drop per cell over a few
    /// cells), BankStrength (rock strength 0..1), Confinement (valley floor width over channel width). Returns the bank
    /// noise amplitude per cell and counts the dominant regime per cell for the log.
    /// </summary>
    private static float[] Shape(List<int> cells, float[] natural, float[] filled, float[] rockStrength, int[] receiver, float[] discharge,
        float dischargeScale,
        Vector2[] direction, int sizeX, int sizeZ, WaterRegimeDef water, TerrainChannelSettings p, float[] width, float[] depth,
        float[] spread, bool[] moving, float[] power, float[] deposition, Dictionary<string, int> regimes, float[] sinuosity, float[] valley,
        float[] seepCapacity)
    {
        // Slope over a few cells downstream (single D8 steps across filled flats are nearly zero).
        var slope = new float[cells.Count];
        for (int k = 0; k < cells.Count; k++)
            slope[k] = Hydraulics.ReachSlope(cells[k], receiver, filled, sizeX);
        var sorted = (float[])slope.Clone();
        System.Array.Sort(sorted);
        float reference = Mathf.Max(sorted[sorted.Length / 2], 1e-4f);
        // Discharge a seep carries at the median slope: what would fill a channel seepCapacityWidth cells wide.
        float seepAtReference = Principles.HydraulicGeometry.DischargeForWidthFloat(p.seepCapacityWidth, p.widthPerSqrtDischarge);

        var bankAmplitude = new float[natural.Length];
        var widthNoise = new Perlin(1.0 / p.widthNoiseWavelength, 2.0, 0.5, 2, Rand.Int, QualityMode.Medium);
        var depthNoise = new Perlin(1.0 / p.depthNoiseWavelength, 2.0, 0.5, 2, Rand.Int, QualityMode.Medium);
        var fields = new Dictionary<string, float>();
        for (int k = 0; k < cells.Count; k++)
        {
            int c = cells[k], x = c % sizeX, z = c / sizeX;
            float q = discharge[c] * dischargeScale;
            // The seep carries what the saturated ground can; the channel carries the rest, so it begins narrow.
            float seep = seepAtReference * p.seepSlopeFactor.ClampToRange(Mathf.Pow(reference / Mathf.Max(slope[k], 1e-6f), p.seepSlopeExponent));
            seepCapacity[c] = seep;
            // P3 width. The seep is taken off and the coefficient applied here in float, as before: the double law with them
            // inside rounds differently in the last digit (#262) and would move cells.
            float baseWidth = Mathf.Max(p.minWidth,
                p.widthPerSqrtDischarge * (float)Principles.HydraulicGeometry.Width(Mathf.Max(0f, q - seep), seepLoss: 0.0, widthPerSqrtDischarge: 1.0));
            fields["Discharge"] = Mathf.Log10(q);
            fields["Slope"] = slope[k];
            fields["BankStrength"] = rockStrength != null ? rockStrength[c] : 0.5f;
            float floor = ValleyFloor(natural, filled[c], c, direction[c], baseWidth, sizeX, sizeZ, p);
            fields["Confinement"] = floor / baseWidth;
            valley[c] = floor;
            ChannelNudges nudge = WaterRegimes.Nudges(fields, water, out ChannelRegimeDef dominant);
            string key = dominant?.defName ?? "none";
            regimes[key] = regimes.TryGetValue(key, out int count) ? count + 1 : 1;

            // Moving where the water exceeds the seep (nudged like the width), decided without noise so a channel near
            // its head does not flicker between running and seeping.
            moving[c] = q * nudge.width * nudge.width > seep;
            // With the shared hydraulics, water that has just outrun the seep emerges as a stream as wide as the seep it came from
            // (continuity at the spring), so a headwater begins 2-3 cells wide instead of 1-2.
            float floorWidth = moving[c] ? Mathf.Max(p.minWidth, p.seepCapacityWidth) : p.minWidth;
            width[c] = Mathf.Max(floorWidth, baseWidth * nudge.width
                                             * (1f + p.widthNoise * nudge.widthNoise * (float)widthNoise.GetValue(x, 0.0, z)));
            // P3 depth with stream-power scour: the real depth of the real river this channel is drawn from (issue 388, owner
            // 2026-12-24), deeper on steep reaches and shallower on flat ones.
            float scour = (float)Principles.HydraulicGeometry.ScourAdjustedDepth(depth: 1.0, slope: Mathf.Max(slope[k], 1e-6f) / reference,
                referenceSlope: 1.0, p.scourExponent, p.scourRange.min, p.scourRange.max);
            depth[c] = Mathf.Max(p.minDepth, p.Geometry.Depth(q) * scour * nudge.depth
                                             * (1f + Mathf.Clamp(p.depthNoise * nudge.depthNoise, 0f, 0.9f) * (float)depthNoise.GetValue(x, 0.0, z)));
            bankAmplitude[c] = Mathf.Clamp(p.bankNoise * nudge.bankNoise, 0f, 0.8f);
            spread[c] = nudge.spread;
            sinuosity[c] = nudge.sinuosity;
            deposition[c] = nudge.deposition;
            // Stream power per unit width: the flow's capacity to carry sediment. The real river's water passes through the drawn
            // width (issue 388), so a river drawn narrower than it is carries that much more through each cell.
            power[c] = q * Mathf.Max(slope[k], 0f) / Mathf.Max(width[c], 1f) * p.Geometry.Shortening(q);
        }
        return bankAmplitude;
    }

    /// <summary>
    /// Width (cells) of the valley floor across a channel cell: ground no higher than the water surface plus
    /// <see cref="TerrainChannelSettings.valleyFloorHeight"/>, measured both ways across the flow, up to
    /// <see cref="TerrainChannelSettings.maxConfinementWidths"/> channel widths each side.
    /// </summary>
    private static float ValleyFloor(float[] natural, float level, int c, Vector2 direction, float width, int sizeX, int sizeZ, TerrainChannelSettings p)
    {
        var across = new Vector2(-direction.y, direction.x);
        if (across == Vector2.zero)
            return width;
        float limit = Mathf.Max(width, 2f) * p.maxConfinementWidths, floor = 1f;
        var start = new Vector2(c % sizeX + 0.5f, c / sizeX + 0.5f);
        foreach (float sign in new[] { -1f, 1f })
        {
            for (float t = 1f; t <= limit; t += 1f)
            {
                Vector2 v = start + across * (sign * t);
                int x = (int)v.x, z = (int)v.y;
                if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ || natural[z * sizeX + x] > level + p.valleyFloorHeight)
                    break;
                floor += 1f;
            }
        }
        return floor;
    }
}
