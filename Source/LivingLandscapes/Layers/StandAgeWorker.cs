using System.Collections.Generic;
using System.Linq;
using LivingLandscapes.Environment;
using LivingLandscapes.Flora;
using LivingLandscapes.Geology;
using RimWorld;
using UnityEngine;
using Verse;

namespace LivingLandscapes.Layers;

/// <summary>A biome's disturbance regime: rotation at the biome's typical rainfall, and the share of events that are fires.</summary>
public class DisturbanceRegime
{
    public BiomeDef biome;

    /// <summary>Mean years between stand-replacing disturbances of a given spot (fire or disturbance rotation R).</summary>
    public float years = 200f;

    /// <summary>Rainfall (mm) at which <see cref="years"/> applies; the tile's own rainfall scales R (P22, equation 4).</summary>
    public float rainfall = 1000f;

    /// <summary>Share of events that are fires (spread on dry ground, stop at wet); the rest are windthrow on exposed ground.</summary>
    public float fireShare = 0.5f;
}

/// <summary>Tuning for <see cref="StandAgeWorker"/>, set on the layer Def in XML (tools/Docs/DISTURBANCE-MOSAIC.md).</summary>
public class StandAgeExtension : DefModExtension
{
    public List<DisturbanceRegime> regimes = new List<DisturbanceRegime>();

    /// <summary>Regime of biomes without an entry.</summary>
    public DisturbanceRegime fallback = new DisturbanceRegime();

    /// <summary>Fuel builds with rain: fuel = 1 - exp(-P / this) (mm).</summary>
    public float fuelRainfall = 400f;

    /// <summary>Dry spells fade with rain: dryness = exp(-P / this) (mm).</summary>
    public float drynessRainfall = 1500f;

    /// <summary>Years simulated, in rotations: older ground has not burnt or blown down within the record.</summary>
    public float horizonRotations = 3f;

    /// <summary>Patch sizes (cells): P(size > s) ~ s^-beta, truncated to this range.</summary>
    public IntRange patchCells = new IntRange(20, 3000);

    /// <summary>beta for fires (heavy tail: a few large burns).</summary>
    public float fireSizeExponent = 0.4f;

    /// <summary>beta for windthrow (steeper: mostly small gaps).</summary>
    public float windSizeExponent = 1f;

    /// <summary>
    /// Moisture of extinction (Rothermel 1972; Anderson 1982 fuel models): the dead-fuel moisture at which fire no longer
    /// spreads. Grasses and low plants (tall grass, 0.25); shrubs and trees (brush and timber litter, 0.30). The fuel
    /// class is the plant's own stratum (<see cref="PlantHabitat.stratum"/>); a cell takes the mix of what would grow there.
    /// </summary>
    public float grassExtinction = 0.25f;
    public float woodyExtinction = 0.30f;

    /// <summary>End values of the stand-in link from ground moisture to dead-fuel moisture (<see cref="Principles.FireSpread.FuelMoisture"/>).</summary>
    public float dryFuelMoisture = 0.03f;
    public float saturatedFuelMoisture = 0.35f;

    /// <summary>Radius (cells) of the surroundings an exposed spot stands above (windthrow).</summary>
    public float exposureRadius = 12f;

    /// <summary>Spread cost: random factor range per step, which makes patch edges irregular.</summary>
    public FloatRange spreadNoise = new FloatRange(0.5f, 1.5f);
}

/// <summary>
/// Years since the last stand-replacing disturbance (P22, shifting mosaic). Disturbances are simulated over a few
/// rotations: events arrive at random (so ages follow P(age > a) = exp(-a / R)), each starts where fire can spread
/// (fire, in proportion to the spread rate) or the ground most exposed (windthrow), draws a heavy-tailed size, and spreads over the cheapest ground,
/// stopping at water and where the fire-spread law gives no spread (too wet, or nothing to burn). A cell's age is the time since the latest event over it; ground no event
/// reached is older than the record. A river's dry bed is no older than the last flood that filled it. Plants read it for succession (stage by age); nothing changes plants yet.
/// </summary>
public class StandAgeWorker : EnvironmentLayerWorker
{
    /// <summary>Floods a year that fill a river's channel, from the landform layer's settings (<see cref="FloodPlainSettings.floodsPerYear"/>).</summary>
    public static float FloodsPerYear =>
        (EnvironmentLayerDefOf.LL_Landform.GetModExtension<GeologyGenerationExtension>() ?? new GeologyGenerationExtension()).terrainChannels.sediment.floods.floodsPerYear;

