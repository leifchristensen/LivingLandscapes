using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>The kinds of fuzzy region (FEATURE-REGIONS.md 2.2). Every kind has a core and the same smooth falloff round it.</summary>
public enum ShapeKind
{
    /// <summary>A corridor along a half-line from an origin, with a round end there (a river valley from where rivers meet to the map edge).</summary>
    Path,

    /// <summary>A round area with a flat core (basin, plateau, dome). Size is its radius.</summary>
    Area,

    /// <summary>A strip along a straight line (a valley floor), or with <see cref="BandSide.Inside"/> a front: one side of a line (mountain front, escarpment).</summary>
    Band,

    /// <summary>A peak with no flat core: weight 1 at the point, falling smoothly to 0 at size (a spring, an island knob).</summary>
    Point,

    /// <summary>A band round a circle of the shape's radius (a crater rim, three-sided cliffs). Size is the band's half-width.</summary>
    Ring,

    /// <summary>Many points within the shape's radius (cenotes, springs, icebergs); the region's weight is the strongest point's.</summary>
    Scatter,

    /// <summary>
    /// A bending band along a line of vertices (a world river's valley, design PHASE2-DESIGN.md 4.2): distance to the nearest
    /// segment, with size and edge given per vertex and interpolated along each segment, so the band is slim where the land is
    /// hard and wide where it is soft. Where segments overlap the weight is the strongest, never the sum. The bend is in the
    /// vertices; the shape has no warp.
    /// </summary>
    Polyline,
}

/// <summary>Which side of its line a band covers.</summary>
public enum BandSide
{
    /// <summary>A strip on both sides of the line, size its half-width; the line runs along the orientation.</summary>
    Both,

    /// <summary>A front: weight 1 on the side the orientation points to, rising across a transition of half-width size.</summary>
    Inside,
}

/// <summary>One region's shape, resolved to a direction and origin on one map: what its weight is computed from.</summary>
public class RegionShape
{
    public ShapeKind kind;
    public BandSide side;

    /// <summary>Orientation (unit vector or zero) and origin, in map-width fractions from the map centre.</summary>
    public Vector2 direction;
    public Vector2 origin;

    public float offset;
    public float size;
    public float edge;
    public float warp;
    public float radius;

    /// <summary>A scatter's points, or a polyline's vertices, relative to the origin; null for other kinds.</summary>
    public List<Vector2> points;

    /// <summary>A polyline's size and edge at each vertex (map-width fractions); null for other kinds.</summary>
    public List<float> sizes, edges;

    /// <summary>
    /// A polyline's pieces: each entry is the index of a piece's first vertex, so separate courses (each world river) share
    /// one region without a segment joining the end of one to the start of the next. Null: one piece.
    /// </summary>
    public List<int> pieceStarts;

    /// <summary>
    /// Set while a whole grid of weights is laid (<see cref="Index"/>), cleared after: the same weights, found without testing
    /// every segment at every cell. Never kept, because the vertices and widths change while the band is grown and sized.
    /// </summary>
    private PolylineIndex index;

    /// <summary>Prepares the polyline for many <see cref="WeightAt"/> calls; <see cref="Unindex"/> when they are done.</summary>
    public void Index() => index = kind == ShapeKind.Polyline ? PolylineIndex.Of(points, sizes, edges, pieceStarts) : null;

    public void Unindex() => index = null;

    public float WeightAt(Vector2 q) => kind == ShapeKind.Polyline
        ? (index != null ? index.Weight(q) : FeatureShapeMath.PolylineWeight(q, points, sizes, edges, pieceStarts))
        : FeatureShapeMath.Weight(kind, side, direction, q, offset, size, edge, radius, points);
}

/// <summary>
/// Game-free maths of a region's weight: 0 outside, 1 in its core, smooth across its edge. Positions are fractions of the
/// map width from the region's origin, after the domain warp that keeps outlines irregular.
/// </summary>
public static class FeatureShapeMath
{
    /// <summary>
    /// A map position in map-width fractions from the map centre, the units regions are laid in. Both axes divide by the
    /// width, so shapes keep their proportions on a map that is not square.
    /// </summary>
    public static Vector2 MapFraction(float mx, float mz, int sizeX, int sizeZ) =>
        new Vector2((mx - sizeX * 0.5f) / sizeX, (mz - sizeZ * 0.5f) / sizeX);

