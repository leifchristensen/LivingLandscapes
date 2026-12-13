namespace LivingLandscapes.DevTools;

/// <summary>
/// The dry-hollows check (owner decision 2026-12-12, L17; issues #152 and #234): a closed hollow the map leaves dry is a defect
/// only where the closed-basin water balance says it holds a lake. The balance is the drainage's (<c>Drainage.HollowLevel</c>,
/// <c>Drainage.HollowHoldsLake</c>): a lake grows until evaporation from its surface plus seepage through its floor uses up the
/// water its catchment sends it, and it is a lake by the one lake rule. Where the climate sends no runoff the balance leaves the
/// hollow dry: a playa, the natural result, reported and not failed. The check replaces the fixed share of land (1.5%) the
/// dry hollows were bounded by, which did not read the climate. Game-free, so it is unit-tested.
/// </summary>
public static class DryHollowBalance
{
    /// <summary>What the check found, per dry hollow (a connected set of dry hollow cells).</summary>
    public struct Verdict
    {
        /// <summary>Dry hollows where the balance puts lake water on at least one cell: the defect (the check fails).</summary>
        public int Wet, WetCells;

        /// <summary>Dry hollows lying in hollows the balance leaves dry: playas (dry by the climate's water balance).</summary>
        public int Playas, PlayaCells;

        /// <summary>Dry hollows with no cell in a hollow the drainage balanced (the balance says nothing about them).</summary>
        public int Unbalanced, UnbalancedCells;

        /// <summary>A cell of the first failing hollow (where the balance holds a lake), or -1.</summary>
        public int FirstWetAt;

        public bool Fails => Wet > 0;
    }

    /// <summary>
    /// Judges each dry hollow (<paramref name="labels"/>: region per cell, -1 outside, <paramref name="regions"/> of them) against the
    /// water balance: <paramref name="hollowLevel"/> is where the balance sets each cell's hollow's water (NaN outside the hollows the
    /// drainage balanced) and <paramref name="holdsLake"/> whether that is a lake by the lake rule. A dry hollow fails where any of its
    /// cells lies below a balance level that holds a lake: the balance puts lake water there and the map has none. Otherwise it is a
    /// playa when any cell lies in a balanced hollow, and unbalanced when none does.
    /// </summary>
    public static Verdict Judge(int[] labels, int regions, float[] ground, float[] hollowLevel, bool[] holdsLake)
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
            if (wetAt[l] < 0 && holdsLake != null && holdsLake[i] && level > ground[i])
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
