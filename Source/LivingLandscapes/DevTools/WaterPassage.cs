using System;
using System.Collections.Generic;
using LivingLandscapes.Geology;

namespace LivingLandscapes.DevTools;

/// <summary>
/// How wide a way the water leaves between two places (issue #418): the narrowest point of the best way through, in cells. A river's
/// mouth that its own sediment nearly closes still passes every water check, because the river's water is handed on to the sea; this
/// figure shows it. Measurement only, for the export's metrics. Game-free, so it is unit-tested.
/// </summary>
public static class WaterPassage
{
    /// <summary>
    /// How far inland (cells from the cell the river's water ends in) the river's own course is looked for. The near end lies past the
    /// stretch a mouth can close over (issue #418 left about 30 cells uncut), so all of it is measured; the far end keeps bends far
    /// upstream out. A narrowing farther inland than the nearest start is not seen.
    /// </summary>
    public const float InlandFrom = 40f, InlandTo = 60f;

    /// <summary>Sea this far (cells) from anything that is not sea water counts as open: past a mouth's own bars and shallows, not in a gap between them.</summary>
    public const float OpenSea = 6f;

    /// <summary>
    /// The width (cells) at the narrowest point of the widest way by water from a river to the open sea; NaN where the river has no water
    /// on its course <see cref="InlandFrom"/> to <see cref="InlandTo"/> cells from its <paramref name="mouth"/>, or the map shows no open sea.
    /// <paramref name="sea"/> is the coast as first laid out, so a cell of it counts only while it still holds water: sediment laid since
    /// makes it land. Open sea reaches the map's edge; a pool cut off behind a bank is not open sea.
    /// <paramref name="course"/> may hold several rivers' cells: where two rivers' mouths lie within <see cref="InlandTo"/> cells of each other,
    /// a closed one can read the other's opening.
    /// </summary>
    public static float RiverToSea(Func<int, bool> isWater, bool[] sea, IEnumerable<int> course, int mouth, int sizeX, int sizeZ)
    {
        float[] offshore = GridMath.DistanceTo(i => !(sea[i] && isWater(i)), sizeX, sizeZ, Math.Max(sizeX, sizeZ));
        int bodies = GridMath.LabelRegions(i => offshore[i] > OpenSea, sizeX, sizeZ, out int[] body, diagonals: true);
        var open = new bool[bodies];
        for (int i = 0; i < body.Length; i++)
        {
            int x = i % sizeX, z = i / sizeX;
            if (body[i] >= 0 && (x == 0 || z == 0 || x == sizeX - 1 || z == sizeZ - 1))
                open[body[i]] = true;
        }
        var start = new HashSet<int>();
        foreach (int c in course)
        {
            double dx = c % sizeX - mouth % sizeX, dz = c / sizeX - mouth / sizeX, away = Math.Sqrt(dx * dx + dz * dz);
            if (!sea[c] && away >= InlandFrom && away <= InlandTo)
                start.Add(c);
        }
        return Widest(isWater, start.Contains, i => body[i] >= 0 && open[body[i]], sizeX, sizeZ);
    }

    /// <summary>
    /// The width (cells) at the narrowest point of the widest way through water from any <paramref name="from"/> cell to any
    /// <paramref name="to"/> cell; 0 where no water joins them, NaN where either has no water cell. A cell's room is its distance to
    /// the nearest cell without water (<see cref="GridMath.DistanceTo"/>; beyond the map's edge counts as water), and a strip w cells
    /// wide along the grid has room (w + 1) / 2 in its middle, so an even strip reads one cell less than it is. On a slant the distance
    /// is approximate (up to about 8 percent too large), and water cells touching only at a corner count as joined, one cell wide.
    /// </summary>
    public static float Widest(Func<int, bool> isWater, Func<int, bool> from, Func<int, bool> to, int sizeX, int sizeZ)
    {
        int n = sizeX * sizeZ;
        float[] room = GridMath.DistanceTo(i => !isWater(i), sizeX, sizeZ, Math.Max(sizeX, sizeZ));
        var water = new List<int>();
        var group = new int[n];
        var hasFrom = new bool[n];
        var hasTo = new bool[n];
        bool anyFrom = false, anyTo = false;
        for (int i = 0; i < n; i++)
        {
            group[i] = -1;
            if (!isWater(i))
                continue;
            water.Add(i);
            anyFrom |= hasFrom[i] = from(i);
            anyTo |= hasTo[i] = to(i);
        }
        if (!anyFrom || !anyTo)
            return float.NaN;
        // The roomiest cells first: the cell that first joins a start to an end is the narrowest point of the widest way.
        water.Sort((a, b) => room[a] != room[b] ? room[b].CompareTo(room[a]) : a.CompareTo(b));
        int Root(int i)
        {
            while (group[i] != i)
                i = group[i] = group[group[i]];
            return i;
        }
        foreach (int c in water)
        {
            group[c] = c;
            int x = c % sizeX, z = c / sizeX;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= sizeX || nz >= sizeZ || group[nz * sizeX + nx] < 0)
                        continue;
                    int a = Root(c), b = Root(nz * sizeX + nx);
                    group[b] = a;
                    hasFrom[a] |= hasFrom[b];
                    hasTo[a] |= hasTo[b];
                }
            }
            int joined = Root(c);
            if (hasFrom[joined] && hasTo[joined])
                return 2f * room[c] - 1f;
        }
        return 0f;
    }
}
