using System;
using System.Collections.Generic;
using System.Linq;

namespace LivingLandscapes.Geology;

/// <summary>
/// The starting bed of a world river's antecedent course (issue #186, river-boundary plan W2). Pure, no game types, so unit tests link this file.
/// A river never flows uphill: the bed along the course only falls, however the ground rises and dips beside it.
/// </summary>
public static class RiverBed
{
    /// <summary>
    /// The bed along a course, in course order from upstream, ending at the course's outlet at <paramref name="baseLevel"/>.
    /// Never above the ground less <paramref name="depth"/> (it is entrenched), never rising, never below the base level the water
    /// leaves at (a bed below its own outlet is a pit), and falling evenly in the share of the way left to the outlet:
    /// bed(k) = base + (U(k) - base) x (left / total), U(k) = the running minimum of ground - depth, held at or above the base level.
    /// </summary>
    public static float[] Grade(float[] ground, float depth, float baseLevel)
    {
        int m = ground.Length;
        var bed = new float[m];
        float upper = float.PositiveInfinity;
        for (int k = 0; k < m; k++)
        {
            upper = Math.Min(upper, ground[k] - depth);
            float u = Math.Max(upper, baseLevel);
            float left = m > 1 ? (m - 1 - k) / (float)(m - 1) : 0f;
            bed[k] = baseLevel + (u - baseLevel) * left;
        }
        return bed;
    }
}

/// <summary>
/// The world rivers' courses as a prescribed flow path (issue #186, river-boundary plan W2b): a boundary condition of the erosion
/// model, not a starting guess. Pure, no game types.
/// </summary>
public static class PrescribedCourse
{
    /// <summary>
    /// A grown bend that touches itself closes a loop the water cannot follow (a cell with two successors would send it round
    /// the loop for ever): the loop is cut, as a neck cutoff takes it off the course.
    /// </summary>
    public static System.Collections.Generic.List<int> EraseLoops(System.Collections.Generic.IEnumerable<int> cells)
    {
        var result = new System.Collections.Generic.List<int>();
        var at = new System.Collections.Generic.Dictionary<int, int>();
        foreach (int c in cells)
        {
            if (at.TryGetValue(c, out int k))
            {
                for (int j = result.Count - 1; j > k; j--)
                {
                    at.Remove(result[j]);
                    result.RemoveAt(j);
                }
            }
            else
            {
                at[c] = result.Count;
                result.Add(c);
            }
        }
        return result;
    }

    /// <summary>The cells with a cell equal to its predecessor dropped.</summary>
    public static System.Collections.Generic.List<int> Dedupe(System.Collections.Generic.IEnumerable<int> cells)
    {
        var result = new System.Collections.Generic.List<int>();
        foreach (int c in cells)
        {
            if (result.Count == 0 || result[result.Count - 1] != c)
                result.Add(c);
        }
        return result;
    }

    /// <summary>
    /// Cuts the ground along a course's drainage (<paramref name="receivers"/>: each course cell's bound receiver, -1 elsewhere, as
    /// <see cref="PrescribedReceivers"/> makes it) so every course cell lies at least <paramref name="fall"/> above the cell it drains
    /// to: a course must never step uphill, and with a fall &gt; 0 the drainage's highest-first order keeps every donor before its
    /// receiver. The cut follows the one drainage tree the cells are bound to (donors first), so two legs that pass the same cells
    /// in different orders cannot contradict each other. Heights only go down, and never below <paramref name="floor"/>
    /// (<see cref="HeldUp"/>). Returns how many cells were lowered.
    /// </summary>
    public static int CutDownhill(float[] ground, int[] receivers, float fall = 0f, float[] floor = null)
    {
        var target = new bool[receivers.Length];
        for (int c = 0; c < receivers.Length; c++)
        {
            if (receivers[c] >= 0)
                target[receivers[c]] = true;
        }
        int lowered = 0;
        foreach (int c in RiverEntryRules.DonorsFirst(receivers, i => receivers[i] >= 0 || target[i]))
        {
            int r = receivers[c];
            if (r < 0)
                continue;
            float to = floor == null ? ground[c] - fall : Math.Max(floor[r], ground[c] - fall);
            if (ground[r] > to)
            {
                ground[r] = to;
                lowered++;
            }
        }
        return lowered;
    }

    /// <summary>
    /// The course of the river that leaves the map (owner 2026-12-28, issue #403): the first leg, which runs to the exit, and of the
    /// legs that bring a river in the one that brings the most water. The other legs are rivers that join it: they end at its bank
    /// like any other channel.
    /// </summary>
    public static bool[] LeavingRiver(IReadOnlyList<IReadOnlyList<int>> legs, float[] inflow)
    {
        var on = new bool[inflow.Length];
        IReadOnlyList<int> largest = null;
        foreach (IReadOnlyList<int> leg in legs)
        {
            if (leg.Count > 0 && inflow[leg[0]] > (largest == null ? 0f : inflow[largest[0]]))
                largest = leg;
        }
        foreach (IReadOnlyList<int> leg in new[] { legs.Count > 0 ? legs[0] : null, largest })
        {
            for (int k = 0; leg != null && k < leg.Count; k++)
                on[leg[k]] = true;
        }
        return on;
    }

