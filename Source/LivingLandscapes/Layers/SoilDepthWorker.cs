using LivingLandscapes.Environment;
using LivingLandscapes.Geology;
using UnityEngine;
using Verse;

namespace LivingLandscapes.Layers;

/// <summary>
/// Soil depth in metres, from the natural landform (<see cref="SoilModel"/>). Computed at the same stage as the
/// height: with geological terrain on it decides where bedrock is exposed; with it off, vanilla's rock already
/// stands, so those cells read 0.
/// </summary>
public class SoilDepthWorker : EnvironmentLayerWorker
{
    public override GenerationStage StageFor(Map map) => EnvironmentLayerDefOf.LL_Landform.Worker.StageFor(map);

    public override float[] Compute(EnvironmentContext context)
    {
        float[] height = context.Get(EnvironmentLayerDefOf.LL_Landform);
        if (height == null)
            return null;
        var p = def.GetModExtension<SoilModelExtension>() ?? new SoilModelExtension();
        float cellSize = (EnvironmentLayerDefOf.LL_Landform.GetModExtension<GeologyGenerationExtension>() ?? new GeologyGenerationExtension()).cellSize;
        float[] slope = context.Get(EnvironmentLayerDefOf.LL_Slope);
        // The map's one drainage (#98): water crosses hollows to their spill point instead of collecting in every pit.
        float[] area = Drainage.Of(context).Area;
        float[] soil = SoilModel.SoilDepth(slope, area, cellSize, p, context.Get(EnvironmentLayerDefOf.LL_RockStrength));

        // How much rock shows is what the slopes, the drainage and the rock give: nothing shifts the soil toward a share of
        // rock per hilliness (owner 2026-12-25, issue #309). The share is measured here only for the log, so maps can be compared.
        if (StageFor(context.Map) == GenerationStage.Elevation)
        {
            float rockShare = Share(soil, context, cellSize, p, Coastline.SeaCells(context.Map));
            Log.Message($"[LivingLandscapes] Rock share on {context.Map} ({context.Map.TileInfo.HillinessForElevationGen}): {rockShare:P0} of the land would stand as mountain rock, before river deposits and passes.");
        }
        // Alluvium is soil the rivers laid down: floodplains, levees and bars are deep ground.
        float[] alluvium = context.Get(EnvironmentLayerDefOf.LL_Alluvium);
        if (alluvium != null && StageFor(context.Map) == GenerationStage.Elevation)
        {
            // Everything the rivers laid is soil on top of what the slope alone would carry. (While the load was laid twice, only the
            // part of the second laying beyond the passes' rise was counted; with one record there is one deposit, counted once.)
            for (int i = 0; i < soil.Length; i++)
                soil[i] += alluvium[i];
        }
        if (StageFor(context.Map) == GenerationStage.Plants)
        {
            TerrainFeature[] features = TerrainFeatures.Classify(context.Map);
            for (int i = 0; i < soil.Length; i++)
            {
                if (features[i] == TerrainFeature.Rock)
                    soil[i] = 0f;
            }
        }
        return soil;
    }

    private static float Share(float[] soil, EnvironmentContext context, float cellSize, SoilModelExtension p, bool[] sea)
    {
        float[] depth = GridMath.DistanceTo(i => soil[i] >= p.rockWallDepth, context.SizeX, context.SizeZ);
        return SoilModel.RockShare(depth, cellSize, p, sea);
    }
}
