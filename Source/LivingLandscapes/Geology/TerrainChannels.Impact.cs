using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>Tuning of <see cref="TerrainChannels"/>' impact stage (P6, deflect or erode).</summary>
public class ImpactSettings
{
    public bool enabled = true;

    /// <summary>
    /// Manning's roughness n (s / m^(1/3)) for the flow speed u = d^(2/3) S^(1/2) / n, at most the critical speed sqrt(g d)
    /// (rivers rarely run supercritical).
    /// </summary>
    public float manningN = 0.035f;

    /// <summary>
    /// Shear on the ground a turned flow strikes, as a share of rho u^2 at full attack (an impinging jet's wall shear, Beltaos and
    /// Rajaratnam: a few hundredths).
    /// </summary>
    public float impactShear = 0.03f;

    /// <summary>
    /// Critical shear stress (Pa) of the ground: soilResistance on soft ground, rockResistance on the strongest rock, geometric
    /// between them by rock strength.
    /// </summary>
    public float soilResistance = 10f;
    public float rockResistance = 1000f;

    /// <summary>Critical shear stress (Pa) of loose sand (a beach): sand grains move under far less than soil holds against.</summary>
    public float sandResistance = 1f;

    /// <summary>The water turns less than this (degrees) where it only follows a gentle bend: no impact.</summary>
    public float minTurn = 20f;

    /// <summary>
    /// What the impact can remove ahead (Partheniades: erosion grows with the excess stress, stress / resistance - 1): cutBudget
    /// metre-cells of ground above the cut's bed per channel width and unit of excess, along the flow's momentum, at most
    /// maxGougeWidths widths far. Lower ground within that is cut through to; otherwise the water turns aside.
    /// </summary>
    public float cutBudget = 1f;
    public float maxGougeWidths = 8f;

    /// <summary>Cells upstream over which the incoming flow's momentum (direction and speed) is read.</summary>
    public int momentumSteps = 8;
}