    /// <summary>
    /// A region's weight at the map fraction <paramref name="p"/>, with the domain warp there passed in: each region moves
    /// the position by its own share of that warp before it reads its shape.
    /// </summary>
    public static float WarpedWeight(RegionShape region, Vector2 p, Vector2 warp) =>
        region.WeightAt(p + warp * region.warp - region.origin);

    /// <summary>
    /// The most weight a shape can reach anywhere. A shape with a falloff on both sides of its core peaks at the falloff's
    /// value at distance 0, which is below 1 when the edge is wider than the size; the other kinds reach 1.
    /// </summary>
    public static float PeakWeight(ShapeKind kind, BandSide side, float size, float edge, IList<float> sizes = null, IList<float> edges = null)
    {
        if (kind == ShapeKind.Polyline)
        {
            if (sizes == null || sizes.Count == 0)
                return Falloff(0f, size, Mathf.Max(edge, 1e-4f));
            float peak = 0f;
            for (int i = 0; i < sizes.Count; i++)
                peak = Mathf.Max(peak, Falloff(0f, sizes[i], Mathf.Max(edges[i], 1e-4f)));
            return peak;
        }
        bool falloff = kind == ShapeKind.Path || kind == ShapeKind.Area || kind == ShapeKind.Ring ||
            (kind == ShapeKind.Band && side == BandSide.Both);
        return falloff ? Falloff(0f, size, Mathf.Max(edge, 1e-4f)) : 1f;
    }

    /// <summary>A weight as a share of its shape's peak, 0..1: how strongly the region acts here compared with its strongest.</summary>
    public static float RelativeWeight(float weight, float peak) => peak > 0f ? Mathf.Clamp01(weight / peak) : 0f;

    /// <summary>The relative weight a region's outline is drawn at: inside it the region acts at half strength or more.</summary>
    public const float HalfStrength = 0.5f;

    /// <summary>
    /// Which of the regions on a cell the "Feature regions" overlay draws: of those inside their outline there
    /// (<paramref name="relative"/> at <see cref="HalfStrength"/> or more), the narrowest (fewest cells inside its outline,
    /// <paramref name="areas"/>), so a narrow region shows inside a wide one. Outside every outline, the strongest.
    /// -1 where none acts; a tie keeps the region listed first.
    /// </summary>
    public static int RegionOnTop(IReadOnlyList<float> relative, IReadOnlyList<int> areas)
    {
        int narrowest = -1, strongest = -1;
        for (int r = 0; r < relative.Count; r++)
        {
            if (relative[r] >= HalfStrength && (narrowest < 0 || areas[r] < areas[narrowest]))
                narrowest = r;
            if (relative[r] > 0f && (strongest < 0 || relative[r] > relative[strongest]))
                strongest = r;
        }
        return narrowest >= 0 ? narrowest : strongest;
    }

