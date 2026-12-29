using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace LivingLandscapes.Geology;

/// <summary>Tuning of <see cref="Coastline"/>, set with the landform tuning in XML.</summary>
public class CoastlineExtension
{
    /// <summary>
    /// The sea floor (issue #59): a gentle shelf out to the shelf break, shelfDepth metres below the beach at shelfWidth cells
    /// from the shore, then a steeper slope (metres per cell) down to maxDepth. Low coasts have wide shelves and steep coasts
    /// narrow ones (passive and active margins), so the shelf's width follows the tile's hilliness. Both the coast on the map
    /// and the erosion model's sea (the room river sediment fills) use this one profile.
    /// </summary>
    public float shelfWidthFlat = 90f;
    public float shelfWidthSmallHills = 60f;
    public float shelfWidthLargeHills = 35f;
    public float shelfWidthMountainous = 20f;
    public float shelfWidthImpassable = 12f;
    public float shelfDepth = 3f;
    public float slopeGradient = 0.25f;
    public float maxDepth = 14f;

    /// <summary>
    /// Sea stacks (issue #60): within stackReach cells of the shore, rock at least this deep inside a resistant body
    /// (<see cref="RockStrata"/> intrusions, 0..1) across its whole 3x3 neighbourhood survives the waves that cut the softer
    /// rock round it, and stands up to stackHeight metres above the beach. Thin bodies (dikes) are cut through.
    /// </summary>
    public float stackReach = 12f;
    public float stackHardness = 0.6f;
    public float stackHeight = 6f;

    /// <summary>
    /// The coastal plain is as wide as the sea's shelf times this: one passive-margin feature (low coasts: wide shelf and wide plain;
    /// steep coasts: narrow both). Uplift fades to zero toward the sea over it (<see cref="CoastMath.PlainUplift"/>).
    /// </summary>
    public float plainShelfRatio = 0.6f;

    /// <summary>Lowest metres per cell the ground climbs from the sea across the coastal plain, on coasts without a world river's
    /// path: a graded plain keeps a lowland river's slope. With one, the land follows that river's own slope (GradedPlain.LandRise, #388).</summary>
    public float plainGradient = 0.006f;

    /// <summary>Width of the coastal plain in map cells.</summary>
    public float PlainWidthFor(Hilliness hilliness) => plainShelfRatio * ShelfWidthFor(hilliness);

    public float ShelfWidthFor(Hilliness hilliness)
    {
        switch (hilliness)
        {
            case Hilliness.Flat: return shelfWidthFlat;
            case Hilliness.SmallHills: return shelfWidthSmallHills;
            case Hilliness.LargeHills: return shelfWidthLargeHills;
            case Hilliness.Mountainous: return shelfWidthMountainous;
            case Hilliness.Impassable: return shelfWidthImpassable;
            default: return shelfWidthSmallHills;
        }
    }

    /// <summary>Metres the sea floor lies below the beach this many map cells from the shore.</summary>
    public float SeaDepth(float cellsOffshore, Hilliness hilliness)
    {
        float shelf = Mathf.Max(ShelfWidthFor(hilliness), 1f);
        // Shared law (float twin, bit-identical). Like the shared law it also caps the shelf part at maxDepth; at the defaults that
        // part never exceeds shelfDepth (3 m, under maxDepth 14 m) and no XML file sets shelfDepth or maxDepth, so the cap does not
        // bind there. Both values can be tuned on the in-game Generation tuning page: with shelfDepth set above maxDepth, near-shore
        // sea cells are now capped at maxDepth where the old profile drew them deeper.
        return Principles.BaseLevelHistory.SeaFloorDepthFloat(cellsOffshore, shelf, shelfDepth, slopeGradient, maxDepth);
    }
}