    /// <summary>
    /// How far down the water of a course that reaches another river's bank can stand: that river holds it up (backwater), so each
    /// cell lies above the level at the bank by the routing's own rise per cell (<paramref name="rise"/>). Negative infinity off
    /// such a course.
    /// </summary>
    /// <param name="river">The river cell each bound cell's water reaches (<see cref="RiverBodies.River"/>): its level is the bank's.</param>
    public static float[] HeldUp(int[] receivers, bool[] bound, int[] river, float[] level, float rise)
    {
        var floor = new float[receivers.Length];
        for (int c = 0; c < floor.Length; c++)
            floor[c] = float.NegativeInfinity;
        List<int> order = RiverEntryRules.DonorsFirst(receivers, i => receivers[i] >= 0).ToList();
        for (int k = order.Count - 1; k >= 0; k--)
        {
            int c = order[k], r = receivers[c];
            if (r >= 0 && !bound[c])
                floor[c] = (bound[r] ? level[river[r]] : floor[r]) + rise;
        }
        return floor;
    }

    /// <summary>
    /// The course receivers that still bind once rivers are bodies of water: not from or to a cell in another river's body
    /// (<paramref name="bound"/>), whose level is that river's.
    /// </summary>
    public static int[] OutsideBodies(int[] receivers, bool[] bound)
    {
        var kept = (int[])receivers.Clone();
        for (int c = 0; c < kept.Length; c++)
        {
            if (kept[c] >= 0 && (bound[c] || bound[kept[c]]))
                kept[c] = -1;
        }
        return kept;
    }

    /// <summary>
    /// The receiver each course cell is bound to: the next cell along its leg (-1 elsewhere). <paramref name="legs"/> are cell paths
    /// in flow order, the exit leg first: where legs share a cell, the leg listed first decides (the way toward the exit), so
    /// tributaries join the exit river by construction. A leg that returns to a cell it already passed drops the loop in between
    /// (<see cref="EraseLoops"/>, a neck cutoff): bound cell to next cell with the loop left in, the cell that closes it would be
    /// bound to nothing and the river would end there. A step that would close a loop across legs is skipped.
    /// </summary>
    public static int[] PrescribedReceivers(int cellCount, System.Collections.Generic.IReadOnlyList<System.Collections.Generic.IReadOnlyList<int>> legs)
    {
        var receiver = new int[cellCount];
        for (int i = 0; i < cellCount; i++)
            receiver[i] = -1;
        foreach (var drawn in legs)
        {
            System.Collections.Generic.List<int> leg = EraseLoops(drawn);
            for (int k = 0; k + 1 < leg.Count; k++)
            {
                int a = leg[k], b = leg[k + 1];
                if (a == b || receiver[a] >= 0 || Reaches(receiver, b, a))
                    continue;
                receiver[a] = b;
            }
        }
        return receiver;
    }

    /// <summary>
    /// The drainage area each course cell carries for the rivers entering at <paramref name="starts"/> (<paramref name="amounts"/>:
    /// the area each brings in): every river's amount is added once to each cell its water passes, following the bound receivers
    /// (<paramref name="receivers"/>, as <see cref="PrescribedReceivers"/> makes them) from its start to where the binding ends.
    /// By mass conservation the result never falls downstream over the cells not skipped, however the legs the courses were drawn from overlap: a tributary
    /// whose drawn leg touches the exit river before the meeting joins it there, and its water is not counted again further on
    /// (issue #377). Cells where <paramref name="skip"/> holds (base-level cells, which the course does not bind) get nothing.
    /// </summary>
    public static float[] CourseFlow(int[] receivers, System.Collections.Generic.IReadOnlyList<int> starts,
        System.Collections.Generic.IReadOnlyList<float> amounts, bool[] skip = null)
    {
        var flow = new float[receivers.Length];
        for (int e = 0; e < starts.Count; e++)
        {
            for (int c = starts[e], step = 0; c >= 0 && step <= receivers.Length; c = receivers[c], step++)
            {
                if (skip == null || !skip[c])
                    flow[c] += amounts[e];
            }
        }
        return flow;
    }

