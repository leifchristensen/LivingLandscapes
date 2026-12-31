using System;
using System.Collections.Generic;
using LivingLandscapes.Geology;

namespace LivingLandscapes.DevTools;

/// <summary>
/// The dry-hollows check (owner decision 2026-12-12, L17; issues #152 and #234): a closed hollow the map leaves dry is a defect
/// only where the closed-basin water balance says it holds a lake. The balance is the drainage's (<c>Drainage.HollowLevel</c>):
/// a lake grows until evaporation from its surface plus seepage through its floor uses up the water its catchment sends it, and
/// each still-water body below that level is a lake by the one lake rule (<see cref="LakeWater"/>, the rule the lake layer
/// applies). Where the climate sends no runoff the balance leaves the hollow dry: a playa, the natural result, reported and not
/// failed. The check replaces the fixed share of land (1.5%) the dry hollows were bounded by, which did not read the climate.
/// Game-free, so it is unit-tested.
/// </summary>
public static class DryHollowBalance
{
    /// <summary>Depth (height units) below its spill level from which a cell counts as in a hollow (as the drainage and the lake layer group them).</summary>
    private const float HollowDepth = 1e-4f;

    /// <summary>What the check found, per dry hollow (a connected set of dry hollow cells).</summary>
    public struct Verdict
    {
        /// <summary>Dry hollows where the balance puts lake water on at least one cell: the defect (the check fails).</summary>
        public int Wet, WetCells;

        /// <summary>Dry hollows lying in hollows the balance leaves dry: playas (dry by the water balance and the lake rule).</summary>
        public int Playas, PlayaCells;

        /// <summary>Dry hollows with no cell in a hollow the drainage balanced (the balance says nothing about them).</summary>
        public int Unbalanced, UnbalancedCells;

        /// <summary>A cell of the first failing hollow (where the balance holds a lake), or -1.</summary>
        public int FirstWetAt;

        public bool Fails => Wet > 0;
    }

    /// <summary>
    /// The cells where the water balance stands lake water: the law the lake layer paints by, evaluated again for the check. Each
    /// hollow is a connected area below one spill level (<paramref name="spill"/>, grouped as the drainage groups them); its water
    /// stands at its balance level (<paramref name="hollowLevel"/> at its lowest cell, at most the spill level). A flowing river
    /// (<paramref name="flowing"/>) divides that water into bodies, and each body is a lake only where it passes the lake rule
    /// (<paramref name="holdsLake"/>, floor and level) on its own (<see cref="WaterBalanceMath.StillWaterBodies"/>). River cells
    /// (<paramref name="inRiver"/>) are the river's water, not the lake's, so they are never returned. Water thinner than <paramref name="drawnFrom"/> is not drawn.
    /// </summary>
    public static bool[] LakeWater(float[] ground, float[] spill, float[] hollowLevel, Func<int, bool> inRiver, Func<int, bool> flowing,
        Func<float, float, bool> holdsLake, int sizeX, int sizeZ, float drawnFrom = 0f)
    {
        int n = ground.Length;
        var wet = new bool[n];
        if (spill == null || hollowLevel == null)
            return wet;
        GridMath.LabelRegions(i => spill[i] - ground[i] > HollowDepth, sizeX, sizeZ, out int[] region);
        var hollows = new Dictionary<(int, float), List<int>>();
        for (int i = 0; i < n; i++)
        {
            if (region[i] < 0)
                continue;
            var key = (region[i], spill[i]);
            if (!hollows.TryGetValue(key, out List<int> cells))
                hollows[key] = cells = new List<int>();
            cells.Add(i);
        }
        foreach (List<int> hollow in hollows.Values)
        {
            hollow.Sort((a, b) => ground[a].CompareTo(ground[b]));
            float balance = hollowLevel[hollow[0]];
            if (float.IsNaN(balance))
                continue;
            float level = Math.Min(spill[hollow[0]], balance);
            if (!holdsLake(ground[hollow[0]], level))
                continue;
            foreach (int c in WaterBalanceMath.StillWaterBodies(hollow, ground, level, flowing ?? (_ => false), floor => holdsLake(floor, level), sizeX, drawnFrom))
            {
                if (inRiver == null || !inRiver(c))
                    wet[c] = true;
            }
        }
        return wet;
    }

    /// <summary>
    /// Judges each dry hollow (<paramref name="labels"/>: region per cell, -1 outside, <paramref name="regions"/> of them) against the
    /// water balance: <paramref name="hollowLevel"/> is where the balance sets each cell's hollow's water (NaN outside the hollows the
    /// drainage balanced) and <paramref name="lakeWater"/> whether the balance stands lake water on the cell (<see cref="LakeWater"/>).
    /// A dry hollow fails where any of its cells lies below the balance level in lake water: the balance puts a lake there and the
    /// map has none. Otherwise it is a playa when any cell lies in a balanced hollow, and unbalanced when none does.
    /// </summary>
    public static Verdict Judge(int[] labels, int regions, float[] ground, float[] hollowLevel, bool[] lakeWater)
    {
        var verdict = new Verdict { FirstWetAt = -1 };
        if (regions <= 0)
            return verdict;
        var size = new int[regions];
        var wetAt = new int[regions];
        var balanced = new bool[regions];
        for (int l = 0; l < regions; l++)
            wetAt[l] = -1;
        for (int i = 0; i < labels.Length; i++)
        {
            int l = labels[i];
            if (l < 0)
                continue;
            size[l]++;
            float level = hollowLevel != null ? hollowLevel[i] : float.NaN;
            if (float.IsNaN(level))
                continue;
            balanced[l] = true;
            if (wetAt[l] < 0 && lakeWater != null && lakeWater[i] && level > ground[i])
                wetAt[l] = i;
        }
        for (int l = 0; l < regions; l++)
        {
            if (wetAt[l] >= 0)
            {
                verdict.Wet++;
                verdict.WetCells += size[l];
                if (verdict.FirstWetAt < 0)
                    verdict.FirstWetAt = wetAt[l];
            }
            else if (balanced[l])
            {
                verdict.Playas++;
                verdict.PlayaCells += size[l];
            }
            else
            {
                verdict.Unbalanced++;
                verdict.UnbalancedCells += size[l];
            }
        }
        return verdict;
    }
}
