using System;
using System.Collections.Generic;

namespace LivingLandscapes.Geology;

/// <summary>
/// The level rivers stand at on an ordinary day. A river's bed is made by its bankfull flow, the flood of every year or two everything before this
/// step works with; most days it carries a share of that (<see cref="TerrainChannelSettings.OrdinaryFlow"/>) and runs lower on the same bed, so its bars stand dry
/// (owner 2027-01-01). Worked out from the river's end upward: the sea, a lake or the river below holds the water up.
/// </summary>
public static class OrdinaryWater
{
    /// <summary>
    /// The ordinary water surface (m) at each channel cell; elsewhere NaN. Never above the full surface, and never rising downstream where the full one does
    /// not. Where a river divides, the larger arm sets its level: it runs off down that, however shallow the other is. The lesser arm starts at that level.
    /// </summary>
    /// <param name="cells">Channel cells, upstream before downstream.</param>
    /// <param name="receiver">Where each cell's water goes (-1: off the map); <paramref name="secondary"/>: the lesser way where it divides.</param>
    /// <param name="river">The river each cell belongs to, both arms of a divided one alike (<see cref="RiverBedForm.RiverOf"/>).</param>
    /// <param name="full">The water surface at bankfull flow (m).</param>
    /// <param name="depth">Mean depth at bankfull flow (m).</param>
    /// <param name="deepest">Depth (m) of the lowest part of the bed at bankfull flow: where a lesser arm's inlet lets the first water in.</param>
    /// <param name="stands">Cells in standing water (the sea, lakes): it keeps its own level.</param>
    /// <param name="ordinaryDepth">Mean depth (m) at the ordinary flow of a river this deep at bankfull flow.</param>
    /// <param name="least">The shallowest water the map draws (m): no river is drawn shallower. What is less than half of it is dry, as the drawing step has it
    /// (a stand-in for drawing any depth, tracked in issue 446).</param>
    /// <param name="dry">Cells of a lesser arm no water reaches: its inlet lies above the river's ordinary level, and no stream has joined it yet.</param>
    public static float[] Levels(List<int> cells, int[] receiver, int[] secondary, int[] river, float[] full, float[] depth, float[] deepest, Func<int, bool> stands,
        Func<float, float> ordinaryDepth, float least, out bool[] dry)
    {
        int n = full.Length;
        float[] level = new float[n], own = new float[n], end = new float[n];
        dry = new bool[n];
        for (int i = 0; i < n; i++)
            level[i] = float.NaN;
        for (int k = cells.Count - 1; k >= 0; k--)
        {
            int c = cells[k], below = receiver[c];
            bool still = stands(c), goesOn = below >= 0 && !float.IsNaN(level[below]);
            own[c] = full[c] - (still ? 0f : Math.Max(0f, depth[c] - Math.Max(least, ordinaryDepth(depth[c]))));
            // What the river runs into in the end: it holds the water up in every arm.
            end[c] = still ? full[c] : !goesOn ? float.MinValue : river[below] == river[c] ? end[below] : level[below];
            float held = goesOn ? Math.Max(own[c], level[below]) : own[c];
            int arm = secondary == null ? -1 : secondary[c];
            if (arm >= 0 && !float.IsNaN(level[arm]))
                held = Math.Max(held, end[arm]);
            level[c] = Math.Min(full[c], held);
        }
        bool[] reached = new bool[n], fed = new bool[n];
        foreach (int c in cells)
        {
            dry[c] = reached[c] && !fed[c] && !stands(c);
            int arm = secondary == null ? -1 : secondary[c];
            Lower(receiver[c], level[c]);
            Lower(arm, level[c]);
            // The river's own way always runs; the lesser arm only where the water reaches over its bed.
            Feed(receiver[c], !dry[c]);
            Feed(arm, !dry[c] && level[c] - (full[Math.Max(arm, 0)] - deepest[Math.Max(arm, 0)]) >= 0.5f * least);
        }
        // The river below backs up into the lower end of a dry arm, as far as it reaches over the arm's bed.
        for (int k = cells.Count - 1; k >= 0; k--)
        {
            int c = cells[k], below = receiver[c];
            if (!dry[c] || below < 0 || dry[below] || float.IsNaN(level[below]) || level[below] - (full[c] - deepest[c]) < 0.5f * least)
                continue;
            dry[c] = false;
            level[c] = level[below];
        }
        return level;

        void Feed(int to, bool runs)
        {
            if (to < 0)
                return;
            reached[to] = true;
            fed[to] |= runs;
        }

        void Lower(int to, float upstream)
        {
            if (to >= 0 && level[to] > upstream)
                level[to] = upstream;
        }
    }

