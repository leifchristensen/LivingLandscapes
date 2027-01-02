using System.Collections.Generic;
using LivingLandscapes.Environment;
using LivingLandscapes.Geology;
using UnityEngine;
using Verse;

namespace LivingLandscapes.Layers;

/// <summary>Tuning for the surface water model, set on the LL_SurfaceWater layer Def in XML.</summary>
public class SurfaceWaterExtension : DefModExtension
{
    /// <summary>
    /// Yearly evaporation from open water (mm) at 0 C, and how much it rises per degree of the tile's mean
    /// temperature. A closed hollow fills to its spill level when the rain its catchment collects beats evaporation
    /// from its surface; otherwise it holds a smaller lake (W6).
    /// </summary>
    public float evaporationAtZero = 400f;
    public float evaporationPerDegree = 60f;
    public float minEvaporation = 150f;

    /// <summary>
    /// Yearly evaporation from open water (mm) at a mean temperature: the potential evapotranspiration of the climate,
    /// which the site water balance (P25, <see cref="MoistureWorker"/>) also reads.
    /// </summary>
    public float Evaporation(float temperature) => Principles.WaterBalance.EvaporationFloat(temperature, minEvaporation, evaporationAtZero, evaporationPerDegree);

    /// <summary>
    /// Share of the rain on the catchment that runs off into the hollow (the rest soaks in or evaporates on land). Null:
    /// the same runoff the channels use, from the climate and the biome's absorption (<see cref="Geology.TerrainChannelSettings.RunoffOf"/>),
    /// so a desert's hollows stay dry playas and a bog's fill.
    /// </summary>
    public float? runoffShare;

    /// <summary>Depth (metres) the water must stand above a hollow's floor for the hollow to hold a lake (<see cref="HoldsLake"/>).</summary>
    public float minLakeDepth = 0.25f;

    /// <summary>
    /// The one lake rule (#180): a hollow holds a lake where its water stands at least <see cref="minLakeDepth"/> above its
    /// floor; shallower water is damp ground. Its size does not matter. With the balance level it decides the lake layer
    /// and the drainage line's standing water; with the spill level (the most the hollow can hold), whether a channel
    /// crossing the hollow leaves it to the lake model.
    /// </summary>
    public bool HoldsLake(float floor, float level) => level - floor >= minLakeDepth;
}

/// <summary>
/// The surface water the landform holds: lakes in closed hollows, filled from a water balance (W6), and the channels
/// <see cref="TerrainChannels"/> laid along drainage lines (W2, W3). Computed from the natural landform before any terrain is
/// placed, so terrain, cliffs and plants all follow one water plan.
/// </summary>
public static class SurfaceWaterModel
{
    public struct Result
    {
        /// <summary>Water depth in metres; 0 on dry ground.</summary>
        public float[] Depth;

        /// <summary>1 where water runs in a stream channel; 0 on dry ground and in still water (a flag, not a speed).</summary>
        public float[] Flow;
    }

    public static Result Compute(Map map, float[] landform, float[] drainage, SurfaceWaterExtension p, bool log = false, float[] spill = null,
        float[] hollowLevel = null)
    {
        int sizeX = map.Size.x, sizeZ = map.Size.z, n = landform.Length;
        float climate = (EnvironmentLayerDefOf.LL_Wetness.GetModExtension<WetnessExtension>() ?? new WetnessExtension()).ClimateOf(map);
        var result = new Result { Depth = new float[n], Flow = new float[n] };

        // The channels hold water up to the surface the carving gave them, flowing at full speed. Lakes join them there
        // rather than overlaying them.
        RiverSystem rivers = map.GetComponent<MapComponent_Environment>()?.PlannedRivers;
        float[] river = rivers?.WaterLevel;
        bool InRiver(int i) => river != null && !float.IsNaN(river[i]);
        bool InRiversBed(int i) => InRiver(i) || rivers != null && rivers.DryBed(i);
        for (int i = 0; river != null && i < n; i++)
        {
            if (!InRiver(i))
                continue;
            result.Depth[i] = Mathf.Max(0f, river[i] - landform[i]);
            result.Flow[i] = rivers.Still != null && rivers.Still[i] ? 0f : 1f;
        }

        int lakes = Lakes(map, landform, drainage, sizeX, sizeZ, p, result, InRiver, InRiversBed, spill, hollowLevel);

        if (!log)
            return result;
        int water = 0, flowing = 0;
        for (int i = 0; i < n; i++)
        {
            if (result.Depth[i] > 0f) water++;
            if (result.Flow[i] > 0f) flowing++;
        }
        Log.Message($"[LivingLandscapes] Surface water on {map}: {lakes} lakes, {water} water cells ({flowing} flowing), climate {climate:F2}.");
        return result;
    }

