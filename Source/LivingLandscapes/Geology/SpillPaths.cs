using System;
using System.Collections.Generic;

namespace LivingLandscapes.Geology;

/// <summary>The way water leaves a hollow: over the lowest point of its rim (the closed-basin fill). Game-free.</summary>
public static class SpillPaths
{
    /// <summary>
    /// The path water takes from every cell to the open sea when it must rise over a rim on the way: the priority flood of the closed-basin
    /// fill (the same fill as <see cref="Outlets.Fill"/> and <see cref="GridMath.FillDepressions"/> with no gradient), seeded at the
    /// <paramref name="outlet"/> cells. A cell's <paramref name="level"/> is the lowest height water must reach to leave it: the highest
    /// point on the path whose highest point is lowest (the spill level of the hollow it lies in, base level P1 and closed-basin fill).
    /// The returned array gives each cell the next cell on that path (-1 for an outlet, or a cell no outlet reaches; its level is then
    /// +infinity). The level is exact (tested against <see cref="GridMath.FillDepressions"/>). Among paths with the same spill level the
    /// length is only a tie-break: the queue orders cells by (level, length so far, index) and each cell keeps the one predecessor that won
    /// there, so the path found is the first by that order, usually but not always the shortest of the equal-level paths. The order is fixed,
    /// so the route never depends on the queue's internals. Along the path the level never rises and no loop can form.
    /// </summary>
    public static int[] SpillRoutes(float[] height, bool[] outlet, int gx, int gz, out float[] level)
    {
        int n = gx * gz;
        level = new float[n];
        var length = new float[n];
        var next = new int[n];
        var done = new bool[n];
        var queue = new PriorityQueue<int, (float level, float length, int cell)>();
        for (int i = 0; i < n; i++)
        {
            next[i] = -1;
            length[i] = float.PositiveInfinity;
            level[i] = float.PositiveInfinity;
            if (outlet[i])
            {
                level[i] = height[i];
                length[i] = 0f;
                queue.Enqueue(i, (level[i], 0f, i));
            }
        }
        while (queue.TryDequeue(out int c, out var key))
        {
            if (done[c] || key.level != level[c] || key.length != length[c])
                continue; // an older entry for a cell reached since by a better path
            done[c] = true;
            int cx = c % gx, cz = c / gx;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if ((dx == 0 && dz == 0) || x < 0 || z < 0 || x >= gx || z >= gz)
                        continue;
                    int m = z * gx + x;
                    if (done[m] || outlet[m])
                        continue;
                    float l = Math.Max(level[c], height[m]);
                    float d = length[c] + (dx != 0 && dz != 0 ? 1.4142135f : 1f);
                    if (l < level[m] || (l == level[m] && (d < length[m] || (d == length[m] && c < next[m]))))
                    {
                        level[m] = l;
                        length[m] = d;
                        next[m] = c;
                        queue.Enqueue(m, (l, d, m));
                    }
                }
            }
        }
        return next;
    }
}