/// <summary>
/// The sea as the lowest ground (Docs/GAMEPLAY-PLAN.md, issue #43). Vanilla's coast mutator paints ocean where its own coast
/// noise falls below a threshold, long after the landform exists, so the geology had a sea that was no lower than the shore
/// (and rivers and drainage ended at the map edge, not in the sea). Here the erosion model takes the same noise as its sea
/// (<see cref="TryOffshore"/>, the base level of P1), so the land beside the shore is graded to the water by the model itself and
/// <see cref="Apply"/> writes only the sea floor (bathymetry, issue #77): where the mutator will paint water the ground falls
/// below the sea level, deeper with distance from the shore. The beach band between the water and the sand limit is land of the
/// model, so a river or creek crosses it to the sea. Applies to every tile mutator that paints a coast with
/// <c>TileMutatorWorker_Coast</c> (coast, bay, cove, peninsula...), reading its own noise and thresholds.
/// </summary>
public static class Coastline
{
    private static readonly AccessTools.FieldRef<TileMutatorWorker_Coast, Verse.Noise.ModuleBase> NoiseOf =
        AccessTools.FieldRefAccess<TileMutatorWorker_Coast, Verse.Noise.ModuleBase>("coastNoise");

    // Typed delegates, not reflection calls: the noise is read for every map cell and every erosion-model cell. They call the
    // worker's own override (a bay or cove shapes its noise differently).
    private static readonly System.Func<TileMutatorWorker_Coast, IntVec3, float> NoiseAt =
        AccessTools.MethodDelegate<System.Func<TileMutatorWorker_Coast, IntVec3, float>>(AccessTools.Method(typeof(TileMutatorWorker_Coast), "GetNoiseValue"));
    private static readonly System.Func<TileMutatorWorker_Coast, float> SandLimit =
        AccessTools.MethodDelegate<System.Func<TileMutatorWorker_Coast, float>>(AccessTools.PropertyGetter(typeof(TileMutatorWorker_Coast), "MaxForSand"));
    private static readonly System.Func<TileMutatorWorker_Coast, float> WaterLimit =
        AccessTools.MethodDelegate<System.Func<TileMutatorWorker_Coast, float>>(AccessTools.PropertyGetter(typeof(TileMutatorWorker_Coast), "MaxForShallowWater"));

    // The coast noise over a map's cells, read once per map and shared by every caller (weakly held: no map is kept alive).
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Map, float[]> MapNoise = new();

    private static float[] NoiseOver(Map map, TileMutatorWorker_Coast coast)
    {
        if (MapNoise.TryGetValue(map, out float[] noise) && noise.Length == map.Area)
            return noise;
        noise = new float[map.Area];
        for (int i = 0; i < noise.Length; i++)
            noise[i] = NoiseAt(coast, new IntVec3(i % map.Size.x, 0, i / map.Size.x));
        MapNoise.AddOrUpdate(map, noise);
        return noise;
    }

    // The open sea of a map (CoastMath.OpenSea), found once per map and shared by every caller.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Map, bool[]> MapOpenSea = new();

    /// <summary>
    /// The water of the coast pattern (its noise below the water limit) that is one body with the ocean beyond the map's edge
    /// (issue #376). A pocket of the pattern cut off from it by dry land is not sea: it is ground of the model.
    /// </summary>
    private static bool[] OpenSeaOver(Map map, TileMutatorWorker_Coast coast)
    {
        if (MapOpenSea.TryGetValue(map, out bool[] open) && open.Length == map.Area)
            return open;
        float[] noise = NoiseOver(map, coast);
        float waterline = WaterLimit(coast);
        var water = new bool[noise.Length];
        for (int i = 0; i < water.Length; i++)
            water[i] = noise[i] < waterline;
        open = CoastMath.OpenSea(water, map.Size.x, map.Size.z);
        MapOpenSea.AddOrUpdate(map, open);
        return open;
    }

    /// <summary>Whether the coast pattern's water at this cell is part of the open sea; false without a coast.</summary>
    public static bool IsOpenSea(Map map, int cell)
    {
        TileMutatorWorker_Coast coast = Find(map);
        return coast != null && OpenSeaOver(map, coast)[cell];
    }

