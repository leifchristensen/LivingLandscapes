using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace LivingLandscapes.Geology;

/// <summary>Channel network settings (part of <see cref="GeologyGenerationExtension"/>). Widths in map cells.</summary>
public class RiverNetworkSettings
{
    /// <summary>
    /// A channel starts where the erosion model's drainage area reaches this share of the map's area, unless the
    /// map's water regime sets its own (<see cref="WaterRegimeDef.sourceShare"/>).
    /// </summary>
    public float sourceShare = 0.02f;

    /// <summary>Channels shorter than this inside the map (cells) are left out, unless a kept channel joins them.</summary>
    public float minLengthInside = 20f;

    /// <summary>
    /// The real flow (m^3 / s) of a world river by the width vanilla gives its class (creek 4, river 6, large river 14, huge
    /// river 30); its width, depth and speed follow from it. Vanilla's order of classes is kept. A rule, tracked in issue 391: the world map gives a
    /// river a class, not a flow in real units, so each class's flow is set here (owner 2026-12-31; until then each class had a real width,
    /// 4, 15, 80 and 400 m, which these flows give within 4%).
    /// </summary>
    public SimpleCurve worldRiverFlow = new SimpleCurve
    {
        new CurvePoint(4f, 0.3f), new CurvePoint(6f, 4f), new CurvePoint(14f, 120f), new CurvePoint(30f, 3000f),
    };

    /// <summary>
    /// Width of a world river on the map (cells) by the width vanilla gives its class: the real width of a river
    /// with that class's flow (<see cref="worldRiverFlow"/>) drawn at the landscape scale. Between two classes the width on the map runs evenly
    /// from one class's to the next.
    /// </summary>
    /// <param name="mapCells">Cells on the map of a real length in metres (<see cref="GeologyGenerationExtension.MapCells"/>).</param>
    public SimpleCurve WorldRiverWidth(System.Func<float, float> mapCells)
    {
        var curve = new SimpleCurve();
        foreach (CurvePoint point in worldRiverFlow.Points)
            curve.Add(new CurvePoint(point.x, mapCells((float)Principles.HydraulicGeometry.Width(point.y, 0.0, Principles.HydraulicGeometry.RealWidthCoefficient))));
        return curve;
    }

}

/// <summary>One channel of the network as the erosion model drew it: map cells, upstream to downstream.</summary>
public class ChannelCourse
{
    public List<Vector2> Points = new List<Vector2>();

    /// <summary>Drainage area (map cells) at each point.</summary>
    public List<float> Areas = new List<float>();

    /// <summary>Stream order (Strahler): 1 for a source channel, one more where two of equal order join.</summary>
    public int Order;

    /// <summary>Index of the channel this one joins at its last point (-1: it leaves the map or the region).</summary>
    public int Parent = -1;

    /// <summary>Drainage area (map cells) already gathered where the channel enters the map; 0 if it starts inside.</summary>
    public float EntryArea;

    /// <summary>The world river's channel: the one that reaches the river's exit.</summary>
    public bool WorldRiver;

    /// <summary>Vanilla's width for a world river entering along this channel (or leaving along it); 0 for the map's own channels.</summary>
    public float VanillaWidth;
}