    /// <summary>
    /// The point on any of the <paramref name="paths"/> (polylines) nearest to (<paramref name="x"/>, <paramref name="z"/>): the foot of
    /// the perpendicular on the nearest segment, or the nearest end of it. False when there is no path point at all.
    /// </summary>
    public static bool NearestOnPaths(System.Collections.Generic.IReadOnlyList<System.Collections.Generic.IReadOnlyList<(float x, float z)>> paths,
        float x, float z, out float nearestX, out float nearestZ)
    {
        nearestX = x;
        nearestZ = z;
        float best = float.MaxValue;
        bool found = false;
        foreach (var path in paths)
        {
            for (int k = 0; k < path.Count; k++)
            {
                (float ax, float az) = path[k];
                (float bx, float bz) = k + 1 < path.Count ? path[k + 1] : path[k];
                float dx = bx - ax, dz = bz - az;
                float length2 = dx * dx + dz * dz;
                float t = length2 > 0f ? Math.Max(0f, Math.Min(1f, ((x - ax) * dx + (z - az) * dz) / length2)) : 0f;
                float px = ax + t * dx, pz = az + t * dz;
                float d = (px - x) * (px - x) + (pz - z) * (pz - z);
                if (d < best)
                {
                    best = d;
                    nearestX = px;
                    nearestZ = pz;
                    found = true;
                }
            }
        }
        return found;
    }

    /// <summary>
    /// Opens the closed basins a course runs through, for a course that moved after the basins were judged (the bends a river
    /// grows). The test is the one <c>Outlets.CloseBasins</c> judges by: a hollow is fed from beyond the map if any of its cells
    /// below the spill level lies on the course, and then none of it is closed. <paramref name="basin"/> is the hollow each cell
    /// belongs to as recorded there (-1: in no closed hollow), dry ground above the lake and every pool of the hollow included.
    /// Its <paramref name="sink"/> cells lose their mark and their <paramref name="baseLevel"/>, so the water drains on over the rim.
    /// Returns the hollows opened.
    /// </summary>
    public static int OpenBasinsOnCourse(int[] basin, bool[] sink, float[] baseLevel, System.Collections.Generic.IReadOnlyList<System.Collections.Generic.IReadOnlyList<int>> legs)
    {
        var fed = new System.Collections.Generic.HashSet<int>();
        foreach (var leg in legs)
        {
            foreach (int c in leg)
            {
                if (basin[c] >= 0)
                    fed.Add(basin[c]);
            }
        }
        if (fed.Count == 0)
            return 0;
        for (int i = 0; i < basin.Length; i++)
        {
            if (basin[i] < 0 || !fed.Contains(basin[i]))
                continue;
            basin[i] = -1;
            if (sink[i])
            {
                sink[i] = false;
                baseLevel[i] = float.NaN;
            }
        }
        return fed.Count;
    }

    private static bool Reaches(int[] receiver, int from, int target)
    {
        for (int c = from, step = 0; c >= 0 && step <= receiver.Length; c = receiver[c], step++)
        {
            if (c == target)
                return true;
        }
        return false;
    }
}

/// <summary>
/// The channels of a drainage tree (rules V1, V2): each channel runs from its source down to where it joins a larger one, keeping
/// the larger donor's identity through each junction. Pure, no game types, so unit tests link this file.
/// </summary>
public static class ChannelTree
{
    /// <summary>The channels of one drainage tree, by channel index.</summary>
    public sealed class Channels
    {
        /// <summary>Each channel's cells, upstream to downstream; a channel that joins another ends on the junction cell.</summary>
        public readonly List<List<int>> Courses = new List<List<int>>();

        /// <summary>Each channel's stream order (Strahler): 1 for a source channel, one more where two of equal order join.</summary>
        public readonly List<int> Orders = new List<int>();

        /// <summary>The channel each one joins at its last cell (-1: it runs to the end of the tree).</summary>
        public readonly List<int> Parents = new List<int>();
    }

    /// <summary>
    /// The channel cells with every donor before its receiver; among the cells whose donors are all done, the smallest drainage
    /// area comes first. The drainage tree decides the order, the area only ranks cells the tree does not relate: where area
    /// grows downstream (as it does by mass conservation) this is the order by area, and where an area is wrong the order still
    /// follows the water (issue #377: a cell handled before its donor was attached to an unrelated channel).
    /// </summary>
    public static List<int> UpstreamFirst(int[] receiver, float[] area, Func<int, bool> isChannel)
    {
        // Equal areas (a world river's entry makes neighbouring cells' areas equal in a float) are ranked by the tree itself.
        List<int> byTree = RiverEntryRules.DonorsFirst(receiver, isChannel);
        var rank = new int[receiver.Length];
        var pending = new int[receiver.Length];
        for (int i = 0; i < byTree.Count; i++)
        {
            int c = byTree[i];
            rank[c] = i;
            int r = receiver[c];
            if (r >= 0 && isChannel(r))
                pending[r]++;
        }
        var ready = new SortedSet<int>(Comparer<int>.Create((a, b) =>
        {
            int d = area[a].CompareTo(area[b]);
            return d != 0 ? d : rank[a].CompareTo(rank[b]);
        }));
        foreach (int c in byTree)
        {
            if (pending[c] == 0)
                ready.Add(c);
        }
        var order = new List<int>(byTree.Count);
        while (ready.Count > 0)
        {
            int c = ready.Min;
            ready.Remove(c);
            order.Add(c);
            int r = receiver[c];
            if (r >= 0 && isChannel(r) && --pending[r] == 0)
                ready.Add(r);
        }
        return order;
    }

