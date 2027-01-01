using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// One river of the map between two places its water comes from and goes to, laid on <see cref="RiverBedFlow"/>'s grid and read back to the
/// map's cells (issue #446). Holds no law: only which cells are the river, how far down it each lies, and where water joins. Game-free.
/// </summary>
public sealed class RiverBedReach
{
    private const float Diagonal = 1.41421356f;

    private readonly int sizeX, sizeZ, columns;
    private readonly bool[] water;
    private readonly float mapPerCell;
    private readonly bool[] river;

    public RiverBedFlow Flow { get; }
    /// <summary>The river's cells on the map.</summary>
    public IEnumerable<int> MapCells => Enumerable.Range(0, water.Length).Where(i => water[i]);
    public int FirstCell { get; }
    /// <summary>Its channel cells, those of its arms that come back included.</summary>
    public IReadOnlyList<int> Channel { get; }
    public float RealWidth { get; }
    public float MeanDepth { get; }

    /// <summary>
    /// Every stretch of running river that is wide and long enough to work out, in the order of the channel cells.
    /// </summary>
    /// <param name="cells">Channel cells, upstream before downstream; those left out by <paramref name="running"/> break a river in two.</param>
    /// <param name="owner">The channel cell whose water each map cell has (-1: no channel's).</param>
    /// <param name="main">The main cell flowing into each cell (-1: none).</param>
    /// <param name="receiver">Where each cell's water goes (-1: off the map).</param>
    /// <param name="width">Drawn width (cells).</param>
    /// <param name="depth">Mean depth (m), without junction holes.</param>
    /// <param name="flow">The real river's water at each cell (m^3 / s; <see cref="RiverFlow.Water"/>).</param>
    /// <param name="grain">Grain size of the bed's sand (m).</param>
    /// <param name="side">Where the lesser part of the water goes where a river divides (<see cref="RiverBedForm.SideArms"/>; -1: it does not), and
    /// <paramref name="sideShare"/> its share. An arm that comes back is part of the river it left.</param>
    public static List<RiverBedReach> Find(List<int> cells, Func<int, bool> running, int[] owner, int[] main, int[] receiver, float[] width, float[] depth,
        float[] flow, int sizeX, int sizeZ, ChannelGeometry geometry, float grain, RiverBedFlowSettings settings, int[] side = null, float[] sideShare = null)
    {
        var reaches = new List<RiverBedReach>();
        int[] riverOf = RiverBedForm.RiverOf(cells, main, owner.Length);
        Dictionary<int, int> partOf = ArmsThatReturn(cells, running, riverOf, receiver, side);
        ILookup<int, int> arms = cells.Where(c => partOf.ContainsKey(riverOf[c])).ToLookup(c => partOf[riverOf[c]]);
        foreach (IGrouping<int, int> one in cells.Where(c => running(c) && !partOf.ContainsKey(riverOf[c])).GroupBy(c => riverOf[c]))
        {
            var centre = new HashSet<int>(one.Concat(arms[one.Key]));
            var inRiver = new bool[owner.Length];
            for (int i = 0; i < owner.Length; i++)
                inRiver[i] = owner[i] >= 0 && centre.Contains(owner[i]);
            GridMath.LabelRegions(i => inRiver[i], sizeX, sizeZ, out int[] part);
            foreach (IGrouping<int, int> stretch in one.Where(c => part[c] >= 0).GroupBy(c => part[c]))
            {
                List<int> line = stretch.ToList();
                float across = line.Average(c => width[c]), grid = Math.Max(1f, across / settings.cellsAcross);
                if (across / grid < settings.leastCellsAcross || Length(line, receiver, sizeX) < settings.leastLengthWidths * across)
                    continue;
                var water = new bool[owner.Length];
                for (int i = 0; i < water.Length; i++)
                    water[i] = part[i] == stretch.Key;
                reaches.Add(new RiverBedReach(line, arms[one.Key].Where(c => part[c] == stretch.Key).ToList(), water, receiver, side, sideShare, cells, width, depth,
                    flow, across, grid, sizeX, sizeZ, geometry, grain, settings));
            }
        }
        return reaches;
    }

