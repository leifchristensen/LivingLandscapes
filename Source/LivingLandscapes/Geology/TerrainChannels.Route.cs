using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace LivingLandscapes.Geology;

/// <summary>
/// Stage 2, routing: how much water each cell carries. Runoff and inflow gather downstream, highest cells first; water divides
/// where the ground falls away two ways, and channels lose water into their bed
/// (transmission loss) while the drainage line itself stays.
/// </summary>
public static partial class TerrainChannels
{
    /// <summary>
    /// Discharge: each cell's own runoff plus inflow, gathered downstream over the filled landform, highest cells
    /// first (both receivers of a cell lie lower, so its donors are done). Water follows steepest descent, but where
    /// the ground also falls away steeply a second way (at least 90 degrees apart) it divides as multiple-flow routing
    /// does: the second way takes slope2^e / (slope1^e + slope2^e), with e the spreading exponent divided by the
    /// cell's spread nudge. A division is kept only where both ways stay channels (each share at least the threshold);
    /// otherwise all water stays on the main way, so splits form only where a lot of water meets ground falling away two
    /// ways, and no branch of a channel ends on land short of its base level (P1).
    /// <paramref name="secondaryShare"/> is the share of a cell's water that takes its second way, so what else the water
    /// carries (its sediment load) divides the same way (#118).
    /// </summary>
    private static float[] Route(float[] filled, int[] receiver, float[] inflow, bool[] worldSource, float runoff, float threshold,
        float[] spread, float mapSpread, int sizeX, int sizeZ, TerrainChannelSettings p,
        out bool[] world, out int[] secondary, out float[] secondaryShare, out int[] branchFrom, out int splits, out float[] water, out Vector2[] momentum, RiverBodies bodies = null, float loss = 0f, float scale = 1f, float[] lakeLoss = null, float[] runoffAt = null,
        int[] chosenSecond = null, float[] chosenShare = null, int[] leavesBy = null)
    {
        int n = filled.Length;
        var order = new int[n];
        for (int i = 0; i < n; i++)
            order[i] = i;
        // Highest first; a cell handed over to the river it lies in has exactly that river's height, and is done before it.
        System.Array.Sort(order, (a, b) => RiverBodies.HighestFirst(filled, bodies, a, b));
        var discharge = new float[n];
        water = new float[n];
        world = new bool[n];
        secondary = new int[n];
        secondaryShare = new float[n];
        branchFrom = new int[n];
        for (int i = 0; i < n; i++)
        {
            discharge[i] = water[i] = (runoffAt?[i] ?? runoff) + inflow[i];
            world[i] = worldSource[i];
            secondary[i] = branchFrom[i] = -1;
        }
        splits = 0;
        // The incoming flow's direction at each cell (P5 momentum): the discharge-weighted sum of the steps water took into it.
        momentum = new Vector2[n];
        // The level of the water each cell drains to (its outlet's), lowest cells first.
        var baseLevel = new float[n];
        for (int k = n - 1; k >= 0; k--)
        {
            int c = order[k];
            baseLevel[c] = receiver[c] < 0 ? filled[c] : baseLevel[receiver[c]];
        }
        foreach (int c in order)
        {
            int r = receiver[c];
            if (r < 0)
                continue;
            // A lake keeps what its surface evaporates and its floor seeps away; the rest crosses the rim (#134). A world river
            // keeps the flow the world gives it.
            if (lakeLoss != null && lakeLoss[c] > 0f && !world[c])
                water[c] = WaterBalanceMath.PassedOn(water[c], lakeLoss[c]);
            if (loss > 0f && !world[c] && discharge[c] >= threshold)
            {
                // Transmission loss into the bed, by the channel's width (at map scale). The drainage line stays (the
                // discharge it gathers decides where channels are); only the water it carries shrinks.
                // P25 transmission loss. The absorption (loss) and the width coefficient multiply in float here, as before, so
                // the law gets unit coefficients and only supplies sqrt(Q) (#262 rounding).
                float lost = loss * p.widthPerSqrtDischarge
                             * (float)Principles.WaterBalance.TransmissionLoss(water[c] * scale, absorption: 1.0,
                                 widthPerSqrtDischarge: 1.0, lossFactor: 1.0) / scale;
                water[c] = Mathf.Max(0f, water[c] - lost);
            }
            float share = 0f;
            int second = -1;
            // Water handed over to the river it lies in is the river's: it takes no second way of its own (issue #403).
            bool handedOver = bodies != null && bodies.Bound[c];
            // A river leaves its bed over its bank where its water stands about a flow depth above the ground outside.
            // While the hand-overs of a routing are completed, its rivers divide where it had them divide and nowhere else.
            bool choosing = chosenSecond == null && !handedOver;
            // Not where a lower stretch has since taken over the bank it left by: the water there would have to climb to the branch.
            if (!choosing && !handedOver && chosenSecond[c] >= 0 && filled[chosenSecond[c]] < filled[c]
                && (leavesBy == null || filled[leavesBy[c]] >= filled[chosenSecond[c]]))
            {
                second = chosenSecond[c];
                share = chosenShare[c];
            }
            if (choosing && bodies != null && discharge[c] * 0.5f >= threshold)
                second = OverTheBank(filled, c, r, discharge[c] * scale, sizeX, p, out share, bodies);
            if (choosing && second < 0 && p.tolerantRouting && discharge[c] * 0.5f >= threshold)
                second = TolerantWay(filled, c, r, momentum[c], discharge[c] * scale, filled[c] - baseLevel[c], sizeX, sizeZ, p, out share, bodies);
            // A rejected split gives its share back to the main way, so no water is lost. Both ways must stay channels: a
            // remainder below the threshold would leave the main way's channel ending on land.
            if (second >= 0 && !BothChannels(discharge[c], share, threshold))
            {
                second = -1;
                share = 0f;
            }
            if (choosing && second < 0 && discharge[c] * 0.5f >= threshold)
            {
                float factor = spread != null && spread[c] > 0f ? spread[c] : mapSpread;
                second = SecondWay(filled, c, r, sizeX, sizeZ, out float main, out float other, bodies);
                if (second >= 0)
                {
                    float e = p.spreadExponent / Mathf.Max(factor, 0.1f);
                    // Both powers underflow to 0 on near-flat filled ground with a strong exponent: no split then.
                    share = Principles.FlowResistance.SplitShareFloat(main, other, e);
                    if (!BothChannels(discharge[c], share, threshold))
                    {
                        second = -1;
                        share = 0f;
                    }
                }
            }
            if (second >= 0)
            {
                discharge[second] += discharge[c] * share;
                water[second] += water[c] * share;
                momentum[second] += Hydraulics.Step(c, second, sizeX) * (discharge[c] * share);
                world[second] |= world[c];
                secondary[c] = second;
                secondaryShare[c] = share;
                if (branchFrom[second] < 0 || discharge[c] > discharge[branchFrom[second]])
                    branchFrom[second] = c;
                splits++;
            }
            discharge[r] += discharge[c] * (1f - share);
            water[r] += water[c] * (1f - share);
            // Water handed over to the river it lies in keeps the direction it arrived with (issue #403).
            Vector2 heading = bodies != null && bodies.Bound[c] && momentum[c] != Vector2.zero ? momentum[c].normalized : Hydraulics.Step(c, r, sizeX);
            momentum[r] += heading * (discharge[c] * (1f - share));
            world[r] |= world[c];
        }
        return discharge;
    }

