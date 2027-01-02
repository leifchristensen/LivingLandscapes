using System;
using System.Collections.Generic;
using System.Linq;

namespace LivingLandscapes.Geology;

/// <summary>
/// Meander growth by bank scour and point-bar deposition (issue #293, replaces the drawn sine line of rule R10, issue #296). Pure, no
/// game types, so unit tests link this file. The laws are in <c>Principles.ChannelPlanform</c> (the speed excess on the outer bank,
/// the bank retreat speed, the upstream memory of the flow) and <c>Principles.FlowResistance</c> (Manning speed, drag).
///
/// The centre line is a chain of nodes one cell apart. Each step: the curvature of the line gives the water on the outer bank of each
/// bend more speed, after the water's momentum has first carried it along the inner bank; friction makes the flow forget the bend
/// over its adaptation length, so short wiggles die out and bends grow at their own length; the outer bank retreats at a speed
/// proportional to it and the point bar builds on the inner side, so the whole channel moves outward at that speed with its width kept.
/// Steps go on for the age of the river (<see cref="Settings.AgeInWidths"/>). A bend that closes on itself is cut off (a neck cutoff,
/// which takes the loop off the course).
/// </summary>
public static class MeanderGrowth
{
    /// <summary>
    /// The level (m) ground on a moved bend is lowered to, <paramref name="across"/> of the way from the new line (0) to the bank (1): the
    /// old course's water line <paramref name="waterLine"/> on the line itself, never below it, dished up 0.15 m to the bank. The
    /// river's own depth is dug by the carving stage (owner 2026-12-28, issue 422).
    /// </summary>
    public static float TrenchLevel(float waterLine, float across) => waterLine + 0.15f * across * across;

    /// <summary>One point of the centre line, with what the flow and ground are there.</summary>
    public struct Node
    {
        public float X, Z;
        /// <summary>Channel width (m, cells).</summary>
        public float Width;
        /// <summary>Mean flow speed U (m / s) from Manning's equation.</summary>
        public float Speed;
        /// <summary>Bank erodibility E (dimensionless; 0 where the bank is rock or the valley wall).</summary>
        public float Erodibility;
        /// <summary>Water depth (m): what a high bank is compared with (<see cref="Principles.BankStress.HighBankRetreat"/>).</summary>
        public float Depth;
        /// <summary>Flow adaptation length L (m): how far downstream a bend's effect on the flow lasts.</summary>
        public float Memory;
        /// <summary>Froude number squared of the flow, U^2 / (g d).</summary>
        public float FroudeSquared;
        /// <summary>1 where the line is free to move, 0 where it is held (the entry, the exit, a junction); eases between.</summary>
        public float Free;
        /// <summary>The valley floor's half width left either side of the valley axis (cells): the line stops at the valley wall.</summary>
        public float Room;
        /// <summary>Where the valley axis passes (cells): the line may stray from it by <see cref="Room"/> only.</summary>
        public float AxisX, AxisZ;
        /// <summary>Position along the original course (in nodes, so node i starts with i): carried with the node, so ground levels can be read for it.</summary>
        public float Index;
    }

    public sealed class Result
    {
        public List<Node> Line = new List<Node>();
        /// <summary>Loops cut off from the channel by neck cutoffs, each the nodes of the abandoned loop.</summary>
        public List<List<Node>> Cutoffs = new List<List<Node>>();
        public int Steps;
        public float Sinuosity;
        /// <summary>How long the bends grew (<see cref="Settings.AgeInWidths"/>).</summary>
        public float AgeInWidths;
        /// <summary>The bends grew for the whole age asked for; false: a safety stop ended the growth first.</summary>
        public bool ReachedAge;
    }

