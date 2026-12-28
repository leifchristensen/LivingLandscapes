using System;
using System.Collections.Generic;
using System.Linq;

namespace LivingLandscapes.DevTools;

/// <summary>What the generated world gave one tile, as plain names, so a request can be matched without the game.</summary>
public sealed class TileFacts
{
    public int Id;

    /// <summary>One entry per river link: the river's defName, prefixed "~" when the link leads into the sea and "~lake:" into a lake.</summary>
    public IReadOnlyList<string> Rivers = Array.Empty<string>();

    public string Hilliness = "";
    public string Biome = "";

    /// <summary>The side the sea lies on (North, East, South, West), or empty for an inland tile.</summary>
    public string Coast = "";

    public IReadOnlyList<string> Mutators = Array.Empty<string>();
}

/// <summary>
/// The start tile a test asks for with the "-ll-natural-..." switches: a tile the generated world really has, never one
/// made up (issue 419: test maps showed rivers no world contains). Pure logic; the world is read by
/// <see cref="NaturalTileFinder"/>. Every condition given must hold; a condition not given is free.
/// </summary>
public sealed class NaturalTileRequest
{
    public const string None = "none";

    private readonly List<(string Name, string Value, Func<TileFacts, bool> Holds)> conditions = new List<(string, string, Func<TileFacts, bool>)>();

    public bool Empty => conditions.Count == 0;

    /// <summary>
    /// <paramref name="rivers"/>: river links the tile must have, in any order; it may have more ("LargeRiver,LargeRiver" wants
    /// two large links), or "none". To rule extra ones out, name the feature the world gave the tile: Headwater has one link,
    /// River two, RiverConfluence more; RiverDelta is a river mouth. All but River need the Odyssey expansion.
    /// <paramref name="coast"/>: a side, "any" or "none". <paramref name="mutators"/>: tile features joined by "+", all of
    /// which the tile must have. Null or empty leaves a condition free.
    /// </summary>
    public NaturalTileRequest(string rivers = null, string hilliness = null, string biome = null, string coast = null, string mutators = null)
    {
        if (!string.IsNullOrEmpty(rivers))
        {
            var wanted = rivers.Split(',').GroupBy(r => r, StringComparer.OrdinalIgnoreCase).Select(g => (River: g.Key, Links: g.Count())).ToList();
            Add("rivers", rivers, t => Is(rivers, None) ? t.Rivers.Count == 0 : wanted.All(w => t.Rivers.Count(r => Is(r, w.River)) >= w.Links));
        }
        if (!string.IsNullOrEmpty(hilliness))
            Add("hilliness", hilliness, t => Is(t.Hilliness, hilliness));
        if (!string.IsNullOrEmpty(biome))
            Add("biome", biome, t => Is(t.Biome, biome));
        if (!string.IsNullOrEmpty(coast))
            Add("coast", coast, t => Is(coast, "any") ? t.Coast.Length > 0 : Is(coast, None) ? t.Coast.Length == 0 : Is(t.Coast, coast));
        if (!string.IsNullOrEmpty(mutators))
        {
            string[] wanted = mutators.Split('+');
            Add("mutators", mutators, t => wanted.All(w => t.Mutators.Any(m => Is(m, w))));
        }
    }

    private void Add(string name, string value, Func<TileFacts, bool> holds) => conditions.Add((name, value, holds));

    public bool Matches(TileFacts tile) => conditions.All(c => c.Holds(tile));

    public override string ToString() => string.Join(", ", conditions.Select(c => $"{c.Name} {c.Value}"));

    /// <summary>
    /// Why a set of launch switches would make up a river tile, or null when it does not. <paramref name="forced"/>: the
    /// switches given that change the start tile; <paramref name="forcedRiverFeatures"/>: river features among "-ll-mutators".
    /// </summary>
    public static string MadeUp(bool riverLinks, bool asksForRealTile, IReadOnlyList<string> forced, IReadOnlyList<string> forcedRiverFeatures)
    {
        if (riverLinks)
            return "-ll-rivers was removed: it made up river tiles no world has. Ask for a real one, such as -ll-natural-rivers=LargeRiver,LargeRiver -ll-natural-hilliness=Flat.";
        if (forcedRiverFeatures.Count > 0)
            return $"-ll-mutators cannot force {string.Join(", ", forcedRiverFeatures)}: a river feature belongs to the rivers the world made. Ask for a tile that has it: -ll-natural-mutators={string.Join("+", forcedRiverFeatures)}.";
        if (asksForRealTile && forced.Count > 0)
            return $"{string.Join(", ", forced.Select(f => "-" + f))} would change the real tile the -ll-natural-... switches ask for. Ask for it with -ll-natural-hilliness, -ll-natural-biome, -ll-natural-coast or -ll-natural-mutators, or leave it out.";
        return null;
    }

    /// <summary>Why a request was refused, on one line: what was asked, and how many tiles remain when each condition in turn is dropped.</summary>
    public string Refusal(IReadOnlyList<TileFacts> tiles)
    {
        string text = $"this world has no settleable tile with {this} ({tiles.Count} settleable tiles).";
        foreach (var condition in conditions)
        {
            int alone = tiles.Count(condition.Holds);
            text += $" {alone} have {condition.Name} {condition.Value}";
            if (conditions.Count > 1)
                text += $", {tiles.Count(t => conditions.All(c => c.Name == condition.Name || c.Holds(t)))} have all the rest";
            text += ";";
        }
        return text.TrimEnd(';') + ".";
    }

    /// <summary>What the world does have: a line per set of river links, most common first, with its hilliness and coast counts.</summary>
    public static IEnumerable<string> RiverCensus(IReadOnlyList<TileFacts> tiles) =>
        tiles.GroupBy(t => RiverSet(t.Rivers)).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"{(g.Key.Length == 0 ? None : g.Key)}: {g.Count()} ({Counts(g.Select(t => t.Hilliness))}; coast {Counts(g.Select(t => t.Coast.Length == 0 ? None : t.Coast))})");

    private static string Counts(IEnumerable<string> names) =>
        string.Join(", ", names.GroupBy(n => n).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}"));

    /// <summary>River links as one text whatever their order.</summary>
    private static string RiverSet(IEnumerable<string> links) => string.Join(",", links.OrderBy(l => l, StringComparer.OrdinalIgnoreCase));

    private static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