    /// <summary>
    /// The arms of divided rivers whose water comes back to the river it left, and that river: both sides of an island are one river, and its water
    /// shares itself out between them here. Taken for rivers of their own, arms that part and meet again within the river's own bed were cut out
    /// of it like land. Arms of such an arm count too; one that ends elsewhere, or in still water, does not.
    /// </summary>
    private static Dictionary<int, int> ArmsThatReturn(List<int> cells, Func<int, bool> running, int[] riverOf, int[] receiver, int[] side)
    {
        // Per river named by its first cell: the river it left, and the rivers its own water goes on to (-1: off the map).
        var left = new Dictionary<int, int>();
        var goesTo = new Dictionary<int, int>();
        var partOf = new Dictionary<int, int>();
        if (side == null)
            return partOf;
        var stops = new HashSet<int>(cells.Where(c => !running(c)).Select(c => riverOf[c]));
        foreach (int c in cells)
        {
            int to = receiver[c], arm = side[c];
            if (to < 0 || riverOf[to] != riverOf[c])
                goesTo[riverOf[c]] = to < 0 ? -1 : riverOf[to];
            if (arm >= 0 && riverOf[arm] == arm && arm != riverOf[c])
                left[arm] = riverOf[c];
        }
        // Rivers come before their arms: each arm's own river is known when the arm is reached.
        foreach (int c in cells)
        {
            if (riverOf[c] == c && left.TryGetValue(c, out int from) && !stops.Contains(c))
                partOf[c] = partOf.TryGetValue(from, out int whole) ? whole : from;
        }
        // An arm whose water ends up elsewhere drops out, and with it the arms that only came from it or led to it.
        for (bool dropped = true; dropped;)
        {
            dropped = false;
            foreach (int arm in partOf.Keys.ToList())
            {
                int whole = partOf[arm], end = goesTo.TryGetValue(arm, out int e) ? e : -1;
                bool Belongs(int river) => river == whole || (river >= 0 && partOf.TryGetValue(river, out int same) && same == whole);
                if (Belongs(end) && Belongs(left[arm]))
                    continue;
                partOf.Remove(arm);
                dropped = true;
            }
        }
        return partOf;
    }

    /// <summary>Length of a stretch along its middle (cells), corner to corner where it runs diagonally.</summary>
    private static float Length(List<int> line, int[] receiver, int sizeX)
    {
        var inLine = new HashSet<int>(line);
        float length = 1f;
        foreach (int c in line)
        {
            int to = receiver[c];
            if (to < 0 || !inLine.Contains(to))
                continue;
            float dx = to % sizeX - c % sizeX, dz = to / sizeX - c / sizeX;
            length += Mathf.Sqrt(dx * dx + dz * dz);
        }
        return length;
    }

