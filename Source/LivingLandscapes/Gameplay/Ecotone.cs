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
    /// Stand-in (rule tracked in #356, to be replaced by seed establishment): the wavelength of the patch field that decides, cell by
    /// cell, which community establishes, in correlation lengths (the seed spread sigma). A drawn shape until
    /// establishment is modelled.
    /// </summary>
    public float patchWavelengthPerSigma = 4f;

    /// <summary>The least seed spread (cells) the zone is smoothed with: the map's own resolution, one cell.</summary>
    public float minSigma = 1f;
}

/// <summary>
/// Biome transitions (#315, G4). Vanilla's mixed-biome tile splits the map along a displaced line through its centre. Here
/// each cell goes to the biome the game's own biome law scores higher at the cell's climate (<see cref="Score"/>): the
/// climate changes across the map toward the neighbouring tiles' (<see cref="ClimateSlide"/>) and with the ground height,
/// so the border lies where the climate crosses from one biome's to the other's. The result is spread by how far seeds
/// travel (a Gaussian of the plants' own dispersal sigma) and a patch field of that scale decides cell by cell, so the
/// biomes interleave near the crossing and one holds the ground away from it. No width is set anywhere.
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
        // slide toward the neighbouring tiles' climate (ClimateSlide; the ecology reads the same slide).
        float mean = landform.Average();
        float[] offset = MapComponent_LocalClimate.HeightPart(landform, mean, LocalClimateDef.Current);
        float[] slide = ClimateSlide.Temperature(map);
        if (slide != null)
            for (int i = 0; i < n; i++)
                offset[i] += slide[i];
        float[] rainfall = ClimateSlide.Rainfall(map);
        Score(map, secondary, offset, rainfall, out float[] primaryFit, out float[] secondaryFit);
        if (primaryFit == null)
            return;

        // A biome law that does not answer to the cell's climate (a world mod that scores from its own climate model by
        // tile, such as Realistic Planets 2) gives the same two scores on every cell: there is no border to find, and
        // vanilla's line stands (rule tracked in #357).
        if (primaryFit.Min() == primaryFit.Max() && secondaryFit.Min() == secondaryFit.Max())
        {
            Log.Message($"[LivingLandscapes] Biome border on {map} (#315): {map.Biome.defName} / {secondary.defName} score the same on every cell " +
                        $"({primaryFit[0]:F1} / {secondaryFit[0]:F1}): the biome scores do not read the cell's climate, vanilla's line stands.");
            return;
        }

        // Seed spread of the two communities' plants.
        List<float> sigmas = map.Biome.wildPlants.Concat(secondary.wildPlants).Select(r => r.plant).Distinct()
            .Select(def => PlantHabitat.For(def).ClusterSigma(def)).Where(s => s > 0f).ToList();
        float sigma = Mathf.Max(p.minSigma, sigmas.Count == 0 ? 0f : sigmas.Average());

        // The cell goes to the biome that scores higher at its climate. Equal scores leave nothing to compare: vanilla's
        // line stands (rule tracked in #357).
        var share = new float[n];
        int ties = 0;
        for (int i = 0; i < n; i++)
        {
            if (primaryFit[i] == secondaryFit[i])
            {
                share[i] = line[i] ? 1f : 0f;
                ties++;
            }
            else
                share[i] = secondaryFit[i] > primaryFit[i] ? 1f : 0f;
        }

        // Seeds travel: a cell sees the share of the ground around it.
        float[] spread = GridMath.Blur(share, sizeX, sizeZ, sigma);

        // Establishment luck: a patch field of the seed spread's scale; a cell holds the secondary community where its
        // spread share exceeds the field.
        var field = new Perlin(1.0 / (p.patchWavelengthPerSigma * sigma), 2.0, 0.5, 3, Rand.Int, QualityMode.Medium);
        var result = new bool[n];
        int changed = 0, secondaryCells = 0;
        double sumX = 0, sumZ = 0;
        for (int i = 0; i < n; i++)
        {
            float threshold = 0.5f + 0.5f * Mathf.Clamp((float)field.GetValue(i % sizeX, 0.0, i / sizeX), -1f, 1f);
            result[i] = spread[i] > threshold;
            if (result[i] != line[i])
                changed++;
            if (result[i])
            {
                secondaryCells++;
                sumX += (i % sizeX + 0.5) / sizeX - 0.5;
                sumZ += (i / sizeX + 0.5 - 0.5 * sizeZ) / sizeX;
            }
        }
        mixed.biomeGrid = result;
        watch.Stop();
        Log.Message($"[LivingLandscapes] Biome border on {map} (#315): {map.Biome.defName} / {secondary.defName}, seed spread sigma {sigma:F1} cells from {sigmas.Count} clustering species, " +
                    $"{ties} cells with equal scores (vanilla's line stands), {changed} of {n} cells differ from vanilla's line, {secondaryCells} cells to {secondary.defName}, " +
                    $"score range {Range(primaryFit)} / {Range(secondaryFit)}; the secondary cells' centre lies {(secondaryCells > 0 ? sumX / secondaryCells : 0):F2} east, {(secondaryCells > 0 ? sumZ / secondaryCells : 0):F2} north of the map centre (map widths); {watch.ElapsedMilliseconds} ms.");
    }

    /// <summary>
    /// The two biomes' scores on every cell: the game's own law for which biome a climate holds
    /// (<see cref="BiomeWorker.GetScore"/>, which world generation maximises to give each tile its biome; a modded biome
    /// brings its own), read at the cell's climate: the tile's temperature plus the cell's offset (ground height and the
    /// slide toward the neighbouring tiles) and the cell's rainfall. The worker reads a tile, so the map's tile holds the
    /// cell's climate for the call and gets its own back straight after.
    /// </summary>
    private static void Score(Map map, BiomeDef secondary, float[] offset, float[] rainfall, out float[] primary, out float[] other)
    {
        Tile tile = map.TileInfo;
        PlanetTile planetTile = map.Tile;
        primary = other = null;
        if (tile == null)
            return;
        float temperature = tile.temperature, rain = tile.rainfall;
        primary = new float[offset.Length];
        other = new float[offset.Length];
        try
        {
            for (int i = 0; i < offset.Length; i++)
            {
                tile.temperature = temperature + offset[i];
                tile.rainfall = rainfall?[i] ?? rain;
                primary[i] = map.Biome.Worker.GetScore(map.Biome, tile, planetTile);
                other[i] = secondary.Worker.GetScore(secondary, tile, planetTile);
            }
        }
        finally
        {
            tile.temperature = temperature;
            tile.rainfall = rain;
        }
    }

    private static string Range(float[] values)
        => $"{values.Min():F1} to {values.Max():F1}";
}
