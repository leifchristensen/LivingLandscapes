using HarmonyLib;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace LivingLandscapes.Compatibility;

/// <summary>
/// What Realistic Planets 2 (a supported, optional mod) works out about the shape of the land round a world tile: whether
/// the tile lies on a divide between two river systems, which way that divide runs, and how rough the country is. Read by
/// reflection, like <see cref="RealisticPlanets2Rivers"/>; every reader says "not available" when the mod, a field or the
/// data is missing (most of these arrays are recomputed after a save is loaded, so they can be absent for a while).
/// Report only today: nothing in map generation reads it yet (issue 401).
/// </summary>
public static class RealisticPlanets2Terrain
{
    public struct TileReading
    {
        /// <summary>The tile lies on a divide between river systems.</summary>
        public bool onDivide;

        /// <summary>The mod's rank of the divide (0 none; higher is a more important divide).</summary>
        public int divideRank;

        /// <summary>Across the divide, as a map heading (x east, y north); zero when the mod gives none.</summary>
        public Vector2 acrossDivide;

        /// <summary>The tile drains to no sea, by the mod's reckoning.</summary>
        public bool closedBasin;

        /// <summary>The mod's own measures, in its units (metres for relief and prominence).</summary>
        public float relief, prominence, steepness, ruggedness;

        /// <summary>How many of the world's tiles the mod puts on a divide, and how many tiles it has (sea included).</summary>
        public int worldDivideTiles, worldTiles;
    }

    /// <summary>The mod's reading for a tile, or null when it is not available.</summary>
    public static TileReading? At(PlanetTile tile)
    {
        if (!RealisticPlanets2Rivers.Loaded || !tile.Valid)
            return null;
        object climate = RealisticPlanets2Rivers.Climate();
        if (climate == null)
            return null;
        int i = tile.tileId;
        bool[] onDivide = Array<bool[]>(climate, "IsRidgeTile");
        float[] relief = Array<float[]>(climate, "Relief");
        if (onDivide == null || relief == null || i >= onDivide.Length || i >= relief.Length)
            return null;
        var reading = new TileReading { onDivide = onDivide[i], relief = relief[i] };
        reading.worldTiles = onDivide.Length;
        foreach (bool divide in onDivide)
        {
            if (divide)
                reading.worldDivideTiles++;
        }
        if (Array<byte[]>(climate, "RidgeTier") is { } rank && i < rank.Length)
            reading.divideRank = rank[i];
        if (Array<bool[]>(climate, "EndorheicMask") is { } closed && i < closed.Length)
            reading.closedBasin = closed[i];
        if (Array<float[]>(climate, "Prominence") is { } prominence && i < prominence.Length)
            reading.prominence = prominence[i];
        if (Array<float[]>(climate, "Steepness") is { } steepness && i < steepness.Length)
            reading.steepness = steepness[i];
        if (Array<float[]>(climate, "Ruggedness") is { } ruggedness && i < ruggedness.Length)
            reading.ruggedness = ruggedness[i];
        if (Array<Vector3[]>(climate, "RidgeNormal") is { } normal && i < normal.Length && normal[i] != Vector3.zero)
        {
            // The mod's direction is in world space; a map heading is the compass heading from the tile's centre along it.
            Vector3 centre = Find.WorldGrid.GetTileCenter(tile);
            reading.acrossDivide = Geology.WorldContext.Heading(Find.WorldGrid.GetHeadingFromTo(centre, centre + normal[i]));
        }
        return reading;
    }

    private static T Array<T>(object climate, string name) where T : class
        => AccessTools.Field(climate.GetType(), name)?.GetValue(climate) as T;
}
