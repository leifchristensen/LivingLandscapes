using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using LivingLandscapes.Flora;
using RimWorld;
using Verse;

namespace LivingLandscapes.Patches;

/// <summary>
/// Vitality (Docs/FLORA-REVIEW.md, 3.4): a plant on ground that suits its species grows faster than one on marginal
/// ground, by the same fitness that placed it. Vanilla's own factors (fertility, temperature, light) still apply.
/// Plants a colonist sowed keep vanilla's rate (owner: crops stay out of the ecology), even species with habitat data.
/// Applies to vanilla's getter and to every getter a plant class declares itself (Vanilla Plants Expanded's weather
/// classes return their own product without calling vanilla's, #162). A class whose getter calls its base getter runs
/// two patched getters, so only the outermost one applies vitality (<see cref="ModPlantRules.GrowthCallDepth"/>).
/// </summary>
[HarmonyPatch]
public static class Patch_Plant_GrowthRate
{
    public static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (System.Type type in AccessTools.AllTypes().Where(t => typeof(Plant).IsAssignableFrom(t)))
        {
            PropertyInfo property = AccessTools.DeclaredProperty(type, nameof(Plant.GrowthRate));
            if (property?.GetMethod != null && !property.GetMethod.IsAbstract)
                yield return property.GetMethod;
        }
    }

    public static void Prefix() => ModPlantRules.GrowthCallDepth.Enter();

    public static void Postfix(Plant __instance, ref float __result)
    {
        if (!ModPlantRules.GrowthCallDepth.IsOutermost || __result <= 0f || !__instance.Spawned || __instance.sown)
            return;
        var ecology = __instance.Map.GetComponent<MapComponent_Ecology>();
        if (ecology != null && ecology.Ready)
            __result *= ecology.Vitality(__instance);
    }

    // Runs even when a getter throws, so the depth never leaks and silently turns vitality off.
    public static void Finalizer() => ModPlantRules.GrowthCallDepth.Exit();
}