    /// <summary>
    /// Cuts the drainage tree (<paramref name="receiver"/>) into channels over the cells where <paramref name="isChannel"/> holds.
    /// At a junction the donor with the larger drainage area keeps its channel; the others end there, joining it.
    /// </summary>
    public static Channels Assign(int[] receiver, float[] area, Func<int, bool> isChannel)
    {
        int n = receiver.Length;
        // Channel donors of each channel cell.
        var donors = new List<int>[n];
        for (int c = 0; c < n; c++)
        {
            if (!isChannel(c))
                continue;
            int r = receiver[c];
            if (r >= 0 && isChannel(r))
                (donors[r] ??= new List<int>()).Add(c);
        }
        var channelOf = new int[n];
        var order = new int[n];
        var result = new Channels();
        foreach (int c in UpstreamFirst(receiver, area, isChannel))
        {
            List<int> from = donors[c];
            int main = -1, top = 0, topCount = 0;
            if (from != null)
            {
                foreach (int d in from)
                {
                    if (main < 0 || area[d] > area[main])
                        main = d;
                    if (order[d] > top)
                    {
                        top = order[d];
                        topCount = 1;
                    }
                    else if (order[d] == top)
                        topCount++;
                }
            }
            order[c] = Principles.DrainageNetwork.StrahlerOrder(top, topCount);
            if (main < 0)
            {
                channelOf[c] = result.Courses.Count;
                result.Courses.Add(new List<int>());
                result.Orders.Add(0);
                result.Parents.Add(-1);
            }
            else
                channelOf[c] = channelOf[main];
            result.Courses[channelOf[c]].Add(c);
            result.Orders[channelOf[c]] = Math.Max(result.Orders[channelOf[c]], order[c]);
            // The smaller donors end here, joining this channel.
            if (from == null)
                continue;
            foreach (int d in from)
            {
                if (d == main)
                    continue;
                result.Courses[channelOf[d]].Add(c);
                result.Parents[channelOf[d]] = channelOf[c];
            }
        }
        return result;
    }
}

/// <summary>
/// Which channel cells lie inside the water of a wider channel (issue #403). Pure, no game types, so unit tests link this file.
/// One definition for the routing surface, the drawing step and the reports.
/// </summary>
public static class ChannelReach
{
    /// <summary>
    /// Half a cell: a cell lies within a reach when its centre is closer than the reach plus this, so the cell the reach ends
    /// in counts. One figure for the bodies of water the water is routed on (<see cref="RiverBodies"/>), the drawing step and
    /// <see cref="Hosts"/>.
    /// </summary>
    public const float HalfCell = 0.5f;

    /// <summary>
    /// The stream each channel cell belongs to: a stream starts at a cell no other cell names as its main donor's receiver,
    /// and runs down through every junction where it is the main donor. -1 off the channels.
    /// </summary>
    /// <param name="cells">The channel cells, every donor before its receiver.</param>
    /// <param name="receiver">The cell each cell drains to, -1 for none.</param>
    /// <param name="main">The main donor of each cell, -1 for none.</param>
    public static int[] Streams(IReadOnlyList<int> cells, int[] receiver, int[] main)
    {
        var stream = new int[receiver.Length];
        for (int i = 0; i < stream.Length; i++)
            stream[i] = -1;
        int count = 0;
        foreach (int c in cells)
        {
            if (stream[c] < 0)
                stream[c] = count++;
            int r = receiver[c];
            if (r >= 0 && main[r] == c)
                stream[r] = stream[c];
        }
        return stream;
    }

