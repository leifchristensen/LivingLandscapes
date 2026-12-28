using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace LivingLandscapes.Geology;

/// <summary>
/// The map's channels, from the landform's own drainage (Docs/WATER-AUDIT.md, reset steps 1 and 2). Water runs down
/// the steepest descent of the depression-filled landform; a channel forms wherever the discharge it gathers passes a
/// threshold, so channels follow the valleys the erosion model cut and bend with the terrain's own relief. Water
/// entering from beyond the map (world rivers, the region's channels) adds its discharge where it enters. Width and
/// depth follow discharge (hydraulic geometry), depth also stream power, each roughened by low-frequency noise as
/// vanilla does. The water surface is the filled landform, which never rises downstream (rule W1); where a channel
/// crosses a hollow deeper than itself the lake model fills the hollow instead.
///
/// The work is split by stage into partial files: Drain (where water enters and runs), Route (how much each cell
/// carries), Shape (width, depth, regimes), Impact (deflect or erode), Trace (channel plans), Paint (carving, springs,
/// bars) and Report (log measures). <see cref="Build"/> runs them in order, three routing passes, and logs the result.
/// </summary>
public static partial class TerrainChannels
{
    /// <summary>Lowers <paramref name="height"/> into channel beds and returns the channels with their per-cell water.</summary>
    /// <param name="courses">The erosion model's channels: where water enters from beyond the map, and the world river's class.</param>
    /// <param name="riverCentre">Where world rivers meet (map cells); a world river rising on the map (headwater) rises here.</param>
    /// <param name="climate">Runoff per cell, 0..1 (the map's climate wetness).</param>
    public static RiverSystem Build(float[] height, int sizeX, int sizeZ, List<ChannelCourse> courses, Vector2 riverCentre,
        float climate, string biome, float[] rockStrength, WaterRegimeDef water, TerrainChannelSettings p, SimpleCurve worldRiverWidth,
        bool[] sea = null, List<WorldContext.RiverInflow> worldInflows = null, float worldFlow = float.NaN, float seaLevel = float.NaN,
        bool[] sand = null, bool[] edgeOpen = null, bool[] upstreamEdge = null, float lakeShare = float.PositiveInfinity, List<List<Vector2>> worldCourses = null,
        WorldContext.RiverMouth mouth = default, CoastlineExtension coast = null, Hilliness hilliness = Hilliness.Undefined)
    {
        int n = sizeX * sizeZ;
        // The beach is land (loose sand): the sea, for the water, is the water.
        if (sea != null && sand != null)
        {
            sea = (bool[])sea.Clone();
            for (int i = 0; i < n; i++)
                sea[i] &= !sand[i];
        }
        var system = new RiverSystem
        {
            Regime = water, WaterLevel = new float[n], Flow = new Vector2[n], ChannelOf = new int[n], Still = new bool[n],
            Seep = new bool[n],
            Sink = new bool[n],
            HandedToLake = new bool[n],
            SeepWater = new float[n],
        };
        for (int i = 0; i < n; i++)
        {
            system.WaterLevel[i] = float.NaN;
            system.ChannelOf[i] = -1;
        }

        // Stage 1, drainage and inflow (TerrainChannels.Drain.cs).
        // Only what the ground cannot absorb runs off (a trickle is kept so drainage still orders the cells).
        float runoff = Mathf.Max(p.RunoffOf(climate, biome), 0.01f);
        float threshold = p.channelDischarge * (water?.nudges.discharge ?? 1f);
        float mapSpread = water?.nudges.spread ?? 1f;
        float loss = p.transmissionLoss * p.AbsorptionOf(biome);
        // Where the rain runs off: the climate's mean, distributed by the ground (rock, slope; GroundRunoff, #216).
        float[] runoffAt = GroundRunoff.Distribute(runoff, climate, p.AbsorptionOf(biome), rockStrength, GridMath.Slope(height, sizeX, sizeZ),
            p.rockAbsorptionLoss, p.slopeAbsorptionHalf);
        // The closed hollow each cell belongs to, so a hollow can be opened again when a river's course moves into it.
        var routingRelief = new float[n];
        var basin = new int[n];
        for (int i = 0; i < n; i++)
            basin[i] = -1;
        Drain(height, sizeX, sizeZ, courses, riverCentre, runoff, water, p, worldRiverWidth, out float[] filled, out int[] receiver,
            out float[] inflow, out bool[] worldSource, out float vanillaWidth, out float[] outletLevel, out float yield, out float[] lakeLoss, out WorldCourse worldCourse,
            worldInflows, sea, seaLevel, edgeOpen, lakeShare, system.Sink, upstreamEdge: upstreamEdge,
            yieldScale: (f, r, inf, ws) => OwnDischargeScale(f, r, inf, ws, runoff, threshold, mapSpread, sizeX, sizeZ, p, worldRiverWidth, worldFlow, loss, runoffAt, lakeShare, out _),
            worldCourses: worldCourses, basin: basin, routingRelief: routingRelief);
        system.BaseLevel = outletLevel;
        system.YieldScale = yield;
        System.Func<int, bool> isOutlet = i => Outlets.IsOutlet(outletLevel, i);
        // The one test for standing water (Standing.cs, #156): the filled surface is the level here (the spill estimate).
        var standing = new Standing(filled, sea, p.minDepth, p.standingTolerance, p.springLakeDepth);

        // Passes of stages 2 and 3 (Route, Shape). Pass 0 routes along steepest descent, reads each channel cell's regime
        // nudges, silts up basins a world river runs into and carves meanders; the passes after it let water divide where the
        // nudges spread it, strike the ground it turns against (Impact) and raise the ground with its deposits (Feedback);
        // the last routes and shapes the final network.
        float[] spread = null, discharge = null, width = null, depth = null, bankAmplitude = null;
        int[] secondary = null, main = null, branchFrom = null;
        float[] secondaryShare = null;
        bool[] world = null;
        List<int> cells = null;
        Vector2[] direction = null;
        Dictionary<string, int> regimes = null;
        int splits = 0;
        float dischargeScale = 1f;
        bool[] moving = null;
        float[] power = null, deposition = null, sinuosity = null, valley = null;
        int carvedMeanders = 0, cutoffs = 0, infilled = 0, impactCuts = 0, impactCells = 0;
        var gouged = new float[n];
        int fedBasinsLifted = 0;
        var gougedLaid = new float[n]; // of gouged, what a pass has already put into its load
        var impactTally = new ImpactTally();
        // On a tile the world gives no river, the map's own discharge is scaled to the tile's world flow (below a creek),
        // keeping every channel's share, so streams still visibly add up where they join.
        string ownWater = "";
        if (vanillaWidth <= 0f)
            dischargeScale = OwnDischargeScale(filled, receiver, inflow, worldSource, runoff, threshold, mapSpread, sizeX, sizeZ, p,
                worldRiverWidth, worldFlow, loss, runoffAt, lakeShare, out ownWater);
        float[] carried = null, seepCapacity = null;
        // Dev: -ll-feedback=passes overrides the number of rounds for sweeps (they always lay one load between them).
        if (GenCommandLine.TryGetCommandLineArg("ll-feedback", out string feedbackArg))
            p.feedback.passes = int.Parse(feedbackArg);
        // Dev: -ll-flood=share overrides the overbank floods' share (we-8) for calibration.
        if (GenCommandLine.TryGetCommandLineArg("ll-flood", out string floodArg))
            p.sediment.floodShare = float.Parse(floodArg, System.Globalization.CultureInfo.InvariantCulture);
        int passes = Mathf.Max(3, p.feedback.passes + 2), aggraded = 0;
        float aggradedVolume = 0f;
        // The one deposit ledger of the map (S4): its kappa is the real-unit conversion of the settings (owner 2026-12-10), the same
        // on every map, so the feedback passes and the final layers lay the same deposit as the same thickness.
        var ledger = new DepositLedger(p.sediment);
        // D5 accommodation report (#186 step W4): what the passes did to standing-water beds; reported in the
        // export summary (DevTools.Invariants.Accommodation).
        var accomTally = new AccommodationTally(n);
        // The bodies of water of the channels (issue #403, owner 2026-12-27): across its width a river is level and one body, water
        // reaching it is handed over at its bank, and it divides at its bank. None in the first round, whose bends move the courses.
        RiverBodies bodies = null;
        // The unevenness of the channels' width and depth, one field for the map: every round reads the same.
        var widthNoise = new Perlin(1.0 / p.widthNoiseWavelength, 2.0, 0.5, 2, Rand.Int, QualityMode.Medium);
        var depthNoise = new Perlin(1.0 / p.depthNoiseWavelength, 2.0, 0.5, 2, Rand.Int, QualityMode.Medium);
        // The course each channel takes and where it divides are chosen once a round, on the ground as it stands (null while
        // they are being chosen); the widths and the hand-overs at the banks then settle on them.
        int[] chosen = null, chosenSecond = null;
        float[] chosenShare = null, chosenLevel = null;
        // Stages 2 and 3 once: the water routed over the surface as it stands, its channels, their widths and depths.
        // False when no water gathers into a channel.
        bool Network()
        {
            discharge = Route(filled, receiver, inflow, worldSource, runoff, threshold, spread, mapSpread, sizeX, sizeZ, p,
                out world, out secondary, out secondaryShare, out branchFrom, out splits, out carried, out _, bodies, loss, dischargeScale, lakeLoss, runoffAt, chosenSecond, chosenShare);
            // A closed basin keeps only what its own catchment collects (P23). Once a world river's water runs into one, it holds water
            // from beyond the map (P3): it fills and spills over its rim, as in the erosion model (FedBasinRules, #83). The basins were
            // judged before any pass, on the river's planned course; the passes move the river, so they are judged again on the
            // water as it runs now.
            for (int lift = 0; lift < FedBasinRules.MaxPasses; lift++)
            {
                bool[] worldNow = world;
                int lifted = FedBasinRules.LiftSinks(system.Sink, outletLevel, c => worldNow[c], sizeX, sizeZ);
                if (lifted == 0)
                    break;
                fedBasinsLifted += lifted;
                receiver = Refill(filled, sizeX, sizeZ, outletLevel, p, worldCourse, height, routingRelief, bodies, chosen, chosenLevel);
                discharge = Route(filled, receiver, inflow, worldSource, runoff, threshold, spread, mapSpread, sizeX, sizeZ, p,
                    out world, out secondary, out secondaryShare, out branchFrom, out splits, out carried, out _, bodies, loss, dischargeScale, lakeLoss, runoffAt, chosenSecond, chosenShare);
            }

            // Where channels start; the water regime nudges it (a denser or sparser network).
            cells = new List<int>();
            for (int c = 0; c < n; c++)
            {
                if (discharge[c] >= threshold)
                    cells.Add(c);
            }
            if (cells.Count == 0)
                return false;
            // Highest first: every receiver lies lower, so donors come before receivers (splits break discharge order).
            cells.Sort((x, y) => RiverBodies.HighestFirst(filled, bodies, x, y));
            if (bodies != null)
                cells = OutsideRivers(cells, receiver, secondary, bodies.Bound);

            // The main donor of each channel cell: the channel cell upstream whose steepest descent brings the most water.
            main = MainDonors(cells, receiver, discharge, inflow, threshold, n);

            direction = Hydraulics.Directions(cells, receiver, main, sizeX, p.flowSmoothingSteps, bodies?.Bound);
            width = new float[n];
            depth = new float[n];
            spread = new float[n];
            power = new float[n];
            deposition = new float[n];
            sinuosity = new float[n];
            valley = new float[n];
            regimes = new Dictionary<string, int>();
            // Width and depth from the water the channel still carries after losses into its bed.
            bankAmplitude = Shape(cells, height, filled, rockStrength, receiver, carried, dischargeScale, direction, sizeX, sizeZ, water, p,
                width, depth, spread, moving = new bool[n], power, deposition, regimes, sinuosity, valley, seepCapacity = new float[n], widthNoise, depthNoise);
            // Once water runs as a channel it keeps running downstream (cells are ordered highest first).
            foreach (int c in cells)
            {
                if (moving[c] && receiver[c] >= 0)
                    moving[receiver[c]] = true;
            }
            // Below a junction the channel carries both arms' water: it is not narrower than its widest arm (#220).
            Confluences.WidthContinuity(cells, receiver, width, moving, p.confluences.widthRelax);
            return true;
        }
        // Each channel cell chooses its way on once a round, when water first runs through it, and keeps the level the
        // water ran at. A cell handed over to a river has no way of its own to choose, but keeps its level too.
        void Choose()
        {
            if (chosen == null)
            {
                chosen = new int[n];
                chosenLevel = new float[n];
                for (int i = 0; i < n; i++)
                {
                    chosen[i] = -1;
                    chosenLevel[i] = float.NaN;
                }
            }
            foreach (int c in cells)
            {
                if (float.IsNaN(chosenLevel[c]))
                    chosenLevel[c] = filled[c];
                if (chosen[c] < 0 && receiver[c] >= 0 && !(bodies != null && bodies.Bound[c]))
                    chosen[c] = receiver[c];
            }
        }
        // Each channel is as wide as it is drawn, and its water is one body across that width (issue #403): the surface there is
        // brought to the channel's level and the cells hand their water straight to it. True when that changed which water a cell
        // lies in, so the water must be routed again.
        bool LayBodies(out int moved, out int unmatched)
        {
            bool[] course = worldCourse.Cells(n);
            int[] stream = ChannelReach.Streams(cells, receiver, main);
            int[] host = ChannelReach.Hosts(cells, stream, width, c => moving[c] ? DrawnReach(width[c], bankAmplitude[c]) : 0f, sizeX, sizeZ,
                i => course[i] || isOutlet(i));
            // Within a round a channel once handed over to a river stays handed over, so the hand-overs only grow and the settling ends.
            foreach (int c in cells)
            {
                if (bodies != null && bodies.Bound[c] && host[c] < 0 && stream[bodies.Host[c]] >= 0)
                    host[c] = bodies.Host[c];
            }
            moved = 0;
            unmatched = 0;
            for (int i = 0; i < n; i++)
            {
                if (host[i] != (bodies?.Host[i] ?? -1))
                    moved++;
            }
            foreach (int c in cells)
            {
                if (host[c] >= 0 && !(bodies != null && bodies.Bound[c]))
                    unmatched++;
            }
            if (moved == 0)
                return false;
            bodies = new RiverBodies(host, sizeX, sizeZ, stream);
            receiver = Refill(filled, sizeX, sizeZ, outletLevel, p, worldCourse, height, routingRelief, bodies, chosen, chosenLevel);
            return true;
        }
        // A step that carves channels into the ground lays their water surface with them: the routing surface stands that far above
        // the ground it cut (Refill makes the surface from the ground again).
        void Carve(System.Action carve)
        {
            var before = (float[])height.Clone();
            carve();
            for (int i = 0; i < n; i++)
            {
                if (height[i] < before[i])
                    routingRelief[i] = filled[i] - height[i];
            }
        }
        for (int pass = 0; pass < passes; pass++)
        {
            chosen = chosenSecond = null;
            chosenShare = chosenLevel = null;
            if (!Network())
                return system;
            Choose();
            chosenSecond = secondary;
            chosenShare = secondaryShare;
            // The water is routed on the widths it is drawn with (owner 2026-12-28): the bodies follow the widths and the water is
            // routed again.
            var settling = new List<string>();
            int[] lastReceiver = null;
            float[] lastFilled = null;
            bool[] lastBound = null;
            for (int round = 0; pass > 0 && round < 12 && LayBodies(out int moved, out int unmatched); round++)
            {
                settling.Add($"{moved}/{unmatched}");
                int[] wasTo = lastReceiver, wasSecond = secondary;
                float[] wasFilled = lastFilled, wasDischarge = discharge, wasShare = secondaryShare;
                var wasBound = lastBound;
                if (!Network())
                    return system;
                Choose();
                if (wasTo != null && round >= 6)
                {
                    int shown = 0;
                    foreach (int c in cells)
                    {
                        if (receiver[c] == wasTo[c] && secondary[c] == wasSecond[c])
                            continue;
                        string At(int i) => i < 0 ? "-" : $"({i % sizeX},{i / sizeX})";
                        settling.Add($"\n  DIAG try {round} {At(c)} to {At(wasTo[c])}>{At(receiver[c])} second {At(wasSecond[c])}>{At(secondary[c])} share {wasShare[c]:F2}>{secondaryShare[c]:F2} level {wasFilled[c]:F4}>{filled[c]:F4} " +
                                     $"old way {wasFilled[Mathf.Max(wasTo[c], 0)]:F4}>{filled[Mathf.Max(wasTo[c], 0)]:F4} new way {wasFilled[Mathf.Max(receiver[c], 0)]:F4}>{filled[Mathf.Max(receiver[c], 0)]:F4} water {wasDischarge[c]:F0}>{discharge[c]:F0} bound {wasBound[c]}>{bodies.Bound[c]} width {width[c]:F1}");
                        if (++shown == 4)
                            break;
                    }
                }
                lastReceiver = (int[])receiver.Clone();
                lastFilled = (float[])filled.Clone();
                lastBound = (bool[])bodies.Bound.Clone();
            }
            if (pass > 0)
                Log.Message($"[LivingLandscapes] Settling (issue 403) round {pass}: cells whose river changed: {string.Join(" ", settling)}; channel cells {cells.Count}.");
            // One routing for the whole pass (owner 2026-12-19): the water was routed above, and both steps below read that routing:
            // the discharge, the list of channel cells and the receivers belong together. The receivers are found again only once
            // both are done. (Before, the bank cuts found new receivers first and the deposits were then laid along them with the
            // old discharge: a few main-river cells pointed at a neighbour the water never reached, a puddle carrying only its own
            // rain, and handed it the river's whole load.)
            bool reroute = false;
            // The network's deposits raise the ground it will be routed over next (P7 feedback). They are laid first, on the course
            // the water ran; the ground the impact cuts below joins the next pass's load.
            if (pass >= 1 && pass < passes - 1 && p.feedback.passes > 0)
            {
                // Measurement only (#186 grain order 4): keep copies of the ground and water surface
                // around each pass for the invariant 2 diagnosis; nothing reads them back.
                if (system.Aggradation == null)
                {
                    system.Aggradation = new AggradationTrace();
                    system.Aggradation.Snapshot(height, filled);
                }
                // The channels as they stand now, so the record knows what each river laid on its own bed (invariant 9; measurement only).
                Trace(cells, receiver, main, branchFrom, discharge, inflow, world, width, sizeX, runoff, vanillaWidth, out int[] channelNow,
                    worldCourse.Legs.Count > 0 ? worldCourse.Legs[0] : null);
                // Ground the water's impact cut away in the passes before joins this pass's load: a volume in metres, in the budget's
                // units at this pass's kappa, so it is laid once, as that volume.
                float[] gougedUnits = null;
                float passKappa = ledger.Kappa * p.feedback.PassShare;
                for (int i = 0; i < n; i++)
                {
                    float cut = gouged[i] - gougedLaid[i];
                    if (cut <= 0f)
                        continue;
                    gougedUnits ??= new float[n];
                    gougedUnits[i] = cut / passKappa;
                    gougedLaid[i] = gouged[i];
                }
                int raised = Aggrade(cells, receiver, secondary, secondaryShare, discharge, dischargeScale, threshold, height, filled, inflow, rockStrength,
                    moving, width, depth, sand, standing, isOutlet, sizeX, sizeZ, p, ledger, accomTally, out float volume, system.Aggradation, channelNow, gougedUnits, bodies);
                if (raised > 0)
                {
                    reroute = true;
                    aggraded += raised;
                    aggradedVolume += volume;
                }
                system.Aggradation?.Snapshot(height, filled);
            }
            // Water the ground turns strikes it: it cuts through to lower ground within reach, or is deflected (P6). The ground it
            // cuts joins the next pass's load, so it cuts only while a laying pass still follows (owner 2026-12-22: cut banks are
            // carried downstream like every other source of sediment; the cut after the last laying pass was laid nowhere). With
            // the feedback passes off nothing is laid at all, and the cuts run as before.
            bool layingFollows = p.feedback.passes <= 0 || pass < passes - 2;
            if (pass < passes - 1 && layingFollows && p.impact.enabled)
            {
                int cuts = 0, cutCells = 0;
                Carve(() => cuts = Impact(cells, height, filled, receiver, main, secondary, secondaryShare, discharge, width, depth, moving, rockStrength, sand,
                    isOutlet, sizeX, sizeZ, p.impact, p.bendRadiusWidths, p.momentumCells, gouged, out cutCells, impactTally, bodies?.Bound));
                if (cuts > 0)
                {
                    reroute = true;
                    impactCuts += cuts;
                    impactCells += cutCells;
                }
            }
            if (reroute)
                receiver = Refill(filled, sizeX, sizeZ, outletLevel, p, worldCourse, height, routingRelief, bodies);
            if (pass == 0 && p.riverInfillDepths > 0f)
                infilled = InfillRiverHollows(height, filled, cells, world, depth, sizeX, sizeZ, p, sea);
            if (pass == 0 && p.meander.enabled)
            {
                // Bends: grow them by bank scour and point bars to the sinuosity the regimes ask for, carve the course as a trench, then route again.
                var grownStems = new List<Meanders.GrownStem>();
                // The world river's line already grew its bends (before the land): they count toward what it asks for.
                worldCourse.CountBends(sinuosity, sizeX);
                Carve(() => carvedMeanders = Meanders.Apply(height, filled, cells, receiver, main, width, depth, sinuosity, valley, rockStrength, sizeX, sizeZ, p.meander,
                    grownStems, out cutoffs));
                if (carvedMeanders > 0)
                {
                    // A world river is pinned at its entry and exit only: between them its course follows the bends that grew (#293).
                    worldCourse.FollowGrown(grownStems);
                    // The closed basins were judged against the course before its bends grew (Drain): one the grown course now runs
                    // through is fed from beyond the map like any basin on a world river's course, and drains on (closed-basin water balance, #99).
                    int opened = PrescribedCourse.OpenBasinsOnCourse(basin, system.Sink, outletLevel, worldCourse.Legs);
                    if (opened > 0)
                        Log.Message($"[LivingLandscapes] Map closed basins (#99): {opened} opened, a world river's course runs through them since its bends grew.");
                    receiver = Refill(filled, sizeX, sizeZ, outletLevel, p, worldCourse, height, routingRelief, bodies);
                }
            }
        }

        if (fedBasinsLifted > 0)
            Log.Message($"[LivingLandscapes] Closed basins a world river's water ran into (P23, #83): {fedBasinsLifted} reopened, so they fill and spill on.");
        // Invariant 14: follow each world river's water down the final routing (report only; changes nothing).
        TraceWorldDischarge(filled, receiver, secondary, secondaryShare, discharge, dischargeScale, inflow, worldSource, worldCourse, sea,
            sizeX, sizeZ, p, system, bodies);

        // D5 accommodation report (#186 step W4): what the passes did to standing-water beds, for the export summary. depth here
        // is the depth the passes used (before junction scour); Standing holds the spill surface by reference and Refill updated
        // it in place, so the still-standing count reads the final water level.
        system.AccommodationRaisedCells = accomTally.cells;
        system.AccommodationRaisedVolume = accomTally.volume;
        system.AccommodationStillStanding = accomTally.StillStanding(standing, height, depth);

        if (GenCommandLine.TryGetCommandLineArg("ll-probe-cell", out string probe))
        {
            string[] xz = probe.Split(',');
            int pc = int.Parse(xz[1]) * sizeX + int.Parse(xz[0]);
            int pr = receiver[pc];
            Log.Message($"[LivingLandscapes] PROBE ({probe}): height {height[pc] - seaLevel:F2} above the sea, filled {filled[pc] - seaLevel:F2}, sea {sea?[pc]}, outlet {isOutlet(pc)}, discharge {discharge[pc]:F0}, width {width[pc]:F1}; receiver {(pr < 0 ? "none" : $"({pr % sizeX},{pr / sizeX}) height {height[pr] - seaLevel:F2} sea {sea?[pr]} outlet {isOutlet(pr)} width {width[pr]:F1}")}");
        }
        // Stage 5, channel plans (TerrainChannels.Trace.cs); stage 6, carving, springs and bars (TerrainChannels.Paint.cs),
        // with the sediment budget (Sediment) in between.
        // Junctions (Confluences, #20): where a tributary joins, the flow slows on its side and the scour hole deepens the bed.
        // Junctions in still water (the sea, lakes) have none.
        // Standing water uses the depth BEFORE this scour, here and everywhere after (a bed effect never moves the decision).
        var depthBeforeScour = (float[])depth.Clone();
        bool[] stillBefore = StillWater(standing, height, depthBeforeScour, bodies);
        JunctionMomentum(cells, receiver, main, discharge, sizeX, secondary, secondaryShare, p, out Vector2[] push, out _, bodies?.Bound);
        ConfluenceZones zones = Confluences.Find(cells, receiver, main, discharge, width, stillBefore, sizeX, p.confluences, push);
        foreach (int c in cells)
            depth[c] *= zones.Scour[c];
        // Only a test run (-ll-export) writes this report; it changes nothing.
        if (GenCommandLine.CommandLineArgPassed("ll-export"))
        {
            Log.Message($"[LivingLandscapes] Junctions at the bank (report, issue 403): {BankJunctionReport(cells, receiver, main, width, moving, filled, direction, sizeX, bodies)}.");
            Log.Message($"[LivingLandscapes] Divisions at the bank (report, issue 403): {DivisionReport(cells, secondary, secondaryShare, filled, depthBeforeScour, sizeX)}.");
        }
        List<RiverPlan> plans = Trace(cells, receiver, main, branchFrom, discharge, inflow, world, width, sizeX, runoff, vanillaWidth, out int[] planOf,
            worldCourse.Legs.Count > 0 ? worldCourse.Legs[0] : null);
        var natural = (float[])height.Clone();
        int inHollows = Paint(height, filled, cells, width, depth, depthBeforeScour, standing, moving, bankAmplitude, direction, planOf, sizeX, sizeZ, p, system,
            worldCourse.Cells(n), stillBefore, bodies, branchFrom);
        // How close each seep comes to running: its water as a share of what the seep can hold.
        foreach (int c in cells)
        {
            if (system.Seep[c])
                system.SeepWater[c] = Mathf.Clamp01(carried[c] * dischargeScale / Mathf.Max(seepCapacity[c], 1e-6f));
        }
        system.Channels = plans;
        RecordWorldCourseWidths(worldCourse, width, moving, sizeX, system);
        system.WorldEdgeSources = System.Linq.Enumerable.Range(0, n).Count(i => worldSource[i] && RiverEntryRules.IsEdgeCell(i, sizeX, sizeZ));
        int springLake = SpringLake(natural, standing, inflow, worldSource, sizeX, sizeZ, p, system);
        // Base level: the sea, lakes and hollows the water stands in. Rivers drop their load there.
        var baseLevel = new bool[n];
        for (int i = 0; i < n; i++)
            baseLevel[i] = system.Still[i] || stillBefore[i];
        system.CountedStanding = baseLevel;
        // The sediment budget: in-channel deposits make bars (also below confluences, where a tributary brings more than the
        // joined flow can carry), and the floodplain fields.
        GrainLoads grains = GrainLoads.Create(p.sediment, p.impact.manningN, cells, receiver, secondary, secondaryShare, discharge, filled, depthBeforeScour, sizeX);
        grains.Floods(natural, width, moving, sizeZ); // overbank floods on the ground the layers are spread over (we-8)
        Sediment.Deposits(cells, receiver, discharge, dischargeScale, filled, inflow, rockStrength, baseLevel, sizeX, p.sediment,
            out float[] deposit, out float[] depositGrain, out float deposited, out float atBase, out float eroded, out _, sand: sand, zones: zones,
            secondary: secondary, secondaryShare: secondaryShare, grains: grains);
        float gougedTotal = gouged.Sum();
        // Cut ground no pass laid (none while the feedback passes are on: every cut is followed by a laying pass). Said in the log, not dropped silently.
        float gougedInTransit = 0f;
        for (int i = 0; i < n; i++)
            gougedInTransit += Mathf.Max(gouged[i] - gougedLaid[i], 0f);
        // The alluvium and grain layers are the ledger's record of what the passes laid (one laying, one record). The walk above is
        // the finished network's, for the bars, the junction audit and the reports; it lays nothing.
        string sedimentSummary = Sediment.Layers(filled.Length, p.sediment, ledger, system, baseLevel);
        // The junction audit reads the deposit dropped in each junction's zone on running water only, exactly as before L16: a
        // seep lays none of its drop where it fell, and still water whose water does not run is left out of the audit as before
        // (Spread now lays such a still cell's own drop by the still-water laws instead of deleting it).
        var laidAtCell = (float[])deposit.Clone();
        foreach (int c in cells)
        {
            if (!moving[c])
                laidAtCell[c] = 0f;
        }
        // Measurement only (#186 grain order 4): the final walk's grain loads, for the invariant 9 diagnosis table.
        system.FinalGrains = grains;
        if (grains != null)
        {
            grains.HollowDepth = new float[filled.Length];
            for (int i = 0; i < filled.Length; i++)
                grains.HollowDepth[i] = filled[i] - height[i] - depth[i];
        }
        // Water-energy report lines (#275, TerrainChannels.Report.cs): read-only, for the export summary.
        system.WaterEnergyReport = WaterEnergyLines(cells, receiver, secondary, secondaryShare, discharge, dischargeScale, filled, depthBeforeScour, width, moving, baseLevel,
            inflow, worldSource, impactTally, impactCells, gougedTotal, sizeX, sizeZ, p, system);
        system.Junctions = Confluences.Audit(zones, cells, receiver, width, moving, laidAtCell, sizeX);
        int bars = Bars(height, cells, width, depth, moving, deposit, deposition, system.Alluvium, direction, sizeX, sizeZ, p, system, out int islands, zones);
        // Report (TerrainChannels.Report.cs and the log lines below).
        var worldEnds = new List<string>();
        foreach (int c in cells)
        {
            if (world[c] && discharge[c] >= p.sediment.mainRiverShare * 0.5f * discharge[cells[0]] && receiver[c] < 0)
                worldEnds.Add($"({c % sizeX},{c / sizeX}){(sea != null && sea[c] ? " sea" : " land")}");
        }
        Log.Message($"[LivingLandscapes] World water leaves the drainage at {string.Join(" ", worldEnds)}; entries at {string.Join(" ", System.Linq.Enumerable.Range(0, n).Where(i => worldSource[i]).Select(i => $"({i % sizeX},{i / sizeX})"))}.");
        var dry = new List<string>();
        for (int i = 0; i < n && dry.Count < 6; i++)
        {
            if (system.ChannelOf[i] >= 0 && !float.IsNaN(system.WaterLevel[i]) && height[i] > system.WaterLevel[i] + 0.02f)
                dry.Add($"({i % sizeX},{i / sizeX}) ground {height[i]:F2} level {system.WaterLevel[i]:F2}");
        }
        if (dry.Count > 0)
            Log.Message($"[LivingLandscapes] Channel cells above their water level at build: {string.Join("; ", dry)}");
        string delta = MainRiver(cells, receiver, secondary, world, discharge, inflow, worldSource, sea, system, sizeX, sizeZ, p, out int branchesToSea);
        int painted = 0;
        for (int i = 0; i < n; i++)
        {
            if (system.ChannelOf[i] >= 0)
                painted++;
        }
        float maxWidth = 0f, maxDepth = 0f;
        foreach (int c in cells)
        {
            maxWidth = Mathf.Max(maxWidth, width[c]);
            maxDepth = Mathf.Max(maxDepth, depth[c]);
        }
        Log.Message($"[LivingLandscapes] Channels: {plans.Count} channels over {cells.Count} centre cells ({inHollows} in hollows the lake model fills, {splits} splits), " +
                    $"{painted} water cells, {bars} bars ({islands} islands), {System.Array.FindAll(system.Seep, v => v).Length} seep cells (runoff {runoff:0.##}, own discharge x{dischargeScale:0.###}{ownWater}, transmission loss {loss:0.#}){(springLake > 0 ? $" ({springLake} in the lake a source rises in)" : "")}, widest {maxWidth:F1} cells, deepest {maxDepth:F2} m, climate {climate:F2}; {infilled} cells of lakes the river silted up, {carvedMeanders} cells carved for meanders, {cutoffs} neck cutoffs, {impactCuts} impact cuts ({impactCells} cells, {gougedTotal:0} m3 into the load, of which {gougedInTransit:0} no pass laid), {aggradedVolume:0} m3 aggraded over {p.feedback.passes} feedback passes, {delta}; {zones.Junctions} junctions (strongest {zones.Strongest:F2}); {sedimentSummary}; " +
                    $"regimes by channel cell [{string.Join(", ", regimes.OrderByDescending(r => r.Value).Select(r => $"{r.Key} {100 * r.Value / cells.Count}%"))}].");
        // D1 measurement (DELTA-MODEL-PLAN.md): its own line, so the "Channels:" line stays as it was.
        if (mouth.Present)
        {
            int shapeMouth = -1;
            foreach (int c in cells)
            {
                if (world[c] && system.ChannelOf[c] >= 0 && !system.Still[c] && (sea == null || !sea[c])
                    && (shapeMouth < 0 || discharge[c] > discharge[shapeMouth]) && (sea != null ? TouchesSea(sea, c, sizeX, sizeZ) : false))
                    shapeMouth = c;
            }
            // Sea cells the final alluvium covers (the jet's mouth bar and lobe). Read-only; this count was a fixed 0 before
            // layer 13 (#186), which read as "nothing is laid offshore" although the jet lays deposit there.
            int seaDeposited = 0;
            if (sea != null && system.Alluvium != null)
            {
                for (int i = 0; i < sea.Length; i++)
                {
                    if (sea[i] && system.Alluvium[i] > 0f)
                        seaDeposited++;
                }
            }
            Log.Message($"[LivingLandscapes] Delta report: {DeltaReport(mouth, coast, hilliness, cells, receiver, main, world, discharge, filled, height, width, depth, sea, seaLevel, system, sizeX, sizeZ, p, branchesToSea, seaDeposited)}; " +
                        $"shape: {DeltaShape(BuiltLand(Coastline.OriginalWater, height, seaLevel), Coastline.OriginalWater, height, seaLevel, sizeX, sizeZ, shapeMouth, shapeMouth >= 0 ? depth[shapeMouth] : 0f, mouth.SeaDirection, LandscapeGenerator.LastLedger)}");
        }
        return system;
    }