    public override float[] Compute(EnvironmentContext context)
    {
        Map map = context.Map;
        float[] moisture = context.Get(EnvironmentLayerDefOf.LL_Moisture);
        float[] sun = context.Get(EnvironmentLayerDefOf.LL_Sun);
        float[] soil = context.Get(EnvironmentLayerDefOf.LL_SoilDepth);
        float[] elevation = context.Get(EnvironmentLayerDefOf.LL_Elevation);
        if (moisture == null || soil == null)
            return null;
        var p = def.GetModExtension<StandAgeExtension>() ?? new StandAgeExtension();
        int sizeX = context.SizeX, sizeZ = context.SizeZ, n = context.CellCount;

        DisturbanceRegime regime = p.regimes.Find(r => r.biome == map.Biome) ?? p.fallback;
        float rotation = Rotation(regime, map.TileInfo?.rainfall ?? regime.rainfall, p);
        float horizon = rotation * p.horizonRotations;

        // Fuel: the plants that would grow on each cell (the stand itself is placed after this, by its age), and the rate
        // fire spreads through them. Ground that can carry a stand: not water, and some plant of the biome can grow there.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        float[] rate = SpreadRates(map, moisture, soil, sun, p, out float[] cover);
        long fuelMs = watch.ElapsedMilliseconds;
        var stand = new bool[n];
        int standCells = 0, burnable = 0, water = 0;
        for (int i = 0; i < n; i++)
        {
            if (map.terrainGrid.TerrainAt(i).IsWater)
                water++;
            stand[i] = cover[i] > 0f;
            if (stand[i])
                standCells++;
            if (rate[i] > 0f)
                burnable++;
        }
        var age = new float[n];
        for (int i = 0; i < n; i++)
            age[i] = horizon;
        if (standCells == 0)
            return age;

        // Exposure for windthrow: height above the mean of the surroundings.
        float[] exposure = null;
        if (elevation != null)
        {
            float[] around = GridMath.Blur(elevation, sizeX, sizeZ, p.exposureRadius);
            exposure = new float[n];
            for (int i = 0; i < n; i++)
                exposure[i] = elevation[i] - around[i];
        }

        // Events in the record: rate x horizon = standCells x horizonRotations / mean patch size.
        float meanFire = MeanSize(p.patchCells, p.fireSizeExponent), meanWind = MeanSize(p.patchCells, p.windSizeExponent);
        float meanSize = regime.fireShare * meanFire + (1f - regime.fireShare) * meanWind;
        // Fires only land on ground that burns and windthrow on any stand, so each is counted over its own ground: every
        // spot a kind of event can reach then sees it at the rotation.
        int fires = Mathf.RoundToInt(regime.fireShare * burnable * p.horizonRotations / meanSize);
        int events = fires + Mathf.RoundToInt((1f - regime.fireShare) * standCells * p.horizonRotations / meanSize);
        var times = new List<(float yearsAgo, bool fire)>(events);
        for (int e = 0; e < events; e++)
            times.Add((Rand.Range(0f, horizon), e < fires));
        // Oldest first, so later events overwrite earlier ones.
        times.Sort((a, b) => b.yearsAgo.CompareTo(a.yearsAgo));

        // A fire starts where it can spread: start cells are drawn in proportion to the spread rate.
        var cumulative = new double[n];
        double total = 0;
        for (int i = 0; i < n; i++)
            cumulative[i] = total += rate[i];

        var stamp = new int[n];
        int painted = 0, failed = 0;
        for (int e = 0; e < times.Count; e++)
        {
            bool fire = times[e].fire;
            int size = Mathf.RoundToInt(DrawSize(p.patchCells, fire ? p.fireSizeExponent : p.windSizeExponent));
            int start = fire ? FireStart(cumulative, total) : PickStart(stand, exposure, n);
            if (start < 0)
            {
                failed++;
                continue;
            }
            painted += Spread(start, size, e + 1, times[e].yearsAgo, fire, stand, rate, p, sizeX, sizeZ, stamp, age);
        }
        // The floods that fill a river clear its bars, however old the ground beside them is.
        RiverSystem rivers = context.Environment.PlannedRivers;
        float floodsPerYear = FloodsPerYear;
        int flooded = 0;
        for (int i = 0; rivers != null && i < n; i++)
        {
            if (!rivers.DryBed(i))
                continue;
            age[i] = Principles.Succession.AgeOnRiverBedFloat(age[i], floodsPerYear);
            flooded++;
        }
        Log.Message($"[LivingLandscapes] Stand age on {map}: rotation {rotation:F0} years ({map.Biome.defName}, rainfall {map.TileInfo?.rainfall ?? 0f:F0} mm), " +
                    $"{events} disturbances ({fires} fires) over {horizon:F0} years ({failed} found no ground), fire share {regime.fireShare:0.##}, {painted} cells painted, {flooded} on a river's dry bed; " +
                    $"of {n} cells {water} are water, {standCells} carry a stand, fire can spread on {burnable} of them (#315); fuel {fuelMs} ms, whole layer {watch.ElapsedMilliseconds} ms.");
        return age;
    }

