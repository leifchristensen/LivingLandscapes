using System.Collections.Generic;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace LivingLandscapes.Geology;

/// <summary>
/// Meanders and oxbows (Docs/RIVER-PLANFORM.md, issue #42; growth by bank scour and point bars, issue #293, replacing rule R10, issue #296).
/// The sinuosity the river wants comes from the channel regimes (the <c>sinuosity</c> nudge: slope, discharge, bank strength and
/// confinement decide where it is high); the bends grow toward it by <see cref="MeanderGrowth"/>.
/// </summary>
public class MeanderSettings
{
    public bool enabled = true;

    /// <summary>Channels narrower than this (cells) keep the course the terrain routed them along.</summary>
    public float minWidth = 2.5f;

    /// <summary>The meander trench lies this far (metres) below the water profile of the old course, plus <see cref="trenchPerSlope"/> times the slope per cell.</summary>
    public float trenchDepth = 0.35f;
    public float trenchPerSlope = 8f;

    /// <summary>Oxbows (the loops neck cutoffs leave behind): their depth (m) and width (share of the channel's).</summary>
    public float oxbowDepth = 0.7f;
    /// <summary>An abandoned loop silts up at its ends (plug bars), so it stays shallower than the live channel: at most this share of the channel's dig.</summary>
    public float oxbowDepthShare = 0.5f;
    public float oxbowWidthShare = 0.8f;

    /// <summary>Seed of the growth: the line starts this share of a channel width off the valley axis, in smooth noise (the small unevenness real banks have).</summary>
    public float seedWidths = 0.3f;

    /// <summary>The growth law's own settings (see <see cref="MeanderGrowth.Settings"/>).</summary>
    public MeanderGrowth.Settings growth = new MeanderGrowth.Settings();

    /// <summary>Manning roughness for the flow speed.</summary>
    public float manningN = (float)Principles.FlowResistance.DefaultManningN;
}

public static class Meanders
{
    private struct Oxbow
    {
        public List<Vector2> line;
        public float radius;
        public float depth;
    }

    /// <summary>A stem's grown course: the cells from its first cell to its last, for a world river's pinned course to follow.</summary>
    public sealed class GrownStem
    {
        public int First, Last;
        public List<int> Cells;
    }

