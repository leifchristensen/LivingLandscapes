using System.Collections.Generic;

namespace LivingLandscapes.Geology;

/// <summary>
/// A river's alluvial plain graded to the river's own slope (<see cref="Principles.FlowResistance.GradedPlainHeight"/>): where the
/// ground along a world river lies lower than the height the river's water needs there, the river has laid deposit up to it, so the
/// valley floor climbs from the river's outlet at the river's slope instead of standing level at the outlet's height. Game-free.
/// </summary>
public static class GradedPlain
{
    /// <summary>The distance (cells, steps along the receivers) from each course cell to where its river leaves; NaN off the course.</summary>
    public static float[] DistanceToOutlet(int[] receivers, IReadOnlyList<IReadOnlyList<int>> legs, int sizeX)
    {
        var distance = new float[receivers.Length];
        for (int i = 0; i < distance.Length; i++)
            distance[i] = float.NaN;
        foreach (IReadOnlyList<int> leg in legs)
        {
            foreach (int start in leg)
            {
                if (!float.IsNaN(distance[start]))
                    continue;
                // Walk down to a cell with a known distance (or the outlet), then fill the way back.
                var path = new List<int>();
                int c = start;
                while (c >= 0 && float.IsNaN(distance[c]) && path.Count <= receivers.Length)
                {
                    path.Add(c);
                    c = receivers[c];
                }
                float d = c >= 0 && !float.IsNaN(distance[c]) ? distance[c] : 0f;
                for (int k = path.Count - 1; k >= 0; k--)
                {
                    int next = receivers[path[k]];
                    d += next >= 0 ? Geology.Hydraulics.StepLength(path[k], next, sizeX) : 0f;
                    distance[path[k]] = d;
                }
            }
        }
        return distance;
    }

    /// <summary>
    /// Raises ground lying below a river's graded height (outlet level + slope x distance from the outlet, of the course cell the
    /// river's valley reaches it from) up to that height. The valley is found by spreading from the course over cells the graded
    /// height covers, so a hollow elsewhere is not filled and nothing above the graded height is touched. Cells in
    /// <paramref name="keep"/> (the sea) are never raised. Returns how many cells were raised.
    /// </summary>
    public static int Lift(float[] ground, float[] distanceToOutlet, float outletLevel, float slope, int sizeX, int sizeZ, System.Func<int, bool> keep)
    {
        var level = new float[ground.Length];
        var queue = new Queue<int>();
        var seen = new bool[ground.Length];
        for (int c = 0; c < ground.Length; c++)
        {
            if (float.IsNaN(distanceToOutlet[c]))
                continue;
            level[c] = (float)Principles.FlowResistance.GradedPlainHeight(outletLevel, slope, distanceToOutlet[c]);
            seen[c] = true;
            queue.Enqueue(c);
        }
        int raised = 0;
        while (queue.Count > 0)
        {
            int c = queue.Dequeue();
            int cx = c % sizeX, cz = c / sizeX;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if ((dx == 0 && dz == 0) || x < 0 || z < 0 || x >= sizeX || z >= sizeZ)
                        continue;
                    int n = z * sizeX + x;
                    if (seen[n] || keep(n) || ground[n] >= level[c])
                        continue;
                    seen[n] = true;
                    level[n] = level[c];
                    ground[n] = level[n];
                    raised++;
                    queue.Enqueue(n);
                }
            }
        }
        return raised;
    }
}
