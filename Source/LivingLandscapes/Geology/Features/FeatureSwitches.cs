using System.Collections.Generic;
using System.Linq;
using Verse;

namespace LivingLandscapes.Geology;

/// <summary>
/// Dev switches of test runs that change what the feature regions are planned from. Without them nothing here changes
/// the map.
/// </summary>
public static class FeatureSwitches
{
    /// <summary>
    /// "-ll-features=off": the region plan is built as always (every random number drawn) but no region changes the ground.
    /// The world river's flat base level stays; it is not a region's contribution.
    /// </summary>
    public static bool On => !(GenCommandLine.TryGetCommandLineArg("ll-features", out string mode) && mode == "off");

    /// <summary>
    /// On by default (owner 2026-12-18): each world river's valley is one bending band grown from the world map, its width varying
    /// along the river with the land it crosses (design PHASE2-DESIGN.md 4.2 and 5.1). "-ll-corridor=off" (test switch) gives the
    /// straight rays of one width instead, until that code is removed.
    /// </summary>
    public static bool Corridor => !(GenCommandLine.TryGetCommandLineArg("ll-corridor", out string mode) && mode == "off");

    /// <summary>
    /// The map's rock types: the tile's, or with "-ll-rock=Granite" (or "A+B") those instead, so a plains feature that
    /// needs a certain rock (buttes, inselbergs) can be tested on any tile. Vanilla's own rock choices are not changed.
    /// </summary>
    public static List<ThingDef> RocksOf(Map map)
    {
        if (GenCommandLine.TryGetCommandLineArg("ll-rock", out string names))
        {
            var forced = new List<ThingDef>();
            foreach (string name in names.Split('+'))
            {
                ThingDef rock = DefDatabase<ThingDef>.GetNamedSilentFail(name);
                if (rock?.building?.isNaturalRock == true)
                    forced.Add(rock);
                else
                    Log.ErrorOnce($"[LivingLandscapes] -ll-rock: no natural rock named {name}.", name.GetHashCode() ^ 0x4c4c);
            }
            if (forced.Count > 0)
                return forced;
        }
        return Find.World.NaturalRockTypesIn(map.Tile).ToList();
    }
}
