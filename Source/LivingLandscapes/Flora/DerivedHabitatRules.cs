using System.Collections.Generic;

namespace LivingLandscapes.Flora;

/// <summary>One niche curve as plain numbers: where the plant does best, how far from it it still does well, and whether it saturates.</summary>
public readonly struct CurveSpec
{
    public readonly float optimum, tolerance;
    public readonly bool saturating;

    public CurveSpec(float optimum, float tolerance, bool saturating)
    {
        this.optimum = optimum;
        this.tolerance = tolerance;
        this.saturating = saturating;
    }
}

/// <summary>
/// How a plant nobody described gets site preferences from fields every plant already sets (#163). A signal counts only
/// when the mod author set it (it differs from vanilla's default); a plant that sets none stays a plain derived plant. Every
/// number comes from a law (<see cref="Principles.PlantLightResponse"/>) or from the habitats we wrote for vanilla plants that share the
/// signal (<see cref="Average"/>): nothing here is a threshold of its own.
/// </summary>
public static class DerivedHabitatRules
{
    /// <summary>Vanilla's PlantProperties.growMinGlow default.</summary>
    public const float VanillaGrowMinGlow = 0.51f;

    /// <summary>Vanilla's PlantProperties.growOptimalGlow default.</summary>
    public const float VanillaGrowOptimalGlow = 1f;

    /// <summary>Whether the plant states its own light limits.</summary>
    public static bool SetsGlowLimits(float growMinGlow, float growOptimalGlow)
        => System.Math.Abs(growMinGlow - VanillaGrowMinGlow) > 1e-4f || System.Math.Abs(growOptimalGlow - VanillaGrowOptimalGlow) > 1e-4f;

    /// <summary>The light curve of a plant with its own glow limits: optimum at vanilla's optimal glow, saturating above it.</summary>
    public static CurveSpec LightFromGlow(float growMinGlow, float growOptimalGlow)
        => new CurveSpec(growOptimalGlow, (float)Principles.PlantLightResponse.Tolerance(growMinGlow, growOptimalGlow), true);

    /// <summary>
    /// The mean curve of the described plants that share a signal (same wild terrain, same dies-to-light): their optimum and
    /// tolerance averaged, saturating if most of them are. Null when no described plant shares it.
    /// </summary>
    public static CurveSpec? Average(IReadOnlyCollection<CurveSpec> peers)
    {
        if (peers.Count == 0)
            return null;
        float optimum = 0f, tolerance = 0f;
        int saturating = 0;
        foreach (CurveSpec c in peers)
        {
            optimum += c.optimum;
            tolerance += c.tolerance;
            if (c.saturating)
                saturating++;
        }
        return new CurveSpec(optimum / peers.Count, tolerance / peers.Count, saturating * 2 > peers.Count);
    }

    /// <summary>
    /// Whether an undescribed plant is a canopy tree (#163, #193, #166). It must take long enough to grow a crown
    /// (<see cref="ShadeRadiusRules.CanopyMinGrowDays"/>), and it must be woody: vanilla calls it a tree (wood harvest), or its
    /// trunk blocks the wind, or it regrows from the same stock after harvest (a perennial: fruit and palm trees that are not
    /// felled for wood, like the coconut palm). A plant of the dark (a cave plant, or one that dies to light: a mushroom like
    /// the Odyssey boomshroom) is not woody, so regrowth alone does not make it a canopy tree. Drawn size is not read:
    /// visual mods rescale it.
    /// </summary>
    public static bool IsCanopy(bool isTree, float growDays, bool blocksWind, bool regrowsAfterHarvest, bool livesInDark = false)
        => growDays >= ShadeRadiusRules.CanopyMinGrowDays && (isTree || blocksWind || (regrowsAfterHarvest && !livesInDark));
}
