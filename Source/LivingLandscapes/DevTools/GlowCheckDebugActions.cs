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
        for (int i = 0; i < Defs.Length; i++)
        {
            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(Defs[i]);
            IntVec3 cell = start + new IntVec3(i * 12, 0, 0);
            if (def == null || !cell.InBounds(map))
            {
                report.AppendLine($"  {Defs[i]}: not available");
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
            report.AppendLine($"  {def.defName} at {cell}: glower radius {glower?.Props.glowRadius}, colour {glower?.Props.glowColor}, " +
                              $"altitude layer {def.altitudeLayer}, draw size {def.plant.visualSizeRange}");
        }
        lastStart = start;
        Log.Message(report.ToString());
        Messages.Message("Glow check row placed. Let the game run a moment, then use 'Glow check: report numbers'.", MessageTypeDefOf.TaskCompletion, historical: false);
    }

    private static IntVec3 lastStart = IntVec3.Invalid;

    [DebugAction("Living Landscapes", "Glow check: report numbers", allowedGameStates = AllowedGameStates.IsCurrentlyOnMap)]
    private static void Report()
    {
        Map map = Find.CurrentMap;
        IntVec3 start = lastStart;
        if (!start.IsValid)
            return;
        var report = new StringBuilder("[LivingLandscapes] Glow check numbers\n");
        for (int i = 0; i < Defs.Length; i++)
        {
            IntVec3 cell = start + new IntVec3(i * 12, 0, 0);
            if (!cell.InBounds(map))
                continue;
            foreach (int offset in new[] { 0, 3 })
            {
                IntVec3 c = cell + new IntVec3(offset, 0, 0);
                Color32 visual = map.glowGrid.VisualGlowAt(c);
                report.AppendLine($"  {Defs[i]} +{offset} cells: visual glow ({visual.r},{visual.g},{visual.b}) sky cover {visual.a}, " +
                                  $"Lit {map.glowGrid.GroundGlowAt(c, ignoreCavePlants: false, ignoreSky: true):P0}, roofed {map.roofGrid.Roofed(c)}");
            }
        }
        Log.Message(report.ToString());
    }
}