    /// <summary>1 within <paramref name="size"/> - <paramref name="edge"/> of the core, 0 beyond size + edge, smooth between.</summary>
    public static float Falloff(float distance, float size, float edge) =>
        1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(size - edge, size + edge, distance));

    /// <summary>A point's weight: 1 at the point, falling smoothly to 0 at <paramref name="reach"/>.</summary>
    public static float PointWeight(float distance, float reach) =>
        1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, Mathf.Max(reach, 1e-4f), distance));

    /// <summary>
    /// The weight of a region at <paramref name="q"/>, 0..1.
    /// </summary>
    /// <param name="direction">The region's orientation, a unit vector (zero for a region centred on its origin).</param>
    /// <param name="offset">Shift of the core along the orientation (sideways for a two-sided band).</param>
    /// <param name="size">Half-width, radius or reach, as each kind says.</param>
    /// <param name="edge">Half-width of the falloff.</param>
    /// <param name="radius">The ring's radius, or the radius a scatter's points lie within.</param>
    /// <param name="points">A scatter's points, relative to the origin.</param>
    public static float Weight(ShapeKind kind, BandSide side, Vector2 direction, Vector2 q, float offset, float size, float edge,
        float radius = 0f, IList<Vector2> points = null)
    {
        edge = Mathf.Max(edge, 1e-4f);
        switch (kind)
        {
            case ShapeKind.Band:
            {
                if (side == BandSide.Inside)
                {
                    float across = Vector2.Dot(q, direction) - offset;
                    return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-size - edge, size + edge, across));
                }
                var normal = new Vector2(-direction.y, direction.x);
                return Falloff(Mathf.Abs(Vector2.Dot(q, normal) - offset), size, edge);
            }
            case ShapeKind.Path:
            {
                float along = Vector2.Dot(q, direction);
                float distance = along < 0f ? q.magnitude : Mathf.Abs(Vector2.Dot(q, new Vector2(-direction.y, direction.x)));
                return Falloff(distance, size, edge);
            }
            case ShapeKind.Point:
                return PointWeight((q - direction * offset).magnitude, size);
            case ShapeKind.Ring:
                return Falloff(Mathf.Abs((q - direction * offset).magnitude - radius), size, edge);
            case ShapeKind.Scatter:
            {
                if (points == null)
                    return 0f;
                Vector2 c = q - direction * offset;
                float strongest = 0f;
                foreach (Vector2 p in points)
                    strongest = Mathf.Max(strongest, PointWeight((c - p).magnitude, size));
                return strongest;
            }
            default:
                return Falloff((q - direction * offset).magnitude, size, edge);
        }
    }

    /// <summary>
    /// A bending band's weight at <paramref name="q"/>: for every segment, the falloff at the distance to it, with the size and
    /// edge interpolated between its two vertices at the nearest point; the strongest segment wins. 0 with fewer than two vertices.
    /// </summary>
    public static float PolylineWeight(Vector2 q, IList<Vector2> vertices, IList<float> sizes, IList<float> edges, IList<int> pieceStarts = null)
    {
        if (vertices == null || vertices.Count < 2)
            return 0f;
        float strongest = 0f;
        int piece = 0;
        for (int i = 0; i + 1 < vertices.Count; i++)
        {
            // No segment from the last vertex of one piece to the first of the next.
            if (pieceStarts != null)
            {
                while (piece + 1 < pieceStarts.Count && pieceStarts[piece + 1] <= i)
                    piece++;
                if (piece + 1 < pieceStarts.Count && pieceStarts[piece + 1] == i + 1)
                    continue;
            }
            strongest = Mathf.Max(strongest, SegmentWeight(q, vertices[i], vertices[i + 1], sizes[i], sizes[i + 1], edges[i], edges[i + 1]));
            if (strongest >= 1f)
                break;
        }
        return strongest;
    }

    /// <summary>One segment's weight at <paramref name="q"/> (see <see cref="PolylineWeight"/>); 0 outside its reach.</summary>
    public static float SegmentWeight(Vector2 q, Vector2 a, Vector2 b, float sizeA, float sizeB, float edgeA, float edgeB)
    {
        float reach = Mathf.Max(sizeA + edgeA, sizeB + edgeB);
        // Cheap test first: outside the segment's box grown by its reach, it cannot add weight.
        if (q.x < Mathf.Min(a.x, b.x) - reach || q.x > Mathf.Max(a.x, b.x) + reach ||
            q.y < Mathf.Min(a.y, b.y) - reach || q.y > Mathf.Max(a.y, b.y) + reach)
            return 0f;
        Vector2 ab = b - a;
        float len2 = Vector2.Dot(ab, ab);
        float t = len2 > 1e-12f ? Mathf.Clamp01(Vector2.Dot(q - a, ab) / len2) : 0f;
        float distance = (q - (a + ab * t)).magnitude;
        float s = sizeA + (sizeB - sizeA) * t;
        float e = Mathf.Max(edgeA + (edgeB - edgeA) * t, 1e-4f);
        return Falloff(distance, s, e);
    }
}

/// <summary>
/// A bending band's segments sorted into a coarse grid, so the weight at a position tests only the segments that can reach
/// it. It gives exactly <see cref="FeatureShapeMath.PolylineWeight"/>: a segment is listed in every grid square its box, grown
/// by its reach, touches, and outside that box its weight is 0.
/// </summary>
public sealed class PolylineIndex
{
    private const int Squares = 32;
    private Vector2[] a, b;
    private float[] sizeA, sizeB, edgeA, edgeB;
    private float minX, minY, stepX, stepY;
    private int[][] inSquare;

