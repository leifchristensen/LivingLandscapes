using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// Where the volume of one <see cref="Sediment.Spread"/> went, in metres times cells (thickness times one cell's area), so it
/// can be added up (sediment budget conservation, P28; L14b bypass, #186):
/// <c>Offered = Laid + Sea + Lake + Exit + Washload + Unplaced</c>. Nothing is cut off: a deposit that finds no room under
/// the flood surface travels on downstream until it is laid or leaves.
/// </summary>
public struct LayTotals
{
    /// <summary>Everything the budget's deposits offered, converted at the ledger's kappa.</summary>
    public float Offered;

    /// <summary>Volume laid on the ground (all of it raises the ground in the aggradation passes).</summary>
    public float Laid;

    /// <summary>
    /// Volume the spread laid that the passes did not let the ground rise by: a deposit may not stand higher than the bed upstream of
    /// it (<see cref="Hydraulics.GradeRises"/>), and a lake bed rises only through its room. It is on no cell. Over the passes,
    /// <c>Offered = Laid + HeldBack + Sea + Lake + Exit + Washload + Unplaced</c>; one spread alone has none.
    /// </summary>
    public float HeldBack;

    /// <summary>Adds another spread's volumes and counts (the passes of one map lay one load between them).</summary>
    public void Add(LayTotals o)
    {
        Offered += o.Offered; Laid += o.Laid; Trace += o.Trace; Sea += o.Sea; Lake += o.Lake; LakeByJet += o.LakeByJet;
        LakeAtChannelEnd += o.LakeAtChannelEnd; LakeAtLowPoint += o.LakeAtLowPoint; ThroughOutlets += o.ThroughOutlets;
        OutletRegions += o.OutletRegions; SinkRegions += o.SinkRegions; LowPointSinks += o.LowPointSinks; Exit += o.Exit;
        Washload += o.Washload; Unplaced += o.Unplaced; LaidInStillWater += o.LaidInStillWater; RoomCells += o.RoomCells;
        SeepOffered += o.SeepOffered; SeepToChannel += o.SeepToChannel; SeepToStill += o.SeepToStill; SeepToLowPoint += o.SeepToLowPoint;
        SeepToExit += o.SeepToExit; SeepUnplaced += o.SeepUnplaced; HeldBack += o.HeldBack;
    }

    /// <summary>
    /// Measurement only: of <see cref="Laid"/>, the volume on cells where the deposit is thinner than <c>minThickness</c>. It is on the
    /// ground (the aggradation passes raise the ground by it) but the alluvium layer does not show it (L14b review: no longer lost).
    /// </summary>
    public float Trace;

    /// <summary>Volume carried into the sea: a still region open to the map's edge that the jet's reach had no room for, or the load a channel ending in it still carried.</summary>
    public float Sea;

    /// <summary>
    /// Volume a sink kept with no room left for it (L14c, #302): only a closed basin with no outlet keeps load it cannot lay. Still
    /// water with an outlet passes it on (<see cref="ThroughOutlets"/>). The sum of <see cref="LakeByJet"/>,
    /// <see cref="LakeAtChannelEnd"/> and <see cref="LakeAtLowPoint"/>. What still water lays on its bed is in <see cref="Laid"/>
    /// (<see cref="LaidInStillWater"/>).
    /// </summary>
    public float Lake;

    /// <summary>Measurement only: of <see cref="Lake"/>, the overfill of a mouth's jet into a sink's water that the whole region had no room for.</summary>
    public float LakeByJet;

    /// <summary>Measurement only: of <see cref="Lake"/>, the load a channel ending in a sink's still water carried to its end.</summary>
    public float LakeAtChannelEnd;

    /// <summary>Measurement only: of <see cref="Lake"/>, the load a channel ending at a dry low point inside the map (a sink) carried to it.</summary>
    public float LakeAtLowPoint;

    /// <summary>
    /// Measurement only, not a ledger term: the volume still water enclosed inside the map (a lake or a still reach) had no room
    /// for and sent on through its outlet (L14c, #302). It travels on and ends in the other terms.
    /// </summary>
    public float ThroughOutlets;

    /// <summary>Measurement only: still regions that sent load on through their outlet, and sinks with standing water that kept load (L14c).</summary>
    public int OutletRegions, SinkRegions;

