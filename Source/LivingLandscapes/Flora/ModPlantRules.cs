using System;

namespace LivingLandscapes.Flora;

/// <summary>
/// How the plant ecology treats plants and biomes that other mods define (#175, #162). Both rules read only vanilla
/// signals at runtime: no mod is referenced.
/// </summary>
public static class ModPlantRules
{
    /// <summary>
    /// Whether the viability filter (species the ground does not suit are dropped) runs on a cell. It does not on cave
    /// ground: light does not set what grows there. Cave ground is either the cell vanilla asked about as cave ground
    /// (<paramref name="cavePlants"/>) or a cell in a biome whose wild plants are all cave plants
    /// (<paramref name="biomeWildPlantsAreCavePlants"/>, vanilla's BiomeDef field). The second case is needed because a
    /// biome mod such as Biomes! Core clears <paramref name="cavePlants"/> for those biomes before our code runs, so
    /// the argument alone would send a fully underground biome through a light-based filter.
    /// </summary>
    public static bool FitnessFilterApplies(bool cavePlants, bool biomeWildPlantsAreCavePlants)
        => !cavePlants && !biomeWildPlantsAreCavePlants;

    /// <summary>
    /// Counts nested calls of a growth-rate getter on one thread. Vitality must multiply the rate once, but a plant
    /// class that overrides the getter and calls its base class's getter runs two patched getters, one inside the
    /// other. Only the outermost call applies vitality.
    /// </summary>
    public static class GrowthCallDepth
    {
        [ThreadStatic] private static int depth;

        public static int Current => depth;

        public static void Enter() => depth++;

        public static void Exit()
        {
            if (depth > 0)
                depth--;
        }

        /// <summary>True when called from the outermost getter, i.e. no other patched getter is still running around it.</summary>
        public static bool IsOutermost => depth == 1;
    }
}
