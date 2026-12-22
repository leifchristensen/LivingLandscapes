using System;
using System.Collections.Generic;

namespace LivingLandscapes.Geology;

/// <summary>Where one world river's water ends after the final routing (invariant 14). Game-free.</summary>
public class WorldRiverWater
{
    /// <summary>The map edge cell the river enters by, or -1 for a river rising on the map (its springs together).</summary>
    public int Entry = -1;

    /// <summary>The discharge the world gives the river, in the model's units.</summary>
    public double Discharge;

    /// <summary>
    /// The cells the water ends in (no receiver: the map edge, the sea, a closed basin) with how much of it, and whether
    /// that water left the world course by a division above the backwater and never came back to it.
    /// </summary>
    public readonly List<(int cell, double water, bool strayed)> Ends = new List<(int, double, bool)>();

    /// <summary>
    /// The share of the river's discharge that reaches its exit crossing. <paramref name="crossing"/>: the cells of the
    /// crossing the world course leaves by. <paramref name="sea"/>: the sea's cells where the river's exit is the sea
    /// (null otherwise): water ending in any of them counts too, whether it left the course as a delta's distributary or
    /// farther upstream (owner decision 2026-12-22: a river that reaches the open sea has arrived, at any sea cell of the map; the general
    /// course is what the world map gives). Water ending on land or in an inland pool does not count.
    /// </summary>
    public double ShareReaching(Func<int, bool> crossing, bool[] sea)
    {
        double reached = 0;
        foreach ((int cell, double water, bool strayed) in Ends)
        {
            if (crossing(cell) || (sea != null && sea[cell]))
                reached += water;
        }
        return Discharge > 0 ? reached / Discharge : 0;
    }
}

/// <summary>
/// Conservation of a world river's water over the routed map: each river's discharge is followed down the receivers and
/// divisions the router used, to where it ends. The router takes no lake, seepage or evaporation loss from a world
/// river's water, so what enters must end somewhere, and the check is where.
/// </summary>
public static class WorldDischarge
{
    /// <summary>A share this close to 1 is 1: the rounding of adding up a river's divided water in double precision.</summary>
    public const double Rounding = 1e-9;

    /// <param name="receiver">Each cell's downstream cell, -1 where water ends.</param>
    /// <param name="secondary">Each cell's second way, -1 where it does not divide.</param>
    /// <param name="secondaryShare">The share of a cell's water taking the second way.</param>
    /// <param name="inflow">World and other water entering each cell.</param>
    /// <param name="worldSource">The cells whose inflow is a world river's.</param>
    /// <param name="isEdge">A world source here is its own river entering the map; inner sources are one river's springs.</param>
    /// <param name="onCourse">The cells of the world rivers' courses.</param>
    /// <param name="inBackwater">A division at this cell is a delta's distributary, not a river leaving its course.</param>
    public static List<WorldRiverWater> Trace(int[] receiver, int[] secondary, float[] secondaryShare, float[] inflow, bool[] worldSource,
        Func<int, bool> isEdge, bool[] onCourse, Func<int, bool> inBackwater)
    {
        int n = receiver.Length;
        var rivers = new List<WorldRiverWater>();
        var sources = new List<List<int>>();
        List<int> springs = null;
        for (int i = 0; i < n; i++)
        {
            if (!worldSource[i] || inflow[i] <= 0f)
                continue;
            if (isEdge(i))
            {
                rivers.Add(new WorldRiverWater { Entry = i });
                sources.Add(new List<int> { i });
            }
            else
            {
                if (springs == null)
                {
                    rivers.Add(new WorldRiverWater());
                    sources.Add(springs = new List<int>());
                }
                springs.Add(i);
            }
        }
        if (rivers.Count == 0)
            return rivers;
        List<int> order = DonorsFirst(receiver, secondary);
        var kept = new double[n];
        var strayed = new double[n];
        for (int k = 0; k < rivers.Count; k++)
        {
            Array.Clear(kept, 0, n);
            Array.Clear(strayed, 0, n);
            foreach (int cell in sources[k])
            {
                kept[cell] += inflow[cell];
                rivers[k].Discharge += inflow[cell];
            }
            void Pass(int to, double water, double stray)
            {
                if (onCourse != null && onCourse[to])
                    kept[to] += water + stray;
                else
                {
                    kept[to] += water;
                    strayed[to] += stray;
                }
            }
            foreach (int c in order)
            {
                if (kept[c] + strayed[c] <= 0)
                    continue;
                int r = receiver[c];
                if (r < 0)
                {
                    if (kept[c] > 0)
                        rivers[k].Ends.Add((c, kept[c], false));
                    if (strayed[c] > 0)
                        rivers[k].Ends.Add((c, strayed[c], true));
                    continue;
                }
                double share = secondary[c] >= 0 ? secondaryShare[c] : 0.0;
                Pass(r, kept[c] * (1.0 - share), strayed[c] * (1.0 - share));
                if (share <= 0.0)
                    continue;
                double side = kept[c] * share, sideStrayed = strayed[c] * share;
                if (inBackwater(c))
                    Pass(secondary[c], side, sideStrayed);
                else
                    Pass(secondary[c], 0.0, side + sideStrayed);
            }
        }
        return rivers;
    }

    /// <summary>Every cell after all the cells that send water to it (cells in a loop are left out: their water is lost).</summary>
    private static List<int> DonorsFirst(int[] receiver, int[] secondary)
    {
        int n = receiver.Length;
        var waiting = new int[n];
        for (int c = 0; c < n; c++)
        {
            if (receiver[c] < 0)
                continue;
            waiting[receiver[c]]++;
            if (secondary[c] >= 0)
                waiting[secondary[c]]++;
        }
        var order = new List<int>(n);
        for (int c = 0; c < n; c++)
        {
            if (waiting[c] == 0)
                order.Add(c);
        }
        for (int head = 0; head < order.Count; head++)
        {
            int c = order[head];
            if (receiver[c] < 0)
                continue;
            if (--waiting[receiver[c]] == 0)
                order.Add(receiver[c]);
            if (secondary[c] >= 0 && --waiting[secondary[c]] == 0)
                order.Add(secondary[c]);
        }
        return order;
    }
}