    /// <summary>Measurement only: dry low points inside the map (sinks with no standing water) that kept load (L14c).</summary>
    public int LowPointSinks;

    /// <summary>Volume carried off the map by a channel ending at the map's edge, after finding no room on the way.</summary>
    public float Exit;

    /// <summary>Volume of the fines that settle beyond the jet's reach and leave the map (S3c, P28); part of <c>Offered</c>, not laid.</summary>
    public float Washload;

    /// <summary>Guard: deposits with no grain class, or load handed to a cell outside the walked network; zero on a valid network, booked not lost.</summary>
    public float Unplaced;

    /// <summary>Measurement only: of <see cref="Laid"/>, the volume laid on still-water cells (sea and lake beds).</summary>
    public float LaidInStillWater;

    /// <summary>Measurement only: cells that refused part of a deposit for want of room under the flood surface (the load went on).</summary>
    public int RoomCells;

    /// <summary>
    /// Measurement only, not a ledger term (L16, owner 2026-12-12): the load the walk dropped on seeps (channel cells whose water
    /// does not run and that are not still water). A seep lays nothing: this load travels on with the seep's water and ends in the
    /// ledger terms above. Load carried into a seep from elsewhere is not in it, so the SeepTo* totals below can exceed it.
    /// </summary>
    public float SeepOffered;

    /// <summary>
    /// Measurement only (L16): where load first left a seep's water (its own drop and anything carried to it): into running water,
    /// into still water (a lake, a still reach or the sea, where the jet and still-water laws place it), into a dry low point
    /// inside the map, off the map's edge, or unplaced (a receiver outside the walked network). From running and still water it
    /// travels on under the laws above.
    /// </summary>
    public float SeepToChannel, SeepToStill, SeepToLowPoint, SeepToExit, SeepUnplaced;
}

/// <summary>
/// The deposit ledger of one map (HYDRO-UNIFICATION E3 and D2, issue #186 step S4): the one conversion from the sediment
/// budget's units to metres of alluvium (<see cref="Kappa"/>), and the one record of what the rivers laid: the aggradation passes
/// lay the load, the ground rises by it, and the ledger keeps its thickness, its grain and where the rest went (owner decision
/// 2026-12-17: one laying, one record). The alluvium and grain layers are read from it (<see cref="Layers"/>); nothing lays the
/// load a second time. It is an instance made in <c>TerrainChannels.Build</c> and passed down, not a static.
///
/// Kappa is in real units (owner 2026-12-10): the same on every map, from the physical conversion of the settings
/// (<see cref="Principles.SedimentBudget.MetresPerBudgetUnit"/>), so the same deposit is the same thickness in every call, every pass
/// and on every map. It replaced a per-map kappa that scaled the 90th percentile of covered ground to 1 m (rule R24, 2026-10-20).
/// </summary>
public sealed class DepositLedger
{
    /// <summary>Metres of alluvium per unit of the sediment budget on one cell (real units, the same on every map).</summary>
    public float Kappa { get; }

    /// <summary>
    /// The rise the aggradation passes gave the ground, per cell (metres), summed over the passes: everything the rivers laid there.
    /// </summary>
    public float[] Aggraded { get; private set; }

    /// <summary>Sum over the passes of rise x grain index, per cell; <see cref="Aggraded"/> divides it into the deposit's mean grain.</summary>
    public float[] GrainSum { get; private set; }

    /// <summary>
    /// Measurement only (L17, invariant 9): the part of <see cref="Aggraded"/> and <see cref="GrainSum"/> each cell took from deposits of
    /// its own channel, as the channels stood in the pass that laid it. Null when no pass recorded channels.
    /// </summary>
    public float[] OwnAggraded { get; private set; }

    /// <inheritdoc cref="OwnAggraded"/>
    public float[] OwnGrainSum { get; private set; }

    /// <summary>Where the load of all passes went, in metres times cells (<see cref="LayTotals"/>).</summary>
    public LayTotals Totals;

    /// <summary>
    /// The sediment walks of the passes, each weighted by its share of the accumulation time: per grain class what was supplied,
    /// dropped by the channel, left by floods, washed off the map and left at channel ends; the supply by source; and the walk's
    /// totals (supplied, deposited, deposited at base level). Budget units of the whole accumulation time.
    /// </summary>
    public float[] ClassSupplied, ClassDeposited, ClassOverbanked, ClassWashload, ClassExits;

