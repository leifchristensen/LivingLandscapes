using System.Collections.Generic;
using LivingLandscapes.Climate;
using LivingLandscapes.Environment;
using LivingLandscapes.Geology;
using UnityEngine;
using Verse;

namespace LivingLandscapes.Layers;

/// <summary>Tuning for <see cref="WetnessWorker"/>, set on the layer Def in XML.</summary>
public class WetnessExtension : DefModExtension
{
    /// <summary>Drainage area (log10 cells) from which a cell counts as a drainage line (gully, wash, stream).</summary>
    public float channelArea = 2.5f;

    /// <summary>Height above the nearest drainage line (metres) over which groundwater wetness falls to 1/e.</summary>
    public float heightAboveDrainageScale = 2f;

    /// <summary>
    /// Floodplains: larger channels flood higher and keep the water table up over a wider band. The height scale above
    /// grows by this share for every tenfold of drainage area beyond <see cref="channelArea"/>, so a great river gets a
    /// broad wet floodplain and a gully a narrow damp strip.
    /// </summary>
    public float floodGrowthPerDecade = 0.4f;

    /// <summary>Smoothing (cells) of the surface whose slope enters the wetness index, so boulders and hummocks don't speckle it.</summary>
    public float slopeSmoothing = 2f;

    /// <summary>Wetness index range mapped to 0..1: ln(upslope area / slope).</summary>
    public FloatRange wetnessIndexRange = new FloatRange(4f, 13f);

    /// <summary>
    /// Share of the wetness index (versus height above drainage) in topographic wetness where no water stands on the
    /// drainage line: there both only estimate the water table.
    /// </summary>
    public float wetnessIndexWeight = 0.5f;

    /// <summary>
    /// Slopes (height per cell) over which a lake's or river's water table stops spreading up its bank: it saturates the
    /// shore fully below the first, and not at all from the second, where the bank drains.
    /// </summary>
    public FloatRange pondingSlope = new FloatRange(0.1f, 0.3f);


    /// <summary>
    /// Tile rainfall (mm) treated as fully wet. Drier tiles sharpen wetness: only the strongest drainage lines stay
    /// wet, so moisture in deserts follows washes closely.
    /// </summary>
    public float wetRainfallMm = 1500f;

    /// <summary>Sharpening exponent on the driest tiles (1 = none, on fully wet tiles).</summary>
    public float aridSharpening = 3f;

    /// <summary>Rainfall share assumed when the tile reports none (pocket maps, mod-made tiles).</summary>
    public float unknownRainfall = 0.4f;

    /// <summary>
    /// 0..1 climate wetness of a map's tile from its rainfall, shifted by the map's water regime (a wetland is wet
    /// whatever its rainfall).
    /// </summary>
    public float ClimateOf(Map map) => ClimateOf(map, map.TileInfo?.rainfall ?? 0f, false);

    /// <summary>
    /// The same for a rainfall (mm): one cell of a mixed-biome map follows its slid rainfall (#315), where
    /// <paramref name="known"/> is true and 0 mm means no rain. A tile's 0 means the tile reports none.
    /// </summary>
    public float ClimateOf(Map map, float rainfall, bool known)
    {
        float climate = known || rainfall > 0f ? rainfall / wetRainfallMm : unknownRainfall;
        return Mathf.Clamp01(climate + (map.GetComponent<MapComponent_Environment>()?.PlannedRivers?.Regime?.climateOffset ?? 0f));
    }
}

/// <summary>
/// 0..1 topographic wetness: where water collects and the water table lies close to the surface, before any surface
/// water is placed. Combines the wetness index ln(upslope area / slope) with the height above the nearest drainage
/// line (low ground beside washes and streams stays damp), then sharpens it on dry tiles. Drives soil fertility, wet
/// ground (mud, marsh, ponds) and moisture. A seep (a drainage line whose water moves through the ground) wets its bed
/// and its banks from the water table under it.
/// </summary>
public class WetnessWorker : EnvironmentLayerWorker
{
    public override GenerationStage StageFor(Map map) => EnvironmentLayerDefOf.LL_Height.Worker.StageFor(map);

