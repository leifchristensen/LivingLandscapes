using System.Collections.Generic;

namespace LivingLandscapes.Flora;

/// <summary>
/// The pure arithmetic behind the refill rate (#85, #158), kept free of game types so it can be unit tested. (The per-map
/// cover reference that lived here is gone: cover follows each cell's own ground, #310.)
/// </summary>
public static class CoverReference
{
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
