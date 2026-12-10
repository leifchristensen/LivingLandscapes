using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// Where the volume of one <see cref="Sediment.Spread"/> went, in metres times cells (thickness times one cell's area), so it
/// can be added up (sediment budget conservation, P28; L14b bypass, #186):
/// <c>Offered = Laid + Trace + Sea + Lake + Exit + Washload + Unplaced</c>. Nothing is cut off: a deposit that finds no room under
/// the flood surface travels on downstream until it is laid or leaves.
/// </summary>
public struct LayTotals
{
    /// <summary>Everything the budget's deposits offered, converted at the ledger's kappa.</summary>
    public float Offered;

    /// <summary>Volume that is now alluvium (in the layer).</summary>
    public float Laid;

    /// <summary>Volume laid thinner than <c>minThickness</c> on its cell: on the ground, but too thin to count as alluvium in the layer.</summary>
    public float Trace;

    /// <summary>Volume carried into the sea: a still region open to the map's edge that the jet's reach had no room for, or the load a channel ending in it still carried.</summary>
    public float Sea;

    /// <summary>Volume a closed still region (a lake inside the map) had no room for under the mouth's flood surface.</summary>
    public float Lake;

    /// <summary>Volume carried off the map by a channel with no receiver, after finding no room on the way.</summary>
    public float Exit;

    /// <summary>Volume of the fines that settle beyond the jet's reach and leave the map (S3c, P28); part of <c>Offered</c>, not laid.</summary>
    public float Washload;

    /// <summary>Guard: deposits with no grain class, or load handed to a cell outside the walked network; zero on a valid network, booked not lost.</summary>
    public float Unplaced;

    /// <summary>Measurement only: of <see cref="Laid"/>, the volume laid on still-water cells (sea and lake beds).</summary>
    public float LaidInStillWater;

    /// <summary>Measurement only: cells that refused part of a deposit for want of room under the flood surface (the load went on).</summary>
    public int RoomCells;
}

/// <summary>
/// The deposit ledger of one map (HYDRO-UNIFICATION E3 and D2, issue #186 step S4): the one conversion from the sediment
/// budget's units to metres of alluvium (<see cref="Kappa"/>), and the one place the aggradation passes' rise is kept. It is an
/// instance made in <c>TerrainChannels.Build</c> and passed down, not a static.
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
    /// The rise the aggradation passes gave the ground, per cell (metres), summed over the passes. It is kept for the height only:
    /// the final alluvium is rebuilt from the final network, and soil depth counts alluvium beyond this rise (it is in the landform).
    /// </summary>
    public float[] Aggraded { get; private set; }

    /// <summary>Total of <see cref="Aggraded"/> (metres times cells).</summary>
    public float AggradedVolume { get; private set; }

    /// <summary>The ledger of the default settings.</summary>
    public DepositLedger() : this(new SedimentSettings())
    {
    }

    /// <summary>The ledger of <paramref name="p"/>: kappa from its physical conversion.</summary>
    public DepositLedger(SedimentSettings p)
    {
        Kappa = KappaOf(p);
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
    /// passes on what has no room), so nothing is cut here. One under <c>minThickness</c> counts as no alluvium and is booked as
    /// <see cref="LayTotals.Trace"/>.
    /// </summary>
    public void Lay(float[] raw, float[] grainSum, SedimentSettings p, float offeredUnits, out float[] alluvium, out float[] grainSize,
        out LayTotals totals)
    {
        int n = raw.Length;
        alluvium = new float[n];
        grainSize = new float[n];
        totals = new LayTotals { Offered = offeredUnits * Kappa };
        for (int i = 0; i < n; i++)
        {
            if (raw[i] <= 0f)
                continue;
            float thickness = raw[i] * Kappa;
            if (thickness >= p.minThickness)
            {
                grainSize[i] = Mathf.Clamp01(grainSum[i] / raw[i]);
                alluvium[i] = thickness;
                totals.Laid += thickness;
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
        Aggraded ??= new float[alluvium.Length];
        var rise = new float[alluvium.Length];
        volume = 0f;
        for (int i = 0; i < alluvium.Length; i++)
        {
            if (alluvium[i] <= 0f)
                continue;
            // Shared law: min(share x alluvium, room). The product of two floats is exact in double and rounding is monotonic, so the
            // rounded result equals the old float product capped with Mathf.Min (only a NaN alluvium, never seen on a valid map,
            // would come out NaN instead of the room).
            rise[i] = (float)Principles.SedimentBudget.Aggradation(alluvium[i], share, room != null ? room[i] : float.PositiveInfinity);
            Aggraded[i] += rise[i];
            volume += rise[i];
        }
        AggradedVolume += volume;
        return rise;
    }
}
