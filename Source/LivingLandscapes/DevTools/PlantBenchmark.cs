using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace LivingLandscapes.DevTools;

/// <summary>
/// Dev benchmark for plant placement, run by "-ll-bench-plants" after a test map is generated. It measures what
/// vanilla's plant spawner costs a running game and what the operations of the planned habitat model would add, so the
/// design is chosen on numbers:
///   A. spawner ticks on the saturated map (a game with nothing to regrow);
///   B. spawner ticks while the map regrows after 40% of its plants are removed;
///   C. the initial fill (<see cref="GenStep_Plants"/>) on a cleared map;
///   D. micro-costs: reading a precomputed fitness grid, and adding or removing a Gaussian cluster footprint in a
///      per-species density grid, for several dispersal distances (sigma).
/// Results are logged as "[LivingLandscapes] Plant benchmark: ...".
/// </summary>
public static class PlantBenchmark
{
    private static double Micros(long start) => (Stopwatch.GetTimestamp() - start) * 1e6 / Stopwatch.Frequency;

    /// <summary>True while a benchmark runs: its own plant generation step must not start another test run.</summary>
    public static bool Running { get; private set; }

    public static void Run(Map map)
    {
        if (Running)
            return;
        Running = true;
        try
        {
            RunCore(map);
        }
        finally
        {
            Running = false;
        }
    }

    private static void RunCore(Map map)
    {
        Census(map);
        // "-ll-bench-plants=census" stops here; the timing runs below clear and regrow the map.
        if (GenCommandLine.TryGetCommandLineArg("ll-bench-plants", out string mode) && mode == "census")
            return;
        // "-ll-bench-plants=fungi": forest fungi live in deep shade and die where the canopy is cut.
        if (mode == "fungi")
        {
            Fungi(map);
            return;
        }
        // "-ll-bench-plants=light": the cost of the sun-driven canopy light (issues 88, 103).
        if (mode == "light")
        {
            Log.Message("[LivingLandscapes] Light benchmark: " + (map.GetComponent<LivingLandscapes.Flora.MapComponent_Ecology>()?.BenchmarkLight() ?? "no ecology"));
            return;
        }
        // "-ll-bench-plants=succession": burn a woodland block and watch it regrow through the stages.
        if (mode == "succession")
        {
            Succession(map);
            return;
        }
        WildPlantSpawner spawner = map.wildPlantSpawner;
        int PlantCount() => map.listerThings.ThingsInGroup(ThingRequestGroup.NonStumpPlant).Count;
        Log.Message($"[LivingLandscapes] Plant benchmark: map {map.Size.x}x{map.Size.z}, biome {map.Biome.defName}, {PlantCount()} plants after generation, " +
                    $"{map.Biome.wildPlants.Count} wild species, plant density {map.Biome.plantDensity:0.##}, regrow {map.Biome.wildPlantRegrowDays:0} days.");

        // A. Saturated: how much a tick costs when the spawner has nothing to do.
        double saturated = TickCost(spawner, 20000);

        // B. Regrowth: remove 40% of the plants and time ticks while the map fills back in.
        var plants = map.listerThings.ThingsInGroup(ThingRequestGroup.NonStumpPlant).ToList();
        int removed = 0;
        foreach (Thing plant in plants)
        {
            if (Rand.Chance(0.4f))
            {
                plant.Destroy();
                removed++;
            }
        }
        double regrowth = TickCost(spawner, 20000);
        int regrown = PlantCount();

        // Calls per tick, for scale: how many cells the spawner tests and how many go on to a full spawn check.
        float calls = Mathf.CeilToInt(map.Area * 0.0001f);
        Log.Message($"[LivingLandscapes] Plant benchmark A/B: saturated {saturated:F2} us per tick, regrowing {regrowth:F2} us per tick " +
                    $"(removed {removed} plants, {regrown} after 20000 ticks); the spawner tests {calls:0} cells per tick. " +
                    $"Share of a tick's budget at 60/180/360 ticks per second: " +
                    $"saturated {Share(saturated, 60):P2}/{Share(saturated, 180):P2}/{Share(saturated, 360):P2}, " +
                    $"regrowing {Share(regrowth, 60):P2}/{Share(regrowth, 180):P2}/{Share(regrowth, 360):P2}.");

        // Direct cost of one full spawn check on an unsaturated cell (the expensive path), sampled over random cells.
        foreach (Thing plant in map.listerThings.ThingsInGroup(ThingRequestGroup.NonStumpPlant).ToList())
        {
            if (Rand.Chance(0.4f))
                plant.Destroy();
        }
        float density = spawner.CurrentPlantDensityFactor, wanted = spawner.CurrentWholeMapNumDesiredPlants;
        const int checks = 4000;
        long t0 = Stopwatch.GetTimestamp();
        int spawned = 0;
        for (int i = 0; i < checks; i++)
        {
            if (spawner.CheckSpawnWildPlantAt(map.cellsInRandomOrder.Get(Rand.Range(0, map.Area)), density, wanted))
                spawned++;
        }
        double perCheck = Micros(t0) / checks;
        Log.Message($"[LivingLandscapes] Plant benchmark A/B: a full CheckSpawnWildPlantAt costs {perCheck:F1} us on a half-empty map ({spawned} of {checks} spawned).");

        // C. Initial fill: clear the map and run vanilla's plant generation step.
        foreach (Thing plant in map.listerThings.ThingsInGroup(ThingRequestGroup.NonStumpPlant).ToList())
            plant.Destroy();
        long t1 = Stopwatch.GetTimestamp();
        new GenStep_Plants().Generate(map, default);
        double fill = Micros(t1) / 1000.0;
        int filled = PlantCount();
        Log.Message($"[LivingLandscapes] Plant benchmark C: initial fill {fill:F0} ms for {filled} plants ({fill * 1000.0 / Mathf.Max(filled, 1):F1} us per plant, {fill * 1000.0 / map.Area:F2} us per cell).");

        // The live cluster and shade grids must equal a rebuild from the plants standing now, after all the spawning,
        // clearing and regrowth above.
        var ecology = map.GetComponent<Flora.MapComponent_Ecology>();
        if (ecology != null && ecology.Ready)
        {
            long v0 = Stopwatch.GetTimestamp();
            float worst = ecology.VerifyAgainstRebuild(out string where);
            Log.Message($"[LivingLandscapes] Plant benchmark E: live grids against a full rebuild: largest difference {worst:0.#####} ({where}); rebuild {Micros(v0) / 1000.0:F0} ms.");
        }

        Regrowth(map);
        Micro(map);
    }

