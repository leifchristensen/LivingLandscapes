using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace LivingLandscapes.Geology;

/// <summary>Tuning for <see cref="GroundWriter"/>, set on the wetness layer Def in XML.</summary>
public class GroundWriterExtension : DefModExtension
{
    /// <summary>Weights of wetness and soil depth in the fertility score; the rest is noise for natural variety.</summary>
    public float fertilityWetness = 0.55f;
    public float fertilitySoilDepth = 0.35f;
    public float fertilityNoise = 0.1f;

    /// <summary>
    /// Weight of throughflow enrichment (<see cref="Throughflow"/>, #187) in the fertility score and the rich-soil patches: soil
    /// along drainage lines is darker and richer, uphill of where surface water forms. 0: off.
    /// </summary>
    public float fertilityThroughflow = 1.4f;

    /// <summary>What makes soil rich (<see cref="RichSoil"/>, issue 447).</summary>
    public RichSoilSettings richSoil = new RichSoilSettings();

    /// <summary>Drainage area (log10 cells) where throughflow starts, and where a cell carries it in full.</summary>
    public float throughflowAreaMin = 0.5f;
    public float throughflowAreaFull = 2.5f;

    /// <summary>Gradient (rise over run) at which the water is fully moving; below it saturation tends to stagnate.</summary>
    public float throughflowMovingGradient = 0.03f;

    /// <summary>
    /// Thin, branching lines: throughflow is weighted by how far a cell's drainage area stands above its surroundings
    /// (<see cref="Throughflow.Profile"/>): blur radius (cells), the log10 area excess that counts as the axis, and how much
    /// the profile applies (0: lines as wide as the flow's spread; 1: only the axis).
    /// </summary>
    public float throughflowProfileSigma = 2f;
    public float throughflowProfileRange = 0.3f;
    public float throughflowThinning = 0.85f;

    /// <summary>Height above the drainage line (metres) over which throughflow falls to 1/e.</summary>
    public float throughflowReachHeight = 2.5f;

    /// <summary>Soil depth (metres) counted as fully deep for the fertility score.</summary>
    public float deepSoil = 2f;
}

/// <summary>
/// Makes vanilla's soils follow the geology ("On" mode). Vanilla picks soil, rich soil, sand and so on from its
/// fertility grid, and patches (rich soil, moss...) from each biome's patch-maker noise. Both are rank-mapped from our
/// fields: the wettest, deepest-soiled cells get vanilla's highest fertility values and the patch makers' highest
/// noise values. Each biome keeps its own share of its ordinary soils; only where they lie changes. Water, marsh and mud
/// are not left to noise: the ground rules place them from the surface water model. Nor is rich soil: <see cref="PlaceRichSoil"/>.
/// </summary>
public static class GroundWriter
{
    /// <summary>Elevation below which ground is soil (the ground rules write 0.3 for it; rock and gravel start at 0.55).</summary>
    private const float SoilElevation = 0.55f;

    private static readonly AccessTools.FieldRef<TerrainPatchMaker, ModuleBase> PatchNoise =
        AccessTools.FieldRefAccess<TerrainPatchMaker, ModuleBase>("noise");
    private static readonly AccessTools.FieldRef<TerrainPatchMaker, Map> PatchMap =
        AccessTools.FieldRefAccess<TerrainPatchMaker, Map>("currentlyInitializedForMap");

    /// <summary>Throughflow enrichment per cell from the drainage layers, or null when a layer is missing.</summary>
    public static float[] ThroughflowOf(float[] drainageArea, float[] slope, float[] heightAboveDrainage, float cellSize, GroundWriterExtension p, int sizeX, int sizeZ)
    {
        if (drainageArea == null || slope == null || heightAboveDrainage == null)
            return null;
        var t = new float[drainageArea.Length];
        float[] surrounding = GridMath.Blur(drainageArea, sizeX, sizeZ, p.throughflowProfileSigma);
        for (int i = 0; i < t.Length; i++)
            t[i] = Throughflow.Profile(drainageArea[i], surrounding[i], p.throughflowProfileRange, p.throughflowThinning) * Throughflow.Of(drainageArea[i], slope[i] / cellSize, heightAboveDrainage[i],
                p.throughflowAreaMin, p.throughflowAreaFull, p.throughflowMovingGradient, p.throughflowReachHeight);
        return t;
    }