    /// <summary>
    /// The channel cell whose water each cell lies in (issue #403: a river is one body of water across its width). A cell
    /// lies in the water of a channel cell when its centre is closer to it than that cell's <paramref name="reach"/> plus
    /// <see cref="HalfCell"/>. A river's water covers the narrower channel, never the other way round: a cell in the water of
    /// several streams lies in the widest one's, and of each stream it takes the nearest cell (of two equally near, the wider).
    /// A channel cell lies only in the water of a cell of another stream that is wider than it; cells of one stream never hold
    /// each other. -1: in no other water.
    /// </summary>
    /// <param name="stream">The stream of each channel cell (<see cref="Streams"/>), -1 off the channels.</param>
    /// <param name="width">Channel width per cell (cells).</param>
    /// <param name="reach">How far a cell's water reaches to either side of it (cells); 0 or less: no water of its own.</param>
    /// <param name="held">Cells that never lie in another's water (a prescribed course, an outlet), or null.</param>
    /// <param name="level">The water surface per cell, or null. With it a cell lies only with a cell that stands no higher than itself:
    /// a river falls along its course, so water beside it that is a little lower than the nearest stretch is level with the river
    /// farther down, and runs on to there.</param>
    public static int[] Hosts(IReadOnlyList<int> cells, int[] stream, float[] width, Func<int, float> reach, int sizeX, int sizeZ,
        Func<int, bool> held = null, float[] level = null)
    {
        int n = stream.Length;
        var host = new int[n];
        // The nearest cell of the stream being worked through, before it is weighed against the streams before it.
        var nearest = new int[n];
        var distance = new float[n];
        for (int i = 0; i < n; i++)
            host[i] = nearest[i] = -1;
        var touched = new List<int>();
        int working = -1;
        void Weigh()
        {
            foreach (int i in touched)
            {
                if (host[i] < 0 || width[nearest[i]] > width[host[i]])
                    host[i] = nearest[i];
                nearest[i] = -1;
            }
            touched.Clear();
        }
        foreach (int c in Enumerable.OrderBy(cells, c => stream[c]))
        {
            if (stream[c] != working)
                Weigh();
            working = stream[c];
            float own = reach(c);
            if (!(own > 0f))
                continue;
            float edge = own + HalfCell;
            int span = (int)Math.Ceiling(edge), cx = c % sizeX, cz = c / sizeX;
            for (int dz = -span; dz <= span; dz++)
            {
                for (int dx = -span; dx <= span; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ)
                        continue;
                    int i = z * sizeX + x;
                    if (i == c || (stream[i] >= 0 && (stream[i] == stream[c] || !(width[c] > width[i]))))
                        continue;
                    float r = MathF.Sqrt(dx * dx + dz * dz);
                    if (r >= edge || (level != null && level[i] < level[c]) || (held != null && held(i)))
                        continue;
                    if (nearest[i] < 0)
                        touched.Add(i);
                    if (nearest[i] < 0 || r < distance[i] || (r == distance[i] && width[c] > width[nearest[i]]))
                    {
                        nearest[i] = c;
                        distance[i] = r;
                    }
                }
            }
        }
        Weigh();
        return host;
    }
}

/// <summary>
/// The bodies of water of a map's channels (issue #403, owner 2026-12-27): across its width a river's water is level, and
/// water that reaches a river's width is the river's from there on. A cell in a channel cell's water (<see cref="Host"/>,
/// from <see cref="ChannelReach.Hosts"/>) is cut down to that cell's level and hands its water straight to it
/// (<see cref="Bound"/>): no water gathers inside a river's width and no channel begins there. Ground inside the width
/// that lies below the river's level is the river's bed there, under water at the river's level. A lower channel is not:
/// water does not run uphill into a river. A river leaves its bed at the edge of its body (<see cref="BankCells"/>).
/// Pure, no game types.
/// </summary>
public sealed class RiverBodies
{
    /// <summary>The channel cell whose water each cell lies in, -1 for none.</summary>
    public int[] Host { get; }

    /// <summary>Whether a cell hands its water straight to its <see cref="Host"/> (<see cref="Bind"/>).</summary>
    public bool[] Bound { get; }

    /// <summary>How many hand-overs a cell's water takes to reach a cell that hands on to nobody (0 for a cell not bound).</summary>
    public int[] Rank { get; }

    /// <summary>The cell a bound cell's water reaches at the end of its hand-overs; the cell itself where not bound.</summary>
    public int[] River { get; }

    /// <summary>
    /// The surface without the rivers' bodies: as it stood before any cell was brought to a river's level (<see cref="Level"/>);
    /// null before that. The refill fills its hollows too, so where water stands it is that water's surface, not the bottom under it.
    /// </summary>
    public float[] Outside { get; private set; }

    /// <summary>The channel cell within whose drawn width each cell lies, whether or not it is handed over; -1 for none.</summary>
    private readonly int[] within;

    private int[] hostsFirst;
    private int[] stream;
    private readonly int sizeX, sizeZ;
    private Dictionary<int, List<int>> rims;

    /// <param name="host">The channel cell whose water each cell lies in (<see cref="ChannelReach.Hosts"/>).</param>
    /// <param name="stream">The stream of each channel cell (<see cref="ChannelReach.Streams"/>), or null: every cell its own.
    /// A river's body is the water of all the cells of its stream.</param>
    /// <param name="within">As <paramref name="host"/>, with the cells that are never handed over (exits, a held course) too, or
    /// null where there are none: no ground outside a river's bank lies within its own width.</param>
    public RiverBodies(int[] host, int sizeX, int sizeZ, int[] stream = null, int[] within = null)
    {
        Host = host;
        this.within = (int[])(within ?? host).Clone();
        this.stream = stream;
        this.sizeX = sizeX;
        this.sizeZ = sizeZ;
        int n = host.Length;
        Bound = new bool[n];
        Rank = new int[n];
        River = new int[n];
        for (int i = 0; i < n; i++)
            River[i] = i;
        Order();
    }