    /// <summary>Mean clear-noon light (1 in the open) on the cells a species' plants stand on and the ring around them: what a stand of it does to the ground (#193).</summary>
    private static float MeanLightUnder(Map map, Flora.MapComponent_Ecology ecology, System.Collections.Generic.IEnumerable<Plant> group)
    {
        double sum = 0;
        int n = 0;
        foreach (Plant plant in group)
            foreach (IntVec3 c in GenAdj.CellsOccupiedBy(plant).Concat(GenAdj.CellsAdjacent8Way(plant)))
                if (c.InBounds(map))
                {
                    sum += ecology.LightAt(map.cellIndices.CellToIndex(c));
                    n++;
                }
        return n == 0 ? 1f : (float)(sum / n);
    }

    /// <summary>
    /// A picture of the vegetation, 4 pixels per cell: terrain tint, then each plant by stratum (grass light, shrubs
    /// mid green, trees dark with a hue per species, water plants blue); canopy shade darkens the ground.
    /// </summary>
    public static void ExportPlantMap(Map map, string path)
    {
        const int scale = 4;
        int sizeX = map.Size.x, sizeZ = map.Size.z, width = sizeX * scale, height = sizeZ * scale;
        var ecology = map.GetComponent<Flora.MapComponent_Ecology>();
        bool shade = ecology != null && ecology.Ready;
        var pixels = new Color[width * height];
        Color Ground(int i)
        {
            TerrainDef terrain = map.terrainGrid.TerrainAt(i);
            if (terrain.IsWater)
                return new Color(0.2f, 0.35f, 0.65f);
            Color c = terrain.fertility > 0.5f ? new Color(0.62f, 0.55f, 0.38f) : new Color(0.6f, 0.58f, 0.55f);
            return shade ? Color.Lerp(c, c * 0.55f, ecology.ShadeAt(i)) : c;
        }
        for (int z = 0; z < sizeZ; z++)
        {
            for (int x = 0; x < sizeX; x++)
            {
                Color ground = Ground(z * sizeX + x);
                for (int dz = 0; dz < scale; dz++)
                {
                    for (int dx = 0; dx < scale; dx++)
                        pixels[(z * scale + dz) * width + x * scale + dx] = ground;
                }
            }
        }
        foreach (Plant plant in map.listerThings.ThingsInGroup(ThingRequestGroup.Plant).OfType<Plant>())
        {
            if (plant.def.IsDeadPlant)
                continue;
            Flora.PlantHabitat habitat = Flora.PlantHabitat.For(plant.def);
            float hue = (plant.def.defName.GetHashCode() & 0xFF) / 255f;
            Color color;
            int size;
            if (plant.def.plant.IsTree || habitat.stratum == Flora.PlantStratum.Canopy)
            {
                color = Color.HSVToRGB(0.22f + 0.2f * hue, 0.75f, 0.35f);
                size = 4;
            }
            else if (habitat.stratum == Flora.PlantStratum.Shrub)
            {
                color = Color.HSVToRGB(0.25f + 0.1f * hue, 0.7f, 0.55f);
                size = 3;
            }
            else
            {
                color = Color.HSVToRGB(0.17f + 0.08f * hue, 0.5f, 0.85f);
                size = 2;
            }
            IntVec3 at = plant.Position;
            for (int dz = 0; dz < size; dz++)
            {
                for (int dx = 0; dx < size; dx++)
                    pixels[(at.z * scale + dz) * width + at.x * scale + dx] = color;
            }
        }
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        texture.SetPixels(pixels);
        texture.Apply();
        texture.SaveAsPNG(path);
        UnityEngine.Object.Destroy(texture);
    }

