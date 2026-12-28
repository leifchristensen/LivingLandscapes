using System.Collections.Generic;

namespace LivingLandscapes.DevTools;

/// <summary>
/// Log text for forced test tiles (<see cref="Patches.Patch_Root_Play_SetupForQuickTestPlay"/>), as pure logic so it can be
/// unit tested without the game. A tile with a forced coast ("-ll-coast") gets its coast mutator re-derived the way world
/// generation assigns it, so a mutator forced with "-ll-mutators" can be replaced. That has made battery cases test something
/// other than what they were meant to (stack playtest 1, finding F2). These notes only explain; they change nothing. The reasons
/// for river mutators are kept, but a run that forces one, or a coast on a tile with rivers, is now refused first (issue 419).
/// </summary>
public static class ForcedTileNotes
{
    /// <summary>The launch argument that starts on a delta the world made: a coast and a junction upstream of the mouth.</summary>
    public const string DeltaExample = "-ll-natural-mutators=RiverDelta";

    /// <summary>
    /// Why a mutator forced with "-ll-mutators" is not on the tile after the river and coast mutators were re-derived,
    /// with the launch arguments that would give it. <paramref name="coast"/>: the tile has a forced coast;
    /// <paramref name="links"/>: its river links, <paramref name="mouths"/> of them into the sea; <paramref name="present"/>:
    /// the tile's mutators now; <paramref name="mixedBiome"/>: the forced mutator is a mixed biome, which is removed when no
    /// neighbouring tile has another biome on its list (a forced coast can turn that neighbour into sea).
    /// </summary>
    public static string MissingMutatorWarning(string forced, bool coast, int links, int mouths, IEnumerable<string> present,
        bool mixedBiome = false)
    {
        string now = $"[{string.Join(", ", present)}]";
        string tile = $"{links} river link{(links == 1 ? "" : "s")}{(mouths > 0 ? $" ({mouths} into the sea)" : "")}, {(coast ? "a coast" : "no coast")}";
        string why = mixedBiome
            ? "a mixed biome needs a neighbouring tile of another biome on its list, and the forced neighbours (a forced coast " +
              "turns one into sea) leave none"
            : forced switch
        {
            "RiverDelta" when !coast || links <= 2 =>
                $"a delta needs a coast and a river junction upstream of the mouth (more than two river links): start on a real one with {DeltaExample}",
            "Headwater" when links != 1 => "a headwater needs exactly one river link: start on a real one with -ll-natural-mutators=Headwater",
            "RiverConfluence" when coast => "a confluence on a coast becomes a delta; drop -ll-coast for a confluence",
            "RiverConfluence" => "a confluence needs more than two river links: start on a real one with -ll-natural-mutators=RiverConfluence",
            "River" when links != 2 => "a through-flowing river needs exactly two river links: start on a real one with -ll-natural-mutators=River",
            "Coast" => "a coast needs -ll-coast (or -ll-coast=North|East|South|West)",
            _ => "it shares a category with the river or coast mutator derived from -ll-coast and the tile's rivers, which replaced it",
        };
        return $"[LivingLandscapes] -ll-mutators: {forced} is not on the forced tile, which has {tile} and mutators {now}: " +
               $"the river and coast mutators are re-derived from -ll-coast and the tile's rivers. {Capitalise(why)}.";
    }

    private static string Capitalise(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);
}
