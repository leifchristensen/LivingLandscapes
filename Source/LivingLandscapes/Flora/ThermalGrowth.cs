using RimWorld;
using UnityEngine;
using Verse;

namespace LivingLandscapes.Flora;

/// <summary>
/// A species' yearly growth in the temperatures a place has (P23, #125): g, the mean over the year's twelve months of
/// vanilla's temperature growth factor of the plant. 1 means it grows at its best all year, 0 that it never grows. The
/// map's temperature is the tile's monthly means plus a local offset (K), looked up in a table of quarter-kelvin steps (a
/// few hundred evaluations per species instead of one per cell). Used by the ecology (<see cref="MapComponent_Ecology"/>)
/// and by the biome border (<see cref="Gameplay.Ecotone"/>), so both read the same growth.
/// </summary>
public static class ThermalGrowth
{
    /// <summary>Range of local offsets (K) the table covers.</summary>
    public static readonly FloatRange Span = new FloatRange(-30f, 15f);

    /// <summary>The tile's twelve monthly mean temperatures (C); 15 each where the map has no tile.</summary>
    public static float[] Twelfths(Map map)
    {
        var twelfths = new float[12];
        for (int t = 0; t < 12; t++)
            twelfths[t] = map.Tile.Valid ? GenTemperature.AverageTemperatureAtTileForTwelfth(map.Tile, (Twelfth)t) : 15f;
        return twelfths;
    }

    /// <summary>g of a species at one local offset (K).</summary>
    public static float At(ThingDef def, float[] twelfths, float offset)
    {
        float sum = 0f;
        foreach (float temperature in twelfths)
            sum += PlantUtility.GrowthRateFactorFor_Temperature(def, temperature + offset);
        return sum / 12f;
    }

    /// <summary>g by offset in steps of a quarter kelvin over <see cref="Span"/>.</summary>
    public static float[] Table(ThingDef def, float[] twelfths)
    {
        var table = new float[(int)((Span.max - Span.min) * 4f) + 1];
        for (int k = 0; k < table.Length; k++)
            table[k] = At(def, twelfths, Span.min + k / 4f);
        return table;
    }

    /// <summary>g from a <see cref="Table"/> at an offset (nearest step, clamped to the span).</summary>
    public static float Lookup(float[] table, float offset)
        => table[Mathf.Clamp(Mathf.RoundToInt((offset - Span.min) * 4f), 0, table.Length - 1)];
}
