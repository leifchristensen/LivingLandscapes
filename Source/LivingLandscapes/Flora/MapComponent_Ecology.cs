using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using LivingLandscapes.Environment;
using LivingLandscapes.Layers;
using RimWorld;
using UnityEngine;
using Verse;

namespace LivingLandscapes.Flora;

/// <summary>
/// The live state the plant ecology reads (Docs/FLORA-REVIEW.md, approach A). Nothing here is saved: it is rebuilt from
/// the saved environment layers and the plants standing on the map the first time the spawner asks, then kept current
/// as plants spawn and die.
/// - Site fitness per species: a grid computed once from the ground (wetness, soil, slope, sun, fertility).
/// - Cluster density per species: a Gaussian footprint added for every plant of a clustering species and removed when
///   it dies, so "how crowded is this cell with its own kind" is one array read.
/// - Shade: the same, summed in log space for canopy plants, so removing a tree lifts its shade exactly.
/// - Thicket stems: each plant's thicket weight on its own cell, for the path cost of dense shrubs (P18).
/// - Tree size: a tree's shade and crowding scale with its growth in quarters, re-stamped as it grows (P12, P14).
/// A map without the environment layers (or with the ecology switched off) is untouched: <see cref="Ready"/> is false and
/// vanilla's spawner runs as it always did.
/// </summary>
public class MapComponent_Ecology : MapComponent
{
    private class Kernel
    {
        public int Reach;
        public float[] Values;
    }

    private HabitatSampler sampler;
    private float[] shadeLog;

    /// <summary>Canopy optical depth seen against the whole sky: crowns blurred over the sky view (diffuse light, P12).</summary>
    private float[] skyLog;

    /// <summary>Ground light per cell (<see cref="LightAt"/>), kept for vanilla's glow (read on every glow query; null until built).</summary>
    private float[] transmittance;
    private float[] stems;
    private MapComponent_StandAge standAge;

    /// <summary>Downhill direction per cell (LL_Aspect, radians counter-clockwise from east), for seeds carried by water; null without the layer.</summary>
    private float[] aspect, slope;

    private readonly Dictionary<(int sigma, int octant), Kernel> downstreamKernels = new Dictionary<(int, int), Kernel>();
    private readonly Dictionary<ThingDef, float[]> site = new Dictionary<ThingDef, float[]>();
    private readonly Dictionary<ThingDef, float[]> carrying = new Dictionary<ThingDef, float[]>();
    private readonly Dictionary<ThingDef, float[]> thermal = new Dictionary<ThingDef, float[]>();
    private readonly Dictionary<ThingDef, float[]> thermalShare = new Dictionary<ThingDef, float[]>();
    private float[] survival;
    private readonly Dictionary<ThingDef, float[]> warmth = new Dictionary<ThingDef, float[]>();
    private float[] bestWarmth;
    private float[] meanOffset;
    private readonly Dictionary<ThingDef, float[]> density = new Dictionary<ThingDef, float[]>();
    private readonly Dictionary<ThingDef, float[]> density2 = new Dictionary<ThingDef, float[]>();
    private readonly float[][] crowding = new float[3][];
    private readonly Dictionary<int, Kernel> clusterKernels = new Dictionary<int, Kernel>();
    private readonly Dictionary<(ThingDef, int), Kernel> shadeKernels = new Dictionary<(ThingDef, int), Kernel>();
    private readonly Dictionary<(ThingDef, int), Kernel> skyKernels = new Dictionary<(ThingDef, int), Kernel>();

    /// <summary>The size step (quarters of growth, 1-4) each tree was stamped with, so its removal takes off what was added.</summary>
    private readonly Dictionary<int, int> treeSteps = new Dictionary<int, int>();
    private bool built;
    private int sizeX, sizeZ;
    private float latitude;

    /// <summary>Per biome: the map's best ground for that biome's species and the mean share over it (see <see cref="ReferenceFor"/>).</summary>
    private readonly Dictionary<BiomeDef, (float capacity, float meanShare)> references = new Dictionary<BiomeDef, (float, float)>();

    /// <summary>Cells sampled for the references, chosen once per map by tile so every biome is scored on the same ground.</summary>
    private int[] referenceCells;

    public MapComponent_Ecology(Map map) : base(map)
    {
    }

    // Player strength setting, with launch arguments for test runs: -ll-ecology=off, -ll-ecology-strength=0.5.
    private static bool argsRead;
    private static float? argStrength;

