using System;
using HarmonyLib;
using LivingLandscapes.Environment;
using LivingLandscapes.Geology;
using RimWorld;
using Verse;

namespace LivingLandscapes.Patches;

/// <summary>
/// Geological terrain ("On" mode): after vanilla fills its elevation grid, generate the geological height and soil,
/// then classify the ground (ground rules): vanilla's elevation grid gets the rock classes, so its rock, roof, gravel,
/// cave and structure placement follows the geology; water, marsh and mud are planned for when terrain is picked.
/// Tile mutators (lakes, rivers, coasts...) still run after this, as in vanilla.
/// </summary>
[HarmonyPatch(typeof(GenStep_ElevationFertility), nameof(GenStep_ElevationFertility.Generate))]
public static class Patch_GenStep_ElevationFertility_Generate
{
    public static void Postfix(Map map)
    {
        if (!GeologicalTerrain.AppliesTo(map))
            return;
        try
        {
            var environment = map.GetComponent<MapComponent_Environment>();
            if (environment == null)
                return;
            environment.ComputeLayers(GenerationStage.Elevation);
            StrataRockNoise.Apply(map, environment.PlannedRock);
            DevTools.LayerImageExporter.ExportRock(environment.PlannedRock);
            ThingDef[] rock = environment.PlannedRock;
            environment.PlannedRock = null;
            if (!environment.TryGetGrid(EnvironmentLayerDefOf.LL_SoilDepth, out EnvironmentGrid soil)
                || !environment.TryGetGrid(EnvironmentLayerDefOf.LL_Landform, out EnvironmentGrid landform))
                return;

            // Biome border of a mixed-biome tile (#315): needs the ground height, before the terrain is laid.
            try
            {
                Gameplay.Ecotone.Decide(map, TileMutatorDefOf.MixedBiome?.GetModExtension<Gameplay.EcotoneExtension>() ?? new Gameplay.EcotoneExtension(), landform.ToArray());
            }
            catch (Exception e)
            {
                Log.Error($"[LivingLandscapes] Biome border failed; the vanilla line stays. {e}");
            }

            var generation = EnvironmentLayerDefOf.LL_Landform.GetModExtension<GeologyGenerationExtension>() ?? new GeologyGenerationExtension();
            var soilModel = EnvironmentLayerDefOf.LL_SoilDepth.GetModExtension<SoilModelExtension>() ?? new SoilModelExtension();
            var terraces = EnvironmentLayerDefOf.LL_Height.GetModExtension<TerraceExtension>() ?? new TerraceExtension();
            var wetnessModel = EnvironmentLayerDefOf.LL_Wetness.GetModExtension<Layers.WetnessExtension>() ?? new Layers.WetnessExtension();
            var ground = EnvironmentLayerDefOf.LL_Wetness.GetModExtension<GroundWriterExtension>() ?? new GroundWriterExtension();
            GroundFields fields = VanillaTerrainWriter.BuildFields(map, environment, soilModel, generation.cellSize, wetnessModel.ClimateOf(map), generation.wading);
            environment.PlannedCliffs = VanillaTerrainWriter.Write(map, fields, DefDatabase<GroundRulesDef>.GetNamed("LL_GroundRules"),
                soil.ToArray(), landform.ToArray(), generation.cellSize, terraces, out GroundCover[] cover);
            environment.PlannedCover = cover;
            // The water the ground is classified with: the wetness grid while the terrain switch is off, else the same
            // grid raised by the rain baseline (Layers/WaterField.cs). Same values, same null when there is no wetness grid.
            float[] wetness = Layers.WaterField.TerrainWater(environment, map);
            if (wetness != null)
            {
                float[] Layer(EnvironmentLayerDef def) => environment.TryGetGrid(def, out EnvironmentGrid g) ? g.ToArray() : null;
                float[] throughflow = GroundWriter.ThroughflowOf(Layer(EnvironmentLayerDefOf.LL_DrainageArea), Layer(EnvironmentLayerDefOf.LL_Slope),
                    Layer(EnvironmentLayerDefOf.LL_HeightAboveDrainage), generation.cellSize, ground, map.Size.x, map.Size.z);
                GroundWriter.Write(map, wetness, soil.ToArray(), ground, throughflow, Layer(EnvironmentLayerDefOf.LL_SurfaceWater));
            }
            GroundWriter.PlaceRichSoil(map, cover, environment, rock, generation.terrainChannels.sediment.grains, ground.richSoil);
        }
        catch (Exception e)
        {
            Log.Error($"[LivingLandscapes] Geological terrain failed; this map uses vanilla terrain. {e}");
        }
    }
}
