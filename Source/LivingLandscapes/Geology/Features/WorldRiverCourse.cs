using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// The planned line of a world river inside its valley region (issues 293 and 447). The world map gives where the river crosses the map's edge and where rivers
/// meet; between those points the line grows its bends by the law the river itself bends by (<see cref="MeanderGrowth"/>: momentum,
/// friction and bank scour), reading how erodible the rock is along it. It is grown before any ground exists, inside the
/// region already laid for it: the land the region will leave higher makes a higher bank, which the river wears back more slowly. No game calls, so unit tests link this file.
/// </summary>
public static class WorldRiverCourse
{
    /// <summary>What a valley line grows in: the rock and the river, by map position.</summary>
    public sealed class Conditions
    {
        /// <summary>How erodible the bank is at a map position (relative; hard rock near 0).</summary>
        public Func<Vector2, float> Erodibility;

        /// <summary>Smooth noise along the river, by distance in channel widths: the unevenness of real banks the bends grow from.</summary>
        public Func<float, float> Seed;

        /// <summary>Size of that unevenness, in channel widths.</summary>
        public float SeedWidths;

        /// <summary>Water depth (m) of a river of a given width (map cells).</summary>
        public Func<float, float> Depth;

        /// <summary>How easily the rock at a map position wears, against river sediment (1); none: every bank is sediment.</summary>
        public Func<Vector2, float> RockWear;

        /// <summary>Height (m) the land is expected to stand at a map position, before there is ground; none: level land.</summary>
        public Func<Vector2, float> LandHeight;

        /// <summary>
        /// The age of a river of a given width (map cells), in the times it could have moved by its own width
        /// (<see cref="Principles.ChannelPlanform.AgeInWidths"/>); none: they grow to a safety stop.
        /// </summary>
        public Func<float, float> AgeInWidths;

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

    /// <summary>How far the river is grown beyond each end of its line, in bend lengths.</summary>
    private const float BendsBeyond = 2f;

