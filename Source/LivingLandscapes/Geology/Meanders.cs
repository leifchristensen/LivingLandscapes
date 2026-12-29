using System.Collections.Generic;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace LivingLandscapes.Geology;

/// <summary>
/// Meanders (Docs/RIVER-PLANFORM.md, issue #42; growth by bank scour and point bars, issue #293, replacing rule R10, issue #296).
/// The sinuosity the river wants comes from the channel regimes (the <c>sinuosity</c> nudge: slope, discharge, bank strength and
/// confinement decide where it is high); the bends grow toward it by <see cref="MeanderGrowth"/>.
/// </summary>
public class MeanderSettings
{
    public bool enabled = true;

    /// <summary>Channels narrower than this (cells) keep the course the terrain routed them along.</summary>
    public float minWidth = 2.5f;

    /// <summary>Seed of the growth: the line starts this share of a channel width off the valley axis, in smooth noise (the small unevenness real banks have).</summary>
    public float seedWidths = 0.3f;

    /// <summary>
    /// Erodibility E of an ordinary floodplain bank, the loosest ground a world river's planned line crosses. Measured on the Sacramento
    /// River: 1.6e-7 to 4.4e-7 under forest, 3.9e-7 to 7.9e-7 in farmland (Micheli, Kirchner and Larsen 2004).
    /// </summary>
    public float floodplainErodibility = 3e-7f;

    /// <summary>How easily the weakest and the hardest rock wear, against river sediment (<see cref="Principles.BankStress.RockWear"/>).</summary>
    public float weakRockWear = 0.03f, hardRockWear = 0.001f;

    /// <summary>How easily rock of a strength (0 to 1) wears, against river sediment.</summary>
    public float RockWear(float strength) => (float)Principles.BankStress.RockWear(weakRockWear, hardRockWear, strength);

    /// <summary>The growth law's own settings (see <see cref="MeanderGrowth.Settings"/>).</summary>
    public MeanderGrowth.Settings growth = new MeanderGrowth.Settings();

    /// <summary>Manning roughness for the flow speed.</summary>
    public float manningN = (float)Principles.FlowResistance.DefaultManningN;
}

public static class Meanders
{
    /// <summary>A smaller stem that joins a larger one at <see cref="Cell"/>: the direction it arrives along and its momentum flux (discharge times speed; discharge goes as width squared).</summary>
    private struct Inflow
    {
        public int Cell;
        public float Dx, Dz, Flux;
    }

    /// <summary>A stem's grown course: the cells from its first cell to its last, for a world river's pinned course to follow.</summary>
    public sealed class GrownStem
    {
        public int First, Last;
        public List<int> Cells;
    }

    /// <summary>
    /// Grows the course of each wide enough channel stem by bank scour and point-bar deposition (<see cref="MeanderGrowth"/>) for as long
    /// as the river has been moving (<paramref name="years"/>) or until its bends have settled, against the banks as they stand, carved into <paramref name="height"/> and <paramref name="filled"/> (a trench along the
    /// new line, down to the old course's water profile, so the next routing follows it and the water still never climbs). Returns the
    /// number of cells carved; <paramref name="cutoffs"/> the number of neck cutoffs (a bend that closed on itself and was cut off the course); <paramref name="grown"/>
    /// each stem's new cells. <paramref name="grownBefore"/>: cells of a world river's line, which grew its bends for the river's age
    /// before there was ground; they stay where they are. <paramref name="soilDepth"/>: the soil (m) on the ground as it stands, worked out only when a stream bends.
    /// </summary>
    public static int Apply(float[] height, float[] filled, List<int> cells, int[] receiver, int[] main, float[] width, float[] depth, HashSet<int> grownBefore,
        float[] rockStrength, int sizeX, int sizeZ, MeanderSettings p, ChannelGeometry geometry, float years, System.Func<float[]> soilDepth, List<GrownStem> grown,
        out int cutoffs)
    {
        cutoffs = 0;
        int n = height.Length;
        var inSet = new bool[n];
        foreach (int c in cells)
            inSet[c] = true;
        var trench = new float[n];
        for (int i = 0; i < n; i++)
            trench[i] = float.MaxValue;
        int carved = 0;
        var stems = new List<List<int>>();
        foreach (int head in cells)
        {
            // A stem starts where no channel brings the most water: a channel's head, or a river's entry on the map.
            if (main[head] >= 0)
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
            stems.Add(stem);
        }
        // Where a stem ends beside a larger one it joins it: the cell on the larger stem is a confluence.
        var stemOfCell = new Dictionary<int, int>();
        for (int k = 0; k < stems.Count; k++)
        {
            for (int j = 0; j + 1 < stems[k].Count; j++)
                stemOfCell[stems[k][j]] = k;
        }
        var inflows = new List<Inflow>[stems.Count];
        for (int k = 0; k < stems.Count; k++)
            inflows[k] = new List<Inflow>();
        for (int k = 0; k < stems.Count; k++)
        {
            List<int> t = stems[k];
            int last = t[t.Count - 1];
            if (!stemOfCell.TryGetValue(last, out int trunk) || trunk == k)
                continue;
            int back = Mathf.Max(0, t.Count - 1 - 6);
            float dx = (last % sizeX) - (t[back] % sizeX), dz = (last / sizeX) - (t[back] / sizeX);
            float len = Mathf.Sqrt(dx * dx + dz * dz);
            if (len < 1e-3f)
                continue;
            float w = Mathf.Max(width[t[Mathf.Max(0, t.Count - 2)]], 1f), d = Mathf.Max(depth[t[Mathf.Max(0, t.Count - 2)]], 0.05f);
            float slope = Mathf.Max(1e-4f, (filled[t[back]] - filled[last]) / len);
            float speed = (float)Principles.FlowResistance.Speed(d, slope, p.manningN);
            inflows[trunk].Add(new Inflow { Cell = last, Dx = dx / len, Dz = dz / len, Flux = w * w * speed });
        }
        float[] soil = stems.Count > 0 ? soilDepth() : null;
        for (int k = 0; k < stems.Count; k++)
            carved += CarveStem(stems[k], inflows[k], height, filled, width, depth, grownBefore, rockStrength, sizeX, sizeZ, p, geometry, years, soil, trench, ref cutoffs, grown);
        for (int i = 0; i < n; i++)
        {
            if (trench[i] < float.MaxValue)
            {
                filled[i] = Mathf.Min(filled[i], trench[i]);
                height[i] = Mathf.Min(height[i], trench[i]);
            }
        }
        return carved;
    }

