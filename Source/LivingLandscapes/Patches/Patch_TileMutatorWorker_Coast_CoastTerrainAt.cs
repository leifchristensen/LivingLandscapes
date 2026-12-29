using HarmonyLib;
using LivingLandscapes.Environment;
using RimWorld;
using Verse;

namespace LivingLandscapes.Patches;

/// <summary>
/// The coast mutator paints sea water and, beside it, a band of beach sand. Where the geology shaped this map's coast, that sand is
/// never painted: the terrain the geology laid stays. So sand only appears where the geology's own rules put it, and proper beaches
/// come later, from a shore process of their own. Land in the sea: where resistant rock stands as sea stacks
/// (<see cref="MapComponent_Environment.PlannedStacks"/>), the mutator leaves the terrain the geology planned instead of painting sea
/// over it. Elsewhere the sea is shallow or deep by the depth of the sea floor.
/// </summary>
[HarmonyPatch(typeof(TileMutatorWorker_Coast), "CoastTerrainAt")]
public static class Patch_TileMutatorWorker_Coast_CoastTerrainAt
{
    public static void Postfix(IntVec3 cell, Map map, ref TerrainDef __result)
    {
        var environment = map.GetComponent<MapComponent_Environment>();
        if (environment == null || !cell.InBounds(map))
            return;
        int i = map.cellIndices.CellToIndex(cell);
        if (__result == null)
            return;
        // Resistant rock the sea leaves standing: neither sea nor beach is painted over it.
        if (environment.PlannedStacks?[i] ?? false)
        {
            __result = null;
            return;
        }
        // The geology shaped this coast, so its dry land beside the sea is its own, not vanilla's beach sand. Where no sea level was
        // planned (NaN), the geology did not shape the coast and vanilla keeps its sand.
        if (!__result.IsWater && !float.IsNaN(environment.PlannedSeaLevel))
        {
            __result = null;
            return;
        }
        // A pocket of the coast pattern cut off from the open sea is not sea (#376): the terrain the geology laid stays.
        if (__result.IsWater && !float.IsNaN(environment.PlannedSeaLevel) && !Geology.Coastline.IsOpenSea(map, i))
        {
            __result = null;
            return;
        }
        // Shallow or deep by the sea floor's own depth: bars, delta fronts and channels show in the water; ground the rivers built
        // above the sea is land. Deep is decided by the wading law, as for rivers and lakes (still water: by its depth alone).
        if ((__result == TerrainDefOf.WaterOceanShallow || __result == TerrainDefOf.WaterOceanDeep) && !float.IsNaN(environment.PlannedSeaLevel)
            && !float.IsNaN(environment.PlannedShallowDepth) && environment.HasLayer(EnvironmentLayerDefOf.LL_Landform))
        {
            float below = environment.PlannedSeaLevel - environment.ValueAt(EnvironmentLayerDefOf.LL_Landform, cell, environment.PlannedSeaLevel);
            __result = below <= 0f ? null : Principles.Wading.Hazard(below, 0, environment.PlannedShallowDepth) >= 1 ? TerrainDefOf.WaterOceanDeep : TerrainDefOf.WaterOceanShallow;
        }
    }
}
