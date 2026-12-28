using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace LivingLandscapes.DevTools;

/// <summary>
/// Starts a quicktest on a tile the generated world really has (issue 419): "-ll-natural-rivers=Creek,River,~LargeRiver"
/// (river links the tile must have, more are allowed; "~" into the sea), "-ll-natural-hilliness=Flat", "-ll-natural-biome=Tundra",
/// "-ll-natural-coast=North" (or any, none) and "-ll-natural-mutators=A+B" (all of them). The world is made by the game
/// with every enabled mod, so whatever it holds is a tile a player can get. A request no tile meets ends the run.
/// </summary>
public static class NaturalTileFinder
{
    /// <summary>Written beside the exports when a run is refused: why. The test scripts report it.</summary>
    public const string RefusalFile = "refused.txt";

    public static NaturalTileRequest Request() =>
        new NaturalTileRequest(Arg("ll-natural-rivers"), Arg("ll-natural-hilliness"), Arg("ll-natural-biome"), Arg("ll-natural-coast"), Arg("ll-natural-mutators"));

    private static string Arg(string name) => GenCommandLine.TryGetCommandLineArg(name, out string value) ? value : null;

    private const string AskPrefix = "ll-natural-";
    private static readonly string[] Asking = { "rivers", "hilliness", "biome", "coast", "mutators" };

    // Switches that change the start tile itself: on top of a real tile they would make a combination no world has.
    private static readonly string[] Forcing = { "ll-mutators", "ll-hilliness", "ll-biome", "ll-coast", "ll-elevation", "ll-rainfall", "ll-temperature", "ll-neighbour-biome", "ll-roads", "ll-tile" };

    /// <summary>
    /// Refuses switches that make up a river tile: "-ll-rivers" (removed: it wrote river links no world has, owner decision
    /// 2026-12-28), a river feature forced with "-ll-mutators", and forced tile conditions beside any "-ll-natural-..." switch.
    /// </summary>
    public static void RefuseMadeUpRivers()
    {
        // The game's own tile features that shape a river (River, Headwater, RiverDelta, ...) share the category "River".
        var riverFeatures = (Arg("ll-mutators") ?? "").Split('+').Where(name => DefDatabase<TileMutatorDef>.GetNamedSilentFail(name)?.categories.Contains("River") == true);
        string reason = NaturalTileRequest.MadeUp(Passed("ll-rivers"), Asking.Any(a => Passed(AskPrefix + a)), Forcing.Where(Passed).ToList(), riverFeatures.ToList());
        if (reason != null)
            Refuse(reason);
    }

    /// <summary>Refuses a forced coast on a tile the world gave rivers: none of them flows to that sea, so no world has the tile.</summary>
    public static void RefuseCoastBesideRivers(Tile tile)
    {
        var links = (tile as SurfaceTile)?.Rivers;
        if (links != null && links.Count > 0)
            Refuse($"-ll-coast would put a sea beside a tile with rivers ({string.Join(", ", links.Select(LinkName))}) that do not flow to it. Ask for a real river mouth, such as -ll-natural-rivers=River,~River, or use a seed whose start tile has no river.");
    }

    /// <summary>The bare flag and "flag=value" are matched by different game calls.</summary>
    private static bool Passed(string name) => GenCommandLine.CommandLineArgPassed(name) || GenCommandLine.TryGetCommandLineArg(name, out _);

