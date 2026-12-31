using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace LivingLandscapes.Geology;

/// <summary>
/// Stage 3, channel shape: what the water looks like where it runs. Width and depth from discharge (hydraulic geometry),
/// the width set by the trees on the banks and roughened by noise; flow directions; the valley floor
/// around each channel.
/// </summary>
public static partial class TerrainChannels
{
    /// <summary>
    /// Width and depth of each channel cell from its discharge; the width follows the trees on the banks and varies along
    /// the course; the channel regimes its data matches set how readily water divides. Fields: Discharge (log10), Slope (water drop per cell over a few
    /// cells), BankStrength (rock strength 0..1), Confinement (valley floor width over channel width). Counts
    /// the dominant regime per cell for the log. The width's noise is the map's own, the same in every
    /// round: a river's width changes only with its water and its ground, so the widths the water was routed on hold (issue #403).
    /// </summary>
    private static void Shape(List<int> cells, float[] natural, float[] filled, float[] rockStrength, int[] receiver, float[] discharge,
        float dischargeScale,
        Vector2[] direction, int sizeX, int sizeZ, WaterRegimeDef water, TerrainChannelSettings p, float[] width, float[] depth,
        float[] spread, bool[] moving, float[] power, Dictionary<string, int> regimes,
        float[] seepCapacity, Perlin widthNoise, float widthUnderTrees, bool[] hardRock, float[] looseGround,
        float[] laid, float[] laidGrain)
    {
        // Slope over a few cells downstream (single D8 steps across filled flats are nearly zero).
        var slope = new float[cells.Count];
        for (int k = 0; k < cells.Count; k++)
            slope[k] = Hydraulics.ReachSlope(cells[k], receiver, filled, sizeX);
        var sorted = (float[])slope.Clone();
        System.Array.Sort(sorted);
        float reference = Mathf.Max(sorted[sorted.Length / 2], 1e-4f);
        // Discharge a seep carries at the median slope: what would fill a channel seepCapacityWidth cells wide.
        float seepAtReference = Principles.HydraulicGeometry.DischargeForWidthFloat(p.seepCapacityWidth, p.widthPerSqrtDischarge);

        var fields = new Dictionary<string, float>();
        for (int k = 0; k < cells.Count; k++)
        {
            int c = cells[k], x = c % sizeX, z = c / sizeX;
            float q = discharge[c] * dischargeScale;
            // Above a stream's start the saturated ground carries all the water there is; once the water runs, the stream keeps it (cells are
            // ordered highest first, so what runs above is known here).
            float seep = seepAtReference * p.seepSlopeFactor.ClampToRange(Mathf.Pow(reference / Mathf.Max(slope[k], 1e-6f), p.seepSlopeExponent));
            float taken = RiverFlow.TakenByGround(q, seep, moving[c]);
            seepCapacity[c] = taken;
            // P3 width. The seep is taken off and the coefficient applied here in float, as before: the double law with them
            // inside rounds differently in the last digit (#262) and would move cells.
            float baseWidth = Mathf.Max(p.minWidth, p.Geometry.MapWidth(q - taken));
            fields["Discharge"] = Mathf.Log10(p.Geometry.DrawnSizeWater(q));
            fields["Slope"] = slope[k];
            fields["BankStrength"] = rockStrength != null ? rockStrength[c] : 0.5f;
            float floor = ValleyFloor(natural, filled[c], c, direction[c], baseWidth, sizeX, sizeZ, p);
            fields["Confinement"] = floor / baseWidth;
            ChannelNudges nudge = WaterRegimes.Nudges(fields, water, out ChannelRegimeDef dominant);
            string key = dominant?.defName ?? "none";
            regimes[key] = regimes.TryGetValue(key, out int count) ? count + 1 : 1;

            // Moving where the water exceeds the seep decided without noise so a channel near
            // its head does not flicker between running and seeping.
            moving[c] |= q > seep;
            if (moving[c] && receiver[c] >= 0)
                moving[receiver[c]] = true;
            // With the shared hydraulics, water that has just outrun the seep emerges as a stream as wide as the seep it came from
            // (continuity at the spring), so a headwater begins 2-3 cells wide instead of 1-2.
            float floorWidth = moving[c] ? Mathf.Max(p.minWidth, p.seepCapacityWidth) : p.minWidth;
            float carried = Mathf.Max(0f, q - taken);
            float rockBanks = Banks(natural, filled[c], p.Geometry.Depth(carried), c, direction[c], baseWidth, hardRock, looseGround, laid, laidGrain,
                p, sizeX, sizeZ, out float strength);
            // Banks of loose ground hold the river by what they are made of (issue 390); the width so far is the planned one, between banks of soil or on its own gravel.
            float loose = p.Geometry.ByBanks ? widthUnderTrees * (float)Principles.BankLimitedRiver.WidthRatio(
                Mathf.Max(strength, p.Geometry.BedStress(carried)), p.Geometry.PlannedStress(carried)) : widthUnderTrees;
            float held = rockBanks <= 0f ? loose : (float)Principles.HydraulicGeometry.WidthBetweenBanks(loose,
                Principles.HydraulicGeometry.WidthInHardRock(p.Geometry.RealWidthOfMapWidth(baseWidth)), rockBanks);
            // The hold of roots and rock was measured on real rivers' widths, and the map draws a wide river shortened: it narrows the real river, which is
            // then drawn. Taken from the drawn width it counted several times over, and rivers under trees ran far too deep.
            width[c] = Mathf.Max(floorWidth, p.Geometry.MapWidthOfRealWidth(p.Geometry.RealWidthOfMapWidth(baseWidth) * held)
                                             * Mathf.Max(0f, 1f + p.widthVariation / WidthNoiseDeviation * (float)widthNoise.GetValue(x, 0.0, z)));
            // P3 depth: the real mean depth of the real river this channel is drawn from (issue #388, owner 2026-12-24), from the water
            // the channel carries (a seep's runs through the ground), spread over the width drawn above: narrower than that
            // water asks for is deeper, wider is shallower, in the real river's widths (issue #447, owner 2026-12-29).
            depth[c] = Mathf.Max(p.minDepth, Principles.HydraulicGeometry.DepthAtWidthFloat(p.Geometry.Depth(carried),
                p.Geometry.RealWidth(carried), p.Geometry.RealWidthOfMapWidth(width[c])));
            spread[c] = nudge.spread;
            // Stream power per unit width: the flow's capacity to carry sediment.
            power[c] = p.Geometry.DrawnSizeWater(q) * Mathf.Max(slope[k], 0f) / Mathf.Max(width[c], 1f);
        }
    }

