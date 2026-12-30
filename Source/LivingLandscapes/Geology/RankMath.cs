using System;

namespace LivingLandscapes.Geology;

/// <summary>Rank mapping of a score onto a reference distribution. Pure math, no game types, so it is unit-tested.</summary>
public static class RankMath
{
    /// <summary>Gives each cell the reference value of the same rank its score has (highest score, highest value).</summary>
    public static float[] Map(float[] score, float[] reference)
    {
        int n = score.Length;
        var order = new int[n];
        for (int i = 0; i < n; i++)
            order[i] = i;
        Array.Sort(order, (a, b) => score[a].CompareTo(score[b]));
        var sorted = (float[])reference.Clone();
        Array.Sort(sorted);
        var result = new float[n];
        for (int k = 0; k < n; k++)
            result[order[k]] = sorted[k];
        return result;
    }
}