    /// <summary>Whether dividing <paramref name="q"/> by <paramref name="share"/> leaves both ways at least a channel's discharge.</summary>
    private static bool BothChannels(float q, float share, float threshold) =>
        q * share >= threshold && q * (1f - share) >= threshold;

    /// <summary>The depth (m) a channel of discharge <paramref name="q"/> runs at (P3); coefficient applied in float as before (#262 rounding).</summary>
    private static float RunningDepth(float q, TerrainChannelSettings p) =>
        p.depthPerDischarge * (float)Principles.HydraulicGeometry.Depth(Mathf.Max(q, 0f), depthCoefficient: 1.0, p.depthExponent);

    /// <summary>
    /// Where the river at <paramref name="c"/> leaves its bed over its bank (issue #403, owner 2026-12-28): to the lowest ground just
    /// outside its body (<see cref="RiverBodies.BankCells"/>), once its water stands
    /// <see cref="TerrainChannelSettings.avulsionSuperelevation"/> of its own depths above it (<see cref="Principles.Backwater.Avulses"/>);
    /// anywhere along its course. The two ways share the water by how well each carries it (Manning conveyance): the river its own
    /// depth on its own fall, the way out the depth that stands over the ground outside on the fall to it. -1 if it keeps its bed.
    /// </summary>
    private static int OverTheBank(float[] h, int c, int primary, float q, int sizeX, TerrainChannelSettings p, out float share, RiverBodies bodies)
    {
        share = 0f;
        // The ground outside as it stands without the rivers' own water: a branch that left here before has its water levelled
        // against this bank, and that water is no lower ground to leave by.
        float[] outside = bodies.Outside;
        int lowest = -1;
        foreach (int j in bodies.BankCells(c))
        {
            if (h[j] < h[c] && (lowest < 0 || outside[j] < outside[lowest]))
                lowest = j;
        }
        if (lowest < 0)
            return -1;
        float depth = RunningDepth(q, p);
        float superelevation = Principles.Backwater.SuperelevationFloat(h[c] - depth, depth, outside[lowest]);
        if (!Principles.Backwater.Avulses(superelevation, p.avulsionSuperelevation))
            return -1;
        float Carries(float deep, int to, float level) => (float)Principles.FlowResistance.Conveyance(deep, (h[c] - level) / Hydraulics.StepLength(c, to, sizeX), 1);
        float river = Carries(depth, primary, h[primary]), way = Carries(Principles.Backwater.OverbankDepthFloat(depth, superelevation), lowest, outside[lowest]);
        if (!(way > 0f))
            return -1;
        share = way / (river + way);
        return lowest;
    }

