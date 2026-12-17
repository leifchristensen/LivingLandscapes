using System.Text;
using LudeonTK;
using RimWorld;
using UnityEngine;
using Verse;

namespace LivingLandscapes.DevTools;

/// <summary>
/// Issue 102 (forest agarilux glow not drawn): places vanilla and forest agarilux and glowstool in a row at the clicked cell and
/// logs what vanilla's glow grid holds at each and 3 cells away (colour and sky cover as the lighting overlay reads them, ground
/// glow as Lit % reads it), so a missing picture can be told from a missing number.
/// </summary>
public static class GlowCheckDebugActions
{
    private static readonly string[] Defs = { "Agarilux", "LL_ForestAgarilux", "Glowstool", "LL_ForestGlowstool" };

    [DebugAction("Living Landscapes", "Glow check: fungi row here", allowedGameStates = AllowedGameStates.IsCurrentlyOnMap)]
    private static void SpawnRow()
    {
        Map map = Find.CurrentMap;
        IntVec3 start = UI.MouseCell();
        var report = new StringBuilder("[LivingLandscapes] Glow check at " + start + " (night: set the hour in dev time tools)\n");
        // Two rows, the second in reverse order and 12 cells south, so a difference between the vanilla and the forest fungi can be
        // told from a difference between places.
        for (int n = 0; n < Defs.Length * 2; n++)
        {
            int i = n % Defs.Length;
            string name = n < Defs.Length ? Defs[i] : Defs[Defs.Length - 1 - i];
            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(name);
            IntVec3 cell = CellOf(start, n);
            if (def == null || !cell.InBounds(map))
            {
                report.AppendLine($"  {name}: not available");
                continue;
            }
            foreach (Thing old in cell.GetThingList(map).ToArray())
            {
                if (old.def.category == ThingCategory.Plant)
                    old.Destroy();
            }
            var plant = (Plant)ThingMaker.MakeThing(def);
            plant.Growth = 1f;
            GenSpawn.Spawn(plant, cell, map);
            CompGlower glower = plant.GetComp<CompGlower>();
            report.AppendLine($"  {def.defName} at {cell}: glower radius {glower?.Props.glowRadius}, colour {glower?.Props.glowColor}, glows {glower?.Glows}, " +
                              $"cave plant {def.plant.cavePlant}, override {glower?.Props.overrideIsCavePlant}, altitude layer {def.altitudeLayer}, draw size {def.plant.visualSizeRange}");
        }
        lastStart = start;
        Log.Message(report.ToString());
        Messages.Message("Glow check row placed. Let the game run a moment, then use 'Glow check: report numbers'.", MessageTypeDefOf.TaskCompletion, historical: false);
    }

    private static IntVec3 lastStart = IntVec3.Invalid;

    private static IntVec3 CellOf(IntVec3 start, int n) =>
        n < Defs.Length ? start + new IntVec3(n * 12, 0, 0) : start + new IntVec3((n - Defs.Length) * 12, 0, -12);

    private static string NameOf(int n) => n < Defs.Length ? Defs[n] : Defs[Defs.Length * 2 - 1 - n];

    [DebugAction("Living Landscapes", "Glow check: report numbers", allowedGameStates = AllowedGameStates.IsCurrentlyOnMap)]
    private static void Report()
    {
        Map map = Find.CurrentMap;
        IntVec3 start = lastStart;
        if (!start.IsValid)
            return;
        var report = new StringBuilder("[LivingLandscapes] Glow check numbers\n");
        for (int n = 0; n < Defs.Length * 2; n++)
        {
            IntVec3 cell = CellOf(start, n);
            if (!cell.InBounds(map))
                continue;
            foreach (int offset in new[] { 0, 3 })
            {
                IntVec3 c = cell + new IntVec3(offset, 0, 0);
                Color32 visual = map.glowGrid.VisualGlowAt(c);
                report.AppendLine($"  {NameOf(n)} (row {n / Defs.Length + 1}) +{offset} cells: visual glow ({visual.r},{visual.g},{visual.b}) sky cover {visual.a}, " +
                                  $"Lit {map.glowGrid.GroundGlowAt(c, ignoreCavePlants: false, ignoreSky: true):P0}, roofed {map.roofGrid.Roofed(c)}");
            }
        }
        Log.Message(report.ToString());
    }
}