    /// <summary>How strongly the ecology applies, 0 (vanilla) to 1 (full).</summary>
    public static float Strength
    {
        get
        {
            if (!argsRead)
            {
                argsRead = true;
                if (GenCommandLine.TryGetCommandLineArg("ll-ecology", out string mode) && mode == "off")
                    argStrength = 0f;
                else if (GenCommandLine.TryGetCommandLineArg("ll-ecology-strength", out string text)
                         && float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float parsed))
                    argStrength = parsed;
            }
            if (argStrength.HasValue)
                return Mathf.Clamp01(argStrength.Value);
            var settings = LivingLandscapesMod.Settings;
            return settings.plantEcology ? Mathf.Clamp01(settings.habitatStrength) : 0f;
        }
    }

    private int nextAttempt;

    /// <summary>True when the ecology applies on this map right now (switched on, and the layers it reads exist).</summary>
    public bool Ready
    {
        get
        {
            if (Strength <= 0f)
                return false;
            if (!built)
                Build();
            return built;
        }
    }

    /// <summary>
    /// Builds the grids from the saved environment layers and the plants standing. While a save is loading the layers may
    /// not be restored yet, and maps made without Living Landscapes never have them: either way nothing is built and the
    /// attempt is repeated at most every 2000 ticks, so neither case costs anything or fails for good.
    /// </summary>
    private void Build()
    {
        int now = Find.TickManager?.TicksGame ?? 0;
        if (now < nextAttempt)
            return;
        nextAttempt = now + 2000;
        var environment = map.GetComponent<MapComponent_Environment>();
        if (environment == null)
            return;
        EnvironmentLayerDef[] needed = { EnvironmentLayerDefOf.LL_Moisture, EnvironmentLayerDefOf.LL_SoilDepth, EnvironmentLayerDefOf.LL_Sun };
        foreach (EnvironmentLayerDef layer in needed)
        {
            if (!environment.TryGetGrid(layer, out _))
                return;
        }
        float[] Grid(EnvironmentLayerDef layer) => environment.TryGetGrid(layer, out EnvironmentGrid grid) ? grid.ToArray() : null;
        float[] moisture = Grid(needed[0]), soilDepth = Grid(needed[1]), sun = Grid(needed[2]);

        sizeX = map.Size.x;
        sizeZ = map.Size.z;
        latitude = SunWorker.LatitudeOf(map);
        this.sun = stampSun = CanopySun.Read(map, latitude);
        stamped = true;
        sampler = new HabitatSampler(map, moisture, soilDepth, sun);
        shadeLog = new float[sizeX * sizeZ];
        skyLog = new float[sizeX * sizeZ];
        stems = new float[sizeX * sizeZ];
        aspect = Grid(EnvironmentLayerDefOf.LL_Aspect);
        slope = Grid(EnvironmentLayerDefOf.LL_Slope);

        long start = Stopwatch.GetTimestamp();
        int count = 0;
        foreach (Thing thing in map.listerThings.ThingsInGroup(ThingRequestGroup.Plant))
        {
            if (thing is Plant plant)
            {
                Stamp(plant, 1);
                count++;
            }
        }
        transmittance = new float[sizeX * sizeZ];
        for (int i = 0; i < transmittance.Length; i++)
            transmittance[i] = LightAt(i);
        built = true;
        // A loaded save builds the ecology in play, after the glow meshes were drawn without the canopy.
        if (map.mapDrawer != null && SectionsOf(map.mapDrawer) != null)
            map.mapDrawer.WholeMapChanged(MapMeshFlagDefOf.GroundGlow);
        standAge = map.GetComponent<MapComponent_StandAge>();
        standAge?.LayersReady();
        // The path grid was computed before the stems existed (a loaded save builds this on the spawner's first call).
        if (PlantEcologyDef.Current.thicketDragMax > 0f)
        {
            for (int i = 0; i < stems.Length; i++)
            {
                if (stems[i] > 0f)
                    map.pathing.RecalculatePerceivedPathCostAt(map.cellIndices.IndexToCell(i));
            }
        }
        Log.Message($"[LivingLandscapes] Plant ecology ready on {map}: {count} plants indexed in {(Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency:F0} ms, " +
                    $"strength {Strength:0.##}.");
    }

    /// <summary>For tests: runs the action once the map has finished loading from a save.</summary>
    public static System.Action<Map> AfterLoad;

    public override void FinalizeInit()
    {
        base.FinalizeInit();
        if (AfterLoad == null)
            return;
        System.Action<Map> action = AfterLoad;
        AfterLoad = null;
        LongEventHandler.ExecuteWhenFinished(() => action(map));
    }

    public void OnSpawned(Plant plant)
    {
        if (built)
            Stamp(plant, 1);
    }

    public void OnDespawning(Plant plant)
    {
        if (built)
            Stamp(plant, -1);
    }

    /// <summary>Adds (or removes) a plant's cluster footprint and shadow.</summary>
    private void Stamp(Plant plant, int sign)
    {
        ThingDef def = plant.def;
        if (def.IsDeadPlant || !plant.Position.InBounds(map))
            return;
        PlantHabitat habitat = PlantHabitat.For(def);
        IntVec3 at = plant.Position;

        float sigma = habitat.ClusterSigma(def);
        if (sigma > 0f)
        {
            if (!density.TryGetValue(def, out float[] grid))
                density[def] = grid = new float[sizeX * sizeZ];
            int index = map.cellIndices.CellToIndex(at);
            Apply(grid, at.x, at.z, habitat.Kernel.downstream && Downhill(index) ? DownstreamKernel(sigma, aspect[index]) : ClusterKernel(sigma), sign);
        }
        // A tree shades and crowds with its size (P12, P14): growth in quarters, the step it was stamped with on removal.
        int step = 4;
        if (habitat.stratum == PlantStratum.Canopy)
        {
            int id = plant.thingIDNumber;
            if (sign > 0)
                treeSteps[id] = step = SizeStep(plant);
            else if (treeSteps.TryGetValue(id, out step))
                treeSteps.Remove(id);
            else
                step = SizeStep(plant);
        }
        float size = step / 4f;
        if (habitat.clusterRadius2 > 0f && sigma > 0f)
        {
            if (!density2.TryGetValue(def, out float[] grid2))
                density2[def] = grid2 = new float[sizeX * sizeZ];
            Apply(grid2, at.x, at.z, ClusterKernel(habitat.clusterRadius2), sign);
        }
        StratumThinning thinning = PlantEcologyDef.Current.ThinningFor(habitat.stratum);
        if (thinning != null)
        {
            int layer = (int)habitat.stratum;
            crowding[layer] ??= new float[sizeX * sizeZ];
            Apply(crowding[layer], at.x, at.z, CrowdingKernel(thinning.sigma, habitat.dominance * size), sign);
        }
        if (habitat.shadeCast > 0f)
        {
            Kernel kernel = ShadeKernel(def, habitat, step);
            (int x, int z) shift = ShadowShiftCells(ShadeWorker.ShadeRadius(habitat));
            Apply(shadeLog, at.x + shift.x, at.z + shift.z, kernel, sign);
            // Skylight comes from all round: the same crown, blurred over the sky view, centred on the plant.
            Kernel sky = SkyKernel(def, kernel, step);
            Apply(skyLog, at.x, at.z, sky, sign);
            if (transmittance != null)
                RefreshLight(at.x, at.z, Mathf.Max(sky.Reach, kernel.Reach + Mathf.Max(Mathf.Abs(shift.x), Mathf.Abs(shift.z))));
        }
        // Young poles stand close and low (stem exclusion): a tree up to half grown is a thicket too.
        float thicket = habitat.thicket + (habitat.stratum == PlantStratum.Canopy && step <= 2 ? PlantEcologyDef.Current.saplingThicket : 0f);
        if (thicket > 0f)
        {
            int index = map.cellIndices.CellToIndex(at);
            // Growing season (P21): short-season shrubs stay low, so their thickets are easier to cross.
            PlantEcologyDef tuning = PlantEcologyDef.Current;
            float stature = Mathf.Lerp(tuning.shortSeasonStature, 1f, tuning.SeasonOf(map));
            float v = stems[index] + sign * thicket * stature;
            stems[index] = v < 1e-5f ? 0f : v;
            // Vanilla recalculates only the plant's own cell; the drag of every neighbour with stems changes too.
            if (built && PlantEcologyDef.Current.thicketDragMax > 0f)
            {
                foreach (IntVec3 offset in GenAdj.AdjacentCellsAndInside)
                {
                    IntVec3 c = at + offset;
                    if (c.InBounds(map))
                        map.pathing.RecalculatePerceivedPathCostAt(c);
                }
            }
        }
    }

    /// <summary>A tree's size step: its growth rounded up to quarters, 1 to 4.</summary>
    private static int SizeStep(Plant plant) => Mathf.Clamp(Mathf.CeilToInt(plant.Growth * 4f - 1e-4f), 1, 4);

    /// <summary>
    /// A tree has grown (vanilla's long tick, or its growth was set after spawning): when it reached a new size step, its
    /// shade, crowding and thicket are re-stamped at the new size. With <paramref name="thin"/>, self-thinning (P14) then
    /// decides whether it survives the step: the crowding of the trees around it, over its own weight, is c, and it dies
    /// with chance thinningMortality x (1 - exp(-strength x c)). A small tree among big ones is suppressed and dies; a big
    /// one among small ones rarely does, so stems per area fall as the stand's trees grow.
    /// </summary>
    public void OnGrown(Plant plant, bool thin)
    {
        if (!built || !plant.Spawned || !treeSteps.TryGetValue(plant.thingIDNumber, out int step) || step == SizeStep(plant))
            return;
        Stamp(plant, -1);
        Stamp(plant, 1);
        PlantHabitat habitat = PlantHabitat.For(plant.def);
        StratumThinning thinning = PlantEcologyDef.Current.ThinningFor(habitat.stratum);
        float mortality = PlantEcologyDef.Current.thinningMortality * Strength;
        if (!thin || thinning == null || mortality <= 0f)
            return;
        float own = habitat.dominance * SizeStep(plant) / 4f;
        float others = CrowdingAt(habitat.stratum, map.cellIndices.CellToIndex(plant.Position)) - own;
        if (others > 0f && Rand.Value < (float)Principles.Competition.ThinningMortality(mortality, thinning.strength, others, own))
        {
            thinned++;
            plant.Kill();
        }
    }

    /// <summary>Trees that died of self-thinning on this map since it loaded (dev log).</summary>
    public int thinned;

    /// <summary>
    /// Path cost of the thicket at a cell (P18): drag grows with the frontal area density of stems, so the cost is
    /// <see cref="PlantEcologyDef.thicketDragMax"/> x the stem density of the 3x3 around a cell that holds stems itself.
    /// A path cut through a thicket is open ground again. 0 where there is no thicket or the ecology is off.
    /// </summary>
    public int ThicketCost(IntVec3 c)
    {
        if (!built || stems == null)
            return 0;
        int index = map.cellIndices.CellToIndex(c);
        if (stems[index] <= 0f)
            return 0;
        float sum = 0f;
        int x0 = Mathf.Max(c.x - 1, 0), x1 = Mathf.Min(c.x + 1, sizeX - 1);
        int z0 = Mathf.Max(c.z - 1, 0), z1 = Mathf.Min(c.z + 1, sizeZ - 1);
        for (int z = z0; z <= z1; z++)
        {
            for (int x = x0; x <= x1; x++)
                sum += stems[z * sizeX + x];
        }
        return Mathf.RoundToInt(PlantEcologyDef.Current.thicketDragMax * sum / 9f);
    }

    /// <summary>Ground light and vanilla's glow meshes follow a shade stamp around (cx, cz).</summary>
    private void RefreshLight(int cx, int cz, int reach)
    {
        int z0 = Mathf.Max(cz - reach, 0), z1 = Mathf.Min(cz + reach, sizeZ - 1);
        int x0 = Mathf.Max(cx - reach, 0), x1 = Mathf.Min(cx + reach, sizeX - 1);
        for (int z = z0; z <= z1; z++)
        {
            for (int x = x0; x <= x1; x++)
            {
                int i = z * sizeX + x;
                transmittance[i] = LightAt(i);
                map.mapDrawer?.MapMeshDirty(new IntVec3(x, 0, z), MapMeshFlagDefOf.GroundGlow);
            }
        }
    }

    private void Apply(float[] grid, int cx, int cz, Kernel kernel, int sign)
    {
        int reach = kernel.Reach, width = 2 * reach + 1;
        int z0 = Mathf.Max(cz - reach, 0), z1 = Mathf.Min(cz + reach, sizeZ - 1);
        int x0 = Mathf.Max(cx - reach, 0), x1 = Mathf.Min(cx + reach, sizeX - 1);
        for (int z = z0; z <= z1; z++)
        {
            int row = (z - cz + reach) * width + reach - cx;
            int cell = z * sizeX;
            for (int x = x0; x <= x1; x++)
            {
                float v = grid[cell + x] + sign * kernel.Values[row + x];
                grid[cell + x] = v < 1e-5f ? 0f : v;
            }
        }
    }

    private Kernel ClusterKernel(float sigma)
    {
        int key = Mathf.RoundToInt(sigma * 4f);
        if (clusterKernels.TryGetValue(key, out Kernel kernel))
            return kernel;
        float s = key / 4f;
        kernel = Build(Mathf.CeilToInt(PlantEcologyDef.Current.clusterReach * s), d2 => (float)Principles.PrincipleMath.Gaussian(Mathf.Sqrt(d2), s));
        clusterKernels[key] = kernel;
        return kernel;
    }

    private readonly Dictionary<(int, int), Kernel> crowdingKernels = new Dictionary<(int, int), Kernel>();

    private Kernel CrowdingKernel(float sigma, float dominance)
    {
        var key = (Mathf.RoundToInt(sigma * 4f), Mathf.RoundToInt(dominance * 8f));
        if (crowdingKernels.TryGetValue(key, out Kernel kernel))
            return kernel;
        float s = key.Item1 / 4f, weight = key.Item2 / 8f;
        kernel = Build(Mathf.CeilToInt(PlantEcologyDef.Current.clusterReach * s), d2 => weight * (float)Principles.PrincipleMath.Gaussian(Mathf.Sqrt(d2), s));
        crowdingKernels[key] = kernel;
        return kernel;
    }

    /// <summary>
    /// Competition on a cell from the plants of one layer around it (dominance-weighted, Gaussian by distance); 0 where the
    /// layer does not compete.
    /// </summary>
    public float CrowdingAt(PlantStratum stratum, int index)
    {
        float[] grid = crowding[(int)stratum];
        return grid != null ? grid[index] : 0f;
    }

    /// <summary>
    /// Seeds carried by water (hydrochory) land downstream: a Gaussian stretched along the downhill direction (sigma x
    /// <see cref="DownstreamStretch"/>), narrowed across it, and centred one sigma downhill. One kernel per eighth of the
    /// compass and sigma, cached.
    /// </summary>
    private Kernel DownstreamKernel(float sigma, float downhill)
    {
        int octant = ((Mathf.RoundToInt(downhill / (Mathf.PI / 4f)) % 8) + 8) % 8;
        int key = Mathf.RoundToInt(sigma * 4f);
        if (downstreamKernels.TryGetValue((key, octant), out Kernel kernel))
            return kernel;
        float s = key / 4f, along = s * DownstreamStretch, across = s * DownstreamNarrow;
        float angle = octant * Mathf.PI / 4f, cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
        int reach = Mathf.CeilToInt(PlantEcologyDef.Current.clusterReach * along + s);
        var values = new float[(2 * reach + 1) * (2 * reach + 1)];
        for (int dz = -reach; dz <= reach; dz++)
        {
            for (int dx = -reach; dx <= reach; dx++)
            {
                float a = dx * cos + dz * sin - s, c = -dx * sin + dz * cos;
                values[(dz + reach) * (2 * reach + 1) + dx + reach] = Mathf.Exp(-(a * a) / (2f * along * along) - (c * c) / (2f * across * across));
            }
        }
        kernel = new Kernel { Reach = reach, Values = values };
        downstreamKernels[(key, octant)] = kernel;
        return kernel;
    }

    private const float DownstreamStretch = 1.5f, DownstreamNarrow = 0.7f;

    /// <summary>Slope (rise over run) below which ground has no downhill for water-carried seed: about 1 degree.</summary>
    private const float MinDownhillSlope = 0.02f;

    /// <summary>Whether a cell has a downhill for water to carry seed along (its aspect means nothing on level ground, #79).</summary>
    private bool Downhill(int index) => aspect != null && slope != null && slope[index] >= MinDownhillSlope;

    /// <summary>
    /// Where a seed of a water-carried species lands from a parent at this cell: an offset drawn from the same stretched,
    /// downstream-shifted Gaussian as <see cref="DownstreamKernel"/> (isotropic for other species), used by the seeder.
    /// </summary>
    public IntVec3 OffspringCell(PlantHabitat habitat, IntVec3 parent, float sigma)
    {
        if (!habitat.Kernel.downstream || !parent.InBounds(map) || !Downhill(map.cellIndices.CellToIndex(parent)))
            return new IntVec3(Mathf.RoundToInt(parent.x + Rand.Gaussian(0f, sigma)), 0, Mathf.RoundToInt(parent.z + Rand.Gaussian(0f, sigma)));
        float angle = aspect[map.cellIndices.CellToIndex(parent)];
        float a = sigma + Rand.Gaussian(0f, sigma * DownstreamStretch), c = Rand.Gaussian(0f, sigma * DownstreamNarrow);
        return new IntVec3(Mathf.RoundToInt(parent.x + a * Mathf.Cos(angle) - c * Mathf.Sin(angle)), 0, Mathf.RoundToInt(parent.z + a * Mathf.Sin(angle) + c * Mathf.Cos(angle)));
    }

    private Kernel ShadeKernel(ThingDef def, PlantHabitat habitat, int step)
    {
        if (shadeKernels.TryGetValue((def, step), out Kernel cached))
            return cached;
        // A sapling's crown blocks a share of light in proportion to its size.
        float radius = ShadeWorker.ShadeRadius(habitat), strength = habitat.shadeCast * PlantEcologyDef.Current.shadeCastScale * step / 4f;
        // Light reaches the ground through the gaps in the canopy: shade adds as -ln(transmittance), so it can be removed.
        Kernel kernel = Build(Mathf.CeilToInt(radius * 2f), d2 => (float)Principles.LightTransmission.CrownLogAttenuation(strength, Mathf.Sqrt(d2), radius));
        shadeKernels[(def, step)] = kernel;
        return kernel;
    }

    /// <summary>
    /// Where a crown's shadow falls from the tree (cells): a crown of height shadowShift x radius casts a shadow height / tan(sun
    /// height) long, away from the sun (issue 103). Shifts change only in <see cref="RestampShade"/>, so a plant removed takes off
    /// the shadow it added.
    /// </summary>
    private (int x, int z) ShadowShiftCells(float radius) => ShadowShiftCells(radius, stampSun);

    private static (int x, int z) ShadowShiftCells(float radius, CanopySun s)
    {
        double length = Principles.SolarGeometry.ShadowLength(PlantEcologyDef.Current.shadowShift * radius, s.ElevationDegrees);
        return (Mathf.RoundToInt((float)(-s.GroundEast * length)), Mathf.RoundToInt((float)(-s.GroundNorth * length)));
    }

    /// <summary>The sun now (light scalars), and the sun the shadows were last stamped for (their positions).</summary>
    private CanopySun sun, stampSun;
    private bool stamped, sunWasUp = true;
    private int nextSunUpdate;
    private const int SunUpdateTicks = 500;

    /// <summary>
    /// The sun moves, so the direct share of daylight, the beam's path through the crowns and the shadow's position change
    /// (issue 103). The first two are scalars applied on reading light; the shadow is re-stamped when a typical crown's shadow has moved a whole cell.
    /// </summary>
    public override void MapComponentTick()
    {
        base.MapComponentTick();
        if (!built)
            return;
        int now = Find.TickManager.TicksGame;
        if (now < nextSunUpdate)
            return;
        nextSunUpdate = now + SunUpdateTicks;
        sun = CanopySun.Read(map, latitude);
        // Night: the beam carries nothing, so shadows are not restamped; the light is refreshed once when the sun sets.
        if (!sun.SunUp)
        {
            if (sunWasUp)
                RefreshAllLight();
            sunWasUp = false;
            return;
        }
        sunWasUp = true;
        // How far a typical crown's shadow tip has moved since the stamps were made.
        (int x, int z) before = ShadowShiftCells(ShadeRadiusRules.CanopyDefault, stampSun), after = ShadowShiftCells(ShadeRadiusRules.CanopyDefault, sun);
        bool moved = !stamped || Mathf.Abs(after.x - before.x) + Mathf.Abs(after.z - before.z) > 0;
        if (moved)
        {
            stamped = true;
            stampSun = sun;
            RestampShade();
        }
        else
            RefreshAllLight();
    }

    /// <summary>Rebuilds the direct-beam optical depth for the sun now (every crown's shadow at its new place).</summary>
    private void RestampShade()
    {
        System.Array.Clear(shadeLog, 0, shadeLog.Length);
        foreach (Thing thing in map.listerThings.ThingsInGroup(ThingRequestGroup.Plant))
        {
            if (thing is not Plant plant || plant.def.IsDeadPlant || !plant.Position.InBounds(map))
                continue;
            PlantHabitat habitat = PlantHabitat.For(plant.def);
            if (habitat.shadeCast <= 0f)
                continue;
            int step = habitat.stratum == PlantStratum.Canopy && treeSteps.TryGetValue(plant.thingIDNumber, out int stamped) ? stamped : 4;
            (int x, int z) shift = ShadowShiftCells(ShadeWorker.ShadeRadius(habitat));
            Apply(shadeLog, plant.Position.x + shift.x, plant.Position.z + shift.z, ShadeKernel(plant.def, habitat, step), 1);
        }
        RefreshAllLight();
    }

    /// <summary>Recomputes ground light everywhere; redraws the glow where it moved by more than a visible step.</summary>
    private void RefreshAllLight()
    {
        float biggest = 0f;
        for (int i = 0; i < transmittance.Length; i++)
        {
            float value = LightAt(i);
            if (Mathf.Abs(value - transmittance[i]) > biggest)
                biggest = Mathf.Abs(value - transmittance[i]);
            transmittance[i] = value;
        }
        if (biggest > 0.03f && map.mapDrawer != null && SectionsOf(map.mapDrawer) != null)
            map.mapDrawer.WholeMapChanged(MapMeshFlagDefOf.GroundGlow);
    }

    /// <summary>
    /// A crown's optical depth as the sky sees it: its shade kernel convolved with a Gaussian of radius skyViewRadius
    /// (the convolution keeps the crown's total depth, spread wider and flatter).
    /// </summary>
    private Kernel SkyKernel(ThingDef def, Kernel crown, int step)
    {
        if (skyKernels.TryGetValue((def, step), out Kernel cached))
            return cached;
        float r = PlantEcologyDef.Current.skyViewRadius;
        int blur = Mathf.CeilToInt(r * 2f), reach = crown.Reach + blur, width = 2 * reach + 1, crownWidth = 2 * crown.Reach + 1;
        var weights = new float[2 * blur + 1];
        float sum = 0f;
        for (int d = -blur; d <= blur; d++)
            sum += weights[d + blur] = Principles.PrincipleMath.GaussianFloat(d, r);
        for (int d = 0; d < weights.Length; d++)
            weights[d] /= sum;
        // Separable: blur the rows, then the columns.
        var rows = new float[crownWidth * width];
        for (int z = 0; z < crownWidth; z++)
            for (int x = 0; x < crownWidth; x++)
                for (int d = -blur; d <= blur; d++)
                    rows[z * width + x + blur + d] += crown.Values[z * crownWidth + x] * weights[d + blur];
        var values = new float[width * width];
        for (int z = 0; z < crownWidth; z++)
            for (int x = 0; x < width; x++)
                for (int d = -blur; d <= blur; d++)
                    values[(z + blur + d) * width + x] += rows[z * width + x] * weights[d + blur];
        var kernel = new Kernel { Reach = reach, Values = values };
        skyKernels[(def, step)] = kernel;
        return kernel;
    }

    private static Kernel Build(int reach, System.Func<float, float> value)
    {
        int width = 2 * reach + 1;
        var values = new float[width * width];
        for (int dz = -reach; dz <= reach; dz++)
        {
            for (int dx = -reach; dx <= reach; dx++)
                values[(dz + reach) * width + dx + reach] = value(dx * dx + dz * dz);
        }
        return new Kernel { Reach = reach, Values = values };
    }

    /// <summary>
    /// A species' warmth on each cell (P23, #90): g, the yearly mean of vanilla's temperature growth factor (the species'
    /// cardinal temperatures, PlantTemperature.xml) over the tile's twelfth mean temperatures plus the cell's mean local
    /// offset: 1 inside its optimal window, falling on the ramps towards its minimum and maximum growth temperatures, 0
    /// outside them. A species grows less often the further a cell is from its ideal and far less often where it cannot
    /// grow at all (owner 2026-11-02): it weighs which species a cell gets, as g over the best g of the cell's biome's
    /// species there (competition is relative), at least <see cref="ThermalFloor"/>, times the species' viability there
    /// (<see cref="Viability"/>): competition picks the hardiest, but no species stands where it cannot grow (#125).
    /// </summary>
    private float[] ThermalGrid(ThingDef def)
    {
        BuildThermal(def);
        return thermal[def];
    }

    /// <summary>
    /// The same warmth relative to the map's mean, g(cell) / g(map), capped at <see cref="ThermalGain"/>: how much a
    /// cell carries (cover). Vanilla's plant density for the biome already reflects the tile's climate, so local warmth
    /// only moves cover between warm and cold ground; 1 on a flat map, and 1 for a species that cannot grow at the
    /// map's mean. Times the species' viability on the cell (<see cref="Viability"/>), so a tile too cold or too hot for
    /// the biome's species carries less (#125).
    /// </summary>
    private float[] ThermalShareGrid(ThingDef def)
    {
        BuildThermal(def);
        return thermalShare[def];
    }

    private void BuildThermal(ThingDef def)
    {
        if (thermal.ContainsKey(def))
            return;
        bestWarmth ??= BestWarmth();
        float[] g = Warmth(def);
        var absolute = new float[g.Length];
        var share = new float[g.Length];
        float atMean = WarmthAt(def, 0f);
        for (int i = 0; i < g.Length; i++)
        {
            float best = Mathf.Max(bestWarmth[i], g[i]);
            float viability = Viability(def, g[i], meanOffset == null ? 0f : meanOffset[i]);
            absolute[i] = viability * (best < 0.001f ? 1f : Mathf.Max(ThermalFloor, g[i] / best));
            share[i] = viability * (atMean < 0.001f ? 1f : Mathf.Min(ThermalGain, g[i] / atMean));
        }
        thermal[def] = absolute;
        thermalShare[def] = share;
    }

    /// <summary>
    /// Survival on each cell (#125): the best viability among the wild plants of the biome there (<see cref="Viability"/>).
    /// 1 where any species lives well, falling where even the hardiest struggles, 0 where none can live.
    /// </summary>
    private float[] Survival()
    {
        if (survival != null)
            return survival;
        var result = new float[sizeX * sizeZ];
        for (int i = 0; i < result.Length; i++)
        {
            List<BiomePlantRecord> plants = map.BiomeAt(map.cellIndices.IndexToCell(i)).wildPlants;
            float offset = meanOffset == null ? 0f : meanOffset[i];
            result[i] = plants.Count == 0 ? 1f : plants.Max(r => Viability(r.plant, Warmth(r.plant)[i], offset));
        }
        return survival = result;
    }

    /// <summary>
    /// Whether a species can live on a cell at all (P23, #125), 0..1. Absolute, unlike the competition term: the same for
    /// every biome. Two limits, each with a linear ramp:
    /// - survival: the cell's coldest and hottest monthly means against the species' cold and hot limits
    ///   (<see cref="PlantEcologyDef.ColdLimit"/>, <see cref="PlantEcologyDef.HotLimit"/>). Extremes, not the mean, set
    ///   where a species ranges (Woodward 1987): a tropical tree dies in a cool month that only pauses an oak.
    /// - a growing season: a plant persists only where a year's growth makes up for a year's losses, so 0 where it never
    ///   grows, rising to 1 at a yearly growth g of <see cref="PlantEcologyDef.viableWarmth"/>.
    /// </summary>
    private float Viability(ThingDef def, float g, float offset)
    {
        PlantEcologyDef tuning = PlantEcologyDef.Current;
        if (monthRange == null)
        {
            var months = Enumerable.Range(0, 12)
                .Select(t => map.Tile.Valid ? GenTemperature.AverageTemperatureAtTileForTwelfth(map.Tile, (Twelfth)t) : 15f).ToList();
            monthRange = new FloatRange(months.Min(), months.Max());
        }
        float ramp = Mathf.Max(tuning.survivalRamp, 0.01f);
        float cold = Mathf.Clamp01((monthRange.Value.min + offset - tuning.ColdLimit(def)) / ramp);
        float hot = Mathf.Clamp01((tuning.HotLimit(def) - monthRange.Value.max - offset) / ramp);
        return cold * hot * Mathf.Clamp01(g / Mathf.Max(tuning.viableWarmth, 0.001f));
    }

    /// <summary>The tile's coldest and hottest monthly mean temperatures (C).</summary>
    private FloatRange? monthRange;

    /// <summary>
    /// The best g on each cell among the wild plants of the biome there (<see cref="Map.BiomeAt"/>: on a mixed-biome map
    /// each part competes within its own species list).
    /// </summary>
    private float[] BestWarmth()
    {
        var byBiome = new Dictionary<BiomeDef, float[]>();
        foreach (BiomeDef biome in map.Biomes.Append(map.Biome).Distinct())
        {
            var best = new float[sizeX * sizeZ];
            foreach (var record in biome.wildPlants)
            {
                float[] other = Warmth(record.plant);
                for (int i = 0; i < best.Length; i++)
                    best[i] = Mathf.Max(best[i], other[i]);
            }
            byBiome[biome] = best;
        }
        LogWarmth();
        if (byBiome.Count == 1)
            return byBiome[map.Biome];
        var result = new float[sizeX * sizeZ];
        for (int i = 0; i < result.Length; i++)
            result[i] = byBiome.TryGetValue(map.BiomeAt(map.cellIndices.IndexToCell(i)), out float[] best) ? best[i] : 0f;
        return result;
    }

    /// <summary>One line per map: the tile's monthly temperature range and each wild species' g and viability at the mean.</summary>
    private void LogWarmth()
    {
        var species = map.Biomes.Append(map.Biome).Distinct().SelectMany(b => b.wildPlants).Select(r => r.plant).Distinct()
            .Select(def => (def, g: WarmthAt(def, 0f), v: Viability(def, WarmthAt(def, 0f), 0f))).OrderBy(x => x.v).ThenBy(x => x.g)
            .Select(x => $"{x.def.defName} {x.g:F2}{(x.v < 1f ? $" (viability {x.v:F2})" : "")}").ToList();
        Log.Message($"[LivingLandscapes] Warmth on {map} (P23, #125): monthly mean {monthRange?.min:F1} to {monthRange?.max:F1} C " +
                    $"(at the map's mean height); yearly growth g by species: {string.Join(", ", species)}.");
    }

    /// <summary>g of a species on each cell (see <see cref="ThermalGrid"/>), cached.</summary>
    private float[] Warmth(ThingDef def)
    {
        if (warmth.TryGetValue(def, out float[] grid))
            return grid;
        var climate = map.GetComponent<Climate.MapComponent_LocalClimate>();
        int area = sizeX * sizeZ;
        if (meanOffset == null && climate != null)
        {
            meanOffset = new float[area];
            for (int i = 0; i < area; i++)
                meanOffset[i] = climate.MeanOffsetAt(i);
        }
        var twelfths = new float[12];
        for (int t = 0; t < 12; t++)
            twelfths[t] = map.Tile.Valid ? GenTemperature.AverageTemperatureAtTileForTwelfth(map.Tile, (Twelfth)t) : 15f;
        float Growing(float offset)
        {
            float sum = 0f;
            foreach (float temperature in twelfths)
                sum += PlantUtility.GrowthRateFactorFor_Temperature(def, temperature + offset);
            return sum / 12f;
        }
        // g by offset in steps of a quarter kelvin: a few hundred evaluations per species instead of one per cell.
        var table = new float[(int)((ThermalSpan.max - ThermalSpan.min) * 4f) + 1];
        for (int k = 0; k < table.Length; k++)
            table[k] = Growing(ThermalSpan.min + k / 4f);
        grid = new float[area];
        for (int i = 0; i < area; i++)
        {
            float offset = meanOffset == null ? 0f : meanOffset[i];
            grid[i] = table[Mathf.Clamp(Mathf.RoundToInt((offset - ThermalSpan.min) * 4f), 0, table.Length - 1)];
        }
        warmth[def] = grid;
        return grid;
    }

    /// <summary>g of a species at one mean local offset (K): the yearly mean of its temperature growth factor.</summary>
    private float WarmthAt(ThingDef def, float offset)
    {
        float sum = 0f;
        for (int t = 0; t < 12; t++)
        {
            float temperature = map.Tile.Valid ? GenTemperature.AverageTemperatureAtTileForTwelfth(map.Tile, (Twelfth)t) : 15f;
            sum += PlantUtility.GrowthRateFactorFor_Temperature(def, temperature + offset);
        }
        return sum / 12f;
    }

    /// <summary>Range of mean local offsets (K) the thermal table covers.</summary>
    private static readonly FloatRange ThermalSpan = new FloatRange(-30f, 15f);

    /// <summary>Most a warmer cell can raise a species' cover over the map's mean (its g rises, but sun and space still limit it).</summary>
    private const float ThermalGain = 1.5f;

    /// <summary>Least competition weight of a species against the hardiest one on a cell (its viability still applies).</summary>
    private const float ThermalFloor = 0.05f;

    private float[] SiteGrid(ThingDef def, PlantHabitat habitat)
    {
        if (site.TryGetValue(def, out float[] grid))
            return grid;
        grid = new float[sizeX * sizeZ];
        for (int i = 0; i < grid.Length; i++)
            grid[i] = sampler.Site(habitat, i);
        site[def] = grid;
        return grid;
    }

    /// <summary>
    /// Carrying capacity (P15) of a species on a cell: like <see cref="Fitness"/>, but with the fundamental water response
    /// (wetter ground never carries less). In drylands the desert species' realised niche peaks on dry ground, which made
    /// dry ground look best; what a site can carry rises with water, and the Gaussian niche still decides who wins it.
    /// </summary>
    private float CarryingFitness(ThingDef def, int index, bool openSky = false)
    {
        PlantHabitat habitat = PlantHabitat.For(def);
        if (!carrying.TryGetValue(def, out float[] grid))
        {
            grid = new float[sizeX * sizeZ];
            for (int i = 0; i < grid.Length; i++)
                grid[i] = sampler.Site(habitat, i, fundamental: true);
            carrying[def] = grid;
        }
        return grid[index] * habitat.light.Response(openSky ? 1f : LightAt(index)) * ThermalShareGrid(def)[index];
    }

    /// <summary>Shade 0..1 on a cell from the plants standing now: the share of a clear noon's light they block.</summary>
    public float ShadeAt(int index) => 1f - LightAt(index);

    /// <summary>
    /// Light reaching the ground on a cell under a clear noon sky, 1 in the open (P12, two streams): the direct sun
    /// through the crowns on its path, d x exp(-shadeLog), plus diffuse skylight through the canopy seen all round,
    /// (1 - d) x exp(-skyLog), d = directShare. Vanilla's ground glow is the sky's glow times this
    /// (<see cref="Patches.Patch_GlowGrid_GroundGlowAt"/>), so the light curves read the light that pawns, crops and the
    /// Lit % readout see at noon.
    /// </summary>
    public float LightAt(int index)
    {
        PlantEcologyDef tuning = PlantEcologyDef.Current;
        // The beam's share and its path through the crowns follow the sun (issue 103); at a clear noon both are the authored values.
        float d = (float)Principles.LightTransmission.DirectShareNow(tuning.directShare, sun.SinElevation, sun.CloudCover);
        float path = (float)Principles.LightTransmission.PathLengthRatio(sun.SinElevationNoon, sun.SinElevation);
        return (float)Principles.LightTransmission.GroundLight(d, Depth(shadeLog[index] * path, tuning), Depth(skyLog[index], tuning));
    }

    /// <summary>A stacked optical depth under the leaf area ceiling (<see cref="PlantEcologyDef.canopyDepthMax"/>).</summary>
    private static float Depth(float stacked, PlantEcologyDef tuning)
    {
        float max = tuning.canopyDepthMax;
        return max <= 0f ? stacked : max * (1f - Mathf.Exp(-stacked / max));
    }

    /// <summary>The direct stream alone (dev metrics): the sun through the crowns on its path.</summary>
    public float DirectLightAt(int index) => (float)Principles.LightTransmission.Transmittance(Depth(shadeLog[index] * (float)Principles.LightTransmission.PathLengthRatio(sun.SinElevationNoon, sun.SinElevation), PlantEcologyDef.Current));

    /// <summary>Canopy transmittance for vanilla's glow: 1 where the ecology is off or not built yet.</summary>
    public static float TransmittanceAt(Map map, IntVec3 c)
    {
        if (map != cachedMap)
        {
            cachedMap = map;
            cachedEcology = map.GetComponent<MapComponent_Ecology>();
        }
        float[] t = cachedEcology?.transmittance;
        return t == null || !c.InBounds(map) ? 1f : t[map.cellIndices.CellToIndex(c)];
    }

    private static readonly HarmonyLib.AccessTools.FieldRef<MapDrawer, Section[,]> SectionsOf = HarmonyLib.AccessTools.FieldRefAccess<MapDrawer, Section[,]>("sections");

    private static Map cachedMap;
    private static MapComponent_Ecology cachedEcology;

    /// <summary>Fitness 0..1 of a species on a cell: the ground's fitness (water, root room) times its light curve at the light reaching the ground now, times its warmth there (<see cref="ThermalGrid"/>).</summary>
    public float Fitness(ThingDef def, int index)
    {
        PlantHabitat habitat = PlantHabitat.For(def);
        return SiteGrid(def, habitat)[index] * habitat.light.Response(LightAt(index)) * ThermalGrid(def)[index];
    }

    /// <summary>Fitness 0..1 of a species on a cell with the light at its best: the ground and warmth alone (dev metrics: tells a cell no species suits from one only shade rules out).</summary>
    public float GroundFitness(ThingDef def, int index) => SiteGrid(def, PlantHabitat.For(def))[index] * ThermalGrid(def)[index];

    /// <summary>
    /// Succession (P22, P17): how a stand's age since its last fire or windthrow weighs a species' establishment on a
    /// cell. Canopy species establish with the stand's maturity m = 1 - exp(-age / tau), tau the canopy closure time,
    /// shorter for fast-growing pioneers (pace); other species are boosted while the stand is young, the more the faster
    /// they grow: 1 + pioneerBoost x (1 - m) x pace. 1 on old ground and where the map has no stand age.
    /// </summary>
    public float Succession(ThingDef def, int index)
    {
        if (standAge == null)
            return 1f;
        float age = standAge.Age(index);
        if (age >= 1e6f)
            return 1f;
        PlantHabitat habitat = PlantHabitat.For(def);
        PlantEcologyDef tuning = PlantEcologyDef.Current;
        float factor;
        if (habitat.stratum == PlantStratum.Canopy)
            factor = Maturity(age, tuning.canopyClosureYears * Mathf.Lerp(1.4f, 0.6f, habitat.pace));
        else
            factor = 1f + tuning.pioneerBoost * (1f - Maturity(age, tuning.canopyClosureYears)) * habitat.pace;
        return Mathf.Lerp(1f, factor, Strength);
    }

    /// <summary>Stand maturity 0..1 at an age (years) for a canopy closure time tau: 1 - exp(-age / tau).</summary>
    public static float Maturity(float age, float tau) => (float)Principles.Succession.Maturity(age, Mathf.Max(tau, 0.1f));

    /// <summary>Stand age in succession years on a cell (very old where the map has none).</summary>
    public float StandAge(int index) => standAge?.Age(index) ?? float.MaxValue;

    /// <summary>
    /// How likely a species is to establish on a cell: its fitness there times the stand's succession factor. Spawning
    /// and seeding read this; growth (<see cref="Vitality"/>) reads fitness alone.
    /// </summary>
    public float Establishment(ThingDef def, int index) => Fitness(def, index) * Succession(def, index);

    /// <summary>
    /// Dev check: rebuilds the shade and cluster grids from the plants standing now and compares them with the live ones
    /// kept by spawns and deaths. Returns the largest difference found (0 when the bookkeeping is exact up to rounding).
    /// </summary>
    public float VerifyAgainstRebuild(out string detail)
    {
        var fresh = new MapComponent_Ecology(map);
        fresh.Build();
        if (!fresh.built)
        {
            detail = "rebuild not possible";
            return -1f;
        }
        float worst = 0f;
        string where = "none";
        void Compare(string name, float[] live, float[] rebuilt)
        {
            if (live == null && rebuilt == null)
                return;
            for (int i = 0; i < (live ?? rebuilt).Length; i++)
            {
                float d = Mathf.Abs((live?[i] ?? 0f) - (rebuilt?[i] ?? 0f));
                if (d > worst)
                {
                    worst = d;
                    where = $"{name} at cell {i}";
                }
            }
        }
        Compare("shade", shadeLog, fresh.shadeLog);
        Compare("sky", skyLog, fresh.skyLog);
        for (int layer = 0; layer < 3; layer++)
            Compare("crowding " + (PlantStratum)layer, crowding[layer], fresh.crowding[layer]);
        foreach (KeyValuePair<ThingDef, float[]> pair in density)
            Compare(pair.Key.defName, pair.Value, fresh.density.TryGetValue(pair.Key, out float[] other) ? other : null);
        foreach (KeyValuePair<ThingDef, float[]> pair in density2)
            Compare(pair.Key.defName + " (second scale)", pair.Value, fresh.density2.TryGetValue(pair.Key, out float[] other2) ? other2 : null);
        // Trees whose growth changed past a size step without a re-stamp (growth set by something other than a long tick).
        int stale = 0;
        string example = "";
        foreach (Thing thing in map.listerThings.ThingsInGroup(ThingRequestGroup.Plant))
        {
            if (thing is Plant plant && treeSteps.TryGetValue(plant.thingIDNumber, out int step) && step != SizeStep(plant))
            {
                if (stale++ == 0)
                    example = $"; e.g. {plant.def.defName} at {plant.Position} stamped {step}/4, growth {plant.Growth:F2}";
            }
        }
        detail = where + (stale > 0 ? $"; {stale} trees with a stale size{example}" : "");
        return worst;
    }

    private float shareScale = 1f;
    private int shareScaleTotal = -1000;

    /// <summary>
    /// How much more than its target share an ordinary species holds because other species cannot be placed (fertility
    /// limits trees, water plants need water): the target shares of species with under a quarter of their share are
    /// unfilled, so everyone else's shares run high by 1 / (1 - the unfilled targets). Recomputed every 200 plants.
    /// </summary>
    public float ShareScale(WildPlantSpawner spawner)
    {
        int total = map.listerThings.ThingsInGroup(ThingRequestGroup.NonStumpPlant).Count;
        if (total < 300)
            return 1f;
        if (Mathf.Abs(total - shareScaleTotal) < 200)
            return shareScale;
        shareScaleTotal = total;
        float stuckShare = 0f, stuckTarget = 0f;
        foreach (ThingDef plant in WildSpecies())
        {
            float target = spawner.GetCommonalityPctOfPlant(plant);
            float share = map.listerThings.ThingsOfDef(plant).Count / (float)total;
            if (share < 0.25f * target)
            {
                stuckShare += share;
                stuckTarget += target;
            }
        }
        shareScale = (1f - stuckShare) / Mathf.Max(1f - stuckTarget, 0.1f);
        return shareScale;
    }

    /// <summary>Crowding at the second, larger cluster scale.</summary>
    public float ClusterDensity2(ThingDef def, int index) => density2.TryGetValue(def, out float[] grid) ? grid[index] : 0f;

    /// <summary>Crowding of a cell by its own species: the sum of Gaussian weights of the plants around it.</summary>
    public float ClusterDensity(ThingDef def, int index) => density.TryGetValue(def, out float[] grid) ? grid[index] : 0f;

    /// <summary>
    /// How strongly the species' own plants draw a newcomer to this cell (P13), as a factor on its weight: the vector's
    /// nucleation rate away from its kind, rising inside a clump to the capped cluster ratio times the vector's clump
    /// strength, and at the second, larger scale for species that set one. 1 for species that do not cluster.
    /// </summary>
    public float ClusterPull(ThingDef def, int index)
    {
        PlantHabitat habitat = PlantHabitat.For(def);
        if (habitat.ClusterSigma(def) <= 0f)
            return 1f;
        PlantEcologyDef tuning = PlantEcologyDef.Current;
        float strength = Strength;
        float crowding = ClusterDensity(def, index) * tuning.clusterGainPerNeighbour;
        float inside = Mathf.Lerp(1f, Mathf.Min(habitat.ClusterRatio(def), tuning.clusterMaxRatio) * habitat.Kernel.clumpScale, strength);
        float outside = Mathf.Lerp(1f, tuning.clusterNucleation * habitat.NucleationScale, strength);
        float pull = outside + (inside - outside) * (1f - Mathf.Exp(-crowding));
        // The larger scale: forests and clearings.
        if (habitat.clusterRadius2 > 0f && habitat.clusterStrength2 > 1f)
        {
            float wide = ClusterDensity2(def, index) * tuning.clusterGain2PerNeighbour;
            float inside2 = Mathf.Lerp(1f, habitat.clusterStrength2, strength);
            float outside2 = Mathf.Lerp(1f, tuning.clusterNucleation2, strength);
            pull *= outside2 + (inside2 - outside2) * (1f - Mathf.Exp(-wide));
        }
        return pull;
    }

    /// <summary>
    /// Carrying capacity (P15): the share of cells around <paramref name="cell"/> that should hold a plant. The biome's
    /// vanilla density (x fertility, x the biome's density scale) sets the level, and the habitat shapes it: capacity is
    /// the commonality-weighted fitness of the biome's species here (each weighted by how strongly its own clumps draw
    /// recruits). Against the map's best ground (the 80th percentile) it gives a share from
    /// <see cref="PlantEcologyDef.capacityFloor"/> to 1, raised to <see cref="PlantEcologyDef.densityContrast"/>: good
    /// ground closes up, poor and shaded ground opens into meadows and clearings, and deserts stay sparse because their
    /// vanilla density is low. Times the survival on the cell (<see cref="Survival"/>, #125).
    /// </summary>
    public float TargetOccupancy(IntVec3 cell)
    {
        int index = map.cellIndices.CellToIndex(cell);
        PlantEcologyDef tuning = PlantEcologyDef.Current;
        BiomeDef biome = map.BiomeAt(cell);
        var reference = ReferenceFor(biome);
        float fertility = PlantableFertility(cell);
        float level = biome.plantDensity * map.wildPlantSpawner.CurrentPlantDensityFactor * fertility * tuning.DensityScaleFor(biome);
        // Divided by the map's mean share, so the map keeps its vanilla total by default and only redistributes it;
        // densityScales is the deliberate boost. The reference cancels stress shared by all species, so survival
        // applies after it: a map whose species all struggle carries less, one where none can live nothing (#125).
        return Mathf.Clamp01(level * Share(Capacity(index, biome), reference.capacity) / reference.meanShare * Survival()[index]);
    }

    /// <summary>
    /// Chance (0..1) that a spawn attempt goes ahead: at map generation the target occupancy, so one pass over the map fills
    /// each place to it; in play, where attempts repeat and the local saturation caps each place at the target, only
    /// <see cref="PlantEcologyDef.runtimeAcceptance"/> of it (counting it twice would hold regrowth under the target).
    /// </summary>
    public float Acceptance(IntVec3 cell, bool generation) =>
        Mathf.Lerp(1f, TargetOccupancy(cell), Strength * (generation ? 1f : PlantEcologyDef.Current.runtimeAcceptance));

    /// <summary>
    /// Replaces vanilla's local saturation (its biome density within 20 cells): saturated when the share of fertile cells
    /// within <see cref="PlantEcologyDef.occupancyRadius"/> that hold a plant reaches the target occupancy.
    /// </summary>
    private bool? waterPlants;

    /// <summary>
    /// The fertility the carrying capacity counts on a cell. As vanilla does when a wild plant ignores fertility (reeds,
    /// bulrush, lily pads), shallow water counts as 1: its own fertility is 0, so without this water plants never spawn.
    /// Rock and deep water stay at 0.
    /// </summary>
    public float PlantableFertility(IntVec3 c)
    {
        float fertility = map.fertilityGrid.FertilityAt(c);
        if (fertility > 0f)
            return fertility;
        waterPlants ??= map.Biomes.Any(b => b.wildPlants.Any(r => r.plant?.plant?.completelyIgnoreFertility ?? false));
        if (!waterPlants.Value)
            return 0f;
        TerrainDef terrain = c.GetTerrain(map);
        return terrain != null && terrain.IsWater && terrain.passability != Traversability.Impassable ? 1f : 0f;
    }

    public bool Saturated(IntVec3 cell)
    {
        int count = GenRadial.NumCellsInRadius(PlantEcologyDef.Current.occupancyRadius), cells = 0, plants = 0;
        for (int i = 0; i < count; i++)
        {
            IntVec3 c = cell + GenRadial.RadialPattern[i];
            if (!c.InBounds(map) || PlantableFertility(c) <= 0f)
                continue;
            cells++;
            if (c.GetPlant(map) != null)
                plants++;
        }
        return cells == 0 || plants >= TargetOccupancy(cell) * cells;
    }

    private float Capacity(int index, BiomeDef biome)
    {
        float weights = 0f, sum = 0f;
        foreach (BiomePlantRecord record in biome.wildPlants)
        {
            float weight = record.commonality * Mathf.Pow(ClusterPull(record.plant, index), PlantEcologyDef.Current.establishmentPull);
            weights += weight;
            sum += weight * CarryingFitness(record.plant, index);
        }
        return weights > 0f ? sum / weights : 1f;
    }

    /// <summary>Share of the biome's level a cell of this capacity carries, from capacityFloor to 1 at the map's best ground.</summary>
    private float Share(float capacity, float reference)
    {
        PlantEcologyDef tuning = PlantEcologyDef.Current;
        return Mathf.Lerp(tuning.capacityFloor, 1f, Mathf.Pow(Mathf.Clamp01(capacity / reference), tuning.densityContrast));
    }

    /// <summary>
    /// The map's best ground for one biome's species (the 80th percentile of their commonality-weighted capacity over
    /// sampled fertile cells, without cluster pull), and <c>meanShare</c>, the mean share over the same cells. Each biome is
    /// scored with its own species (#158), so a grassland patch is measured against what grassland plants can do and each
    /// biome keeps its own vanilla total. The plants standing never enter: the reference is a property of the ground and
    /// the species list, so it is the same at generation and after a load (#85).
    /// </summary>
    private (float capacity, float meanShare) ReferenceFor(BiomeDef biome)
    {
        if (references.TryGetValue(biome, out var cached))
            return cached;
        if (referenceCells == null)
        {
            var rng = new System.Random(map.Tile);
            var cells = new List<int>();
            for (int k = 0; k < 4000 && cells.Count < 800; k++)
            {
                int index = rng.Next(sizeX * sizeZ);
                if (PlantableFertility(map.cellIndices.IndexToCell(index)) > 0f)
                    cells.Add(index);
            }
            referenceCells = cells.ToArray();
        }
        var capacities = new List<float>(referenceCells.Length);
        foreach (int index in referenceCells)
        {
            float weights = 0f, sum = 0f;
            foreach (BiomePlantRecord record in biome.wildPlants)
            {
                weights += record.commonality;
                sum += record.commonality * CarryingFitness(record.plant, index, openSky: true);
            }
            capacities.Add(weights > 0f ? sum / weights : 1f);
        }
        var result = references[biome] = CoverReference.Of(capacities, Share, 0.02f, 0.05f);
        Log.Message($"[LivingLandscapes] Cover reference on {map} for {biome.defName} ({biome.wildPlants.Count} species, #85, #158): best ground {result.capacity:F3}, mean share {result.meanShare:F3}.");
        return result;
    }

    private List<ThingDef> wildSpecies;

    /// <summary>The wild plants of every biome on the map: the pool vanilla's spawner draws from (#158).</summary>
    private List<ThingDef> WildSpecies() => wildSpecies ??= map.Biomes.Append(map.Biome).Distinct()
        .SelectMany(b => b.wildPlants).Where(r => r.plant != null).Select(r => r.plant).Distinct().ToList();

    private float regrowth = 1f;
    private int regrowthTick = int.MinValue;

    /// <summary>
    /// Regrowth rate (P15, G5): how many times vanilla's spawn attempts a map needs so births match deaths at the target.
    /// Vanilla tries each cell about c / regrowDays times a day (c: the map's desired plants per fertile cell); a try on an
    /// occupied cell fails, and plants die at 1 / lifespan, so a place settles at O = aL / (1 + aL), under the target for
    /// short-lived plants. Births match deaths at target T when a (1 - T) = T D, D the biome's death rate per plant (each
    /// species' respawning share / its lifespan). R = margin x mean(T / (1 - T)) x D x regrowDays / c over sampled fertile
    /// cells, at least 1, at most <see cref="PlantEcologyDef.regrowthMax"/>; recomputed every game day. The local
    /// saturation still caps each place at its target, so only the refill speed changes.
    /// </summary>
    public float RegrowthRate()
    {
        int now = Find.TickManager?.TicksGame ?? 0;
        if (now - regrowthTick < GenDate.TicksPerDay && regrowthTick != int.MinValue)
            return regrowth;
        regrowthTick = now;
        PlantEcologyDef tuning = PlantEcologyDef.Current;
        WildPlantSpawner spawner = map.wildPlantSpawner;
        // The species pool is the whole map's, as vanilla's spawner draws it (all the map's biomes, commonalities merged).
        (float shares, float deaths) = CoverReference.Deaths(WildSpecies().Select(plant =>
            (spawner.GetCommonalityPctOfPlant(plant) * plant.plant.plantRespawningCommonalityFactor,
             plant.plant.LimitedLifespan ? plant.plant.LifespanDays : 0f)));
        float chance = spawner.CachedChanceFromDensity;
        if (tuning.regrowthMargin <= 0f || shares <= 0f || chance <= 0f)
            return regrowth = 1f;
        var rng = new System.Random(map.Tile ^ now);
        float odds = 0f; // sum of T / (1 - T) x the regrow days of the biome at the cell, as vanilla's spawner reads them
        int samples = 0;
        for (int k = 0; k < 2000 && samples < 400; k++)
        {
            IntVec3 c = map.cellIndices.IndexToCell(rng.Next(sizeX * sizeZ));
            if (PlantableFertility(c) <= 0f)
                continue;
            float target = Mathf.Min(TargetOccupancy(c), 0.9f);
            odds += target / (1f - target) * map.BiomeAt(c).wildPlantRegrowDays;
            samples++;
        }
        if (samples == 0)
            return regrowth = 1f;
        float rate = tuning.regrowthMargin * odds / samples * deaths / shares / chance;
        return regrowth = Mathf.Lerp(1f, Mathf.Clamp(rate, 1f, tuning.regrowthMax), Strength);
    }

    /// <summary>
    /// Growth rate multiplier of a standing plant from how well its ground (water, root room) suits its species: 1 for
    /// plants without habitat data, so crops, modded and DLC plants grow exactly as vanilla has them. Light is not in it:
    /// vanilla's light factor already reads the canopy-dimmed glow.
    /// </summary>
    public float Vitality(Plant plant)
    {
        PlantHabitat habitat = PlantHabitat.For(plant.def);
        if (!habitat.HasSiteCurves || !plant.Position.InBounds(map))
            return 1f;
        // The ground only: light reaches growth through vanilla's own light factor (the canopy-dimmed glow).
        float fitness = SiteGrid(plant.def, habitat)[map.cellIndices.CellToIndex(plant.Position)];
        PlantEcologyDef def = PlantEcologyDef.Current;
        return Mathf.Lerp(1f, Mathf.Lerp(def.vitalityMin, def.vitalityMax, Mathf.Sqrt(fitness)), Strength);
    }
}
