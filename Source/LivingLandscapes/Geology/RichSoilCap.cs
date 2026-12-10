using System;
using System.Collections.Generic;

namespace LivingLandscapes.Geology;

/// <summary>
/// Rule stand-in (owner 2026-12-10: rich alluvial soil is at most 10% of any map). When the cells the ground rules make rich soil
/// are more than a share of the map, the thickest deposits keep it and the rest take the next rule that holds for them. It stands in
/// for a soil model in which only the thickest, longest-built floodplain carries a mature fertile soil. Game-free, so unit tests run it.
/// </summary>
public static class RichSoilCap
{
    /// <summary>The owner's share: rich alluvial soil on at most a tenth of any map.</summary>
    public const float OwnerShare = 0.1f;

    /// <summary>
    /// Caps the rich soil cells. <paramref name="rule"/> holds each cell's rule index and is changed in place; <paramref name="isRich"/>
    /// says which rules are rich soil; <paramref name="rank"/> is each cell's deposit thickness (the thickest keep rich soil; equal
    /// thicknesses, common because the layer is stored in 16-bit steps, are ordered by a scrambled cell index, so no side of the map is
    /// favoured); <paramref name="matches"/>(rule, cell) says whether a rule holds for a cell. A moved cell takes the first later
    /// rule that holds and is not rich soil, else the last rule (the default ground). Returns the number of cells moved.
    /// </summary>
    public static int Apply(int[] rule, bool[] isRich, Func<int, float> rank, int cellCount, float share, Func<int, int, bool> matches)
    {
        int limit = (int)Math.Floor(Math.Max(0f, Math.Min(1f, share)) * cellCount);
        var rich = new List<int>();
        for (int i = 0; i < cellCount; i++)
        {
            if (isRich[rule[i]])
                rich.Add(i);
        }
        if (rich.Count <= limit)
            return 0;
        var thickness = new float[cellCount];
        foreach (int i in rich)
        {
            float v = rank(i);
            thickness[i] = float.IsNaN(v) ? 0f : v;
        }
        rich.Sort((a, b) =>
        {
            int byThickness = thickness[b].CompareTo(thickness[a]);
            return byThickness != 0 ? byThickness : Scramble(a) != Scramble(b) ? Scramble(a).CompareTo(Scramble(b)) : a.CompareTo(b);
        });
        int last = isRich.Length - 1;
        for (int k = limit; k < rich.Count; k++)
        {
            int i = rich[k];
            int chosen = last;
            for (int r = rule[i] + 1; r < isRich.Length; r++)
            {
                if (!isRich[r] && matches(r, i))
                {
                    chosen = r;
                    break;
                }
            }
            rule[i] = chosen;
        }
        return rich.Count - limit;
    }

    /// <summary>A fixed, direction-free order of the cells for ties (Knuth's multiplicative hash of the index).</summary>
    private static uint Scramble(int cell) => unchecked((uint)cell * 2654435761u);
}