    /// <summary>Sets the start tile, or refuses the run (throws, which stops the map from being generated).</summary>
    public static void ChooseStartTile(NaturalTileRequest request)
    {
        int count = Find.WorldGrid.Surface.TilesCount, offset = Rand.RangeSeeded(0, count, Find.World.info.Seed);
        // Numbered from the world's own offset, so the first match is the same tile for a world seed.
        List<TileFacts> tiles = Enumerable.Range(0, count).Select(k => new PlanetTile((offset + k) % count, Find.WorldGrid.Surface.LayerID))
            .Where(t => TileFinder.IsValidTileForNewSettlement(t)).Select(Facts).ToList();
        TileFacts found = tiles.FirstOrDefault(request.Matches);
        if (found == null)
        {
            WriteTiles(tiles);
            Refuse(request.Refusal(tiles));
        }
        var start = new PlanetTile(found.Id, Find.WorldGrid.Surface.LayerID);
        Find.GameInitData.startingTile = start;
        Tile tile = Find.WorldGrid[start];
        Log.Message($"[LivingLandscapes] Quicktest natural tile {found.Id} for {request} ({tiles.Count(request.Matches)} such tiles): {found.Biome}, {found.Hilliness}, " +
                    $"{tile.elevation:F0} m, rain {tile.rainfall:F0} mm, {tile.temperature:F0} C, rivers [{string.Join(", ", found.Rivers)}], " +
                    $"coast {(found.Coast.Length == 0 ? "none" : found.Coast)}, mutators [{string.Join(", ", found.Mutators)}].");
    }

    private static TileFacts Facts(PlanetTile id)
    {
        Tile tile = Find.WorldGrid[id];
        Rot4 coast = Find.World.CoastDirectionAt(id);
        return new TileFacts
        {
            Id = id.tileId,
            Rivers = (tile as SurfaceTile)?.Rivers?.Select(LinkName).ToList() ?? new List<string>(),
            Hilliness = tile.hilliness.ToString(),
            Biome = tile.PrimaryBiome.defName,
            Coast = coast.IsValid ? coast.ToStringWord() : "",
            Mutators = tile.Mutators.Select(m => m.defName).ToList(),
        };
    }

    private static string LinkName(SurfaceTile.RiverLink link)
    {
        Tile to = Find.WorldGrid[link.neighbor];
        string into = to.PrimaryBiome == BiomeDefOf.Ocean || to.PrimaryBiome == BiomeDefOf.SeaIce ? "~" : to.WaterCovered ? "~lake:" : "";
        return into + link.river.defName;
    }

    /// <summary>What the world does have, to write a case from: a count per set of river links, and every river tile.</summary>
    private static void WriteTiles(List<TileFacts> tiles)
    {
        Directory.CreateDirectory(LayerImageExporter.Folder);
        File.WriteAllLines(Path.Combine(LayerImageExporter.Folder, "natural-tiles.txt"),
            new[] { $"World seed {Find.World.info.seedString}, coverage {Find.World.PlanetCoverage}: river links of its {tiles.Count} settleable tiles." }
                .Concat(NaturalTileRequest.RiverCensus(tiles)));
        File.WriteAllLines(Path.Combine(LayerImageExporter.Folder, "natural-river-tiles.tsv"),
            new[] { "tile\trivers\thilliness\tbiome\tcoast\tmutators" }.Concat(tiles.Where(t => t.Rivers.Count > 0)
                .Select(t => string.Join("\t", t.Id, string.Join(",", t.Rivers), t.Hilliness, t.Biome, t.Coast, string.Join("+", t.Mutators)))));
    }

    /// <summary>Ends the run before a map is made: writes the reason, then closes a test run or shows it to a player.</summary>
    private static void Refuse(string reason)
    {
        Log.Warning($"[LivingLandscapes] Test tile refused: {reason}");
        Directory.CreateDirectory(LayerImageExporter.Folder);
        File.WriteAllText(Path.Combine(LayerImageExporter.Folder, RefusalFile), reason);
        // World and map are made on a worker thread; the exception stops the map, and once that event has ended (and its log
        // lines have arrived) the game closes.
        if (GenCommandLine.CommandLineArgPassed("ll-quit"))
            LongEventHandler.ExecuteWhenFinished(() =>
            {
                LayerImageExporter.WriteLog();
                Root.Shutdown();
            });
        else
            DelayedErrorWindowRequest.Add(reason, "Living Landscapes: test tile refused");
        throw new InvalidOperationException($"Test tile refused: {reason}");
    }
}
