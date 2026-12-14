using System;
using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>Where a cell lies relative to one feature region (or one river-following type's regions together).</summary>
public enum RegionZone : byte
{
    /// <summary>Not measured: between outside and rim, or farther from the region than its reach.</summary>
    None,

    /// <summary>The region acts at nearly full strength.</summary>
    Core,

    /// <summary>Across the region's edge.</summary>
    Rim,

    /// <summary>Just beyond the region, within its reach of the edge: what the core and rim are compared with.</summary>
    Outside,
}

/// <summary>
/// Game-free maths of the check "did the ground come out the way the region intends": the zones of a region from its
/// relative weight, and the three measures on them. One generic rule from a region's own causes (uplift, rock), not one
/// rule per feature type. tools/check-battery.py reads the same zones from Region_n.f32 and must agree with this file.
/// </summary>
public static class RegionExpectationMath
{
    /// <summary>A region's core: relative weight at least this.</summary>
    public const float CoreFrom = 0.8f;

    /// <summary>A region's rim: from this relative weight up to the core.</summary>
    public const float RimFrom = 0.2f;

    /// <summary>Outside a region: relative weight at most this.</summary>
    public const float OutsideUpTo = 0.1f;

    /// <summary>
    /// Each map cell's zone. <paramref name="weight"/> is the relative weight (0..1); outside cells also lie within
    /// <paramref name="reach"/> cells of the region (the cells with weight above <see cref="OutsideUpTo"/>) and, where
    /// <paramref name="others"/> is given (other instances of the same feature), outside those too.
    /// </summary>
    public static RegionZone[] Zones(float[] weight, float[] others, int sizeX, int sizeZ, float reach)
    {
        float[] distance = GridMath.DistanceTo(i => weight[i] > OutsideUpTo, sizeX, sizeZ);
        var zones = new RegionZone[weight.Length];
        for (int i = 0; i < weight.Length; i++)
        {
            if (weight[i] >= CoreFrom)
                zones[i] = RegionZone.Core;
            else if (weight[i] >= RimFrom)
                zones[i] = RegionZone.Rim;
            else if (weight[i] <= OutsideUpTo && distance[i] <= reach && (others == null || others[i] <= OutsideUpTo))
                zones[i] = RegionZone.Outside;
        }
        return zones;
    }

    /// <summary>The mean of the cells of one zone that <paramref name="include"/> accepts; NaN if there is none.</summary>
    public static float Mean(float[] values, RegionZone[] zones, RegionZone zone, Func<int, bool> include)
    {
        double sum = 0;
        int count = 0;
        for (int i = 0; i < values.Length; i++)
        {
            if (zones[i] != zone || !include(i))
                continue;
            sum += values[i];
            count++;
        }
        return count == 0 ? float.NaN : (float)(sum / count);
    }

    /// <summary>The mean of a region's core and rim cells together that <paramref name="include"/> accepts; NaN if there is none.</summary>
    public static float MeanWithin(float[] values, RegionZone[] zones, Func<int, bool> include)
    {
        double sum = 0;
        int count = 0;
        for (int i = 0; i < values.Length; i++)
        {
            if ((zones[i] != RegionZone.Core && zones[i] != RegionZone.Rim) || !include(i))
                continue;
            sum += values[i];
            count++;
        }
        return count == 0 ? float.NaN : (float)(sum / count);
    }

    /// <summary>The range of the values <paramref name="include"/> accepts (the map's relief); 0 if there is none.</summary>
    public static float Range(float[] values, Func<int, bool> include)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        for (int i = 0; i < values.Length; i++)
        {
            if (!include(i))
                continue;
            lo = Mathf.Min(lo, values[i]);
            hi = Mathf.Max(hi, values[i]);
        }
        return hi > lo ? hi - lo : 0f;
    }

    /// <summary>
    /// Core height against outside height as a share of the map's relief, turned so that positive means as intended:
    /// <paramref name="intended"/> is +1 for a region that raises the ground and -1 for one that lowers it.
    /// </summary>
    public static float UpliftContrast(float core, float outside, float relief, int intended) =>
        relief > 0f ? intended * (core - outside) / relief : float.NaN;

    /// <summary>The rim's mean slope over the steeper of core and outside; above 1 the region has a steep edge.</summary>
    public static float RimSlopeRatio(float core, float rim, float outside)
    {
        float around = Mathf.Max(core, outside);
        return float.IsNaN(core) || float.IsNaN(outside) || float.IsNaN(rim) || around <= 0f ? float.NaN : rim / around;
    }

    /// <summary>The region's mean slope (core and rim together) over the mean slope outside; above 1 it is steeper ground.</summary>
    public static float ReliefSlopeRatio(float within, float outside) =>
        float.IsNaN(within) || float.IsNaN(outside) || outside <= 0f ? float.NaN : within / outside;

    /// <summary>Mean erodibility of the bare core over that of the bare ground outside; below 1 the rock inside is harder.</summary>
    public static float RockContrast(float core, float outside) =>
        float.IsNaN(core) || float.IsNaN(outside) || outside <= 0f ? float.NaN : core / outside;

    /// <summary>
    /// The share of a river's length on the map that lies inside the half-strength edge: <paramref name="weightAt"/> gives
    /// the relative weight at a map position. A leg that several courses share (rivers below their meeting) counts once.
    /// Parts of a course beyond the map are left out; NaN if none is on the map.
    /// </summary>
    public static float PathShare(IEnumerable<IReadOnlyList<Vector2>> courses, Func<Vector2, float> weightAt, int sizeX, int sizeZ)
    {
        int total = 0, inside = 0;
        var counted = new HashSet<(Vector2, Vector2)>();
        foreach (IReadOnlyList<Vector2> course in courses)
        {
            for (int k = 1; k < course.Count; k++)
            {
                if (!counted.Add((course[k - 1], course[k])))
                    continue;
                // Equal steps of at most one cell, each judged at its middle, so every length counts alike.
                int steps = Math.Max(1, (int)Math.Ceiling((course[k] - course[k - 1]).magnitude));
                for (int s = 0; s < steps; s++)
                {
                    Vector2 v = course[k - 1] + (course[k] - course[k - 1]) * ((s + 0.5f) / steps);
                    if (v.x < 0f || v.y < 0f || v.x > sizeX - 1 || v.y > sizeZ - 1)
                        continue;
                    total++;
                    if (weightAt(v) >= FeatureShapeMath.HalfStrength)
                        inside++;
                }
            }
        }
        return total == 0 ? float.NaN : (float)inside / total;
    }
}