    public static PolylineIndex Of(IList<Vector2> vertices, IList<float> sizes, IList<float> edges, IList<int> pieceStarts)
    {
        if (vertices == null || vertices.Count < 2)
            return null;
        var segments = new List<int>();
        int piece = 0;
        for (int i = 0; i + 1 < vertices.Count; i++)
        {
            if (pieceStarts != null)
            {
                while (piece + 1 < pieceStarts.Count && pieceStarts[piece + 1] <= i)
                    piece++;
                if (piece + 1 < pieceStarts.Count && pieceStarts[piece + 1] == i + 1)
                    continue;
            }
            segments.Add(i);
        }
        int n = segments.Count;
        var index = new PolylineIndex
        {
            a = new Vector2[n], b = new Vector2[n], sizeA = new float[n], sizeB = new float[n], edgeA = new float[n], edgeB = new float[n],
        };
        var low = new Vector2[n];
        var high = new Vector2[n];
        float maxX = float.MinValue, maxY = float.MinValue;
        index.minX = float.MaxValue;
        index.minY = float.MaxValue;
        for (int k = 0; k < n; k++)
        {
            int i = segments[k];
            index.a[k] = vertices[i];
            index.b[k] = vertices[i + 1];
            index.sizeA[k] = sizes[i];
            index.sizeB[k] = sizes[i + 1];
            index.edgeA[k] = edges[i];
            index.edgeB[k] = edges[i + 1];
            float reach = Mathf.Max(sizes[i] + edges[i], sizes[i + 1] + edges[i + 1]);
            low[k] = new Vector2(Mathf.Min(index.a[k].x, index.b[k].x) - reach, Mathf.Min(index.a[k].y, index.b[k].y) - reach);
            high[k] = new Vector2(Mathf.Max(index.a[k].x, index.b[k].x) + reach, Mathf.Max(index.a[k].y, index.b[k].y) + reach);
            index.minX = Mathf.Min(index.minX, low[k].x);
            index.minY = Mathf.Min(index.minY, low[k].y);
            maxX = Mathf.Max(maxX, high[k].x);
            maxY = Mathf.Max(maxY, high[k].y);
        }
        index.stepX = Mathf.Max((maxX - index.minX) / Squares, 1e-9f);
        index.stepY = Mathf.Max((maxY - index.minY) / Squares, 1e-9f);
        var lists = new List<int>[Squares * Squares];
        for (int k = 0; k < n; k++)
        {
            // One square more on every side than the box needs, so rounding at a square's border cannot leave a segment out.
            int x0 = Mathf.Max(index.Column(low[k].x) - 1, 0), x1 = Mathf.Min(index.Column(high[k].x) + 1, Squares - 1);
            int y0 = Mathf.Max(index.Row(low[k].y) - 1, 0), y1 = Mathf.Min(index.Row(high[k].y) + 1, Squares - 1);
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                    (lists[y * Squares + x] ??= new List<int>()).Add(k);
            }
        }
        index.inSquare = new int[Squares * Squares][];
        for (int s = 0; s < lists.Length; s++)
            index.inSquare[s] = lists[s]?.ToArray();
        return index;
    }

    private int Column(float x) => (int)Mathf.Clamp((x - minX) / stepX, -1f, Squares);

    private int Row(float y) => (int)Mathf.Clamp((y - minY) / stepY, -1f, Squares);

    public float Weight(Vector2 q)
    {
        int x = Column(q.x), y = Row(q.y);
        // Outside every segment's box (the far border itself belongs to the last square).
        if (q.x < minX || q.y < minY || x > Squares || y > Squares)
            return 0f;
        int[] segments = inSquare[Mathf.Min(y, Squares - 1) * Squares + Mathf.Min(x, Squares - 1)];
        if (segments == null)
            return 0f;
        float strongest = 0f;
        foreach (int k in segments)
        {
            strongest = Mathf.Max(strongest, FeatureShapeMath.SegmentWeight(q, a[k], b[k], sizeA[k], sizeB[k], edgeA[k], edgeB[k]));
            if (strongest >= 1f)
                break;
        }
        return strongest;
    }
}
