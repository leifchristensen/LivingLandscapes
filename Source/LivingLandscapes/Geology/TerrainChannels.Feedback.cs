using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// Stage 3c, feedback (P7 -> routing): between routing passes the sediment budget runs on the network as it stands, its
/// deposits spread over the ground near the water as they settle (bars in the channel, banks and floodplain beside it, the load
/// dropped where the river meets still water), and raises the ground. Each pass lays its share of the accumulation time. The water is then routed again
/// over the changed ground: a channel that silts up stands higher than the ground beside it and loses its water to a lower way
/// (avulsion), a bar raised in the flow divides it, and a mouth bar that rises above the sea becomes land the river must go
/// around. Nothing here names a delta: it is what the river's own deposits do to its routing.
/// </summary>
public static partial class TerrainChannels
{
    /// <summary>
    /// Raises <paramref name="height"/> and the water surface <paramref name="filled"/> by the network's deposits; returns the
    /// cells raised. The deposits are laid with the same settings as the final layers (S4, #186): the bend lean (<c>flow</c>) and
    /// the junction zones are found from the network as it stands, and the thickness is the ledger's (one kappa for the map).
    /// Accommodation (D5, #186): a standing-water bed (a lake, a hollow, marsh; not the sea) rises
    /// only through the room left below the water surface and <paramref name="filled"/> is left alone there: the bed fills up
    /// under the water instead of carrying the water surface up with it.
    /// </summary>
    private static int Aggrade(List<int> cells, int[] receiver, int[] secondary, float[] secondaryShare, float[] discharge, float dischargeScale, float threshold,
        float[] height, float[] filled, float[] inflow, float[] rockStrength, bool[] moving, float[] width, float[] depth, bool[] sand, Standing standing,
        System.Func<int, bool> isOutlet, int sizeX, int sizeZ, TerrainChannelSettings p, DepositLedger ledger, AccommodationTally accom,
        out float raisedVolume, AggradationTrace trace = null, int[] channelOf = null, float[] gougedUnits = null, RiverBodies bodies = null, float[] standsTo = null,
        RiverFlow riverFlow = null, RiverSupply[] upstream = null, IReadOnlyDictionary<int, float> entersAt = null)
    {
        int n = height.Length;
        bool[] handOver = bodies?.Bound;
        raisedVolume = 0f;
        // Still water as it stands now, of any kind: the sea, the network's outlets inside the map, and every lake, pond or hollow
        // on the way (owner 2026-12-18). Running water that meets it loses its momentum (the jet, Principles.SedimentTransport.JetSpeed),
        // so each grain class travels a shorter distance while it falls (SettlingLength = speed x depth / fall speed) and the load
        // settles there by the jet; what a lake has no room for leaves by its outlet (the accommodation cap below). One mask for the
        // walk, the spread and the graded-bed limit, so the three cannot disagree about where the water stands.
        bool[] stillNow = StillWater(standing, height, depth, bodies);
        var baseLevel = new bool[n];
        for (int i = 0; i < n; i++)
            baseLevel[i] = stillNow[i] || standing.IsSea(i) || (isOutlet(i) && !Outlets.IsEdge(i, sizeX, sizeZ));
        // The junction zones and the flow direction, from the receivers as they stand (Impact may have changed them this pass).
        int[] main = MainDonors(cells, receiver, discharge, inflow, threshold, n);
        Vector2[] direction = Hydraulics.Directions(cells, receiver, main, sizeX, p.flowSmoothingSteps, handOver);
        JunctionMomentum(cells, receiver, main, discharge, sizeX, secondary, secondaryShare, p, out Vector2[] push, out _, handOver);
        ConfluenceZones zones = Confluences.Find(cells, receiver, main, discharge, width, stillNow, sizeX, p.confluences, push, p.Geometry, dischargeScale,
            secondary, secondaryShare);
        GrainLoads grains = GrainLoads.Create(p.sediment, p.impact.manningN, cells, receiver, secondary, secondaryShare, discharge, filled, depth, sizeX, riverFlow);
        grains.Upstream = upstream;
        grains.RealWidth = c => p.Geometry.RealWidth(discharge[c] * dischargeScale);
        grains.SectionWidth = c => p.Geometry.RealWidthOfMapWidth(width[c]);
        grains.FlowOfWidth = p.Geometry.FlowOfRealWidth;
        grains.Floods(height, width, moving, sizeZ); // overbank floods on the ground this pass spreads over (we-8)
        Sediment.Deposits(cells, receiver, discharge, dischargeScale, filled, inflow, rockStrength, baseLevel, sizeX, p.sediment,
            out float[] deposit, out float[] depositGrain, out float deposited, out float atBase, out float eroded, out _, gougedUnits, sand, zones, secondary, secondaryShare,
            grains, realWater: p.Geometry.RealWater, gradedSlope: p.Geometry.GradedSlope);
        // This pass stands for its share of the accumulation time, so it lays that share of the load: the metres one budget unit makes
        // (kappa) shrink with the time, and the room each deposit has is measured against what this pass lays.
        // The ground rises by every deposit laid, traces thinner than the alluvium layer's minThickness included (L14b review: a
        // trace is on the ground, not lost). A seep lays nothing: what its walk dropped travels on with its water (L16).
        // Beds under standing water (the sea, the outlets, lakes and hollows): their water surface does not rise with them.
        bool[] underWater = baseLevel;
        // The record of the pass (channelOf: who laid what, for invariant 9; measurement only).
        var passLedger = new DepositLedger(p.sediment, p.feedback.PassShare);
        var laid = new ChannelDeposit { ChannelOf = channelOf };
        // Accommodation (D5, #186): a standing-water bed rises only through the room left below its water surface, so a lake
        // shallows over the passes instead of climbing out of the hole it fills. The spread keeps both limits while it lays (the
        // room, and no bed above the bed upstream), so what does not fit travels on with the water and nothing is cut afterwards.
        float[] roomCap = RoomBelowWater(stillNow, standing, height, depth);
        // Beside a river a deposit stands no higher than loose ground can (BankSlump, issue #447): the rest stays in the water too.
        for (int i = 0; standsTo != null && i < n; i++)
            roomCap[i] = Mathf.Min(roomCap[i], Mathf.Max(0f, standsTo[i] - height[i]));
        // No bed above the bed upstream, also where that bed lies beyond the map's edge.
        if (entersAt != null)
            Hydraulics.RoomAtEntries(entersAt, filled, roomCap);
        // Measurement only (issue 379): this pass's books per grain class, kept with its walk for the sediment checks (the last pass's are read).
        var books = new LaidBooks();
        LayTotals totals = Sediment.Spread(cells, receiver, direction, deposit, depositGrain, width, filled, height, sizeX, sizeZ, p.sediment, passLedger, out _,
            out _, out float[] alluvium, discharge, baseLevel, zones, null, null, grains, moving, laid, underWater, roomCap, books,
            // Water running over ground no channel is shaped for (a full lake's overflow): the depth its discharge makes (P3).
            i => depth[i] > 0f ? depth[i] : p.Geometry.Depth(discharge[i] * dischargeScale),
            // Open water is the water the world's coast makes (the sea, a large lake on a lakeshore tile), not any water at the map's edge.
            standing.IsSea, handOver);
        SheetSolver sheet = grains?.Plains?.Solves;
        if (sheet != null)
        {
            Verse.Log.Message($"[LivingLandscapes] Flood sheet: {sheet.Count} fields settled in {sheet.Milliseconds} ms, {sheet.Longest} steps at most.");
            if (sheet.Unsettled > 0)
                Verse.Log.Warning($"[LivingLandscapes] Flood sheet: {sheet.Unsettled} of {sheet.Count} fields did not settle, so lines may show where two rivers' plains meet.");
        }
        ledger.LastLaid = new LaidPass { Grains = grains, Books = books }; // the last pass's replaces the one before
        // The same two laws once more over the finished laying: they should find nothing to trim, and anything they do trim is
        // booked as held back (the log shows it), never silently dropped.
        float[] rises = DepositLedger.Rises(alluvium, 1f, roomCap);
        Hydraulics.GradeRises(cells, receiver, secondary, filled, rises, underWater, handOver);
        // The one record (owner 2026-12-17): what the ground rises by now is what the rivers laid, with its grain. The alluvium and
        // grain layers are read from it; the load is not laid again on the finished ground.
        raisedVolume = ledger.Keep(rises, laid, passLedger, totals);
        ledger.KeepWalk(grains, p.feedback.PassShare, eroded, deposited, atBase);
        accom.Observe(rises, stillNow, standing);
        if (trace != null)
        {
            // Measurement only (#186 grain order 4): copies of this pass's rise, standing and moving masks, for the invariant 2
            // diagnosis. The per-class deposit is the sediment walk's raw drop (grains.Deposit), before Spread: on standing water
            // none of that drop is laid, on seeps Spread sends it on with the water (L16), and the alluvium Spread carries in from
            // moving neighbours is not in it.
            trace.Rise.Add((float[])rises.Clone());
            trace.Standing.Add((bool[])stillNow.Clone());
            trace.Moving.Add((bool[])moving.Clone());
            trace.ClassDeposit.Add(grains.Deposit);
        }
        int raised = 0;
        for (int i = 0; i < n; i++)
        {
            if (rises[i] <= 0f)
                continue;
            height[i] += rises[i];
            // The water surface rises with the bed only where the bed is not standing water: on a lake the deposit settles under
            // the water, and the refill recomputes the spill surface from the new heights.
            if (!(stillNow[i] && !standing.IsSea(i)))
                filled[i] += rises[i];
            raised++;
        }
        return raised;
    }