    /// <summary>Invariant 14's record: where each world river's water ends, and where the world course itself ends.</summary>
    private static void TraceWorldDischarge(float[] filled, int[] receiver, int[] secondary, float[] secondaryShare, float[] discharge,
        float dischargeScale, float[] inflow, bool[] worldSource, WorldCourse worldCourse, bool[] sea, int sizeX, int sizeZ,
        TerrainChannelSettings p, RiverSystem system, RiverBodies bodies = null)
    {
        int n = receiver.Length;
        // The level of the water each cell drains to (its outlet's), lowest cells first, as the router reads it.
        var order = new int[n];
        for (int i = 0; i < n; i++)
            order[i] = i;
        System.Array.Sort(order, (a, b) => RiverBodies.HighestFirst(filled, bodies, b, a));
        var level = new float[n];
        foreach (int c in order)
            level[c] = receiver[c] < 0 ? filled[c] : level[receiver[c]];
        system.WorldDischarge = WorldDischarge.Trace(receiver, secondary, secondaryShare, inflow, worldSource,
            i => RiverEntryRules.IsEdgeCell(i, sizeX, sizeZ), worldCourse.Cells(n),
            c => Principles.Backwater.IsBackwater(filled[c] - level[c],
                Principles.HydraulicGeometry.Depth(discharge[c] * dischargeScale, p.depthPerDischarge, p.depthExponent), p.backwaterDepths));
        if (worldCourse.Legs.Count == 0 || worldCourse.Legs[0].Count == 0)
            return;
        int end = worldCourse.Legs[0][0];
        for (int step = 0; step < n && receiver[end] >= 0; step++)
            end = receiver[end];
        system.WorldCourseEnd = end;
        system.WorldExitSea = sea != null && sea[end] ? sea : null;
    }

