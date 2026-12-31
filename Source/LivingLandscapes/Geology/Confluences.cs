using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace LivingLandscapes.Geology;

/// <summary>Tuning of <see cref="Confluences"/>, set with the channel settings in XML (tools/Docs/CONFLUENCE-ZONES.md).</summary>
public class ConfluenceSettings
{
    /// <summary>
    /// The bounds of a junction's strength, read from the join push (f = share x sin theta, below the share itself): a push of
    /// this share of the joined flow starts to shape the junction, one of fullPush shapes it fully. Stand-in R-number.
    /// </summary>
    public float minPush = 0.03f;
    public float fullPush = 0.15f;

    /// <summary>The junction angle theta (degrees, between the two incoming flows) is clamped to this range: near 0 the channels merge side by side, near 180 they meet head on.</summary>
    public FloatRange angleRange = new FloatRange(15f, 165f);

    /// <summary>
    /// Flow separation (Best and Reid 1984): below the junction the flow leaves the tributary-side bank, and a slow zone this wide
    /// (share of the joined width W3) and this long (in W3) forms there at full strength. Stand-in R-number in PRINCIPLES.md
    /// until calibrated; the joined flow keeps at least one cell of width beside it.
    /// </summary>
    public float separationWidth = 0.4f;
    public float separationLength = 4f;

    /// <summary>Flow speed in the stagnation and separation zones, as a share of the reach's mean (a floor, so the excess settles over a few cells).</summary>
    public float slowSpeed = 0.2f;

    /// <summary>
    /// Water depth in the scour hole over the mean depth of the two rivers flowing in, for rivers of like size (Ashmore and Parker
    /// 1983): scourBase + scourPerDegree x theta. A weaker side river digs less (<see cref="Principles.ConfluenceHydraulics.ScourHoleDepthFloat"/>).
    /// </summary>
    public float scourBase = 2.24f;
    public float scourPerDegree = 0.031f;

    /// <summary>Width continuity below a junction (#220): the joined channel keeps its widest arm's width, easing back to its own over 1 / widthRelax cells. Stand-in R-number.</summary>
    public float widthRelax = 0.04f;
}

