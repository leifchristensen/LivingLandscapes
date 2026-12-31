using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

public static partial class Sediment
{
    /// <summary>
    /// Writes the alluvium and grain size fields of <paramref name="system"/> from the ledger's record of what the passes laid
    /// (<see cref="DepositLedger.Layers"/>) and returns a summary for the log. Nothing is laid here (owner decision 2026-12-17:
    /// one laying, one record; the layers used to lay the whole load a second time on ground the passes had already raised with it).
    /// </summary>
    public static string Layers(int n, SedimentSettings p, DepositLedger ledger, RiverSystem system, bool[] still = null)
    {
        ledger.Layers(n, p, out float[] alluvium, out float[] grainSize, out float[] ownAlluvium, out float[] ownGrainSize);
        LayTotals laid = ledger.Totals;
        // Measurement only (issue 379): the last pass's walk and the books of its laying step, for the sediment checks
        // (invariants 15 to 20; owner decision 2026-12-22: the last pass only, laid on the routing nearest the finished map).
        system.LaidGrains = ledger.LastLaid?.Grains;
        system.Laid = ledger.LastLaid?.Books;
        system.Alluvium = alluvium;
        system.GrainSize = grainSize;
        system.OwnAlluvium = ownAlluvium;
        system.OwnGrainSize = ownGrainSize;
        system.Aggraded = ledger.Aggraded;
        // On still-water beds, as the record stands (the passes' own counts would add the same bed up once per pass).
        laid.LaidInStillWater = 0f;
        float trace = 0f;
        for (int i = 0; ledger.Aggraded != null && i < n; i++)
        {
            if (still != null && still[i])
                laid.LaidInStillWater += ledger.Aggraded[i];
            if (ledger.Aggraded[i] > 0f && alluvium[i] <= 0f)
                trace += ledger.Aggraded[i];
        }
        laid.Trace = trace;
        float total = ledger.WalkDeposited, atBase = ledger.WalkAtBase, eroded = ledger.WalkEroded;
        int classes = p.grains.Count;
        int covered = 0, visible = 0, silty = 0, mid = 0, coarse = 0;
        float thickest = 0f;
        for (int i = 0; i < alluvium.Length; i++)
        {
            float a = alluvium[i];
            if (a > 0.05f)
            {
                covered++;
                if (a >= p.visibleThickness)
                    visible++;
                if (grainSize[i] < 0.33f) silty++;
                else if (grainSize[i] <= 0.5f) mid++;
                else coarse++;
            }
            thickest = Mathf.Max(thickest, a);
        }
        system.SiltyCells = silty;
        system.MidGrainCells = mid;
        system.CoarseGrainCells = coarse;
        var parts = new List<string>();
        for (int k = 0; ledger.ClassSupplied != null && k < classes; k++)
        {
            float supplied = ledger.ClassSupplied[k];
            float percent = supplied > 0f ? 100f / supplied : 0f;
            // Deposited is what the channel dropped; the spread then carries the washload part of it off the map, so the three
            // shares below add up to the supply.
            // Overbank floods (we-8) are booked apart from the channel's drop: supplied = deposited + overbank + exits.
            float flood = ledger.ClassOverbanked[k];
            float wash = ledger.ClassWashload[k], settled = ledger.ClassDeposited[k] + flood - wash, exits = ledger.ClassExits[k];
            parts.Add($"{p.grains[k].name}: supplied {supplied:0}, settled on the map {settled:0} ({settled * percent:0.0}%)" +
                      (flood > 0f ? $" of which by floods {flood:0} ({flood * percent:0.0}%)" : "") + ", " +
                      $"washed off the map {wash:0} ({wash * percent:0.0}%), left at channel ends {exits:0} ({exits * percent:0.0}%)");
        }
        string classLine = ", classes: " + string.Join("; ", parts) +
                           $"; supply by source: bed {ledger.SuppliedByBed:0}, loose sand {ledger.SuppliedByLooseSand:0}, " +
                           $"impact {ledger.SuppliedByGouging:0}, entering rivers {ledger.SuppliedByEntry:0}";
        return $"sediment: {eroded:0} supplied, {total:0} deposited ({(total > 0f ? 100f * atBase / total : 0f):0}% at base level), " +
               $"alluvium over {100f * covered / n:0.0}% of the map ({100f * visible / n:0.0}% at least {p.visibleThickness:0.00} m, the visible line), thickest {thickest:0.00} m " +
               $"(kappa {ledger.Kappa:0.####} m per unit, real units: e {p.transportEfficiency:0.###}, share {p.activeShare:0.###E+0}, {p.accumulationYears:0} yr, k {p.capacityPerPower:0.###}, M {p.dischargePerCubicMetre:0}, porosity {p.porosity:0.##}; ledger over {ledger.Passes} passes, each laying its share of the load once: offered {laid.Offered:0} m3 = laid {laid.Laid:0} (of which on still-water beds {laid.LaidInStillWater:0}, thinner than the layer's {p.minThickness:0.00} m {laid.Trace:0}) + sea {laid.Sea:0} + lake (sink overfill) {laid.Lake:0} (jet {laid.LakeByJet:0}, channel ending in a sink's water {laid.LakeAtChannelEnd:0}, dry low point {laid.LakeAtLowPoint:0}; {laid.SinkRegions} sinks with water, {laid.LowPointSinks} dry low points) + held back by the passes' caps (no deposit above the bed upstream, a lake bed only through its room) {laid.HeldBack:0} + exit {laid.Exit:0} + washload {laid.Washload:0} + unplaced {laid.Unplaced:0}, " +
               $"closes to {laid.Offered - (laid.Laid + laid.HeldBack + laid.Sea + laid.Lake + laid.Exit + laid.Washload + laid.Unplaced):0.###}; {laid.RoomCells} cells had no room for part of a deposit, which travelled on; still water with an outlet sent {laid.ThroughOutlets:0} on through it from {laid.OutletRegions} regions; " +
               $"seeps dropped {laid.SeepOffered:0}; load leaving seep water (their own drop plus any carried into them, so it can exceed the drop): into running water {laid.SeepToChannel:0}, still water {laid.SeepToStill:0}, dry low points {laid.SeepToLowPoint:0}, the map exit {laid.SeepToExit:0}, unplaced {laid.SeepUnplaced:0})" +
               $"; moved on the beds of wide rivers (issue 446): piled {ledger.BedPiled:0} = dug from deposits {ledger.BedDugDeposit:0} + from the ground below {ledger.BedDugGround:0} + in less out over the ends {ledger.BedThroughEnds:0}" +
               $", grain cells >0.05m: silty {silty}, mid {mid}, coarse {coarse}" + classLine;
    }
}
