using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// What the banks of a river withstand before the water moves them, by the ground they are made of (issue 390, owner 2026-12-31: "Adopt, by local
/// ground"). A river widens until its water just presses them to that limit (<see cref="Principles.BankLimitedRiver"/>): strong banks make it narrow and
/// deep, weak ones wide and shallow. Where its gravel bed withstands more than its banks, the bed holds it (<see cref="ChannelGeometry.BedStress"/>);
/// from about 18 mm gravel up that is so for most rivers between soil or sand. Hard rock and tree roots have measured laws of their own
/// (<see cref="Principles.HydraulicGeometry"/>).
/// Set in XML on the LL_Landform layer.
/// </summary>
public class BankStrengthSettings
{
    /// <summary>
    /// Critical stress (Pa) of soil: the mod's value for cohesive ground (<see cref="Principles.BankStress.SoilResistance"/>). Rivers are planned on
    /// it, before the ground beside them is known; soft rock counts as soil, since studies found no narrowing in it. 0 turns the law off: width
    /// and depth then follow from the flow alone, and every river falls at one slope.
    /// </summary>
    public float soil = (float)Principles.BankStress.SoilResistance;

    /// <summary>
    /// Critical stress (Pa) of the sand and mud a river lays: 8, the value Dunne and Jerolmack (2020) use for every river with a fine bed. Loose
    /// sand alone would withstand 0.3, but real sandy banks are held by the mud and damp in them.
    /// </summary>
    public float sandAndMud = 8f;

    /// <summary>How deep tree roots hold a bank (m): <see cref="Principles.HydraulicGeometry.TreeRootDepth"/>.</summary>
    public float rootDepth = (float)Principles.HydraulicGeometry.TreeRootDepth;

    /// <summary>
    /// Share of a river's bed that is bare hard rock, along its middle for as long as it is wide: where the bed lies in the rock and the river has laid
    /// less on it than one layer of its gravel. Before anything is laid (<paramref name="laid"/> null) the bed is the gravel one the river is planned on.
    /// </summary>
    /// <param name="grain">The gravel of this map's rivers (m).</param>
    public static float BareBed(float[] ground, float level, float depth, int c, Vector2 direction, float width, bool[] hardRock, float[] looseGround,
        float[] laid, float grain, int sizeX, int sizeZ)
    {
        if (hardRock == null || looseGround == null || laid == null || depth <= 0f || grain <= 0f)
            return 0f;
        var middle = new Vector2(c % sizeX + 0.5f, c / sizeX + 0.5f);
        int along = direction == Vector2.zero ? 0 : Mathf.FloorToInt(width * 0.5f), counted = 0;
        float bare = 0f;
        for (int t = -along; t <= along; t++)
        {
            Vector2 v = middle + direction * t;
            int x = Mathf.FloorToInt(v.x), z = Mathf.FloorToInt(v.y);
            if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ)
                continue;
            int i = z * sizeX + x;
            counted++;
            // The bed stands this far below the ground; loose ground thicker than that leaves no rock in it.
            if (hardRock[i] && looseGround[i] - laid[i] < ground[i] - level + depth)
                bare += 1f - Mathf.Clamp01(laid[i] / grain);
        }
        return counted == 0 ? 0f : bare / counted;
    }

    /// <summary>
    /// Critical stress (Pa) of a river's own deposits by their mean grain index, from sand and mud (<paramref name="sandIndex"/> and below) to gravel,
    /// which withstands <paramref name="gravel"/> (Pa).
    /// </summary>
    public float OfDeposit(float grain, float sandIndex, float gravelIndex, float gravel)
    {
        return Principles.PrincipleMath.LerpClampedFloat(sandAndMud, gravel, gravelIndex <= sandIndex ? 0f : (grain - sandIndex) / (gravelIndex - sandIndex));
    }

    /// <summary>
    /// Share of the two banks, from the bed to the water's level, that is hard rock, along a stretch as long as the river is wide.
    /// A bank beyond the map is not counted. <paramref name="strength"/>: what the rest of the banks withstands (Pa), the mean over it of the river's own
    /// deposits (<paramref name="laid"/>, m thick, and <paramref name="laidGrain"/>, thickness times grain index), which lie on top, and the soil under them.
    /// </summary>
    /// <param name="gravel">What the gravel of this map's rivers withstands (Pa; <see cref="ChannelGeometry.GravelStress"/>).</param>
    public float RockShare(float[] ground, float level, float depth, int c, Vector2 direction, float width, bool[] hardRock, float[] looseGround,
        float[] laid, float[] laidGrain, List<GrainClass> grains, float gravel, int sizeX, int sizeZ, out float strength)
    {
        strength = soil;
        if (hardRock == null || looseGround == null || direction == Vector2.zero || depth <= 0f)
            return 0f;
        var across = new Vector2(-direction.y, direction.x);
        var middle = new Vector2(c % sizeX + 0.5f, c / sizeX + 0.5f);
        int along = Mathf.FloorToInt(width * 0.5f), counted = 0;
        float rock = 0f, held = 0f, gravelIndex = 0f, sandIndex = 0f;
        foreach (GrainClass grain in grains)
        {
            if (grain.name == "gravel")
                gravelIndex = grain.index;
            else if (grain.name == "sand")
                sandIndex = grain.index;
        }
        for (int side = -1; side <= 1; side += 2)
        {
            for (int t = -along; t <= along; t++)
            {
                Vector2 v = middle + across * (side * (width * 0.5f + 1f)) + direction * t;
                int x = Mathf.FloorToInt(v.x), z = Mathf.FloorToInt(v.y);
                if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ)
                    continue;
                int i = z * sizeX + x;
                counted++;
                float above = ground[i] - level;
                float rockHere = hardRock[i] ? Principles.BankStress.RockShareFloat(depth, above, looseGround[i]) : 0f;
                rock += rockHere;
                // The deposits reach as far down the bank as they are thick; nothing of them lies below the rock.
                float depositHere = laid == null || laid[i] <= 0f ? 0f : Mathf.Min(1f - Principles.BankStress.RockShareFloat(depth, above, laid[i]), 1f - rockHere);
                held += (1f - rockHere - depositHere) * soil;
                if (depositHere > 0f)
                    held += depositHere * OfDeposit(laidGrain[i] / laid[i], sandIndex, gravelIndex, gravel);
            }
        }
        if (counted - rock > 1e-3f)
            strength = held / (counted - rock);
        return counted == 0 ? 0f : rock / counted;
    }
}
