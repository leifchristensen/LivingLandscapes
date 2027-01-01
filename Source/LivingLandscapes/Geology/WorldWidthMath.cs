using System;
using System.Collections.Generic;

namespace LivingLandscapes.Geology;

/// <summary>
/// Game-free measure of the width a world river actually has on the map, against the width its discharge gave it. The other
/// width checks read the planned width, so a river planned six cells wide and placed one cell wide passed them all.
/// </summary>
public static class WorldWidthMath
{
    /// <summary>Planned widths below this (cells) are not measured: a one or two cell creek has nothing to lose.</summary>
    public const float MinPlanned = 3f;

    /// <summary>A course cell is a thread where less than this share of its planned width is water.</summary>
    public const float ThreadShare = 0.5f;

    /// <summary>
    /// Water cells across the river at (<paramref name="x"/>, <paramref name="z"/>): samples one cell apart along the unit
    /// vector (<paramref name="acrossX"/>, <paramref name="acrossZ"/>), within half the planned width to each side. Water
    /// beyond that window (a side stream running alongside) does not count.
    /// </summary>
    public static int WetAcross(int x, int z, float acrossX, float acrossZ, float planned, int sizeX, int sizeZ, Func<int, bool> wet)
    {
        int half = (int)Math.Ceiling(planned * 0.5f), count = 0;
        for (int t = -half; t <= half; t++)
        {
            int sx = (int)Math.Floor(x + 0.5f + acrossX * t), sz = (int)Math.Floor(z + 0.5f + acrossZ * t);
            if (sx >= 0 && sz >= 0 && sx < sizeX && sz < sizeZ && wet(sz * sizeX + sx))
                count++;
        }
        return count;
    }

    /// <summary>The water bodies (labels in <paramref name="body"/>, -1: dry) with a cell within <paramref name="reach"/> cells of a cell.</summary>
    public static HashSet<int> BodiesNear(int cell, float reach, int[] body, int sizeX, int sizeZ)
    {
        var near = new HashSet<int>();
        int cx = cell % sizeX, cz = cell / sizeX, r = (int)Math.Ceiling(reach);
        for (int z = Math.Max(0, cz - r); z <= Math.Min(sizeZ - 1, cz + r); z++)
        {
            for (int x = Math.Max(0, cx - r); x <= Math.Min(sizeX - 1, cx + r); x++)
            {
                int dx = x - cx, dz = z - cz;
                if (body[z * sizeX + x] >= 0 && dx * dx + dz * dz <= reach * reach)
                    near.Add(body[z * sizeX + x]);
            }
        }
        return near;
    }

    /// <summary>Whether <paramref name="placed"/> water cells across are a thread for a river planned this wide.</summary>
    public static bool IsThread(int placed, float planned) => placed < planned * ThreadShare;
}