    /// <summary>
    /// The open sea and its beach (coast noise below the sand limit, joined to the open sea), less sea stacks; null on tiles
    /// without a coast.
    /// </summary>
    public static bool[] SeaCells(Map map)
    {
        return CoastCells(map, beach: true);
    }

    /// <summary>The open sea: the coast pattern's water (its noise below the water limit) joined to the map's edge, the sea of the model; null without a coast.</summary>
    public static bool[] WaterCells(Map map)
    {
        return CoastCells(map, beach: false);
    }

    /// <summary>The beach: cells the coast mutator paints as sand, between its water and the land (loose sand); null without a coast.</summary>
    public static bool[] BeachCells(Map map)
    {
        bool[] coast = CoastCells(map, beach: true), water = CoastCells(map, beach: false);
        if (coast == null)
            return null;
        for (int i = 0; i < coast.Length; i++)
            coast[i] &= !water[i];
        return coast;
    }

    /// <summary>Vanilla's water mask of the map generated last, before land was built into it (for the report's shape measures); null without a coast.</summary>
    public static bool[] OriginalWater;

    private static bool[] CoastCells(Map map, bool beach)
    {
        TileMutatorWorker_Coast coast = Find(map);
        if (coast == null)
            return null;
        bool[] open = OpenSeaOver(map, coast);
        bool[] sea = open;
        if (beach)
        {
            // The beach belongs to the sea it borders: the sand band joined to the open sea, not the band round a cut-off pocket.
            float sand = SandLimit(coast);
            float[] noise = NoiseOver(map, coast);
            var band = new bool[map.Area];
            for (int i = 0; i < band.Length; i++)
                band[i] = noise[i] < sand;
            sea = CoastMath.JoinedTo(band, i => open[i], map.Size.x, map.Size.z);
        }
        var environment = map.GetComponent<Environment.MapComponent_Environment>();
        bool[] stacks = environment?.PlannedStacks;
        var cells = new bool[map.Area];
        for (int i = 0; i < cells.Length; i++)
            cells[i] = (stacks == null || !stacks[i]) && sea[i];
        return cells;
    }

    /// <summary>
    /// How far offshore each point lies (0 at the waterline, 1 at the coast noise's deepest), for any map coordinates, including
    /// beyond the map's edges (the erosion model's region); negative on land, the beach band (water limit to sand limit) included:
    /// the sea is the water, and the beach is land the water has to cross. On the map, a pocket of the pattern cut off from the
    /// open sea is land too (0, issue #376). False on tiles without a coast.
    /// </summary>
    public static bool TryOffshore(Map map, out System.Func<float, float, float> offshore)
    {
        TileMutatorWorker_Coast coast = Find(map);
        offshore = null;
        if (coast == null)
            return false;
        float shore = WaterLimit(coast);
        bool[] open = OpenSeaOver(map, coast);
        int sizeX = map.Size.x, sizeZ = map.Size.z;
        offshore = (x, z) =>
        {
            int cx = Mathf.RoundToInt(x), cz = Mathf.RoundToInt(z);
            float value = (shore - NoiseAt(coast, new IntVec3(cx, 0, cz))) / Mathf.Max(shore, 0.01f);
            bool pocket = value > 0f && cx >= 0 && cz >= 0 && cx < sizeX && cz < sizeZ && !open[cz * sizeX + cx];
            return pocket ? 0f : value;
        };
        return true;
    }

    private static TileMutatorWorker_Coast Find(Map map)
    {
        foreach (TileMutatorDef mutator in map.TileInfo.Mutators)
        {
            if (mutator.Worker is TileMutatorWorker_Coast worker && NoiseOf(worker) != null)
                return worker;
        }
        return null;
    }