/// <summary>
/// Stage 3b, impact (P6, deflect or erode): wherever moving water is turned by the ground, it strikes the ground ahead along
/// its momentum (along the cheapest way through the ground ahead). The impact shear is tau = C rho u^2 sin(phi / 2) for a turn of phi (0 running straight on, 1 turned right
/// back), with u from Manning on the reach upstream. Above the ground's critical shear (by rock strength) the impact can remove
/// ground ahead in proportion to the excess stress: if lower ground (another basin, the sea) lies within what it can remove,
/// the water cuts through to it; otherwise it is deflected and keeps the way the ground gives. The
/// same rule for every channel, from creeks to the world river.
/// </summary>
public static partial class TerrainChannels
{
    /// <summary>
    /// The junction momentum S5's zones read (<see cref="Hydraulics.JoinPush"/>): the same push that tilts the stem in Impact, found
    /// from the network as it stands.
    /// </summary>
    private static void JunctionMomentum(List<int> cells, int[] receiver, int[] main, float[] discharge, int sizeX, int[] secondary, float[] secondaryShare,
        TerrainChannelSettings p, out Vector2[] push, out Vector2[] stem, bool[] handOver = null)
    {
        push = stem = null;
        Vector2[] flow = Hydraulics.Momentum(cells, receiver, discharge, sizeX, secondary, secondaryShare, handOver);
        push = Hydraulics.JoinPush(cells, receiver, main, discharge, sizeX, secondary, secondaryShare, flow, out stem, handOver);
    }
    /// <summary>Returns the number of cuts; lowers <paramref name="height"/> and <paramref name="filled"/> along them.</summary>
    /// <param name="gouged">Ground (cubic metres) each striking cell's water cut away, added to: it joins that water's load.</param>
    /// <remarks>
    /// One hydraulics (S2b): the reach slope, the river speed (the momentum balance over every donor) and the incoming momentum come from <see cref="Hydraulics"/>
    /// (using <paramref name="secondary"/>, <paramref name="secondaryShare"/> and <paramref name="discharge"/>).
    /// </remarks>
    private static int Impact(List<int> cells, float[] height, float[] filled, int[] receiver, int[] main, int[] secondary, float[] secondaryShare,
        float[] discharge, float[] width, float[] depth, bool[] moving, float[] rockStrength, bool[] sand, System.Func<int, bool> isOutlet,
        int sizeX, int sizeZ, ImpactSettings p, float bendRadiusWidths, float momentumCells, float[] gouged, out int cutCells, ImpactTally tally = null,
        bool[] handOver = null, RiverFlow riverFlow = null)
    {
        cutCells = 0;
        int cuts = 0;
        float cosMinTurn = Mathf.Cos(p.minTurn * Mathf.Deg2Rad);
        Vector2 At(int c) => new Vector2(c % sizeX + 0.5f, c / sizeX + 0.5f);
        var path = new List<int>();
        // Water that has cut itself a way through runs out there: it strikes nothing further down until it is routed again. Where the
        // cut only shortens a bend, the water is back at the cell where it comes out. Without this every cell along a bank cut its own
        // way beside the last, and left parallel ribs (issue 447).
        var leftBy = new bool[height.Length];
        var backAt = new HashSet<int>();
        // The speed of every cell (reach slope, the momentum of all its donors) and the momentum of the incoming water.
        float[] speeds = Hydraulics.Speeds(cells, receiver, secondary, secondaryShare, discharge, filled, depth, sizeX, p.manningN, riverFlow);
        Vector2[] flow = Hydraulics.Momentum(cells, receiver, discharge, sizeX, secondary, secondaryShare, handOver);
        // Join weight: the main stem's own direction, tilted by the cross momentum its tributaries bring as a share of the joined flow.
        Vector2[] push = Hydraulics.JoinPush(cells, receiver, main, discharge, sizeX, secondary, secondaryShare, flow, out Vector2[] stem, handOver);
        int turned = 0, over = 0, deflected = 0;
        cutNoStart = cutTooCostly = 0;
        float strongest = 0f, fastest = 0f;
        // Highest first: a cut upstream changes what the water downstream meets only through the next routing pass.
        foreach (int c in cells)
        {
            int r = receiver[c];
            leftBy[c] = main[c] >= 0 && leftBy[main[c]] && !backAt.Contains(c);
            if (leftBy[c])
                continue;
            float speed = speeds[c];
            Vector2 own = stem[c];
            Vector2 momentum = own != Vector2.zero
                ? (own + push[c] / Mathf.Max(discharge[c], 1e-6f)).normalized
                : flow[c].normalized;
            // Water inside a river's width is the river's (RiverBodies): its hand-over to the river is no turn against a bank.
            if (!moving[c] || r < 0 || momentum == Vector2.zero || (handOver != null && handOver[c]))
                continue;
            Vector2 onward = (At(r) - At(c)).normalized;
            float turn = Vector2.Dot(momentum, onward);
            if (turn > cosMinTurn)
                continue;
            float phi = Mathf.Acos(Mathf.Clamp(turn, -1f, 1f));
            float stress = (float)Principles.BankStress.ImpactStress(speed, phi, p.impactShear);
            Vector2 ahead = At(c) + momentum;
            int ax = Mathf.Clamp((int)ahead.x, 0, sizeX - 1), az = Mathf.Clamp((int)ahead.y, 0, sizeZ - 1);
            float strength = rockStrength != null ? rockStrength[az * sizeX + ax] : 0.5f;
            float resistance = sand != null && sand[az * sizeX + ax] ? p.sandResistance
                : (float)Principles.BankStress.MaterialResistance(p.soilResistance, p.rockResistance, strength);
            turned++;
            strongest = Mathf.Max(strongest, stress / resistance);
            fastest = Mathf.Max(fastest, speed);
            if (stress <= resistance)
                continue;
            over++;
            // Erode ahead: the cheapest way to lower ground (another basin, the sea) within reach, following the ground (swales,
            // low sand) rather than a straight line, inside the cone the flow can turn into (no wider than half the turn the
            // ground forced, nor than its bend radius allows) and off the way it already takes.
            float reach = p.maxGougeWidths * Mathf.Max(width[c], 1f);
            float budget = (float)Principles.BankStress.ErosionRate(stress, resistance, p.cutBudget * Mathf.Max(width[c], 1f) / resistance), bed = filled[c] - depth[c];
            // Momentum cone; the float twin keeps the old float sum (#262 rounding).
            float cone = Mathf.Cos(Principles.FlowMomentum.ConeHalfAngleFloat(momentumCells, bendRadiusWidths, Mathf.Max(width[c], 1f), phi * 0.5f));
            if (!CheapestCut(c, momentum, cone, reach, budget, bed, height, filled, receiver, isOutlet, sizeX, sizeZ, path, out int comesBack))
            {
                deflected++;
                continue;
            }
            leftBy[c] = true;
            if (comesBack >= 0)
                backAt.Add(comesBack);
            // The cut falls gently from the water's surface here to the lower ground. It opens the way down to the water's line and no
            // deeper, as where a bend moves (Meanders, issue 422): the carving stage digs the bed where the river then really runs. Dug to
            // the river's own depth it stayed behind as a straight slot, metres deep, wherever the river did not take it (issue 447).
            bool removed = false;
            for (int k = 0; k < path.Count; k++)
            {
                int i = path[k];
                float level = filled[c] - 1e-4f * (k + 1);
                filled[i] = Mathf.Min(filled[i], level);
                if (height[i] > level)
                {
                    gouged[c] += height[i] - level;
                    height[i] = level;
                    removed = true;
                }
            }
            cutCells += path.Count;
            cuts++;
            if (tally != null && !removed)
                tally.CutsRemovingNothing++;
        }
        if (tally != null)
        {
            tally.Passes++;
            tally.Turned += turned;
            tally.Over += over;
            tally.Cuts += cuts;
            tally.Deflected += deflected;
        }
        Verse.Log.Message($"[LivingLandscapes] Impact (P6): {turned} channel cells turned over {p.minTurn:F0} deg (fastest {fastest:F2} m/s, " +
                          $"strongest {strongest:F1} x the ground's resistance); {over} erode ahead: {cuts} cut through to lower ground, {deflected} deflected " +
                          $"({cutNoStart} with no way into the cone, {cutTooCostly} with no lower ground within reach and budget).");
        return cuts;
    }

