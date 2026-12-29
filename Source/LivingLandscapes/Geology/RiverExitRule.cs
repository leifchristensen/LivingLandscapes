using System.Collections.Generic;

namespace LivingLandscapes.Geology;

/// <summary>
/// Where a tile's world river should leave, read from raw world facts only. Invariant 11 checks the map against this and
/// not against <see cref="WorldContext"/>, so a change to the generator's mouth rule cannot also change the yardstick
/// (work order FR2-0a). Game-free.
/// </summary>
public static class RiverExitRule
{
    /// <summary>One river link of the tile, as the world holds it.</summary>
    public struct Link
    {
        /// <summary>World heading to the neighbour, degrees (0 north, 90 east).</summary>
        public float Heading;

        /// <summary>The neighbour's distance from the river's mouth, as the world counts it.</summary>
        public int RiverDist;

        /// <summary>The neighbour is sea or lake.</summary>
        public bool Water;

        /// <summary>The neighbour is sea, frozen or open (not a lake). Read by <see cref="ReachesSea"/> only.</summary>
        public bool Sea;
    }

    /// <summary>
    /// <paramref name="sea"/>: the river ends in the sea on this tile. Otherwise it leaves along the link with
    /// <paramref name="heading"/>. In order: a coastal tile with the RiverDelta feature ends its river in the sea (owner
    /// decision 6 of the phase 2 design: a delta is the end of its world river); a link to a water tile is the mouth; a
    /// coastal tile with a single link receives its river there, so it ends in the sea; else the downstream link, the one
    /// whose neighbour is nearest the river's mouth (the last listed where two are equally near). False where there is
    /// no link.
    /// </summary>
    public static bool TryExpected(IReadOnlyList<Link> links, bool deltaFeature, bool coastal, out bool sea, out float heading)
    {
        sea = false;
        heading = 0f;
        if (links == null || links.Count == 0)
            return false;
        if (deltaFeature && coastal)
        {
            sea = true;
            return true;
        }
        int down = Downstream(links);
        if (!links[down].Water && links.Count == 1 && coastal)
        {
            sea = true;
            return true;
        }
        heading = links[down].Heading;
        return true;
    }

    /// <summary>
    /// Whether the tile's world river reaches the sea here: it ends in the sea on this tile (<see cref="TryExpected"/>), or its way
    /// out is a link into a sea tile. <see cref="TryExpected"/> gives the second as that link's side of the map, which does not
    /// say that the sea lies there.
    /// </summary>
    public static bool ReachesSea(IReadOnlyList<Link> links, bool deltaFeature, bool coastal) =>
        TryExpected(links, deltaFeature, coastal, out bool sea, out _) && (sea || links[Downstream(links)].Sea);

    /// <summary>The link the river leaves by: one to water before one to land, then the one nearest the river's mouth.</summary>
    private static int Downstream(IReadOnlyList<Link> links)
    {
        int down = -1;
        for (int i = 0; i < links.Count; i++)
        {
            if (down < 0 || (links[i].Water && !links[down].Water)
                || (links[i].Water == links[down].Water && links[i].RiverDist <= links[down].RiverDist))
                down = i;
        }
        return down;
    }
}
