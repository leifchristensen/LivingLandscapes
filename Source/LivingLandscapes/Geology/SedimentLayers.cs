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
    public static string Layers(List<int> cells, int[] receiver, float[] deposit, float[] depositGrain, float[] width, float[] filled,
        float[] natural, int sizeX, int sizeZ, SedimentSettings p, DepositLedger ledger, RiverSystem system, float total, float atBase, float eroded,
        float[] discharge = null, bool[] still = null, ConfluenceZones zones = null, int[] secondary = null, float[] secondaryShare = null, GrainLoads grains = null)
    {
        LayTotals laid = Spread(cells, receiver, system.Flow, deposit, depositGrain, width, filled, natural, sizeX, sizeZ, p, ledger,
            out float[] alluvium, out float[] grainSize, discharge, still, zones, secondary, secondaryShare, grains);
        system.Alluvium = alluvium;
        system.GrainSize = grainSize;
        system.Aggraded = ledger.Aggraded;
        int covered = 0, silty = 0, mid = 0, coarse = 0;
        float thickest = 0f;
        for (int i = 0; i < alluvium.Length; i++)
        {
            float a = alluvium[i];
            if (a > 0.05f)
            {
                covered++;
                if (grainSize[i] < 0.33f) silty++;
                else if (grainSize[i] <= 0.5f) mid++;
                else coarse++;
            }
            thickest = Mathf.Max(thickest, a);
        }
        string classLine = "";
        if (grains != null)
        {
            var parts = new List<string>();
            for (int k = 0; k < grains.Count; k++)
            {
                float supplied = grains.Supplied[k];
                float pct = supplied > 0f ? 100f * grains.Deposited[k] / supplied : 0f;
                float exitPct = supplied > 0f ? 100f * grains.Exits[k] / supplied : 0f;
                float washPct = supplied > 0f ? 100f * grains.WashloadByClass[k] / supplied : 0f;
                parts.Add($"{p.grains[k].name}: supplied {supplied:0} (100%), deposited {grains.Deposited[k]:0} ({pct:0.0}%), exits {grains.Exits[k]:0} ({exitPct:0.0}%), washload {grains.WashloadByClass[k]:0} ({washPct:0.0}%)");
            }
            classLine = ", classes: " + string.Join("; ", parts);
        }
        return $"sediment: {eroded:0} supplied, {total:0} deposited ({(total > 0f ? 100f * atBase / total : 0f):0}% at base level), " +
               $"alluvium over {100f * covered / filled.Length:0.0}% of the map, thickest {thickest:0.00} m " +
               $"(kappa {ledger.Kappa:0.####}{(ledger.KappaClamped ? " clamped" : "")}, laid {laid.Laid:0} m3, clipped {laid.Clipped:0}, unplaced {laid.Unplaced:0}{(grains != null ? $", washload {laid.Washload:0}" : "")})" +
               $", grain cells >0.05m: silty {silty}, mid {mid}, coarse {coarse}" + classLine;
    }
}
