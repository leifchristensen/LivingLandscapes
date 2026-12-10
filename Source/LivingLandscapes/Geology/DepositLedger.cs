using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// Where the volume of one <see cref="Sediment.Spread"/> went, in metres times cells (thickness times one cell's area), so it
/// can be added up: <c>Offered = Laid + Clipped + Unplaced + Washload</c> (HYDRO-UNIFICATION P28, section 10 point 4).
/// </summary>
public struct LayTotals
{
    /// <summary>Everything the budget's deposits offered, converted at the ledger's kappa.</summary>
    public float Offered;

    /// <summary>Volume that is now alluvium (the thickness that was kept).</summary>
    public float Laid;

    /// <summary>Volume cut off by <c>maxThickness</c> or the room under the flood surface (a thicker deposit), or <c>minThickness</c> (a thinner one counts as none).</summary>
    public float Clipped;

    /// <summary>Volume of deposits that had no ground to settle on (all of it above its own level); booked here, not lost silently.</summary>
    public float Unplaced;

    /// <summary>Volume of the fines that settle beyond the jet's reach and leave the map (S3c, P28); part of <c>Offered</c>, not laid.</summary>
    public float Washload;

    /// <summary>Measurement only (L14 review): cells whose deposit the maxThickness stand-in cut, and cells the room under the flood surface cut (the physical limit), counting each cell by the limit that bound it.</summary>
    public int CappedCells, RoomCells;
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

    /// <summary>The thickness (metres) a deposit of <paramref name="units"/> of the budget makes before clipping.</summary>
    public float Metres(float units) => units * Kappa;

    /// <summary>
    /// Turns the budget's units laid on the ground (<paramref name="raw"/>, with their grain sums) into alluvium thickness in
    /// metres and grain size, at kappa. A thickness over <c>maxThickness</c> is cut to it, and, where <paramref name="top"/> and
    /// <paramref name="ground"/> are given, to the room under the highest flood surface that laid it (accommodation: a deposit
    /// cannot build above the water that brings it, top - ground). One under <c>minThickness</c> counts as none; the volume cut is
    /// returned in <paramref name="totals"/>.
    /// </summary>
    public void Lay(float[] raw, float[] grainSum, SedimentSettings p, float unplacedUnits, float offeredUnits, out float[] alluvium, out float[] grainSize,
        out LayTotals totals, float[] top = null, float[] ground = null)
    {
        int n = raw.Length;
        alluvium = new float[n];
        grainSize = new float[n];
        totals = new LayTotals { Offered = offeredUnits * Kappa, Unplaced = unplacedUnits * Kappa };
        for (int i = 0; i < n; i++)
        {
            if (raw[i] <= 0f)
                continue;
            float wanted = raw[i] * Kappa;
            float thickness = Mathf.Min(wanted, p.maxThickness);
            float room = top != null && ground != null && !float.IsNaN(top[i])
                ? Principles.SedimentBudget.RoomFloat(top[i], ground[i], 0f, 0f) // accommodation: the room under the flood surface
                : float.PositiveInfinity;
            thickness = Mathf.Min(thickness, room);
            // Measurement only: which limit bound this cell (the room when it is the tighter one).
            if (wanted > thickness && thickness >= p.minThickness)
            {
                if (room < p.maxThickness && room < wanted)
                    totals.RoomCells++;
                else
                    totals.CappedCells++;
            }
            if (thickness >= p.minThickness)
            {
                grainSize[i] = Mathf.Clamp01(grainSum[i] / raw[i]);
                alluvium[i] = thickness;
                totals.Laid += thickness;
                totals.Clipped += wanted - thickness;
            }
            else
                totals.Clipped += wanted;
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