    /// <summary>
    /// R for the tile: the biome's R scaled by fire weather (P22, equation 4): 1 / R ~ fuel(P) x dryness(P), with
    /// fuel = 1 - exp(-P / P0) and dryness = exp(-P / P1), relative to the biome's typical rainfall.
    /// </summary>
    public static float Rotation(DisturbanceRegime regime, float rainfall, StandAgeExtension p)
    {
        float Weather(float rain) => (float)(1.0 / Principles.Succession.Rotation(1, rain, p.fuelRainfall, p.drynessRainfall, 1));
        float tile = Weather(Mathf.Max(rainfall, 1f)), typical = Weather(Mathf.Max(regime.rainfall, 1f));
        // Rainfall is floored at 1 mm above, so both rates are above zero for any real rainfall.
        return regime.years * typical / tile;
    }

    /// <summary>Inverse CDF of the truncated power law P(size > s) ~ s^-beta on [min, max].</summary>
    private static float DrawSize(IntRange range, float beta)
    {
        float a = Mathf.Pow(range.min, -beta), b = Mathf.Pow(range.max, -beta);
        return Mathf.Pow(a - Rand.Value * (a - b), -1f / beta);
    }

    private static float MeanSize(IntRange range, float beta)
    {
        // Sampled once per map; a closed form exists but this stays obviously right for any beta.
        double sum = 0;
        var state = new System.Random(17);
        float a = Mathf.Pow(range.min, -beta), b = Mathf.Pow(range.max, -beta);
        for (int k = 0; k < 4000; k++)
            sum += Mathf.Pow(a - (float)state.NextDouble() * (a - b), -1f / beta);
        return (float)(sum / 4000);
    }

    /// <summary>
    /// The plants that would grow on each cell as fuel, and the rate fire spreads through them (P16,
    /// <see cref="Principles.FireSpread.SpreadRate"/>). For the cell's biome, over its wild plants s with commonality c,
    /// site fit f (the ecology's own response to the cell's water and soil, <see cref="HabitatSampler.Site"/>) and
    /// vanilla flammability F (how readily the plant burns; not its mass):
    /// continuity = the biome's plant density x sum(c f) / sum(c); fuel = sum(c f F) / sum(c f); the moisture of
    /// extinction is the fuel-weighted mix of the plants' classes. Fuel moisture comes from the ground's
    /// (<see cref="Principles.FireSpread.FuelMoisture"/>, a stand-in tracked in #363). The fit to temperature is left out: it
    /// changes little within one map.
    /// </summary>
    private static float[] SpreadRates(Map map, float[] moisture, float[] soil, float[] sun, StandAgeExtension p, out float[] cover)
    {
        int n = moisture.Length;
        var sampler = new HabitatSampler(map, moisture, soil, sun);
        var rate = new float[n];
        cover = new float[n];
        var biomeOf = new BiomeDef[n];
        for (int i = 0; i < n; i++)
            biomeOf[i] = map.terrainGrid.TerrainAt(i).IsWater ? null : map.BiomeAt(map.cellIndices.IndexToCell(i));
        foreach (BiomeDef biome in biomeOf.Where(b => b != null).Distinct().ToList())
        {
            var fit = new float[n];
            var burn = new float[n];
            var limit = new float[n];
            float commonality = 0f;
            foreach (BiomePlantRecord record in biome.wildPlants)
            {
                if (record.plant?.plant == null || record.commonality <= 0f)
                    continue;
                commonality += record.commonality;
                PlantHabitat habitat = PlantHabitat.For(record.plant);
                float flammability = record.plant.GetStatValueAbstract(StatDefOf.Flammability);
                float extinction = habitat.stratum == PlantStratum.Ground ? p.grassExtinction : p.woodyExtinction;
                for (int i = 0; i < n; i++)
                {
                    if (biomeOf[i] != biome)
                        continue;
                    float f = record.commonality * sampler.Site(habitat, i);
                    fit[i] += f;
                    burn[i] += f * flammability;
                    limit[i] += f * flammability * extinction;
                }
            }
            if (commonality <= 0f)
                continue;
            for (int i = 0; i < n; i++)
            {
                if (biomeOf[i] != biome || fit[i] <= 0f)
                    continue;
                cover[i] = biome.plantDensity * fit[i] / commonality;
                if (burn[i] <= 0f)
                    continue;
                double fuelMoisture = Principles.FireSpread.FuelMoisture(moisture[i], p.dryFuelMoisture, p.saturatedFuelMoisture);
                rate[i] = (float)Principles.FireSpread.SpreadRate(burn[i] / fit[i], cover[i], fuelMoisture, limit[i] / burn[i]);
            }
        }
        return rate;
    }