    /// <param name="arms">Cells of its arms that come back to it.</param>
    private RiverBedReach(List<int> line, List<int> arms, bool[] water, int[] receiver, int[] side, float[] sideShare, List<int> cells,
        float[] width, float[] depth, float[] flow, float across, float grid, int sizeX, int sizeZ, ChannelGeometry geometry, float grain, RiverBedFlowSettings settings)
    {
        this.sizeX = sizeX;
        this.sizeZ = sizeZ;
        this.water = water;
        mapPerCell = grid;
        columns = Mathf.CeilToInt(sizeX / grid) + 2 * RiverBedFlow.Margin;
        int rows = Mathf.CeilToInt(sizeZ / grid) + 2 * RiverBedFlow.Margin, n = columns * rows;
        FirstCell = line[0];
        Channel = line.Concat(arms).ToList();
        RealWidth = geometry.RealWidthOfMapWidth(across);
        MeanDepth = line.Average(c => depth[c]);
        // The fall that carries this river's water at the depth it was given: steeper than its graded slope where the ground is.
        float slope = (float)Principles.FlowEnergy.FrictionSlope(line.Average(c => flow[c]) / (RealWidth * MeanDepth), MeanDepth, geometry.Roughness(MeanDepth)),
            cell = RealWidth / across * grid;

        river = new bool[n];
        for (int y = RiverBedFlow.Margin; y < rows - RiverBedFlow.Margin; y++)
        {
            for (int x = RiverBedFlow.Margin; x < columns - RiverBedFlow.Margin; x++)
            {
                int mx = Mathf.FloorToInt((x - RiverBedFlow.Margin + 0.5f) * grid), mz = Mathf.FloorToInt((y - RiverBedFlow.Margin + 0.5f) * grid);
                river[y * columns + x] = mx < sizeX && mz < sizeZ && water[mz * sizeX + mx];
            }
        }
        // The river's ends: its first cell, and every cell whose water leaves this stretch for good. The largest carries the grade.
        var inLine = new HashSet<int>(line);
        List<int> ends = line.Where(c => !Returns(c, receiver, inLine)).ToList();
        int last = ends.Count == 0 ? line[line.Count - 1] : ends.OrderByDescending(c => width[c]).First();
        // The river's own line is always water: where its outline is narrower than a grid cell the river still runs through, one cell wide.
        Connect(line, receiver, inLine);
        KeepOnePiece(NearestTo(line[0]));
        // How far down the river each cell lies (grid cells): between its distances from the two ends, evened out over the river's width.
        float[] fromTop = Distance(NearestTo(line[0])), fromEnd = Distance(NearestTo(last));
        float length = fromTop[NearestTo(last)];
        var down = new float[n];
        for (int k = 0; k < n; k++)
        {
            if (river[k])
                down[k] = 0.5f * (fromTop[k] + length - fromEnd[k]);
        }
        Even(down, Mathf.RoundToInt(EvenPerCellAcross * across / grid));
        int[] all = Enumerable.Range(0, n).Where(k => river[k]).ToArray();
        float first = all.Min(k => down[k]), final = all.Max(k => down[k]);
        var grade = new float[n];
        foreach (int k in all)
            grade[k] = -slope * down[k] * cell;

        float carries = flow[line[0]];
        Flow = new RiverBedFlow(river, columns, grade, cell, RealWidth, MeanDepth, carries, grain, settings);

        // Where the river crosses the map's edge its water does so along the whole of that crossing: until the river lies on the map in its full width,
        // and from where it no longer does. Any other end is the part of the river furthest up or down it, two cells deep, so a stepped edge leaves no
        // gap. Taken so at the map's edge too, a river that came in aslant got all its water in one corner, and it burst out through whatever gap led on.
        List<int> whole = line.Where(c => Math.Min(Math.Min(c % sizeX, sizeX - 1 - c % sizeX), Math.Min(c / sizeX, sizeZ - 1 - c / sizeX)) + 0.5f >= 0.5f * width[c]).ToList();
        int[] top = whole.Count == 0 ? Array.Empty<int>() : AlongTheEdge(NearestTo(line[0])).Where(k => down[k] < down[NearestTo(whole[0])]).ToArray(),
            leaving = whole.Count == 0 ? Array.Empty<int>() : AlongTheEdge(NearestTo(last)).Where(k => down[k] > down[NearestTo(whole[whole.Count - 1])]).ToArray();
        if (top.Length == 0)
            top = all.Where(k => down[k] < first + EndRows).ToArray();
        var bottom = new HashSet<int>(leaving.Length > 0 ? leaving : all.Where(k => down[k] > final - EndRows));
        foreach (int c in ends)
        {
            int at = NearestTo(c);
            if (c != last)
                bottom.UnionWith(all.Where(k => Apart(k, at) < EndRows));
        }
        float copied = first + Math.Min(settings.bedAboveWithinShare * (final - first), settings.bedAboveFromWidths * across / grid);
        int[] row = Row(down, all, first + 0.5f * EndRows, top), below = Row(down, all, copied, all.Where(k => Math.Abs(down[k] - copied) < 1f).ToArray());
        int[] low = bottom.ToArray(), inside = all.Where(k => !bottom.Contains(k)).ToArray();
        Flow.SetEnds(row, low, below.Length == 0 ? Array.Empty<int>()
            : Enumerable.Range(0, row.Length).Select(i => below[(int)((i + 0.5f) / row.Length * below.Length)]).ToArray(),
            low.Select(k => inside.Length == 0 ? k : inside.OrderBy(j => Apart(j, k)).First()).ToArray());

        // Water joining from side streams, and leaving where the river divides for good or loses it to its bed: wherever the river carries more or
        // less than comes down to it from above, across its width there. What an arm takes and brings back stays in the river.
        var next = new Dictionary<int, int>();
        for (int i = 0; i + 1 < line.Count; i++)
            next[line[i]] = line[i + 1];
        var inArms = new HashSet<int>(arms);
        var comes = new Dictionary<int, float> { [line[0]] = carries };
        foreach (int c in arms.Count == 0 ? line : cells.Where(c => inLine.Contains(c) || inArms.Contains(c)))
        {
            float here = flow[c], came = comes.TryGetValue(c, out float w) ? w : 0f;
            if (Math.Abs(here - came) > came * SideWaterNoise)
            {
                int at = NearestTo(c);
                Flow.AddSideWater(all.Where(k => Apart(k, at) <= 0.5f * width[c] / grid).DefaultIfEmpty(at).ToArray(), here - came);
                came = here;
            }
            if (side != null && side[c] >= 0 && inArms.Contains(side[c]))
            {
                comes[side[c]] = comes.GetValueOrDefault(side[c]) + came * sideShare[c];
                came *= 1f - sideShare[c];
            }
            int to = next.TryGetValue(c, out int n1) ? n1 : receiver[c];
            if (to >= 0)
                comes[to] = comes.GetValueOrDefault(to) + came;
        }
    }

