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
        // slide toward the neighbouring tiles' climate (ClimateSlide; the ecology reads the same slide).
        float mean = landform.Average();
        float[] offset = MapComponent_LocalClimate.HeightPart(landform, mean, LocalClimateDef.Current);
        float[] slide = ClimateSlide.Temperature(map);
        if (slide != null)
            for (int i = 0; i < n; i++)
                offset[i] += slide[i];
        float[] twelfths = ThermalGrowth.Twelfths(map);
        float[] moisture = ClimateSlide.Moisture(map);   // the water rain alone keeps in the cell's ground, from its slid rainfall
        float[] primaryFit = BestFit(map.Biome, twelfths, offset, moisture);
        float[] secondaryFit = BestFit(secondary, twelfths, offset, moisture);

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
                sumZ += (i / sizeX + 0.5) / sizeX - 0.5;
            }
        }
        mixed.biomeGrid = result;
        watch.Stop();
        Log.Message($"[LivingLandscapes] Biome border on {map} (#315): {map.Biome.defName} / {secondary.defName}, seed spread sigma {sigma:F1} cells from {sigmas.Count} clustering species, " +
                    $"{ties} cells with no fit for either (vanilla's line stands), {changed} of {n} cells differ from vanilla's line, {secondaryCells} cells to {secondary.defName}, " +
                    $"fit range {Range(primaryFit)} / {Range(secondaryFit)}; the secondary cells' centre lies {(secondaryCells > 0 ? sumX / secondaryCells : 0):F2} east, {(secondaryCells > 0 ? sumZ / secondaryCells : 0):F2} north of the map centre (map widths); {watch.ElapsedMilliseconds} ms.");
    }

    /// <summary>
    /// The best fit among a biome's wild plants on each cell: yearly growth at the cell's temperature times the plant's
    /// response to the water the cell's rain keeps in drained ground (the fundamental response, which rises to the plant's
    /// optimum and stays: wetter never fits worse; P15), the same product the ecology takes of its axes. Topographic
    /// wetness and nearness to open water are left out: they vary inside a community, not between two.
    /// </summary>
    private static float[] BestFit(BiomeDef biome, float[] twelfths, float[] offset, float[] moisture)
    {
        var best = new float[offset.Length];
        foreach (ThingDef plant in biome.wildPlants.Select(r => r.plant).Distinct())
        {
            float[] table = ThermalGrowth.Table(plant, twelfths);
            HabitatCurve water = PlantHabitat.For(plant).water;
            for (int i = 0; i < best.Length; i++)
            {
                float fit = ThermalGrowth.Lookup(table, offset[i]);
                if (water != null && moisture != null)
                    fit *= water.ResponseUpTo(moisture[i]);
                best[i] = Mathf.Max(best[i], fit);
            }
        }
        return best;
    }

    private static string Range(float[] values)
        => $"{values.Min():F2}-{values.Max():F2}";
}