    /// <summary>A start cell for a fire, drawn in proportion to the spread rate; -1 where nothing on the map burns.</summary>
    private static int FireStart(double[] cumulative, double total)
    {
        if (total <= 0)
            return -1;
        // The first cell whose running total passes the draw: a cell with no rate adds nothing and is never the first.
        double draw = Rand.Value * total;
        int low = 0, high = cumulative.Length - 1;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (cumulative[middle] > draw)
                high = middle;
            else
                low = middle + 1;
        }
        return cumulative[low] > draw ? low : -1;
    }

    /// <summary>A start cell for windthrow, weighted by exposure, from a handful of random tries (rule tracked in #363).</summary>
    private static int PickStart(bool[] stand, float[] exposure, int n)
    {
        int best = -1;
        float bestScore = float.MinValue;
        for (int k = 0; k < 8; k++)
        {
            int i = Rand.Range(0, n);
            if (!stand[i])
                continue;
            float score = (exposure?[i] ?? 0f) + Rand.Value * 0.05f;
            if (score > bestScore)
            {
                bestScore = score;
                best = i;
            }
        }
        return best;
    }

    /// <summary>
    /// Grows one patch from <paramref name="start"/> over the cheapest ground (Dijkstra with a random factor per step) until
    /// it reaches <paramref name="size"/> cells or runs out of ground. Fire takes distance / spread rate to cross a cell
    /// and does not enter one where the rate is zero (too wet, or nothing to burn); windthrow spreads evenly. Returns the
    /// cells painted.
    /// </summary>
    private static int Spread(int start, int size, int id, float yearsAgo, bool fire, bool[] stand, float[] rate,
                              StandAgeExtension p, int sizeX, int sizeZ, int[] stamp, float[] age)
    {
        var open = new SortedSet<(float cost, int cell)>();
        var best = new Dictionary<int, float> { [start] = 0f };
        open.Add((0f, start));
        int painted = 0;
        while (open.Count > 0 && painted < size)
        {
            (float cost, int cell) = open.Min;
            open.Remove(open.Min);
            if (stamp[cell] == id)
                continue;
            stamp[cell] = id;
            age[cell] = yearsAgo;
            painted++;
            int x = cell % sizeX, z = cell / sizeX;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0)
                        continue;
                    int nx = x + dx, nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= sizeX || nz >= sizeZ)
                        continue;
                    int next = nz * sizeX + nx;
                    if (!stand[next] || stamp[next] == id)
                        continue;
                    if (fire && rate[next] <= 0f)
                        continue;
                    float step = (dx != 0 && dz != 0 ? 1.41f : 1f) / (fire ? rate[next] : 1f) * p.spreadNoise.RandomInRange;
                    float total = cost + step;
                    if (best.TryGetValue(next, out float known) && known <= total)
                        continue;
                    best[next] = total;
                    open.Add((total, next));
                }
            }
        }
        return painted;
    }
}