    /// <summary>Rewrites the fertility grid and the biome's wet patch makers. Call after the elevation grid is written.</summary>
    public static void Write(Map map, float[] wetness, float[] soilDepth, GroundWriterExtension p, float[] throughflow = null, float[] surfaceWater = null)
    {
        int sizeX = map.Size.x, sizeZ = map.Size.z, n = wetness.Length;
        var noise = new Perlin(0.05, 2.0, 0.5, 3, Rand.Int, QualityMode.Medium);

        // Fertility: our score, ranked onto vanilla's own fertility values.
        MapGenFloatGrid fertility = MapGenerator.Fertility;
        var vanilla = new float[n];
        var score = new float[n];
        for (int i = 0; i < n; i++)
        {
            IntVec3 c = map.cellIndices.IndexToCell(i);
            vanilla[i] = fertility[c];
            float deep = Mathf.Clamp01(soilDepth[i] / Mathf.Max(0.01f, p.deepSoil));
            score[i] = p.fertilityWetness * wetness[i] + p.fertilitySoilDepth * deep
                       + p.fertilityThroughflow * (throughflow == null ? 0f : throughflow[i])
                       + p.fertilityNoise * (0.5f + 0.5f * (float)noise.GetValue(c.x, 0.0, c.z));
        }
        // Only ground that stays soil takes part: water, rock and gravel keep their cells out of the ranking, or they would use
        // up the best soils' share (the wettest cells are the ones that become lakes) and leave the drainage lines none.
        MapGenFloatGrid elevation0 = MapGenerator.Elevation;
        var land = new List<int>();
        for (int i = 0; i < n; i++)
        {
            if (elevation0[map.cellIndices.IndexToCell(i)] < SoilElevation && (surfaceWater == null || surfaceWater[i] <= 0f))
                land.Add(i);
        }
        var landScore = new float[land.Count];
        var landVanilla = new float[land.Count];
        for (int k = 0; k < land.Count; k++)
        {
            landScore[k] = score[land[k]];
            landVanilla[k] = vanilla[land[k]];
        }
        float[] landRanked = RankMath.Map(landScore, landVanilla);
        var ranked = (float[])vanilla.Clone();
        for (int k = 0; k < land.Count; k++)
            ranked[land[k]] = landRanked[k];
        for (int i = 0; i < n; i++)
            fertility[map.cellIndices.IndexToCell(i)] = ranked[i];

        // Soil patches (moss...) in the wettest ground; never on rock or rough stone.
        MapGenFloatGrid elevation = MapGenerator.Elevation;
        int wetMakers = 0;
        foreach (TerrainPatchMaker maker in map.Biome.terrainPatchMakers)
        {
            if (!IsWetPatchMaker(maker))
                continue;
            var own = new Perlin(maker.perlinFrequency, maker.perlinLacunarity, maker.perlinPersistence, maker.perlinOctaves,
                Rand.Range(0, int.MaxValue), QualityMode.Medium);
            var reference = new float[n];
            var wet = new float[n];
            for (int i = 0; i < n; i++)
            {
                IntVec3 c = map.cellIndices.IndexToCell(i);
                reference[i] = (float)own.GetValue(c.x, 0.0, c.z);
                wet[i] = elevation[c] >= 0.61f ? -1f : wetness[i] + p.fertilityThroughflow * (throughflow == null ? 0f : throughflow[i]) + p.fertilityNoise * reference[i];
            }
            PatchNoise(maker) = new GridNoise(RankMath.Map(wet, reference), sizeX, sizeZ);
            PatchMap(maker) = map;
            wetMakers++;
        }
        Log.Message($"[LivingLandscapes] Ground follows wetness and soil on {map}: fertility rank-mapped, {wetMakers} soil patch makers steered.");
    }