    /// <inheritdoc cref="ClassSupplied"/>
    public float SuppliedByBed, SuppliedByLooseSand, SuppliedByGouging, SuppliedByEntry, WalkEroded, WalkDeposited, WalkAtBase;

    /// <summary>Passes kept so far.</summary>
    public int Passes { get; private set; }

    /// <summary>
    /// Measurement only (issue 379): the last pass's walk and the books of its laying step, for the sediment checks (owner
    /// decision 2026-12-22: the checks judge the last pass only, the one laid on the routing nearest the finished map). Null
    /// until a pass has laid. Nothing reads it back into the map.
    /// </summary>
    public LaidPass LastLaid;

    /// <summary>
    /// What the rivers moved about on their own beds (<see cref="Rework"/>), in metres times cells: dug from their deposits, dug from the ground below
    /// them, piled up, and what came in over the ends of the stretch beyond what left (below 0: more left).
    /// <c>BedPiled = BedDugDeposit + BedDugGround + BedThroughEnds</c>.
    /// </summary>
    public float BedDugDeposit, BedDugGround, BedPiled, BedThroughEnds;

    /// <summary>Total of <see cref="Aggraded"/> (metres times cells).</summary>
    public float AggradedVolume { get; private set; }

    /// <summary>The ledger of the default settings.</summary>
    public DepositLedger() : this(new SedimentSettings())
    {
    }

    /// <summary>
    /// The ledger of <paramref name="p"/>: kappa from its physical conversion, over <paramref name="timeShare"/> of the accumulation time
    /// (kappa is proportional to the time: <see cref="Principles.SedimentBudget.MetresPerBudgetUnit"/>).
    /// </summary>
    public DepositLedger(SedimentSettings p, float timeShare = 1f)
    {
        Kappa = KappaOf(p) * timeShare;
    }

    /// <summary>
    /// Kappa (metres per budget unit) of the settings: Bagnold's volume of solids per unit of stream power over the accumulation time,
    /// laid at the deposit's porosity on one cell (<see cref="Principles.SedimentBudget.MetresPerBudgetUnit"/>).
    /// </summary>
    public static float KappaOf(SedimentSettings p) =>
        (float)Principles.SedimentBudget.MetresPerBudgetUnit(p.transportEfficiency, p.activeShare, p.accumulationYears, p.capacityPerPower,
            p.dischargePerCubicMetre, p.porosity, p.cellArea);

    /// <summary>The thickness (metres) a deposit of <paramref name="units"/> of the budget makes.</summary>
    public float Metres(float units) => units * Kappa;

    /// <summary>
    /// Turns the budget's units laid on the ground (<paramref name="raw"/>, with their grain sums) into alluvium thickness in
    /// metres and grain size, at kappa. The room under the flood surface was already kept while laying (<see cref="Sediment.Spread"/>
    /// passes on what has no room), so nothing is cut here. <paramref name="onGround"/> is every cell's thickness; the alluvium layer
    /// (<paramref name="alluvium"/>) leaves out cells under <c>minThickness</c> (a display threshold of the layer only; their volume
    /// is booked as <see cref="LayTotals.Trace"/>, part of <see cref="LayTotals.Laid"/>).
    /// </summary>
    public void Lay(float[] raw, float[] grainSum, SedimentSettings p, float offeredUnits, out float[] alluvium, out float[] grainSize,
        out float[] onGround, out LayTotals totals)
    {
        int n = raw.Length;
        alluvium = new float[n];
        grainSize = new float[n];
        onGround = new float[n];
        totals = new LayTotals { Offered = offeredUnits * Kappa };
        for (int i = 0; i < n; i++)
        {
            if (raw[i] <= 0f)
                continue;
            float thickness = raw[i] * Kappa;
            onGround[i] = thickness;
            totals.Laid += thickness;
            if (thickness >= p.minThickness)
            {
                grainSize[i] = Mathf.Clamp01(grainSum[i] / raw[i]);
                alluvium[i] = thickness;
            }
            else
                totals.Trace += thickness;
        }
    }

