using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using LivingLandscapes.Environment;
using LivingLandscapes.Geology;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace LivingLandscapes.DevTools;

/// <summary>
/// Checks the water invariants of Docs/GEOLOGY-RULES.md section 9 on a generated map and reports them for the export
/// summary, on the natural landform that water flows over: rivers never climb (1), channels
/// end at a base level (5), lakes lie in closed depressions (2).
/// </summary>
public static class Invariants
{
    /// <summary>Height differences below this (metres) count as level.</summary>
    private const float Tolerance = 0.05f;

    /// <summary>Hollows at least this deep (metres) and this large (cells) count as closed depressions.</summary>
    private const float DepressionDepth = 0.3f;
    private const int DepressionCells = 20;

    public static void Report(Map map, StringBuilder summary)
    {
        var environment = map.GetComponent<MapComponent_Environment>();
        if (environment == null || !environment.TryGetGrid(EnvironmentLayerDefOf.LL_Landform, out EnvironmentGrid landform))
            return;
        int sizeX = map.Size.x, sizeZ = map.Size.z;
        // Water flows downhill at its surface: the bed has pools and riffles, the surface never climbs.
        float[] surface = landform.ToArray();
        if (environment.TryGetGrid(EnvironmentLayerDefOf.LL_SurfaceWater, out EnvironmentGrid water))
        {
            float[] depth = water.ToArray();
            for (int i = 0; i < surface.Length; i++)
                surface[i] += depth[i];
        }
        RiverDownhill(map, surface, summary);
        EntryRiversJoin(map, summary);
        WorldRiversPassThrough(map, summary);
        MovingWaterFlows(map, summary);
        StandingAgrees(map, summary);
        GrainFinesDownstream(map, summary);
        SedimentLaws(map, summary);
        Lakes(map, landform.ToArray(), sizeX, sizeZ, summary);
        JunctionsHold(map, summary);
        RockIslandsInRivers(map, summary);
        WorldRiverWidth(map, summary);
        WorldDischargeReachesExit(map, summary);
        Accommodation(map, summary);
        StagesAgree(map, summary);
        TerrainInvariants.Report(map, landform.ToArray(), water?.ToArray(), summary);
        RiversCanFlood(map, summary);
    }

    /// <summary>
    /// Invariant 22 (owner 2026-12-29, issue 447): a river is a source of the Odyssey expansion's floods. The game's own flood is
    /// started and asked where its water would come from, then taken away before it spreads: the spring flood must start on the banks
    /// of moving water, the heavy-rain flood on the shores of fresh water. A flood that finds no source removes itself.
    /// </summary>
    private static void RiversCanFlood(Map map, StringBuilder summary)
    {
        const string Name = "invariant 22 (rivers are sources of floods)";
        if (!ModsConfig.OdysseyActive || !(map.TileInfo is RimWorld.Planet.SurfaceTile tile) || tile.Rivers.NullOrEmpty())
        {
            summary.AppendLine($"{Name}: not run | needs Odyssey and a world river on the tile");
            return;
        }
        int spring = FloodSources(map, "SeasonalFlood"), rain = FloodSources(map, "TorrentialRainFlood");
        if (spring < 0 || rain < 0)
        {
            summary.AppendLine($"{Name}: not run | the game's flood keeps its sources under another name than this check knows");
            return;
        }
        summary.AppendLine($"{Name}: {(spring > 0 && rain > 0 ? "ok" : "FAIL")} | the spring flood starts from {spring} cells, the heavy-rain flood from {rain}");
    }

