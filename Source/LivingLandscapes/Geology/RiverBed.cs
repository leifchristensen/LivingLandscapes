using System;
using System.Collections.Generic;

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
    /// in different orders cannot contradict each other. Heights only go down. Returns how many cells were lowered.
    /// </summary>
    public static int CutDownhill(float[] ground, int[] receivers, float fall = 0f)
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
            if (r >= 0 && ground[r] > ground[c] - fall)
            {
                ground[r] = ground[c] - fall;
                lowered++;
            }
        }
        return lowered;
    }

    /// <summary>
    /// Brings the ground beside a course down to the course's own level across the river's width (issue #403). Water flows
    /// downhill at its surface, and a river's surface is level across its width: a tributary reaches the river's level at the
    /// river's bank. <see cref="CutDownhill"/> cuts only the line the course runs along; the river is drawn as wide as its water
    /// makes it, so without this the surface water is routed on stays at the height of the land inside the river, and a stream
    /// crossing it is left standing above the river it lies in.
    /// <para>
    /// A cell whose centre lies within <paramref name="halfWidth"/> plus <see cref="ChannelReach.HalfCell"/> of a course cell is
    /// lowered to the level of the course cell nearest to it
    /// (the cross-section it lies in), plus <paramref name="tilt"/> per cell of distance. The course stays the lowest line of
    /// its river: a cell that touches the course is no lower than any course cell it touches, so the river's own water has no
    /// lower way beside its course. Course cells keep their own level (their fall along the course is
    /// <see cref="CutDownhill"/>'s). Small hollows a cut may leave between two cross-sections are the fill's to close, so it
    /// is run before the fill.
    /// </para>
    /// <para>
    /// Without <paramref name="land"/> heights only go down. With it the surface follows the river both ways: the river's
    /// deposits raise its course, and a cell inside the river that was brought down to an earlier, lower level comes up again
    /// with it, as far as the river's level there and never above the land itself (where the land lies below the river's
    /// level the cell is a hollow, and the fill's). Returns how many cells were changed, down or up.
    /// </para>
    /// </summary>
    /// <param name="receivers">Each course cell's bound receiver, -1 elsewhere (<see cref="PrescribedReceivers"/>).</param>
    /// <param name="halfWidth">Half the river's drawn width at a course cell (cells); 0 or less: no river there.</param>
    /// <param name="tilt">Rise of the surface per cell of distance from the course (m per cell), at least 0.</param>
    /// <param name="land">The land's own height per cell, or null: see above.</param>
    public static int CutAcrossWidth(float[] ground, int sizeX, int sizeZ, int[] receivers, System.Func<int, float> halfWidth, float tilt,
        float[] land = null)
    {
        int n = receivers.Length;
        var onCourse = new bool[n];
        for (int c = 0; c < n; c++)
        {
            if (receivers[c] < 0)
                continue;
            onCourse[c] = true;
            onCourse[receivers[c]] = true;
        }
        // The nearest course cell that reaches each cell, and its level (of two equally near, the higher).
        float[] distance = null, level = null;
        for (int c = 0; c < n; c++)
        {
            if (!onCourse[c])
                continue;
            float half = halfWidth(c);
            if (!(half > 0f))
                continue;
            float edge = half + ChannelReach.HalfCell;
            int reach = (int)Math.Ceiling(edge), cx = c % sizeX, cz = c / sizeX;
            for (int dz = -reach; dz <= reach; dz++)
            {
                for (int dx = -reach; dx <= reach; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ)
                        continue;
                    int i = z * sizeX + x;
                    if (onCourse[i])
                        continue;
                    float r = MathF.Sqrt(dx * dx + dz * dz);
                    if (r >= edge)
                        continue;
                    if (distance == null)
                    {
                        distance = new float[n];
                        level = new float[n];
                        for (int k = 0; k < n; k++)
                            distance[k] = float.PositiveInfinity;
                    }
                    if (r < distance[i] || (r == distance[i] && ground[c] > level[i]))
                    {
                        distance[i] = r;
                        level[i] = ground[c];
                    }
                }
            }
        }
        if (distance == null)
            return 0;
        int changed = 0;
        for (int i = 0; i < n; i++)
        {
            if (float.IsPositiveInfinity(distance[i]))
                continue;
            float from = level[i];
            // A cell that touches the course is no lower than any course cell it touches.
            int x = i % sizeX, z = i / sizeX;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= sizeX || nz >= sizeZ)
                        continue;
                    int nb = nz * sizeX + nx;
                    if (onCourse[nb] && ground[nb] > from)
                        from = ground[nb];
                }
            }
            float target = from + tilt * distance[i];
            if (target < ground[i] || (land != null && target > ground[i] && land[i] >= target))
            {
                ground[i] = target;
                changed++;
            }
        }
        return changed;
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
    /// in counts. One figure for the routing surface (<see cref="PrescribedCourse.CutAcrossWidth"/>), the drawing step and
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
    /// <see cref="HalfCell"/>. A cell that is no channel takes the nearest such cell (of two equally near, the wider). A
    /// channel cell lies only in the water of a cell of another stream that is wider than it: a river's water covers the
    /// narrower channel, never the other way round, and cells of one stream never hold each other. -1: in no other water.
    /// </summary>
    /// <param name="stream">The stream of each channel cell (<see cref="Streams"/>), -1 off the channels.</param>
    /// <param name="width">Channel width per cell (cells).</param>
    /// <param name="reach">How far a cell's water reaches to either side of it (cells); 0 or less: no water of its own.</param>
    /// <param name="held">Cells that never lie in another's water (a prescribed course, an outlet), or null.</param>
    public static int[] Hosts(IReadOnlyList<int> cells, int[] stream, float[] width, Func<int, float> reach, int sizeX, int sizeZ,
        Func<int, bool> held = null)
    {
        int n = stream.Length;
        var host = new int[n];
        var distance = new float[n];
        for (int i = 0; i < n; i++)
            host[i] = -1;
        foreach (int c in cells)
        {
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
                    if (r >= edge || (held != null && held(i)))
                        continue;
                    if (host[i] < 0 || r < distance[i] || (r == distance[i] && width[c] > width[host[i]]))
                    {
                        host[i] = c;
                        distance[i] = r;
                    }
                }
            }
        }
        return host;
    }
}