    /// <summary>
    /// What the map's vegetation looks like: per species its count, share against vanilla's target share, mean fitness
    /// where its plants stand, and Clark-Evans ratio (mean distance to the nearest plant of the same species over the
    /// distance expected if scattered at random: under 1 clustered, 1 random, over 1 even). Also the share of cells under
    /// shade and the map's plant cover.
    /// </summary>
    public static void Census(Map map)
    {
        var ecology = map.GetComponent<Flora.MapComponent_Ecology>();
        bool ready = ecology != null && ecology.Ready;
        var plants = map.listerThings.ThingsInGroup(ThingRequestGroup.NonStumpPlant).OfType<Plant>().Where(p => !p.def.IsDeadPlant).ToList();
        int total = plants.Count;
        Log.Message($"[LivingLandscapes] Plant census: {total} plants on {map.Size.x}x{map.Size.z} ({total * 100f / map.Area:F0}% of cells), biome {map.Biome.defName}, " +
                    $"ecology {(ready ? "on, strength " + Flora.MapComponent_Ecology.Strength.ToString("0.##") : "off")}.");
        foreach (IGrouping<ThingDef, Plant> group in plants.GroupBy(p => p.def).OrderByDescending(g => g.Count()).Take(18))
        {
            ThingDef def = group.Key;
            float share = group.Count() / (float)total, target = map.wildPlantSpawner.GetCommonalityPctOfPlant(def);
            double fitness = 0, crowding = 0, crowding2 = 0;
            float available = 0f;
            if (ready)
            {
                // Share of dry cells where the species would do reasonably (fitness over 0.3): what the ground offers it.
                int dry = 0, good = 0;
                for (int i = 0; i < map.Area; i++)
                {
                    if (map.terrainGrid.TerrainAt(i).IsWater)
                        continue;
                    dry++;
                    if (ecology.Fitness(def, i) >= 0.3f)
                        good++;
                }
                available = good / (float)Mathf.Max(dry, 1);
                foreach (Plant plant in group)
                {
                    int cell = map.cellIndices.CellToIndex(plant.Position);
                    fitness += ecology.Fitness(def, cell);
                    // Neighbours' crowding at the plant's own cell (its own weight, 1, removed).
                    crowding += ecology.ClusterDensity(def, cell) - 1.0;
                    crowding2 += ecology.ClusterDensity2(def, cell) - (PlantHabitat2(def) ? 1.0 : 0.0);
                }
                fitness /= group.Count();
                crowding /= group.Count();
                crowding2 /= group.Count();
            }
            // Clark-Evans on a sample of up to 1500 plants (nearest neighbour among all plants of the species).
            double clark = double.NaN;
            if (group.Count() >= 30)
            {
                List<IntVec3> positions = group.Select(p => p.Position).ToList();
                var sample = positions.Count > 1500 ? positions.OrderBy(_ => Rand.Value).Take(1500).ToList() : positions;
                double sum = 0;
                foreach (IntVec3 a in sample)
                {
                    float best = float.MaxValue;
                    foreach (IntVec3 b in positions)
                    {
                        if (a == b)
                            continue;
                        float d = (a - b).LengthHorizontalSquared;
                        if (d < best)
                            best = d;
                    }
                    sum += Mathf.Sqrt(best);
                }
                double density = positions.Count / (double)map.Area;
                clark = sum / sample.Count / (0.5 / Mathf.Sqrt((float)density));
            }
            // Index of dispersion over 25x25 blocks: variance / mean of the species' plants per block (1 random, above 1 patchy).
            double dispersion = double.NaN;
            if (group.Count() >= 30)
            {
                int blocksX = map.Size.x / 25, blocksZ = map.Size.z / 25;
                var counts = new int[blocksX * blocksZ];
                foreach (Plant plant in group)
                    counts[Mathf.Min(plant.Position.z / 25, blocksZ - 1) * blocksX + Mathf.Min(plant.Position.x / 25, blocksX - 1)]++;
                double mean = counts.Average(), variance = counts.Select(c => (c - mean) * (c - mean)).Average();
                dispersion = variance / mean;
            }
            Log.Message($"[LivingLandscapes] Plant census:   {def.defName,-24} {group.Count(),6}  share {share * 100f,5:F1}% (target {target * 100f,5:F1}%)  " +
                        $"fitness {(ready ? fitness.ToString("0.00") : "  - ")} (suits {(ready ? (available * 100f).ToString("F0") : " -")}% of land)  clark-evans {(double.IsNaN(clark) ? "  - " : clark.ToString("0.00"))}  patchiness {(double.IsNaN(dispersion) ? "  - " : dispersion.ToString("0.0"))}  crowding {crowding:0.0}/{crowding2:0.0}  light {(ready ? (MeanLightUnder(map, ecology, group) * 100f).ToString("F0") : " -")}%");
        }
        System.IO.Directory.CreateDirectory(LayerImageExporter.Folder);
        ExportPlantMap(map, System.IO.Path.Combine(LayerImageExporter.Folder, "PlantMap.png"));
        if (ready)
        {
            var curved = plants.Where(p => Flora.PlantHabitat.For(p.def).HasSiteCurves).ToList();
            if (curved.Count > 0)
            {
                float mean = curved.Average(p => ecology.Vitality(p)), min = curved.Min(p => ecology.Vitality(p)), max = curved.Max(p => ecology.Vitality(p));
                Log.Message($"[LivingLandscapes] Plant census: growth rate multiplier (vitality) over {curved.Count} wild plants: mean {mean:0.00}, min {min:0.00}, max {max:0.00}.");
            }
            float rebuildDifference = ecology.VerifyAgainstRebuild(out string rebuildDetail);
            Log.Message($"[LivingLandscapes] Plant census: live grids against a full rebuild differ by {rebuildDifference:0.#####} ({rebuildDetail}).");
            int shaded = 0;
            for (int i = 0; i < map.Area; i++)
            {
                if (ecology.ShadeAt(i) > 0.3f)
                    shaded++;
            }
            Log.Message($"[LivingLandscapes] Plant census: {shaded * 100f / map.Area:F0}% of cells under canopy shade above 30%.");
            // Understory: plants per land cell of each layer in deep shade (above 60%), partial shade and open ground.
            var cellsIn = new int[3];
            var counts = new int[3, 3];
            for (int i = 0; i < map.Area; i++)
            {
                if (map.fertilityGrid.FertilityAt(map.cellIndices.IndexToCell(i)) <= 0f)
                    continue;
                float s = ecology.ShadeAt(i);
                cellsIn[s > 0.6f ? 0 : s > 0.2f ? 1 : 2]++;
            }
            foreach (Plant plant in plants)
            {
                Flora.PlantHabitat h = Flora.PlantHabitat.For(plant.def);
                if (!h.HasSiteCurves)
                    continue;
                float s = ecology.ShadeAt(map.cellIndices.CellToIndex(plant.Position));
                counts[s > 0.6f ? 0 : s > 0.2f ? 1 : 2, (int)h.stratum]++;
            }
            string[] zones = { "deep shade", "part shade", "open" };
            for (int z = 0; z < 3; z++)
            {
                float n = Mathf.Max(cellsIn[z], 1);
                Log.Message($"[LivingLandscapes] Plant census: layers in {zones[z]} ({cellsIn[z] * 100f / map.Area:F0}% of cells): canopy {counts[z, 0] / n:F2}, shrub {counts[z, 1] / n:F2}, ground {counts[z, 2] / n:F2} plants per cell.");
            }
        }
        long m0 = Stopwatch.GetTimestamp();
        FloraMetrics.Report(map, ready ? ecology : null);
        Log.Message($"[LivingLandscapes] Plant census: flora metrics took {Micros(m0) / 1000.0:F0} ms.");
    }

    /// <summary>
    /// Regrowth in a running game: clears a block of the densest woodland (as felling or a fire would), fast-forwards the
    /// spawner, and compares what grows back with what stood there: plants, tree share and the species mix.
    /// </summary>
    public static void Regrowth(Map map)
    {
        const int block = 36;
        // The block holding the most trees.
        var trees = map.listerThings.ThingsInGroup(ThingRequestGroup.NonStumpPlant).OfType<Plant>().Where(p => p.def.plant.IsTree).ToList();
        if (trees.Count < 50)
            return;
        int bestX = 0, bestZ = 0, best = -1;
        for (int bx = 0; bx + block <= map.Size.x; bx += 12)
        {
            for (int bz = 0; bz + block <= map.Size.z; bz += 12)
            {
                int count = trees.Count(t => t.Position.x >= bx && t.Position.x < bx + block && t.Position.z >= bz && t.Position.z < bz + block);
                if (count > best)
                {
                    best = count;
                    bestX = bx;
                    bestZ = bz;
                }
            }
        }
        bool InBlock(IntVec3 c) => c.x >= bestX && c.x < bestX + block && c.z >= bestZ && c.z < bestZ + block;
        Dictionary<string, int> Mix() => map.listerThings.ThingsInGroup(ThingRequestGroup.NonStumpPlant).OfType<Plant>()
            .Where(p => !p.def.IsDeadPlant && InBlock(p.Position)).GroupBy(p => p.def.defName).ToDictionary(g => g.Key, g => g.Count());
        Dictionary<string, int> before = Mix();
        int plantsBefore = before.Values.Sum(), treesBefore = before.Where(k => k.Key.Contains("Tree")).Sum(k => k.Value);
        foreach (Plant plant in map.listerThings.ThingsInGroup(ThingRequestGroup.Plant).OfType<Plant>().Where(p => InBlock(p.Position)).ToList())
            plant.Destroy();

        bool fast = DebugSettings.fastEcology;
        DebugSettings.fastEcology = true;
        // One fast call is 2000 spawner ticks; the biome's regrow days set the pace, so check every 200 calls.
        int calls = 0;
        double days = 0;
        for (int round = 0; round < 40; round++)
        {
            for (int i = 0; i < 200; i++)
                map.wildPlantSpawner.WildPlantSpawnerTick();
            calls += 200;
            days = calls * 2000.0 / 60000.0;
            if (Mix().Values.Sum() >= plantsBefore * 0.9)
                break;
        }
        DebugSettings.fastEcology = fast;
        Dictionary<string, int> after = Mix();
        int plantsAfter = after.Values.Sum(), treesAfter = after.Where(k => k.Key.Contains("Tree")).Sum(k => k.Value);
        string Top(Dictionary<string, int> mix) => string.Join(", ", mix.OrderByDescending(k => k.Value).Take(5).Select(k => $"{k.Key.Replace("Plant_", "")} {k.Value}"));
        Log.Message($"[LivingLandscapes] Plant regrowth: a {block}x{block} block of woodland at ({bestX}, {bestZ}) held {plantsBefore} plants ({treesBefore} trees; {Top(before)}); cleared, " +
                    $"after {days:F0} game days it holds {plantsAfter} plants ({treesAfter} trees; {Top(after)}).");
    }

    private static readonly AccessTools.FieldRef<TickManager, int> TicksGameOf = AccessTools.FieldRefAccess<TickManager, int>("ticksGameInt");

    /// <summary>
    /// Succession in play (P22) and runtime equivalence (G5): burns a typical woodland block, 36 x 36 cells on land at the
    /// 75th percentile of tree count (plants removed, stand age reset as a ground fire does), then runs the spawner and the
    /// block's plants' long ticks (growth, age, death, thinning) while game time advances, and logs the block's canopy,
    /// shrub and ground plants, leading species, light and thicket at checkpoints, against the block before the burn and
    /// the map's mean for old stands over the same area. "-ll-bench-years=N": game years to run (default 6).
    /// </summary>
    public static void Succession(Map map)
    {
        const int block = 36;
        var trees = map.listerThings.ThingsInGroup(ThingRequestGroup.NonStumpPlant).OfType<Plant>().Where(p => p.def.plant.IsTree).ToList();
        var standAge = map.GetComponent<Flora.MapComponent_StandAge>();
        if (trees.Count < 50 || standAge == null)
            return;
        // The block: mostly land, at the 75th percentile of tree count (the densest block sits far above the map's mean).
        var candidates = new List<(int count, int x, int z)>();
        for (int bx = 0; bx + block <= map.Size.x; bx += 12)
        {
            for (int bz = 0; bz + block <= map.Size.z; bz += 12)
            {
                int land = 0;
                for (int x = bx; x < bx + block; x += 3)
                {
                    for (int z = bz; z < bz + block; z += 3)
                        land += new IntVec3(x, 0, z).GetTerrain(map).IsWater ? 0 : 1;
                }
                if (land < 0.9f * (block / 3) * (block / 3))
                    continue;
                candidates.Add((trees.Count(t => t.Position.x >= bx && t.Position.x < bx + block && t.Position.z >= bz && t.Position.z < bz + block), bx, bz));
            }
        }
        if (candidates.Count == 0)
            return;
        candidates.Sort((a, b) => a.count.CompareTo(b.count));
        (_, int bestX, int bestZ) = candidates[(int)(candidates.Count * 0.75f)];
        bool InBlock(IntVec3 c) => c.x >= bestX && c.x < bestX + block && c.z >= bestZ && c.z < bestZ + block;
        List<Plant> Standing() => map.listerThings.ThingsInGroup(ThingRequestGroup.NonStumpPlant).OfType<Plant>().Where(p => !p.def.IsDeadPlant && InBlock(p.Position)).ToList();
        string Describe(List<Plant> plants)
        {
            int[] layers = new int[3];
            foreach (Plant p in plants)
                layers[(int)Flora.PlantHabitat.For(p.def).stratum]++;
            string top = string.Join(", ", plants.GroupBy(p => p.def.defName).OrderByDescending(g => g.Count()).Take(4).Select(g => $"{g.Key.Replace("Plant_", "")} {g.Count()}"));
            // Stem exclusion: the trees' mean growth and the block's mean ground light.
            List<Plant> treesNow = plants.Where(p => p.def.plant.IsTree).ToList();
            float growth = treesNow.Count > 0 ? treesNow.Average(p => p.Growth) : 0f, light = 0f;
            for (int x = bestX; x < bestX + block; x++)
            {
                for (int z = bestZ; z < bestZ + block; z++)
                    light += map.GetComponent<Flora.MapComponent_Ecology>().LightAt(map.cellIndices.CellToIndex(new IntVec3(x, 0, z)));
            }
            int thicket = 0, fertile = 0, occupied = 0;
            float target = 0f;
            var ecology = map.GetComponent<Flora.MapComponent_Ecology>();
            for (int x = bestX; x < bestX + block; x++)
            {
                for (int z = bestZ; z < bestZ + block; z++)
                {
                    var c = new IntVec3(x, 0, z);
                    thicket += ecology.ThicketCost(c) >= 100 ? 1 : 0;
                    if (ecology.PlantableFertility(c) > 0f)
                    {
                        fertile++;
                        target += ecology.TargetOccupancy(c);
                        occupied += c.GetPlant(map) != null ? 1 : 0;
                    }
                }
            }
            return $"{plants.Count} plants (canopy {layers[0]}, shrub {layers[1]}, ground {layers[2]}; {top}; tree growth {growth:F2}, " +
                   $"ground light {light / (block * block):F2}, thicket cells {thicket}, " +
                   $"occupied {occupied / (float)Mathf.Max(fertile, 1):F2} of {fertile} fertile cells vs target {target / Mathf.Max(fertile, 1):F2}, thinned {map.GetComponent<Flora.MapComponent_Ecology>().thinned})";
        }
        // The map's old stands (age over 100 years, on land) for comparison: plants per layer over a block's area.
        var oldLayers = new float[3];
        int oldCells = 0;
        for (int i = 0; i < map.cellIndices.NumGridCells; i++)
        {
            if (standAge.Age(i) > 100f && !map.cellIndices.IndexToCell(i).GetTerrain(map).IsWater)
                oldCells++;
        }
        foreach (Plant p in map.listerThings.ThingsInGroup(ThingRequestGroup.NonStumpPlant).OfType<Plant>())
        {
            if (!p.def.IsDeadPlant && standAge.Age(map.cellIndices.CellToIndex(p.Position)) > 100f && !p.Position.GetTerrain(map).IsWater)
                oldLayers[(int)Flora.PlantHabitat.For(p.def).stratum]++;
        }
        float perBlock = block * block / (float)Mathf.Max(oldCells, 1);
        Log.Message($"[LivingLandscapes] Plant succession: map mean for old stands over {block}x{block}: canopy {oldLayers[0] * perBlock:F0}, shrub {oldLayers[1] * perBlock:F0}, ground {oldLayers[2] * perBlock:F0}.");
        // The ground fire hook: a fire spawned on a cell outside the block resets that cell's stand.
        IntVec3 probe = new IntVec3(bestX + block + 2 < map.Size.x ? bestX + block + 2 : bestX - 3, 0, bestZ);
        int probeIndex = map.cellIndices.CellToIndex(probe);
        float probeBefore = standAge.Age(probeIndex);
        Thing fire = GenSpawn.Spawn(ThingDefOf.Fire, probe, map);
        Log.Message($"[LivingLandscapes] Plant succession: fire check at {probe}: stand age {probeBefore:F1} -> {standAge.Age(probeIndex):F1}.");
        if (!fire.Destroyed)
            fire.Destroy();
        string before = Describe(Standing());
        foreach (Plant plant in map.listerThings.ThingsInGroup(ThingRequestGroup.Plant).OfType<Plant>().Where(p => InBlock(p.Position)).ToList())
            plant.Destroy();
        for (int x = bestX; x < bestX + block; x++)
        {
            for (int z = bestZ; z < bestZ + block; z++)
                standAge.Reset(new IntVec3(x, 0, z));
        }
        SpawnerTrace.Reset();
        SpawnerTrace.Watch = InBlock;
        Log.Message($"[LivingLandscapes] Plant succession: a {block}x{block} woodland block at ({bestX}, {bestZ}) held {before}; burnt (stand age 0), succession {Flora.PlantEcologyDef.Current.successionSpeed:0.#} years per game year.");

        // "-ll-time-scale=10": the mod's clock runs that many times faster (as the dev toggle does).
        int scale = GameComponent_LivingTime.Scale;
        if (GenCommandLine.TryGetCommandLineArg("ll-time-scale", out string scaleArg) && int.TryParse(scaleArg, out int timeScale))
            GameComponent_LivingTime.Scale = timeScale;
        bool fast = DebugSettings.fastEcology;
        DebugSettings.fastEcology = true;
        // One fast call is 2000 spawner ticks; game time advances by the same.
        float runYears = GenCommandLine.TryGetCommandLineArg("ll-bench-years", out string yearsArg) && float.TryParse(yearsArg, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float parsedYears) ? parsedYears : 6f;
        float[] checkpoints = new[] { 0.25f, 0.5f, 1f, 2f, 3f, 4.5f, 6f, 9f, 12f, 18f }.Where(y => y < runYears).Append(runYears).ToArray();
        int calls = 0, next = 0;
        while (next < checkpoints.Length)
        {
            map.wildPlantSpawner.WildPlantSpawnerTick();
            // The block's plants grow (vanilla's long tick, with the sky's light at this hour), so trees reach their size steps and
            // thin; stumps and dead plants rot away by their deterioration rate (the map's own tick does that in play).
            map.skyManager.SkyManagerUpdate();
            foreach (Plant plant in map.listerThings.ThingsInGroup(ThingRequestGroup.Plant).OfType<Plant>().Where(p => InBlock(p.Position)).ToList())
            {
                if (plant is DeadPlant)
                {
                    float damage = plant.GetStatValue(StatDefOf.DeteriorationRate) * 2000f / GenDate.TicksPerDay;
                    int whole = Mathf.FloorToInt(damage) + (Rand.Chance(damage - Mathf.Floor(damage)) ? 1 : 0);
                    if (whole > 0)
                        plant.TakeDamage(new DamageInfo(DamageDefOf.Deterioration, whole));
                }
                else if (!plant.Destroyed)
                    plant.TickLong();
            }
            TicksGameOf(Find.TickManager) += 2000;
            GameComponent_LivingTime.Advance(2000);
            calls++;
            float years = calls * 2000f / GenDate.TicksPerYear;
            if (years >= checkpoints[next])
            {
                float age = standAge.Age(map.cellIndices.CellToIndex(new IntVec3(bestX + block / 2, 0, bestZ + block / 2)));
                Log.Message($"[LivingLandscapes] Plant succession: after {checkpoints[next]:0.##} game years (stand age {age:F1}): {Describe(Standing())}; regrowth {map.GetComponent<Flora.MapComponent_Ecology>().RegrowthRate():F2}x; spawner {SpawnerTrace.Describe()}.");
                SpawnerTrace.Reset();
                next++;
            }
        }
        DebugSettings.fastEcology = fast;
        GameComponent_LivingTime.Scale = scale;
        SpawnerTrace.Watch = null;
    }

    /// <summary>
    /// Forest fungi (E5): ticks every plant that dies in light for 10 game days (vanilla's long tick, the sky's light at
    /// each hour), then fells the canopy around half of the survivors and ticks 10 more days. Logs survivors under intact
    /// canopy and under cut canopy, and the ground light they see.
    /// </summary>
    private static void Fungi(Map map)
    {
        var ecology = map.GetComponent<Flora.MapComponent_Ecology>();
        List<Plant> Fungi() => map.listerThings.ThingsInGroup(ThingRequestGroup.Plant).OfType<Plant>()
            .Where(p => !p.Destroyed && p.def.plant.diesToLight && !p.Position.Roofed(map)).ToList();
        // Why each fungus was dying at its last tick (vanilla's causes), and the highest canopy-dimmed glow it saw.
        var cause = new Dictionary<Plant, string>();
        var peakGlow = new Dictionary<Plant, float>();
        var peakLamp = new Dictionary<Plant, float>();
        var noonGlow = new Dictionary<Plant, float>();
        float glowError = 0f;
        string Cause(Plant p)
        {
            var c = new List<string>();
            if (p.def.plant.LimitedLifespan && p.Age > p.def.plant.LifespanTicks) c.Add("age");
            if (p.DyingBecauseExposedToLight) c.Add("light");
            if (p.DyingBecauseOfTerrainTags) c.Add("terrain");
            if (p.DyingFromPollution || p.DyingFromNoPollution) c.Add("pollution");
            if (p.Dying && c.Count == 0) c.Add("other");
            return string.Join("+", c);
        }
        void Run(int days)
        {
            for (int call = 0; call < days * GenDate.TicksPerDay / 2000; call++)
            {
                TicksGameOf(Find.TickManager) += 2000;
                GameComponent_LivingTime.Advance(2000);
                map.skyManager.SkyManagerUpdate();
                // A plant's tick can destroy another listed plant (thinning, spreading): skip those.
                foreach (Plant p in Fungi())
                {
                    if (p.Destroyed)
                        continue;
                    float glow = map.glowGrid.GroundGlowAt(p.Position, ignoreCavePlants: true);
                    // One light map: vanilla's glow is the sky's x the canopy transmittance, or the lamps if brighter.
                    float lamp = map.glowGrid.GroundGlowAt(p.Position, ignoreCavePlants: true, ignoreSky: true);
                    float expected = Mathf.Max(lamp, map.skyManager.CurSkyGlow * ecology.LightAt(map.cellIndices.CellToIndex(p.Position)));
                    glowError = Mathf.Max(glowError, Mathf.Abs(glow - expected));
                    if (map.skyManager.CurSkyGlow >= 0.99f)
                        noonGlow[p] = glow;
                    peakGlow[p] = Mathf.Max(peakGlow.TryGetValue(p, out float g) ? g : 0f, glow);
                    float lamps = map.glowGrid.GroundGlowAt(p.Position, ignoreCavePlants: true, ignoreSky: true);
                    peakLamp[p] = Mathf.Max(peakLamp.TryGetValue(p, out float l) ? l : 0f, lamps);
                    cause[p] = Cause(p);
                    p.TickLong();
                }
            }
        }
        string Deaths(List<Plant> plants) => string.Join(", ", plants.Where(p => p.Destroyed).GroupBy(p => cause.TryGetValue(p, out string c) && c != "" ? c : "none").Select(g => $"{g.Key} {g.Count()}"));
        string Peak(List<Plant> plants) => plants.Count == 0 ? "-" : $"{plants.Average(p => peakGlow.TryGetValue(p, out float g) ? g : 0f):F2}";
        float Light(List<Plant> plants) => plants.Count == 0 ? 0f : plants.Average(p => ecology.LightAt(map.cellIndices.CellToIndex(p.Position)));
        List<Plant> start = Fungi();
        Log.Message($"[LivingLandscapes] Forest fungi: {start.Count} outdoors ({string.Join(", ", start.GroupBy(p => p.def.defName).Select(g => $"{g.Key} {g.Count()}"))}), ground light {Light(start):F2}.");
        if (start.Count == 0)
            return;
        Run(10);
        List<Plant> alive = start.Where(p => !p.Destroyed).ToList();
        Log.Message($"[LivingLandscapes] Forest fungi: after 10 days under their canopy {alive.Count} of {start.Count} alive; deaths by cause: {Deaths(start)}; mean peak dimmed glow {Peak(start)}, survivors {Peak(alive)}; glow vs sky x transmittance max error {glowError:F4}, mean glow at full sky {(noonGlow.Count == 0 ? "-" : $"{noonGlow.Values.Average():F2}")}; mean peak glow from lights (undimmed) {start.Average(p => peakLamp.TryGetValue(p, out float l) ? l : 0f):F2}, sky now {map.skyManager.CurSkyGlow:F2}.");
        var cut = alive.Where((p, i) => i % 2 == 0).ToList();
        var kept = alive.Where((p, i) => i % 2 == 1).ToList();
        foreach (Plant fungus in cut)
        {
            foreach (Plant tree in GenRadial.RadialDistinctThingsAround(fungus.Position, map, 5f, true).OfType<Plant>().Where(p => p.def.plant.IsTree).ToList())
                tree.Destroy();
        }
        Run(10);
        Log.Message($"[LivingLandscapes] Forest fungi: 10 days after felling the canopy within 5 cells, {cut.Count(p => !p.Destroyed)} of {cut.Count} alive " +
                    $"(ground light {Light(cut):F2}); under intact canopy {kept.Count(p => !p.Destroyed)} of {kept.Count} (ground light {Light(kept):F2}).");
    }

    private static bool PlantHabitat2(ThingDef def) => Flora.PlantHabitat.For(def).clusterRadius2 > 0f;

    private static double Share(double microsPerTick, int ticksPerSecond) => microsPerTick / (1e6 / ticksPerSecond);

    private static double TickCost(WildPlantSpawner spawner, int ticks)
    {
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < ticks; i++)
            spawner.WildPlantSpawnerTick();
        return Micros(start) / ticks;
    }