    /// <summary>Cells the flood would start from; -1 when the game no longer has the field they are read from.</summary>
    private static int FloodSources(Map map, string defName)
    {
        Rand.PushState();
        try
        {
            Thing flood = GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed(defName), map.Center, map);
            var open = HarmonyLib.Traverse.Create(flood).Field("openCellWeights").GetValue<HashSet<IntVec3>[]>();
            int sources = open?.Sum(cells => cells?.Count ?? 0) ?? -1;
            if (!flood.Destroyed)
                flood.Destroy();
            return sources;
        }
        finally
        {
            Rand.PopState();
        }
    }

    /// <summary>
    /// Report only (issue 400, stage 0): how far the landscape model and the map's river step agree about water. The model's
    /// channel lines against the running water and all water on the finished map, and the hollows each stage kept closed,
    /// counted inside the map. No pass or fail: it measures, so the two stages can be brought to one water budget.
    /// </summary>
    private static void StagesAgree(Map map, StringBuilder summary)
    {
        ModelWaterOnMap model = LandscapeGenerator.ModelWater;
        if (model == null || !GeologicalTerrain.AppliesTo(map) || model.SizeX != map.Size.x || model.SizeZ != map.Size.z)
            return;
        int n = model.SizeX * model.SizeZ;
        var running = new bool[n];
        var anyWater = new bool[n];
        for (int i = 0; i < n; i++)
        {
            TerrainDef terrain = map.terrainGrid.TerrainAt(i);
            running[i] = terrain.IsRiver;
            anyWater[i] = terrain.IsWater;
        }
        var environment = map.GetComponent<MapComponent_Environment>();
        foreach (string line in StageAgreement.Lines(model, running, anyWater, environment?.PlannedSinks))
            summary.AppendLine(line);
        // A world river's width: what the plan gives its course against the channels the map's river step built for its water.
        RiverSystem rivers = environment?.PlannedRivers;
        if (rivers == null || rivers.WorldCourseWidths.Count == 0)
        {
            summary.AppendLine("stage agreement (report, issue 400): world river width: no world river course on this map");
            return;
        }
        float plannedWidest = rivers.WorldCourseWidths.Max(w => w.planned), plannedMean = rivers.WorldCourseWidths.Average(w => w.planned);
        var built = rivers.Channels.Where(c => c.VanillaWidth > 0f && c.MainWidth.Count > 0).SelectMany(c => c.MainWidth).ToList();
        summary.AppendLine(built.Count == 0
            ? FormattableString.Invariant($"stage agreement (report, issue 400): world river width: planned mean {plannedMean:F1}, widest {plannedWidest:F1} cells along the course; the map's river step built no channel for its water")
            : FormattableString.Invariant($"stage agreement (report, issue 400): world river width: planned mean {plannedMean:F1}, widest {plannedWidest:F1} cells along the course; the map's channels carrying its water are mean {built.Average():F1}, widest {built.Max():F1} cells{(plannedWidest > 0f ? FormattableString.Invariant($" ({built.Max() / plannedWidest:F2} times the widest planned)") : "")}"));
    }

    /// <summary>
    /// Invariants 1 and 5 over the planned channel network: walking each channel's centre line downstream inside
    /// the map, the water surface never climbs above the lowest point already passed (1); every channel ends at a base level: the channel it joins, the map
    /// edge, or standing water (5).
    /// </summary>
    private static void RiverDownhill(Map map, float[] h, StringBuilder summary)
    {
        RiverSystem rivers = map.GetComponent<MapComponent_Environment>()?.PlannedRivers;
        if (rivers == null || rivers.Channels.Count == 0)
            return;
        int steps = 0, climbing = 0, ended = 0;
        bool[] coast = Geology.Coastline.SeaCells(map);
        var stranded = new StringBuilder();
        float maxRise = 0f, length = 0f, straight = 0f;
        IntVec3 worst = IntVec3.Invalid, worstLow = IntVec3.Invalid;
        int worstChannel = -1;
        for (int k = 0; k < rivers.Channels.Count; k++)
        {
            RiverPlan plan = rivers.Channels[k];
            float lowest = float.MaxValue;
            int lowestIndex = -1;
            Vector2? first = null, last = null;
            for (int i = 0; i < plan.Main.Count - 1; i++)
            {
                Vector2 a = plan.Main[i], b = plan.Main[i + 1];
                float segment = (b - a).magnitude;
                for (float t = 0f; t < segment; t += 1f)
                {
                    Vector2 v = Vector2.Lerp(a, b, t / Mathf.Max(segment, 1e-3f));
                    if (!Inside(map, v))
                        continue;
                    int index = RiverGrid.Index(v, map.Size.x, map.Size.z);
                    if (rivers.ChannelOf[index] != k)
                        continue;
                    steps++;
                    if (h[index] > lowest + Tolerance)
                    {
                        climbing++;
                        if (h[index] - lowest > maxRise)
                        {
                            maxRise = h[index] - lowest;
                            worst = map.cellIndices.IndexToCell(index);
                            worstLow = map.cellIndices.IndexToCell(lowestIndex);
                            worstChannel = k;
                        }
                    }
                    if (h[index] < lowest)
                    {
                        lowest = h[index];
                        lowestIndex = index;
                    }
                }
                if (Inside(map, a) && Inside(map, b))
                {
                    first ??= a;
                    last = b;
                    length += segment;
                }
            }
            if (first.HasValue)
                straight += (last.Value - first.Value).magnitude;


            Vector2 mouth = plan.Main[plan.Main.Count - 1];
            int mouthIndex = RiverGrid.Index(mouth, map.Size.x, map.Size.z);
            // The coast counts with its beach: a stream ending on the sand runs on across it into the sea. A closed basin
            // that keeps its water (P23) is a base level too, though its pond may be too shallow to be a lake (#180).
            bool atBase = plan.Parent >= 0 || !Inside(map, mouth) || NearEdge(map, mouth, plan.NominalWidth)
                          || map.terrainGrid.TerrainAt(mouthIndex).IsWater || (coast != null && coast[mouthIndex])
                          || (rivers.Sink != null && rivers.Sink[mouthIndex]);
            if (atBase)
                ended++;
            else
                stranded.Append($" ({(int)mouth.x}, {(int)mouth.y}) on {map.terrainGrid.TerrainAt(mouthIndex).defName}, width {plan.NominalWidth:F1};");
        }
        summary.AppendLine($"invariant 1 (water flows downhill): {(climbing == 0 ? "ok" : "FAIL")} | {steps} centre-line cells in {rivers.Channels.Count} channels, " +
                           $"{climbing} above an upstream low point, max rise {maxRise:F2} m{(worst.IsValid ? $" at {worst} (channel {worstChannel}, width {rivers.Channels[worstChannel].NominalWidth:F0}, low point {worstLow}; surface {h[map.cellIndices.CellToIndex(worstLow)]:F2} then {h[map.cellIndices.CellToIndex(worst)]:F2}, water level {rivers.WaterLevel[map.cellIndices.CellToIndex(worstLow)]:F2} then {rivers.WaterLevel[map.cellIndices.CellToIndex(worst)]:F2})" : "")}");
        summary.AppendLine($"channels: {rivers.Channels.Count}, sinuosity {(straight > 1f ? length / straight : 1f):F2}, widths " +
                           string.Join(" ", rivers.Channels.ConvertAll(c => c.NominalWidth.ToString("F0"))));
        summary.AppendLine($"invariant 5 (channels end at a base level): {(ended == rivers.Channels.Count ? "ok" : "FAIL")} | {ended} of {rivers.Channels.Count} channels " +
                           "end in another channel, at the map edge, in standing water or in a closed basin" + (stranded.Length > 0 ? $"; ending on land:{stranded}" : ""));
    }

    /// <summary>
    /// Invariant 8: no cell is handed to the lake model yet counted as flowing water (#156). The channel stage leaves a cell to
    /// the lake model only where <see cref="Geology.Standing"/> holds, and the sediment budget treats every standing cell as
    /// a base level; the two must agree, or a channel, a lake and a marsh disagree about the same cell.
    /// </summary>
    private static void StandingAgrees(Map map, StringBuilder summary)
    {
        RiverSystem rivers = map.GetComponent<MapComponent_Environment>()?.PlannedRivers;
        if (rivers?.HandedToLake == null || rivers.CountedStanding == null)
            return;
        int handed = 0, flowing = 0, first = -1;
        for (int i = 0; i < rivers.HandedToLake.Length; i++)
        {
            if (!rivers.HandedToLake[i])
                continue;
            handed++;
            if (!rivers.CountedStanding[i])
            {
                flowing++;
                if (first < 0)
                    first = i;
            }
        }
        summary.AppendLine($"invariant 8 (one standing-water test): {(flowing == 0 ? "ok" : "FAIL")} | {handed} cells left to the lake model, " +
                           $"{flowing} of them counted as flowing water{(first >= 0 ? $" (first at {first % map.Size.x},{first / map.Size.x})" : "")}");
    }

    /// <summary>
    /// Invariants 15 to 20 (issue 379, owner decisions 2026-12-22): the sediment laws that replace "grain does not coarsen
    /// downstream" (<see cref="SedimentChecks"/>). Each law has two lines with their own verdict, one on what the river walk
    /// settled and one on what the laying step deposited, so a map that passes on "settled" and fails on "deposited" points at
    /// the laying step, and an accepted break of one half never covers the other.
    /// 15, 16: sediment types are conserved, one way down the size ladder (per cell, between cells, over the map).
    /// 17, 18: a type settles, and is laid, only where the flow allows (the settling length law with the threshold of motion).
    /// 19, 20: the load left after the bed takes its share is never coarser than the load that reached the cell (selective deposition).
    /// </summary>
    private static void SedimentLaws(Map map, StringBuilder summary)
    {
        RiverSystem rivers = map.GetComponent<MapComponent_Environment>()?.PlannedRivers;
        if (rivers == null || rivers.Channels.Count == 0)
            return;
        // The ground is built by several passes, each a river walk (what settled) and its laying step (what was deposited), on the
        // routing the water had then; the walk of the finished network lays nothing (one laying, one record). The checks judge
        // the last pass only (owner decision 2026-12-22): its walk for the "settled" lines, its laying step for the "deposited"
        // ones; the "settled" lines also read the finished network's walk (owner 2026-12-22: "Check it too").
        GrainLoads final = rivers.FinalGrains;
        var passes = new List<LaidPass>();
        if (rivers.LaidGrains != null || rivers.Laid != null)
            passes.Add(new LaidPass { Grains = rivers.LaidGrains, Books = rivers.Laid });
        string[] names =
        {
            "invariant 15 (settled: sediment types are conserved)",
            "invariant 16 (deposited: sediment types are conserved)",
            "invariant 17 (settled: a sediment type settles only where the flow allows)",
            "invariant 18 (deposited: a sediment type is laid only where the flow allows)",
            "invariant 19 (settled: the load left after the bed takes its share is never coarser than the load that arrived)",
            "invariant 20 (deposited: the load left after the bed takes its share is never coarser than the load that arrived)",
        };
        bool kept = final?.Added != null && passes != null;
        for (int i = 0; kept && i < passes.Count; i++)
            kept = passes[i].Grains?.Added != null && passes[i].Books?.Offered != null;
        if (!kept)
        {
            // Said, not left out: a missing line would read as "not failed".
            foreach (string name in names)
                summary.AppendLine($"{name}: not run | the sediment walk or a laying pass kept no books on this map");
            return;
        }
        int sizeX = map.Size.x;
        var classes = final.P.grains;
        string Units(float[] byClass)
        {
            var parts = new List<string>();
            for (int i = 0; i < byClass.Length; i++)
                parts.Add($"{classes[i].name} {byClass[i]:0.######}");
            return string.Join(", ", parts);
        }
        string Where(SedimentCheck r) => r.WorstCell >= 0
            ? $" at {r.WorstCell % sizeX},{r.WorstCell / sizeX} ({classes[r.WorstClass].name})"
            : r.WorstClass >= 0 ? $" ({classes[r.WorstClass].name})" : "";
        string Part(string what, SedimentCheck r, string unit, string byClass) =>
            $"{what}: {r.Breaks} of {r.Cells} break it" + (r.Breaks > 0 ? $", worst {r.Worst:0.######} {unit}{Where(r)}" : "") +
            (byClass != null ? $", {byClass} {Units(r.ByClass)}" : "") +
            (r.Skipped > 0 ? $", {r.Skipped} cells not measured (running water the walk recorded no flow for)" : "");
        // The net per size (out minus in) is printed whether or not the ladder holds: a coarse size losing mass to a finer one
        // keeps the ladder (grains wear down) but no law in the model wears grains today, so a figure other than 0 is worth seeing.
        const string Net = "out minus in per size";

        // Per line: the breaks and the full figures of every walk or pass measured (none is left out: the net per size, the cells
        // not measured and the units with no size on record are worth seeing whether or not that pass breaks the law).
        var counts = new List<string>[names.Length];
        var details = new List<string>[names.Length];
        var broken = new bool[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            counts[i] = new List<string>();
            details[i] = new List<string>();
        }
        void Keep(int line, string label, string detail, params SedimentCheck[] parts)
        {
            int breaks = 0;
            foreach (SedimentCheck r in parts)
                breaks += r.Breaks;
            broken[line] |= breaks > 0;
            counts[line].Add($"{label} {breaks}");
            details[line].Add($"{label}: {detail}");
        }
        void Measure(string label, GrainLoads g, LaidBooks b)
        {
            SedimentCheck settled = SedimentChecks.ConservationSettled(g), handed = SedimentChecks.HandedOn(g, b);
            Keep(0, label, Part("cells", settled, "units", Net) + "; " + Part("cells handed load", handed, "units", "handed on but never arrived"), settled, handed);
            SedimentCheck settles = SedimentChecks.SettlesWhereFlowAllows(g);
            Keep(2, label, Part("cells", settles, "units", settles.Breaks > 0 ? "beyond the law" : null), settles);
            SedimentCheck walkFines = SedimentChecks.LoadCarriedOn(g);
            Keep(4, label, Part("cells", walkFines, "of the load", walkFines.Breaks > 0 ? "carried on beyond its share" : null), walkFines);
            if (b == null)
                return;
            SedimentCheck laid = SedimentChecks.ConservationLaid(b), totals = SedimentChecks.MapTotalsLaid(b);
            Keep(1, label, Part("source cells", laid, "units", Net) + "; " + Part("sizes over the map", totals, "units", "on the ground and ended minus dropped") +
                           (b.UnplacedNoClass > 0f ? $"; {b.UnplacedNoClass:0.###} units dropped with no size on record" : ""), laid, totals);
            SedimentCheck lays = SedimentChecks.LaysWhereFlowAllows(g, b);
            Keep(3, label, Part("running-water and seep cells", lays, "units", lays.Breaks > 0 ? "beyond the law" : null) +
                           $"; report only, moved on for want of room (counted again at every cell it passes): {Units(SedimentChecks.MovedOnForWantOfRoom(b))}", lays);
            SedimentCheck laidFines = SedimentChecks.LoadCarriedOn(g, b);
            Keep(5, label, Part("cells", laidFines, "of the load", laidFines.Breaks > 0 ? "carried on beyond its share" : null) + LaidFiningDiagnosis(g, b, laidFines), laidFines);
        }
        // The finished network's walk lays nothing, so only the "settled" lines read it (owner 2026-12-22: check it too).
        if (passes.Count > 0)
            Measure("last pass", passes[0].Grains, passes[0].Books);
        Measure("finished network (lays nothing)", final, null);
        for (int i = 0; i < names.Length; i++)
        {
            // No laying pass ran (the feedback passes are switched off): nothing was deposited, said and not left out.
            if (counts[i].Count == 0)
                summary.AppendLine($"{names[i]}: not run | no pass laid sediment on this map (the feedback passes are off), so there is no deposit to measure");
            else
                summary.AppendLine($"{names[i]}: {(broken[i] ? "FAIL" : "ok")} | {string.Join(" | ", details[i])}");
        }
    }

    /// <summary>
    /// Diagnosis for invariant 20 (the fining check on the laying step) (measurement only): of the cells that break it, how many picked up sediment
    /// from their own ground (and how much of their load that was), how many had load the laws said to lay that found no room, and
    /// how many had load carried to them because it found no room upstream.
    /// </summary>
    private static string LaidFiningDiagnosis(GrainLoads g, LaidBooks b, SedimentCheck laidFines)
    {
        if (laidFines.Breaks == 0)
            return "";
        int k = g.Count, eroding = 0, noRoom = 0, carriedIn = 0, neither = 0, still = 0;
        double pickedShare = 0;
        // Per size at the breaking cells: what the laws said to lay and what the ground took (the rest found no room).
        double[] due = new double[k], took = new double[k];
        foreach (int c in laidFines.BreakCells)
        {
            float added = 0f, load = 0f, refused = 0f, carried = 0f;
            for (int i = 0; i < k; i++)
            {
                if (g.Walked[c])
                {
                    added += g.Added[i][c];
                    load += g.DropLoad[i][c];
                }
                refused += Mathf.Max(0f, b.Due[i][c] - (float)b.Laid[i][c]);
                carried += b.Carried[i][c];
                due[i] += b.Due[i][c];
                took[i] += (float)b.Laid[i][c];
            }
            bool wantsRoom = refused > SedimentChecks.RoundingGuard(load), gotCarried = carried > SedimentChecks.RoundingGuard(load);
            if (added > SedimentChecks.RoundingGuard(load))
            {
                eroding++;
                pickedShare += load > 0f ? added / load : 0f;
            }
            if (wantsRoom) noRoom++;
            if (gotCarried) carriedIn++;
            if (!wantsRoom && !gotCarried) neither++;
            if (b.Kind[c] == LaidBooks.StillWater) still++;
        }
        return $"; of the {laidFines.BreakCells.Count} cells that break it: {noRoom} had sediment due to be laid that found no room, {carriedIn} received sediment that found no room upstream, " +
               $"{neither} neither; {eroding} picked up sediment from their own ground (on average {(eroding > 0 ? 100.0 * pickedShare / eroding : 0):0.#}% of their load), {still} are still water; at those cells the ground took, of what was due per size: {string.Join(", ", System.Linq.Enumerable.Range(0, k).Select(i => $"{g.P.grains[i].name} {took[i]:0.##} of {due[i]:0.##}"))}";
    }

    /// <summary>
    /// Old check 9, report only since issue 379 (grain does not coarsen downstream, HYDRO-UNIFICATION S3 #186): walking each channel from its source to its mouth,
    /// the running mean of the deposit grain index must not climb above the lowest mean already passed by more than
    /// <see cref="SedimentSettings.coarsenTolerance"/>. A river drops its gravel first and its sand and fines last, so its deposits
    /// fine toward the mouth; gravel turning up downstream of sand breaks the settling order. The running mean restarts where another
    /// channel brings its load in (<see cref="RiverPlan.Parent"/>): a tributary arriving with gravel makes the bed coarser at the
    /// junction legitimately, and the reach below is measured from that mixed load (#186), starting at the first cell below the
    /// junction cell (L17). The grain index is the mean grain of the deposit the channel itself laid on each cell, before other
    /// channels' deposits mix in (owner decision 2026-12-12, L17: <see cref="RiverSystem.OwnGrainSize"/>, <see cref="ChannelDeposit"/>);
    /// until L17 it read the finished, mixed bed (<see cref="RiverSystem.GrainSize"/>), which blamed a river for gravel a
    /// neighbouring channel spread on it. The walk is the channel centre line, as in invariant 1. Evaluated on every map (the
    /// grain classes are the only sediment path since grain-6, #186).
    /// </summary>
    private static void GrainFinesDownstream(Map map, StringBuilder summary)
    {
        RiverSystem rivers = map.GetComponent<MapComponent_Environment>()?.PlannedRivers;
        if (rivers == null || rivers.Channels.Count == 0)
            return;
        if (rivers.OwnGrainSize == null || rivers.OwnAlluvium == null)
        {
            // Said, not left out: a missing line would read as "not failed" (L17 review).
            summary.AppendLine("old check 9, report only (grain does not coarsen downstream): not measured | the channels' own deposits were not recorded on this map");
            return;
        }
        float tolerance = new SedimentSettings().coarsenTolerance;
        // Junction cells, where a channel brings its load into another (RiverPlan.Parent): invariant 9 restarts its running
        // mean there, because a tributary arriving with gravel is a new source, not the receiving river coarsening (#186).
        var inflow = new bool[rivers.ChannelOf.Length];
        int measured = 0, coarsening = 0, worstChannel = -1, nearMouth = 0, flaggedReceiving = 0, worstPeakAt = -1, worstLen = 0;
        float worst = 0f;
        // The trial beside this check (owner 2026-12-18): see TrialCoarsening. Its own counts; it changes nothing above.
        GrainLoads final = rivers.FinalGrains;
        float[] pull = null;
        bool[] trialInflow = null;
        if (final?.Speed != null && final.Walked != null && final.Donors != null)
        {
            pull = new float[rivers.ChannelOf.Length];
            for (int c = 0; c < pull.Length; c++)
                pull[c] = final.Walked[c] ? final.Speed[c] : float.NaN;
            trialInflow = new bool[pull.Length];
        }
        int trialMeasured = 0, trialFlagged = 0, trialWorstChannel = -1, trialAlsoFlagged = 0, trialWorstAt = -1;
        float trialWorst = 0f;
        var trialNames = new StringBuilder();
        List<int> worstCells = null;
        var detail = new StringBuilder();
        for (int k = 0; k < rivers.Channels.Count; k++)
        {
            RiverPlan plan = rivers.Channels[k];
            var cells = new List<int>();
            int previous = -1;
            for (int i = 0; i < plan.Main.Count - 1; i++)
            {
                Vector2 a = plan.Main[i], b = plan.Main[i + 1];
                float segment = (b - a).magnitude;
                for (float t = 0f; t < segment; t += 1f)
                {
                    Vector2 v = Vector2.Lerp(a, b, t / Mathf.Max(segment, 1e-3f));
                    if (!Inside(map, v))
                        continue;
                    int index = RiverGrid.Index(v, map.Size.x, map.Size.z);
                    if (rivers.ChannelOf[index] != k || index == previous)
                        continue;
                    previous = index;
                    cells.Add(index);
                }
            }
            // Mark this channel's junction cells: the cell of its walk nearest the mouth of every channel that joins it.
            for (int j = 0; j < rivers.Channels.Count; j++)
            {
                RiverPlan child = rivers.Channels[j];
                if (child.Parent != k || child.Main.Count == 0)
                    continue;
                Vector2 mouth = child.Main[child.Main.Count - 1];
                int nearest = -1;
                float best = float.MaxValue;
                foreach (int c in cells)
                {
                    float d = (new Vector2(c % map.Size.x, c / map.Size.x) - mouth).sqrMagnitude;
                    if (d < best)
                    {
                        best = d;
                        nearest = c;
                    }
                }
                if (nearest >= 0)
                    inflow[nearest] = true;
            }
            int worstAt;
            float rise = GrainLoads.WorstDownstreamCoarsening(cells, rivers.OwnGrainSize, rivers.OwnAlluvium, inflow, out worstAt, new SedimentSettings().minDepositShare, new SedimentSettings().depositGapCells);
            if (pull != null)
            {
                // The plan's junctions and the cells the walk itself hands a second load to.
                foreach (int c in cells)
                    trialInflow[c] = inflow[c] || final.Donors[c] > 1;
                float trial = GrainLoads.WorstCoarseningUnderWeakerWater(cells, rivers.OwnGrainSize, rivers.OwnAlluvium, trialInflow, pull, out int trialAt,
                    new SedimentSettings().minDepositShare, new SedimentSettings().depositGapCells);
                if (!float.IsNaN(trial))
                {
                    trialMeasured++;
                    if (trial > tolerance)
                    {
                        trialFlagged++;
                        if (!float.IsNaN(rise) && rise > tolerance)
                            trialAlsoFlagged++;
                        if (trialFlagged <= 6)
                            trialNames.Append($" ch{k}({trial:F2} at ({cells[trialAt] % map.Size.x},{cells[trialAt] / map.Size.x}), speed {pull[cells[trialAt]]:F2})");
                    }
                    if (trial > trialWorst)
                    {
                        trialWorst = trial;
                        trialWorstChannel = k;
                        trialWorstAt = cells[trialAt];
                    }
                }
            }
            if (float.IsNaN(rise))
                continue;
            measured++;
            if (rise > tolerance)
            {
                coarsening++;
                // #186 diagnosis: does the flagged climb peak at this channel's own mouth (a junction bar laid in the channel
                // that joins, where its flow slows entering the confluence) or mid-channel (a junction the walk failed to excuse)?
                if (worstAt >= cells.Count - 4)
                    nearMouth++;
                foreach (int c in cells)
                    if (inflow[c])
                    {
                        flaggedReceiving++;
                        break;
                    }
                if (coarsening <= 4) // the line stays readable: the first four flagged channels are named with what the climb looks like
                {
                    int junction = NearestInflow(cells, inflow, worstAt);
                    detail.Append($" ch{k}(w{plan.NominalWidth:F0}, {cells.Count} cells, climb {rise:F2}, peaks " +
                                  $"{Mathf.Max(cells.Count - 1 - worstAt, 0)} above mouth, " +
                                  (junction >= 0 ? $"nearest tributary {Mathf.Abs(worstAt - junction)} cells {(junction <= worstAt ? "above" : "below")} the peak" : "no tributary on this channel") +
                                  $", grain {GrainAround(rivers, cells, worstAt)};");
                }
            }
            if (rise > worst)
            {
                worst = rise;
                worstChannel = k;
                worstPeakAt = worstAt;
                worstLen = cells.Count;
                worstCells = cells;
            }
        }
        // Report only since issue 379 (owner decision 2026-12-22): a finer deposit upstream of a coarser one breaks no law, so this
        // tendency no longer passes or fails a map; invariants 15 to 20 (SedimentLaws) do. The line avoids the words the battery
        // reads as a verdict.
        summary.AppendLine($"old check 9, report only (grain does not coarsen downstream): {(coarsening == 0 ? "within" : "over")} its old limit | {measured} of {rivers.Channels.Count} channels with deposits measured, " +
                           $"running mean grain climbs at most {worst:F2} over the {tolerance:F2} allowed" +
                           $"{(worstChannel >= 0 ? $" (channel {worstChannel}, width {rivers.Channels[worstChannel].NominalWidth:F0})" : "")}" +
                            $"{(coarsening == 0 ? "" : $"; diagnosis: worst climb peaks {Mathf.Max(worstLen - 1 - worstPeakAt, 0)} walk cells above channel {worstChannel}'s mouth of {worstLen} cells, " +
                            $"{nearMouth} of {coarsening} flagged channels peak within 3 cells of their mouth, {flaggedReceiving} receive a tributary" +
                            (detail.Length > 0 ? $"; flagged:{detail}" : "") +
                            $"; profile of ch{worstChannel} (source to mouth, < marks the peak of the climb, * a junction cell): " +
                            GrainProfile(rivers, worstCells, worstPeakAt, inflow))}");
        // The trial's own line. The words "ok" and "FAIL" are kept out of it on purpose: it is not a gate, and the battery's
        // pass/fail report reads those words.
        if (pull != null)
            summary.AppendLine($"trial 9b (grain coarsens only where the water is stronger; reported beside invariant 9, not a gate): " +
                               $"{(trialFlagged == 0 ? "clear" : "flagged")} | {trialMeasured} channels measured, {trialFlagged} flagged over the same {tolerance:F2}" +
                               $" ({trialAlsoFlagged} of them also flagged by invariant 9, which flags {coarsening}), worst {trialWorst:F2}" +
                               (trialWorstChannel >= 0 ? $" (channel {trialWorstChannel} at ({trialWorstAt % map.Size.x},{trialWorstAt / map.Size.x}))" : "") +
                               (trialNames.Length > 0 ? $"; flagged:{trialNames}" : "") +
                               "; strength is the finished network's water speed, while the deposits were laid over the passes");
        // Its own line, so the line above stays as it was (grain order 4, #186: measurement only). Printed for the worst channel
        // whether or not it fails, so a map that passes by a small margin can be compared with one that fails.
        if (worstCells != null && worstPeakAt >= 0 && rivers.FinalGrains?.Slope != null)
            summary.AppendLine($"old check 9 cells around the peak (#186 grain order 4, ch{worstChannel} climb {worst:F2}, {(worst > tolerance ? "over" : "within")} its old limit): " +
                               PeakTable(rivers, worstCells, worstPeakAt, inflow, map.Size.x) + ReachStart(rivers, worstCells, inflow, map.Size.x));
    }

    /// <summary>
    /// The cell the climbing reach starts at: its own deposit against the thickness below which the check ignores a deposit, and what
    /// the sediment walk itself dropped there (nothing: the bed only spread there from a neighbour). Measurement only.
    /// </summary>
    private static string ReachStart(RiverSystem rivers, List<int> cells, bool[] inflow, int sizeX)
    {
        var settings = new SedimentSettings();
        GrainLoads.WorstDownstreamCoarsening(cells, rivers.OwnGrainSize, rivers.OwnAlluvium, inflow, out _, out int start, out float cutOff,
            settings.minDepositShare, settings.depositGapCells);
        if (start < 0)
            return "";
        int c = cells[start];
        float dropped = 0f;
        foreach (float[] deposit in rivers.FinalGrains.Deposit)
            dropped += deposit[c];
        return $"; the reach starts {start} cells from the source at ({c % sizeX},{c / sizeX}) with {rivers.OwnAlluvium[c] * 100f:F1} cm of grain " +
               $"{rivers.OwnGrainSize[c]:F2} (deposits under {cutOff * 100f:F1} cm are ignored; the walk dropped {dropped:G3} there)";
    }

    /// <summary>Cells either side of a climb's peak in <see cref="PeakTable"/>.</summary>
    private const int PeakWindow = 6;

    /// <summary>
    /// #186 grain order 4 (measurement only): the cells <see cref="PeakWindow"/> either side of the peak of a channel's grain
    /// climb, as the final sediment walk saw them (<see cref="RiverSystem.FinalGrains"/>): reach slope, speed (m/s), depth (m),
    /// the deposit of each grain class (budget units, coarsest first), the share of the cell's load picked up there against
    /// carried in from upstream, the number of network cells that hand it their load (more than one: a tributary joins), and the
    /// spread alluvium's grain index and thickness (cm), and the part of it the channel itself laid (its own grain and cm), which
    /// invariant 9 walks since L17. Then the same means above the peak and from the
    /// peak down, so it can be read whether the climb follows the slope and the local pick-up, the order the classes settle,
    /// or a tributary.
    /// What the columns measure (review of grain order 4):
    /// - The deposit columns and the gravel share are the final walk's raw drop per class (<see cref="GrainLoads.Deposit"/>),
    ///   before the feedback zeroes it on cells that are not moving water and before Spread; the layer grain and alluvium at the
    ///   end of each row are after both (every channel's deposit mixed); the own grain and cm after them are the part laid from this
    ///   channel's own cells, which invariant 9 walks (L17). They can disagree: a climb in the own grain with no matching drop was
    ///   laid there by this channel's spread from another of its cells (upstream or downstream), not dropped there.
    /// - "picked up here" includes the load of a river entering from the world map and gouged ground, so at an entry cell
    ///   imported load reads as local pick-up.
    /// - "donors" counts every walked network cell that hands its load on, so a one-cell side rill counts as a tributary.
    /// - "(junction of the walk)" marks invariant 9's own junction cell: the cell nearest the mouth of a channel that joins this
    ///   one in the channel plans (<see cref="RiverPlan.Parent"/>), where the running mean restarts. It is not the sediment walk's
    ///   junction; that is donors of 2 or more.
    /// - The status word in the line (FAIL or ok) repeats invariant 9's verdict for this channel; run-parallel's results table
    ///   picks up any line containing FAIL, so a failing grain map shows this line there as well as the invariant 9 line.
    /// </summary>
    private static string PeakTable(RiverSystem rivers, List<int> cells, int at, bool[] inflow, int sizeX)
    {
        GrainLoads g = rivers.FinalGrains;
        int k = g.Count;
        var rows = new StringBuilder();
        rows.Append("offset (x,z) slope speed depth | deposit ");
        for (int j = 0; j < k; j++)
            rows.Append(j > 0 ? "/" : "").Append(g.P.grains[j].name);
        rows.Append(" | picked up here % of load | donors | layer grain, alluvium cm | own grain, own cm;");
        // Means above the peak ([at - window, at)) and from the peak down ([at, at + window]).
        float[] slopeSum = new float[2], pickSum = new float[2], coarseSum = new float[2], depSum = new float[2];
        int[] count = new int[2];
        int joins = 0;
        int lo = Mathf.Max(at - PeakWindow, 0), hi = Mathf.Min(at + PeakWindow, cells.Count - 1);
        for (int i = lo; i <= hi; i++)
        {
            int c = cells[i];
            rows.Append($" {i - at:+0;-0;0} ({c % sizeX},{c / sizeX})");
            bool junction = (inflow != null && inflow[c]) || g.Donors[c] > 1;
            if (junction)
                joins++;
            if (g.Walked == null || !g.Walked[c])
            {
                rows.Append(" not walked by the sediment budget");
            }
            else
            {
                float load = g.PickedUp[c] + g.CarriedIn[c];
                float pick = load > 0f ? g.PickedUp[c] / load : 0f;
                rows.Append($" {g.Slope[c]:F4} {g.Speed[c]:F2} {g.Depth[c]:F2} |");
                float dep = 0f;
                for (int j = 0; j < k; j++)
                {
                    rows.Append(j > 0 ? "/" : " ").Append(g.Deposit[j][c].ToString("G3"));
                    dep += g.Deposit[j][c];
                }
                rows.Append($" | {100f * pick:F0}% | {g.Donors[c]}{(inflow != null && inflow[c] ? " (junction of the walk)" : "")}");
                int side = i < at ? 0 : 1;
                count[side]++;
                slopeSum[side] += g.Slope[c];
                pickSum[side] += pick;
                depSum[side] += dep;
                coarseSum[side] += dep > 0f ? g.Deposit[0][c] / dep : 0f;
            }
            bool laid = rivers.Alluvium[c] > 0f;
            rows.Append(laid ? $" | {rivers.GrainSize[c]:F2}, {rivers.Alluvium[c] * 100f:F0}" : " | -");
            // What invariant 9 walks since L17: the part of that bed the channel itself laid.
            bool own = rivers.OwnAlluvium != null && rivers.OwnAlluvium[c] > 0f;
            rows.Append(own ? $" | {rivers.OwnGrainSize[c]:F2}, {rivers.OwnAlluvium[c] * 100f:F0}" : " | -");
            if (g.HollowDepth != null && g.HollowDepth[c] > 0.01f)
                rows.Append($" | in a filled hollow {g.HollowDepth[c]:F2} m deep");
            rows.Append(i == at ? " <peak;" : ";");
        }
        string Means(int side) => count[side] == 0 ? "no walked cells"
            : $"slope {slopeSum[side] / count[side]:F4}, picked up {100f * pickSum[side] / count[side]:F0}%, deposit {depSum[side] / count[side]:G3} " +
              $"of which {g.P.grains[0].name} {100f * coarseSum[side] / count[side]:F0}%";
        rows.Append($" means above the peak: {Means(0)}; from the peak down: {Means(1)}; {joins} cells in the window where a tributary joins");
        return rows.ToString();
    }

    /// <summary>A channel walk as two number rows, source to mouth: the deposit grain index in hundredths and the alluvium thickness in
    /// centimetres ("-" where the cell holds no alluvium), the peak of the flagged climb marked <c>&lt;</c> and junction cells <c>*</c>.
    /// #186 diagnosis: whether a flagged coarse stretch is a thick bar laid where the channel steepens, a thin lag left where the water
    /// picks up again, or the bar of the junction just below or above it.</summary>
    private static string GrainProfile(RiverSystem rivers, List<int> cells, int at, bool[] inflow)
    {
        if (cells == null || cells.Count == 0)
            return "nothing to print";
        var grain = new StringBuilder("grain ");
        var thick = new StringBuilder("alluvium cm ");
        for (int i = 0; i < cells.Count; i++)
        {
            int c = cells[i];
            if (i > 0)
            {
                grain.Append(' ');
                thick.Append(' ');
            }
            bool laid = rivers.OwnAlluvium[c] > 0f; // what invariant 9 walks: the channel's own deposit (L17)
            grain.Append(laid ? ((int)(rivers.OwnGrainSize[c] * 100f)).ToString() : "-");
            thick.Append(laid ? ((int)(rivers.OwnAlluvium[c] * 100f)).ToString() : "-");
            if (i == at)
            {
                grain.Append('<');
                thick.Append('<');
            }
            if (inflow != null && inflow[c])
            {
                grain.Append('*');
                thick.Append('*');
            }
        }
        return grain.Append(" | ").Append(thick).ToString();
    }

    /// <summary>Index in the channel walk of the junction cell nearest walk cell <paramref name="at"/>, or -1 when the channel
    /// receives no tributary (#186 diagnosis: how far a flagged climb sits from the junction the walk excuses).</summary>
    private static int NearestInflow(List<int> cells, bool[] inflow, int at)
    {
        int nearest = -1, best = int.MaxValue;
        for (int i = 0; i < cells.Count; i++)
        {
            if (inflow == null || !inflow[cells[i]])
                continue;
            int d = Mathf.Abs(i - at);
            if (d < best)
            {
                best = d;
                nearest = i;
            }
        }
        return nearest;
    }

    /// <summary>The deposit grain index of the nine walk cells centred on walk cell <paramref name="at"/> ("-" where the cell holds
    /// no deposit): whether a flagged climb is one coarse outlier or a stretch of coarse bed (#186 diagnosis).</summary>
    private static string GrainAround(RiverSystem rivers, List<int> cells, int at)
    {
        int lo = Mathf.Max(at - 4, 0), hi = Mathf.Min(at + 4, cells.Count - 1);
        var profile = new StringBuilder();
        for (int i = lo; i <= hi; i++)
        {
            if (i > lo)
                profile.Append(' ');
            int c = cells[i];
            profile.Append(rivers.OwnAlluvium[c] > 0f ? rivers.OwnGrainSize[c].ToString("F2") : "-"); // the channel's own deposit (L17)
        }
        return profile.ToString();
    }

    /// <summary>
    /// Invariant 6: every cell of moving water has a flow direction in vanilla's flow map (so it animates, turns
    /// watermills and carries items). Also reports the river graph's size: vanilla's flow debug view draws nothing on
    /// a map whose river graph is empty, whatever the flow map holds.
    /// </summary>
    private static void MovingWaterFlows(Map map, StringBuilder summary)
    {
        List<float> flow = map.waterInfo.riverFlowMap;
        int moving = 0, flowing = 0;
        foreach (IntVec3 cell in map.AllCells)
        {
            if (!cell.GetTerrain(map).IsRiver)
                continue;
            moving++;
            int f = (cell.x * map.Size.z + cell.z) * 2;
            if (flow != null && f + 1 < flow.Count && !float.IsNaN(flow[f]) && (flow[f] != 0f || flow[f + 1] != 0f))
                flowing++;
        }
        summary.AppendLine($"invariant 6 (moving water flows): {(flowing == moving ? "ok" : "FAIL")} | {flowing} of {moving} moving water cells have a flow direction; " +
                           $"river graph {map.waterInfo.riverGraph?.Count ?? 0} segments");
    }

    /// <summary>
    /// Invariant 7 (#69): on a tile where two or more world rivers enter the map, every one of them joins the exit river
    /// on the map. Following Parent links from an entering channel must reach the world river's own channel, and each
    /// joining point (the tributary's last point) must lie inside the map: a tributary that leaves by the map edge, or
    /// joins outside it, fails. Printed as "not run" on tiles with fewer than two entering world rivers.
    /// The count of entering world rivers comes from the world (the tile's river links, as the generator reads them), not from
    /// the planned channels: a world river that never became a channel is a river that did not join, and counting only channels
    /// would hide exactly that case (#69: rx5a35v on SmallHills has two inflows but plans one entry).
    /// </summary>
    private static void EntryRiversJoin(Map map, StringBuilder summary)
    {
        RiverSystem rivers = map.GetComponent<MapComponent_Environment>()?.PlannedRivers;
        if (rivers == null)
            return;
        List<RiverPlan> channels = rivers.Channels;
        int entering = 0, joined = 0, grazing = 0;
        var lost = new StringBuilder();
        var parent = new int[channels.Count];
        var isWorldRiver = new bool[channels.Count];
        var endsInside = new bool[channels.Count];
        for (int k = 0; k < channels.Count; k++)
        {
            parent[k] = channels[k].Parent;
            isWorldRiver[k] = channels[k].WorldRiver;
            endsInside[k] = channels[k].Main.Count > 0 && Inside(map, channels[k].Main[channels[k].Main.Count - 1]);
        }
        for (int k = 0; k < channels.Count; k++)
        {
            if (!(channels[k].VanillaWidth > 0f && channels[k].WorldEntry))
                continue;
            bool joins = RiverEntryRules.Joins(k, parent, isWorldRiver, endsInside);
            // A river that enters and leaves again within a few cells of the same edge never crossed the map: the world river it
            // would join runs on the neighbouring tile there, so it has nothing to join here.
            if (!joins && StaysOnEdge(map, channels, k, EdgeBand))
            {
                grazing++;
                continue;
            }
            entering++;
            if (joins)
                joined++;
            else
                lost.Append($" channel {k} (width {channels[k].VanillaWidth:F0}, from {PointOf(channels[k].Main, true)} to {PointOf(channels[k].Main, false)}, via {Chain(channels, k)});");
        }
        int worldInflows = WorldContext.For(map, 1f).RiverInflows.Count - LandscapeGenerator.InflowsAtSea - grazing;
        int expected = Mathf.Max(worldInflows, entering);
        if (expected < 2)
        {
            summary.AppendLine($"invariant 7 (world rivers join on the map): not run ({expected} entering)");
            return;
        }
        string unplanned = entering < expected ? $"; {expected - entering} of the world's {expected} inflows never became a channel" : "";
        summary.AppendLine($"invariant 7 (world rivers join on the map): {(joined == expected ? "ok" : "FAIL")} | {joined} of {expected} entering world rivers join the exit river on the map " +
                           $"({entering} planned as channels)" + (lost.Length > 0 ? $"; not joining:{lost}" : "") + unplanned);
    }

    /// <summary>The share of a world river's course that may be a thread (local pinches: islands, bars).</summary>
    private const float ThreadsAllowed = 0.2f;

    /// <summary>
    /// Invariant 13: a world river is as wide on the map as its discharge planned it. Along its course, the water cells across
    /// the flow, and the dry bars of its own bed between its banks (it is drawn at its ordinary level, <see cref="RiverSystem.Bed"/>)
    /// where the placed ground is sand, gravel or mud, are counted from the map's terrain (<see cref="WorldWidthMath"/>); fails when more than
    /// <see cref="ThreadsAllowed"/> of the course is a thread, or where a river's water does not run unbroken from one end of its course to the other. The width of the water alone is reported. Not run where the map has no world river course.
    /// </summary>
    private static void WorldRiverWidth(Map map, StringBuilder summary)
    {
        RiverSystem rivers = map.GetComponent<MapComponent_Environment>()?.PlannedRivers;
        if (rivers == null)
            return;
        int sizeX = map.Size.x, sizeZ = map.Size.z, measured = 0, threads = 0, narrowWater = 0, without = 0;
        float plannedSum = 0f, placedSum = 0f, waterSum = 0f;
        foreach ((int cell, float planned, Vector2 across) in rivers.WorldCourseWidths)
        {
            if (planned < WorldWidthMath.MinPlanned)
                continue;
            int placed = WorldWidthMath.WetAcross(cell % sizeX, cell / sizeX, across.x, across.y, planned, sizeX, sizeZ,
                i => map.terrainGrid.TerrainAt(i).IsWater || rivers.DryBed(i) && GroundCovers.IsRiverBedTerrain(map.terrainGrid.TerrainAt(i), map.cellIndices.IndexToCell(i), map));
            int water = WorldWidthMath.WetAcross(cell % sizeX, cell / sizeX, across.x, across.y, planned, sizeX, sizeZ, i => map.terrainGrid.TerrainAt(i).IsWater);
            measured++;
            waterSum += water;
            if (water == 0)
                without++;
            if (WorldWidthMath.IsThread(water, planned))
                narrowWater++;
            plannedSum += planned;
            placedSum += placed;
            if (WorldWidthMath.IsThread(placed, planned))
                threads++;
        }
        if (measured == 0)
        {
            summary.AppendLine("invariant 13 (world rivers keep their width): not run | no world river course of a measurable width on this map");
            return;
        }
        // One body of water reaches between the river's banks, as far as the river is drawn (half its width and half a cell from the line; owner 2027-01-02), at both ends of each course: a bar may cover the planned line, but the water runs past it.
        GridMath.LabelRegions(i => map.terrainGrid.TerrainAt(i).IsWater, sizeX, sizeZ, out int[] body, diagonals: true);
        var broken = new StringBuilder();
        foreach ((int first, float firstWidth, int last, float lastWidth) in rivers.WorldCourseEnds)
        {
            if (!WorldWidthMath.BodiesNear(first, TerrainChannels.DrawnEdge(firstWidth), body, sizeX, sizeZ).Overlaps(WorldWidthMath.BodiesNear(last, TerrainChannels.DrawnEdge(lastWidth), body, sizeX, sizeZ)))
                broken.Append($" ({first % sizeX}, {first / sizeX}) to ({last % sizeX}, {last / sizeX})");
        }
        float share = (float)threads / measured;
        summary.AppendLine($"invariant 13 (world rivers keep their width): {(share <= ThreadsAllowed && broken.Length == 0 ? "ok" : "FAIL")} | {share:P0} of {measured} course cells are under half their planned width from bank to bank " +
                           $"(allowed {ThreadsAllowed:P0}); mean planned {plannedSum / measured:F1}, mean from bank to bank {placedSum / measured:F1} cells; " +
                           $"{rivers.WorldCourseEnds.Count} courses, {(broken.Length == 0 ? "each with unbroken water from end to end" : "water broken on" + broken)}; {without} course cells lie under a bar with the water beside them; " +
                           $"water alone: mean {waterSum / measured:F1} cells, {(float)narrowWater / measured:P0} of the course under half the planned width");
    }

    /// <summary>
    /// Invariant 14: a world river's discharge reaches its exit (conservation of water). Each river's water is followed down
    /// the final routing (<see cref="WorldDischarge"/>); the share ending in the exit crossing, the connected stretch of water
    /// on the map edge where the world course leaves (for a sea exit also any water ending in the map's open sea, owner decision 2026-12-22), must be 1 within
    /// rounding. The model takes no lake, seepage or evaporation loss from a world river's water, and the line says so.
    /// </summary>
    private static void WorldDischargeReachesExit(Map map, StringBuilder summary)
    {
        RiverSystem rivers = map.GetComponent<MapComponent_Environment>()?.PlannedRivers;
        if (rivers == null)
            return;
        const string Name = "invariant 14 (world discharge reaches its exit)";
        if (rivers.WorldDischarge.Count == 0 || rivers.WorldCourseEnd < 0)
        {
            summary.AppendLine($"{Name}: not run | {(rivers.WorldDischarge.Count == 0 ? "no world river's water enters or rises on this map" : "no world river course on this map")}");
            return;
        }
        int sizeX = map.Size.x, sizeZ = map.Size.z;
        HashSet<int> crossing = ExitCrossing(map, rivers.WorldCourseEnd);
        bool ok = true;
        var shares = new StringBuilder();
        foreach (WorldRiverWater river in rivers.WorldDischarge)
        {
            double share = river.ShareReaching(crossing.Contains, rivers.WorldExitSea);
            bool all = System.Math.Abs(share - 1.0) <= WorldDischarge.Rounding;
            ok &= all;
            shares.Append(river.Entry < 0 ? " river rising on the map" : $" river entering at ({river.Entry % sizeX}, {river.Entry / sizeX})");
            shares.Append($": share {share:F3}");
            if (!all)
            {
                // The largest places the rest ends up, for the diagnosis.
                var lost = river.Ends.FindAll(e => !crossing.Contains(e.cell) && !(rivers.WorldExitSea != null && rivers.WorldExitSea[e.cell]));
                lost.Sort((a, b) => b.water.CompareTo(a.water));
                foreach ((int cell, double water, bool _) in lost.GetRange(0, System.Math.Min(3, lost.Count)))
                    shares.Append($", {water / river.Discharge:F3} ends at ({cell % sizeX}, {cell / sizeX})");
            }
            shares.Append(';');
        }
        int exitX = rivers.WorldCourseEnd % sizeX, exitZ = rivers.WorldCourseEnd / sizeX;
        summary.AppendLine($"{Name}: {(ok ? "ok" : "FAIL")} |{shares} exit crossing at ({exitX}, {exitZ}){(rivers.WorldExitSea != null ? " in the sea" : "")}; " +
                           "booked losses: lake storage 0, seepage 0, evaporation 0 (the model takes none from a world river)");
    }

    /// <summary>The cell the world course ends in and, on the map edge, the water connected to it along the edge.</summary>
    private static HashSet<int> ExitCrossing(Map map, int end)
    {
        int sizeX = map.Size.x, sizeZ = map.Size.z;
        var crossing = new HashSet<int> { end };
        var queue = new List<int> { end };
        for (int head = 0; head < queue.Count; head++)
        {
            int x = queue[head] % sizeX, z = queue[head] / sizeX;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= sizeX || nz >= sizeZ || !Outlets.IsEdge(nz * sizeX + nx, sizeX, sizeZ))
                        continue;
                    int i = nz * sizeX + nx;
                    if (map.terrainGrid.TerrainAt(i).IsWater && crossing.Add(i))
                        queue.Add(i);
                }
            }
        }
        return crossing;
    }

    /// <summary>Rock strength (0..1, <see cref="EnvironmentLayerDefOf.LL_RockStrength"/>) from which an island counts as hard rock.</summary>
    private const float HardRock = 0.7f;
    private const int IslandMinCells = 4, IslandMaxCells = 4000;

    /// <summary>
    /// Invariant 12 (#60, bedrock anabranching): where a river runs round an island of hard rock, the water on both sides of it
    /// goes the same way: it split upstream of the rock and rejoins below it. An island is a patch of dry land with no cell on the
    /// map edge, ringed by water that is mostly moving (a channel); hard rock when the mean rock strength of its cells is at least
    /// <see cref="HardRock"/>. Fails when a hard-rock island's ring is not through-flowing: the mean flow of the ring's moving cells
    /// is taken as the river's direction and every ring cell must point within 100 degrees of it on at least 80% of the ring
    /// (a closed circulation or still water would fail). Silent when there is no channel network; reports the counts as information
    /// (a map may have no hard-rock island at all).
    /// </summary>
    private static void RockIslandsInRivers(Map map, StringBuilder summary)
    {
        var environment = map.GetComponent<MapComponent_Environment>();
        RiverSystem rivers = environment?.PlannedRivers;
        if (rivers == null || rivers.Channels.Count == 0 || rivers.ChannelOf == null || rivers.Flow == null
            || !environment.TryGetGrid(EnvironmentLayerDefOf.LL_RockStrength, out EnvironmentGrid strengthGrid))
            return;
        int sx = map.Size.x, sz = map.Size.z, n = sx * sz;
        float[] strength = strengthGrid.ToArray();
        var water = new bool[n];
        for (int i = 0; i < n; i++)
            water[i] = map.terrainGrid.TerrainAt(i).IsWater;
        var seen = new bool[n];
        var queue = new List<int>();
        int[] step = { 1, -1, sx, -sx };
        int islands = 0, hard = 0, hardInRivers = 0, throughFlowing = 0, hardTouchingRivers = 0;
        var broken = new StringBuilder();
        for (int start = 0; start < n; start++)
        {
            if (seen[start] || water[start])
                continue;
            queue.Clear();
            queue.Add(start);
            seen[start] = true;
            bool touchesEdge = false;
            float strengthSum = 0f;
            var ring = new HashSet<int>();
            for (int head = 0; head < queue.Count; head++)
            {
                int c = queue[head];
                int x = c % sx, z = c / sx;
                if (x == 0 || z == 0 || x == sx - 1 || z == sz - 1)
                    touchesEdge = true;
                strengthSum += strength[c];
                for (int d = 0; d < 4; d++)
                {
                    int nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0), nz = z + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= sx || nz >= sz)
                        continue;
                    int q = c + step[d];
                    if (water[q])
                        ring.Add(q);
                    else if (!seen[q])
                    {
                        seen[q] = true;
                        queue.Add(q);
                    }
                }
            }
            if (touchesEdge || queue.Count < IslandMinCells || queue.Count > IslandMaxCells || ring.Count == 0)
                continue;
            islands++;
            if (strengthSum / queue.Count < HardRock)
                continue;
            hard++;
            int moving = 0;
            Vector2 mean = Vector2.zero;
            foreach (int q in ring)
            {
                if (rivers.ChannelOf[q] < 0 || (rivers.Still != null && rivers.Still[q]))
                    continue;
                moving++;
                mean += rivers.Flow[q];
            }
            if (moving > 0)
                hardTouchingRivers++;
            if (moving < ring.Count * 0.7f || mean.sqrMagnitude < 1e-6f)
                continue;
            hardInRivers++;
            mean.Normalize();
            int agree = 0;
            foreach (int q in ring)
                if (rivers.ChannelOf[q] >= 0 && Vector2.Dot(rivers.Flow[q], mean) > -0.17f)
                    agree++;
            if (agree >= moving * 0.8f)
                throughFlowing++;
            else
                broken.Append($" island of {queue.Count} cells at ({queue[0] % sx}, {queue[0] / sx}): {agree} of {moving} ring cells flow with the river;");
        }
        summary.AppendLine($"invariant 12 (rivers split round hard rock and rejoin): {(broken.Length == 0 ? "ok" : "FAIL")} | {islands} islands in water, {hard} of hard rock, " +
                           $"{hardTouchingRivers} of those touch a river's water and {hardInRivers} are ringed by one, {throughFlowing} with water flowing past on both sides" + (broken.Length > 0 ? $"; not flowing past:{broken}" : ""));
    }

    /// <summary>
    /// Invariant 10 (CONFLUENCE-ZONES acceptance, #20, #220): the channel below a junction is not narrower than its widest arm; the
    /// scour hole is deepest at the junction; every junction that shaped zones laid deposit in them. Silent when the map has no
    /// junctions. The width check is the model's channel width (the painted channel also depends on bars, which the owner checks by eye).
    /// </summary>
    private static void JunctionsHold(Map map, StringBuilder summary)
    {
        JunctionAudit a = map.GetComponent<MapComponent_Environment>()?.PlannedRivers?.Junctions;
        if (a == null || a.Joins == 0)
            return;
        bool ok = a.Narrowed == 0 && a.ScourOffCentre == 0;
        summary.AppendLine($"invariant 10 (junctions): {(ok ? "ok" : "FAIL")} | {a.Joins} junctions of moving water, {a.Narrowed} with the joined channel narrower than 0.8 of the widest arm " +
                           $"(worst {a.WorstWidthRatio:F2}); {a.Zoned} shaped zones ({a.Holes} with a scour hole of 1.5x depth or more), {a.ScourOffCentre} with the scour not deepest at the junction, {a.NoDeposit} laid no deposit (a zone deposits only where the load exceeds the slow water's capacity: information); {a.DepositAtJoins / System.Math.Max(a.DepositTotal, 1e-6f):P1} of the network's deposit falls in the zones");
    }

    /// <summary>
    /// D5 accommodation (#186, step W4): what the feedback passes did to standing-water beds, and the check that must hold:
    /// channel cells whose water level is higher than the level upstream
    /// (K, must be 0). A bed may rise toward the water surface it stands under, but the water surface must never climb downstream.
    /// </summary>
    private static void Accommodation(Map map, StringBuilder summary)
    {
        RiverSystem rivers = map.GetComponent<MapComponent_Environment>()?.PlannedRivers;
        if (rivers == null || rivers.Channels == null || rivers.Channels.Count == 0)
            return;
        int climbs = 0;
        for (int k = 0; k < rivers.Channels.Count; k++)
            climbs += Hydraulics.WaterLevelClimbs(rivers.Channels[k].Main, rivers.ChannelOf, k, rivers.WaterLevel,
                map.Size.x, map.Size.z, Tolerance);
        // A fed lake now fills across the standing-water line (room + crossing epsilon), so "still standing at the end" is 0 for
        // lakes that were fed enough and > 0 only where the sediment supply ran out before the lake filled (D5 #186).
        summary.AppendLine($"accommodation: {rivers.AccommodationRaisedCells} standing cells raised, {rivers.AccommodationRaisedVolume:0} m3, " +
                           $"{rivers.AccommodationStillStanding} still standing at the end (0 where the deposits fed the lake enough, more only where the supply ran out), " +
                           $"{climbs} channel cells whose water level is higher than the level upstream");
    }

    /// <summary>
    /// Invariant 11 (#235): every world river passes through the map. It enters on the side of the map the world map shows it
    /// coming from, and the river that leaves leaves where the world's raw facts put it (<see cref="RiverExitRule"/>, read
    /// here and not taken from the generator): in the sea, or on the side of its downstream link, at the map edge or in the sea;
    /// it never ends inside the map. No river comes in twice (<see cref="RiverSystem.WorldEdgeSources"/>).
    /// Unlike invariant 7 this also covers a tile with a single world river.
    /// "Side" is the direction from the map centre (dot product with the world's heading at least <see cref="SideDot"/>).
    /// </summary>
    private static void WorldRiversPassThrough(Map map, StringBuilder summary)
    {
        RiverSystem rivers = map.GetComponent<MapComponent_Environment>()?.PlannedRivers;
        if (rivers == null)
            return;
        WorldContext world = WorldContext.For(map, 1f);
        if (!world.HasRiver || !ExpectedExit(map, out bool expectSea, out Vector2 expectHeading, summary))
        {
            summary.AppendLine("invariant 11 (world rivers pass through the map): not run | exit expected: none (no world river on this tile)");
            return;
        }
        bool[] sea = Coastline.SeaCells(map);
        int sizeX = map.Size.x;
        var centre = new Vector2(map.Size.x / 2f, map.Size.z / 2f);
        List<RiverPlan> channels = rivers.Channels;
        int exits = 0, exitsOk = 0, entries = 0, entriesOk = 0;
        var bad = new StringBuilder();
        for (int k = 0; k < channels.Count; k++)
        {
            RiverPlan plan = channels[k];
            if (!plan.WorldRiver || plan.Main.Count == 0)
                continue;
            if (plan.Parent < 0)
            {
                exits++;
                Vector2 end = plan.Main[plan.Main.Count - 1];
                bool atEdge = !Inside(map, end) || NearEdge(map, end, EdgeBand);
                // An expected sea exit must reach ocean water on the map: the coast's sea cells include the beach band. Checked on the
                // drawn map, after every deposit is laid: the river's own water must run on into the ocean, so a sand flat or bar laid
                // across the channel's end (which leaves ocean a few cells away but the river closed off) fails.
                bool atSea = expectSea ? WaterReachesOcean(map, plan.Main) : NearSea(map, sea, end, 3);
                bool side = !expectSea && Vector2.Dot((end - centre).normalized, expectHeading) >= SideDot;
                if (atSea || (atEdge && side))
                    exitsOk++;
                else
                    bad.Append($" channel {k} leaves {(!(atEdge || atSea) ? "nowhere: it ends inside the map" : expectSea ? "over land, not into the sea" : "on the wrong side")} at {PointOf(plan.Main, false)};");
            }
            if (plan.VanillaWidth > 0f && plan.WorldEntry)
            {
                entries++;
                Vector2 start = plan.Main[0];
                bool onSide = world.RiverInflows.Exists(i => Vector2.Dot((start - centre).normalized, i.From.normalized) >= SideDot);
                if (onSide && (!Inside(map, start) || NearEdge(map, start, EdgeBand)))
                    entriesOk++;
                else
                    bad.Append($" channel {k} enters at {PointOf(plan.Main, true)}, not on a side the world map brings a river from;");
            }
        }
        if (exits + entries == 0)
        {
            summary.AppendLine("invariant 11 (world rivers pass through the map): not run | no world river channel on this map");
            return;
        }
        // Each world river comes in once: no more places bringing world water in across the edge than the world map has rivers.
        int worldRivers = world.RiverInflows.Count;
        // It may come in along a channel that joins the one leaving, so every channel counts here.
        if (worldRivers > LandscapeGenerator.InflowsAtSea && !channels.Exists(c => c.WorldEntry))
            bad.Append($" the world map has {worldRivers} rivers coming in and none enters;");
        if (rivers.WorldEdgeSources > worldRivers)
            bad.Append($" {rivers.WorldEdgeSources} places bring world river water in across the edge, the world map has {worldRivers} rivers coming in;");
        string expected = expectSea ? "sea" : FormattableString.Invariant($"link ({expectHeading.x:F2},{expectHeading.y:F2})");
        summary.AppendLine($"invariant 11 (world rivers pass through the map): {(bad.Length == 0 ? "ok" : "FAIL")} | exit expected: {expected}; {exitsOk} of {exits} world rivers leave there, " +
                           $"{entriesOk} of {entries} enter on a side the world map brings a river from" + (bad.Length > 0 ? $"; {bad}" : ""));
    }

    /// <summary>
    /// The exit the world's raw facts give this tile (<see cref="RiverExitRule"/>), and those facts as a summary line, the
    /// source of the rule's test fixtures. False where the tile has no river link.
    /// </summary>
    private static bool ExpectedExit(Map map, out bool sea, out Vector2 heading, StringBuilder summary)
    {
        sea = false;
        heading = Vector2.zero;
        if (!(map.TileInfo is SurfaceTile surface) || surface.Rivers.NullOrEmpty())
            return false;
        var neighbours = new List<PlanetTile>();
        Find.WorldGrid.GetTileNeighbors(map.Tile, neighbours);
        bool coastal = neighbours.Exists(n => Find.WorldGrid[n].WaterCovered);
        bool delta = surface.Mutators.Any(m => m.defName == "RiverDelta");
        var links = new List<RiverExitRule.Link>();
        foreach (SurfaceTile.RiverLink link in surface.Rivers)
        {
            var other = (SurfaceTile)Find.WorldGrid[link.neighbor];
            links.Add(new RiverExitRule.Link
            {
                Heading = Find.WorldGrid.GetHeadingFromTo(map.Tile, link.neighbor),
                RiverDist = other.riverDist,
                Water = other.WaterCovered,
            });
        }
        if (!RiverExitRule.TryExpected(links, delta, coastal, out sea, out float degrees))
            return false;
        heading = sea ? Vector2.zero : new Vector2(Mathf.Sin(degrees * Mathf.Deg2Rad), Mathf.Cos(degrees * Mathf.Deg2Rad));
        var seaHeadings = neighbours.FindAll(n => Find.WorldGrid[n].WaterCovered).ConvertAll(n => Find.WorldGrid.GetHeadingFromTo(map.Tile, n));
        summary.AppendLine(FormattableString.Invariant(
            $"world river facts: coastal {coastal}, RiverDelta {delta}, sea headings [{string.Join(" ", seaHeadings.ConvertAll(h => h.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)))}], links (heading/riverDist/water) ") +
            string.Join(" ", links.ConvertAll(l => FormattableString.Invariant($"{l.Heading:F1}/{l.RiverDist}/{l.Water}"))));
        return true;
    }

    /// <summary>Dot product of unit directions from the map centre above which a river counts as being on the world's side (about 60 degrees).</summary>
    private const float SideDot = 0.5f;

    /// <summary>
    /// True when the drawn water of a river reaches ocean terrain: from the last point of <paramref name="course"/> whose terrain is
    /// water (walking back from its end), water cells joined side by side are followed until an ocean cell is met. Land between the
    /// river's water and the sea (a deposit laid across the mouth) stops the walk.
    /// </summary>
    private static bool WaterReachesOcean(Map map, List<Vector2> course)
    {
        IntVec3 start = IntVec3.Invalid;
        for (int k = course.Count - 1; k >= 0 && !start.IsValid; k--)
        {
            var c = new IntVec3(Mathf.RoundToInt(course[k].x), 0, Mathf.RoundToInt(course[k].y));
            if (c.InBounds(map) && map.terrainGrid.TerrainAt(c).IsWater)
                start = c;
        }
        if (!start.IsValid)
            return false;
        var seen = new bool[map.Size.x * map.Size.z];
        var queue = new Queue<IntVec3>();
        queue.Enqueue(start);
        seen[map.cellIndices.CellToIndex(start)] = true;
        while (queue.Count > 0)
        {
            IntVec3 c = queue.Dequeue();
            TerrainDef t = map.terrainGrid.TerrainAt(c);
            if (t.IsOcean)
                return true;
            foreach (IntVec3 d in GenAdj.CardinalDirections)
            {
                IntVec3 q = c + d;
                if (!q.InBounds(map))
                    continue;
                int i = map.cellIndices.CellToIndex(q);
                if (seen[i] || !map.terrainGrid.TerrainAt(q).IsWater)
                    continue;
                seen[i] = true;
                queue.Enqueue(q);
            }
        }
        return false;
    }

    /// <summary>True when a sea cell lies within <paramref name="reach"/> cells of the point (a river's last point is the cell before the sea).</summary>
    private static bool NearSea(Map map, bool[] sea, Vector2 v, int reach)
    {
        if (sea == null)
            return false;
        int cx = Mathf.RoundToInt(v.x), cz = Mathf.RoundToInt(v.y);
        for (int dz = -reach; dz <= reach; dz++)
        {
            for (int dx = -reach; dx <= reach; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if (x >= 0 && z >= 0 && x < map.Size.x && z < map.Size.z && sea[z * map.Size.x + x])
                    return true;
            }
        }
        return false;
    }

    /// <summary>Cells from the map edge within which a river that enters and leaves counts as running along the edge.</summary>
    private const float EdgeBand = 4f;

    /// <summary>True when every point of the channel and of the channels it runs into lies within <paramref name="band"/> of the map edge.</summary>
    private static bool StaysOnEdge(Map map, List<RiverPlan> channels, int k, float band)
    {
        for (int step = 0; step < channels.Count && k >= 0; step++, k = channels[k].Parent)
        {
            foreach (Vector2 v in channels[k].Main)
            {
                if (Inside(map, v) && !NearEdge(map, v, band))
                    return false;
            }
        }
        return true;
    }

    private static bool NearEdge(Map map, Vector2 v, float distance) =>
        v.x < distance || v.y < distance || v.x > map.Size.x - distance || v.y > map.Size.z - distance;

    /// <summary>The Parent links from a channel, each with its last point, for the log of a channel that does not join.</summary>
    private static string Chain(List<RiverPlan> channels, int k)
    {
        var chain = new StringBuilder();
        for (int step = 0; step < channels.Count && k >= 0; step++)
        {
            chain.Append($"{k}{(channels[k].WorldRiver ? "=world" : "")} ends {PointOf(channels[k].Main, false)}");
            k = channels[k].Parent;
            chain.Append(k >= 0 ? " > " : ", leaves the map");
        }
        return chain.ToString();
    }

    private static string PointOf(List<Vector2> line, bool first) =>
        line.Count == 0 ? "none" : $"({line[first ? 0 : line.Count - 1].x:F0}, {line[first ? 0 : line.Count - 1].y:F0})";

    private static bool Inside(Map map, Vector2 v) => v.x >= 0f && v.y >= 0f && v.x < map.Size.x && v.y < map.Size.z;

    /// <summary>
    /// Invariant 2: every body of still water lies in a closed depression (the depression-filled surface stands above
    /// it). Also counts the closed depressions that hold no water, the candidates for lakes (W6). Depressions are filled
    /// toward the map's base levels (#97): water ponded behind an edge's base level lies in a depression too.
    /// </summary>
    private static void Lakes(Map map, float[] h, int sizeX, int sizeZ, StringBuilder summary)
    {
        float[] filled;
        Geology.Drainage drainage = map.GetComponent<MapComponent_Environment>()?.PlannedDrainage;
        if (drainage != null && drainage.Ground.Length == h.Length)
        {
            // The map's own drainage (#98): the full-precision landform and the spill levels every layer used.
            h = drainage.Ground;
            filled = drainage.Spill;
        }
        else
        {
            filled = (float[])h.Clone();
            float[] baseLevel = map.GetComponent<MapComponent_Environment>()?.PlannedBaseLevels;
            if (baseLevel != null)
                Geology.Outlets.Fill(filled, sizeX, sizeZ, baseLevel, 0f);
            else
                GridMath.FillDepressions(filled, sizeX, sizeZ, _ => false, 0f);
        }
        TerrainDef[] terrain = map.terrainGrid.topGrid;
        bool[] coast = Geology.Coastline.SeaCells(map);
        // Open still water only: marsh is wet ground (floodplains, seeps), not a lake. Water under a natural roof is a cave
        // pool (vanilla's Caves mutator paints them in its tunnels): the landform there is the rock above, not the cave floor.
        // Water inside a generated structure's room is built, not natural (vanilla's toxic water rooms in ruins). A hot
        // spring is fed from below, not held by a rim, so it needs no depression.
        RoofGrid roofs = map.roofGrid;
        RiverSystem rivers = map.GetComponent<MapComponent_Environment>()?.PlannedRivers;
        var built = new bool[h.Length];
        foreach (LayoutStructureSketch sketch in map.layoutStructureSketches)
            foreach (LayoutRoom room in sketch.structureLayout?.Rooms ?? new List<LayoutRoom>())
                foreach (CellRect rect in room.rects)
                    foreach (IntVec3 c in rect.ClipInsideMap(map))
                        built[map.cellIndices.CellToIndex(c)] = true;
        bool StillWater(int i) => terrain[i] != null && terrain[i].IsWater && !terrain[i].IsRiver && !terrain[i].IsOcean
                                  && terrain[i] != TerrainDefOf.Marsh && !(roofs.RoofAt(i)?.isNatural ?? false) && !built[i]
                                  && terrain[i] != TerrainDefOf.HotSpring;

        int lakeCount = GridMath.LabelRegions(StillWater, sizeX, sizeZ, out int[] lakeLabels);
        var lakeDepth = new float[lakeCount];
        var lagoon = new bool[lakeCount];
        var lakeCells = new int[lakeCount];
        var lakeTerrain = new TerrainDef[lakeCount];
        var lakeAt = new IntVec3[lakeCount];
        for (int i = 0; i < h.Length; i++)
        {
            int l = lakeLabels[i];
            if (l < 0)
                continue;
            lakeCells[l]++;
            if (lakeTerrain[l] == null)
                lakeAt[l] = map.cellIndices.IndexToCell(i);
            lakeTerrain[l] ??= terrain[i];
            lakeDepth[l] = Mathf.Max(lakeDepth[l], filled[i] - h[i]);
            // Still water that touches the ocean lies at sea level, open to it: a lagoon, part of the sea. The coast's own
            // water counts too, ocean or not: on a Lakeshore tile the coast is a lake, painted as lake water, and its pieces
            // along the map edge belong to the lake beyond it.
            lagoon[l] |= coast != null && coast[i];
            if (!lagoon[l])
                GridMath.ForEachNeighbour(i, sizeX, sizeZ, nb => lagoon[l] |= terrain[nb] != null && terrain[nb].IsOcean);
            // A pool of a channel (a lake its river rises in or runs through) that touches the channel's flowing water at its
            // own level is held up by the river, not by a rim: part of the river, which invariant 1 checks. A pool above its
            // river still fails.
            if (!lagoon[l] && rivers != null && rivers.ChannelOf[i] >= 0 && !float.IsNaN(rivers.WaterLevel[i]))
            {
                int channel = rivers.ChannelOf[i];
                float level = rivers.WaterLevel[i];
                GridMath.ForEachNeighbour(i, sizeX, sizeZ, nb => lagoon[l] |= rivers.ChannelOf[nb] == channel && !rivers.Still[nb]
                    && rivers.WaterLevel[nb] >= level - Tolerance);
            }
        }
        int lakes = 0, inDepression = 0, lagoons = 0;
        var failing = new StringBuilder();
        int firstFailing = -1;
        var failingLabels = new List<int>();
        for (int l = 0; l < lakeCount; l++)
        {
            if (lakeCells[l] < DepressionCells)
                continue;
            lakes++;
            if (lakeDepth[l] > Tolerance)
                inDepression++;
            else if (lagoon[l])
            {
                inDepression++;
                lagoons++;
            }
            else
            {
                failing.Append($" {lakeTerrain[l].defName} x{lakeCells[l]} at {lakeAt[l].x},{lakeAt[l].z}");
                if (firstFailing < 0)
                    firstFailing = l;
                failingLabels.Add(l);
            }
        }

        int hollowCount = GridMath.LabelRegions(i => filled[i] - h[i] > Tolerance, sizeX, sizeZ, out int[] hollowLabels);
        var hollowDepth = new float[hollowCount];
        var hollowCells = new int[hollowCount];
        var hollowWet = new bool[hollowCount];
        for (int i = 0; i < h.Length; i++)
        {
            int l = hollowLabels[i];
            if (l < 0)
                continue;
            hollowCells[l]++;
            hollowDepth[l] = Mathf.Max(hollowDepth[l], filled[i] - h[i]);
            hollowWet[l] |= terrain[i] != null && terrain[i].IsWater;
        }
        int hollows = 0, dryHollows = 0, hollowArea = 0;
        for (int l = 0; l < hollowCount; l++)
        {
            if (hollowCells[l] < DepressionCells || hollowDepth[l] < DepressionDepth)
                continue;
            hollows++;
            hollowArea += hollowCells[l];
            if (!hollowWet[l])
                dryHollows++;
        }
        summary.AppendLine($"invariant 2 (lakes in depressions): {(inDepression == lakes ? "ok" : "FAIL")} | " +
                           $"{inDepression} of {lakes} still-water bodies (>= {DepressionCells} cells) lie in a closed depression or open to the sea or their river ({lagoons} lagoons and river pools); " +
                           $"{hollows} closed depressions >= {DepressionDepth} m deep ({hollowArea} cells), {dryHollows} hold no water" +
                           (failing.Length > 0 ? $"; not in a depression:{failing}" : ""));
        // Its own line, so the line above stays byte-identical to main while the check passes.
        if (firstFailing >= 0)
            summary.AppendLine($"invariant 2 diagnosis: {FailingLake(firstFailing, lakeLabels, h, filled, rivers, sizeX, sizeZ)}");
        // #186 grain order 4 (measurement only, grain classes on): for every failing body, what each aggradation pass did to its
        // bed and water surface and to the moving water beside it, and the grain of what it laid there. Own lines; the first
        // four bodies.
        if (rivers?.Aggradation != null)
        {
            for (int f = 0; f < failingLabels.Count && f < 4; f++)
            {
                int l = failingLabels[f];
                float bedSum = 0f, spillSum = 0f;
                for (int i = 0; i < h.Length; i++)
                    if (lakeLabels[i] == l)
                    {
                        bedSum += h[i];
                        spillSum += filled[i];
                    }
                summary.AppendLine($"invariant 2 pass history (#186 grain order 4) {lakeTerrain[l].defName} x{lakeCells[l]} at {lakeAt[l].x},{lakeAt[l].z}: " +
                                   AggradationDiagnosis.History(i => lakeLabels[i] == l, rivers.Aggradation, sizeX, sizeZ, rivers.FinalGrains?.P.grains) +
                                   $"; final map: bed {bedSum / lakeCells[l]:F2}, spill surface {spillSum / lakeCells[l]:F2}");
            }
        }
    }

    /// <summary>
    /// #186 diagnosis (C4): a body of still water that lies in no closed depression and is not open to the sea or held up by
    /// its river. Says how much of it the channel network covers, how high its own water stands and how high the flowing water
    /// beside it stands: a pool whose bed its river built up above the reach below reads as water standing above the water
    /// beside it, water painted where no channel runs reads as cells outside the network.
    /// </summary>
    private static string FailingLake(int label, int[] lakeLabels, float[] h, float[] filled, RiverSystem rivers,
        int sizeX, int sizeZ)
    {
        int cells = 0, inChannel = 0, flowingNeighbours = 0;
        float deepest = 0f, levelMin = float.MaxValue, levelMax = float.MinValue;
        float besideMin = float.MaxValue, besideMax = float.MinValue;
        var channels = new Dictionary<int, int>();
        for (int i = 0; i < lakeLabels.Length; i++)
        {
            if (lakeLabels[i] != label)
                continue;
            cells++;
            deepest = Mathf.Max(deepest, filled[i] - h[i]);
            if (rivers == null)
                continue;
            GridMath.ForEachNeighbour(i, sizeX, sizeZ, nb =>
            {
                if (lakeLabels[nb] == label || rivers.ChannelOf[nb] < 0 || rivers.Still[nb] || float.IsNaN(rivers.WaterLevel[nb]))
                    return;
                flowingNeighbours++;
                besideMin = Mathf.Min(besideMin, rivers.WaterLevel[nb]);
                besideMax = Mathf.Max(besideMax, rivers.WaterLevel[nb]);
            });
            int channel = rivers.ChannelOf[i];
            if (channel < 0)
                continue;
            inChannel++;
            channels[channel] = channels.TryGetValue(channel, out int seen) ? seen + 1 : 1;
            float level = rivers.WaterLevel[i];
            if (float.IsNaN(level))
                continue;
            levelMin = Mathf.Min(levelMin, level);
            levelMax = Mathf.Max(levelMax, level);
        }
        var byChannel = new StringBuilder();
        foreach (KeyValuePair<int, int> pair in channels)
            byChannel.Append($"ch {pair.Key} x{pair.Value} ");
        bool anyLevel = levelMax >= levelMin;
        string water = anyLevel ? $"water stands {levelMin:F2} to {levelMax:F2}" : "no water level of its own";
        string beside = flowingNeighbours == 0 ? "touches no flowing water"
            : $"touches {flowingNeighbours} flowing cells at {besideMin:F2} to {besideMax:F2}"
              + (anyLevel ? $", so its surface stands {levelMin - besideMax:F2} m above the highest water beside it" : "");
        return $"{cells} cells, {inChannel} of them in the channel network" +
               (byChannel.Length > 0 ? $" [{byChannel.ToString().Trim()}]" : " (none: painted where no channel runs)") +
               $", hollow at most {deepest:F2} m, {water}; {beside}.";
    }
}