    /// <summary>
    /// Grows a river's bends from its line between the world's points. A river does not begin or end at the map's edge: bends travel
    /// downstream, so they come in from above and leave below. The line is therefore grown as part of a longer river that runs straight
    /// on past both ends, and the stretch between the ends is kept and laid through the world's points. With <paramref name="held"/>
    /// at least 0 that point does not move (an island or basin stands there) and the line leaves it along <paramref name="leaving"/>, the direction
    /// of the joined momentum.
    /// </summary>
    /// <param name="line">The line to start from, points about one map cell apart.</param>
    /// <param name="width">Channel width (map cells) at each point.</param>
    /// <param name="split">Where the held point lies in the result (-1 without one).</param>
    public static List<Vector2> Grow(IList<Vector2> line, IList<float> width, int held, Vector2 leaving, Conditions conditions,
        out int split, out MeanderGrowth.Result result)
    {
        MeanderGrowth.Settings growth = conditions.Growth.Copy();
        int n = line.Count;
        // The longer river: before, the line itself, after.
        var axis = new List<Vector2>();
        var widths = new List<float>();
        void Beyond(int end, int inside, bool before)
        {
            Vector2 along = line[end] - line[inside];
            along = along.magnitude > 1e-5f ? along * (1f / along.magnitude) : new Vector2(1f, 0f);
            int cells = (int)Math.Ceiling(BendsBeyond * growth.BendSpacing(Math.Max(width[end], 1f)));
            for (int k = 1; k <= cells; k++)
            {
                axis.Add(line[end] + along * (before ? cells + 1 - k : k));
                widths.Add(width[end]);
            }
        }
        Beyond(0, Math.Min(n - 1, 8), true);
        int first = axis.Count, last = first + n - 1, hub = held >= 0 ? first + held : -1;
        for (int i = 0; i < n; i++)
        {
            axis.Add(line[i]);
            widths.Add(width[i]);
        }
        Beyond(n - 1, Math.Max(0, n - 9), false);

        int count = axis.Count;
        var arc = new float[count];
        for (int i = 1; i < count; i++)
            arc[i] = arc[i - 1] + (axis[i] - axis[i - 1]).magnitude;
        float length = arc[count - 1], inWidths = 0f;
        var nodes = new List<MeanderGrowth.Node>(count);
        for (int i = 0; i < count; i++)
        {
            float w = Math.Max(widths[i], 1f);
            if (i > 0)
                inWidths += (arc[i] - arc[i - 1]) / w;
            // World rivers run far below the critical speed (F^2 well under 0.1 against a scour factor of 2.89): left out before
            // there is ground to read a slope from.
            float memory = (float)Principles.ChannelPlanform.AdaptationLength(growth.BendSpacing(w), 0.0, growth.ScourFactor);
            Vector2 t = axis[Math.Min(count - 1, i + 2)] - axis[Math.Max(0, i - 2)];
            t = t.magnitude > 1e-5f ? t * (1f / t.magnitude) : new Vector2(1f, 0f);
            float free = Smooth(Math.Min(arc[i], length - arc[i]) / Math.Max(memory, 4f));
            Vector2 p = axis[i];
            if (hub >= 0)
            {
                float s = arc[i] - arc[hub], near = Smooth(Math.Abs(s) / Math.Max(memory, 4f));
                free = Math.Min(free, near);
                if (s > 0f && near < 1f && leaving.magnitude > 0f)
                    p = (axis[hub] + leaving * s) * (1f - near) + p * near;
            }
            p += new Vector2(-t.y, t.x) * (conditions.SeedWidths * w * conditions.Seed(inWidths) * free);
            nodes.Add(new MeanderGrowth.Node
            {
                X = p.x, Z = p.y, Width = w, Speed = 1f, Erodibility = Math.Max(0f, conditions.Erodibility(axis[i])), Memory = memory, Free = free,
                Room = float.MaxValue, AxisX = axis[i].x, AxisZ = axis[i].y, Index = i,
                Depth = conditions.Depth != null ? conditions.Depth(w) : 1f,
            });
        }
        float sizeX = growth.MapSizeX, sizeZ = growth.MapSizeZ;
        growth.MapSizeX = growth.MapSizeZ = 0f;
        growth.CountFrom = first;
        growth.CountTo = last;
        if (hub >= 0)
            growth.HeldIndex = hub;
        if (conditions.AgeInWidths != null)
        {
            float typical = Math.Max(1f, widths[(first + last) / 2]);
            float remembers = (float)Principles.ChannelPlanform.AdaptationLength(growth.BendSpacing(typical), 0.0, growth.ScourFactor);
            growth.RiverGoesOnUpstream = true;
            // Past the age at which bends have settled more growth moves them about but makes the river no more winding.
            growth.AgeInWidths = Math.Min(conditions.AgeInWidths(typical), (float)Principles.ChannelPlanform.SettledAgeInWidths(remembers, typical));
        }
        // The river's water lies at the level of its valley's middle there; what the land stands above that is the bank's height.
        Func<Vector2, float> land = conditions.LandHeight;
        result = MeanderGrowth.Grow(nodes, growth, bankHeight: land == null ? null
            : (node, x, z) => land(new Vector2(x, z)) - land(new Vector2(node.AxisX, node.AxisZ)),
            rockWear: conditions.RockWear == null ? null : (x, z) => conditions.RockWear(new Vector2(x, z)));

        // The stretch between the ends, laid through the world's points: each stretch between two of them is shifted evenly.
        int from = Nearest(result.Line, first), to = Nearest(result.Line, last), at = hub >= 0 ? Nearest(result.Line, hub) : -1;
        List<MeanderGrowth.Node> kept = result.Line.GetRange(from, to - from + 1);
        split = at > from && at < to ? at - from : -1;
        var grown = new List<Vector2>(kept.Count);
        foreach (MeanderGrowth.Node node in kept)
            grown.Add(new Vector2(node.X, node.Z));
        if (split >= 0)
        {
            // The meeting belongs to both stretches: the second reads where it grew, not where the first has laid it.
            Vector2 meetingGrew = grown[split];
            Lay(grown, 0, split, line[0], line[held]);
            grown[split] = meetingGrew;
            Lay(grown, split, grown.Count - 1, line[held], line[n - 1]);
        }
        else
            Lay(grown, 0, grown.Count - 1, line[0], line[n - 1]);
        if (sizeX > 0f)
            KeepOnMap(grown, kept, split, growth, sizeX, sizeZ);
        CutNecks(grown, kept, ref split, growth, sizeX, sizeZ);
        return grown;
    }

