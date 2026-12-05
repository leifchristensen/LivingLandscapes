using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// Where a river that enters still water lays its load (principle P27, the jet settling kernel): density exp(-x / settle) along the
/// jet axis times a Gaussian across it whose half-width is w / 2 + spreadRate x. Extracted from <c>Sediment.Jet</c> so the same
/// numbers serve the channel stage and the sea fill (<see cref="SeaFill"/>). Game-free: no RimWorld or Verse types.
/// </summary>
public static class JetKernel
{
    /// <summary>Weights below this are dropped (the kernel's tail is not worth a cell).</summary>
    public const float MinWeight = 1e-4f;

    /// <summary>
    /// Fills <paramref name="weights"/> (cleared first) with (cell, weight, distance along the axis) for every cell of the box
    /// around <paramref name="c"/> that lies from half a cell behind the mouth to <paramref name="reach"/> cells along the axis,
    /// whose <paramref name="natural"/> ground is no higher than <paramref name="level"/> (pass +infinity for no such filter) and
    /// whose weight reaches <see cref="MinWeight"/>. Returns the sum of the weights. The kernel is not normalised.
    /// </summary>
    public static float Weights(int c, float axisX, float axisZ, float w, float level, float[] natural, int sizeX, int sizeZ,
        float settle, float reach, float spreadRate, List<(int cell, float weight, float d)> weights)
    {
        // The across direction is the axis turned a quarter turn: (-axisZ, axisX).
        float acrossX = -axisZ, acrossZ = axisX;
        int cx = c % sizeX, cz = c / sizeX, r = Mathf.CeilToInt(reach);
        weights.Clear();
        float sum = 0f;
        for (int dz = -r; dz <= r; dz++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ)
                    continue;
                float along = dx * axisX + dz * axisZ, side = dx * acrossX + dz * acrossZ;
                if (along < -0.5f || along > reach)
                    continue;
                int i = z * sizeX + x;
                if (natural[i] > level)
                    continue;
                float weight = (float)Principles.SedimentTransport.JetDeposit(Mathf.Max(along, 0f), side, w, settle, spreadRate);
                if (weight < MinWeight)
                    continue;
                weights.Add((i, weight, Mathf.Max(along, 0f)));
                sum += weight;
            }
        }
        return sum;
    }

    /// <summary>
    /// Spreads a jet profile over map cells: the same box loop and along/side arithmetic as <see cref="Weights"/>, but the
    /// deposit is laid out in <paramref name="steps"/> bins along the axis (bin = round(along)), each bin carrying
    /// <paramref name="laid"/>[bin] of the total, spread across the bin's cells by a Gaussian of half-width
    /// <paramref name="halfWidth"/>[bin]. No MinWeight cut: nothing may be lost. Returns the sum of the weights;
    /// <paramref name="unlaid"/> is the share of <paramref name="laid"/> in bins with no cell (off the map, blocked, or
    /// beyond the Gaussian cut).
    /// </summary>
    public static float ProfileWeights(int c, float axisX, float axisZ, float level, float[] natural, int sizeX, int sizeZ,
        float[] laid, float[] halfWidth, int steps, List<(int cell, float weight, float d)> weights, out float unlaid)
    {
        float acrossX = -axisZ, acrossZ = axisX;
        int cx = c % sizeX, cz = c / sizeX;
        int r = Mathf.CeilToInt(Mathf.Max(steps, 3f * halfWidth[steps - 1]));
        weights.Clear();
        float[] binSum = new float[steps];
        for (int dz = -r; dz <= r; dz++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ)
                    continue;
                float along = dx * axisX + dz * axisZ, side = dx * acrossX + dz * acrossZ;
                if (along < -0.5f)
                    continue;
                int i = z * sizeX + x;
                if (natural[i] > level)
                    continue;
                int bin = Mathf.Max(Mathf.RoundToInt(along), 0);
                if (bin >= steps)
                    continue;
                if (Mathf.Abs(side) > 3f * halfWidth[bin])
                    continue;
                binSum[bin] += (float)Principles.PrincipleMath.Gaussian(side, halfWidth[bin]);
            }
        }
        float sum = 0f;
        unlaid = 0f;
        for (int bin = 0; bin < steps; bin++)
        {
            if (binSum[bin] == 0f)
            {
                unlaid += laid[bin];
                continue;
            }
            for (int dz = -r; dz <= r; dz++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ)
                        continue;
                    float along = dx * axisX + dz * axisZ, side = dx * acrossX + dz * acrossZ;
                    if (along < -0.5f)
                        continue;
                    int i = z * sizeX + x;
                    if (natural[i] > level)
                        continue;
                    int b = Mathf.Max(Mathf.RoundToInt(along), 0);
                    if (b != bin)
                        continue;
                    if (Mathf.Abs(side) > 3f * halfWidth[bin])
                        continue;
                    float g = (float)Principles.PrincipleMath.Gaussian(side, halfWidth[bin]);
                    float weight = laid[bin] * g / binSum[bin];
                    weights.Add((i, weight, bin));
                    sum += weight;
                }
            }
        }
        return sum;
    }
}