    /// <summary>
    /// Grows the course of each wide enough channel stem by bank scour and point-bar deposition (<see cref="MeanderGrowth"/>) until it
    /// has the sinuosity the regimes ask for, carved into <paramref name="height"/> and <paramref name="filled"/> (a trench along the
    /// new line, below the old course's water profile, so the next routing follows it and the water still never climbs). Returns the
    /// number of cells carved; <paramref name="oxbows"/> the number of oxbow hollows left by neck cutoffs; <paramref name="grown"/>
    /// each stem's new cells.
    /// </summary>
    public static int Apply(float[] height, float[] filled, List<int> cells, int[] receiver, int[] main, float[] width, float[] depth, float[] sinuosity,
        float[] valley, float[] rockStrength, int sizeX, int sizeZ, MeanderSettings p, List<GrownStem> grown, out int oxbows)
    {
        oxbows = 0;
        int n = height.Length;
        var inSet = new bool[n];
        var hasDonor = new bool[n];
        foreach (int c in cells)
            inSet[c] = true;
        foreach (int c in cells)
        {
            int r = receiver[c];
            if (r >= 0 && inSet[r])
                hasDonor[r] = true;
        }
        var trench = new float[n];
        for (int i = 0; i < n; i++)
            trench[i] = float.MaxValue;
        int carved = 0;
        var oxbowList = new List<Oxbow>();
        foreach (int head in cells)
        {
            if (hasDonor[head])
                continue;
            var stem = new List<int> { head };
            int c = head;
            // A stem goes on while it is the main donor of the next cell; it ends beside the larger flow that takes over.
            while (receiver[c] >= 0 && inSet[receiver[c]] && main[receiver[c]] == c)
            {
                c = receiver[c];
                stem.Add(c);
            }
            if (receiver[c] >= 0 && inSet[receiver[c]])
                stem.Add(receiver[c]);
            if (stem.Count < 14)
                continue;
            float meanWidth = 0f;
            foreach (int s in stem)
                meanWidth += width[s];
            if (meanWidth / stem.Count < p.minWidth)
                continue;
            carved += CarveStem(stem, filled, width, depth, sinuosity, valley, rockStrength, sizeX, sizeZ, p, trench, oxbowList, grown);
        }
        for (int i = 0; i < n; i++)
        {
            if (trench[i] < float.MaxValue)
            {
                filled[i] = Mathf.Min(filled[i], trench[i]);
                height[i] = Mathf.Min(height[i], trench[i]);
            }
        }
        // Oxbows are hollows beside the new course, never in it: the lake model decides whether they hold water.
        var dug = new HashSet<int>();
        foreach (Oxbow ox in oxbowList)
        {
            bool any = false;
            dug.Clear();
            for (int k = 0; k + 1 < ox.line.Count; k++)
            {
                for (float t = 0f; t < 1f; t += 0.25f)
                {
                    Vector2 v = Vector2.Lerp(ox.line[k], ox.line[k + 1], t);
                    int reach = Mathf.CeilToInt(ox.radius);
                    for (int dz = -reach; dz <= reach; dz++)
                    {
                        for (int dx = -reach; dx <= reach; dx++)
                        {
                            int x = Mathf.FloorToInt(v.x) + dx, z = Mathf.FloorToInt(v.y) + dz;
                            if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ)
                                continue;
                            float d = new Vector2(x + 0.5f - v.x, z + 0.5f - v.y).magnitude;
                            int i = z * sizeX + x;
                            if (d >= ox.radius || trench[i] < float.MaxValue || dug.Contains(i))
                                continue;
                            dug.Add(i);
                            height[i] -= ox.depth * (1f - (d / ox.radius) * (d / ox.radius));
                            any = true;
                        }
                    }
                }
            }
            if (any)
                oxbows++;
        }
        return carved;
    }

    private static int CarveStem(List<int> stem, float[] filled, float[] width, float[] depth, float[] sinuosity, float[] valley, float[] rockStrength,
        int sizeX, int sizeZ, MeanderSettings p, float[] trench, List<Oxbow> oxbows, List<GrownStem> grown)
    {
        int count = stem.Count;
        // The valley axis: the routed cells' centres, smoothed over a few cells.
        var q = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            Vector2 sum = Vector2.zero;
            int found = 0;
            for (int k = Mathf.Max(0, i - 3); k <= Mathf.Min(count - 1, i + 3); k++)
            {
                sum += new Vector2(stem[k] % sizeX + 0.5f, stem[k] / sizeX + 0.5f);
                found++;
            }
            q[i] = sum / found;
        }
        // The ends stay on their own cells (the entry, the exit, a junction).
        q[0] = new Vector2(stem[0] % sizeX + 0.5f, stem[0] / sizeX + 0.5f);
        q[count - 1] = new Vector2(stem[count - 1] % sizeX + 0.5f, stem[count - 1] / sizeX + 0.5f);
        var arc = new float[count];
        for (int i = 1; i < count; i++)
            arc[i] = arc[i - 1] + (q[i] - q[i - 1]).magnitude;
        float length = arc[count - 1];
        var normal = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            Vector2 t = q[Mathf.Min(count - 1, i + 2)] - q[Mathf.Max(0, i - 2)];
            t = t.sqrMagnitude > 1e-6f ? t.normalized : Vector2.right;
            normal[i] = new Vector2(-t.y, t.x);
        }

        // The water profile of the old course never rises downstream; the trench follows it down.
        var profile = new float[count];
        float lowest = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            lowest = Mathf.Min(lowest, filled[stem[i]]);
            profile[i] = lowest;
        }

        // What the flow and the ground are along the course, for the growth law.
        var start = new List<MeanderGrowth.Node>(count);
        // The seed varies on the scale of the channel's own width wherever it runs (a wide reach gets long gentle bends, a narrow
        // one short ones), so it is sampled along the distance measured in local widths, not in cells.
        var seedNoise = new Perlin(0.25, 2.0, 0.5, 2, Rand.Int, QualityMode.Medium);
        var inWidths = new float[count];
        for (int i = 1; i < count; i++)
            inWidths[i] = inWidths[i - 1] + (arc[i] - arc[i - 1]) / Mathf.Max(1f, width[stem[i]]);
        float meanTarget = 0f;
        for (int i = 0; i < count; i++)
        {
            int c = stem[i];
            float w = Mathf.Max(width[c], 1f), d = Mathf.Max(depth[c], 0.05f);
            int ahead = Mathf.Min(count - 1, i + 6), behind = Mathf.Max(0, i - 6);
            float slope = Mathf.Max(0f, profile[behind] - profile[ahead]) / Mathf.Max(arc[ahead] - arc[behind], 1f);
            float speed = (float)Principles.FlowResistance.Speed(d, slope, p.manningN);
            // The flow's adaptation length L = d / (2 Cf) (Johannesson and Parker 1989).
            float memory = d / (2f * (float)Principles.FlowResistance.DragCoefficient(d, p.manningN));
            float strength = rockStrength != null ? Mathf.Clamp01(rockStrength[c]) : 0.5f;
            float room = Mathf.Max(0f, (valley[c] - w) * 0.5f - 1f);
            // The seed: smooth noise across the valley axis, a fraction of the width.
            float seed = p.seedWidths * w * (float)seedNoise.GetValue(inWidths[i], 0.0, 0.0);
            float toEnd = Mathf.Min(arc[i], length - arc[i]);
            // Held at the ends, free beyond one memory length or half a meander wavelength (about five widths), whichever is
            // longer: a bend cannot turn tighter than the channel is wide. A quarter of the stem where that is shorter.
            float ramp = Mathf.Max(Mathf.Min(Mathf.Max(memory, 5f * w), length * 0.25f), 4f);
            float target = Mathf.Max(sinuosity[c], 1f);
            meanTarget += target;
            start.Add(new MeanderGrowth.Node
            {
                X = q[i].x + normal[i].x * seed, Z = q[i].y + normal[i].y * seed, Width = w, Speed = speed, Erodibility = 1f - strength,
                Memory = Mathf.Max(memory, 1f), Free = Mathf.SmoothStep(0f, 1f, toEnd / ramp), Room = room, AxisX = q[i].x, AxisZ = q[i].y,
                Index = i, Target = target,
            });
        }
        p.growth.MapSizeX = sizeX;
        p.growth.MapSizeZ = sizeZ;
        MeanderGrowth.Result grownLine = MeanderGrowth.Grow(start, p.growth);
        Log.Message($"[LivingLandscapes] Meander growth: stem of {count} cells from ({start[0].X:F0},{start[0].Z:F0}) to ({start[count - 1].X:F0},{start[count - 1].Z:F0}), mean width {start[count / 2].Width:F1}, speed {start[count / 2].Speed:F2}, room {start[count / 2].Room:F1}, free {start[count / 2].Free:F2}, memory {start[count / 2].Memory:F0}, " +
                    $"asks sinuosity {meanTarget / count:F2}: {grownLine.Steps} steps, reached {grownLine.Sinuosity:F2}{(grownLine.ReachedTarget ? "" : " (stopped)")}, {grownLine.Cutoffs.Count} cutoffs.");
        List<MeanderGrowth.Node> nodes = grownLine.Line;
        if (nodes.Count < 5 || (grownLine.Sinuosity < 1.02f && grownLine.Cutoffs.Count == 0))
            return 0;
        var line = new Vector2[nodes.Count];
        var arcNew = new float[nodes.Count];
        for (int i = 0; i < nodes.Count; i++)
        {
            line[i] = new Vector2(nodes[i].X, nodes[i].Z);
            if (i > 0)
                arcNew[i] = arcNew[i - 1] + (line[i] - line[i - 1]).magnitude;
        }
        float ProfileAt(float index)
        {
            int lo = Mathf.Clamp(Mathf.FloorToInt(index), 0, count - 1), hi = Mathf.Min(count - 1, lo + 1);
            return Mathf.Lerp(profile[lo], profile[hi], Mathf.Clamp01(index - lo));
        }
        // The grown course as cells, for a world river's pinned course to follow.
        var cellsOfLine = new List<int>();
        for (int i = 0; i < nodes.Count; i++)
        {
            int x = Mathf.Clamp(Mathf.FloorToInt(line[i].x), 0, sizeX - 1), z = Mathf.Clamp(Mathf.FloorToInt(line[i].y), 0, sizeZ - 1);
            AddStep(cellsOfLine, z * sizeX + x, sizeX);
        }
        // The ends are the stem's own cells.
        if (cellsOfLine.Count == 0 || cellsOfLine[0] != stem[0])
            cellsOfLine.Insert(0, stem[0]);
        if (cellsOfLine[cellsOfLine.Count - 1] != stem[count - 1])
            AddStep(cellsOfLine, stem[count - 1], sizeX);
        grown.Add(new GrownStem { First = stem[0], Last = stem[count - 1], Cells = cellsOfLine });

        int carved = 0;
        for (int i = 0; i + 1 < nodes.Count; i++)
        {
            int ahead = Mathf.Min(nodes.Count - 1, i + 6);
            float run = Mathf.Max(arcNew[ahead] - arcNew[i], 1f);
            float here = ProfileAt(nodes[i].Index), there = ProfileAt(nodes[ahead].Index);
            float slope = Mathf.Max(0f, here - there) / run;
            float dig = p.trenchDepth + p.trenchPerSlope * slope;
            float radius = nodes[i].Width * 0.5f + 1f;
            float segment = (line[i + 1] - line[i]).magnitude;
            int steps = Mathf.Max(1, Mathf.CeilToInt(segment / 0.5f));
            for (int s = 0; s < steps; s++)
            {
                float t = s / (float)steps;
                Vector2 v = Vector2.Lerp(line[i], line[i + 1], t);
                float bottom = Mathf.Lerp(ProfileAt(nodes[i].Index), ProfileAt(nodes[i + 1].Index), t) - dig;
                int reach = Mathf.CeilToInt(radius);
                for (int dz = -reach; dz <= reach; dz++)
                {
                    for (int dx = -reach; dx <= reach; dx++)
                    {
                        int x = Mathf.FloorToInt(v.x) + dx, z = Mathf.FloorToInt(v.y) + dz;
                        if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ)
                            continue;
                        float d = new Vector2(x + 0.5f - v.x, z + 0.5f - v.y).magnitude;
                        if (d >= radius)
                            continue;
                        int cell = z * sizeX + x;
                        float level = bottom + 0.15f * (d / radius) * (d / radius);
                        if (level < trench[cell])
                        {
                            if (trench[cell] == float.MaxValue)
                                carved++;
                            trench[cell] = level;
                        }
                    }
                }
            }
        }

        // Oxbows: each loop a neck cutoff left behind.
        foreach (List<MeanderGrowth.Node> loop in grownLine.Cutoffs)
        {
            if (loop.Count < 4)
                continue;
            var pts = new List<Vector2>(loop.Count);
            foreach (MeanderGrowth.Node nd in loop)
                pts.Add(new Vector2(nd.X, nd.Z));
            oxbows.Add(new Oxbow { line = pts, radius = loop[loop.Count / 2].Width * 0.5f * p.oxbowWidthShare + 0.7f, depth = Mathf.Min(p.oxbowDepth, p.oxbowDepthShare * p.trenchDepth) });
        }
        return carved;
    }

    /// <summary>Adds a cell to a course, with cells between where it is not a neighbour of the last (no gaps in the path).</summary>
    private static void AddStep(List<int> cells, int cell, int sizeX)
    {
        if (cells.Count > 0)
        {
            int last = cells[cells.Count - 1];
            if (last == cell)
                return;
            int dx = cell % sizeX - last % sizeX, dz = cell / sizeX - last / sizeX;
            if (Mathf.Abs(dx) > 1 || Mathf.Abs(dz) > 1)
            {
                int steps = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz));
                for (int k = 1; k < steps; k++)
                {
                    int c = (last / sizeX + Mathf.RoundToInt(dz * k / (float)steps)) * sizeX + last % sizeX + Mathf.RoundToInt(dx * k / (float)steps);
                    if (cells[cells.Count - 1] != c)
                        cells.Add(c);
                }
            }
        }
        cells.Add(cell);
    }
}
