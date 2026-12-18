using System.Collections.Generic;
using System.Linq;
using LivingLandscapes.Environment;
using LivingLandscapes.Geology;
using LivingLandscapes.Layers;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace LivingLandscapes.Climate;

/// <summary>
/// The climate across a mixed-biome map from the tiles around it (#315). A map is one tile wide and its neighbours' centres
/// stand one map width away, so temperature and rainfall change across it along the plane fitted to the neighbours
/// (<see cref="Principles.ClimateField"/>). The plane passes through the tile's own value at the centre, so a map's mean climate
/// stays the tile's: every reader that takes one number per map (lake and river water balance, regimes, flow) is unchanged;
/// only readers that work cell by cell see the slide. Null on a map that is not mixed. Not saved: worked out again from the
/// world grid.
/// </summary>
public static class ClimateSlide
{
    private class Slides
    {
        public float[] Temperature, Rainfall, Moisture;
        public int RainClamped;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Map, Slides> cache = new();

    /// <summary>Degrees each cell differs from the tile's temperature (K), or null on a map that is not mixed.</summary>
    public static float[] Temperature(Map map) => For(map)?.Temperature;

    /// <summary>Rainfall of each cell (mm a year): the tile's plus the slide, never below zero; null on a map that is not mixed.</summary>
    public static float[] Rainfall(Map map) => For(map)?.Rainfall;

    /// <summary>
    /// The moisture rain alone keeps in drained ground on each cell (P25), from the cell's rainfall and its temperature
    /// (the tile's plus the slide), through the one chain <see cref="MoistureWorker.ClimateMoisture"/>; null when not mixed.
    /// </summary>
    public static float[] Moisture(Map map) => For(map)?.Moisture;

    private static Slides For(Map map)
    {
        if (map.GetComponent<MixedBiomeMapComponent>()?.biomeGrid == null || !map.Tile.Valid || map.TileInfo == null)
            return null;
        if (cache.TryGetValue(map, out Slides done))
            return done;

        PlanetTile tile = map.Tile;
        var around = new List<PlanetTile>();
        Find.WorldGrid.GetTileNeighbors(tile, around);
        float[] temperature = Plane(map, around, t => WorldAltitude.TemperatureAt(t, Find.WorldGrid[t]), out var tg);
        float[] rain = Plane(map, around, t => Find.WorldGrid[t].rainfall, out var rg);

        float tileRain = map.TileInfo.rainfall, tileTemperature = WorldAltitude.TemperatureAt(tile, map.TileInfo);
        var rainfall = new float[rain.Length];
        var moisture = new float[rain.Length];
        int clamped = 0;
        MoistureExtension p = EnvironmentLayerDefOf.LL_Moisture.GetModExtension<MoistureExtension>() ?? new MoistureExtension();
        for (int i = 0; i < rain.Length; i++)
        {
            float r = tileRain + rain[i];
            if (r < 0f)
            {
                r = 0f;
                clamped++;
            }
            rainfall[i] = r;
            moisture[i] = MoistureWorker.ClimateMoisture(r, tileTemperature + temperature[i], p);
        }
        var slides = new Slides { Temperature = temperature, Rainfall = rainfall, Moisture = moisture, RainClamped = clamped };
        cache.Add(map, slides);
        Log.Message($"[LivingLandscapes] Climate slide on {map} (#315), from {around.Count} neighbouring tiles: temperature {tg.x:F1} east {tg.z:F1} north K per map width " +
                    $"({temperature.Min():F1} to {temperature.Max():F1} K across the map); rainfall {rg.x:F0} east {rg.z:F0} north mm per map width " +
                    $"({rainfall.Min():F0} to {rainfall.Max():F0} mm, {clamped} cells held at 0); rain-only moisture {moisture.Min():F2} to {moisture.Max():F2}.");
        return slides;
    }

    /// <summary>The change of a value across the map (per cell): the plane through the tile's value at the centre fitted to the neighbours'.</summary>
    private static float[] Plane(Map map, List<PlanetTile> around, System.Func<PlanetTile, float> value, out (double x, double z) gradient)
    {
        PlanetTile tile = map.Tile;
        float here = value(tile);
        var neighbours = new List<(double x, double z, double difference)>();
        foreach (PlanetTile other in around)
        {
            // Heading in degrees clockwise from north; map x is east and z is north.
            float heading = Find.WorldGrid.GetHeadingFromTo(tile, other) * Mathf.Deg2Rad;
            neighbours.Add((Mathf.Sin(heading), Mathf.Cos(heading), value(other) - here));
        }
        gradient = Principles.ClimateField.Gradient(neighbours);
        int sizeX = map.Size.x, sizeZ = map.Size.z;
        var change = new float[sizeX * sizeZ];
        for (int i = 0; i < change.Length; i++)
            change[i] = (float)Principles.ClimateField.Change(gradient, ((i % sizeX) + 0.5) / sizeX - 0.5,   // both in map widths (x): a cell is as long north as east
                                                                ((i / sizeX) + 0.5 - 0.5 * sizeZ) / sizeX);
        return change;
    }
}