    /// <summary>
    /// The way a stream takes over a river's dry bed to its water: the lowest (as high as its highest cell), and of those the shortest. From the cell after
    /// <paramref name="from"/> to the water it meets, that cell included; empty where the dry bed leads to none.
    /// </summary>
    /// <param name="bed">Dry river bed the stream may cross.</param>
    /// <param name="runs">The river's running water.</param>
    /// <param name="water">The water surface (m); <paramref name="highest"/>: how high the stream's own water can stand there. Water above that is a height to
    /// climb like a crest: the stream would have to rise to it first. Beside a fall the river's upper water may lie nearer than the lower.</param>
    public static List<int> WayOverBed(int from, int sizeX, float[] ground, Func<int, bool> bed, Func<int, bool> runs, float[] water, float highest)
    {
        int sizeZ = ground.Length / sizeX, order = 0;
        var before = new Dictionary<int, int>();
        var open = new SortedSet<(float high, int steps, int order, int cell, int via)> { (float.MinValue, 0, 0, from, -1) };
        while (open.Count > 0)
        {
            (float high, int steps, int _, int cell, int via) = open.Min;
            open.Remove(open.Min);
            if (before.ContainsKey(cell))
                continue;
            before[cell] = via;
            if (cell != from && runs(cell))
            {
                var way = new List<int>();
                for (int c = cell; c != from; c = before[c])
                    way.Insert(0, c);
                return way;
            }
            foreach ((int dx, int dz) in Steps)
            {
                int x = cell % sizeX + dx, z = cell / sizeX + dz, i = z * sizeX + x;
                if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ || before.ContainsKey(i))
                    continue;
                if (!runs(i) && !bed(i))
                    continue;
                // Water no higher than the stream: the river's own takes it in, a pool it runs through over the bottom.
                float climb = water[i] > highest ? water[i] : runs(i) ? high : ground[i];
                open.Add((Math.Max(high, climb), steps + 1, ++order, i, cell));
            }
        }
        return new List<int>();
    }

    /// <summary>Straight steps before diagonal ones.</summary>
    private static readonly (int, int)[] Steps = { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1) };

    /// <summary>
    /// The dry bed the water of a stream's mouth spreads over where the river backs up into it: what joins it and lies below its level. Nowhere does it stand
    /// above the river's own level at that place, which falls down the river.
    /// </summary>
    /// <param name="mouth">Cells of the stream that stand at the river's level; <paramref name="level"/>: that level (m).</param>
    /// <param name="river">The river's everyday level at each cell of its bed (m); NaN where it has none.</param>
    /// <param name="bed">Dry river bed.</param>
    /// <param name="least">Water shallower than half of this is not drawn (issue 446).</param>
    /// <returns>Each cell with its level, and the cell its water comes from.</returns>
    public static List<(int cell, float level, int via)> BackedUp(IEnumerable<int> mouth, float level, int sizeX, float[] ground, float[] river,
        Func<int, bool> bed, float least)
    {
        int sizeZ = ground.Length / sizeX;
        var spread = new List<(int cell, float level, int via)>();
        var open = new Queue<int>(mouth);
        var seen = new HashSet<int>(open);
        while (open.Count > 0)
        {
            int cell = open.Dequeue();
            for (int k = 0; k < 4; k++)
            {
                int x = cell % sizeX + Steps[k].Item1, z = cell / sizeX + Steps[k].Item2, i = z * sizeX + x;
                if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ || seen.Contains(i) || !bed(i) || float.IsNaN(river[i]))
                    continue;
                float here = Math.Min(level, river[i]);
                if (here - ground[i] < 0.5f * least)
                    continue;
                seen.Add(i);
                spread.Add((i, here, cell));
                open.Enqueue(i);
            }
        }
        return spread;
    }

    /// <summary>
    /// The stream's surface (m) along that way: on the ground it crosses, cutting through what stands higher farther down, level with the pools it runs
    /// through. Water never climbs, so it stands at least as high as all the water it still has to run into (<see cref="Ahead"/>), and no higher below a
    /// pool than in it.
    /// </summary>
    /// <param name="water">The water surface (m), NaN where it is dry; the way's last cell is the water the stream meets.</param>
    /// <param name="start">The stream's surface where it comes onto the dry bed.</param>
    public static float[] OverBed(List<int> way, float[] ground, float[] water, float start)
    {
        float[] surface = Ahead(way, water);
        float above = Math.Max(start, surface[0]);
        for (int k = 0; k < way.Count - 1; k++)
            above = surface[k] = Math.Min(above, Math.Max(surface[k], float.IsNaN(water[way[k]]) ? ground[way[k]] : water[way[k]]));
        return surface;
    }

    /// <summary>
    /// The dry bed within a stream's drawn width of the way it takes over that bed: each cell with the nearest cell of the way (its index) and how far
    /// out it lies, as a share of <paramref name="edge"/>. What lies nearer to the stream's own line above the way is not the way's to fill: in a bend
    /// that line can come close again, and its water stands higher.
    /// </summary>
    /// <param name="way">The way, its last cell the water it meets: that one is not laid.</param>
    /// <param name="above">The stream's own line above the way.</param>
    /// <param name="edge">Half the stream's drawn width (cells).</param>
    /// <param name="open">Dry river bed.</param>
    public static Dictionary<int, (float t, int k)> Beside(List<int> way, IEnumerable<int> above, int sizeX, int sizeZ, float edge, Func<int, bool> open)
    {
        var nearest = new Dictionary<int, (float t, int k)>();
        for (int k = 0; k < way.Count - 1; k++)
            Reach(way[k], k, nearest);
        var aboves = new Dictionary<int, (float t, int k)>();
        foreach (int i in above)
            Reach(i, -1, aboves);
        foreach (KeyValuePair<int, (float t, int k)> cell in aboves)
        {
            if (nearest.TryGetValue(cell.Key, out (float t, int k) own) && cell.Value.t < own.t)
                nearest.Remove(cell.Key);
        }
        return nearest;

        void Reach(int at, int k, Dictionary<int, (float t, int k)> into)
        {
            int reach = (int)Math.Ceiling(edge);
            for (int dz = -reach; dz <= reach; dz++)
            {
                for (int dx = -reach; dx <= reach; dx++)
                {
                    int x = at % sizeX + dx, z = at / sizeX + dz, i = z * sizeX + x;
                    float t = (float)Math.Sqrt(dx * dx + dz * dz) / edge;
                    if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ || t >= 1f && i != at || !open(i))
                        continue;
                    if (!into.TryGetValue(i, out (float t, int k) known) || t < known.t)
                        into[i] = (t, k);
                }
            }
        }
    }

    /// <summary>
    /// The pool a river's springs rise in, and its level (m). The river leaves it, and has cut its bed through the rim: where the river runs in the hollow
    /// the pool stands at the river's own level, and the rest of it as high as the lowest way to the river makes it: that water's level, or the ground in
    /// between. A hollow no river runs in stands at its brim.
    /// </summary>
    /// <param name="springs">Spring cells in the hollow; <paramref name="hollow"/>: cells of hollows the full water would fill.</param>
    /// <param name="brim">The level (m) the hollow spills at.</param>
    /// <param name="river">The river's surface (m); NaN where it does not run.</param>
    /// <param name="ground">The ground (m), with the river's bed cut into it.</param>
    /// <param name="pools">Whether water at a level still pools at a cell.</param>
    public static List<(int cell, float level)> SpringPool(IEnumerable<int> springs, int sizeX, Func<int, bool> hollow, Func<int, float> brim, float[] river,
        float[] ground, Func<int, float, bool> pools)
    {
        int sizeZ = river.Length / sizeX;
        var pool = new List<(int cell, float level)>();
        var left = new HashSet<int>();
        foreach (int spring in springs)
        {
            if (!hollow(spring) || !left.Add(spring))
                continue;
            // One hollow, and the water that leaves it.
            var cells = new List<int> { spring };
            for (int k = 0; k < cells.Count; k++)
                GridMath.ForEachNeighbour(cells[k], sizeX, sizeZ, i =>
                {
                    if (hollow(i) && left.Add(i))
                        cells.Add(i);
                });
            var inside = new HashSet<int>(cells);
            var level = new Dictionary<int, float>();
            var open = new SortedSet<(float level, int cell)>();
            foreach (int i in cells)
            {
                if (!float.IsNaN(river[i]))
                    Reach(i, Math.Min(brim(i), river[i]));
            }
            while (open.Count > 0)
            {
                (float at, int cell) = open.Min;
                open.Remove(open.Min);
                GridMath.ForEachNeighbour(cell, sizeX, sizeZ, i =>
                {
                    if (inside.Contains(i) && float.IsNaN(river[i]))
                        Reach(i, Math.Min(brim(i), Math.Max(at, ground[i])));
                });
            }
            foreach (int i in cells)
            {
                float stands = level.TryGetValue(i, out float known) ? known : brim(i);
                if (!float.IsNaN(river[i]) || pools(i, stands))
                    pool.Add((i, stands));
            }

            void Reach(int i, float at)
            {
                if (level.TryGetValue(i, out float known) && known <= at)
                    return;
                level[i] = at;
                open.Add((at, i));
            }
        }
        return pool;
    }

    /// <summary>The highest water (m) from each cell of a way to its end.</summary>
    public static float[] Ahead(List<int> way, float[] water)
    {
        var highest = new float[way.Count];
        float ahead = float.MinValue;
        for (int k = way.Count - 1; k >= 0; k--)
        {
            if (water[way[k]] > ahead)
                ahead = water[way[k]];
            highest[k] = ahead;
        }
        return highest;
    }
}