    /// <summary>
    /// Lakes: every closed hollow of the landform (found by filling depressions to their spill level) fills to the
    /// level where evaporation from its surface balances the runoff from its catchment, up to the spill level. A
    /// stream passing through a lake is still water there. <paramref name="spillLevel"/> is the map's one drainage
    /// (<see cref="Drainage.Spill"/>, #98): a closed basin is as deep as its rim and the water balance sets its level.
    /// Returns the number of lakes.
    /// </summary>
    private static int Lakes(Map map, float[] landform, float[] drainage, int sizeX, int sizeZ, SurfaceWaterExtension p, Result result,
        System.Func<int, bool> inRiver, System.Func<int, bool> inRiversBed, float[] spillLevel = null, float[] hollowLevel = null)
    {
        var filled = (float[])(spillLevel ?? landform).Clone();
        // Water leaves at the map's base levels (#97); without them (Off mode) every edge drains.
        float[] baseLevel = map.GetComponent<MapComponent_Environment>()?.PlannedBaseLevels;
        if (spillLevel == null && baseLevel != null)
            Geology.Outlets.Fill(filled, sizeX, sizeZ, baseLevel, 0f);
        else if (spillLevel == null)
            GridMath.FillDepressions(filled, sizeX, sizeZ, _ => false, 0f);
        // One hollow per connected flooded area and spill level (a hollow spilling into a lower one touches it).
        GridMath.LabelRegions(i => filled[i] - landform[i] > 1e-4f, sizeX, sizeZ, out int[] labels);
        var hollows = new Dictionary<(int, float), List<int>>();
        for (int i = 0; i < labels.Length; i++)
        {
            if (labels[i] < 0)
                continue;
            var key = (labels[i], filled[i]);
            if (!hollows.TryGetValue(key, out List<int> list))
                hollows[key] = list = new List<int>();
            list.Add(i);
        }

        float lakeShare = WaterBalance.LakeShare(map, out _);

        int lakes = 0;
        foreach (List<int> hollow in hollows.Values)
        {
            float spill = filled[hollow[0]];
            float catchment = 0f;
            foreach (int c in hollow)
                catchment = Mathf.Max(catchment, Mathf.Pow(10f, drainage[c]));

            // Lake area at balance: runoff in = net evaporation and floor seepage out; at least the water table where the
            // floor lies below it (the drainage's hollow balance, #149). Without it, the map-wide share.
            hollow.Sort((a, b) => landform[a].CompareTo(landform[b]));
            float level = hollowLevel != null && !float.IsNaN(hollowLevel[hollow[0]])
                ? Mathf.Min(spill, hollowLevel[hollow[0]])
                : WaterBalance.LakeLevel(hollow, landform, spill, catchment, lakeShare);
            if (!p.HoldsLake(landform[hollow[0]], level))
                continue;
            lakes++;
            // The lake rule again for each body a flowing river leaves of the hollow's water; bodies join through water the map draws (a stand-in, issue 366).
            foreach (int c in WaterBalanceMath.StillWaterBodies(hollow, landform, level, i => inRiver(i) && result.Flow[i] > 0f,
                         floor => p.HoldsLake(floor, level), sizeX, Geology.WaterDefinition.MinDepth))
            {
                // Pools in a river's bed are part of the river; its dry bars hold none (RiverSystem.DryBed).
                if (inRiversBed(c))
                    continue;
                result.Depth[c] = level - landform[c];
                result.Flow[c] = 0f;
            }
        }
        return lakes;
    }
}

/// <summary>Depth of surface water (metres): lakes in closed hollows and streams along drainage lines (<see cref="SurfaceWaterModel"/>).</summary>
public class SurfaceWaterWorker : EnvironmentLayerWorker
{
    public override GenerationStage StageFor(Map map) => EnvironmentLayerDefOf.LL_Landform.Worker.StageFor(map);

    public override float[] Compute(EnvironmentContext context)
    {
        float[] landform = context.Get(EnvironmentLayerDefOf.LL_Landform);
        float[] drainage = context.Get(EnvironmentLayerDefOf.LL_DrainageArea);
        if (landform == null || drainage == null || !GeologicalTerrain.AppliesTo(context.Map))
            return null;
        var p = def.GetModExtension<SurfaceWaterExtension>() ?? new SurfaceWaterExtension();
        return SurfaceWaterModel.Compute(context.Map, landform, drainage, p, log: true, spill: Drainage.Of(context)?.Spill,
            hollowLevel: Drainage.Of(context)?.HollowLevel).Depth;
    }
}

/// <summary>Where surface water runs: 1 in stream channels, 0 in still water and on land (<see cref="SurfaceWaterModel"/>). Its speed in metres per second is <see cref="Geology.WadingField.Speeds"/>.</summary>
public class WaterFlowWorker : EnvironmentLayerWorker
{
    public override GenerationStage StageFor(Map map) => EnvironmentLayerDefOf.LL_Landform.Worker.StageFor(map);

    public override float[] Compute(EnvironmentContext context)
    {
        float[] landform = context.Get(EnvironmentLayerDefOf.LL_Landform);
        float[] drainage = context.Get(EnvironmentLayerDefOf.LL_DrainageArea);
        if (landform == null || drainage == null || !GeologicalTerrain.AppliesTo(context.Map))
            return null;
        var p = EnvironmentLayerDefOf.LL_SurfaceWater.GetModExtension<SurfaceWaterExtension>() ?? new SurfaceWaterExtension();
        return SurfaceWaterModel.Compute(context.Map, landform, drainage, p, spill: Drainage.Of(context)?.Spill,
            hollowLevel: Drainage.Of(context)?.HollowLevel).Flow;
    }
}
