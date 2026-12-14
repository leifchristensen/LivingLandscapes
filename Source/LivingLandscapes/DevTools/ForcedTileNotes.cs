using System.Collections.Generic;

namespace LivingLandscapes.DevTools;

/// <summary>
/// Log text for forced test tiles (<see cref="Patches.Patch_Root_Play_SetupForQuickTestPlay"/>), as pure logic so it can be
/// unit tested without the game. A forced tile's river and coast mutators are re-derived from "-ll-coast" and "-ll-rivers"
/// the way world generation assigns them, so a mutator forced with "-ll-mutators" can be replaced; and a single river link
/// makes a river that starts on the map. Both have made battery cases test something other than what they were meant to
/// (stack playtest 1, finding F2). These notes only explain; they change nothing.
/// </summary>
public static class ForcedTileNotes
{
    /// <summary>The launch arguments that make a true delta: a coast and a junction upstream of the mouth.</summary>
    public const string DeltaExample = "-ll-coast=West -ll-rivers=River,River,~HugeRiver";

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
                $"a delta needs a coast and a river junction upstream of the mouth (more than two river links): use {DeltaExample}",
            "Headwater" when links != 1 => "a headwater needs exactly one river link: use -ll-rivers=River",
            "RiverConfluence" when coast => "a confluence on a coast becomes a delta; drop -ll-coast for a confluence",
            "RiverConfluence" => "a confluence needs more than two river links: use -ll-rivers=Creek,River,River",
            "River" when links != 2 => "a through-flowing river needs exactly two river links: use -ll-rivers=River,River",
            "Coast" => "a coast needs -ll-coast (or -ll-coast=North|East|South|West)",
            _ => "it shares a category with the river or coast mutator derived from -ll-coast and -ll-rivers, which replaced it",
        };
        return $"[LivingLandscapes] -ll-mutators: {forced} is not on the forced tile, which has {tile} and mutators {now}: " +
               $"the river and coast mutators are re-derived from -ll-coast and -ll-rivers. {Capitalise(why)}.";
    }

    /// <summary>
    /// A note when the forced tile has a single river link: the river starts on this map (a headwater), it does not flow
    /// through. Null for any other number of links.
    /// </summary>
    public static string HeadwaterNote(int links, int mouths)
    {
        if (links != 1)
            return null;
        string course = mouths > 0 ? "starts on this map and runs to the sea" : "starts on this map";
        return $"[LivingLandscapes] -ll-rivers: one river link, so the river {course} (a headwater), it does not flow through. " +
               "For a river flowing through give two links (-ll-rivers=LargeRiver,LargeRiver); for a delta a junction upstream " +
               $"of the mouth ({DeltaExample}).";
    }

    private static string Capitalise(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);
}