    private void Order()
    {
        int[] host = Host;
        int n = host.Length;
        // Cells in the order of their distance from the end of their chain of hosts: a host always before the cells it holds.
        var depth = new int[n];
        var chain = new List<int>();
        var held = new List<int>();
        for (int i = 0; i < n; i++)
        {
            if (host[i] < 0 || depth[i] > 0)
                continue;
            chain.Clear();
            int c = i;
            while (host[c] >= 0 && depth[c] == 0 && chain.Count <= n)
            {
                chain.Add(c);
                c = host[c];
            }
            int d = host[c] >= 0 ? depth[c] : 0;
            for (int k = chain.Count - 1; k >= 0; k--)
                depth[chain[k]] = ++d;
        }
        for (int i = 0; i < n; i++)
        {
            if (host[i] >= 0)
                held.Add(i);
        }
        held.Sort((a, b) => depth[a] != depth[b] ? depth[a].CompareTo(depth[b]) : a.CompareTo(b));
        hostsFirst = held.ToArray();
    }

    /// <summary>
    /// Before the hollow fill: decides which cells are in a body and brings each to the level of the channel cell it lies
    /// with, a host before the cells it holds: cut down to it, or under water up to it where the ground lies lower (the
    /// river's bed there). In the body: a cell in a channel cell's water (<see cref="Host"/>) that is joined to it: neither it
    /// nor any cell on the straight line to its host is another channel running below the host's level (water does not run
    /// uphill into a river, and ground beyond such a channel is cut off from it). The fill that follows then sees the river's level, and raises whatever drains into the body to
    /// suit. Returns how many cells are in a body.
    /// </summary>
    public int Level(float[] ground)
    {
        int bound = 0;
        rims = null;
        // The levels the channels ran at before any cell is brought to its host's.
        float[] ran = Outside = (float[])ground.Clone();
        foreach (int i in hostsFirst)
        {
            int h = Host[i];
            Bound[i] = Joined(i, h, ran, ground[h]);
            Rank[i] = 0;
            River[i] = i;
            if (!Bound[i])
                continue;
            ground[i] = ground[h];
            Rank[i] = Rank[h] + 1;
            River[i] = River[h];
            bound++;
        }
        return bound;
    }

    /// <summary>
    /// After the hollow fill: each cell in a body takes its host's level exactly and hands its water straight to it
    /// (<paramref name="receiver"/>). A cell the fill left below its host (inside a filled hollow, whose surface falls toward
    /// its spill) leaves the body and keeps the fill's own way: nothing is raised after the fill, so no cell ever drains to a
    /// higher one. Returns how many cells hand over.
    /// </summary>
    public int Bind(float[] ground, int[] receiver)
    {
        int bound = 0;
        rims = null;
        foreach (int i in hostsFirst)
        {
            if (!Bound[i])
                continue;
            int h = Host[i];
            if (ground[i] < ground[h])
            {
                Bound[i] = false;
                Rank[i] = 0;
                River[i] = i;
                continue;
            }
            ground[i] = ground[h];
            receiver[i] = h;
            Rank[i] = Rank[h] + 1;
            River[i] = River[h];
            bound++;
        }
        return bound;
    }

    /// <summary>
    /// After the water was routed: every cell that lies in the water of a channel as wide as it came out (<paramref name="host"/>)
    /// and is not handed over yet is handed over where it lies: brought down to its host's level, its water sent straight to it.
    /// Nothing else on the surface changes, so no channel takes another course; a cell once handed over stays so, and goes over to
    /// another stretch of river only where that runs lower. The hand-overs can only grow and their levels only fall, so repeating
    /// this after each routing ends. A cell lower than its host, or cut off from it by a lower
    /// channel, is not in its water. Returns how many cells were handed over now.
    /// </summary>
    /// <param name="host">The channel cell whose water each cell lies in (<see cref="ChannelReach.Hosts"/>); no host is itself handed over.</param>
    /// <param name="streams">The stream of each channel cell on the routing <paramref name="host"/> was read from.</param>
    public int HandOver(int[] host, int[] streams, float[] ground, int[] receiver)
    {
        rims = null;
        stream = streams;
        var joining = new List<int>();
        for (int i = 0; i < host.Length; i++)
        {
            int h = host[i];
            if (h < 0 || (Bound[i] ? !(ground[h] < ground[i]) : ground[i] < ground[h]))
                continue;
            if (Joined(i, h, ground, ground[h]))
                joining.Add(i);
        }
        if (joining.Count == 0)
            return 0;
        for (int i = 0; i < Host.Length; i++)
        {
            if (!Bound[i])
                Host[i] = -1;
        }
        foreach (int i in joining)
        {
            Host[i] = host[i];
            Bound[i] = true;
        }
        Order();
        // A river handed over to a wider one takes the cells it holds down with it.
        foreach (int i in hostsFirst)
        {
            int h = Host[i];
            ground[i] = ground[h];
            receiver[i] = h;
            Rank[i] = Rank[h] + 1;
            River[i] = River[h];
        }
        return joining.Count;
    }

