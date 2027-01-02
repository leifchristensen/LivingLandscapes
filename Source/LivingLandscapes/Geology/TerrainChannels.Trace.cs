using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace LivingLandscapes.Geology;

/// <summary>
/// Stage 5, channel plans: the routed cells become channels (centre lines with widths, each joining its parent or leaving the
/// map) for vanilla's river painter and the logs.
/// </summary>
public static partial class TerrainChannels
{
    /// <summary>
    /// Channels as courses: each runs from its head (or where it enters the map) down through every junction where it
    /// brings the most water, and ends where it joins a larger one or leaves the map. Channels carrying a world river's
    /// water take its vanilla width. The world river is the channel the world river's course (<paramref name="worldLeg"/>, the
    /// erosion model's path from entry to exit, P-boundary-first #186) leaves the map along; without a course, the largest
    /// channel carrying world water that leaves the map.
    /// </summary>
    private static List<RiverPlan> Trace(List<int> cells, int[] receiver, int[] main, int[] branchFrom, float[] discharge, float[] inflow, bool[] world, float[] width,
        int sizeX, float runoff, float vanillaWidth, ChannelGeometry geometry, out int[] planOf, IReadOnlyList<int> worldLeg = null, int[] leavesBy = null, float[] filled = null, RiverBodies bodies = null)
    {
        int n = receiver.Length;
        planOf = new int[n];
        for (int i = 0; i < n; i++)
            planOf[i] = -1;
        var plans = new List<RiverPlan>();
        var ends = new List<int>();
        var parents = new List<int>();
        var peak = new List<float>();
        Vector2 Centre(int c) => new Vector2(c % sizeX + 0.5f, c / sizeX + 0.5f);
        // The channel's line between two cells that are no neighbours runs where its water is laid (Paint): over the river's water.
        void Through(RiverPlan plan, int from, int to, float floor, float across)
        {
            if (filled == null || bodies == null || RiverBodies.Adjacent(from, to, sizeX))
                return;
            foreach (int at in bodies.Between(from, to, filled, floor, out _))
            {
                plan.Main.Add(Centre(at));
                plan.MainWidth.Add(across);
            }
        }
        foreach (int c in cells)
        {
            if (planOf[c] < 0)
            {
                // A head: no channel flows into this cell as its main donor.
                planOf[c] = plans.Count;
                var plan = new RiverPlan();
                // A branch starts where it divided from its channel.
                if (branchFrom[c] >= 0)
                {
                    plan.Main.Add(Centre(branchFrom[c]));
                    plan.MainWidth.Add(Mathf.Max(1f, Mathf.Round(width[c])));
                    // Over the river's bank it leaves through the edge of the river's water (issue #403).
                    int wayOut = leavesBy?[branchFrom[c]] ?? branchFrom[c];
                    if (wayOut != branchFrom[c])
                    {
                        Through(plan, branchFrom[c], wayOut, filled?[c] ?? 0f, plan.MainWidth[0]);
                        plan.Main.Add(Centre(wayOut));
                        plan.MainWidth.Add(Mathf.Max(1f, Mathf.Round(width[c])));
                    }
                }
                plans.Add(plan);
                ends.Add(c);
                parents.Add(-1);
                peak.Add(0f);
            }
            int k = planOf[c];
            // Water entering from beyond the map, as the drainage area that would bring it (for drainage and wetness). Water that
            // rises inside the map (the springs of a headwater river) is not an entry: it is the channel's own source.
            if (RiverEntryRules.IsEdgeCell(c, sizeX, n / sizeX))
                plans[k].EntryArea += geometry.DrawnSizeWater(inflow[c]) / runoff;
            else
                plans[k].SourceArea += geometry.DrawnSizeWater(inflow[c]) / runoff;
            plans[k].Main.Add(Centre(c));
            plans[k].MainWidth.Add(Mathf.Max(1f, Mathf.Round(width[c])));
            plans[k].NominalWidth = width[c];
            ends[k] = c;
            peak[k] = Mathf.Max(peak[k], discharge[c]);
            if (world[c] && vanillaWidth > 0f)
                plans[k].VanillaWidth = vanillaWidth;
            int r = receiver[c];
            if (r >= 0 && main[r] == c)
            {
                planOf[r] = k;
                Through(plans[k], c, r, filled?[r] ?? 0f, plans[k].MainWidth[plans[k].MainWidth.Count - 1]);
            }
        }
        // Each channel that ends where a larger one passes joins it there.
        for (int k = 0; k < plans.Count; k++)
        {
            int r = receiver[ends[k]];
            if (r >= 0 && planOf[r] >= 0 && planOf[r] != k)
            {
                Through(plans[k], ends[k], r, filled?[r] ?? 0f, plans[k].MainWidth[plans[k].MainWidth.Count - 1]);
                plans[k].Main.Add(Centre(r));
                plans[k].MainWidth.Add(plans[k].MainWidth[plans[k].MainWidth.Count - 1]);
                parents[k] = planOf[r];
            }
        }

        // The world river: the channel that carries the course's water where it leaves (its cells drain along the course).
        int worldRiver = -1;
        if (worldLeg != null && worldLeg.Count > 0)
        {
            for (int c = worldLeg[0], step = 0; c >= 0 && step < n; c = receiver[c], step++)
            {
                if (planOf[c] >= 0)
                    worldRiver = planOf[c];
            }
        }
        // Without a course: the largest channel carrying world water that leaves the map.
        for (int k = 0; k < plans.Count && (worldLeg == null || worldLeg.Count == 0); k++)
        {
            if (parents[k] < 0 && plans[k].VanillaWidth > 0f && (worldRiver < 0 || peak[k] > peak[worldRiver]))
                worldRiver = k;
        }
        if (worldRiver >= 0)
            plans[worldRiver].WorldRiver = true;

        // Larger channels first (the world river leads), parents re-indexed.
        var sorted = new List<int>();
        for (int k = 0; k < plans.Count; k++)
            sorted.Add(k);
        sorted.Sort((a, b) => a == worldRiver ? -1 : b == worldRiver ? 1 : discharge[ends[b]].CompareTo(discharge[ends[a]]));
        var index = new int[plans.Count];
        for (int i = 0; i < sorted.Count; i++)
            index[sorted[i]] = i;
        var result = new List<RiverPlan>();
        foreach (int k in sorted)
        {
            plans[k].Parent = parents[k] >= 0 ? index[parents[k]] : -1;
            result.Add(plans[k]);
        }
        for (int i = 0; i < n; i++)
        {
            if (planOf[i] >= 0)
                planOf[i] = index[planOf[i]];
        }
        return result;
    }
}