    /// <summary>
    /// Impact's own counters summed over the passes it runs in, for the water-energy report (#275): cells turned more than
    /// the minimum turn, those whose impact stress beats the ground's resistance, and of those the ones that cut through
    /// (and, of the cuts, those that found no ground above the cut's bed to remove) or were deflected (removed nothing).
    /// </summary>
    private sealed class ImpactTally
    {
        public int Passes, Turned, Over, Cuts, CutsRemovingNothing, Deflected;
    }

    // Search space of the cut search, reused between calls (one map at a time).
    private static float[] cutCost, cutAlong;
    private static int[] cutFrom, cutStamp;
    private static int cutRound;
    // Why searches ended without a cut, for the log: no first step inside the cone, or over budget / out of reach.
    private static int cutNoStart, cutTooCostly;

    /// <summary>
    /// Least-cost path (Dijkstra) from <paramref name="c"/> to ground lower than its water or an outlet: each cell costs the
    /// ground above the cut's <paramref name="bed"/> (what the water must remove before the river can run there; the cut itself takes
    /// it down to the water line, the carving stage the rest) plus a little per cell; the path stays within
    /// <paramref name="reach"/>, inside the cone around <paramref name="momentum"/> and off the river's own way downstream.
    /// <paramref name="comesBack"/>: where a cut through a bend meets the river again (-1: it leads to other ground).
    /// Fills <paramref name="path"/> (from c's neighbour onward, excluding the lower ground) if the cost is within budget.
    /// </summary>
    private static bool CheapestCut(int c, Vector2 momentum, float cone, float reach, float budget, float bed, float[] height, float[] filled,
        int[] receiver, System.Func<int, bool> isOutlet, int sizeX, int sizeZ, List<int> path, out int comesBack)
    {
        comesBack = -1;
        int n = height.Length;
        if (cutCost == null || cutCost.Length != n)
        {
            cutCost = new float[n];
            cutAlong = new float[n];
            cutFrom = new int[n];
            cutStamp = new int[n];
            cutRound = 0;
        }
        int round = ++cutRound;
        // The river's own way downstream is no new way, unless the cut short-circuits it: a bend's neck or chute cut off (the way
        // along the channel at least twice the straight one).
        int own = c;
        float along = 0f;
        for (int s = 0; s < reach * 4f && receiver[own] >= 0; s++)
        {
            int next = receiver[own];
            along += new Vector2(next % sizeX - own % sizeX, next / sizeX - own / sizeX).magnitude;
            own = next;
            cutStamp[own] = -round;
            cutAlong[own] = along;
        }
        int cx = c % sizeX, cz = c / sizeX;
        var open = new PriorityQueue<int, float>();
        cutStamp[c] = round;
        cutCost[c] = 0f;
        cutFrom[c] = -1;
        open.Enqueue(c, 0f);
        int found = -1, enqueued = 0;
        bool shortcut = false;
        while (found < 0 && open.TryDequeue(out int at, out float costAt))
        {
            if (costAt > cutCost[at] || costAt > budget)
                continue;
            if (at != c && (filled[at] < filled[c] || isOutlet(at)))
            {
                found = at;
                break;
            }
            int x = at % sizeX, z = at / sizeX;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, nz = z + dz;
                    if ((dx == 0 && dz == 0) || nx < 0 || nz < 0 || nx >= sizeX || nz >= sizeZ)
                        continue;
                    int nb = nz * sizeX + nx;
                    var offset = new Vector2(nx - cx, nz - cz);
                    float distance = offset.magnitude;
                    // The cone, with a cell's width of slack near the start (the grid's steps are 45 degrees apart).
                    if (distance > reach || Vector2.Dot(offset / distance, momentum) < Mathf.Cos(Mathf.Acos(Mathf.Clamp(cone, -1f, 1f)) + Mathf.Atan2(0.71f, distance)))
                        continue;
                    if (cutStamp[nb] == -round)
                    {
                        if (cutAlong[nb] >= 2f * distance && at != c)
                        {
                            found = at;
                            shortcut = true;
                            comesBack = nb;
                            break;
                        }
                        continue;
                    }
                    float step = Mathf.Sqrt(dx * dx + dz * dz);
                    float cost = costAt + Mathf.Max(0f, height[nb] - bed) + 0.001f * step;
                    if (cutStamp[nb] == round && cost >= cutCost[nb])
                        continue;
                    cutStamp[nb] = round;
                    cutCost[nb] = cost;
                    cutFrom[nb] = at;
                    open.Enqueue(nb, cost);
                    enqueued++;
                }
            }
        }
        path.Clear();
        if (found < 0)
        {
            if (enqueued == 0)
                cutNoStart++;
            else
                cutTooCostly++;
            return false;
        }
        // The lower ground itself is not cut; on a shortcut the last cell searched is.
        for (int at = shortcut ? found : cutFrom[found]; at >= 0 && at != c; at = cutFrom[at])
            path.Add(at);
        path.Reverse();
        return path.Count > 0;
    }
}