    /// <summary>
    /// Order for working through cells highest first when a bound cell has exactly its host's height: of two cells of the
    /// same height, the one with more hand-overs still to make comes first, so a cell is always done before the cell it
    /// hands its water to. No height is changed.
    /// </summary>
    public static int HighestFirst(float[] ground, RiverBodies bodies, int a, int b)
    {
        int byHeight = ground[b].CompareTo(ground[a]);
        return byHeight != 0 || bodies == null ? byHeight : bodies.Rank[b].CompareTo(bodies.Rank[a]);
    }

    /// <summary>
    /// The neighbours of the river's line at <paramref name="c"/> its water can run on to: not the cells in the body of its own
    /// stream, which hold its own water. For a channel with no body these are its eight neighbours. A cell that is itself bound
    /// has none: its water is the river's.
    /// </summary>
    public IReadOnlyList<int> WaysOn(int c)
    {
        var ways = new List<int>(8);
        if (Bound[c])
            return ways;
        int own = StreamOf(c);
        Around(c, j =>
        {
            if (!(Bound[j] && StreamOf(River[j]) == own))
                ways.Add(j);
        });
        return ways;
    }

    /// <summary>
    /// The cells just outside the bank of the river at <paramref name="c"/>: next to a cell that hands its water to it, and
    /// neither in the body of its stream (the cells bound to any cell of the stream) nor on that stream's line, nor anywhere
    /// else within its width (the exits at its mouth, a lower channel in its bed): a river leaves its bed at its bank only.
    /// Empty for a channel with no body and for a bound cell.
    /// </summary>
    public IReadOnlyList<int> BankCells(int c)
    {
        if (rims == null)
        {
            rims = new Dictionary<int, List<int>>();
            var seenFor = new int[Host.Length];
            for (int i = 0; i < seenFor.Length; i++)
                seenFor[i] = -1;
            foreach (int i in Enumerable.OrderBy(hostsFirst, i => River[i]))
            {
                if (!Bound[i])
                    continue;
                int river = River[i], body = StreamOf(river);
                Around(i, j =>
                {
                    if (seenFor[j] == river || StreamOf(River[j]) == body || (within[j] >= 0 && StreamOf(within[j]) == body))
                        return;
                    seenFor[j] = river;
                    if (!rims.TryGetValue(river, out List<int> rim))
                        rims[river] = rim = new List<int>();
                    rim.Add(j);
                });
            }
        }
        return rims.TryGetValue(c, out List<int> bank) ? bank : (IReadOnlyList<int>)Array.Empty<int>();
    }

    /// <summary>
    /// Whether a division chosen at <paramref name="c"/> onto <paramref name="second"/> still stands on the surface
    /// <paramref name="ground"/> once more cells were handed over: the water still falls to it from the river and from the cell it
    /// leaves by (<paramref name="wayOut"/>), and the river has not itself taken the ground it left onto (a river divides at its
    /// bank, not inside its own water).
    /// </summary>
    public bool StillDivides(int c, int second, int wayOut, float[] ground) =>
        ground[second] < ground[c] && ground[wayOut] >= ground[second]
        && !(Bound[second] && StreamOf(River[second]) == StreamOf(c));

    /// <summary>
    /// The lowest place just outside the bank of the river at <paramref name="c"/> (<see cref="BankCells"/>) that its water can run
    /// down to on the surface <paramref name="ground"/>, by <see cref="Outside"/>; -1 for none.
    /// </summary>
    public int LowestOutside(int c, float[] ground)
    {
        int lowest = -1;
        foreach (int j in BankCells(c))
        {
            if (ground[j] < ground[c] && (lowest < 0 || Outside[j] < Outside[lowest]))
                lowest = j;
        }
        return lowest;
    }

    /// <summary>
    /// The share of a river's water that leaves its bed over its bank (owner 2026-12-28): none until its water stands
    /// <paramref name="critical"/> of its own depths above what lies outside (<see cref="Principles.Backwater.Avulses"/>); then by
    /// how well each way carries it (Manning conveyance): the river its own depth on its own fall, the way out the depth that
    /// stands over <paramref name="outside"/> on the fall to it.
    /// </summary>
    /// <param name="level">The river's water level (m).</param>
    /// <param name="depth">The river's depth (m).</param>
    /// <param name="next">The water level of the river's next cell (m), <paramref name="run"/> metres on.</param>
    /// <param name="outside">Outside the bank: the ground, or the surface of the water standing there (m), <paramref name="wayRun"/> metres off.</param>
    public static float ShareOverBank(float level, float depth, float next, float run, float outside, float wayRun, float critical)
    {
        float superelevation = Principles.Backwater.SuperelevationFloat(level - depth, depth, outside);
        if (!Principles.Backwater.Avulses(superelevation, critical))
            return 0f;
        float river = (float)Principles.FlowResistance.Conveyance(depth, (level - next) / run, 1);
        float way = (float)Principles.FlowResistance.Conveyance(Principles.Backwater.OverbankDepthFloat(depth, superelevation), (level - outside) / wayRun, 1);
        return way > 0f ? way / (river + way) : 0f;
    }

