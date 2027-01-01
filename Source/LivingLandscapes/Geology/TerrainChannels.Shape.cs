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
    private static void Shape(List<int> cells, float[] natural, float[] filled, float[] rockStrength, int[] receiver, int[] secondary, float[] discharge,
        float dischargeScale,
        Vector2[] direction, int sizeX, int sizeZ, WaterRegimeDef water, TerrainChannelSettings p, float[] width, float[] depth,
        float[] spread, bool[] moving, Dictionary<string, int> regimes,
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
        // Discharge a seep carries at the median slope, a fixed amount (issue 391): 0.08 m^3 / s, what the older width relation gave 2 cells.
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
            RiverFlow.RunsOn(c, receiver, secondary, moving);
            // With the shared hydraulics, water that has just outrun the seep emerges as a stream as wide as the seep it came from
            // (continuity at the spring), so a headwater begins 2-3 cells wide instead of 1-2.
            float floorWidth = p.LeastWidth(moving[c]);
            float carried = Mathf.Max(0f, q - taken);
            float rockBanks = p.banks.RockShare(natural, filled[c], p.Geometry.Depth(carried), c, direction[c], baseWidth, hardRock, looseGround, laid, laidGrain,
                p.sediment.grains, p.Geometry.GravelStress, sizeX, sizeZ, out float strength);
            float fullDepth = p.Geometry.Depth(carried), realWidth = p.Geometry.RealWidthOfMapWidth(baseWidth);
            // Roots hold as much of the bank as they reach down, and rock counts over bed and banks together (owner 2027-01-01).
            float underTrees = (float)Principles.HydraulicGeometry.WidthWithinRoots(widthUnderTrees, fullDepth, p.banks.rootDepth);
            float rock = (float)Principles.HydraulicGeometry.RockExposure(realWidth, fullDepth, BankStrengthSettings.BareBed(natural, filled[c], fullDepth, c, direction[c],
                baseWidth, hardRock, looseGround, laid, p.Geometry.BedGrain, sizeX, sizeZ), rockBanks);
            // Banks of loose ground hold the river by what they are made of (issue 390); the width so far is the planned one, between banks of soil or on its own gravel.
            float loose = p.Geometry.ByBanks ? underTrees * (float)Principles.BankLimitedRiver.WidthRatio(
                Mathf.Max(strength, p.Geometry.BedStress(carried)), p.Geometry.PlannedStress(carried)) : underTrees;
            float held = rock <= 0f ? loose : (float)Principles.HydraulicGeometry.WidthBetweenBanks(loose,
                Principles.HydraulicGeometry.WidthInHardRock(realWidth), rock);
            // The hold of roots and rock was measured on real rivers' widths, and the map draws a wide river shortened: it narrows the real river, which is
            // then drawn. Taken from the drawn width it counted several times over, and rivers under trees ran far too deep. So was the variation along it.
            float varied = Mathf.Max(0f, 1f + p.widthVariation / WidthNoiseDeviation * (float)widthNoise.GetValue(x, 0.0, z));
            width[c] = Mathf.Max(floorWidth, p.Geometry.MapWidthOfRealWidth(realWidth * held * varied));
            // P3 depth: the real mean depth of the real river this channel is drawn from (issue #388, owner 2026-12-24), from the water
            // the channel carries (a seep's runs through the ground), spread over the width drawn above: narrower than that
            // water asks for is deeper, wider is shallower, in the real river's widths (issue #447, owner 2026-12-29).
            depth[c] = Mathf.Max(p.minDepth, p.Geometry.DepthAtWidth(p.Geometry.Depth(carried),
                p.Geometry.RealWidth(carried), p.Geometry.RealWidthOfMapWidth(width[c])));
            spread[c] = nudge.spread;
        }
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
