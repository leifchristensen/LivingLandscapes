using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace LivingLandscapes.Geology;

/// <summary>
/// The chance that a river mouth without the world map's River Delta mark gets a delta (issue #274; owner 2026-12-29, "Draw by
/// real-world odds"): the published odds of <see cref="Principles.MouthAndShore.DeltaChance"/> for this river and the waves this
/// mouth's open water allows. A tracked rule (issue 455): the world has no wind or tide of its own, so one of each stands for
/// every mouth. Set per feature type in XML (<see cref="FeatureAnchor.mouthOdds"/>).
/// </summary>
public class RiverMouthOdds
{
    /// <summary>Wind over the sea (m / s), the same for the whole world. About the mean over the oceans; from memory, not a checked source.</summary>
    public float windSpeed = 7f;

    /// <summary>Tidal range (m), the same for the whole world: a plain assumption.</summary>
    public float tidalRange = 1f;

    /// <summary>Directions in which open water is followed from the mouth.</summary>
    public int directions = 24;

    /// <summary>Open water is followed at most this many world tiles (a limit on the work: waves hardly grow beyond it).</summary>
    public int farthestTiles = 50;

    /// <summary>The sea, open or frozen; not a lake.</summary>
    public static bool IsSea(Tile tile) => tile.PrimaryBiome == BiomeDefOf.Ocean || tile.PrimaryBiome == BiomeDefOf.SeaIce;

    /// <summary>
    /// Mean wave height (m) at a mouth on <paramref name="tile"/>: the waves of each direction from its open water, their energy
    /// (height squared) averaged over all directions, land counting as none. False where no neighbour is sea.
    /// </summary>
    public bool TryWaveHeight(PlanetTile tile, float tileSpacingMetres, out float height)
    {
        height = 0f;
        WorldGrid grid = Find.WorldGrid;
        var around = new List<PlanetTile>();
        grid.GetTileNeighbors(tile, around);
        if (directions <= 0 || !around.Exists(n => IsSea(grid[n])))
            return false;
        Vector3 up = grid.GetTileCenter(tile).normalized;
        Vector3 east = Vector3.Cross(up, Mathf.Abs(up.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        Vector3 north = Vector3.Cross(east, up);
        float step = Vector3.Angle(up, grid.GetTileCenter(around[0])) * Mathf.Deg2Rad;
        double energy = 0;
        for (int d = 0; d < directions; d++)
        {
            float bearing = 2f * Mathf.PI * d / directions;
            Vector3 ahead = Mathf.Cos(bearing) * north + Mathf.Sin(bearing) * east;
            double wave = Principles.MouthAndShore.WindWaveHeight(windSpeed, OpenTiles(grid, tile, up, ahead, step) * tileSpacingMetres);
            energy += wave * wave;
        }
        height = (float)System.Math.Sqrt(energy / directions);
        return true;
    }

    /// <summary>How many sea tiles lie one after another from <paramref name="from"/> along the great circle leaving it in direction <paramref name="ahead"/>.</summary>
    private int OpenTiles(WorldGrid grid, PlanetTile from, Vector3 up, Vector3 ahead, float step)
    {
        var around = new List<PlanetTile>();
        PlanetTile here = from;
        for (int k = 1; k <= farthestTiles; k++)
        {
            Vector3 target = Mathf.Cos(k * step) * up + Mathf.Sin(k * step) * ahead;
            around.Clear();
            grid.GetTileNeighbors(here, around);
            float nearest = float.NegativeInfinity;
            foreach (PlanetTile n in around)
            {
                float close = Vector3.Dot(grid.GetTileCenter(n).normalized, target);
                if (close <= nearest)
                    continue;
                nearest = close;
                here = n;
            }
            if (!IsSea(grid[here]))
                return k - 1;
        }
        return farthestTiles;
    }

    /// <summary>
    /// The published chance for a river of real width <paramref name="realWidth"/> (m) on its graded <paramref name="slope"/>. Its
    /// sediment is what the map's own budget gives a graded river, in m^3 of solids per second.
    /// </summary>
    public float Chance(float realWidth, float slope, float waveHeight, SedimentSettings p)
    {
        double water = Principles.HydraulicGeometry.RealDischargeForWidth(realWidth);
        double units = Principles.SedimentTransport.GradedEntryLoad(p.capacityPerPower, water * p.dischargePerCubicMetre, slope, p.entryGrade);
        // One second of a budget unit as solids without pores on one square metre: m^3 of solids per second.
        double solids = units * Principles.SedimentBudget.MetresPerBudgetUnit(p.transportEfficiency, 1.0, 1.0 / Principles.SedimentBudget.SecondsPerYear,
            p.capacityPerPower, p.dischargePerCubicMetre, 0.0, 1.0);
        return (float)Principles.MouthAndShore.DeltaChance(water, solids, waveHeight, tidalRange);
    }

    /// <summary>One draw between 0 and 1 for this tile and type, always the same in the same world. Takes nothing from other draws.</summary>
    public static float Draw(PlanetTile tile, FeatureTypeDef type)
    {
        Rand.PushState(Gen.HashCombineInt(Gen.HashCombineInt(Gen.HashCombineInt(Find.World.info.Seed, tile.tileId), type.shortHash), DrawSalt));
        float draw = Rand.Value;
        Rand.PopState();
        return draw;
    }

    /// <summary>Keeps this draw apart from the type's other draws on the same tile.</summary>
    private const int DrawSalt = 455;
}
