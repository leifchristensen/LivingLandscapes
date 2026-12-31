using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// Where a delta region lies (issue #274), game-free. Positions and lengths are fractions of the map width from the map centre,
/// as every region is laid. The apex lies a number of river widths up the river from the shore (<see cref="TipDistance"/>, a tracked
/// rule, issue 402), no farther than where the river enters the map. The backwater law's apex
/// (<see cref="Principles.Backwater"/>) is worked out beside it for the log only, with the map standing for one world tile.
/// </summary>
public static class DeltaRegionMath
{
    /// <summary>The avulsion node lies 0.5 to 1.5 backwater lengths from the shore (Jerolmack and Swenson 2007; Ganti et al. 2016).</summary>
    public const float NodeFractionMin = 0.5f;
    public const float NodeFractionMax = 1.5f;

    /// <summary>
    /// The lobe reach when a type gives none: no lobe of the fan is longer than this many times the apex's distance to the
    /// shore (owner decision 2026-12-17, design note 0c.4; a tracked rule, issue 402). The delta type's own value is
    /// <see cref="FeatureShape.lobeReach"/>.
    /// </summary>
    public const float LobeReachFactor = 1.5f;

    /// <summary>The outermost mouths stay at least this many cells inside the map's edges (owner decision 2026-12-06).</summary>
    public const float EdgeMarginCells = 15f;

    /// <summary>How far a walk looks for the shore from where the rivers meet, in map widths: the erosion model's region round the map.</summary>
    private const float ShoreSearchWidths = 1.5f;

    /// <summary>How far a walk up the river goes before giving up, in map widths: a course across the map and its surroundings is shorter.</summary>
    private const float CourseWalkWidths = 3f;

    /// <summary>Least slope the backwater length divides by: only a guard against a flat or missing slope, far below any river's.</summary>
    private const double SlopeGuard = 1e-7;

    /// <summary>Backwater length in real metres, L_b = depth / slope (<see cref="Principles.Backwater.Length"/>).</summary>
    /// <param name="depth">The river's depth where it leaves (m).</param>
    /// <param name="worldGradient">The world river's fall per metre (<see cref="WorldContext.RegionalGradient"/>).</param>
    public static float BackwaterLengthMetres(float depth, float worldGradient) =>
        depth <= 0f || float.IsNaN(depth) ? 0f : (float)Principles.Backwater.Length(depth, worldGradient, SlopeGuard);

    /// <summary>
    /// The sand (m^3 of grains per second) a river of real width <paramref name="width"/> (m) carrying <paramref name="water"/> m^3 / s brings on
    /// <paramref name="slope"/>: by the one sand formula (issue 458), at the depth that water takes there.
    /// </summary>
    public static double SolidsPerSecond(double water, float width, float slope, SedimentSettings p)
    {
        const float n = (float)Principles.FlowResistance.DefaultManningN;
        float perWidth = width <= 0f ? 0f : (float)water / width, depth = Principles.FlowResistance.DepthForFlowFloat(perWidth, slope, n);
        return depth <= 0f ? 0.0 : water * Principles.MovingBed.SandShareOfWater(perWidth / depth, depth,
            (float)Principles.FlowResistance.DragCoefficient(depth, n), p.grains[p.grains.Count / 2].diameter / 1000f);
    }

    /// <summary>
    /// The apex's distance up the river from the shore, as a share of the map width: the avulsion node's distance
    /// (<see cref="Principles.Backwater.AvulsionNodeDistance"/>) in real metres over the world tile's spacing.
    /// </summary>
    public static float ApexDistance(float backwaterMetres, float nodeFraction, float tileSpacingMetres) =>
        tileSpacingMetres <= 0f ? 0f : (float)Principles.Backwater.AvulsionNodeDistance(backwaterMetres, nodeFraction) / tileSpacingMetres;

    /// <summary>
    /// A delta apex's distance up the river from the shore, as a share of the map width: <paramref name="riverWidths"/> widths
    /// of the river as drawn (<paramref name="riverWidthCells"/>), and no farther than <paramref name="limit"/> (where the
    /// river enters the map). A length that follows river width: never more than <paramref name="ceilingCells"/> cells (the
    /// landscape scale's ceiling on such lengths, issue 391; none by default).
    /// </summary>
    public static float TipDistance(float riverWidths, float riverWidthCells, int sizeX, float limit, float ceilingCells = float.PositiveInfinity) =>
        Mathf.Min(Mathf.Min(Mathf.Max(0f, riverWidths * riverWidthCells), ceilingCells) / Mathf.Max(1, sizeX), limit);