    /// <summary>
    /// The best other way a river can take besides the steepest (<see cref="TerrainChannelSettings.tolerantRouting"/>), within the
    /// backwater of the water it drains to (<paramref name="aboveBase"/>, metres above that level): a lower
    /// neighbour whose ground lies within the river's depth of the steepest way's and within the cone its momentum allows, with
    /// the share of the water it takes by Manning conveyance against the steepest way; -1 if none.
    /// </summary>
    private static int TolerantWay(float[] h, int c, int primary, Vector2 momentum, float q, float aboveBase, int sizeX, int sizeZ,
        TerrainChannelSettings p, out float share, RiverBodies bodies = null)
    {
        share = 0f;
        float depth = RunningDepth(q, p);
        // Upstream of the backwater the river runs in its channel.
        if (aboveBase > p.backwaterDepths * depth)
            return -1;
        // P3 width; coefficient applied in float as before (#262 rounding).
        float width = Mathf.Max(p.minWidth, p.widthPerSqrtDischarge * (float)Principles.HydraulicGeometry.Width(Mathf.Max(q, 0f), seepLoss: 0.0, widthPerSqrtDischarge: 1.0));
        float tolerance = p.depthTolerance * depth;
        Vector2 heading = momentum == Vector2.zero ? Hydraulics.Step(c, primary, sizeX) : momentum.normalized;
        // Momentum cone; the float twin keeps the old float sum (#262 rounding).
        float cone = Mathf.Cos(Principles.FlowMomentum.ConeHalfAngleFloat(p.momentumCells, p.bendRadiusWidths, width, Mathf.PI * 0.75f));
        int cx = c % sizeX, cz = c / sizeX;
        float Conveyance(int j, float run)
        {
            float over = depth - (h[j] - h[primary]);
            float slope = (h[c] - h[j]) / run;
            // P4 conveyance (Manning at unit roughness); returns 0 for depth <= 0 or slope <= 0, as the old inline check did.
            return (float)Principles.FlowResistance.Conveyance(over, slope, 1);
        }
        float mainK = Conveyance(primary, Hydraulics.Step(c, primary, sizeX) == Vector2.zero ? 1f : new Vector2(primary % sizeX - cx, primary / sizeX - cz).magnitude);
        int best = -1;
        float bestK = 0f;
        foreach (int j in WaysOn(c, sizeX, sizeZ, bodies))
        {
            if (j == primary || h[j] >= h[c] || h[j] - h[primary] > tolerance)
                continue;
            var step = new Vector2(j % sizeX - cx, j / sizeX - cz);
            float run = step.magnitude;
            if (Vector2.Dot(step / run, heading) < cone)
                continue;
            float k = Conveyance(j, run);
            if (k > bestK)
            {
                bestK = k;
                best = j;
            }
        }
        if (best < 0 || mainK + bestK <= 0f)
            return -1;
        share = bestK / (mainK + bestK);
        return best;
    }

    /// <summary>The steepest downhill neighbour at least 90 degrees from the main way, with both slopes; -1 if none.</summary>
    private static int SecondWay(float[] h, int c, int primary, int sizeX, int sizeZ, out float mainSlope, out float slope, RiverBodies bodies = null)
    {
        int cx = c % sizeX, cz = c / sizeX;
        var toPrimary = new Vector2(primary % sizeX - cx, primary / sizeX - cz);
        mainSlope = (h[c] - h[primary]) / toPrimary.magnitude;
        slope = 0f;
        int best = -1;
        foreach (int nb in WaysOn(c, sizeX, sizeZ, bodies))
        {
            int dx = nb % sizeX - cx, dz = nb / sizeX - cz;
            if (Vector2.Dot(new Vector2(dx, dz), toPrimary) > 0f)
                continue;
            float s = (h[c] - h[nb]) / Mathf.Sqrt(dx * dx + dz * dz);
            if (s > slope)
            {
                slope = s;
                best = nb;
            }
        }
        return best;
    }

    /// <summary>
    /// The neighbours the water at <paramref name="c"/> could take a second way to. Not the cells in its own river's body
    /// (<see cref="RiverBodies.WaysOn"/>; issue #403, owner 2026-12-27): a river is one body of water across its width and leaves it
    /// only at its bank (<see cref="OverTheBank"/>). A channel with no body has its eight neighbours, in the order they were always tried.
    /// </summary>
    private static IReadOnlyList<int> WaysOn(int c, int sizeX, int sizeZ, RiverBodies bodies)
    {
        if (bodies != null)
            return bodies.WaysOn(c);
        var ways = new List<int>(8);
        int cx = c % sizeX, cz = c / sizeX;
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if ((dx != 0 || dz != 0) && x >= 0 && z >= 0 && x < sizeX && z < sizeZ)
                    ways.Add(z * sizeX + x);
            }
        }
        return ways;
    }
}
