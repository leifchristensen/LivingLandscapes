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
        int sizeX, int sizeZ, TerrainChannelSettings p, RiverSystem system)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var lines = new List<string>();
        lines.Add(string.Format(inv,
            "water energy turns: {0} channel cells turned over {1:0} deg (summed over {2} impact passes), {3} over the bank's strength: " +
            "{4} cut through ({5} of those removed no ground), {6} deflected (removed nothing)",
            impact.Turned, p.impact.minTurn, impact.Passes, impact.Over, impact.Cuts, impact.CutsRemovingNothing, impact.Deflected));

        float[] speeds = Hydraulics.Speeds(cells, receiver, secondary, secondaryShare, discharge, filled, depth, sizeX, p.impact.manningN);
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
            // The same entry load the sediment budget adds (Sediment.Deposits / DepositsByClass): channel cells outside standing water only.
            float load = inNetwork[c] && !still
                ? (float)Principles.SedimentTransport.GradedEntryLoad(p.sediment.capacityPerPower, q,
                    Hydraulics.ReachSlope(c, receiver, filled, sizeX, filled.Length, baseLevel), p.sediment.entryGrade)
                : 0f;
            string where = RiverEntryRules.IsEdgeCell(c, sizeX, sizeZ) ? "edge" : "inside";
            entries.Add(string.Format(inv, "({0},{1}) {2} flow {3:0.0} load {4:0.00}", c % sizeX, c / sizeX, where, q, load));
        }
        lines.Add("water energy entry load: " + (entries.Count == 0 ? "no world river enters" : $"{entries.Count} world-river entries: " + string.Join("; ", entries)));
        return lines;
    }

    /// <summary>A step a report counts as a step (m). Report only: a figure to count by, chosen by eye, not a check and not a limit on any map.</summary>
    private const float CountedStep = 0.3f;

    /// <summary>
    /// Report only (issue #403, owner 2026-12-26: the junction is at the bank): where a tributary reaches a wider river, how
    /// many cells of its own channel lie inside the river's water (<see cref="ChannelReach.InsideWider"/>) before the routing
    /// joins it to another channel's line, how high the routing surface stands at the bank (the tributary's last cell outside
    /// the river) above the river's line where it enters, and the angle it arrives at, read at the bank and read where the
    /// junction laws read it today (its last cell). Changes nothing.
    /// </summary>
    private static string BankJunctionReport(List<int> cells, int[] receiver, int[] main, float[] width, float[] bankAmplitude, bool[] moving,
        float[] filled, Vector2[] direction, int sizeX, int sizeZ)
    {
        int[] stream = ChannelReach.Streams(cells, receiver, main);
        int[] host = ChannelReach.InsideWider(cells, stream, width, c => moving[c] ? DrawnReach(width[c], bankAmplitude[c]) : 0f, sizeX, sizeZ);
        var steps = new List<float>();
        var inside = new List<float>();
        var atBank = new List<float>();
        var atLine = new List<float>();
        string worst = "";
        float worstStep = 0f;
        int begunInside = 0;
        foreach (int j in cells)
        {
            int r = receiver[j];
            // A tributary's last cell: it runs inside a wider river's water, and the cell it drains to has another cell as its main donor.
            if (r < 0 || !moving[j] || !moving[r] || main[r] == j || main[r] < 0 || host[j] < 0)
                continue;
            // Up the tributary to the first of its cells outside every wider river's water: the bank. The cell before it is where it enters.
            int b = j, entry = j, within = 0;
            while (b >= 0 && host[b] >= 0)
            {
                entry = b;
                within++;
                b = main[b];
            }
            if (b < 0)
            {
                begunInside++;
                continue;
            }
            int river = host[entry];
            float step = filled[b] - filled[river];
            steps.Add(step);
            inside.Add(within);
            atBank.Add(Vector2.Angle(direction[b], direction[river]));
            atLine.Add(Vector2.Angle(direction[j], direction[r]));
            if (step > worstStep)
            {
                worstStep = step;
                worst = FormattableString.Invariant($"; highest step {step:F2} m at ({b % sizeX}, {b / sizeX}), tributary {width[b]:F1} cells wide into a river {width[river]:F1} cells wide");
            }
        }
        string begun = begunInside > 0 ? FormattableString.Invariant($"; {begunInside} more channels begin inside a wider river's water") : "";
        if (steps.Count == 0)
            return "no tributary reaches the water of a wider river inside the map" + begun;
        float Middle(List<float> v, float share)
        {
            var sorted = new List<float>(v);
            sorted.Sort();
            return sorted[Mathf.Min(sorted.Count - 1, (int)(sorted.Count * share))];
        }
        return FormattableString.Invariant(
            $"{steps.Count} tributaries reach a wider river; step down to the river's level at the bank: median {Middle(steps, 0.5f):F2} m, nine in ten under {Middle(steps, 0.9f):F2} m, highest {Middle(steps, 1f):F2} m, {steps.Count(s => s > CountedStep)} over {CountedStep:F1} m; cells of the tributary's own channel inside the river's water: median {Middle(inside, 0.5f):F0}, most {Middle(inside, 1f):F0}; angle to the river read at the bank: median {Middle(atBank, 0.5f):F0} degrees, read at its last cell: median {Middle(atLine, 0.5f):F0} degrees{worst}{begun}");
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
