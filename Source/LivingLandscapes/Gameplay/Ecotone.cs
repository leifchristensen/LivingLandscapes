using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using LivingLandscapes.Climate;
using LivingLandscapes.Environment;
using LivingLandscapes.Flora;
using LivingLandscapes.Geology;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace LivingLandscapes.Gameplay;

/// <summary>Tuning of <see cref="Ecotone"/>, set on the MixedBiome tile mutator in XML.</summary>
public class EcotoneExtension : DefModExtension
{
    /// <summary>
    /// Stand-in (rule tracked in the issue for seed establishment): the wavelength of the patch field that decides, cell by
    /// cell, which community establishes, in correlation lengths (the seed spread sigma). A drawn shape until
    /// establishment is modelled.
    /// </summary>
    public float patchWavelengthPerSigma = 4f;

    /// <summary>The least seed spread (cells) the zone is smoothed with: the map's own resolution, one cell.</summary>
    public float minSigma = 1f;
}

/// <summary>
/// Biome transitions (#315, G4). Vanilla's mixed-biome tile splits the map along a displaced line: one biome on one side,
/// the other on the other. Here the line is only where the two biomes fit equally; on every cell the biome whose wild
/// plants grow better there (<see cref="ThermalGrowth"/>, at the cell's local temperature from the ground height) takes the
/// larger share of it (<see cref="Principles.NicheResponse.CompetitiveShare"/>), the share is spread by how far seeds
/// travel (a Gaussian of the plants' own dispersal sigma), and a patch field of that scale decides cell by cell, so the
/// biomes interleave where neither is clearly better and one takes over where it is. The width of the zone is not set
/// anywhere: it follows from how fast the fit changes and how far seeds travel.
/// Runs after the ground height exists and before the terrain is laid (the first reader of the biome of a cell).
/// </summary>
public static class Ecotone
{
    public static void Decide(Map map, EcotoneExtension p, float[] landform)
    {
        var mixed = map.GetComponent<MixedBiomeMapComponent>();
        bool[] line = mixed?.biomeGrid;
        BiomeDef secondary = mixed?.secondaryBiome;
        if (line == null || secondary == null || landform == null || landform.Length != line.Length)
            return;
        var watch = Stopwatch.StartNew();
        int sizeX = map.Size.x, sizeZ = map.Size.z, n = line.Length;

        // Local temperature: the lapse rate on the cell's height above the map's mean, as the plants will see it, and the
        // slide toward the neighbouring tiles' climate (TemperatureSlide; the ecology reads the same slide).
        float mean = landform.Average();
        float[] offset = MapComponent_LocalClimate.HeightPart(landform, mean, LocalClimateDef.Current);
        float[] slide = TemperatureSlide(map);
        if (slide != null)
            for (int i = 0; i < n; i++)
                offset[i] += slide[i];
        float[] twelfths = ThermalGrowth.Twelfths(map);
        float[] primaryFit = BestGrowth(map.Biome, twelfths, offset);
        float[] secondaryFit = BestGrowth(secondary, twelfths, offset);

        // Seed spread of the two communities' plants.
        List<float> sigmas = map.Biome.wildPlants.Concat(secondary.wildPlants).Select(r => r.plant).Distinct()
            .Select(def => PlantHabitat.For(def).ClusterSigma(def)).Where(s => s > 0f).ToList();
        float sigma = Mathf.Max(p.minSigma, sigmas.Count == 0 ? 0f : sigmas.Average());

        // The share of each cell that goes to the secondary community. Where neither community grows there is nothing to
        // compare: vanilla's line stands (tracked rule).
        double exponent = PlantEcologyDef.Current.fitnessExponent;
        var share = new float[n];
        int ties = 0;
        for (int i = 0; i < n; i++)
        {
            double s = Principles.NicheResponse.CompetitiveShare(primaryFit[i], secondaryFit[i], exponent);
            if (double.IsNaN(s))
            {
                s = line[i] ? 1.0 : 0.0;
                ties++;
            }
            share[i] = (float)s;
        }

        // Seeds travel: a cell sees the share of the ground around it.
        float[] spread = GridMath.Blur(share, sizeX, sizeZ, sigma);

        // Establishment luck: a patch field of the seed spread's scale; a cell holds the secondary community where its
        // spread share exceeds the field.
        var field = new Perlin(1.0 / (p.patchWavelengthPerSigma * sigma), 2.0, 0.5, 3, Rand.Int, QualityMode.Medium);
        var result = new bool[n];
        int changed = 0, secondaryCells = 0;
        for (int i = 0; i < n; i++)
        {
            float threshold = 0.5f + 0.5f * Mathf.Clamp((float)field.GetValue(i % sizeX, 0.0, i / sizeX), -1f, 1f);
            result[i] = spread[i] > threshold;
            if (result[i] != line[i])
                changed++;
            if (result[i])
                secondaryCells++;
        }
        mixed.biomeGrid = result;
        watch.Stop();
        Log.Message($"[LivingLandscapes] Biome border on {map} (#315): {map.Biome.defName} / {secondary.defName}, seed spread sigma {sigma:F1} cells from {sigmas.Count} clustering species, " +
                    $"{ties} cells with no fit for either (vanilla's line stands), {changed} of {n} cells differ from vanilla's line, {secondaryCells} cells to {secondary.defName}, " +
                    $"fit range {Range(primaryFit)} / {Range(secondaryFit)}; {watch.ElapsedMilliseconds} ms.");
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Map, float[]> slides = new();

    /// <summary>
    /// Degrees each cell of a mixed-biome map differs from the tile's temperature because of the tiles around it (K), or
    /// null on a map that is not mixed. The plane of <see cref="Principles.ClimateField"/> fitted to the neighbouring
    /// tiles' annual temperatures (ours, after the lapse rate), read at the cell's distance from the map centre in map
    /// widths: a map is one tile wide, so its neighbours' centres are one map width away in the bearings the world grid
    /// gives. Not saved; worked out again from the world. Plants read it too (<see cref="MapComponent_Ecology"/>), weather
    /// and pawns keep the tile's own temperature.
    /// </summary>
    public static float[] TemperatureSlide(Map map)
    {
        if (map.GetComponent<MixedBiomeMapComponent>()?.biomeGrid == null || !map.Tile.Valid)
            return null;
        if (slides.TryGetValue(map, out float[] cached))
            return cached;
        PlanetTile tile = map.Tile;
        float here = WorldAltitude.TemperatureAt(tile, Find.WorldGrid[tile]);
        var around = new List<PlanetTile>();
        Find.WorldGrid.GetTileNeighbors(tile, around);
        var neighbours = new List<(double x, double z, double difference)>();
        foreach (PlanetTile other in around)
        {
            // Heading in degrees clockwise from north; map x is east and z is north.
            float heading = Find.WorldGrid.GetHeadingFromTo(tile, other) * Mathf.Deg2Rad;
            neighbours.Add((Mathf.Sin(heading), Mathf.Cos(heading), WorldAltitude.TemperatureAt(other, Find.WorldGrid[other]) - here));
        }
        (double x, double z) gradient = Principles.ClimateField.Gradient(neighbours);
        int sizeX = map.Size.x, sizeZ = map.Size.z;
        var slide = new float[sizeX * sizeZ];
        for (int i = 0; i < slide.Length; i++)
            slide[i] = (float)Principles.ClimateField.Change(gradient, ((i % sizeX) + 0.5) / sizeX - 0.5, ((i / sizeX) + 0.5) / sizeX - 0.5);
        slides.Add(map, slide);
        Log.Message($"[LivingLandscapes] Temperature slide on {map} (#315): gradient {gradient.x:F1} east, {gradient.z:F1} north K per map width from {neighbours.Count} neighbouring tiles; " +
                    $"cells differ from the tile's temperature by {slide.Min():F1} to {slide.Max():F1} K.");
        return slide;
    }

    /// <summary>The best yearly growth among a biome's wild plants on each cell, at the cells' local temperature offsets.</summary>
    private static float[] BestGrowth(BiomeDef biome, float[] twelfths, float[] offset)
    {
        var best = new float[offset.Length];
        foreach (ThingDef plant in biome.wildPlants.Select(r => r.plant).Distinct())
        {
            float[] table = ThermalGrowth.Table(plant, twelfths);
            for (int i = 0; i < best.Length; i++)
                best[i] = Mathf.Max(best[i], ThermalGrowth.Lookup(table, offset[i]));
        }
        return best;
    }

    private static string Range(float[] values)
        => $"{values.Min():F2}-{values.Max():F2}";
}