    public sealed class Settings
    {
        /// <summary>The bed's scour factor A at the outer bank (Suga 1963, as used by Ikeda, Parker and Sawai 1981).</summary>
        public float ScourFactor = 2.89f;
        /// <summary>The line moves at most this far (cells) in one step; time is scaled to it (only the relative speeds matter).</summary>
        public float StepCells = 0.15f;
        /// <summary>
        /// The same limit in channel widths, used where it is the larger: a wide river's bends are long, so
        /// it can take longer steps for the same shape (0.03 gives the same winding as the short step). A matter of accuracy only.
        /// Never more than half the spacing of the nodes: a line that moves further than its nodes are apart folds over itself.
        /// </summary>
        public float StepWidths = 0.03f;
        /// <summary>Safety stop for the number of nodes, far more than a river on any map has: a line that folds up would grow without end.</summary>
        public int MaxNodes = 20000;
        /// <summary>Safety stop for the number of steps (it never decides the shape: the river's age does).</summary>
        public int MaxSteps = 4000;
        /// <summary>A bend is cut off when two reaches of the channel come closer than this many channel widths.</summary>
        public float CutoffWidths = 1f;
        /// <summary>Nodes along a reach at least this many widths apart (in arc length) may cut off.</summary>
        public float CutoffMinLoopWidths = 4f;
        /// <summary>A channel cannot hold a bend tighter than its own width: curvature is read over this many widths.</summary>
        public float CurvatureWidths = 1f;
        /// <summary>The map's size in cells (the line stays inside it, a channel and a half from the edge, except at the held ends); 0: no limit.</summary>
        public float MapSizeX, MapSizeZ;
        /// <summary>How far from the map edge the line stays, in channel widths (never nearer than its distance from a held end).</summary>
        public float EdgeWidths = 1.5f;
        /// <summary>
        /// The stretch that counts, by <see cref="Node.Index"/>: its sinuosity is reported and its fastest bank sets the
        /// time step. Nodes outside it are the river beyond the map, which brings bends in and carries them away.
        /// </summary>
        public float CountFrom = float.NegativeInfinity, CountTo = float.PositiveInfinity;

        /// <summary>
        /// The longest a length that follows river width is drawn (cells) on the map being generated
        /// (<see cref="LandscapeScaleSettings.FollowingLengthCeiling"/>), bound when a map's generation starts. Not set (a
        /// unit test, a tool): no ceiling. A property, so it is no tuning value of its own.
        /// </summary>
        public float LongestFollowingLength { get; set; } = float.PositiveInfinity;

        /// <summary>
        /// The spacing of a river's bends (cells) for a channel <paramref name="width"/> cells wide: the natural number of
        /// widths (<see cref="Principles.ChannelPlanform.MeanderWavelength"/>), never longer than
        /// <see cref="LongestFollowingLength"/>. The one place the growth of a river's bends reads its bend spacing. In double
        /// precision, as the law gives it: where the ceiling does not reach, every caller computes exactly what it did
        /// before the ceiling existed (bend growth is chaotic, so a rounding step here would change maps the rule leaves alone).
        /// </summary>
        public double BendSpacing(float width) =>
            Math.Min(Principles.ChannelPlanform.MeanderWavelength(width), LongestFollowingLength);

        /// <summary>
        /// How long the river has been moving, in the times it could have moved by its own width
        /// (<see cref="Principles.ChannelPlanform.AgeInWidths"/>). The bends grow for this long. Not
        /// set (a unit test): until a safety stop.
        /// </summary>
        public float AgeInWidths { get; set; } = float.PositiveInfinity;

        /// <summary>
        /// The river above the line is the same river, bends and all: the flow comes in at the top with the speed excess it has where it
        /// leaves the free stretch. Without it a straight inflow sends no new bends, and the ones there are pass out at the bottom.
        /// </summary>
        public bool RiverGoesOnUpstream { get; set; }

        /// <summary>
        /// The <see cref="Node.Index"/> of a node that stays exactly where it is, or NaN: where an island or basin stands in the river. The line is spaced out
        /// afresh at every step, which would carry a point within it along, and a loop cut off could take the point with it; so the line is
        /// spaced, and its necks are cut, on either side of the point.
        /// </summary>
        public float HeldIndex { get; set; } = float.NaN;

        public Settings Copy() => (Settings)MemberwiseClone();

        public bool Counts(Node node) => node.Index >= CountFrom && node.Index <= CountTo;
    }

