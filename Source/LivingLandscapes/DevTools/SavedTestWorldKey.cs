using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace LivingLandscapes.DevTools;

/// <summary>
/// Everything a test world depends on, as text; its hash names the stored world (<see cref="SavedTestWorld"/>). A change in
/// any of it gives another name, so the world is made again: the world's settings, the game version, the mods with their order,
/// files and settings, this mod's data files, and this mod's code that can run while a world is made
/// (<see cref="CodeFingerprint"/>) with the launch arguments that code reads.
/// </summary>
internal static class SavedTestWorldKey
{
    public static string Text(string worldSettings)
    {
        var key = new StringBuilder();
        key.AppendLine($"world {worldSettings}");
        key.AppendLine($"game {VersionControl.CurrentVersionStringWithRev} language {LanguageDatabase.activeLanguage?.folderName}");
        foreach (ModContentPack mod in LoadedModManager.RunningMods)
            key.AppendLine($"mod {mod.PackageId} {FilesOf(mod)}");
        foreach (string file in Directory.GetFiles(GenFilePaths.ConfigFolderPath, "Mod_*.xml").OrderBy(f => f, StringComparer.Ordinal))
            key.AppendLine($"mod settings {Path.GetFileName(file)} {CodeFingerprint.HashOf(File.ReadAllText(file))}");
        // The numbers the tiles are stored with (short hashes) must mean the same definitions.
        key.AppendLine($"definitions {Names<BiomeDef>()} {Names<TileMutatorDef>()} {Names<RiverDef>()} {Names<RoadDef>()}");

        List<(MethodBase Patched, string Kind, Patch Patch)> patches = WorldPatches().ToList();
        // Where and in which order a patch runs decides as much as its code (rivers: before or after Realistic Planets 2's own patch).
        foreach (string line in patches.Select(p => $"patch {p.Patched.DeclaringType}::{p.Patched} {p.Kind} {p.Patch.PatchMethod.DeclaringType}::{p.Patch.PatchMethod} " +
                     $"priority {p.Patch.priority} before [{string.Join(",", p.Patch.before)}] after [{string.Join(",", p.Patch.after)}]").OrderBy(l => l, StringComparer.Ordinal))
            key.AppendLine(line);
        var code = new CodeFingerprint(typeof(SavedTestWorldKey).Assembly,
            AccessTools.GetDeclaredMethods(typeof(SavedTestWorld)).Concat(patches.Select(p => (MethodBase)p.Patch.PatchMethod)), typeof(Mod).IsAssignableFrom);
        key.AppendLine($"code {code.Hash} ({code.Methods.Count} methods, {code.Types.Count} types)");
        key.AppendLine("code types " + string.Join(" ", code.Types.Where(t => !t.Name.StartsWith("<")).Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal)));
        foreach (string name in code.Strings.Where(s => s.StartsWith("ll-") && s != SavedTestWorld.Argument).OrderBy(s => s, StringComparer.Ordinal))
            AppendArgument(key, name);
        // The generation tuning changes definitions of this mod; it matters once world code reads one.
        if (code.Types.Any(t => typeof(Def).IsAssignableFrom(t) || typeof(DefModExtension).IsAssignableFrom(t)))
            AppendArgument(key, "ll-tune");
        return key.ToString();
    }

    private static void AppendArgument(StringBuilder key, string name)
    {
        if (GenCommandLine.TryGetCommandLineArg(name, out string value))
            key.AppendLine($"argument {name}={value}");
        else if (GenCommandLine.CommandLineArgPassed(name))
            key.AppendLine($"argument {name}");
    }

    private static string Names<T>() where T : Def =>
        CodeFingerprint.HashOf(string.Join(",", DefDatabase<T>.AllDefsListForReading.Select(d => d.defName + d.shortHash)));

    /// <summary>
    /// The state of a mod's code and data files. This mod: the contents of its data files (its code is compared apart, so
    /// that a new build keeps the worlds it cannot have changed). Another mod: names, sizes and dates. The game's own: its version says it.
    /// </summary>
    private static string FilesOf(ModContentPack mod)
    {
        if (mod.IsOfficialMod)
            return "official";
        bool ours = mod == LoadedModManager.GetMod<LivingLandscapesMod>().Content;
        IEnumerable<string> folders = ours ? mod.foldersToLoadDescendingOrder.SelectMany(f => new[] { Path.Combine(f, "Defs"), Path.Combine(f, "Patches") }) : new[] { mod.RootDir };
        IEnumerable<FileInfo> files = folders.Where(Directory.Exists).SelectMany(f => new DirectoryInfo(f).EnumerateFiles("*", SearchOption.AllDirectories))
            .Where(f => f.Extension.ToLowerInvariant() is ".xml" or ".dll").OrderBy(f => f.FullName, StringComparer.Ordinal);
        return CodeFingerprint.HashOf(string.Join("\n", files.Select(f => ours
            ? f.Name + "\n" + File.ReadAllText(f.FullName)
            : $"{Path.GetRelativePath(mod.RootDir, f.FullName)} {f.Length} {f.LastWriteTimeUtc.Ticks}")));
    }

    /// <summary>
    /// This mod's patches that can run while a world is made: every patch except those that need a map or belong to the steps
    /// before and after. A new patch counts unless it is excluded here: at worst worlds are made again too often. One gap: a
    /// patch on a thing or pawn is taken to need a map, but the game also makes pawns (faction leaders) for a new world. No
    /// patch of this mod touches that today; one that does must be named here.
    /// </summary>
    private static IEnumerable<(MethodBase Patched, string Kind, Patch Patch)> WorldPatches()
    {
        foreach (MethodBase patched in Harmony.GetAllPatchedMethods().Where(m => !NeedsMap(m) && !OutsideWorldGeneration.Contains(m.DeclaringType)))
        {
            HarmonyLib.Patches patches = Harmony.GetPatchInfo(patched);
            foreach ((string kind, IEnumerable<Patch> list) in new (string, IEnumerable<Patch>)[]
                         { ("prefix", patches.Prefixes), ("postfix", patches.Postfixes), ("transpiler", patches.Transpilers), ("finalizer", patches.Finalizers) })
            {
                foreach (Patch patch in list.Where(p => p.PatchMethod.Module.Assembly == typeof(SavedTestWorldKey).Assembly))
                    yield return (patched, kind, patch);
            }
        }
    }

    // Quicktest's set-up around the world (its seed and settings are in the key, the start tile is chosen after), and the interface.
    private static readonly HashSet<Type> OutsideWorldGeneration = new HashSet<Type>
        { typeof(Root_Play), typeof(GenText), typeof(GlobalControls), typeof(PlaySettings), typeof(WITab_Terrain), typeof(Verse.AI.Pawn_PathFollower) };

    /// <summary>A method that is given a map, or belongs to something on a map, cannot run before there is one.</summary>
    private static bool NeedsMap(MethodBase method)
    {
        Type type = method.DeclaringType;
        return method.GetParameters().Any(p => p.ParameterType == typeof(Map))
               || typeof(Thing).IsAssignableFrom(type) || typeof(GenStep).IsAssignableFrom(type) || type == typeof(RoomTempTracker)
               || AccessTools.GetDeclaredFields(type).Any(f => !f.IsStatic && f.FieldType == typeof(Map));
    }
}