    /// <summary>The planned width along the world rivers' courses, for the placed-width invariant (13); still water and hollows left to lakes are not river reaches.</summary>
    private static void RecordWorldCourseWidths(WorldCourse worldCourse, float[] width, bool[] moving, int sizeX, RiverSystem system)
    {
        foreach (IReadOnlyList<int> leg in worldCourse.Legs)
        {
            for (int k = 0; k < leg.Count; k++)
            {
                int c = leg[k], a = leg[Mathf.Max(0, k - 3)], b = leg[Mathf.Min(leg.Count - 1, k + 3)];
                if (!moving[c] || system.HandedToLake[c] || system.Still[c])
                    continue;
                // The direction over a few cells: single steps of a straight diagonal line zigzag.
                Vector2 along = new Vector2(b % sizeX - a % sizeX, b / sizeX - a / sizeX).normalized;
                system.WorldCourseWidths.Add((c, width[c], new Vector2(-along.y, along.x)));
            }
        }
    }

    /// <summary>
    /// The channel cells less those that only gathered their water inside a river's width: water there is the river's
    /// (<see cref="RiverBodies"/>), so no channel begins in it. A channel that comes in over the bank keeps the cell it hands over at.
    /// </summary>
    private static List<int> OutsideRivers(List<int> cells, int[] receiver, int[] secondary, bool[] handOver)
    {
        var fed = new bool[receiver.Length];
        var kept = new List<int>(cells.Count);
        foreach (int c in cells)
        {
            if (handOver[c] && !fed[c])
                continue;
            kept.Add(c);
            if (receiver[c] >= 0)
                fed[receiver[c]] = true;
            if (secondary[c] >= 0)
                fed[secondary[c]] = true;
        }
        return kept;
    }

    /// <summary>The main donor of each channel cell: the channel cell upstream whose steepest descent brings the most water (-1 if none).</summary>
    /// <param name="inflow">Water from beyond the map per cell: where it is more than any channel brings, the channel begins there and has no main donor.</param>
    private static int[] MainDonors(List<int> cells, int[] receiver, float[] discharge, float[] inflow, float threshold, int n)
    {
        var main = new int[n];
        for (int i = 0; i < n; i++)
            main[i] = -1;
        foreach (int c in cells)
        {
            int r = receiver[c];
            if (r >= 0 && discharge[r] >= threshold && discharge[c] > inflow[r] && (main[r] < 0 || discharge[c] > discharge[main[r]]))
                main[r] = c;
        }
        return main;
    }
}