    /// <summary>
    /// Makes soil rich where the soil law says so (<see cref="RichSoil"/>), from each cell's grains (a river's visible deposit, else
    /// the rock beneath), soil depth, groundwater and climate. Only ground that is soil takes part: swampy ground, water, sand,
    /// gravel and rock keep what the ground rules gave them.
    /// </summary>
    public static void PlaceRichSoil(Map map, GroundCover[] cover, Environment.MapComponent_Environment environment, ThingDef[] rock,
        List<GrainClass> grains, RichSoilSettings p)
    {
        float[] Layer(Environment.EnvironmentLayerDef def) => environment.TryGetGrid(def, out Environment.EnvironmentGrid g) ? g.ToArray() : null;
        float[] depth = Layer(Environment.EnvironmentLayerDefOf.LL_SoilDepth), wetness = Layer(Environment.EnvironmentLayerDefOf.LL_Wetness);
        float[] grain = Layer(DefDatabase<Environment.EnvironmentLayerDef>.GetNamed("LL_GrainSize"));
        if (depth == null || wetness == null)
            return;
        var fines = new Dictionary<ThingDef, float>();
        float sandIndex = grains.Find(g => g.name == "sand").index, finesIndex = grains.Find(g => g.name == "fines").index;
        var surface = Environment.EnvironmentLayerDefOf.LL_SurfaceWater.GetModExtension<Layers.SurfaceWaterExtension>() ?? new Layers.SurfaceWaterExtension();
        float rain = map.TileInfo?.rainfall ?? 0f, temperature = WorldAltitude.TemperatureAt(map.Tile, map.TileInfo);
        float[] rainByCell = Climate.ClimateSlide.Rainfall(map), warmer = Climate.ClimateSlide.Temperature(map);   // mixed-biome maps only
        MapGenFloatGrid elevation = MapGenerator.Elevation;
        int soils = 0, rich = 0, richRiver = 0;
        for (int i = 0; i < cover.Length; i++)
        {
            bool river = cover[i] == GroundCover.Soil;
            if (!river && (cover[i] != GroundCover.None || elevation[map.cellIndices.IndexToCell(i)] >= SoilElevation))
                continue;
            soils++;
            float ofRock = RockProperties.Of(null).siltAndClay;
            if (!river && rock?[i] != null && !fines.TryGetValue(rock[i], out ofRock))
                fines[rock[i]] = ofRock = RockProperties.Of(rock[i]).siltAndClay;
            float t = temperature + (warmer?[i] ?? 0f);
            var site = new RichSoil.Site
            {
                Fines = river ? RichSoil.FinesOf(grain?[i] ?? sandIndex, sandIndex, finesIndex) : ofRock,
                Depth = depth[i],
                Wetness = wetness[i],
                RiverSoil = river,
                Rain = rainByCell?[i] ?? rain,
                Evaporation = surface.Evaporation(t),
                Temperature = t,
            };
            if (!RichSoil.Is(site, p))
                continue;
            cover[i] = GroundCover.RichSoil;
            rich++;
            richRiver += river ? 1 : 0;
        }
        Log.Message($"[LivingLandscapes] Rich soil on {map}: {100f * rich / Mathf.Max(1, soils):0.0}% of {soils} soil cells ({richRiver} on river deposits), " +
                    $"rain {rain:0} mm, evaporation {surface.Evaporation(temperature):0} mm, {temperature:0.0} C; silt and clay by rock: " +
                    string.Join(", ", System.Linq.Enumerable.Select(fines, f => $"{f.Key.defName} {f.Value:P0}")) + ".");
    }

    /// <summary>
    /// Patch makers of wet or rich ground. Steered toward wet cells so what else they hold (moss) lies there; their water,
    /// marsh, mud and rich soil are replaced (<see cref="Patches.Patch_MapGenUtility_GetNaturalTerrainAt"/>) because the ground rules
    /// and the soil law place those.
    /// </summary>
    private static bool IsWetPatchMaker(TerrainPatchMaker maker)
    {
        foreach (TerrainThreshold threshold in maker.thresholds)
        {
            TerrainDef t = threshold.terrain;
            if (t != null && (GroundCovers.IsWetGround(t) || t.fertility > 1f))
                return true;
        }
        return false;
    }

    /// <summary>A precomputed per-cell value served as noise.</summary>
    private class GridNoise : ModuleBase
    {
        private readonly float[] values;
        private readonly int sizeX, sizeZ;

        public GridNoise(float[] values, int sizeX, int sizeZ) : base(0)
        {
            this.values = values;
            this.sizeX = sizeX;
            this.sizeZ = sizeZ;
        }

        public override double GetValue(double x, double y, double z) =>
            values[Mathf.Clamp((int)z, 0, sizeZ - 1) * sizeX + Mathf.Clamp((int)x, 0, sizeX - 1)];
    }
}
