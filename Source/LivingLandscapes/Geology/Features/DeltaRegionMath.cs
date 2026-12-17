using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// Where a delta region lies (issue #274), game-free. Positions and lengths are fractions of the map width from the map centre,
/// as every region is laid. The apex is where the river's backwater ends and it can divide (<see cref="Principles.Backwater"/>);
/// the real length is shortened to the map as the map stands for one world tile: a world tile's spacing is the map's width.
/// </summary>
public static class DeltaRegionMath
{
    /// <summary>The avulsion node lies 0.5 to 1.5 backwater lengths from the shore (Jerolmack and Swenson 2007; Ganti et al. 2016).</summary>
    public const float NodeFractionMin = 0.5f;
    public const float NodeFractionMax = 1.5f;

    /// <summary>
    /// The delta's width at the coast in widths of the valley strip that feeds it (owner decision 2026-12-06, a map-scale choice in the
    /// rules register until a law sets the delta's spread).
    /// </summary>
    public const float CoastWidthPerValleyWidth = 5f;

    /// <summary>The outermost mouths stay at least this many cells inside the map's edges (owner decision 2026-12-06).</summary>
    public const float EdgeMarginCells = 15f;

    /// <summary>Least slope the backwater length divides by: only a guard against a flat or missing slope, far below any river's.</summary>
    private const double SlopeGuard = 1e-7;

    /// <summary>Backwater length in real metres, L_b = depth / slope (<see cref="Principles.Backwater.Length"/>).</summary>
    /// <param name="depth">The river's depth where it leaves (m).</param>
    /// <param name="worldGradient">The world river's fall per metre (<see cref="WorldContext.RegionalGradient"/>).</param>
    public static float BackwaterLengthMetres(float depth, float worldGradient) =>
        depth <= 0f || float.IsNaN(depth) ? 0f : (float)Principles.Backwater.Length(depth, worldGradient, SlopeGuard);

    /// <summary>
    /// The apex's distance up the river from the shore, as a share of the map width: the avulsion node's distance
    /// (<see cref="Principles.Backwater.AvulsionNodeDistance"/>) in real metres over the world tile's spacing.
    /// </summary>
    public static float ApexDistance(float backwaterMetres, float nodeFraction, float tileSpacingMetres) =>
        tileSpacingMetres <= 0f ? 0f : (float)Principles.Backwater.AvulsionNodeDistance(backwaterMetres, nodeFraction) / tileSpacingMetres;

    /// <summary>
    /// The first point from <paramref name="start"/> along <paramref name="direction"/> that is sea, stepping one map cell at a time,
    /// at most one and a half map widths (the erosion model's region round the map). False if there is none.
    /// </summary>
    public static bool TryShore(Vector2 start, Vector2 direction, int sizeX, System.Func<Vector2, bool> isSea, out Vector2 shore)
    {
        float step = 1f / Mathf.Max(1, sizeX);
        for (float t = 0f; t <= 1.5f; t += step)
        {
            Vector2 at = start + direction * t;
            if (isSea(at))
            {
                shore = at;
                return true;
            }
        }
        shore = default;
        return false;
    }

    /// <summary>
    /// The point <paramref name="distance"/> back up the river from the shore: along the river's way from where the rivers meet
    /// (<paramref name="centre"/>) to <paramref name="shore"/>, then on up the main river (<paramref name="upstream"/>, a unit
    /// vector toward the side it comes from), as far as needed, past the map's edge if the river is long.
    /// </summary>
    public static Vector2 BackAlong(Vector2 centre, Vector2 upstream, Vector2 shore, float distance)
    {
        float lower = (shore - centre).magnitude;
        if (distance <= lower)
            return lower > 0f ? shore + (centre - shore) / lower * distance : shore;
        return centre + upstream * (distance - lower);
    }

    /// <summary>
    /// Half the delta's width at the coast: <see cref="CoastWidthPerValleyWidth"/> times the valley's, held so the delta stays
    /// <see cref="EdgeMarginCells"/> inside both map edges. <paramref name="capped"/> says the map, not the valley, decided.
    /// </summary>
    public static float CoastHalfWidth(float valleyHalfWidth, int sizeX, out bool capped)
    {
        float wanted = CoastWidthPerValleyWidth * valleyHalfWidth;
        float most = 0.5f - EdgeMarginCells / Mathf.Max(1, sizeX);
        capped = wanted > most;
        return capped ? most : wanted;
    }
}