    /// <summary>
    /// The first point from <paramref name="start"/> along <paramref name="direction"/> that is sea, stepping one map cell at a time,
    /// at most one and a half map widths (the erosion model's region round the map). False if there is none.
    /// </summary>
    public static bool TryShore(Vector2 start, Vector2 direction, int sizeX, System.Func<Vector2, bool> isSea, out Vector2 shore)
    {
        float step = 1f / Mathf.Max(1, sizeX);
        for (float t = 0f; t <= ShoreSearchWidths; t += step)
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
    /// How far up the river from the shore the map goes: walking up the river a cell at a time along
    /// <paramref name="backAlong"/> (the point a distance up the river from the shore, such as the world river's course,
    /// <see cref="UpTheCourse"/>), the last point on the map before the way leaves it. The walk starts where the way first lies
    /// on the map (the shore can lie beyond its edge); <paramref name="reachesMap"/> false if the way never crosses the map.
    /// Shares of the map width.
    /// </summary>
    public static float MapEntryDistance(System.Func<float, Vector2> backAlong, int sizeX, System.Func<Vector2, bool> onMap,
        out bool reachesMap)
    {
        float step = 1f / Mathf.Max(1, sizeX);
        float last = 0f;
        reachesMap = false;
        for (float s = 0f; s <= CourseWalkWidths; s += step)
        {
            if (!onMap(backAlong(s)))
            {
                if (reachesMap)
                    break;
                continue;
            }
            reachesMap = true;
            last = s;
        }
        return last;
    }

    /// <summary>
    /// The way up the world river from the shore along its course (the world river band's pieces, map-width fractions,
    /// entries first and each run downstream, the exit last): from the shore to the exit course's nearest point, up the exit
    /// course to the meeting, then up the first entry course (the main river, as the straight way takes it) to where it comes
    /// in, and on in that piece's last direction past it. Null if there is no course, or it has no length from the shore.
    /// </summary>
    public static List<Vector2> UpTheCourse(Vector2 shore, IReadOnlyList<List<Vector2>> course)
    {
        if (course == null || course.Count == 0 || course[course.Count - 1].Count == 0)
            return null;
        List<Vector2> exitPiece = course[course.Count - 1];
        int nearest = 0;
        for (int i = 1; i < exitPiece.Count; i++)
        {
            if ((exitPiece[i] - shore).sqrMagnitude < (exitPiece[nearest] - shore).sqrMagnitude)
                nearest = i;
        }
        var way = new List<Vector2> { shore };
        for (int i = nearest; i >= 0; i--)
            way.Add(exitPiece[i]);
        if (course.Count > 1)
        {
            List<Vector2> main = course[0];
            for (int i = main.Count - 1; i >= 0; i--)
                way.Add(main[i]);
        }
        // A way with no length has no direction to walk on in (the shore lies on the course's only point): there is no course to follow.
        float length = 0f;
        for (int i = 1; i < way.Count; i++)
            length += (way[i] - way[i - 1]).magnitude;
        if (length <= 1e-6f)
            return null;
        return way;
    }

    /// <summary>The point <paramref name="distance"/> along a way (<see cref="UpTheCourse"/>), on past its end in its last direction.</summary>
    public static Vector2 Along(IReadOnlyList<Vector2> way, float distance)
    {
        Vector2 last = way[0];
        for (int i = 1; i < way.Count; i++)
        {
            float leg = (way[i] - way[i - 1]).magnitude;
            if (leg <= 0f)
                continue;
            if (distance <= leg)
                return way[i - 1] + (way[i] - way[i - 1]) / leg * distance;
            distance -= leg;
            last = way[i] - way[i - 1];
        }
        Vector2 end = way[way.Count - 1];
        return last.sqrMagnitude > 0f ? end + last.normalized * distance : end;
    }

    /// <summary>Directions round the apex the sea is looked for in (<see cref="SeaAlongRays"/>).</summary>
    public const int RayCount = 720;

    /// <summary>
    /// How far from the apex the sea lies in each direction (<see cref="RayCount"/> directions, the first along +x, turning
    /// toward +y), out to <paramref name="farthest"/>; infinity where it is not found by then. Shares of the map width.
    /// </summary>
    public static float[] SeaAlongRays(Vector2 apex, int sizeX, float farthest, System.Func<Vector2, bool> isSea)
    {
        var rays = new float[RayCount];
        float step = 1f / Mathf.Max(1, sizeX);
        for (int k = 0; k < RayCount; k++)
        {
            float angle = k * 2f * Mathf.PI / RayCount;
            var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            rays[k] = float.PositiveInfinity;
            for (float s = 0f; s <= farthest; s += step)
            {
                if (isSea(apex + dir * s))
                {
                    rays[k] = s;
                    break;
                }
            }
        }
        return rays;
    }

    /// <summary>
    /// Whether a lobe from the apex reaches the sea through <paramref name="at"/>, 0..1: a delta is built by lobes the river
    /// lays from its apex, each running to the shore, and they are no longer than the lobe reach
    /// (<paramref name="lobeReach"/> times the apex's own distance to the shore, <paramref name="apexToShore"/>). 1 where the
    /// sea lies within that length straight on from the apex, fading over <paramref name="edge"/> beyond it. The sea's distance
    /// is read between the two nearest directions, so the fan's sides change smoothly round the apex instead of in steps.
    /// </summary>
    public static float LobeReach(float[] rays, Vector2 apex, Vector2 at, float apexToShore, float edge,
        float lobeReach = LobeReachFactor)
    {
        Vector2 d = at - apex;
        if (d.sqrMagnitude < 1e-12f)
            return 1f;
        float angle = Mathf.Atan2(d.y, d.x);
        if (angle < 0f)
            angle += 2f * Mathf.PI;
        float index = angle / (2f * Mathf.PI) * RayCount;
        int k = Mathf.FloorToInt(index) % RayCount;
        float longest = lobeReach * apexToShore;
        // Each direction's reach first, then between them: a direction with no sea at all (infinite distance) reaches nothing.
        float Reach(float sea) => float.IsInfinity(sea) ? 0f : 1f - Mathf.Clamp01((sea - longest) / Mathf.Max(edge, 1e-6f));
        return Mathf.Lerp(Reach(rays[k]), Reach(rays[(k + 1) % RayCount]), index - Mathf.Floor(index));
    }
}