    /// <summary>Whether a cell and all its neighbours lie in resistant rock: a body wide enough to stand against the waves.</summary>
    private static bool Core(float[] resistant, int i, int sizeX, int sizeZ, float hardness)
    {
        int x = i % sizeX, z = i / sizeX;
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = x + dx, nz = z + dz;
                if (nx < 0 || nz < 0 || nx >= sizeX || nz >= sizeZ || resistant[nz * sizeX + nx] < hardness)
                    return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Writes the sea floor of the map's coast mutators into <paramref name="height"/> (metres): the shelf profile below
    /// <paramref name="seaLevel"/>, the model's base level (see <see cref="CoastMath"/>). Land is not touched: the erosion model
    /// grades it to that level. Resistant rock near the shore (<paramref name="resistant"/>, 0..1 per cell) stays standing in
    /// the water as sea stacks (#60 moves them into the model). Sea shallower than <paramref name="shallowWaterDepth"/> (metres,
    /// the wading depth limit of all water, <see cref="WadingSettings.depthLimit"/>) is painted as shallow water, deeper as deep
    /// water, from the sea floor itself (shelf, mouth bars, delta fronts, scoured channels) rather than vanilla's coast noise.
    /// Returns the number of sea cells.
    /// </summary>
    public static int Apply(Map map, float[] height, float seaLevel, CoastlineExtension p, float shallowWaterDepth, float[] resistant = null)
    {
        TileMutatorWorker_Coast coast = Find(map);
        if (coast == null)
            return 0;
        int sizeX = map.Size.x, n = height.Length, sizeZ = n / sizeX;
        float[] noise = NoiseOver(map, coast);
        float waterline = WaterLimit(coast);
        // Only the open sea is set to the sea floor: a pocket of the pattern cut off from it stays the model's ground (#376).
        bool[] water = (bool[])OpenSeaOver(map, coast).Clone();
        bool any = false;
        int pockets = 0;
        for (int i = 0; i < n; i++)
        {
            any |= water[i];
            if (!water[i] && noise[i] < waterline)
                pockets++;
        }
        if (pockets > 0)
            Log.Message($"[LivingLandscapes] Coast pattern on {map}: {pockets} water cells are cut off from the open sea by dry land and stay ground.");
        if (!any)
            return 0;
        OriginalWater = water;
        float[] fromLand = GridMath.DistanceTo(i => !water[i], sizeX, sizeZ);
        Hilliness hilliness = map.TileInfo.hilliness;
        bool[] stacks = null;
        int stackCells = 0;
        System.Func<int, bool> isStack = null;
        if (resistant != null)
        {
            // Waves cut the softer rock round a resistant body and leave it standing.
            stacks = new bool[n];
            for (int i = 0; i < n; i++)
            {
                if (water[i] && fromLand[i] <= p.stackReach && Core(resistant, i, sizeX, sizeZ, p.stackHardness))
                {
                    stacks[i] = true;
                    stackCells++;
                }
            }
            if (stackCells == 0)
                stacks = null;
            isStack = i => stacks != null && stacks[i];
        }
        int sea = CoastMath.ShapeSeaFloor(height, water, fromLand, seaLevel, cells => p.SeaDepth(cells, hilliness), isStack, resistant, p.stackHeight);
        // Evaluation: how much land beside the sea the model left below its base level (should be none but micro-relief).
        float[] toSea = GridMath.DistanceTo(i => water[i], sizeX, sizeZ);
        int near = 0, below = 0;
        float deepest = 0f;
        for (int i = 0; i < n; i++)
        {
            if (water[i] || toSea[i] > 30f)
                continue;
            near++;
            if (height[i] < seaLevel)
            {
                below++;
                deepest = Mathf.Max(deepest, seaLevel - height[i]);
            }
        }
        Log.Message($"[LivingLandscapes] Coast setting: of {near} land cells within 30 of the sea, {below} lie below its level (deepest {deepest:F2} m); " +
                    $"shelf {p.ShelfWidthFor(hilliness):F0} cells wide ({hilliness}); {stackCells} cells of sea stacks.");
        var plan = map.GetComponent<Environment.MapComponent_Environment>();
        if (plan != null)
        {
            plan.PlannedStacks = stacks;
            plan.PlannedSeaLevel = seaLevel;
            plan.PlannedShallowDepth = shallowWaterDepth;
        }
        return sea;
    }
}
