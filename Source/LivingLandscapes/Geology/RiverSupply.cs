using System;
using System.Collections.Generic;

namespace LivingLandscapes.Geology;

/// <summary>What is not read from the world about the land upstream, for the mud a river brings (<see cref="Principles.SedimentTransport.CatchmentSedimentLoad"/>).</summary>
public class RiverSupplySettings
{
    /// <summary>
    /// How easily the rock of a catchment gives off sediment: 0.5 hard granite, 1 a mixture of hard and soft rock, 2 mostly sedimentary
    /// rock, 3 loess or crushed rock. 1: a world tile holds two or three rock types of any hardness, and a catchment holds many tiles.
    /// </summary>
    public float rockFactor = 1f;

    /// <summary>What people do to the sediment of a catchment: 1 where few live, 0.3 behind many dams and guarded soils, 2 to 8 on bared land.</summary>
    public float peopleFactor = 1f;

    /// <summary>The share of the sediment that lakes and reservoirs upstream hold back.</summary>
    public float heldByLakes;
}

/// <summary>
/// An estimate of what the world tile a river comes from passes on to this map (owner 2026-12-31): the slope the river runs on
/// there, which sets the sand it carries, the ground that gives the sand and gravel their sizes, and the mud its whole catchment washes
/// in. Game-free; <see cref="WorldContext"/> reads the tiles.
/// </summary>
public class RiverSupply
{
    /// <summary>The river's fall through the upstream tile (m per m), or 0 where the world map gives it none: it then runs on its own graded slope.</summary>
    public float Slope;

    /// <summary>The slope of the hillsides of the upstream tile (m per m), and the mean strength of its rock (0..1).</summary>
    public float LandSlope, Rock;

    /// <summary>Median size (m) of the river's gravel, from all the land upstream (<see cref="RiverGravelSettings"/>).</summary>
    public float Gravel;

    /// <summary>Mud in the river's water, by volume.</summary>
    public float MudShare;

    /// <summary>What the mud was worked out from, for the log: land draining to the upstream tile (km2), its height above that tile (km), its mean temperature (C) and its water (km3 a year).</summary>
    public float Area, Relief, Temperature, Water;

    /// <param name="fall">How far the river's tiles fall over <paramref name="distance"/> (m).</param>
    /// <param name="leastFall">The fall the world's height model gives every river whatever its ground (m): no more than that says nothing about the land.</param>
    public static float SlopeOf(float fall, float leastFall, float distance) => fall > leastFall && distance > 0f ? fall / distance : 0f;

    /// <summary>Every tile that drains to <paramref name="outlet"/>, itself first. Tiles beyond <paramref name="without"/> (the map's own tile) are left out.</summary>
    /// <param name="downstream">The tile each tile drains to; -1 for none.</param>
    public static List<int> Catchment(int[] downstream, int outlet, int without) => Catchment(downstream, outlet, without, out _);

    /// <summary>The same, with how many tiles above the outlet each lies (<paramref name="steps"/>).</summary>
    public static List<int> Catchment(int[] downstream, int outlet, int without, out List<int> steps)
    {
        var donors = new Dictionary<int, List<int>>();
        for (int i = 0; i < downstream.Length; i++)
        {
            if (downstream[i] < 0 || i == without)
                continue;
            if (!donors.TryGetValue(downstream[i], out List<int> list))
                donors[downstream[i]] = list = new List<int>();
            list.Add(i);
        }
        var tiles = new List<int> { outlet };
        steps = new List<int> { 0 };
        var seen = new HashSet<int> { outlet };
        for (int k = 0; k < tiles.Count; k++)
        {
            if (!donors.TryGetValue(tiles[k], out List<int> list))
                continue;
            foreach (int i in list)
            {
                if (!seen.Add(i))
                    continue;
                tiles.Add(i);
                steps.Add(steps[k] + 1);
            }
        }
        return tiles;
    }

    /// <summary>
    /// The same drainage where the water that ends in a lake goes on to where the lake spills: a lake tile that drains nowhere
    /// (<paramref name="lake"/>, -1 off lakes) drains to the lake's <paramref name="target"/> tile, if it has one.
    /// </summary>
    public static int[] ThroughLakes(int[] downstream, int[] lake, Dictionary<int, int> target)
    {
        var joined = (int[])downstream.Clone();
        for (int i = 0; i < joined.Length && i < lake.Length; i++)
        {
            if (joined[i] < 0 && lake[i] >= 0 && target.TryGetValue(lake[i], out int to))
                joined[i] = to;
        }
        return joined;
    }

    /// <summary>Mud in the water of a river, by volume, from what its catchment washes in over the years (<see cref="Principles.SedimentTransport.CatchmentSedimentLoad"/>).</summary>
    public void SetMud(RiverSupplySettings settings)
    {
        double load = Principles.SedimentTransport.CatchmentSedimentLoad(Water, Area, Relief, Temperature,
            settings.rockFactor * (1f - settings.heldByLakes) * settings.peopleFactor);
        MudShare = (float)Principles.SedimentTransport.ShareOfWater(load, Water);
    }
}