    /// <summary>
    /// The cell at the edge of the body of the river at <paramref name="c"/> through which its water reaches
    /// <paramref name="bank"/>, a cell just outside (<see cref="BankCells"/>): next to that cell, and of those the nearest to the
    /// river's line. <paramref name="c"/> itself where the two are neighbours or no such cell is left. The straight line between
    /// them is not the water's way: beside a fall it crosses the lower water of the river's next cells.
    /// </summary>
    public int WayOut(int c, int bank)
    {
        int best = c, nearest = int.MaxValue;
        if (Adjacent(c, bank, sizeX))
            return c;
        Around(bank, j =>
        {
            int dx = j % sizeX - c % sizeX, dz = j / sizeX - c / sizeX, distance = dx * dx + dz * dz;
            if (!Bound[j] || River[j] != c || distance >= nearest)
                return;
            nearest = distance;
            best = j;
        });
        return best;
    }

    /// <summary>
    /// The cells between two cells of a river's water (neither included), each a neighbour of the one before, along which the
    /// water between them runs: the straight line, unless it crosses water standing below <paramref name="floor"/>; beside a fall
    /// the corner of the next stretch's water does. Then the shortest way through cells no lower than that, or the straight line
    /// where there is none.
    /// </summary>
    public static List<int> Between(int from, int to, float[] ground, float floor, int sizeX)
    {
        var straight = new List<int>();
        int fx = from % sizeX, fz = from / sizeX, dx = to % sizeX - fx, dz = to / sizeX - fz;
        int steps = Math.Max(Math.Abs(dx), Math.Abs(dz));
        bool crosses = false;
        for (int s = 1; s < steps; s++)
        {
            int at = (fz + (int)Math.Round(dz * (double)s / steps)) * sizeX + fx + (int)Math.Round(dx * (double)s / steps);
            straight.Add(at);
            crosses |= ground[at] < floor;
        }
        if (!crosses)
            return straight;
        // Breadth first from the end back, straight steps before diagonal ones, so the way read forward is the shortest.
        var next = new Dictionary<int, int> { [to] = -1 };
        var queue = new Queue<int>();
        queue.Enqueue(to);
        while (queue.Count > 0 && !next.ContainsKey(from))
        {
            int c = queue.Dequeue(), cx = c % sizeX, cz = c / sizeX;
            foreach ((int ox, int oz) in Steps)
            {
                int x = cx + ox, z = cz + oz, i = z * sizeX + x;
                if (x < 0 || z < 0 || x >= sizeX || i >= ground.Length || next.ContainsKey(i) || (i != from && ground[i] < floor))
                    continue;
                // No further round than the two cells lie apart.
                if (Math.Max(Math.Abs(x - fx), Math.Abs(z - fz)) > steps)
                    continue;
                next[i] = c;
                queue.Enqueue(i);
            }
        }
        if (!next.ContainsKey(from))
            return straight;
        var way = new List<int>();
        for (int c = next[from]; c != to; c = next[c])
            way.Add(c);
        return way;
    }

    private static readonly (int, int)[] Steps = { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1) };

    /// <summary>
    /// Whether <paramref name="i"/> is joined to its host's water at <paramref name="level"/>: no cell from it along the straight
    /// line to <paramref name="host"/> is a channel of another stream that ran (<paramref name="ran"/>) below that level.
    /// </summary>
    private bool Joined(int i, int host, float[] ran, float level)
    {
        for (int at = i; at != host; at = Towards(at, host))
        {
            if (stream != null && stream[at] >= 0 && stream[at] != stream[host] && ran[at] < level)
                return false;
        }
        return true;
    }

    /// <summary>The stream a cell belongs to; a cell on no stream is its own.</summary>
    private int StreamOf(int cell) => stream != null && stream[cell] >= 0 ? stream[cell] : -2 - cell;

    /// <summary>The neighbour of <paramref name="from"/> on the straight line towards <paramref name="to"/>.</summary>
    private int Towards(int from, int to)
    {
        int dx = to % sizeX - from % sizeX, dz = to / sizeX - from / sizeX;
        int longest = Math.Max(Math.Abs(dx), Math.Abs(dz));
        if (longest <= 1)
            return to;
        int sx = (int)Math.Round(dx / (double)longest, MidpointRounding.AwayFromZero), sz = (int)Math.Round(dz / (double)longest, MidpointRounding.AwayFromZero);
        return (from / sizeX + sz) * sizeX + from % sizeX + sx;
    }

    /// <summary>Whether two cells of a map <paramref name="sizeX"/> cells wide are the same or touch, corners included.</summary>
    public static bool Adjacent(int a, int b, int sizeX) => Math.Abs(a % sizeX - b % sizeX) <= 1 && Math.Abs(a / sizeX - b / sizeX) <= 1;

    private void Around(int c, Action<int> visit)
    {
        int cx = c % sizeX, cz = c / sizeX;
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if ((dx != 0 || dz != 0) && x >= 0 && z >= 0 && x < sizeX && z < sizeZ)
                    visit(z * sizeX + x);
            }
        }
    }
}