/// <summary>
/// The channel network (rules V1, V2): channels come first and the valleys follow them. The erosion model's drainage
/// tree is cut where drainage area passes a threshold; each channel runs from its source (or where it enters from
/// beyond the map) down to where it joins a larger one, keeping the larger donor's identity through each junction.
/// Stream order sets width, so a map gets a readable tree of creeks feeding rivers.
/// </summary>
public static class RiverNetwork
{
    /// <param name="area">Drainage area per model cell (model cells, inflow included).</param>
    /// <param name="toMap">Model cell index to map coordinates.</param>
    /// <param name="mapCellsPerModelCell">Map cells along one model cell.</param>
    public static List<ChannelCourse> Extract(int[] receiver, float[] area, int gx, int gz, System.Func<int, Vector2> toMap,
        float mapCellsPerModelCell, int sizeX, int sizeZ, List<(int cell, float width)> entries, int riverExit, float exitWidth,
        float sourceShare, RiverNetworkSettings p)
    {
        float cellArea = mapCellsPerModelCell * mapCellsPerModelCell;
        float threshold = sourceShare * sizeX * sizeZ / cellArea;
        bool IsChannel(int c) => area[c] >= threshold;

        // The drainage tree cut into channels, upstream cells first: the tree decides the order, not the drainage area (issue #377).
        ChannelTree.Channels tree = ChannelTree.Assign(receiver, area, IsChannel);
        List<List<int>> courses = tree.Courses;
        List<int> orders = tree.Orders, parents = tree.Parents;

        // Cut each channel to the map (one point beyond each edge) and keep those long enough, or joined by a kept one.
        bool Inside(Vector2 v) => v.x >= 0f && v.y >= 0f && v.x < sizeX && v.y < sizeZ;
        int count = courses.Count;
        var cut = new ChannelCourse[count];
        var keep = new bool[count];
        for (int k = 0; k < count; k++)
        {
            List<int> course = courses[k];
            int first = course.FindIndex(c => Inside(toMap(c))), last = course.FindLastIndex(c => Inside(toMap(c)));
            if (first < 0)
                continue;
            int a = Mathf.Max(0, first - 1), b = Mathf.Min(course.Count - 1, last + 1);
            var channel = new ChannelCourse { Order = orders[k], WorldRiver = riverExit >= 0 && course.Contains(riverExit) };
            bool entersHere = false;
            foreach ((int cell, float width) in entries)
            {
                if (RiverEntryRules.OwnCourseHolds(course, parents[k] >= 0, cell))
                {
                    channel.VanillaWidth = Mathf.Max(channel.VanillaWidth, width);
                    entersHere |= course[0] == cell;
                }
            }
            if (channel.WorldRiver)
                channel.VanillaWidth = Mathf.Max(channel.VanillaWidth, exitWidth);
            for (int i = a; i <= b; i++)
            {
                channel.Points.Add(toMap(course[i]));
                channel.Areas.Add(area[course[i]] * cellArea);
            }
            // Water from beyond the map: the course comes in across the edge, or starts where a world river enters (a confluence's
            // tributary enters at the map's edge).
            if (a < first || entersHere)
                channel.EntryArea = area[course[first]] * cellArea;
            float inside = 0f;
            for (int i = first; i < last; i++)
                inside += (toMap(course[i + 1]) - toMap(course[i])).magnitude;
            cut[k] = channel;
            keep[k] = inside >= p.minLengthInside || channel.VanillaWidth > 0f;
        }
        // At a headwater nothing enters, and the exit cell may not lie on a channel: the world river is then the channel
        // that gathers the most water by the time it leaves the map.
        if (riverExit >= 0 && System.Array.TrueForAll(cut, ch => ch == null || !ch.WorldRiver))
        {
            int largest = -1;
            for (int k = 0; k < count; k++)
            {
                if (cut[k] != null && parents[k] < 0 && (largest < 0 || cut[k].Areas[cut[k].Areas.Count - 1] > cut[largest].Areas[cut[largest].Areas.Count - 1]))
                    largest = k;
            }
            if (largest >= 0)
            {
                cut[largest].WorldRiver = true;
                cut[largest].VanillaWidth = Mathf.Max(cut[largest].VanillaWidth, exitWidth);
                keep[largest] = true;
            }
        }
        for (bool changed = true; changed;)
        {
            changed = false;
            for (int k = 0; k < count; k++)
            {
                int parent = parents[k];
                if (keep[k] && parent >= 0 && cut[parent] != null && !keep[parent])
                {
                    keep[parent] = true;
                    changed = true;
                }
            }
        }

        // Larger channels first, so each channel's parent is planned before it.
        var kept = new List<int>();
        for (int k = 0; k < count; k++)
        {
            if (keep[k])
                kept.Add(k);
        }
        kept.Sort((a, b) => cut[b].WorldRiver != cut[a].WorldRiver ? (cut[b].WorldRiver ? 1 : -1)
            : cut[b].Order != cut[a].Order ? cut[b].Order.CompareTo(cut[a].Order)
            : area[courses[b][courses[b].Count - 1]].CompareTo(area[courses[a][courses[a].Count - 1]]));
        var index = new Dictionary<int, int>();
        for (int i = 0; i < kept.Count; i++)
            index[kept[i]] = i;
        var result = new List<ChannelCourse>();
        foreach (int k in kept)
        {
            ChannelCourse channel = cut[k];
            channel.Parent = parents[k] >= 0 && index.TryGetValue(parents[k], out int parent) && parent < result.Count ? parent : -1;
            result.Add(channel);
        }
        return result;
    }
}
