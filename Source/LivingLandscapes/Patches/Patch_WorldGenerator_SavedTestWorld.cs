using HarmonyLib;
using LivingLandscapes.DevTools;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace LivingLandscapes.Patches;

/// <summary>
/// Development aid, not applied at all without "-ll-world-store": quicktest takes a stored world instead of making it again
/// (<see cref="SavedTestWorld"/>). Runs last of the prefixes, so the other launch arguments have set the world's settings.
/// </summary>
[HarmonyPatch(typeof(WorldGenerator), nameof(WorldGenerator.GenerateWorld))]
public static class Patch_WorldGenerator_SavedTestWorld
{
    /// <summary>
    /// Only a test run that asks for stored worlds has these patches: a player's new world must not depend on the game's
    /// private fields <see cref="SavedTestWorld"/> looks up.
    /// </summary>
    public static bool Prepare() => GenCommandLine.TryGetCommandLineArg(SavedTestWorld.Argument, out string folder) && !folder.NullOrEmpty();

    [HarmonyPriority(Priority.Last)]
    public static bool Prefix(ref World __result, float planetCoverage, string seedString, OverallRainfall overallRainfall,
        OverallTemperature overallTemperature, OverallPopulation population, LandmarkDensity landmarkDensity, float pollution)
    {
        if (!Patch_Root_Play_SetupForQuickTestPlay.Active)
            return true;
        __result = SavedTestWorld.TryLoad($"{seedString}|{planetCoverage}|{overallRainfall}|{overallTemperature}|{population}|{landmarkDensity}|{pollution}");
        return __result == null;
    }
}

/// <summary>The moment a new world's generation steps are done: a test run stores it here (<see cref="SavedTestWorld"/>).</summary>
[HarmonyPatch(typeof(World), nameof(World.FinalizeInit))]
public static class Patch_World_FinalizeInit
{
    public static bool Prepare() => Patch_WorldGenerator_SavedTestWorld.Prepare();

    [HarmonyPriority(Priority.First)]
    public static void Prefix(World __instance, bool fromLoad)
    {
        if (!fromLoad)
            SavedTestWorld.StoreIfAsked(__instance);
    }
}