    /// <summary>
    /// Share of the two banks, from the bed to the water's level, that is hard rock, along a stretch as long as the river is wide.
    /// A bank beyond the map is not counted. <paramref name="strength"/>: what the rest of the banks withstands (Pa), the mean over it of the river's own
    /// deposits (<paramref name="laid"/>, m thick, and <paramref name="laidGrain"/>, thickness times grain index), which lie on top, and the soil under them.
    /// </summary>
    private static float Banks(float[] ground, float level, float depth, int c, Vector2 direction, float width, bool[] hardRock, float[] looseGround,
        float[] laid, float[] laidGrain, TerrainChannelSettings p, int sizeX, int sizeZ, out float strength)
    {
        strength = p.banks.soil;
        if (hardRock == null || looseGround == null || direction == Vector2.zero || depth <= 0f)
            return 0f;
        var across = new Vector2(-direction.y, direction.x);
        var middle = new Vector2(c % sizeX + 0.5f, c / sizeX + 0.5f);
        int along = Mathf.FloorToInt(width * 0.5f), counted = 0;
        float rock = 0f, held = 0f, gravelIndex = 0f, sandIndex = 0f;
        foreach (GrainClass grain in p.sediment.grains)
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
                held += (1f - rockHere - depositHere) * p.banks.soil;
                if (depositHere > 0f)
                    held += depositHere * p.banks.OfDeposit(laidGrain[i] / laid[i], sandIndex, gravelIndex, p.Geometry.GravelStress);
            }
        }
        if (counted - rock > 1e-3f)
            strength = held / (counted - rock);
        return counted == 0 ? 0f : rock / counted;
    }

    /// <summary>Standard deviation of the width noise (two octaves of the game's Perlin noise), measured over ten maps (0.35 to 0.45).</summary>
    private const float WidthNoiseDeviation = 0.41f;

    /// <summary>
    /// Width (cells) of the valley floor across a channel cell: ground no higher than the water surface plus
    /// <see cref="TerrainChannelSettings.valleyFloorHeight"/>, measured both ways across the flow, up to
    /// <see cref="TerrainChannelSettings.maxConfinementWidths"/> channel widths each side.
    /// </summary>
    private static float ValleyFloor(float[] natural, float level, int c, Vector2 direction, float width, int sizeX, int sizeZ, TerrainChannelSettings p)
    {
        var across = new Vector2(-direction.y, direction.x);
        if (across == Vector2.zero)
            return width;
        float limit = Mathf.Max(width, 2f) * p.maxConfinementWidths, floor = 1f;
        var start = new Vector2(c % sizeX + 0.5f, c / sizeX + 0.5f);
        foreach (float sign in new[] { -1f, 1f })
        {
            for (float t = 1f; t <= limit; t += 1f)
            {
                Vector2 v = start + across * (sign * t);
                int x = (int)v.x, z = (int)v.y;
                if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ || natural[z * sizeX + x] > level + p.valleyFloorHeight)
                    break;
                floor += 1f;
            }
        }
        return floor;
    }
}