/// <summary>
/// The bodies of water of a map's channels (issue #403, owner 2026-12-27): across its width a river's water is level, and
/// water that reaches a river's width is the river's from there on. A cell in a channel cell's water (<see cref="Host"/>,
/// from <see cref="ChannelReach.Hosts"/>) is cut down to that cell's level and hands its water straight to it
/// (<see cref="Bound"/>): no water gathers inside a river's width and no channel begins there. Ground the hollow fill
/// leaves below the river's level is not in the body: water does not run uphill into a river, and that is where a river
/// can leave its bed. Pure, no game types.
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

    private readonly int[] hostsFirst;
    private readonly int sizeX, sizeZ;
    private Dictionary<int, List<int>> rims;

    public RiverBodies(int[] host, int sizeX, int sizeZ)
    {
        Host = host;
        this.sizeX = sizeX;
        this.sizeZ = sizeZ;
        int n = host.Length;
        Bound = new bool[n];
        Rank = new int[n];
        River = new int[n];
        // Cells in the order of their distance from the end of their chain of hosts: a host always before the cells it holds.
        var depth = new int[n];
        var chain = new List<int>();
        var held = new List<int>();
        for (int i = 0; i < n; i++)
        {
            River[i] = i;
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
    /// Cuts every cell that lies in a channel cell's water down to that cell's level (never raises), a host before the cells
    /// it holds. Run before the hollow fill, so the ground beside a river sees the river's level. <paramref name="keep"/>
    /// names cells whose level is not touched (outlets). Marks the cells it lowers in <paramref name="lowered"/>.
    /// </summary>
    public int Level(float[] ground, Func<int, bool> keep = null, bool[] lowered = null)
    {
        int changed = 0;
        foreach (int i in hostsFirst)
        {
            if (ground[i] > ground[Host[i]] && (keep == null || !keep(i)))
            {
                ground[i] = ground[Host[i]];
                if (lowered != null)
                    lowered[i] = true;
                changed++;
            }
        }
        return changed;
    }

    /// <summary>
    /// After the hollow fill: a cell in a channel cell's water that is not below it takes its level exactly and hands its
    /// water straight to it (<paramref name="receiver"/>); a cell left below it is not in the body and keeps its own way.
    /// <paramref name="keep"/> names cells whose level and receiver are not touched (outlets, a prescribed course).
    /// Returns how many cells were bound.
    /// </summary>
    public int Bind(float[] ground, int[] receiver, Func<int, bool> keep = null, bool[] lowered = null)
    {
        int bound = 0;
        rims = null;
        foreach (int i in hostsFirst)
        {
            int h = Host[i];
            Bound[i] = ground[i] >= ground[h] && (keep == null || !keep(i));
            Rank[i] = 0;
            River[i] = i;
            if (!Bound[i])
                continue;
            if (ground[i] > ground[h])
            {
                ground[i] = ground[h];
                if (lowered != null)
                    lowered[i] = true;
            }
            receiver[i] = h;
            Rank[i] = Rank[h] + 1;
            River[i] = River[h];
            bound++;
        }
        return bound;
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
    /// The cells where the water of the river at <paramref name="c"/> can leave its body: the cells next to <paramref name="c"/>
    /// or next to a cell bound to it, that are not themselves in its body. For a channel cell with no body these are its
    /// eight neighbours.
    /// </summary>
    public IReadOnlyList<int> WaysOut(int c)
    {
        if (rims == null)
        {
            rims = new Dictionary<int, List<int>>();
            var seenFor = new int[Host.Length];
            for (int i = 0; i < seenFor.Length; i++)
                seenFor[i] = -1;
            foreach (int i in hostsFirst)
            {
                if (!Bound[i])
                    continue;
                int river = River[i];
                Around(i, j =>
                {
                    if (j == river || (Bound[j] && River[j] == river) || seenFor[j] == river || Next(j, river))
                        return;
                    seenFor[j] = river;
                    if (!rims.TryGetValue(river, out List<int> rim))
                        rims[river] = rim = new List<int>();
                    rim.Add(j);
                });
            }
        }
        var ways = new List<int>(8);
        Around(c, j =>
        {
            if (!(Bound[j] && River[j] == c))
                ways.Add(j);
        });
        if (rims.TryGetValue(c, out List<int> more))
            ways.AddRange(more);
        return ways;
    }

    private bool Next(int a, int b) => Math.Abs(a % sizeX - b % sizeX) <= 1 && Math.Abs(a / sizeX - b / sizeX) <= 1;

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