    /// <summary>D. Micro-costs of the planned operations, in the same runtime as the game.</summary>
    private static void Micro(Map map)
    {
        int sizeX = map.Size.x, sizeZ = map.Size.z, n = sizeX * sizeZ;
        var rng = new System.Random(1);

        // A precomputed fitness grid per species: one read per species per candidate, 15 species.
        const int species = 15;
        var fitness = new float[species][];
        for (int s = 0; s < species; s++)
        {
            fitness[s] = new float[n];
            for (int i = 0; i < n; i++)
                fitness[s][i] = (float)rng.NextDouble();
        }
        const int reads = 2_000_000;
        long t0 = Stopwatch.GetTimestamp();
        float sum = 0f;
        for (int k = 0; k < reads; k++)
        {
            int cell = rng.Next(n);
            for (int s = 0; s < species; s++)
                sum += fitness[s][cell];
        }
        double perCandidateSet = Micros(t0) / reads;
        Log.Message($"[LivingLandscapes] Plant benchmark D: reading {species} species' fitness for one cell {perCandidateSet:F3} us (checksum {sum:0}); " +
                    $"memory for {species} fitness grids {species * n * 4 / 1048576.0:F1} MB.");

        // A Gaussian cluster footprint added (or removed) when a plant of the species spawns (or dies).
        foreach (float sigma in new[] { 4f, 8f, 17f, 24f })
        {
            var density = new float[n];
            int reach = Mathf.CeilToInt(3f * sigma);
            const int footprints = 4000;
            long t = Stopwatch.GetTimestamp();
            int cells = 0;
            for (int f = 0; f < footprints; f++)
            {
                int cx = rng.Next(sizeX), cz = rng.Next(sizeZ);
                for (int z = Mathf.Max(cz - reach, 0); z <= Mathf.Min(cz + reach, sizeZ - 1); z++)
                {
                    for (int x = Mathf.Max(cx - reach, 0); x <= Mathf.Min(cx + reach, sizeX - 1); x++)
                    {
                        float d2 = (x - cx) * (x - cx) + (z - cz) * (z - cz);
                        density[z * sizeX + x] += (float)Principles.PrincipleMath.Gaussian(Mathf.Sqrt(d2), sigma);
                        cells++;
                    }
                }
            }
            double per = Micros(t) / footprints;
            Log.Message($"[LivingLandscapes] Plant benchmark D: Gaussian footprint sigma {sigma:0} (reach {reach}) costs {per:F1} us per spawn or removal " +
                        $"({cells / footprints} cells, exp per cell); a density lookup is one array read. One grid is {n * 4 / 1048576.0:F2} MB.");
        }

        // The same footprint with a lookup table instead of exp per cell, as a production version would use.
        {
            float sigma = 8f;
            int reach = Mathf.CeilToInt(3f * sigma);
            var kernel = new float[(2 * reach + 1) * (2 * reach + 1)];
            for (int dz = -reach; dz <= reach; dz++)
            {
                for (int dx = -reach; dx <= reach; dx++)
                    kernel[(dz + reach) * (2 * reach + 1) + dx + reach] = (float)Principles.PrincipleMath.Gaussian(Mathf.Sqrt(dx * dx + dz * dz), sigma);
            }
            var density = new float[n];
            const int footprints = 4000;
            long t = Stopwatch.GetTimestamp();
            for (int f = 0; f < footprints; f++)
            {
                int cx = rng.Next(sizeX), cz = rng.Next(sizeZ);
                for (int z = Mathf.Max(cz - reach, 0); z <= Mathf.Min(cz + reach, sizeZ - 1); z++)
                {
                    int row = (z - cz + reach) * (2 * reach + 1) + reach - cx;
                    for (int x = Mathf.Max(cx - reach, 0); x <= Mathf.Min(cx + reach, sizeX - 1); x++)
                        density[z * sizeX + x] += kernel[row + x];
                }
            }
            Log.Message($"[LivingLandscapes] Plant benchmark D: sigma 8 footprint with a precomputed kernel {Micros(t) / footprints:F1} us per spawn or removal.");
        }
    }
}