public static class Confluences
{
    /// <summary>
    /// Finds each junction (a channel cell whose receiver's main donor is another cell) and lays its zones down the joined
    /// channel. <paramref name="excluded"/> marks cells at base level (the sea, lakes): junctions there have no zones, and the
    /// zones stop where they reach it or the map's edge. From <paramref name="push"/> (S5, <see cref="Hydraulics.JoinPush"/>) a junction's strength is f = |push| / Q, the tributaries' share times sin(theta): the
    /// cross momentum the stem cannot absorb. It tilts the stem (Impact), slows the water in the zone to u (1 - f) so the load
    /// settles, and its direction is the zone's side. A side river that divides just before the bank and comes in by several cells
    /// at one place is one river there: its arms' water counts together (issue #439).
    /// </summary>
    public static ConfluenceZones Find(List<int> cells, int[] receiver, int[] main, float[] discharge, float[] width,
        bool[] excluded, int sizeX, ConfluenceSettings p, Vector2[] push, ChannelGeometry geometry, float dischargeScale,
        int[] secondary = null, float[] secondaryShare = null)
    {
        int n = receiver.Length;
        var zones = new ConfluenceZones
        {
            SlowShare = new float[n],
            SlowSide = new Vector2[n],
            Scour = new float[n],
            SlowCapacity = p.slowSpeed * p.slowSpeed,
            SlowCapacityAt = new float[n],
        };
        for (int i = 0; i < n; i++)
            zones.Scour[i] = 1f;
        int[] river = RiverOf(cells, main, discharge, secondary, secondaryShare);
        // The water each side river brings to a cell over all its arms, and its largest arm there, which stands for it.
        var arms = new Dictionary<(int, int), (float water, int largest)>();
        foreach (int c in cells)
        {
            int r = receiver[c];
            if (r < 0 || main[r] < 0 || main[r] == c)
                continue;
            arms.TryGetValue((r, river[c]), out (float water, int largest) sum);
            bool first = sum.water <= 0f;
            arms[(r, river[c])] = (sum.water + discharge[c], first || discharge[c] > discharge[sum.largest] ? c : sum.largest);
        }
        foreach (int c in cells)
        {
            int r = receiver[c];
            if (r < 0 || main[r] < 0 || main[r] == c || (excluded != null && excluded[r]))
                continue;
            (float sideWater, int largestArm) = arms[(r, river[c])];
            if (largestArm != c)
                continue;
            int m = main[r];
            float q1 = discharge[m], q2 = sideWater;
            if (q1 + q2 <= 0f)
                continue;
            float share = q2 / (q1 + q2);
            // The lost cross momentum as a share of the joined flow.
            if (push[r] == Vector2.zero || discharge[r] <= 0f)
                continue;
            float f = Mathf.Min(push[r].magnitude / discharge[r], 1f);
            // Junction angle from the push; the float twin keeps the old float arithmetic (#262 rounding).
            float theta = Principles.ConfluenceHydraulics.JunctionAngleDegreesFloat(f, Mathf.Max(share, 1e-6f), p.angleRange.min, p.angleRange.max);
            float strength = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(p.minPush, p.fullPush, f));
            if (strength <= 0.01f)
                continue;
            // A junction within one joined width of the map's edge has no reach below it on the map to shape (the zones would
            // be cut off at once, leaving only the scour hole).
            int rx = r % sizeX, rz = r / sizeX, sizeZ = n / sizeX;
            if (Mathf.Min(Mathf.Min(rx, sizeX - 1 - rx), Mathf.Min(rz, sizeZ - 1 - rz)) < Mathf.Max(width[r], 1f))
                continue;
            zones.Junctions++;
            zones.JunctionCells.Add(r);
            zones.JunctionWidths.Add(Mathf.Max(width[r], 1f));
            zones.Strongest = Mathf.Max(zones.Strongest, strength);

            // The tributary's side of the joined channel: across its flow, toward where the tributary comes from.
            // The push is where the stem is shoved to (away from the tributary); the slow zone is on the tributary's bank.
            Vector2 side = -push[r].normalized;
            // Speed in the slow water: the lost cross momentum slows it (u (1 - f)), never below the floor.
            float slowCapacity = Principles.ConfluenceHydraulics.SlowZoneCapacityFloat(Mathf.Max(p.slowSpeed, 1f - f));
            float w3 = Mathf.Max(width[r], 1f);
            // The slow zone tapers from the junction down its length; the joined flow keeps at least one cell beside it.
            float slow = Mathf.Min(p.separationWidth * strength, Mathf.Max(0f, 1f - 1f / w3));
            float length = Mathf.Max(1f, p.separationLength * w3 * strength);
            // Scour depth ratio for rivers of like size (Ashmore and Parker); the float twin keeps the old float sum (#262 rounding).
            // It limits the angle to the same angleRange setting as the junction angle above, so a wider range in XML reaches both.
            float ratio = Principles.ConfluenceHydraulics.ScourDepthRatioFloat(theta, float.PositiveInfinity, p.scourBase, p.scourPerDegree,
                p.angleRange.min, p.angleRange.max);
            // The hole is sized from the real rivers flowing in, not from the joined one, and shrinks with the side river's push
            // (issue #447). A hole shallower than the joined river's own depth is no hole.
            float joinedDepth = geometry.Depth(discharge[r] * dischargeScale);
            float hole = HoleDepth(q1 * dischargeScale, q2 * dischargeScale, ratio, geometry);
            float scour = joinedDepth > 0f ? Mathf.Max(1f, hole / joinedDepth) : 1f;
            float d = 0f;
            for (int k = r; k >= 0 && d <= length && (excluded == null || !excluded[k]); k = receiver[k])
            {
                float a = slow * (1f - d / length);
                if (a > zones.SlowShare[k])
                {
                    zones.SlowShare[k] = a;
                    zones.SlowSide[k] = side;
                    zones.SlowCapacityAt[k] = slowCapacity;
                }
                // The scour hole: deepest at the junction, easing back to the mean depth over one joined width.
                // The distance is measured in joined widths, divided in float here so the recovery is bit-identical to the old
                // float exp (#262); the zone length is therefore one width.
                float widthsDown = d / w3;
                zones.Scour[k] = Mathf.Max(zones.Scour[k], 1f + (scour - 1f) * (float)Principles.ConfluenceHydraulics.Recovery(widthsDown, 1.0));
                int next = receiver[k];
                if (next < 0)
                    break;
                d += Hydraulics.StepLength(k, next, sizeX);
            }
        }
        return zones;
    }

    /// <summary>
    /// Water depth (m) in the scour hole where the real rivers of <paramref name="mainQ"/> and <paramref name="sideQ"/> (model units)
    /// meet. The stronger of the two is the main river, whichever the routing calls the stem.
    /// </summary>
    internal static float HoleDepth(float mainQ, float sideQ, float ratio, ChannelGeometry geometry)
    {
        if (sideQ > mainQ)
            (mainQ, sideQ) = (sideQ, mainQ);
        float mainDepth = geometry.Depth(mainQ), sideDepth = geometry.Depth(sideQ);
        float Speed(float q, float depth) => (float)Principles.FlowResistance.Speed(depth, geometry.GradedSlope(q), geometry.Roughness(depth));
        float momentum = Principles.ConfluenceHydraulics.MomentumRatioFloat(geometry.RealWidth(sideQ), sideDepth, Speed(sideQ, sideDepth),
            geometry.RealWidth(mainQ), mainDepth, Speed(mainQ, mainDepth));
        return Principles.ConfluenceHydraulics.ScourHoleDepthFloat(ratio, momentum, mainDepth, sideDepth);
    }

    /// <summary>
    /// The river each channel cell's water belongs to, named by the cell at its head: up the largest inflow from cell to cell, over
    /// a division to the river that divided. Two arms of one river have the same name.
    /// </summary>
    internal static int[] RiverOf(List<int> cells, int[] main, float[] discharge, int[] secondary, float[] secondaryShare)
    {
        var river = new int[main.Length];
        var from = new int[main.Length];
        var brought = new float[main.Length];
        for (int i = 0; i < main.Length; i++)
        {
            river[i] = i;
            from[i] = main[i];
            brought[i] = main[i] >= 0 ? discharge[main[i]] : 0f;
        }
        // Donors come before receivers, so a cell's own name is final when it is passed on.
        foreach (int c in cells)
        {
            if (from[c] >= 0)
                river[c] = river[from[c]];
            int second = secondary != null && secondaryShare != null ? secondary[c] : -1;
            if (second >= 0 && discharge[c] * secondaryShare[c] > brought[second])
            {
                from[second] = c;
                brought[second] = discharge[c] * secondaryShare[c];
            }
        }
        return river;
    }

    /// <summary>
    /// The real width (m) a channel is drawn from by its own water: that of a river of this water, or of the narrowest channel drawn where that is wider.
    /// The least width is the drawing's, not the stream's. Left out, two all but dry arms counted as thousands of times wider than their water makes
    /// them, and the stream they met in was laid 50,000 cells wide.
    /// </summary>
    /// <param name="leastDrawn">The narrowest a channel is drawn (cells; <see cref="TerrainChannelSettings.LeastWidth"/>).</param>
    internal static float OwnWidth(float water, float leastDrawn, ChannelGeometry geometry) =>
        Mathf.Max(geometry.RealWidth(water), geometry.RealWidthOfMapWidth(leastDrawn));

    /// <summary>
    /// Width continuity through a junction (S5, #220). Hydraulic geometry gives a channel width that grows with its discharge
    /// (P3), and a joined channel carries both arms' water (issue 391); where per-cell regimes,
    /// slope or noise would have thinned it (a thread right below two wide rivers), it is held at the width of a river of its own water,
    /// as much wider or narrower than that as its arms are, each arm counting by its water, and relaxes back to the local width over 1 / <paramref name="relax"/> cells (stand-in R-number until calibrated). Only moving
    /// water widens, and it runs shallower for it: the same water over more width (issue #447). Returns the number of cells widened.
    /// </summary>
    /// <param name="water">The water each channel cell carries.</param>
    /// <param name="ownWidth">The real width (m) that water is drawn from (<see cref="OwnWidth"/>).</param>
    /// <param name="realWidth">The real width (m) a drawn width (cells) stands for.</param>
    /// <param name="mapWidth">The width (cells) a real width is drawn: the inverse of <paramref name="realWidth"/>.</param>
    /// <param name="depthAtWidth">The depth of a river of a depth and real width at another width (<see cref="ChannelGeometry.DepthAtWidth"/>); null: by one roughness.</param>
    public static int WidthContinuity(List<int> cells, int[] receiver, float[] width, bool[] moving, float relax, float[] water, float[] ownWidth,
        System.Func<float, float> realWidth, System.Func<float, float> mapWidth, float[] depth = null, float minDepth = 0f,
        System.Func<float, float, float, float> depthAtWidth = null)
    {
        int n = receiver.Length;
        var donors = new int[n];
        foreach (int c in cells)
        {
            if (receiver[c] >= 0)
                donors[receiver[c]]++;
        }
        // Highest first: every donor of a cell has its final width (hold applied) before the cell is looked at.
        var arms = new float[n];    // the water the arms bring, and the same times how much wider each is than its own water makes it
        var armWidth = new float[n];
        var hold = new float[n];
        var drop = new float[n];
        int widened = 0;
        foreach (int c in cells)
        {
            // The water adds up, not the drawn widths: summed as widths, a river that many arms reach grew to three times its size.
            float joined = arms[c] > 0f ? mapWidth(ownWidth[c] * armWidth[c] / arms[c]) : 0f;
            if (donors[c] >= 2 && moving[c] && joined > hold[c])
            {
                hold[c] = joined;
                drop[c] = joined * relax;
            }
            if (hold[c] > width[c] && moving[c])
            {
                if (depth != null)
                    depth[c] = Mathf.Max(minDepth, (depthAtWidth ?? Principles.HydraulicGeometry.DepthAtWidthFloat)(depth[c], realWidth(width[c]), realWidth(hold[c])));
                width[c] = hold[c];
                widened++;
            }
            int r = receiver[c];
            if (r < 0)
                continue;
            if (ownWidth[c] > 0f)
            {
                arms[r] += water[c];
                armWidth[r] += water[c] * realWidth(width[c]) / ownWidth[c];
            }
            if (hold[c] - drop[c] > hold[r])
            {
                hold[r] = hold[c] - drop[c];
                drop[r] = drop[c];
            }
        }
        return widened;
    }

    /// <summary>
    /// Junction width continuity (S5, #220): below a junction the joined channel carries both arms' water, so over the next
    /// <paramref name="reach"/> cells it is not narrower than its widest arm (by more than <paramref name="ratio"/>). Counts the
    /// junctions of moving water, those where the joined channel's mean width falls below ratio x the widest arm, and the worst.
    /// </summary>
    public static int NarrowedJunctions(List<int> cells, int[] receiver, float[] width, bool[] moving, int reach, float ratio,
        out int junctions, out float worstRatio, out int worstCell)
    {
        int n = receiver.Length;
        var donors = new int[n];
        var widest = new float[n];
        foreach (int c in cells)
        {
            int r = receiver[c];
            if (r < 0)
                continue;
            donors[r]++;
            widest[r] = Mathf.Max(widest[r], width[c]);
        }
        junctions = 0;
        worstRatio = float.MaxValue;
        worstCell = -1;
        int narrowed = 0;
        foreach (int r in cells)
        {
            if (donors[r] < 2 || !moving[r] || widest[r] <= 0f)
                continue;
            float sum = 0f;
            int count = 0;
            for (int k = r; k >= 0 && count <= reach; k = receiver[k], count++)
                sum += width[k];
            junctions++;
            float below = sum / count / widest[r];
            if (below < worstRatio)
            {
                worstRatio = below;
                worstCell = r;
            }
            if (below < ratio)
                narrowed++;
        }
        if (junctions == 0)
            worstRatio = 1f;
        return narrowed;
    }

    /// <summary>
    /// The junction invariant (10): width continuity below every junction of moving water (#220), the scour deepest at the junction
    /// that made it, and deposit laid in the zone of every junction that shaped one (the sediment budget's slow water).
    /// </summary>
    public static JunctionAudit Audit(ConfluenceZones zones, List<int> cells, int[] receiver, float[] width, bool[] moving, float[] deposit, int sizeX)
    {
        var audit = new JunctionAudit();
        audit.Narrowed = NarrowedJunctions(cells, receiver, width, moving, 4, 0.8f, out audit.Joins, out audit.WorstWidthRatio, out audit.WorstWidthCell);
        var junction = new HashSet<int>(zones.JunctionCells);
        var counted = new HashSet<int>();
        foreach (int c in cells)
            audit.DepositTotal += deposit[c];
        // A junction with another within two joined widths either way shares its zone: its scour is not checked.
        bool Crowded(int r, float w3)
        {
            foreach (int o in zones.JunctionCells)
            {
                if (o != r && Mathf.Max(Mathf.Abs(o % sizeX - r % sizeX), Mathf.Abs(o / sizeX - r / sizeX)) <= 2f * w3 + 1f)
                    return true;
            }
            return false;
        }
        for (int j = 0; j < zones.JunctionCells.Count; j++)
        {
            int r = zones.JunctionCells[j];
            float w3 = zones.JunctionWidths[j];
            audit.Zoned++;
            if (zones.Scour[r] >= 1.5f)
                audit.Holes++;
            bool crowded = Crowded(r, w3), deposited = false;
            float d = 0f;
            for (int k = r; k >= 0 && d <= 2f * w3; k = receiver[k])
            {
                if (k != r && junction.Contains(k))
                    crowded = true;
                if (counted.Add(k))
                    audit.DepositAtJoins += deposit[k];
                if (!crowded && d <= w3 && zones.Scour[k] > zones.Scour[r] + 1e-3f)
                    audit.ScourOffCentre++;
                if (deposit[k] > 0f)
                    deposited = true;
                int next = receiver[k];
                if (next < 0)
                    break;
                d += Hydraulics.StepLength(k, next, sizeX);
            }
            if (!deposited)
                audit.NoDeposit++;
        }
        return audit;
    }
}
