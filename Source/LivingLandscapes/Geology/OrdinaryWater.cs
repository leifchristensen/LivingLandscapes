using System;
using System.Collections.Generic;

namespace LivingLandscapes.Geology;

/// <summary>
/// The level rivers stand at on an ordinary day. A river's bed is made by its bankfull flow, the yearly high water everything before this step works
/// with; most days it carries a share of that (<see cref="TerrainChannelSettings.ordinaryFlow"/>) and runs lower on the same bed, so its bars stand dry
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
    /// <param name="stands">Cells in standing water (the sea, lakes): it keeps its own level.</param>
    /// <param name="ordinaryDepth">Mean depth (m) at the ordinary flow of a river this deep at bankfull flow.</param>
    /// <param name="least">The shallowest water the map draws (m): no river is drawn shallower.</param>
    /// <param name="deeper">How much lower than its own ordinary flow asks for the water stands (m): the bed of a lesser arm lies that much lower, so it still runs.</param>
    public static float[] Levels(List<int> cells, int[] receiver, int[] secondary, int[] river, float[] full, float[] depth, Func<int, bool> stands,
        Func<float, float> ordinaryDepth, float least, out float[] deeper)
    {
        int n = full.Length;
        float[] level = new float[n], own = new float[n], end = new float[n];
        deeper = new float[n];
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
        foreach (int c in cells)
        {
            Lower(receiver[c], level[c]);
            if (secondary != null)
                Lower(secondary[c], level[c]);
            deeper[c] = Math.Max(0f, own[c] - level[c]);
        }
        return level;

        void Lower(int to, float upstream)
        {
            if (to >= 0 && level[to] > upstream)
                level[to] = upstream;
        }
    }

    /// <summary>
    /// The surface (m) of the streams that run on over a river's dry bed to its water; elsewhere NaN. Each keeps to its own line: it runs on the ground it
    /// crosses, cuts through what stands higher farther down, and never stands below the water it runs into.
    /// </summary>
    /// <param name="cells">Channel cells, upstream before downstream.</param>
    /// <param name="enters">Cells of a stream on another river's dry bed. From there it runs on, along that river's line too, until it meets water.</param>
    /// <param name="ends">Cells a stream does not run on over (handed to a lake).</param>
    /// <param name="water">The water surface already drawn (NaN: none).</param>
    public static float[] OverDryBed(List<int> cells, int[] receiver, Func<int, bool> enters, Func<int, bool> ends, float[] ground, float[] ordinary, float[] water)
    {
        int n = ground.Length;
        float[] surface = new float[n], floor = new float[n];
        var over = new bool[n];
        for (int i = 0; i < n; i++)
            surface[i] = float.NaN;
        foreach (int c in cells)
        {
            over[c] |= float.IsNaN(water[c]) && enters(c);
            if (over[c] && receiver[c] >= 0 && float.IsNaN(water[receiver[c]]) && !ends(receiver[c]))
                over[receiver[c]] = true;
        }
        for (int k = cells.Count - 1; k >= 0; k--)
        {
            int c = cells[k], below = receiver[c];
            if (!over[c])
                continue;
            floor[c] = below < 0 ? float.MinValue : !float.IsNaN(water[below]) ? water[below] : float.IsNaN(surface[below]) ? float.MinValue : floor[below];
            surface[c] = Math.Max(floor[c], float.IsNaN(ordinary[c]) ? ground[c] : Math.Min(ordinary[c], ground[c]));
        }
        foreach (int c in cells)
        {
            int below = receiver[c];
            if (!float.IsNaN(surface[c]) && below >= 0 && surface[below] > surface[c])
                surface[below] = surface[c];
        }
        return surface;
    }
}
