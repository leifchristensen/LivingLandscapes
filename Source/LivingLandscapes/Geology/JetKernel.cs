using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// Where a river that enters still water lays its load (principle P27, the jet settling kernel): density exp(-x / settle) along the
/// jet axis times a Gaussian across it whose half-width is w / 2 + spreadRate x. Extracted from <c>Sediment.Jet</c> so the same
/// numbers serve the channel stage. Game-free: no RimWorld or Verse types.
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
    /// The shape of a jet profile on the map, which depends only on the mouth (cell, axis, water level) and the march's
    /// half-widths, not on the grain class: every cell of the box around the mouth that lies from half a cell behind it to
    /// <paramref name="steps"/> cells along the axis, whose <paramref name="natural"/> ground is no higher than
    /// <paramref name="level"/>, with its bin and its Gaussian across the axis of half-width
    /// <paramref name="halfWidth"/>[bin] (cells more than 3 half-widths aside are left out). A cell lies between two bins (one per cell of
    /// length along the axis) and belongs to each by how near it is, so it has an entry for both. With whole cells in the nearest bin, a
    /// slanting axis gave neighbouring bins one and two rows of cells in turn, and the bins' equal loads drew stripes across the jet.
    /// <paramref name="binSum"/>[bin] is the sum of the Gaussians (times that nearness) of the bin's cells (0 when the bin has no cell: off the map, blocked, or beyond the Gaussian cut).
    /// Compute it once per mouth and pass it to <see cref="ProfileWeights(List{ValueTuple{int, int, float}}, float[], float[], int, List{ValueTuple{int, float, float}}, out float)"/>
    /// once per class. <paramref name="blocked"/>[bin] (optional) is set where a cell of the map lies in the bin with its ground
    /// above <paramref name="level"/> and is under still water (<paramref name="underWater"/>, required with it): a floor
    /// under the water with no room. A bin with no cell for that reason differs from one that lies off the map or on land.
    /// </summary>
    public static void ProfileShape(int c, float axisX, float axisZ, float level, float[] natural, int sizeX, int sizeZ,
        float[] halfWidth, int steps, List<(int cell, int bin, float gauss)> shape, float[] binSum, bool[] blocked = null,
        System.Func<int, bool> underWater = null)
    {
        if (blocked != null && underWater == null)
            throw new System.ArgumentNullException(nameof(underWater), "a full floor is a floor of still water: the still-water mask is needed to mark one");
        float acrossX = -axisZ, acrossZ = axisX;
        int cx = c % sizeX, cz = c / sizeX;
        // A cell of the last bin lies up to steps along and 3 half-widths aside; the box must reach that distance along each
        // grid axis whatever the jet's direction (a rotation keeps the distance, so the hypotenuse bounds both grid offsets).
        float far = 3f * halfWidth[steps - 1];
        int r = Mathf.CeilToInt(Mathf.Sqrt(steps * steps + far * far));
        shape.Clear();
        System.Array.Clear(binSum, 0, steps);
        if (blocked != null)
            System.Array.Clear(blocked, 0, steps);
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
                bool high = natural[i] > level;
                if (high && blocked == null)
                    continue;
                float at = Mathf.Max(along, 0f);
                int near = (int)at;
                for (int bin = near; bin <= near + 1; bin++)
                {
                    float share = 1f - Mathf.Abs(at - bin);
                    if (share <= 0f || bin >= steps || Mathf.Abs(side) > 3f * halfWidth[bin])
                        continue;
                    if (high)
                    {
                        if (underWater(i))
                            blocked[bin] = true;
                        continue;
                    }
                    float g = share * (float)Principles.PrincipleMath.Gaussian(side, halfWidth[bin]);
                    binSum[bin] += g;
                    shape.Add((i, bin, g));
                }
            }
        }
    }

    /// <summary>
    /// Spreads one class's jet profile over the cells of a <see cref="ProfileShape"/>: each bin carries
    /// <paramref name="laid"/>[bin] of the total, divided over the bin's cells by their Gaussians. No MinWeight cut: nothing may
    /// be lost. Fills <paramref name="weights"/> (cleared first) with (cell, weight, bin) and returns the sum of the weights;
    /// <paramref name="unlaid"/> is the share of <paramref name="laid"/> in bins with no cell.
    /// </summary>
    public static float ProfileWeights(List<(int cell, int bin, float gauss)> shape, float[] binSum, float[] laid, int steps,
        List<(int cell, float weight, float d)> weights, out float unlaid)
    {
        weights.Clear();
        float sum = 0f;
        unlaid = 0f;
        for (int bin = 0; bin < steps; bin++)
            if (binSum[bin] == 0f)
                unlaid += laid[bin];
        foreach ((int i, int bin, float g) in shape)
        {
            float weight = laid[bin] * g / binSum[bin];
            weights.Add((i, weight, bin));
            sum += weight;
        }
        return sum;
    }

    /// <summary>
    /// Spreads a jet profile over map cells in one call: <see cref="ProfileShape"/> then <see cref="ProfileWeights(List{ValueTuple{int, int, float}}, float[], float[], int, List{ValueTuple{int, float, float}}, out float)"/>.
    /// Returns the sum of the weights; <paramref name="unlaid"/> is the share of <paramref name="laid"/> in bins with no cell
    /// (off the map, blocked, or beyond the Gaussian cut).
    /// </summary>
    public static float ProfileWeights(int c, float axisX, float axisZ, float level, float[] natural, int sizeX, int sizeZ,
        float[] laid, float[] halfWidth, int steps, List<(int cell, float weight, float d)> weights, out float unlaid)
    {
        var shape = new List<(int cell, int bin, float gauss)>();
        float[] binSum = new float[steps];
        ProfileShape(c, axisX, axisZ, level, natural, sizeX, sizeZ, halfWidth, steps, shape, binSum);
        return ProfileWeights(shape, binSum, laid, steps, weights, out unlaid);
    }
}
