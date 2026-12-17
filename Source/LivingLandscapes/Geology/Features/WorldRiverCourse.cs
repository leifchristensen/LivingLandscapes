using System;
using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// The centre line of a world river's band, drawn from world facts only, before any ground exists (design PHASE2-DESIGN.md
/// 4.2). Each leg (an entry to the river centre, the river centre to the exit on the map window) is bent the way vanilla bends
/// its rivers (<c>TileMutatorWorker_River.GetDisplacedPoint</c>): an offset across the leg of amplitude x 4t(1-t) x noise
/// sampled along the leg, so the ends stay where the world puts them. A bend tighter than a channel can turn
/// (<see cref="Principles.FlowMomentum.MinBendRadius"/>) halves the leg's amplitude until it is not. Game-free: the noise is
/// passed in. All lengths in map cells.
/// </summary>
public static class WorldRiverCourse
{
    /// <summary>Vanilla's bend amplitude (map cells) and wavelength factor (6 / the river's vanilla width).</summary>
    public const float VanillaAmplitude = 40f, VanillaWidthFactor = 6f;

    /// <summary>Vanilla's bend noise (<c>TileMutatorWorker_River.GetCurveFrequency</c>): Perlin frequency, two octaves, persistence 1.</summary>
    public const double VanillaFrequency = 0.007;

    /// <summary>A channel bends no tighter than this many of its widths (owner decision 12a-4).</summary>
    public const double BendRadiusWidths = 2.5;

    /// <summary>How many times a leg's amplitude is halved before it is drawn straight (design 4.2).</summary>
    public const int MaxHalvings = 10;

    /// <summary>
    /// One leg bent: points one map cell apart from <paramref name="from"/> to <paramref name="to"/> (both kept exactly).
    /// </summary>
    /// <param name="widthOnMap">Vanilla's map width of the river (sets the bend wavelength, as vanilla).</param>
    /// <param name="channelWidth">The river's planned channel width (map cells): the tightest-bend law's width.</param>
    /// <param name="noise">The bend noise at a sample coordinate (vanilla: Perlin, frequency 0.007, two octaves), about -1..1.</param>
    /// <param name="halvings">How often the amplitude was halved; <see cref="MaxHalvings"/> + 1 when the leg was drawn straight.</param>
    /// <param name="onMap">
    /// Whether a point lies on the map. A leg's ends are where the world map has the river cross the map's edge (or meet), so
    /// no point between them may leave the map: a leg that would is bent less, as a leg that bends too tightly is. Null: no test.
    /// </param>
    /// <param name="endReach">Points this close (map cells) to either end are not tested by <paramref name="onMap"/>: the ends
    /// lie on the model's cell centres, which can sit up to one model cell beyond the map's edge.</param>
    /// <param name="reason">Which check reduced the leg ("bend radius", "map edge" or both); null when it was not reduced.</param>
    public static List<Vector2> Bend(Vector2 from, Vector2 to, float widthOnMap, float channelWidth, Func<float, float> noise,
        out int halvings, out string reason, float amplitude = VanillaAmplitude, Func<Vector2, bool> onMap = null, float endReach = 0f)
    {
        double rMin = Principles.FlowMomentum.MinBendRadius(channelWidth, BendRadiusWidths);
        bool tight = false, off = false;
        for (halvings = 0; halvings <= MaxHalvings; halvings++)
        {
            List<Vector2> line = Displaced(from, to, widthOnMap, noise, amplitude);
            bool tooTight = TightestRadius(line) < rMin;
            bool leaves = onMap != null && !StaysOn(line, onMap, endReach);
            if (!tooTight && !leaves)
            {
                reason = Reason(tight, off);
                return line;
            }
            tight |= tooTight;
            off |= leaves;
            amplitude *= 0.5f;
        }
        reason = Reason(tight, off);
        return Displaced(from, to, widthOnMap, noise, 0f);
    }

    private static string Reason(bool tight, bool off) =>
        tight && off ? "bend radius and map edge" : tight ? "bend radius" : off ? "map edge" : null;

    /// <summary>Vanilla's displacement along a straight leg, sampled one map cell apart.</summary>
    public static List<Vector2> Displaced(Vector2 from, Vector2 to, float widthOnMap, Func<float, float> noise, float amplitude)
    {
        Vector2 d = to - from;
        float length = d.magnitude;
        int n = Math.Max(1, (int)Math.Ceiling(length));
        var normal = length > 1e-6f ? new Vector2(-d.y / length, d.x / length) : Vector2.zero;
        float factor = VanillaWidthFactor / Math.Max(widthOnMap, 1e-3f);
        var line = new List<Vector2>(n + 1) { from };
        for (int k = 1; k < n; k++)
        {
            float t = (float)k / n;
            float hump = 4f * t * (1f - t);
            line.Add(from + d * t + normal * (amplitude * hump * noise(t * length * factor)));
        }
        line.Add(to);
        return line;
    }

    /// <summary>
    /// Whether every interior point of a line passes the test, leaving out points within <paramref name="endReach"/> of either
    /// end (the ends are the world's and are not tested).
    /// </summary>
    public static bool StaysOn(IList<Vector2> line, Func<Vector2, bool> onMap, float endReach = 0f)
    {
        Vector2 first = line[0], last = line[line.Count - 1];
        for (int k = 1; k + 1 < line.Count; k++)
        {
            if ((line[k] - first).magnitude <= endReach || (line[k] - last).magnitude <= endReach)
                continue;
            if (!onMap(line[k]))
                return false;
        }
        return true;
    }

    /// <summary>The heading (degrees, 0 along +x, counter-clockwise) of a line's first or last segment.</summary>
    public static float Heading(IList<Vector2> line, bool atEnd)
    {
        Vector2 d = atEnd ? line[line.Count - 1] - line[line.Count - 2] : line[1] - line[0];
        return (float)(Math.Atan2(d.y, d.x) * 180.0 / Math.PI);
    }

    /// <summary>
    /// The tightest bend radius (map cells) of a line at its interior points, from each point and its two neighbours
    /// (the circle through three points); infinite for a straight line. The two ends are not interior.
    /// </summary>
    public static double TightestRadius(IList<Vector2> line)
    {
        double tightest = double.PositiveInfinity;
        for (int k = 1; k + 1 < line.Count; k++)
            tightest = Math.Min(tightest, Radius(line[k - 1], line[k], line[k + 1]));
        return tightest;
    }

    /// <summary>Radius of the circle through three points; infinite when they lie on a line.</summary>
    public static double Radius(Vector2 a, Vector2 b, Vector2 c)
    {
        double abx = b.x - a.x, aby = b.y - a.y, bcx = c.x - b.x, bcy = c.y - b.y, cax = a.x - c.x, cay = a.y - c.y;
        double cross = abx * (c.y - a.y) - aby * (c.x - a.x);
        if (Math.Abs(cross) < 1e-9)
            return double.PositiveInfinity;
        double ab = Math.Sqrt(abx * abx + aby * aby), bc = Math.Sqrt(bcx * bcx + bcy * bcy), ca = Math.Sqrt(cax * cax + cay * cay);
        return ab * bc * ca / (2 * Math.Abs(cross));
    }
}