    public override float[] Compute(EnvironmentContext context)
    {
        // The natural surface, not the terraced one: terrace treads are flat and would read as pits.
        float[] height = context.Get(EnvironmentLayerDefOf.LL_Landform);
        float[] drainage = context.Get(EnvironmentLayerDefOf.LL_DrainageArea);
        if (height == null || drainage == null)
            return null;
        var p = def.GetModExtension<WetnessExtension>() ?? new WetnessExtension();
        float[] slope = GridMath.Slope(GridMath.Blur(height, context.SizeX, context.SizeZ, p.slopeSmoothing), context.SizeX, context.SizeZ);
        float cellSize = (EnvironmentLayerDefOf.LL_Landform.GetModExtension<GeologyGenerationExtension>() ?? new GeologyGenerationExtension()).cellSize;
        int n = height.Length;

        // The water table meets a river at its water surface, not its bed.
        RiverSystem rivers = context.Map.GetComponent<MapComponent_Environment>()?.PlannedRivers;
        Drainage flow = Drainage.WithFloor(context);
        float[] drainageHeight = flow.LineHeight(p.channelArea, rivers?.WaterLevel, rivers?.ChannelOf, out float[] lineArea, out bool[] lineWater);
        // Where the drainage line below is a seep, the water table lies under its bed (#315).
        float[] seepTable = SeepTables(flow, rivers, context.Get(EnvironmentLayerDefOf.LL_SoilDepth), drainageHeight, lineArea, lineWater);

        float climate = p.ClimateOf(context.Map);
        float[] rainfall = ClimateSlide.Rainfall(context.Map);   // a mixed-biome map's rainfall cell by cell (#315)
        var wetness = new float[n];
        for (int i = 0; i < n; i++)
        {
            float area = Mathf.Pow(10f, drainage[i]);
            float tanSlope = slope[i] / cellSize;
            float index = (float)Principles.TerrainWetness.WetnessIndex(area, tanSlope);
            float indexWet = Mathf.InverseLerp(p.wetnessIndexRange.min, p.wetnessIndexRange.max, index);
            bool seepBelow = seepTable != null && !float.IsNaN(seepTable[i]);
            float aboveDrainage = Mathf.Max(0f, height[i] - drainageHeight[i]) + (seepBelow ? seepTable[i] : 0f);
            // lineArea/channelArea are log10 cells here; the law takes cells. The water regime nudges the result, not the law.
            float floodScale = (float)Principles.TerrainWetness.FloodScale(p.heightAboveDrainageScale, p.floodGrowthPerDecade,
                               Mathf.Pow(10f, lineArea[i]), Mathf.Pow(10f, p.channelArea))
                               * (rivers?.Regime?.floodplainScale ?? 1f);
            float groundwater = (float)Principles.TerrainWetness.GroundwaterCloseness(aboveDrainage, floodScale);
            // Both predict how near the water table comes (P23): water gathering on the slope, or a drainage line close
            // below, and are weighed together. Where water stands on that line (a lake or river) its surface is the water
            // table, which saturates a gentle shore on its own; a steep bank drains. A seep's water table does the same
            // from under its bed.
            float topographic = p.wetnessIndexWeight * indexWet + (1f - p.wetnessIndexWeight) * groundwater;
            if (lineWater[i] || seepBelow)
                topographic = Mathf.Max(topographic, groundwater * Mathf.InverseLerp(p.pondingSlope.max, p.pondingSlope.min, slope[i]));
            wetness[i] = (float)Principles.TerrainWetness.ClimateSharpened(topographic, rainfall == null ? climate : p.ClimateOf(context.Map, rainfall[i], true), p.aridSharpening);
        }

        return wetness;
    }

    /// <summary>
    /// For every cell whose drainage line is a seep, the depth (m) of the water table under that seep's bed
    /// (<see cref="Principles.TerrainWetness.SeepTableDepth"/>: its water as a share of what it can hold, and its soil
    /// depth); NaN where the line below is not a seep, or is a seep on bare rock (no soil, so no saturated ground). A cell takes its line from the cell it drains to, exactly as
    /// <see cref="Drainage.LineHeight"/> hands down the line's height: where a cell's line values are its receiver's, so
    /// is its seep. Read here only; the drainage and the lakes do not see it.
    /// </summary>
    private static float[] SeepTables(Drainage flow, RiverSystem rivers, float[] soilDepth, float[] line, float[] lineArea, bool[] lineWater)
    {
        if (rivers?.Seep == null)
            return null;
        if (soilDepth == null)
        {
            Log.Warning("[LivingLandscapes] Wetness: no soil depth layer, so seeps do not wet the ground from their water table.");
            return null;
        }
        int n = line.Length;
        int[] next = flow.Receiver;
        // Receivers lie lower on the filled surface: low to high resolves each cell's receiver first.
        var order = new int[n];
        var keys = (float[])flow.Filled.Clone();
        for (int i = 0; i < n; i++)
            order[i] = i;
        System.Array.Sort(keys, order);
        var table = new float[n];
        foreach (int c in order)
        {
            int r = next[c];
            // Standing water is its own water table, whatever lies under it.
            if (lineWater[c])
                table[c] = float.NaN;
            // The law is about water moving through saturated soil: on bare rock there is none to hold a water table, and
            // the line is a dry drainage line like any other.
            else if (rivers.Seep[c])
                table[c] = soilDepth[c] > 0f ? (float)Principles.TerrainWetness.SeepTableDepth(rivers.SeepWater?[c] ?? 1f, soilDepth[c]) : float.NaN;
            else if (r < 0 || line[c] != line[r] || lineArea[c] != lineArea[r])
                table[c] = float.NaN;
            else
                table[c] = table[r];
        }
        return table;
    }
}