    /// <summary>
    /// One aggradation pass: the ground rises by <paramref name="share"/> of this pass's alluvium. Adds the rise to
    /// <see cref="Aggraded"/> and returns it per cell, so the pass's rise sum is exactly share times the layer's sum.
    /// </summary>
    public float[] Raise(float[] alluvium, float share, out float volume) => Raise(alluvium, share, null, out volume);

    /// <summary>
    /// One aggradation pass with an accommodation cap (D5, issue #186): where <paramref name="room"/> is given, a cell rises by
    /// at most its room (the rise at which standing water stops standing, <c>Standing.Room</c>), and the ledger books the CAPPED
    /// rise in <see cref="Aggraded"/>. <paramref name="room"/> null means no cap, exactly the share-only pass.
    /// </summary>
    public float[] Raise(float[] alluvium, float share, float[] room, out float volume)
    {
        float[] rise = Rises(alluvium, share, room);
        volume = Book(rise);
        return rise;
    }

    /// <summary>The rise a pass's deposit gives each cell, capped by its room (null: no cap); books nothing.</summary>
    public static float[] Rises(float[] alluvium, float share, float[] room)
    {
        var rise = new float[alluvium.Length];
        for (int i = 0; i < alluvium.Length; i++)
        {
            if (alluvium[i] <= 0f)
                continue;
            // Shared law: min(share x alluvium, room). The product of two floats is exact in double and rounding is monotonic, so the
            // rounded result equals the old float product capped with Mathf.Min (only a NaN alluvium, never seen on a valid map,
            // would come out NaN instead of the room).
            rise[i] = (float)Principles.SedimentBudget.Aggradation(alluvium[i], share, room != null ? room[i] : float.PositiveInfinity);
        }
        return rise;
    }

    /// <summary>
    /// Books what one river moved about on its bed (issue #446; owner 2026-12-31: one account, "bars get the dug-up mix"). Where it dug, the deposit
    /// goes first, in its own grain, and below that the old ground, which counts as the bed's sand. What it piled up is made of what it dug,
    /// all mixed; what the digging does not cover came in with the water, as sand.
    /// </summary>
    /// <param name="moved">Rise of the bed per map cell (m; below 0: dug).</param>
    /// <param name="sandIndex">Grain index of the bed's sand.</param>
    public void Rework(IReadOnlyCollection<(int cell, float rise)> moved, float sandIndex)
    {
        // No pass kept a record (the feedback passes switched off, a test run only): there is no account to enter this in.
        if (Aggraded == null || GrainSum == null)
            return;
        float deposit = 0f, ground = 0f, piled = 0f, grains = 0f;
        foreach ((int i, float rise) in moved)
        {
            if (rise >= 0f)
            {
                piled += rise;
                continue;
            }
            float taken = Mathf.Min(Aggraded[i], -rise);
            if (taken > 0f)
            {
                float left = 1f - taken / Aggraded[i];
                grains += GrainSum[i] * (1f - left);
                Aggraded[i] *= left;
                GrainSum[i] *= left;
                if (OwnAggraded != null)
                {
                    OwnAggraded[i] *= left;
                    OwnGrainSum[i] *= left;
                }
            }
            deposit += taken;
            ground += -rise - taken;
        }
        float dug = deposit + ground, through = piled - dug;
        grains += ground * sandIndex;
        float mix = through > 0f ? (grains + through * sandIndex) / piled : dug > 0f ? grains / dug : sandIndex;
        foreach ((int i, float rise) in moved)
        {
            if (rise <= 0f)
                continue;
            Aggraded[i] += rise;
            GrainSum[i] += rise * mix;
            if (OwnAggraded != null)
            {
                OwnAggraded[i] += rise;
                OwnGrainSum[i] += rise * mix;
            }
        }
        AggradedVolume += piled - deposit;
        BedDugDeposit += deposit;
        BedDugGround += ground;
        BedPiled += piled;
        BedThroughEnds += through;
    }

    private float Book(float[] rise)
    {
        Aggraded ??= new float[rise.Length];
        float volume = 0f;
        for (int i = 0; i < rise.Length; i++)
        {
            Aggraded[i] += rise[i];
            volume += rise[i];
        }
        AggradedVolume += volume;
        return volume;
    }