    /// <summary>
    /// Whether the water of cell <paramref name="c"/> comes to another cell of this stretch, at once or by way of cells left out of it
    /// (a still pool in the river's course is a gap in the line, not its end).
    /// </summary>
    private static bool Returns(int c, int[] receiver, HashSet<int> inLine)
    {
        int to = receiver[c];
        for (int steps = 0; to >= 0 && steps < receiver.Length; steps++)
        {
            if (inLine.Contains(to))
                return true;
            to = receiver[to];
        }
        return false;
    }

    private const float EndRows = 2f;
    // Passes that even out how far down the river a cell lies, per cell of width: they only take the grid's steps out of the slope the bed starts on.
    private const float EvenPerCellAcross = 4f;
    // Smaller changes than this wait until they add up: each is a list of cells to visit every step.
    private const float SideWaterNoise = 0.01f;

    /// <summary>
    /// Depth of the water (m) over a map cell of this river: between the grid cells round its middle; next to nothing on a dry bar, NaN where no
    /// grid cell is near. The map takes the depth, not the bed's height: its water level stands, and only under this depth does the river there
    /// carry its own flow. Where the bars hold the water up here, the bed on the map lies that much lower.
    /// </summary>
    public float DepthAt(int mapCell)
    {
        float x = (mapCell % sizeX + 0.5f) / mapPerCell - 0.5f + RiverBedFlow.Margin, y = (mapCell / sizeX + 0.5f) / mapPerCell - 0.5f + RiverBedFlow.Margin;
        int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
        float sum = 0f, weight = 0f;
        for (int b = 0; b <= 1; b++)
        {
            for (int a = 0; a <= 1; a++)
            {
                int k = (y0 + b) * columns + x0 + a;
                float w = Math.Abs(1 - a - (x - x0)) * Math.Abs(1 - b - (y - y0));
                if (!river[k] || w <= 0f)
                    continue;
                sum += w * Flow.DepthAt(k);
                weight += w;
            }
        }
        return weight > 0f ? sum / weight : float.NaN;
    }

    /// <summary>
    /// How far the river's working raised the bed on the map over the even bed it began from, per map cell (m; below 0: dug): the ground's own
    /// change under the level the map holds, for the one account of the sand.
    /// </summary>
    public readonly List<(int cell, float rise)> Moved = new List<(int, float)>();

    /// <summary>What the run did, for the log.</summary>
    public string Describe()
    {
        float[] depths = Flow.Cells.Select(k => Flow.DepthAt(k) / MeanDepth).OrderBy(d => d).ToArray();
        float Part(double share) => depths[(int)(share * (depths.Length - 1))];
        return $"{RealWidth:F0} m wide, {MeanDepth:F2} m deep, {depths.Length} grid cells, {(Flow.Failed ? "FAILED" : Flow.Settled ? "settled" : "not settled")} after {Flow.Time:F1}, "
            + $"{Flow.WaterSteps} water steps; depth over mean 5% {Part(0.05):F2}, half {Part(0.5):F2}, 95% {Part(0.95):F2}, deepest {Part(1):F2}; "
            + $"relief and its change per unit: {string.Join(" ", Flow.History.Select(h => $"{h.relief:F2}/{h.change:F2}"))}";
    }

    private float Apart(int a, int b)
    {
        float x = a % columns - b % columns, y = a / columns - b / columns;
        return Mathf.Sqrt(x * x + y * y);
    }

    private int NearestTo(int mapCell)
    {
        float x = (mapCell % sizeX + 0.5f) / mapPerCell - 0.5f + RiverBedFlow.Margin, y = (mapCell / sizeX + 0.5f) / mapPerCell - 0.5f + RiverBedFlow.Margin;
        int best = -1;
        float least = float.MaxValue;
        for (int k = 0; k < river.Length; k++)
        {
            if (!river[k])
                continue;
            float dx = k % columns - x, dy = k / columns - y, d = dx * dx + dy * dy;
            if (d < least)
            {
                least = d;
                best = k;
            }
        }
        return best;
    }