    /// <summary>
    /// Laying the grown line through the world's points moves reaches towards each other. Where they then lie in one another's
    /// water the river has a neck, and it takes the short way as it does while its bends grow (<see cref="MeanderGrowth.WithoutNecks"/>):
    /// the two would otherwise share one bed and each lose half its width. The ends and the held point stay.
    /// </summary>
    private static void CutNecks(List<Vector2> grown, List<MeanderGrowth.Node> nodes, ref int split, MeanderGrowth.Settings growth, float sizeX, float sizeZ)
    {
        List<Vector2> Cut(int a, int b)
        {
            var part = new List<MeanderGrowth.Node>(b - a + 1);
            for (int i = a; i <= b; i++)
            {
                MeanderGrowth.Node node = nodes[i];
                node.X = grown[i].x;
                node.Z = grown[i].y;
                part.Add(node);
            }
            List<MeanderGrowth.Node> cut = MeanderGrowth.WithoutNecks(part, growth);
            if (cut == null)
                return grown.GetRange(a, b - a + 1);
            List<Vector2> points = cut.ConvertAll(node => new Vector2(node.X, node.Z));
            points[0] = grown[a];
            points[points.Count - 1] = grown[b];
            // An end may lie a model cell beyond the map; the points now spaced evenly between it and the map are not needed.
            if (sizeX > 0f)
                points = points.Where((q, i) => i == 0 || i == points.Count - 1 || q.x >= 0f && q.y >= 0f && q.x <= sizeX && q.y <= sizeZ).ToList();
            return points;
        }
        List<Vector2> line = Cut(0, split >= 0 ? split : grown.Count - 1);
        if (split >= 0)
        {
            List<Vector2> below = Cut(split, grown.Count - 1);
            split = line.Count - 1;
            below.RemoveAt(0);
            line.AddRange(below);
        }
        grown.Clear();
        grown.AddRange(line);
    }

    private static int Nearest(List<MeanderGrowth.Node> line, int index)
    {
        int best = 0;
        for (int i = 1; i < line.Count; i++)
        {
            if (Math.Abs(line[i].Index - index) < Math.Abs(line[best].Index - index))
                best = i;
        }
        return best;
    }

    /// <summary>Shifts the points a..b so the two end points land on the given places, the shift changing evenly along the line.</summary>
    private static void Lay(List<Vector2> line, int a, int b, Vector2 atA, Vector2 atB)
    {
        var arc = new float[b - a + 1];
        for (int i = a + 1; i <= b; i++)
            arc[i - a] = arc[i - a - 1] + (line[i] - line[i - 1]).magnitude;
        Vector2 shiftA = atA - line[a], shiftB = atB - line[b];
        for (int i = a; i <= b; i++)
        {
            float t = arc[i - a] / Math.Max(arc[b - a], 1e-6f);
            line[i] += shiftA * (1f - t) + shiftB * t;
        }
        line[a] = atA;
        line[b] = atB;
    }