    /// <summary>
    /// Keeps one pass in the record: the ground rose by <paramref name="rises"/> (metres, after the pass's caps) out of what the
    /// spread laid (<paramref name="laid"/>, its raw units at <paramref name="pass"/>'s kappa); the rise keeps the laid deposit's
    /// grain and the share its own channel laid, and what the caps held back is booked (<see cref="LayTotals.HeldBack"/>).
    /// <paramref name="totals"/> is where the spread sent the pass's load. Returns the volume risen.
    /// </summary>
    public float Keep(float[] rises, ChannelDeposit laid, DepositLedger pass, LayTotals totals)
    {
        int n = rises.Length;
        GrainSum ??= new float[n];
        if (laid.OwnRaw != null && OwnAggraded == null)
        {
            OwnAggraded = new float[n];
            OwnGrainSum = new float[n];
        }
        float held = 0f;
        for (int i = 0; i < n; i++)
        {
            float raw = laid.Raw[i];
            if (raw <= 0f)
                continue;
            float offered = raw * pass.Kappa;
            held += offered - rises[i];
            if (rises[i] <= 0f)
                continue;
            float metresPerUnit = rises[i] / raw;
            GrainSum[i] += laid.GrainSum[i] * metresPerUnit;
            if (laid.OwnRaw != null)
            {
                OwnAggraded[i] += laid.OwnRaw[i] * metresPerUnit;
                OwnGrainSum[i] += laid.OwnGrainSum[i] * metresPerUnit;
            }
        }
        totals.Laid -= held;
        totals.HeldBack += held;
        Totals.Add(totals);
        Passes++;
        return Book(rises);
    }

    /// <summary>Adds a pass's sediment walk to the class record, weighted by the pass's share of the accumulation time.</summary>
    public void KeepWalk(GrainLoads grains, float share, float eroded, float deposited, float atBase)
    {
        int k = grains.Count;
        ClassSupplied ??= new float[k];
        ClassDeposited ??= new float[k];
        ClassOverbanked ??= new float[k];
        ClassWashload ??= new float[k];
        ClassExits ??= new float[k];
        for (int i = 0; i < k; i++)
        {
            ClassSupplied[i] += grains.Supplied[i] * share;
            ClassDeposited[i] += grains.Deposited[i] * share;
            ClassOverbanked[i] += grains.Overbanked[i] * share;
            ClassWashload[i] += grains.WashloadByClass[i] * share;
            ClassExits[i] += grains.Exits[i] * share;
        }
        SuppliedByBed += grains.SuppliedByBed * share;
        SuppliedByLooseSand += grains.SuppliedByLooseSand * share;
        SuppliedByGouging += grains.SuppliedByGouging * share;
        SuppliedByEntry += grains.SuppliedByEntry * share;
        WalkEroded += eroded * share;
        WalkDeposited += deposited * share;
        WalkAtBase += atBase * share;
    }

    /// <summary>
    /// The alluvium and grain layers, read from the record: every cell's deposit and its mean grain (0 fines to 1 gravel); the
    /// alluvium layer leaves out cells thinner than <c>minThickness</c> (a display threshold of the layer only, rule R30). The own
    /// layers are the same for the part each cell's own channel laid (null when not recorded).
    /// </summary>
    public void Layers(int cells, SedimentSettings p, out float[] alluvium, out float[] grainSize, out float[] ownAlluvium, out float[] ownGrainSize)
    {
        Read(Aggraded, GrainSum, cells, p.minThickness, out alluvium, out grainSize);
        ownAlluvium = ownGrainSize = null;
        if (OwnAggraded != null)
            Read(OwnAggraded, OwnGrainSum, cells, p.minThickness, out ownAlluvium, out ownGrainSize);
    }

    private static void Read(float[] metres, float[] grainSum, int cells, float thinnest, out float[] layer, out float[] grain)
    {
        layer = new float[cells];
        grain = new float[cells];
        for (int i = 0; metres != null && i < cells; i++)
        {
            if (metres[i] < thinnest || metres[i] <= 0f)
                continue;
            layer[i] = metres[i];
            grain[i] = Mathf.Clamp01(grainSum[i] / metres[i]);
        }
    }
}