    /// <summary>The line resampled to nodes one cell apart, with the nodes' properties interpolated.</summary>
    public static List<Node> Resample(IList<Node> line, float spacing = 1f)
    {
        var result = new List<Node>();
        if (line.Count == 0)
            return result;
        result.Add(line[0]);
        float carry = 0f;
        for (int i = 1; i < line.Count; i++)
        {
            Node a = line[i - 1], b = line[i];
            float length = MathF.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z));
            if (length <= 1e-6f)
                continue;
            float at = spacing - carry;
            while (at <= length)
            {
                result.Add(Lerp(a, b, at / length));
                at += spacing;
            }
            carry = length - (at - spacing);
        }
        Node last = line[line.Count - 1];
        Node end = result[result.Count - 1];
        if (MathF.Abs(end.X - last.X) + MathF.Abs(end.Z - last.Z) > 1e-4f)
            result.Add(last);
        return result;
    }

    private static Node Lerp(Node a, Node b, float t)
    {
        float L(float p, float q) => p + (q - p) * t;
        return new Node
        {
            X = L(a.X, b.X), Z = L(a.Z, b.Z), Width = L(a.Width, b.Width), Speed = L(a.Speed, b.Speed),
            Erodibility = L(a.Erodibility, b.Erodibility), Memory = L(a.Memory, b.Memory), FroudeSquared = L(a.FroudeSquared, b.FroudeSquared), Free = L(a.Free, b.Free),
            Room = L(a.Room, b.Room), AxisX = L(a.AxisX, b.AxisX), AxisZ = L(a.AxisZ, b.AxisZ), Index = L(a.Index, b.Index),
            Depth = L(a.Depth, b.Depth),
        };
    }

    /// <summary>
    /// Sinuosity P: the channel's length over the length of its valley (<see cref="Principles.ChannelPlanform.Sinuosity"/>). The valley
    /// is the path of the valley axis the nodes carry, so a river whose whole valley bends is not counted as winding for that.
    /// </summary>
    public static float SinuosityOf(IList<Node> line, Settings p = null)
    {
        if (line.Count < 2)
            return 1f;
        float length = 0f, valley = 0f;
        for (int i = 1; i < line.Count; i++)
        {
            if (p != null && !(p.Counts(line[i - 1]) && p.Counts(line[i])))
                continue;
            length += Dist(line[i - 1], line[i]);
            valley += MathF.Sqrt((line[i].AxisX - line[i - 1].AxisX) * (line[i].AxisX - line[i - 1].AxisX)
                                 + (line[i].AxisZ - line[i - 1].AxisZ) * (line[i].AxisZ - line[i - 1].AxisZ));
        }
        return (float)Principles.ChannelPlanform.Sinuosity(length, valley);
    }

    private static float Dist(Node a, Node b) => MathF.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z));

    /// <summary>Signed curvature of the line at each node (1 / cell): positive where it turns left. Read over about a channel width.</summary>
    public static float[] Curvature(IList<Node> line, float curvatureWidths)
    {
        int n = line.Count;
        var k = new float[n];
        for (int i = 1; i + 1 < n; i++)
        {
            int reach = Math.Max(1, (int)MathF.Round(curvatureWidths * line[i].Width * 0.5f));
            int a = Math.Max(0, i - reach), b = Math.Min(n - 1, i + reach);
            float ax = line[i].X - line[a].X, az = line[i].Z - line[a].Z;
            float bx = line[b].X - line[i].X, bz = line[b].Z - line[i].Z;
            float la = MathF.Sqrt(ax * ax + az * az), lb = MathF.Sqrt(bx * bx + bz * bz);
            if (la < 1e-6f || lb < 1e-6f)
                continue;
            float cross = ax * bz - az * bx, dot = ax * bx + az * bz;
            float turn = MathF.Atan2(cross, dot);
            k[i] = turn / (0.5f * (la + lb));
        }
        return k;
    }

    /// <summary>
    /// How much a high or rocky bank slows node <paramref name="i"/> on its way toward <paramref name="rate"/>'s outer side, from the ground at the
    /// bank it moves into, half a channel width away.
    /// </summary>
    private static float HighBank(List<Node> line, int i, float rate, Func<Node, float, float, float> bankHeight, Func<float, float, float> rockWear,
        Func<float, float, float> soil, WornGround worn)
    {
        Node nd = line[i], a = line[Math.Max(0, i - 1)], b = line[Math.Min(line.Count - 1, i + 1)];
        float tx = b.X - a.X, tz = b.Z - a.Z, tl = MathF.Sqrt(tx * tx + tz * tz);
        if (tl < 1e-6f || rate == 0f)
            return 1f;
        // The channel moves against the left normal where the rate is positive (see the step in Grow).
        float reach = (rate > 0f ? -0.5f : 0.5f) * nd.Width / tl;
        float x = nd.X - tz * reach, z = nd.Z + tx * reach;
        if (worn.At(x, z))
            return 1f;
        float height = bankHeight(nd, x, z), slowed = Principles.BankStress.HighBankRetreatFloat(nd.Depth, height);
        if (rockWear == null)
            return slowed;
        // The valley floor is what the river laid there, as deep as its channel (Limaye and Lamb 2014); higher ground is rock under its soil.
        float rock = Principles.BankStress.RockShareFloat(nd.Depth, height, soil == null ? nd.Depth : Math.Max(nd.Depth, soil(x, z)));
        return slowed * Principles.BankStress.MixedBankErodibilityFloat(1f, rockWear(x, z), rock);
    }

    /// <summary>
    /// The ground the channel has taken away: it is valley floor from then on, so a river that comes back finds no high bank there. This
    /// is how a winding river widens its valley. Kept finer than a map cell, because one passing bend shaves off less than a cell.
    /// </summary>
    private sealed class WornGround
    {
        private const int PerCell = 4;
        /// <summary>Just over a square's diagonal, so the ground marked and the bank looked at never share a square.</summary>
        private const float Inside = 1.5f / PerCell;
        private readonly bool[] taken;
        private readonly int sizeX, sizeZ;
        private readonly float originX, originZ;

        /// <summary>Covers the line and as far again as its longest side; a bank beyond that counts as never worn.</summary>
        public WornGround(List<Node> line)
        {
            float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
            foreach (Node nd in line)
            {
                x0 = Math.Min(x0, nd.X);
                z0 = Math.Min(z0, nd.Z);
                x1 = Math.Max(x1, nd.X);
                z1 = Math.Max(z1, nd.Z);
            }
            float around = 0.5f * Math.Max(x1 - x0, z1 - z0);
            originX = x0 - around;
            originZ = z0 - around;
            sizeX = (int)((x1 - x0 + 2f * around) * PerCell) + 1;
            sizeZ = (int)((z1 - z0 + 2f * around) * PerCell) + 1;
            taken = new bool[sizeX * sizeZ];
        }

        private int Square(float x, float z)
        {
            int ix = (int)MathF.Floor((x - originX) * PerCell), iz = (int)MathF.Floor((z - originZ) * PerCell);
            return ix < 0 || iz < 0 || ix >= sizeX || iz >= sizeZ ? -1 : iz * sizeX + ix;
        }

        public bool At(float x, float z)
        {
            int k = Square(x, z);
            return k >= 0 && taken[k];
        }

        /// <summary>Marks the strip just inside each bank of the channel.</summary>
        public void Take(List<Node> line)
        {
            float lx = 0f, lz = 0f, rx = 0f, rz = 0f;
            for (int i = 0; i < line.Count; i++)
            {
                Node nd = line[i], a = line[Math.Max(0, i - 1)], b = line[Math.Min(line.Count - 1, i + 1)];
                float tx = b.X - a.X, tz = b.Z - a.Z, tl = Math.Max(1e-6f, MathF.Sqrt(tx * tx + tz * tz));
                float off = Math.Max(0f, 0.5f * nd.Width - Inside) / tl;
                float lx1 = nd.X - tz * off, lz1 = nd.Z + tx * off, rx1 = nd.X + tz * off, rz1 = nd.Z - tx * off;
                for (int k = 1; i > 0 && k <= PerCell; k++)
                {
                    float t = (float)k / PerCell;
                    Mark(lx + (lx1 - lx) * t, lz + (lz1 - lz) * t);
                    Mark(rx + (rx1 - rx) * t, rz + (rz1 - rz) * t);
                }
                (lx, lz, rx, rz) = (lx1, lz1, rx1, rz1);
            }
        }

        private void Mark(float x, float z)
        {
            int k = Square(x, z);
            if (k >= 0)
                taken[k] = true;
        }
    }

    /// <summary>Grows the line for the age of the river (<see cref="Settings.AgeInWidths"/>), or to a safety stop. Ends stay where they are (their Free is 0).</summary>
    /// <param name="bankHeight">Height (m) of the ground above a node's water at a map position; none: every bank is level with the water.</param>
    /// <param name="rockWear">How easily the rock at a map position wears, against river sediment (1); none: every bank is sediment.</param>
    /// <param name="soil">Soil depth (m) at a map position; none: loose ground is only as deep as the river's channel.</param>
    public static Result Grow(IList<Node> start, Settings p, bool linearOnlyForTests = false, Func<Node, float, float, float> bankHeight = null,
        Func<float, float, float> rockWear = null, Func<float, float, float> soil = null)
    {
        List<Node> line = BesideHeld(new List<Node>(start), p, part => Resample(part));
        var result = new Result();
        WornGround worn = bankHeight != null && line.Count > 0 ? new WornGround(line) : null;
        float leaving = 0f, age = 0f, meanWidth = Math.Max(1f, line.Where(p.Counts).Select(nd => nd.Width).DefaultIfEmpty(1f).Average());
        float stepCells = Math.Max(p.StepCells, Math.Min(0.5f, p.StepWidths * meanWidth));
        int step = 0;
        for (; step < p.MaxSteps && line.Count >= 5 && line.Count <= p.MaxNodes; step++)
        {
            if (age >= p.AgeInWidths)
            {
                result.ReachedAge = true;
                break;
            }
            int n = line.Count;
            Node ends0 = line[0], ends1 = line[n - 1];
            float[] kappa = Curvature(line, p.CurvatureWidths);
            worn?.Take(line);
            // The speed excess along the outer bank, followed downstream through the bends (nodes are one cell apart).
            var memory = new float[n];
            var rate = new float[n];
            float carried = p.RiverGoesOnUpstream ? leaving : 0f, biggest = 1e-9f;
            for (int i = 0; i < n; i++)
            {
                Node nd = line[i];
                float length = Math.Max(nd.Memory, 1f);
                float source = (float)Principles.ChannelPlanform.BendExcessGradient(0.0, kappa[i], i > 0 ? kappa[i] - kappa[i - 1] : 0f,
                    nd.Width, length, nd.FroudeSquared, p.ScourFactor);
                // The decay over the step is taken exactly, so a memory of only a few cells stays stable.
                float keep = (float)Principles.ChannelPlanform.UpstreamMemory(1.0, length);
                carried = carried * keep + (1f - keep) * length * source;
                memory[i] = carried;
                rate[i] = (float)Principles.ChannelPlanform.BankMigrationSpeed(nd.Erodibility, nd.Speed, memory[i]) * nd.Free;
                if (bankHeight != null)
                    rate[i] *= HighBank(line, i, rate[i], bankHeight, rockWear, soil, worn);
                if (p.Counts(nd))
                    biggest = Math.Max(biggest, MathF.Abs(rate[i]));
            }
            // Where the river is last free to move: what the flow carries there is what it carries in at the top.
            int free = n - 1;
            while (free > 0 && line[free].Free < 1f)
                free--;
            leaving = memory[free];
            // Time is scaled so the fastest bank moves StepCells; the shape of growth is what the speeds decide.
            float dt = stepCells / biggest;
            age += dt / meanWidth;
            var move = new (float x, float z)[n];
            for (int i = 0; i < n; i++)
            {
                int a = Math.Max(0, i - 1), b = Math.Min(n - 1, i + 1);
                float tx = line[b].X - line[a].X, tz = line[b].Z - line[a].Z;
                float tl = MathF.Sqrt(tx * tx + tz * tz);
                if (tl < 1e-6f)
                    continue;
                // Left normal; the channel moves toward its outer bank, away from the centre of the bend.
                float nx = -tz / tl, nz = tx / tl;
                // Only a node outside the stretch that counts can be faster than the one that sets the step.
                float d = Math.Max(-stepCells, Math.Min(stepCells, -rate[i] * dt));
                move[i] = (nx * d, nz * d);
            }
            for (int i = 0; i < n; i++)
            {
                Node nd = line[i];
                nd.X += move[i].x;
                nd.Z += move[i].z;
                // The valley wall: the line cannot leave the valley floor.
                float ox = nd.X - nd.AxisX, oz = nd.Z - nd.AxisZ;
                float off = MathF.Sqrt(ox * ox + oz * oz);
                if (off > nd.Room && off > 1e-6f)
                {
                    nd.X = nd.AxisX + ox / off * nd.Room;
                    nd.Z = nd.AxisZ + oz / off * nd.Room;
                }
                if (p.MapSizeX > 0f)
                {
                    // The edge of the map is where water leaves: the line stays a channel and a half inside it.
                    // A channel and a half from the edge, but never nearer the edge than its own distance from a held end
                    // (those sit on the edge): the line leaves an end at 45 degrees or steeper and cannot run along the edge.
                    float dEnd = Math.Min(Dist(nd, ends0), Dist(nd, ends1));
                    float margin = Math.Min(p.EdgeWidths * nd.Width, dEnd);
                    nd.X = Math.Max(margin, Math.Min(p.MapSizeX - margin, nd.X));
                    nd.Z = Math.Max(margin, Math.Min(p.MapSizeZ - margin, nd.Z));
                }
                line[i] = nd;
            }
            line = BesideHeld(line, p, part => Resample(part));
            HoldAsAtStart(line, start);
            if (step % 8 == 7)
                line = BesideHeld(line, p, part => CutOff(part, p, result.Cutoffs));
        }
        result.Steps = step;
        result.Line = line;
        result.Sinuosity = SinuosityOf(line, p);
        result.AgeInWidths = age;
        return result;
    }

    /// <summary>
    /// Changes the line on either side of the held node (<see cref="Settings.HeldIndex"/>) by itself, the node staying as it is in both; the
    /// whole line at once where none is held.
    /// </summary>
    private static List<Node> BesideHeld(List<Node> line, Settings p, Func<List<Node>, List<Node>> change)
    {
        int held = float.IsNaN(p.HeldIndex) ? -1 : line.FindIndex(node => node.Index == p.HeldIndex);
        if (held <= 0 || held >= line.Count - 1)
            return change(line);
        Node stays = line[held];
        List<Node> above = change(line.GetRange(0, held + 1)), below = change(line.GetRange(held, line.Count - held));
        above[above.Count - 1] = stays;
        above.AddRange(below.Skip(1));
        return above;
    }

    /// <summary>
    /// How free each node is, read again from the starting line by its place along it. Resampling every step would otherwise smear a
    /// held point into its neighbours, and a junction would drift away from where the rivers meet.
    /// </summary>
    private static void HoldAsAtStart(List<Node> line, IList<Node> start)
    {
        for (int i = 0; i < line.Count; i++)
        {
            Node nd = line[i];
            int lo = Math.Max(0, Math.Min(start.Count - 1, (int)nd.Index)), hi = Math.Min(start.Count - 1, lo + 1);
            float t = Math.Max(0f, Math.Min(1f, nd.Index - lo));
            nd.Free = start[lo].Free + (start[hi].Free - start[lo].Free) * t;
            line[i] = nd;
        }
    }

    /// <summary>
    /// The line with every neck cut off (<see cref="Settings.CutoffWidths"/>), for a line moved after its bends were grown; both ends
    /// stay. Null where the river nowhere comes back to itself.
    /// </summary>
    public static List<Node> WithoutNecks(IList<Node> line, Settings p)
    {
        List<Node> now = Resample(line);
        var cutoffs = new List<List<Node>>();
        int cuts;
        do
        {
            cuts = cutoffs.Count;
            now = CutOff(now, p, cutoffs);
        }
        while (cutoffs.Count > cuts);
        return cuts > 0 ? now : null;
    }

    /// <summary>
    /// Neck cutoffs: where two reaches of the channel, a good way apart along it, have come within <see cref="Settings.CutoffWidths"/>
    /// channel widths, the river takes the short way and the loop between is left behind.
    /// </summary>
    private static List<Node> CutOff(List<Node> line, Settings p, List<List<Node>> cutoffs)
    {
        int n = line.Count;
        for (int i = 0; i < n; i++)
        {
            float gap = p.CutoffWidths * line[i].Width;
            int minLoop = (int)MathF.Ceiling(p.CutoffMinLoopWidths * line[i].Width);
            // Nodes are at most one cell apart along the line, so a node d cells away cannot come within the gap for another
            // d - gap nodes: those are skipped (less one, for rounding) (the same cutoff is found, without comparing every pair).
            for (int j = i + minLoop; j < n; j += Math.Max(1, (int)(Dist(line[i], line[j]) - gap) - 1))
            {
                if (Dist(line[i], line[j]) < gap)
                {
                    cutoffs.Add(line.GetRange(i, j - i + 1));
                    var joined = new List<Node>(line.GetRange(0, i + 1));
                    joined.AddRange(line.GetRange(j, n - j));
                    return Resample(joined);
                }
            }
        }
        return line;
    }
}
