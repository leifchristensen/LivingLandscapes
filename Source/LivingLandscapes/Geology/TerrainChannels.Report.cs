using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace LivingLandscapes.Geology;

/// <summary>
/// Measures for the log: the world river's own network (how often it branches and rejoins itself, how many of its branches
/// reach the sea), used to judge deltas and braids.
/// </summary>
public static partial class TerrainChannels
{
    /// <summary>
    /// The world river's own network (Docs/SEDIMENT-PLAN.md): channels carrying a real share of its water. Counts how often it
    /// branches and rejoins itself and how many of its branches reach the sea, the measure of a delta or a braided reach (runoff
    /// creeks reaching the sea beside it do not count). Branch and rejoin points closer than a few cells count once.
    /// </summary>
    private static string MainRiver(List<int> cells, int[] receiver, int[] secondary, bool[] world, float[] discharge, float[] inflow, bool[] worldSource,
        bool[] sea, RiverSystem system, int sizeX, int sizeZ, TerrainChannelSettings p, out int mouthsOut)
    {
        mouthsOut = 0;
        float q = 0f;
        for (int i = 0; i < inflow.Length; i++)
        {
            if (worldSource[i])
                q += inflow[i];
        }
        if (q <= 0f)
            return "no world river";
        int n = receiver.Length;
        var main = new bool[n];
        foreach (int c in cells)
            main[c] = world[c] && discharge[c] >= p.sediment.mainRiverShare * q;
        var donors = new int[n];
        var branches = new List<Vector2>();
        foreach (int c in cells)
        {
            if (!main[c])
                continue;
            int r = receiver[c], s = secondary[c];
            if (r >= 0 && main[r])
                donors[r]++;
            if (s >= 0 && main[s])
            {
                donors[s]++;
                if (r >= 0 && main[r])
                    AddPoint(branches, c, sizeX);
            }
        }
        var rejoins = new List<Vector2>();
        foreach (int c in cells)
        {
            if (main[c] && donors[c] >= 2)
                AddPoint(rejoins, c, sizeX);
        }
        int mouths = sea == null ? 0 : Mouths(sea, system, sizeX, sizeZ, i => main[i] || (system.ChannelOf[i] >= 0 && Near(main, i, sizeX, sizeZ)));
        mouthsOut = mouths;
        int mainCells = 0;
        foreach (bool m in main)
            if (m) mainCells++;
        int worldCells = 0;
        float biggest = 0f;
        foreach (int c in cells)
        {
            if (world[c]) { worldCells++; biggest = Mathf.Max(biggest, discharge[c]); }
        }
        return $"main river ({mainCells} cells; {worldCells} carry world water, largest {biggest / q:P0} of the {q:0} entering) branches {branches.Count} times, rejoins {rejoins.Count} times, {mouths} of its branches reach the sea";
    }

    private static void AddPoint(List<Vector2> points, int c, int sizeX)
    {
        var v = new Vector2(c % sizeX, c / sizeX);
        if (!points.Exists(o => (o - v).sqrMagnitude < 36f))
            points.Add(v);
    }

    private static bool Near(bool[] mask, int i, int sizeX, int sizeZ)
    {
        int x = i % sizeX, z = i / sizeX;
        for (int dz = -3; dz <= 3; dz++)
        {
            for (int dx = -3; dx <= 3; dx++)
            {
                int nx = x + dx, nz = z + dz;
                if (nx >= 0 && nz >= 0 && nx < sizeX && nz < sizeZ && mask[nz * sizeX + nx])
                    return true;
            }
        }
        return false;
    }