    /// <summary>
    /// Which cells lie under still water (<see cref="Standing.Is"/>). A cell in a river's body (<see cref="RiverBodies"/>, issue #403) is
    /// that river's bed under its water, however low the ground: it is still only where the river itself is, or in the sea.
    /// </summary>
    private static bool[] StillWater(Standing standing, float[] bed, float[] depth, RiverBodies bodies)
    {
        var still = new bool[bed.Length];
        for (int i = 0; i < still.Length; i++)
        {
            int river = bodies?.River[i] ?? i;
            still[i] = standing.IsSea(i) || standing.Deep(river, bed[river], depth[river]);
        }
        return still;
    }

    /// <summary>
    /// Pushes the last rise of a filling lake strictly across the standing-water line so floating-point rounding cannot freeze a
    /// cell on it (<see cref="Standing.Is"/> is a strict test and the room is exactly the boundary, so without this the bed stops
    /// a float step short and stays "standing" with zero room forever). It is not a second threshold: 1 mm, one rounding guard,
    /// after which the normal land rule takes the cell the rest of the way to marsh and ground (D5 #186, architect 2026-11-09).
    /// </summary>
    private const float CrossingEpsilon = 0.001f;

    /// <summary>
    /// The accommodation cap of one pass (D5 #186): the room
    /// (<see cref="Standing.Room"/>) every standing land-water cell has left below the water surface it stands in, plus
    /// <see cref="CrossingEpsilon"/> so a fed lake finishes across the standing line instead of freezing on it. Everywhere
    /// else infinity: the sea (building land into it is the shore pass' work) and ordinary ground keep the uncapped rise.
    /// </summary>
    private static float[] RoomBelowWater(bool[] stillNow, Standing standing, float[] bed, float[] depth)
    {
        var room = new float[bed.Length];
        for (int i = 0; i < room.Length; i++)
            room[i] = stillNow[i] && !standing.IsSea(i) ? standing.Room(i, bed[i], depth[i]) + CrossingEpsilon : float.PositiveInfinity;
        return room;
    }

