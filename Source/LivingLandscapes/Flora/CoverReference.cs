using System.Collections.Generic;

namespace LivingLandscapes.Flora;

/// <summary>
/// The pure arithmetic behind the cover reference and the refill rate (#85, #158), kept free of game types so it can be
/// unit tested. The reference is a property of the ground and the species list, never of the plants standing now.
/// </summary>
public static class CoverReference
{
    /// <summary>Fraction of the sampled capacities the reference sits above (the map's "best ground").</summary>
    public const float BestGroundQuantile = 0.8f;

    /// <summary>
    /// The map's best ground for one species list: the 80th percentile of the sampled capacities (floored at
    /// <paramref name="minimum"/>), and the mean of <paramref name="share"/> over the same samples given that reference.
    /// Returns (1, mean share of 1) when nothing was sampled.
    /// </summary>
    public static (float capacity, float meanShare) Of(List<float> capacities, System.Func<float, float, float> share, float minimum, float minimumMeanShare)
    {
        if (capacities.Count == 0)
            return (1f, 1f);
        var sorted = new List<float>(capacities);
        sorted.Sort();
        float capacity = System.Math.Max(sorted[(int)(sorted.Count * BestGroundQuantile)], minimum);
        float sum = 0f;
        foreach (float c in capacities)
            sum += share(c, capacity);
        return (capacity, System.Math.Max(sum / capacities.Count, minimumMeanShare));
    }

    /// <summary>
    /// Death rate per plant of one species list: sum of (respawning share / lifespan days) over the shares' sum. 0 when no
    /// species has a limited lifespan. Each entry is (respawning share, lifespan days, 0 if unlimited).
    /// </summary>
    public static (float shares, float deaths) Deaths(IEnumerable<(float share, float lifespanDays)> species)
    {
        float shares = 0f, deaths = 0f;
        foreach (var (share, lifespan) in species)
        {
            shares += share;
            if (lifespan > 0f)
                deaths += share / lifespan;
        }
        return (shares, deaths);
    }
}