    /// <summary>
    /// Keeps the river's line open on the grid. Without it a neck narrower than a grid cell cut the river in two, and what lay below was
    /// silently left as it was.
    /// </summary>
    private void Connect(List<int> line, int[] receiver, HashSet<int> inLine)
    {
        foreach (int c in line)
        {
            int at = GridCellOf(c), to = receiver[c] >= 0 && inLine.Contains(receiver[c]) ? GridCellOf(receiver[c]) : at;
            river[at] = true;
            // By the sides only: water does not pass between two cells that touch at a corner. Where the way on lies some cells off, straight to it.
            while (at != to)
            {
                int dx = to % columns - at % columns, dy = to / columns - at / columns;
                int byX = at + Math.Sign(dx), byY = at + Math.Sign(dy) * columns;
                at = dx == 0 || (dy != 0 && (river[byY] && !river[byX] || (river[byX] == river[byY] && Math.Abs(dy) > Math.Abs(dx)))) ? byY : byX;
                river[at] = true;
            }
        }
    }

    private int GridCellOf(int mapCell) => (Mathf.FloorToInt((mapCell / sizeX + 0.5f) / mapPerCell) + RiverBedFlow.Margin) * columns
        + Mathf.FloorToInt((mapCell % sizeX + 0.5f) / mapPerCell) + RiverBedFlow.Margin;

    /// <summary>
    /// The river's cells along the map's edge, side by side with the cell <paramref name="start"/>: where it crosses the edge there. None where that
    /// cell lies inside the map.
    /// </summary>
    private List<int> AlongTheEdge(int start)
    {
        var found = new List<int>();
        bool OffMap(int x, int y) => x < RiverBedFlow.Margin || y < RiverBedFlow.Margin
            || (x - RiverBedFlow.Margin + 0.5f) * mapPerCell >= sizeX || (y - RiverBedFlow.Margin + 0.5f) * mapPerCell >= sizeZ;
        bool AtTheEdge(int k) => river[k] && (OffMap(k % columns - 1, k / columns) || OffMap(k % columns + 1, k / columns)
            || OffMap(k % columns, k / columns - 1) || OffMap(k % columns, k / columns + 1));
        if (!AtTheEdge(start))
            return found;
        var seen = new HashSet<int> { start };
        var open = new Queue<int>(seen);
        while (open.TryDequeue(out int k))
        {
            found.Add(k);
            foreach (int j in new[] { k - 1, k + 1, k - columns, k + columns })
            {
                if (AtTheEdge(j) && seen.Add(j))
                    open.Enqueue(j);
            }
        }
        return found;
    }

    /// <summary>Drops grid cells not joined to the river's first: a corner the coarser grid cut off.</summary>
    private void KeepOnePiece(int start)
    {
        float[] reached = Distance(start);
        for (int k = 0; k < river.Length; k++)
            river[k] &= reached[k] < float.MaxValue;
    }

    /// <summary>Way through the water from a cell to every other (grid cells).</summary>
    private float[] Distance(int start)
    {
        var way = new float[river.Length];
        Array.Fill(way, float.MaxValue);
        var queue = new PriorityQueue<int, float>();
        way[start] = 0f;
        queue.Enqueue(start, 0f);
        while (queue.TryDequeue(out int k, out float so))
        {
            if (so > way[k])
                continue;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int j = k + dy * columns + dx;
                    // Not round a corner of land.
                    if (j == k || !river[j] || (dx != 0 && dy != 0 && (!river[k + dx] || !river[k + dy * columns])))
                        continue;
                    float next = so + (dx != 0 && dy != 0 ? Diagonal : 1f);
                    if (next < way[j])
                    {
                        way[j] = next;
                        queue.Enqueue(j, next);
                    }
                }
            }
        }
        return way;
    }

    /// <summary>Evens a value out between neighbouring river cells, this many times.</summary>
    private void Even(float[] value, int times)
    {
        var next = new float[value.Length];
        for (int t = 0; t < times; t++)
        {
            for (int k = 0; k < value.Length; k++)
            {
                if (!river[k])
                    continue;
                float sum = value[k];
                int count = 1;
                foreach (int j in new[] { k - 1, k + 1, k - columns, k + columns })
                {
                    if (river[j])
                    {
                        sum += value[j];
                        count++;
                    }
                }
                next[k] = sum / count;
            }
            Array.Copy(next, value, value.Length);
        }
    }

    /// <summary>These cells in order across the river there, from its right bank to its left.</summary>
    private int[] Row(float[] down, int[] all, float at, int[] row)
    {
        float x = 0f, y = 0f;
        foreach (int k in all)
        {
            if (Math.Abs(down[k] - at) >= 1f)
                continue;
            if (river[k - 1] && river[k + 1])
                x += down[k + 1] - down[k - 1];
            if (river[k - columns] && river[k + columns])
                y += down[k + columns] - down[k - columns];
        }
        return row.OrderBy(k => k / columns * x - k % columns * y).ToArray();
    }
}
