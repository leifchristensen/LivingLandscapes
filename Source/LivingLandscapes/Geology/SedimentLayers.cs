using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

public static partial class Sediment
{
    /// <summary>
    /// Spreads the deposits over the floodplain into the alluvium and grain size fields of <paramref name="system"/>, at the
    /// ledger's kappa (the one scale of the map); returns a summary for the log. The layers are built from the final network
    /// alone: the aggradation passes' rise is kept apart in the ledger (<see cref="DepositLedger.Aggraded"/>).
    /// </summary>
    /// <summary>
    /// Adds what the sea fill laid (<see cref="LandscapeGenerator.LastSeaDeposit"/>) to the rivers' deposits on the land it built
    /// (<see cref="Coastline.LastBuilt"/>): thicknesses add, and the grain is the thickness-weighted mean of the two. Sea cells stay
    /// water and are left alone. No change when the map had no sea fill.
    /// </summary>
    private static void AddSeaDeposit(float[] alluvium, float[] grainSize, GrainLoads grains)
    {
        float[] sea = LandscapeGenerator.LastSeaDeposit;
        bool[] built = Coastline.LastBuilt;
        if (sea == null || built == null || sea.Length != alluvium.Length || built.Length != alluvium.Length)
            return;
        // The grain is the map's own river's (owner decision 2026-12-17): the mean grain of what the map's rivers brought to their
        // mouths in the open sea. The sea fill (the terrain model) decides only how thick the new land is; its own grain comes from
        // the model's coarser river and could contradict the map river upstream (invariant 9, grain never coarser downstream).
        float units = 0f, indexSum = 0f;
        if (grains?.OpenSeaMouth != null)
        {
            for (int k = 0; k < grains.OpenSeaMouth.Length; k++)
            {
                units += grains.OpenSeaMouth[k];
                indexSum += grains.OpenSeaMouth[k] * grains.P.grains[k].index;
            }
        }
        float riverGrain = units > 0f ? indexSum / units : float.NaN;
        for (int i = 0; i < alluvium.Length; i++)
        {
            if (!built[i] || !(sea[i] > 0f))
                continue;
            // No map river load reached the sea: the cell keeps only what its own river laid (no grain from elsewhere).
            float g = !float.IsNaN(riverGrain) ? riverGrain : alluvium[i] > 0f ? grainSize[i] : float.NaN;
            if (float.IsNaN(g))
                continue;
            float total = alluvium[i] + sea[i];
            grainSize[i] = (alluvium[i] * grainSize[i] + sea[i] * g) / total;
            alluvium[i] = total;
        }
    }

    public static string Layers(List<int> cells, int[] receiver, float[] deposit, float[] depositGrain, float[] width, float[] filled,
        float[] natural, int sizeX, int sizeZ, SedimentSettings p, DepositLedger ledger, RiverSystem system, float total, float atBase, float eroded,
        float[] discharge = null, bool[] still = null, ConfluenceZones zones = null, int[] secondary = null, float[] secondaryShare = null, GrainLoads grains = null,
        bool[] moving = null)
    {
        // Measurement only (L17): what each channel laid on its own cells, for invariant 9 (grain does not coarsen downstream).
        var byChannel = new ChannelDeposit { ChannelOf = system.ChannelOf };
        LayTotals laid = Spread(cells, receiver, system.Flow, deposit, depositGrain, width, filled, natural, sizeX, sizeZ, p, ledger,
            out float[] alluvium, out float[] grainSize, discharge, still, zones, secondary, secondaryShare, grains, moving, byChannel);
        AddSeaDeposit(alluvium, grainSize, grains);
        system.Alluvium = alluvium;
        system.GrainSize = grainSize;
        system.OwnAlluvium = byChannel.Alluvium;
        system.OwnGrainSize = byChannel.GrainSize;
        system.Aggraded = ledger.Aggraded;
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
        for (int k = 0; k < grains.Count; k++)
        {
            float supplied = grains.Supplied[k];
            float percent = supplied > 0f ? 100f / supplied : 0f;
            // Deposited is what the channel dropped; the spread then carries the washload part of it off the map, so the three
            // shares below add up to the supply.
            // Overbank floods (we-8) are booked apart from the channel's drop: supplied = deposited + overbank + exits.
            float flood = grains.Overbanked[k];
            float wash = grains.WashloadByClass[k], settled = grains.Deposited[k] + flood - wash, exits = grains.Exits[k];
            parts.Add($"{p.grains[k].name}: supplied {supplied:0}, settled on the map {settled:0} ({settled * percent:0.0}%)" +
                      (flood > 0f ? $" of which by floods {flood:0} ({flood * percent:0.0}%)" : "") + ", " +
                      $"washed off the map {wash:0} ({wash * percent:0.0}%), left at channel ends {exits:0} ({exits * percent:0.0}%)");
        }
        string classLine = ", classes: " + string.Join("; ", parts) +
                           $"; supply by source: bed {grains.SuppliedByBed:0}, loose sand {grains.SuppliedByLooseSand:0}, " +
                           $"impact {grains.SuppliedByGouging:0}, entering rivers {grains.SuppliedByEntry:0}";
        return $"sediment: {eroded:0} supplied, {total:0} deposited ({(total > 0f ? 100f * atBase / total : 0f):0}% at base level), " +
               $"alluvium over {100f * covered / filled.Length:0.0}% of the map ({100f * visible / filled.Length:0.0}% at least {p.visibleThickness:0.00} m, the visible line), thickest {thickest:0.00} m " +
               $"(kappa {ledger.Kappa:0.####} m per unit, real units: e {p.transportEfficiency:0.###}, share {p.activeShare:0.###E+0}, {p.accumulationYears:0} yr, k {p.capacityPerPower:0.###}, M {p.dischargePerCubicMetre:0}, porosity {p.porosity:0.##}; ledger: offered {laid.Offered:0} m3 = laid {laid.Laid:0} (of which on still-water beds {laid.LaidInStillWater:0}, thinner than the layer's {p.minThickness:0.00} m {laid.Trace:0}) + sea {laid.Sea:0} + lake (sink overfill) {laid.Lake:0} (jet {laid.LakeByJet:0}, channel ending in a sink's water {laid.LakeAtChannelEnd:0}, dry low point {laid.LakeAtLowPoint:0}; {laid.SinkRegions} sinks with water, {laid.LowPointSinks} dry low points) + exit {laid.Exit:0} + washload {laid.Washload:0} + unplaced {laid.Unplaced:0}, " +
               $"closes to {laid.Offered - (laid.Laid + laid.Sea + laid.Lake + laid.Exit + laid.Washload + laid.Unplaced):0.###}; {laid.RoomCells} cells had no room for part of a deposit, which travelled on; still water with an outlet sent {laid.ThroughOutlets:0} on through it from {laid.OutletRegions} regions; " +
               $"seeps dropped {laid.SeepOffered:0}; load leaving seep water (their own drop plus any carried into them, so it can exceed the drop): into running water {laid.SeepToChannel:0}, still water {laid.SeepToStill:0}, dry low points {laid.SeepToLowPoint:0}, the map exit {laid.SeepToExit:0}, unplaced {laid.SeepUnplaced:0})" +
               $", grain cells >0.05m: silty {silty}, mid {mid}, coarse {coarse}" + classLine;
    }
}
