using System.Collections.Generic;
using System.Linq;
using RimWorld.Planet;
using Verse;

namespace LivingLandscapes.Geology;

/// <summary>
/// The raw world facts <see cref="RiverExitRule"/> reads for a map's tile: whether it is coastal, has the RiverDelta feature,
/// and its river links. Shared by invariant 11 and the delta region, so a delta is laid only where the world's facts
/// bring the river to the sea (<see cref="RiverExitRule.ReachesSea"/>), and there by a draw where the tile has no RiverDelta feature (owner decision 6 of the phase 2 design: a delta is the end of its world river).
/// </summary>
public static class RiverExitFacts
{
    /// <summary>False where the tile has no river link; otherwise the rule's answer and the facts it read.</summary>
    public static bool TryExpected(Map map, out bool sea, out float heading, out bool coastal, out bool delta,
        out List<RiverExitRule.Link> links)
    {
        sea = false;
        heading = 0f;
        coastal = false;
        delta = false;
        links = new List<RiverExitRule.Link>();
        if (!(map.TileInfo is SurfaceTile surface) || surface.Rivers.NullOrEmpty())
            return false;
        var neighbours = new List<PlanetTile>();
        Find.WorldGrid.GetTileNeighbors(map.Tile, neighbours);
        coastal = neighbours.Exists(n => Find.WorldGrid[n].WaterCovered);
        delta = surface.Mutators.Any(m => m.defName == "RiverDelta");
        foreach (SurfaceTile.RiverLink link in surface.Rivers)
        {
            var other = (SurfaceTile)Find.WorldGrid[link.neighbor];
            links.Add(new RiverExitRule.Link
            {
                Heading = Find.WorldGrid.GetHeadingFromTo(map.Tile, link.neighbor),
                RiverDist = other.riverDist,
                Water = other.WaterCovered,
                Sea = RiverMouthOdds.IsSea(other),
            });
        }
        return RiverExitRule.TryExpected(links, delta, coastal, out sea, out heading);
    }
}