    private static int CarveStem(List<int> stem, List<Inflow> inflows, float[] height, float[] filled, float[] width, float[] depth, HashSet<int> grownBefore, float[] rockStrength,
        int sizeX, int sizeZ, MeanderSettings p, ChannelGeometry geometry, float years, float[] soil, float[] trench, ref int cutoffs, List<GrownStem> grown)
    {
        int count = stem.Count;
        if (stem.TrueForAll(grownBefore.Contains))
            return 0;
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
        float meanSpeed = 0f, meanWidth = 0f, meanMemory = 0f;
        for (int i = 0; i < count; i++)
        {
            int c = stem[i];
            float w = Mathf.Max(width[c], 1f), d = Mathf.Max(depth[c], 0.05f);
            int ahead = Mathf.Min(count - 1, i + 6), behind = Mathf.Max(0, i - 6);
            float slope = Mathf.Max(0f, profile[behind] - profile[ahead]) / Mathf.Max(arc[ahead] - arc[behind], 1f);
            float speed = (float)Principles.FlowResistance.Speed(d, slope, p.manningN);
            // The flow's adaptation length L, from the bend length rivers of this width have (owner 2026-12-17): widths and depths are
            // compressed differently at map scale, so L from depth and friction would give bends longer than the map.
            float froude = (float)Principles.FlowResistance.Froude(speed, d);
            float memory = (float)Principles.ChannelPlanform.AdaptationLength(p.growth.BendSpacing(w), froude * froude,
                p.growth.ScourFactor);
            // The seed: smooth noise across the valley axis, a fraction of the width.
            float seed = p.seedWidths * w * (float)seedNoise.GetValue(inWidths[i], 0.0, 0.0);
            float toEnd = Mathf.Min(arc[i], length - arc[i]);
            // Held at the ends, free beyond one memory length of the flow: the water cannot change direction faster than it forgets
            // the way it was going, so a stretch too short for a bend stays as it is.
            float free = grownBefore.Contains(c) ? 0f : Mathf.SmoothStep(0f, 1f, toEnd / Mathf.Max(memory, 4f));
            meanSpeed += speed / count;
            meanWidth += w / count;
            meanMemory += Mathf.Max(memory, 1f) / count;
            start.Add(new MeanderGrowth.Node
            {
                X = q[i].x + normal[i].x * seed * free, Z = q[i].y + normal[i].y * seed * free, Width = w, Speed = speed, Erodibility = 1f,
                Memory = Mathf.Max(memory, 1f), FroudeSquared = froude * froude, Free = free, Room = float.MaxValue, Depth = d, AxisX = q[i].x, AxisZ = q[i].y,
                Index = i, Target = 1f,
            });
        }
        // Confluences: momentum is conserved, so below a junction the water leaves along the sum of the inflows' momentum fluxes
        // (Principles.FlowMomentum.JoinedDirection). The line is held at the junction, leaves it along that resultant and relaxes into
        // its own course over a bend's length; the smaller stems are held where they arrive.
        foreach (Inflow inflow in inflows)
        {
            int j = stem.IndexOf(inflow.Cell);
            if (j < 3 || j > count - 4)
                continue;
            float wj = Mathf.Max(width[stem[j]], 1f);
            float window = Mathf.Min(start[j].Memory, 0.9f * Mathf.Min(arc[j], length - arc[j]));
            if (window < 4f)
                continue;
            int up = Mathf.Max(0, j - 6);
            float mx = (float)(start[j].X - start[up].X), mz = (float)(start[j].Z - start[up].Z);
            float ml = Mathf.Sqrt(mx * mx + mz * mz);
            if (ml < 1e-3f)
                continue;
            float fluxMain = start[j - 1].Width * start[j - 1].Width * start[j - 1].Speed;
            var joined = Principles.FlowMomentum.JoinedDirection(new double[] { fluxMain, inflow.Flux },
                new double[] { mx / ml, inflow.Dx }, new double[] { mz / ml, inflow.Dz });
            MeanderGrowth.Node hub = start[j];
            for (int i = 0; i < count; i++)
            {
                float s = arc[i] - arc[j];
                float near = Mathf.SmoothStep(0f, 1f, Mathf.Abs(s) / window);
                MeanderGrowth.Node nd = start[i];
                nd.Free = Mathf.Min(nd.Free, near);
                if (s > 0f && s < window)
                {
                    nd.X = Mathf.Lerp(hub.X + (float)joined.X * s, nd.X, near);
                    nd.Z = Mathf.Lerp(hub.Z + (float)joined.Z * s, nd.Z, near);
                }
                start[i] = nd;
            }
        }
        MeanderGrowth.Settings growth = p.growth.Copy();
        growth.MapSizeX = sizeX;
        growth.MapSizeZ = sizeZ;
        // The river's age in the times it could have moved by its own width, at the real river's speed and width; past the age at which
        // bends have settled more time moves them about but makes the stream no more winding. The same as a world river's planned line.
        float ageNow = (float)Principles.ChannelPlanform.AgeInWidths(p.floodplainErodibility, meanSpeed, years, geometry.RealWidthOfMapWidth(meanWidth));
        growth.AgeInWidths = Mathf.Min(ageNow, (float)Principles.ChannelPlanform.SettledAgeInWidths(meanMemory, meanWidth));
        if (growth.AgeInWidths <= 0f)
            return 0;
        // A stream that comes in over the map's edge is the same stream above it, bends and all; one that rises on the map has nothing above it.
        int hx = stem[0] % sizeX, hz = stem[0] / sizeX;
        growth.RiverGoesOnUpstream = hx == 0 || hz == 0 || hx == sizeX - 1 || hz == sizeZ - 1;
        // The bank's height is what the ground stands above the stream's own water there.
        int CellOf(float x, float z) => Mathf.Clamp(Mathf.FloorToInt(z), 0, sizeZ - 1) * sizeX + Mathf.Clamp(Mathf.FloorToInt(x), 0, sizeX - 1);
        float BankHeight(MeanderGrowth.Node node, float x, float z) => height[CellOf(x, z)] - ProfileAt(node.Index);
        MeanderGrowth.Result grownLine = MeanderGrowth.Grow(start, growth, bankHeight: BankHeight, rockWear: rockStrength == null ? null : (x, z) => p.RockWear(rockStrength[CellOf(x, z)]),
            soil: (x, z) => soil[CellOf(x, z)]);
        Log.Message($"[LivingLandscapes] Meander growth: stem of {count} cells from ({start[0].X:F0},{start[0].Z:F0}) to ({start[count - 1].X:F0},{start[count - 1].Z:F0}), mean width {start[count / 2].Width:F1}, speed {start[count / 2].Speed:F2}, free {start[count / 2].Free:F2}, memory {start[count / 2].Memory:F0}, " +
                    $"age {grownLine.AgeInWidths:F0} of {growth.AgeInWidths:F0} widths ({(growth.RiverGoesOnUpstream ? "from beyond the map" : "rises here or at a junction")}): {grownLine.Steps} steps, sinuosity {grownLine.Sinuosity:F2}{(grownLine.ReachedTarget ? "" : " (stopped)")}, {grownLine.Cutoffs.Count} cutoffs.");
        List<MeanderGrowth.Node> nodes = grownLine.Line;
        if (nodes.Count < 5 || (grownLine.Sinuosity < 1.02f && grownLine.Cutoffs.Count == 0))
            return 0;
        var line = new Vector2[nodes.Count];
        for (int i = 0; i < nodes.Count; i++)
        {
            line[i] = new Vector2(nodes[i].X, nodes[i].Z);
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
            float radius = nodes[i].Width * 0.5f + 1f;
            float segment = (line[i + 1] - line[i]).magnitude;
            int steps = Mathf.Max(1, Mathf.CeilToInt(segment / 0.5f));
            for (int s = 0; s < steps; s++)
            {
                float t = s / (float)steps;
                Vector2 v = Vector2.Lerp(line[i], line[i + 1], t);
                // Down to the old course's water line and no deeper: the river keeps its level when its course moves, and its bed is
                // dug to the river's own depth by the carving stage (owner 2026-12-28, issue 422).
                float bottom = Mathf.Lerp(ProfileAt(nodes[i].Index), ProfileAt(nodes[i + 1].Index), t);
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
                        float level = MeanderGrowth.TrenchLevel(bottom, d / radius);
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

        // A neck cutoff takes its loop out of the course. The loop is left as it was; whether it holds water is the lake model's.
        cutoffs += grownLine.Cutoffs.Count;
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
