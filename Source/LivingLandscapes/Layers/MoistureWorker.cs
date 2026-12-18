using LivingLandscapes.Climate;
using LivingLandscapes.Environment;
using LivingLandscapes.Geology;
using UnityEngine;
using Verse;

namespace LivingLandscapes.Layers;

/// <summary>Tuning for <see cref="MoistureWorker"/>, set on the layer Def in XML.</summary>
public class MoistureExtension : DefModExtension
{
    /// <summary>Distance (cells) over which water proximity falls to 1/e.</summary>
    public float waterReachCells = 10f;

    /// <summary>
    /// Site water balance (P25): the moisture rain alone keeps in the root zone of freely drained ground, approached as the
    /// aridity index (rainfall over potential evaporation) grows; half of it where the aridity index is
    /// <see cref="aridityHalf"/>.
    /// </summary>
    public float climateMoistureMax = 0.5f;
    public float aridityHalf = 0.5f;

    /// <summary>
    /// What the terrain readers (soil fertility, wet ground) read of the water field (#132). Off (the
    /// default, and what every map uses today): they read the topographic wetness W alone, exactly as before the two water
    /// layers were merged. On: they read the ground term G = 1 - (1 - C)(1 - W) - the wetness raised by the moisture the
    /// rain already keeps in drained ground - so a wet climate makes ground wetter even on a slope. Plants always read the
    /// full moisture M (this layer) and never change with this switch. See <see cref="WaterField.TerrainWater"/>.
    /// </summary>
    public bool terrainReadsMoisture = false;
}

/// <summary>
/// 0..1 moisture: the water rain keeps in freely drained ground (P25, site water balance), raised by topographic wetness
/// (<see cref="WetnessWorker"/>: water gathering from upslope, the water table) and toward 1 near surface water. Each
/// source wets what the others leave dry: moisture = 1 - (1 - climate)(1 - wetness)(1 - proximity).
/// </summary>
public class MoistureWorker : EnvironmentLayerWorker
{
    public override float[] Compute(EnvironmentContext context)
    {
        float[] distance = context.Get(EnvironmentLayerDefOf.LL_WaterDistance);
        float[] wetness = context.Get(EnvironmentLayerDefOf.LL_Wetness);
        if (distance == null)
            return null;

        var p = def.GetModExtension<MoistureExtension>() ?? new MoistureExtension();
        float aridity = AridityIndex(context.Map);
        float climate = ClimateBaseline(aridity, p);
        float[] climateByCell = ClimateSlide.Moisture(context.Map);   // a mixed-biome map's rain-only moisture, cell by cell (#315)
        var moisture = new float[distance.Length];
        for (int i = 0; i < moisture.Length; i++)
        {
            float proximity = (float)Principles.WaterBalance.WaterProximity(distance[i], p.waterReachCells);
            // The one water formula (#132): rain, terrain and open water, each wetting what the others leave dry.
            moisture[i] = WaterFieldMath.Moisture(climateByCell?[i] ?? climate, wetness?[i] ?? 0f, proximity);
        }
        Log.Message($"[LivingLandscapes] Moisture on {context.Map}: rainfall {context.Map.TileInfo?.rainfall ?? 0f:F0} mm, " +
                    $"aridity index {aridity:F2}, moisture from rain alone {climate:F2} (P25).");
        return moisture;
    }

    /// <summary>
    /// The rain baseline C (P25): the moisture rain alone keeps in freely drained ground at this aridity index - the site
    /// water balance of <see cref="MoistureExtension.climateMoistureMax"/>, half of it at
    /// <see cref="MoistureExtension.aridityHalf"/>. One place, read the same way by <see cref="WaterField"/> when the
    /// terrain is asked for the ground term instead of the wetness.
    /// </summary>
    public static float ClimateBaseline(float aridity, MoistureExtension p) =>
        Principles.WaterBalance.ClimateMoistureFloat(aridity, p.climateMoistureMax, p.aridityHalf);

    /// <summary>
    /// Aridity index P / PET: the tile's yearly rainfall over the evaporation its mean temperature drives, the same
    /// evaporation the lake model balances (<see cref="SurfaceWaterExtension.Evaporation"/>).
    /// </summary>
    public static float AridityIndex(Map map) =>
        AridityIndex(map.TileInfo?.rainfall ?? 0f, WorldAltitude.TemperatureAt(map.Tile, map.TileInfo));

    /// <summary>The same index for any rainfall (mm) and mean temperature: the one chain, whether for the tile or for one cell of a mixed-biome map.</summary>
    public static float AridityIndex(float rainfall, float temperature)
    {
        var surface = EnvironmentLayerDefOf.LL_SurfaceWater.GetModExtension<SurfaceWaterExtension>() ?? new SurfaceWaterExtension();
        return Principles.WaterBalance.AridityIndexFloat(rainfall, surface.Evaporation(temperature));
    }

    /// <summary>The moisture rain alone keeps in drained ground at a rainfall (mm) and mean temperature.</summary>
    public static float ClimateMoisture(float rainfall, float temperature, MoistureExtension p) =>
        ClimateBaseline(AridityIndex(rainfall, temperature), p);
}
