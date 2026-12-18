using System;

namespace LivingLandscapes.Geology;

/// <summary>The outlet rules that need nothing from the game (see <see cref="Outlets"/>), so the unit tests can run them.</summary>
public static partial class Outlets
{
    public static bool IsEdge(int i, int sizeX, int sizeZ)
    {
        int x = i % sizeX, z = i / sizeX;
        return x == 0 || z == 0 || x == sizeX - 1 || z == sizeZ - 1;
    }

    /// <summary>
    /// The edge cells of a <paramref name="sizeX"/> x <paramref name="sizeZ"/> grid that face a tile a world river comes from: the
    /// upstream side, which water never leaves by (-ll-corridor=on, R51). <paramref name="comesFrom"/> says, for an edge cell's offset
    /// (x, z) from the river's centre (<paramref name="centreX"/>, <paramref name="centreZ"/>), whether the tile in that direction
    /// is one a river comes from. <paramref name="exempt"/> (the world river's exit cells, any) is never closed. Null if no cell is.
    /// </summary>
    public static bool[] UpstreamEdge(int sizeX, int sizeZ, float centreX, float centreZ, Func<float, float, bool> comesFrom,
        params int[] exempt)
    {
        bool[] upstream = null;
        for (int i = 0; i < sizeX * sizeZ; i++)
        {
            if (IsEdge(i, sizeX, sizeZ) && comesFrom(i % sizeX - centreX, i / sizeX - centreZ) && Array.IndexOf(exempt, i) < 0)
                (upstream ??= new bool[sizeX * sizeZ])[i] = true;
        }
        return upstream;
    }

    /// <summary>
    /// Every connected area of <paramref name="land"/> cells keeps an outlet: one with no outlet inside it or beside it opens
    /// its lowest edge cell at its ground. <paramref name="regions"/> and <paramref name="regionCount"/> are
    /// <see cref="GridMath.LabelRegions"/> of the land. Cells for which <paramref name="mustStayClosed"/> is true are never opened; an
    /// area left with no outlet then is reported through <paramref name="noOutlet"/> (its region number). Returns the number of cells opened.
    /// </summary>
    public static int KeepOneOutlet(float[] baseLevel, float[] ground, int sizeX, int sizeZ, int[] regions, int regionCount,
        Func<int, bool> mustStayClosed = null, Action<int> noOutlet = null)
    {
        var drained = new bool[regionCount];
        var lowest = new int[regionCount];
        for (int r = 0; r < regionCount; r++)
            lowest[r] = -1;
        for (int i = 0; i < baseLevel.Length; i++)
        {
            int r = regions[i];
            if (r < 0)
                continue;
            if (!float.IsNaN(baseLevel[i]))
                drained[r] = true;
            int x = i % sizeX, z = i / sizeX;
            // Beside an outlet off the land (the sea).
            if ((x > 0 && regions[i - 1] < 0 && !float.IsNaN(baseLevel[i - 1])) || (x < sizeX - 1 && regions[i + 1] < 0 && !float.IsNaN(baseLevel[i + 1]))
                || (z > 0 && regions[i - sizeX] < 0 && !float.IsNaN(baseLevel[i - sizeX])) || (z < sizeZ - 1 && regions[i + sizeX] < 0 && !float.IsNaN(baseLevel[i + sizeX])))
                drained[r] = true;
            if (IsEdge(i, sizeX, sizeZ) && !(mustStayClosed?.Invoke(i) ?? false) && (lowest[r] < 0 || ground[i] < ground[lowest[r]]))
                lowest[r] = i;
        }
        int opened = 0;
        for (int r = 0; r < regionCount; r++)
        {
            if (drained[r])
                continue;
            if (lowest[r] < 0)
            {
                noOutlet?.Invoke(r);
                continue;
            }
            baseLevel[lowest[r]] = ground[lowest[r]];
            opened++;
        }
        return opened;
    }
}