    /// <summary>
    /// What the feedback passes did to standing-water beds (D5, #186
    /// step W4): the standing land-water cells whose beds rose (each counted once) and the volume of that rise (metres times
    /// cells, a cell is 1 m²). How many of those cells still stand when the passes end is read from the finished ground
    /// (<see cref="StillStanding"/>); the rest filled up to marsh or ground. Reported in the export summary
    /// (<see cref="DevTools.Invariants"/>). 
    /// </summary>
    private sealed class AccommodationTally
    {
        private readonly bool[] raised;
        /// <summary>Standing land-water cells whose bed a pass raised (each counted once).</summary>
        public int cells;
        /// <summary>Metres times cells of rise on those cells, summed over the passes (m³).</summary>
        public float volume;

        public AccommodationTally(int n)
        {
            raised = new bool[n];
        }

        /// <summary>One pass's graded rises, before they touch the ground.</summary>
        public void Observe(float[] rises, bool[] stillNow, Standing standing)
        {
            for (int i = 0; i < rises.Length; i++)
            {
                if (rises[i] <= 0f || !stillNow[i] || standing.IsSea(i))
                    continue;
                volume += rises[i];
                if (!raised[i])
                {
                    raised[i] = true;
                    cells++;
                }
            }
        }

        /// <summary>Of the raised cells, the ones that are still standing water on the ground as it stands now.</summary>
        public int StillStanding(Standing standing, float[] bed, float[] depth)
        {
            int m = 0;
            for (int i = 0; i < raised.Length; i++)
                if (raised[i] && standing.Is(i, bed[i], depth[i]))
                    m++;
            return m;
        }
    }
}
