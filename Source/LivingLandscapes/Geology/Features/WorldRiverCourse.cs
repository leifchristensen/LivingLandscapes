using System;
using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// The centre line of a world river's valley (issue 293). The world map gives where the river crosses the map's edge and where rivers
/// meet; between those points the line grows its bends by the law the river itself bends by (<see cref="MeanderGrowth"/>: momentum,
/// friction and bank scour), reading how erodible the rock is along it. It is grown before any ground exists: a river that bends while
/// it cuts down leaves a valley with its bends, so the land is shaped round this line. No game calls, so unit tests link this file.
/// </summary>
public static class WorldRiverCourse
{
    /// <summary>What a valley line grows in: the rock and the river, by map position.</summary>
    public sealed class Conditions
    {
        /// <summary>How erodible the bank is at a map position (relative; hard rock near 0).</summary>
        public Func<Vector2, float> Erodibility;

        /// <summary>The sinuosity a river of a given width asks for at a map position (from the channel regimes).</summary>
        public Func<Vector2, float, float> Sinuosity;

        /// <summary>Smooth noise along the river, by distance in channel widths: the unevenness of real banks the bends grow from.</summary>
        public Func<float, float> Seed;

        /// <summary>Size of that unevenness, in channel widths.</summary>
        public float SeedWidths;

        public MeanderGrowth.Settings Growth;
    }

    /// <summary>Points one map cell apart from one position to another, both kept exactly.</summary>
    public static List<Vector2> Straight(Vector2 from, Vector2 to)
    {
        int n = Math.Max(1, (int)Math.Ceiling((to - from).magnitude));
        var line = new List<Vector2>(n + 1);
        for (int k = 0; k < n; k++)
            line.Add(from + (to - from) * ((float)k / n));
        line.Add(to);
        return line;
    }

    /// <summary>
    /// Grows a river's bends from its line between the world's points. The ends stay where they are. With <paramref name="held"/> at
    /// least 0 that point stays too (rivers meet there) and the line leaves it along <paramref name="leaving"/>, the direction of the
    /// joined momentum.
    /// </summary>
    /// <param name="line">The line to start from, points about one map cell apart.</param>
    /// <param name="width">Channel width (map cells) at each point.</param>
    /// <param name="split">Where the held point lies in the result (-1 without one).</param>
    public static List<Vector2> Grow(IList<Vector2> line, IList<float> width, int held, Vector2 leaving, Conditions conditions,
        out int split, out MeanderGrowth.Result result)
    {
        int n = line.Count;
        var arc = new float[n];
        for (int i = 1; i < n; i++)
            arc[i] = arc[i - 1] + (line[i] - line[i - 1]).magnitude;
        float length = arc[n - 1], inWidths = 0f;
        var nodes = new List<MeanderGrowth.Node>(n);
        for (int i = 0; i < n; i++)
        {
            float w = Math.Max(width[i], 1f);
            if (i > 0)
                inWidths += (arc[i] - arc[i - 1]) / w;
            // World rivers run far below the critical speed (F^2 well under 0.1 against a scour factor of 2.89): left out before
            // there is ground to read a slope from.
            float memory = (float)Principles.ChannelPlanform.AdaptationLength(Principles.ChannelPlanform.MeanderWavelength(w), 0.0, conditions.Growth.ScourFactor);
            Vector2 t = line[Math.Min(n - 1, i + 2)] - line[Math.Max(0, i - 2)];
            t = t.magnitude > 1e-5f ? t * (1f / t.magnitude) : new Vector2(1f, 0f);
            // Held at its ends, free beyond one memory length: the water cannot turn faster than it forgets the way it was going.
            float free = Smooth(Math.Min(arc[i], length - arc[i]) / Math.Max(Math.Min(memory, length * 0.25f), 4f));
            Vector2 p = line[i];
            if (held >= 0)
            {
                float s = arc[i] - arc[held], near = Smooth(Math.Abs(s) / Math.Max(memory, 4f));
                free = Math.Min(free, near);
                if (s > 0f && near < 1f && leaving.magnitude > 0f)
                    p = (line[held] + leaving * s) * (1f - near) + p * near;
            }
            p += new Vector2(-t.y, t.x) * (conditions.SeedWidths * w * conditions.Seed(inWidths) * free);
            nodes.Add(new MeanderGrowth.Node
            {
                X = p.x, Z = p.y, Width = w, Speed = 1f, Erodibility = Math.Max(0f, conditions.Erodibility(line[i])), Memory = memory, Free = free,
                Room = float.MaxValue, AxisX = line[i].x, AxisZ = line[i].y, Index = i, Target = Math.Max(1f, conditions.Sinuosity(line[i], w)),
            });
        }
        result = MeanderGrowth.Grow(nodes, conditions.Growth);
        var grown = new List<Vector2>(result.Line.Count);
        foreach (MeanderGrowth.Node node in result.Line)
            grown.Add(new Vector2(node.X, node.Z));
        // The world's points are kept exactly (an end can lie up to one model cell beyond the map, where the growth does not go).
        grown[0] = line[0];
        grown[grown.Count - 1] = line[n - 1];
        split = -1;
        if (held >= 0)
        {
            float best = float.MaxValue;
            for (int i = 1; i + 1 < grown.Count; i++)
            {
                float d = (grown[i] - line[held]).magnitude;
                if (d < best)
                {
                    best = d;
                    split = i;
                }
            }
            if (split >= 0)
                grown[split] = line[held];
        }
        return grown;
    }

    private static float Smooth(float t)
    {
        t = Math.Max(0f, Math.Min(1f, t));
        return t * t * (3f - 2f * t);
    }

    /// <summary>The heading (degrees, 0 along +x, counter-clockwise) of a line's first or last segment.</summary>
    public static float Heading(IList<Vector2> line, bool atEnd)
    {
        Vector2 d = atEnd ? line[line.Count - 1] - line[line.Count - 2] : line[1] - line[0];
        return (float)(Math.Atan2(d.y, d.x) * 180.0 / Math.PI);
    }
}