    /// <summary>
    /// Bends that would leave the map swing less: the line's distance from its axis is scaled down there, easing over half a bend
    /// length either side, so the bend keeps its form. The world map says where the river crosses the edge (invariant 11: world rivers
    /// cross the map on the sides the world says), so it may not leave anywhere else.
    /// </summary>
    private static void KeepOnMap(List<Vector2> grown, List<MeanderGrowth.Node> nodes, int split, MeanderGrowth.Settings growth, float sizeX, float sizeZ)
    {
        float edgeWidths = growth.EdgeWidths;
        int n = grown.Count;
        Vector2 a = grown[0], b = grown[n - 1];
        var share = new float[n];
        for (int i = 0; i < n; i++)
        {
            share[i] = 1f;
            if (i == 0 || i == n - 1 || i == split)
                continue;
            float margin = Math.Min(edgeWidths * nodes[i].Width, Math.Min((grown[i] - a).magnitude, (grown[i] - b).magnitude));
            Vector2 axis = new Vector2(nodes[i].AxisX, nodes[i].AxisZ), off = grown[i] - axis;
            float Fit(float start, float move, float low, float high) =>
                start + move < low && move < 0f ? Math.Max(0f, (low - start) / move) : start + move > high && move > 0f ? Math.Max(0f, (high - start) / move) : 1f;
            share[i] = Math.Min(1f, Math.Min(Fit(axis.x, off.x, margin, sizeX - margin), Fit(axis.y, off.y, margin, sizeZ - margin)));
        }
        var least = new float[n];
        int Reach(int i) => Math.Max(1, (int)(0.5 * growth.BendSpacing(nodes[i].Width)));
        for (int i = 0; i < n; i++)
        {
            least[i] = 1f;
            for (int k = Math.Max(0, i - Reach(i)); k <= Math.Min(n - 1, i + Reach(i)); k++)
                least[i] = Math.Min(least[i], share[k]);
        }
        for (int i = 1; i + 1 < n; i++)
        {
            if (i == split)
                continue;
            float sum = 0f;
            int lo = Math.Max(0, i - Reach(i)), hi = Math.Min(n - 1, i + Reach(i));
            for (int k = lo; k <= hi; k++)
                sum += least[k];
            Vector2 axis = new Vector2(nodes[i].AxisX, nodes[i].AxisZ);
            Vector2 q = axis + (grown[i] - axis) * (sum / (hi - lo + 1));
            // An axis that itself runs along the edge leaves no room to scale into.
            grown[i] = new Vector2(Math.Max(0f, Math.Min(sizeX, q.x)), Math.Max(0f, Math.Min(sizeZ, q.y)));
        }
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

    /// <summary>
    /// The world rivers of a map as they join. The first runs its whole line; each other one ends where its water first touches a river before
    /// it in the list, as the map draws them (<see cref="ChannelReach.HalfCell"/>): ground less than a cell wide between them is none. From there on
    /// its water runs in that river, which is as wide as all its water makes it. One that touches none joins where it comes nearest.
    /// </summary>
    public sealed class Joined
    {
        private readonly IReadOnlyList<List<Vector2>> lines;
        private readonly List<Vector2[]> held;
        private readonly IReadOnlyList<float> flows;
        private readonly Func<float, float> widthOfFlow;

        /// <summary>Where each river ends on its own line, the river it runs into (-1: none) and where on that river's line.</summary>
        private readonly (int end, int into, int at)[] meets;

        /// <summary>From where on a river's line (second index) the water of a river (first index) runs in it.</summary>
        private readonly int[,] from;

        /// <param name="lines">The line each river would run down alone, the widest river first.</param>
        /// <param name="widthOfFlow">How wide (map cells) a river of a flow is.</param>
        /// <param name="heldAt">Where the map holds a point of a line: a river runs on whole grid cells, so rivers touch or not by those.</param>
        public Joined(IReadOnlyList<List<Vector2>> lines, IReadOnlyList<float> flows, Func<float, float> widthOfFlow, Func<Vector2, Vector2> heldAt)
        {
            held = lines.Select(line => line.Select(heldAt).ToArray()).ToList();
            (this.lines, this.flows, this.widthOfFlow) = (lines, flows, widthOfFlow);
            int count = lines.Count;
            meets = new (int end, int into, int at)[count];
            from = new int[count, count];
            for (int k = 0; k < count; k++)
            {
                for (int r = 0; r < count; r++)
                    from[k, r] = k == r ? 0 : int.MaxValue;
                meets[k] = (lines[k].Count - 1, -1, 0);
            }
            // Where one river joins sets how wide the other is for the rest, so they are placed again until none moves. Rivers that keep
            // moving each other are left where the last round put them: every one joins another all the same.
            bool moved = count > 1;
            for (int round = 0; moved && round < count; round++)
            {
                moved = false;
                for (int k = 1; k < count; k++)
                {
                    (int end, int into, int at) now = Meet(k);
                    moved |= now != meets[k];
                    meets[k] = now;
                    for (int r = 0; r < count; r++)
                        from[k, r] = k == r ? 0 : int.MaxValue;
                    for ((int river, int at) = (now.into, now.at); river >= 0; (river, at) = (meets[river].into, Math.Max(0, meets[river].at)))
                        from[k, river] = at;
                }
            }
            Settled = !moved;
        }

        /// <summary>False when the last round still moved a river.</summary>
        public bool Settled { get; }

        /// <summary>The heading (degrees) a river arrives with where it ends.</summary>
        public float Arrives(int river) => Heading(lines[river].GetRange(meets[river].end - 1, 2), true);

        private (int end, int into, int at) Meet(int k)
        {
            (int end, int into, int at) best = (lines[k].Count - 1, 0, lines[0].Count - 1);
            float own = 0.5f * widthOfFlow(flows[k]) + ChannelReach.HalfCell, nearest = float.MaxValue;
            var half = new float[k][];
            for (int r = 0; r < k; r++)
            {
                half[r] = new float[meets[r].end + 1];
                for (int j = 0; j < half[r].Length; j++)
                {
                    float flow = 0f;
                    for (int m = 0; m < lines.Count; m++)
                    {
                        if (m != k && from[m, r] <= j)
                            flow += flows[m];
                    }
                    half[r][j] = 0.5f * widthOfFlow(flow) + ChannelReach.HalfCell;
                }
            }
            for (int i = 1; i < lines[k].Count && nearest > 0f; i++)
            {
                for (int r = 0; r < k; r++)
                {
                    for (int j = 1; j < half[r].Length; j++)
                    {
                        float between = (held[k][i] - held[r][j]).magnitude - own - half[r][j];
                        if (between >= nearest)
                            continue;
                        nearest = between;
                        best = (i, r, j);
                    }
                }
            }
            return best;
        }

        /// <summary>A river's line from its start to the end of the first river, along each river it joins.</summary>
        public List<Vector2> Course(int river)
        {
            var course = new List<Vector2>();
            for (int at = 0; river >= 0; (at, river) = (meets[river].at, meets[river].into))
                course.AddRange(lines[river].GetRange(at, meets[river].end + 1 - at));
            return course;
        }

        /// <summary>Where along the first river's line a river's water comes into it.</summary>
        public int ReachesFirstAt(int river) => from[river, 0];
    }
}