    /// <summary>Distinct channels reaching the sea: groups of moving water cells (of those <paramref name="counted"/>), apart from each other, that touch it.</summary>
    private static int Mouths(bool[] sea, RiverSystem system, int sizeX, int sizeZ, System.Func<int, bool> counted)
    {
        int n = sea.Length;
        bool Mouth(int i)
        {
            if (sea[i] || system.ChannelOf[i] < 0 || system.Still[i] || !counted(i))
                return false;
            int x = i % sizeX, z = i / sizeX;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, nz = z + dz;
                    if (nx >= 0 && nz >= 0 && nx < sizeX && nz < sizeZ && sea[nz * sizeX + nx])
                        return true;
                }
            }
            return false;
        }
        return GridMath.LabelRegions(Mouth, sizeX, sizeZ, out _);
    }

    /// <summary>Channel depths of basin that stop the jet and raise a bar (the plan's rho, 1 to 1.5); a stand-in for the measurement until D4 registers it.</summary>
    private const float BarDepthRatio = 1.25f;

    /// <summary>
    /// D1 measurement (DELTA-MODEL-PLAN.md, phase D1): what the river mouth does today, from the data the channel stage already has.
    /// The mouth is the world river's biggest channel cell touching the sea. Slope is the drop per map cell over the last 40 cells above
    /// it (height is in metres here, so no conversion); L_b the backwater length (E2), capped at the coastal plain's width; basin depth
    /// the sea floor 1, 3 and 5 mouth widths offshore (E3); the bar test (E7) uses the depth 3 widths out; sigma (E8) is taken L_b/2
    /// above the shore against the lowest dry ground within 3 widths of the channel. Read-only: nothing here changes the map.
    /// </summary>
    private static string DeltaReport(WorldContext.RiverMouth mouth, CoastlineExtension coast, Hilliness hilliness, List<int> cells, int[] receiver,
        int[] mainDonor, bool[] world, float[] discharge, float[] filled, float[] height, float[] width, float[] depth, bool[] sea, float seaLevel,
        RiverSystem system, int sizeX, int sizeZ, TerrainChannelSettings p, int branchesToSea, int seaCellsDeposited)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string head = $"DeltaFeature={mouth.DeltaFeature} links={mouth.Links}";
        if (sea == null)
            return "no mouth (" + head + ", no sea on the map)";
        int mouths = Mouths(sea, system, sizeX, sizeZ, i => true);
        int mouthCell = -1;
        foreach (int c in cells)
        {
            if (!world[c] || system.ChannelOf[c] < 0 || system.Still[c] || sea[c] || !TouchesSea(sea, c, sizeX, sizeZ))
                continue;
            if (mouthCell < 0 || discharge[c] > discharge[mouthCell])
                mouthCell = c;
        }
        if (mouthCell < 0)
            return "no mouth (" + head + ")";

        // Built land: sea cells the rivers' deposits have raised above the sea.
        int built = 0;
        if (!float.IsNaN(seaLevel))
        {
            for (int i = 0; i < sea.Length; i++)
            {
                if (sea[i] && height[i] > seaLevel)
                    built++;
            }
        }
        float w = width[mouthCell], d = depth[mouthCell];

        // Lower valley slope: the drop per map cell over the last (up to) 40 cells above the mouth cell.
        int start = StepUp(mainDonor, mouthCell, 40, out int slopeCells);
        var stop = new bool[sea.Length];
        stop[mouthCell] = true;
        float slope = Hydraulics.ReachSlope(start, receiver, filled, sizeX, 40, stop);
        float plain = coast?.PlainWidthFor(hilliness) ?? float.PositiveInfinity;
        float lb = DeltaMath.BackwaterLength(d, slope, plain, DeltaMath.MinSlope, out bool capped);

        string Basin(float widths) => coast == null ? "n/a" : coast.SeaDepth(widths * w, hilliness).ToString("0.00", inv);
        float basin3 = coast == null ? float.NaN : coast.SeaDepth(3f * w, hilliness);
        string bar = coast == null ? "n/a" : DeltaMath.BarForms(basin3, d, BarDepthRatio) ? "yes" : "no";

        // Superelevation half a backwater length above the shore.
        int node = StepUp(mainDonor, mouthCell, Mathf.RoundToInt(lb / 2f), out int nodeSteps);
        int reach = Mathf.Max(3, Mathf.CeilToInt(3f * w));
        float lateral = float.PositiveInfinity;
        int nx0 = node % sizeX, nz0 = node / sizeX;
        for (int dz = -reach; dz <= reach; dz++)
        {
            for (int dx = -reach; dx <= reach; dx++)
            {
                int x = nx0 + dx, z = nz0 + dz;
                if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ || dx * dx + dz * dz > reach * reach)
                    continue;
                int i = z * sizeX + x;
                if (!sea[i] && system.ChannelOf[i] < 0)
                    lateral = Mathf.Min(lateral, height[i]);
            }
        }
        string sigma = float.IsPositiveInfinity(lateral) ? "n/a"
            : DeltaMath.Superelevation(height[node], depth[node], lateral).ToString("0.00", inv);

        return string.Format(inv,
            "{0}, mouths {1}, main branches reaching the sea {2}, sea cells with deposit {3}, built land cells {4}, " +
            "mouth width {5:0.0} depth {6:0.00} m, lower slope {7:0.0000} m/cell over {8} cells, L_b {9:0.0} cells{10} (plain cap {11:0.0}), " +
            "basin depth at 1/3/5 widths {12}/{13}/{14} m, bar forms {15}, sigma at {16} cells above the shore {17}, " +
            "delivered sediment at sea vs land-edge outlets not read (the ledger is on the erosion model's grid, not kept in the channel stage)",
            head, mouths, branchesToSea, seaCellsDeposited, built, w, d, slope, slopeCells, lb, capped ? " (capped)" : "", plain,
            Basin(1f), Basin(3f), Basin(5f), bar, nodeSteps, sigma);
    }

    /// <summary>
    /// Water-energy report (WATER-ENERGY.md section 11, #275): the baseline later water-energy orders are measured against.
    /// Read-only: nothing here changes the map. Lines:
    /// turns (Impact's own counters, summed over its passes); speed against steady speed (over moving water outside standing
    /// water, the speed <see cref="Hydraulics.Speeds"/> hands on against the cell's own Manning speed on its reach slope, with
    /// the arrays the grain loads read); bank removal by impact cuts; silty ground (as the sediment layers counted it); and the
    /// entry flow and load of each world-river entry cell (the graded entry load the sediment budget adds there).
    /// </summary>
    private static List<string> WaterEnergyLines(List<int> cells, int[] receiver, int[] secondary, float[] secondaryShare, float[] discharge, float dischargeScale, float[] filled,
        float[] depth, float[] width, bool[] moving, bool[] baseLevel, float[] inflow, bool[] worldSource, ImpactTally impact, int cutCells, float removed,
        int sizeX, int sizeZ, TerrainChannelSettings p, RiverSystem system, RiverFlow riverFlow, GrainLoads grains)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var lines = new List<string>();
        lines.Add(string.Format(inv,
            "water energy turns: {0} channel cells turned over {1:0} deg (summed over {2} impact passes), {3} over the bank's strength: " +
            "{4} cut through ({5} of those removed no ground), {6} deflected (removed nothing)",
            impact.Turned, p.impact.minTurn, impact.Passes, impact.Over, impact.Cuts, impact.CutsRemovingNothing, impact.Deflected));

        float[] speeds = Hydraulics.Speeds(cells, receiver, secondary, secondaryShare, discharge, filled, depth, sizeX, p.impact.manningN, riverFlow);
        var ratios = new List<float>();
        int above = 0;
        foreach (int c in cells)
        {
            if (!moving[c] || (baseLevel != null && baseLevel[c]))
                continue;
            float own = Hydraulics.Speed(depth[c], Hydraulics.ReachSlope(c, receiver, filled, sizeX), p.impact.manningN);
            if (own <= 0f)
                continue;
            float ratio = speeds[c] / own;
            ratios.Add(ratio);
            if (ratio > 1.05f)
                above++;
        }
        ratios.Sort();
        float Quantile(float q) => ratios.Count == 0 ? 0f : ratios[Mathf.Clamp(Mathf.CeilToInt(q * ratios.Count) - 1, 0, ratios.Count - 1)];
        lines.Add(string.Format(inv,
            "water energy speed: {0} moving-water cells, {1} ({2:0.0}%) run more than 5% above their own Manning speed; speed / Manning speed median {3:0.000}, 95th percentile {4:0.000}",
            ratios.Count, above, ratios.Count > 0 ? 100f * above / ratios.Count : 0f, Quantile(0.5f), Quantile(0.95f)));

        lines.Add(string.Format(inv, "water energy bank removal: {0} impact cuts over {1} cells removed {2:0.0} cell-metres of ground",
            impact.Cuts, cutCells, removed));

        lines.Add(string.Format(inv, "water energy silty ground: alluvium cells >0.05 m by grain index: below 0.33 {0}, 0.33 to 0.5 {1}, above 0.5 {2}",
            system.SiltyCells, system.MidGrainCells, system.CoarseGrainCells));

        var inNetwork = new bool[filled.Length];
        foreach (int c in cells)
            inNetwork[c] = true;
        var entries = new List<string>();
        for (int c = 0; c < inflow.Length; c++)
        {
            if (!worldSource[c] || inflow[c] <= 0f)
                continue;
            float q = inflow[c] * dischargeScale;
            bool still = baseLevel != null && baseLevel[c];
            // The same entry load the sediment budget adds (Sediment.Deposits / DepositsByClass): channel cells outside standing water
            // only, from the real river's water through the drawn width, as the walk works it out (issue 388).
            float load = inNetwork[c] && !still
                ? p.sediment.entryGrade * grains.CapacityOnSlope(c, p.Geometry.RealWater(q), grains.EntrySlope(c, p.Geometry.GradedSlope(q)))
                : 0f;
            string where = RiverEntryRules.IsEdgeCell(c, sizeX, sizeZ) ? "edge" : "inside";
            string land = grains.Upstream?[c] is { } from
                ? string.Format(inv, ", sand and gravel on the upstream tile's slope {0:0.00000} (own slope {1:0.00000}), mud {2:0.00} at {3:0} mg/l from {4:0} km2 rising {5:0.00} km at {6:0.0} C with {7:0.0} km3 of water a year",
                    from.Slope, p.Geometry.GradedSlope(q), grains.EntryMud(c, p.Geometry.RealWater(q)), from.MudShare * Principles.PhysicalConstants.SedimentDensity * 1000.0,
                    from.Area, from.Relief, from.Temperature, from.Water)
                : "";
            entries.Add(string.Format(inv, "({0},{1}) {2} flow {3:0.0} load {4:0.00}{5}", c % sizeX, c / sizeX, where, q, load, land));
        }
        // How much sand the formula lets the rivers carry, as a share of their water (issue 458; owner 2026-12-31: no limit, reported on every map).
        float most = 0f;
        int mostAt = -1, river = 0, overFive = 0;
        foreach (int c in cells)
        {
            if (!moving[c] || (baseLevel != null && baseLevel[c]))
                continue;
            float share = grains.SandShare(grains.Speed[c], grains.Depth[c]);
            river++;
            if (share > 0.05f)
                overFive++;
            if (share > most)
                (most, mostAt) = (share, c);
        }
        lines.Add(string.Format(inv, "sand the rivers can carry, as a share of their water by volume: most {0:0.0}%{1}; over 5% at {2} of {3} river cells", 100f * most,
            mostAt < 0 ? "" : string.Format(inv, " at ({0},{1}), {2:0.0} m/s and {3:0.00} m deep", mostAt % sizeX, mostAt / sizeX, grains.Speed[mostAt], grains.Depth[mostAt]), overFive, river));
        lines.Add("water energy entry load: " + (entries.Count == 0 ? "no world river enters" : $"{entries.Count} world-river entries: " + string.Join("; ", entries)));
        return lines;
    }

    /// <summary>
    /// Report only (issue 391: a river's flow is kept where it divides and joins): every channel cell of the finished network, highest
    /// first, with the water routed to it and carried by it (model units), the real river it is read as (m^3 / s) and its shape. The water
    /// above and below each division and junction is added up from it outside the game. Changes nothing.
    /// </summary>
    private static string RiverTable(List<int> cells, int[] receiver, int[] secondary, float[] secondaryShare, float[] discharge, float[] carried, float dischargeScale,
        float[] seepCapacity, float[] inflow, float[] filled, float[] width, float[] depth, bool[] moving, bool[] still, bool[] world, int sizeX,
        TerrainChannelSettings p, RiverBodies bodies, RiverFlow flow)
    {
        var table = new System.Text.StringBuilder();
        table.AppendLine("cell,x,z,receiver,second,secondShare,routed,carried,seep,inflow,flow,flowPerMetre,cellsWide,metresWide,depth,speed,slope,surface,moving,still,inRiver,world");
        foreach (int c in cells)
        {
            table.AppendLine(FormattableString.Invariant($"{c},{c % sizeX},{c / sizeX},{receiver[c]},{secondary[c]},{secondaryShare[c]:R},{discharge[c] * dischargeScale:R},{carried[c] * dischargeScale:R},")
                + FormattableString.Invariant($"{seepCapacity[c]:R},{inflow[c] * dischargeScale:R},{flow.Water[c]:R},{flow.PerWidth[c]:R},{width[c]:R},{p.Geometry.RealWidthOfMapWidth(width[c]):R},")
                + FormattableString.Invariant($"{depth[c]:R},{flow.SpeedAt(c, depth[c]):R},{Hydraulics.ReachSlope(c, receiver, filled, sizeX):R},{filled[c]:R},{(moving[c] ? 1 : 0)},{(still[c] ? 1 : 0)},")
                + FormattableString.Invariant($"{(bodies != null && bodies.Bound[c] ? 1 : 0)},{(world[c] ? 1 : 0)}"));
        }
        return table.ToString();
    }

    /// <summary>A step a report counts as a step (m). Report only: a figure to count by, chosen by eye, not a check and not a limit on any map.</summary>
    private const float CountedStep = 0.3f;

    /// <summary>
    /// Report only (issue #403): the ways between a river's bank and its line (<see cref="RiverBodies.Between"/>): how many have none
    /// over the rivers' water, how many of their cells stand on ground above the channel's bank height (the drawing step's own test for
    /// ground that stays dry), and the way with the most cells beyond the straight distance. Changes nothing.
    /// </summary>
    private sealed class WayTally
    {
        private readonly RiverBodies bodies;
        private readonly float[] filled, height;
        private readonly int sizeX;
        private int cut, extra;
        private readonly HashSet<int> high = new HashSet<int>(); // each cell once, however many ways cross it
        private string where = "", highAt = "";

        public WayTally(RiverBodies bodies, float[] filled, float[] height, int sizeX)
        {
            this.bodies = bodies;
            this.filled = filled;
            this.height = height;
            this.sizeX = sizeX;
        }

        public void Add(int from, int to, float level, float depth)
        {
            List<int> way = bodies.Between(from, to, filled, level, out bool cutOff);
            if (cutOff)
                cut++;
            foreach (int i in way)
            {
                if (height[i] <= level + depth)
                    continue;
                high.Add(i);
                highAt = $" (one at ({i % sizeX}, {i / sizeX}))";
            }
            int straight = Mathf.Max(Mathf.Abs(from % sizeX - to % sizeX), Mathf.Abs(from / sizeX - to / sizeX)) - 1;
            if (way.Count - straight <= extra)
                return;
            extra = way.Count - straight;
            where = $" at ({from % sizeX}, {from / sizeX}), {way.Count} cells for {straight}";
        }

        public string Said() => $"{cut} with no way over the rivers' own water, {high.Count} different cells on the ways on ground above bank height{highAt}, longest detour {extra} cells{where}";
    }

    /// <summary>
    /// Report only (issue #403, owner 2026-12-27: a channel that reaches a wider river's water ends at its bank and hands its
    /// water over there): for every channel handed over to another channel's water (<see cref="RiverBodies"/>), how high the
    /// routing surface stands at the bank (the channel's last cell outside the river's water) above the river's level, the
    /// angle it arrives at there, and how many channel cells in all lie inside another channel's water. Changes nothing.
    /// </summary>
    private static string BankJunctionReport(List<int> cells, int[] receiver, int[] main, float[] width, bool[] moving,
        float[] filled, Vector2[] direction, int sizeX, RiverBodies bodies, float[] height, float[] depth)
    {
        if (bodies == null)
            return "no round has laid the channels' bodies of water";
        var steps = new List<float>();
        var atBank = new List<float>();
        string worst = "";
        float worstStep = 0f;
        int inside = 0, begunInside = 0;
        var ways = new WayTally(bodies, filled, height, sizeX);
        foreach (int e in cells)
        {
            if (!bodies.Bound[e])
                continue;
            inside++;
            ways.Add(e, bodies.Host[e], filled[e], depth[e]);
            int b = main[e];
            // The channel's water comes in over the bank: its last cell outside the river's water is its main donor.
            if (b < 0 || bodies.Bound[b])
            {
                if (b < 0)
                    begunInside++;
                continue;
            }
            if (!moving[b])
                continue;
            int river = bodies.River[e];
            float step = filled[b] - filled[river];
            steps.Add(step);
            atBank.Add(Vector2.Angle(direction[b], direction[river]));
            if (step > worstStep)
            {
                worstStep = step;
                worst = FormattableString.Invariant($"; highest step {step:F2} m at ({b % sizeX}, {b / sizeX}), channel {width[b]:F1} cells wide into a river {width[river]:F1} cells wide");
            }
        }
        string counts = FormattableString.Invariant($"; {inside} channel cells lie inside another channel's water, {begunInside} of them with no channel coming in, {ways.Said()}");
        if (steps.Count == 0)
            return "no channel is handed over to a wider river inside the map" + counts;
        float Middle(List<float> v, float share)
        {
            var sorted = new List<float>(v);
            sorted.Sort();
            return sorted[Mathf.Min(sorted.Count - 1, (int)(sorted.Count * share))];
        }
        return FormattableString.Invariant(
            $"{steps.Count} channels are handed over to a wider river at its bank; step down to the river's level at the bank: median {Middle(steps, 0.5f):F2} m, nine in ten under {Middle(steps, 0.9f):F2} m, highest {Middle(steps, 1f):F2} m, {steps.Count(s => s > CountedStep)} over {CountedStep:F1} m; angle to the river at the bank: median {Middle(atBank, 0.5f):F0} degrees{worst}{counts}");
    }

    /// <summary>
    /// Report only (issue #403, owner 2026-12-27: a river divides at its bank): the places where the final routing divides a
    /// channel's water, how many of them leave over the bank of a river with a body (the second way is no neighbour of the
    /// dividing cell), and for those the drop from the river's level to the ground it leaves onto, against the river's depth
    /// there, and the share of the water that leaves. Changes nothing.
    /// </summary>
    private static string DivisionReport(List<int> cells, int[] secondary, float[] secondaryShare, float[] filled, float[] depth, int sizeX,
        RiverBodies bodies, int[] leavesBy, float[] height)
    {
        int all = 0;
        var ways = new WayTally(bodies, filled, height, sizeX);
        var drops = new List<float>();
        var depths = new List<float>();
        var shares = new List<float>();
        var runs = new List<float>();
        foreach (int c in cells)
        {
            int s = secondary[c];
            if (s < 0)
                continue;
            all++;
            int dx = s % sizeX - c % sizeX, dz = s / sizeX - c / sizeX;
            if (Mathf.Abs(dx) <= 1 && Mathf.Abs(dz) <= 1)
                continue;
            if (bodies != null && leavesBy != null && leavesBy[c] >= 0)
                ways.Add(leavesBy[c], c, filled[s], depth[s]);
            drops.Add(filled[c] - filled[s]);
            depths.Add(depth[c]);
            shares.Add(secondaryShare[c]);
            runs.Add(Mathf.Sqrt(dx * dx + dz * dz));
        }
        if (drops.Count == 0)
            return FormattableString.Invariant($"{all} divisions, none over the bank of a river wider than its line");
        float Middle(List<float> v, float share)
        {
            var sorted = new List<float>(v);
            sorted.Sort();
            return sorted[Mathf.Min(sorted.Count - 1, (int)(sorted.Count * share))];
        }
        return FormattableString.Invariant(
            $"{all} divisions, {drops.Count} over the bank of a river wider than its line; there the ground outside lies below the river's level by: median {Middle(drops, 0.5f):F3} m, one in ten under {Middle(drops, 0.1f):F3} m, most {Middle(drops, 1f):F2} m; the river's depth there: median {Middle(depths, 0.5f):F2} m; share of the water that leaves: median {Middle(shares, 0.5f):P0}, most {Middle(shares, 1f):P0}; distance from the river's line to the way out: median {Middle(runs, 0.5f):F0} cells; {ways.Said()}");
    }

    /// <summary>The cell <paramref name="steps"/> main-donor steps upstream of <paramref name="c"/> (fewer where the river rises sooner); <paramref name="taken"/> says how many.</summary>
    private static int StepUp(int[] mainDonor, int c, int steps, out int taken)
    {
        taken = 0;
        while (taken < steps && mainDonor[c] >= 0)
        {
            c = mainDonor[c];
            taken++;
        }
        return c;
    }

    private static bool TouchesSea(bool[] sea, int i, int sizeX, int sizeZ)
    {
        int x = i % sizeX, z = i / sizeX;
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = x + dx, nz = z + dz;
                if (nx >= 0 && nz >= 0 && nx < sizeX && nz < sizeZ && sea[nz * sizeX + nx])
                    return true;
            }
        }
        return false;
    }
}
