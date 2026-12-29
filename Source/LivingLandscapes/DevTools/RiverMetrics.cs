using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using LivingLandscapes.Environment;
using LivingLandscapes.Geology;
using UnityEngine;
using Verse;

namespace LivingLandscapes.DevTools;

/// <summary>
/// Writes <c>metrics.txt</c> next to the export's summary (behind -ll-export): numbers that describe how the world rivers run
/// and how their valleys look, so later work can be compared with today's maps. Measurement only: nothing here is read back into
/// the map, and the file is not part of the determinism hash.
/// <para>
/// Each measurement describes one process: the course (a river takes the lowest way through the land), the bed profile (water
/// runs downhill or level), the valley cross-section (valley width in channel widths falls as the valley gets steeper), the delta
/// (the sediment ledger closes), the map edge (the edge of the computed area is not a landform, so it should not show) and
/// generation time. Per river lines are for reading; the lines starting with "scalar" are the case-level numbers the battery
/// checker reads (one name, one number or n/a).
/// </para>
/// </summary>
public static class RiverMetrics
{
    private const int Version = 1;

    /// <summary>Where along a course the valley is measured, as fractions of its length on the map.</summary>
    private static readonly float[] Stations = { 0.1f, 0.3f, 0.5f, 0.7f, 0.9f };

    /// <summary>Shares of the local relief the ground has risen above the bed: the 10, 50 and 90 percent rise distances.</summary>
    private static readonly float[] Rises = { 0.1f, 0.5f, 0.9f };

    /// <summary>How far from the channel a cross-section reaches, as a share of the map width.</summary>
    private const float SectionReach = 0.4f;

    /// <summary>Spacing of the samples along a line and across a section, map cells.</summary>
    private const float Step = 0.5f;

    /// <summary>
    /// The stretch a river's mouth is measured over (cells from the cell its water ends in): from river water this far inland, to sea
    /// lying more than <see cref="OpenSea"/> cells from land and no farther than <see cref="MouthSea"/>. Measurement only: they choose
    /// where to look, and nothing passes or fails on them.
    /// </summary>
    private const float MouthInlandFrom = 25f, MouthInlandTo = 60f, MouthSea = 90f, OpenSea = 6f;

    /// <summary>Every case-level measurement, in the order the file lists them.</summary>
    private static readonly string[] Names =
    {
        "worldRivers", "worldRiversBuilt", "courseDeviationP95", "courseDeviationMax", "entryDistance", "exitDistance", "headingTravel",
        "bedNetRiseSmooth", "bedLargestRiseSmooth", "bedNetRiseFinal", "bedLargestRiseFinal",
        "rise10", "rise50", "rise90", "rise10.trunk", "rise50.trunk", "rise90.trunk", "rise10.tributary", "rise50.tributary", "rise90.tributary",
        "valleyDepth", "valleyDepth.trunk", "valleyDepth.tributary", "valleyShare", "valleyShare50Rise",
        "seamStepMax", "seamStepP95", "awayStepMax", "awayStepP95", "seamStepRatio",
        "deltaBuiltLandShare", "deltaMouths", "deltaMainBranches", "deltaLobeSolidity", "deltaLobeAspect", "deltaLedgerClosure",
        "mouthPassage",
        "edgeAspectConcentration", "interiorAspectConcentration", "edgeAspectRatio", "edgeFlowAccumulation", "interiorFlowAccumulation", "edgeFlowRatio",
        "generationMs", "erosionMs",
    };

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private sealed class River
    {
        public int Number;
        public List<Vector2> Course;        // the planned course, densified, inside the map
        public List<Vector2> Built;         // the built centre line, upstream to downstream, inside the map
        public float Width;                 // channel width at the entry, map cells
        public Vector2 PlannedEntry, PlannedExit, BuiltEntry, BuiltExit;
        public bool HasBuilt;
        public float[] HalfWidth50;         // 50 percent rise distance (mean of both sides) per station; NaN if none
    }

    public static void Write(Map map, MapComponent_Environment environment, string path)
    {
        var text = new StringBuilder();
        int sizeX = map.Size.x, sizeZ = map.Size.z;
        text.AppendLine($"metrics version {Version}");
        text.AppendLine($"map {sizeX}x{sizeZ}");
        var scalars = new List<(string name, float value)>();
        float[] smooth = Grid(environment, EnvironmentLayerDefOf.LL_Landform);
        float[] final = Grid(environment, EnvironmentLayerDefOf.LL_Height);
        float[] water = Grid(environment, EnvironmentLayerDefOf.LL_SurfaceWater);
        float[] valley = ValleyWeight(environment, sizeX, sizeZ);

        List<River> rivers = Rivers(environment, sizeX, sizeZ);
        text.AppendLine($"world rivers {rivers.Count}");
        if (smooth != null && final != null)
        {
            foreach (River r in rivers)
                MeasureRiver(r, rivers, smooth, final, sizeX, sizeZ, text, scalars);
            Summarise(rivers, scalars);
        }
        if (smooth != null && water != null)
            ValleySections(rivers, smooth, water, sizeX, sizeZ, text);
        if (valley != null && smooth != null && water != null)
            ValleyShares(rivers, valley, smooth, water, sizeX, sizeZ, text, scalars);
        Delta(text, scalars);
        if (water != null)
            Mouths(environment, water, sizeX, sizeZ, text, scalars);
        Edge(environment, sizeX, sizeZ, text, scalars);
        text.AppendLine(FormattableString.Invariant(
            $"time geology {GenerationTimes.GeologyMs} ms, erosion {GenerationTimes.ErosionMs} ms, channels {GenerationTimes.ChannelsMs} ms"));
        scalars.Add(("generationMs", GenerationTimes.GeologyMs + GenerationTimes.ChannelsMs));
        scalars.Add(("erosionMs", GenerationTimes.ErosionMs));
        // Every measurement is listed for every map; one the map has no subject for reads n/a.
        foreach (string name in Names)
        {
            if (!scalars.Any(s => s.name == name))
                scalars.Add((name, float.NaN));
        }
        foreach ((string name, float value) in scalars.OrderBy(s => Array.IndexOf(Names, s.name) is var at && at < 0 ? int.MaxValue : at))
            text.AppendLine($"scalar {name}: {(float.IsNaN(value) || float.IsInfinity(value) ? "n/a" : value.ToString("0.####", Inv))}");
        File.WriteAllText(path, text.ToString());
    }

    private static float[] Grid(MapComponent_Environment environment, EnvironmentLayerDef layer) =>
        environment.TryGetGrid(layer, out EnvironmentGrid grid) ? grid.ToArray() : null;

    /// <summary>The combined relative weight of the regions laid along the world rivers (the valleys), per cell; null if there are none.</summary>
    private static float[] ValleyWeight(MapComponent_Environment environment, int sizeX, int sizeZ)
    {
        PlannedRegions regions = environment.PlannedRegions;
        if (regions == null)
            return null;
        float[] weight = null;
        foreach (List<PlannedRegion> group in FeatureRegionReport.Groups(regions))
        {
            if (group[0].region.type.shape.placement != Placement.AlongWorldRivers)
                continue;
            weight ??= new float[sizeX * sizeZ];
            foreach (PlannedRegion row in group)
            {
                float[] w = regions.RelativeWeights(row);
                for (int i = 0; i < weight.Length; i++)
                    weight[i] = Mathf.Max(weight[i], w[i]);
            }
        }
        return weight;
    }

    // ------------------------------------------------------------------------------------------------ rivers

    private static List<River> Rivers(MapComponent_Environment environment, int sizeX, int sizeZ)
    {
        var result = new List<River>();
        List<List<Vector2>> courses = environment.PlannedWorldCourses;
        if (courses == null)
            return result;
        RiverSystem system = environment.PlannedRivers;
        foreach (List<Vector2> leg in courses)
        {
            var river = new River { Number = result.Count, Course = Densify(leg, sizeX, sizeZ) };
            if (river.Course.Count < 2)
                continue;
            river.PlannedEntry = Crossing(leg, sizeX, sizeZ, atStart: true);
            river.PlannedExit = Crossing(leg, sizeX, sizeZ, atStart: false);
            river.Width = 0f;
            if (system != null)
                BuiltLine(river, system, sizeX, sizeZ);
            if (river.Width <= 0f)
                river.Width = 6f;
            result.Add(river);
        }
        return result;
    }

    /// <summary>
    /// The built centre line of the river along a course: the channels of the network that run beside it for at least half their
    /// length (a trunk below a meeting matches every course that ends in it), put end to end from upstream to downstream.
    /// </summary>
    private static void BuiltLine(River river, RiverSystem system, int sizeX, int sizeZ)
    {
        var matched = new List<(float along, List<Vector2> points, float width)>();
        foreach (RiverPlan channel in system.Channels)
        {
            List<Vector2> inside = Densify(channel.Main, sizeX, sizeZ);
            if (inside.Count < 2)
                continue;
            float reach = Mathf.Max(3f, 1.5f * channel.NominalWidth);
            int near = inside.Count(p => DistanceToLine(river.Course, p) <= reach);
            if (near * 2 < inside.Count)
                continue;
            matched.Add((AlongCourse(river.Course, inside[0]), inside, channel.NominalWidth));
        }
        if (matched.Count == 0)
            return;
        matched.Sort((a, b) => a.along.CompareTo(b.along));
        var line = new List<Vector2>();
        float reached = float.NegativeInfinity;
        foreach ((_, List<Vector2> points, _) in matched)
        {
            foreach (Vector2 p in points)
            {
                float along = AlongCourse(river.Course, p);
                if (along < reached - 1e-3f)
                    continue;
                reached = along;
                line.Add(p);
            }
        }
        river.Built = line;
        river.HasBuilt = line.Count >= 2;
        river.Width = matched[0].width;
        if (river.HasBuilt)
        {
            river.BuiltEntry = line[0];
            river.BuiltExit = line[line.Count - 1];
        }
    }

    /// <summary>
    /// Sections across each world river's planned course, for reading whether its valley floor can hold a river (issue 346): at every
    /// tenth of the course, the ground (LL_Landform, m) every 10 cells from 60 cells left to 60 right of the course, with the water
    /// surface after a "~" where the cell holds water. The first line gives the lowest water surface on the map, which is the sea's
    /// on a coastal map. Measurement only.
    /// </summary>
    private static void ValleySections(List<River> rivers, float[] ground, float[] water, int sizeX, int sizeZ, StringBuilder text)
    {
        float lowest = float.MaxValue;
        for (int i = 0; i < ground.Length; i++)
        {
            if (water[i] > 0f)
                lowest = Mathf.Min(lowest, ground[i] + water[i]);
        }
        text.AppendLine(FormattableString.Invariant($"valley sections: lowest water surface on the map {(lowest == float.MaxValue ? float.NaN : lowest):F2} m; ground~water surface, 60 cells left to 60 right of the planned course, 10 apart"));
        foreach (River r in rivers)
        {
            float length = Length(r.Course);
            for (int s = 1; s <= 9; s++)
            {
                Vector2 at = PointAlong(r.Course, 0.1f * s * length, out Vector2 tangent);
                Vector2 across = new Vector2(-tangent.y, tangent.x);
                var line = new StringBuilder(FormattableString.Invariant($"river {r.Number} section {0.1f * s:F1} at {Fmt(at)}:"));
                for (int k = -6; k <= 6; k++)
                {
                    Vector2 q = at + across * (10f * k);
                    int x = Mathf.FloorToInt(q.x), z = Mathf.FloorToInt(q.y);
                    if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ)
                    {
                        line.Append(" off");
                        continue;
                    }
                    int i = z * sizeX + x;
                    line.Append(FormattableString.Invariant($" {ground[i]:F1}"));
                    if (water[i] > 0f)
                        line.Append(FormattableString.Invariant($"~{ground[i] + water[i]:F1}"));
                }
                text.AppendLine(line.ToString());
            }
        }
    }

    private static void MeasureRiver(River r, List<River> all, float[] smooth, float[] final, int sizeX, int sizeZ, StringBuilder text,
        List<(string, float)> scalars)
    {
        float courseLength = Length(r.Course);
        text.AppendLine(FormattableString.Invariant(
            $"river {r.Number} course {r.Course.Count} points, {courseLength:F1} cells on the map, planned entry {Fmt(r.PlannedEntry)} exit {Fmt(r.PlannedExit)}, channel width {r.Width:F1} cells"));
        if (!r.HasBuilt)
        {
            text.AppendLine($"river {r.Number} built: no channel runs beside the planned course");
            r.HalfWidth50 = Enumerable.Repeat(float.NaN, Stations.Length).ToArray();
            return;
        }
        // The course: how far the built centre line lies from the planned one (each planned point against the nearest built point).
        var gaps = r.Course.Select(p => DistanceToLine(r.Built, p)).OrderBy(d => d).ToList();
        float p95 = gaps[Mathf.Min(gaps.Count - 1, (int)(0.95f * gaps.Count))], max = gaps[gaps.Count - 1];
        text.AppendLine(FormattableString.Invariant(
            $"river {r.Number} course deviation: p95 {p95:F2} cells, max {max:F2} cells"));
        // The ends: where the built river crosses the map edge against where the planned course does.
        float entryGap = Vector2.Distance(r.BuiltEntry, r.PlannedEntry), exitGap = Vector2.Distance(r.BuiltExit, r.PlannedExit);
        text.AppendLine(FormattableString.Invariant(
            $"river {r.Number} entry built {Fmt(r.BuiltEntry)} is {entryGap:F2} cells from the planned crossing; exit built {Fmt(r.BuiltExit)} is {exitGap:F2} cells from the planned crossing"));
        // Heading travel: how much the river turns in its first three widths.
        HeadingTravel(r, out float travel, out float net, out float travelLength);
        text.AppendLine(FormattableString.Invariant(
            $"river {r.Number} heading travel in the first 3 widths ({travelLength:F1} cells): total turning {travel:F1} deg, net turn {net:F1} deg"));
        // The bed: lowest ground under the centre line, on the smooth and the final surface, every 2 cells of the line.
        List<Vector2> samples = Resample(r.Built, 2f);
        float[] bedSmooth = samples.Select(p => LowestNear(smooth, sizeX, sizeZ, p, 1.5f)).ToArray();
        float[] bedFinal = samples.Select(p => LowestNear(final, sizeX, sizeZ, p, 1.5f)).ToArray();
        BedRise(bedSmooth, out float netSmooth, out float riseSmooth);
        BedRise(bedFinal, out float netFinal, out float riseFinal);
        text.AppendLine(FormattableString.Invariant(
            $"river {r.Number} bed smooth: net rise {netSmooth:F3} m, largest local rise {riseSmooth:F3} m; final: net rise {netFinal:F3} m, largest local rise {riseFinal:F3} m ({samples.Count} samples, 2 cells apart)"));
        text.AppendLine($"river {r.Number} centre line: {string.Join(" ", samples.Select(Fmt))}");
        text.AppendLine(FormattableString.Invariant($"river {r.Number} bed smooth: {string.Join(" ", bedSmooth.Select(v => v.ToString("F2", Inv)))}"));
        text.AppendLine(FormattableString.Invariant($"river {r.Number} bed final: {string.Join(" ", bedFinal.Select(v => v.ToString("F2", Inv)))}"));
        // The valley at fixed stations along the course.
        r.HalfWidth50 = new float[Stations.Length];
        for (int s = 0; s < Stations.Length; s++)
        {
            Vector2 at = PointAlong(r.Course, Stations[s] * courseLength, out Vector2 tangent);
            bool trunk = all.Any(o => o != r && DistanceToLine(o.Course, at) <= 3f);
            Vector2 centre = r.Built[NearestIndex(r.Built, at)];
            if (Vector2.Distance(centre, at) > 5f)
                centre = at;
            float bed = LowestNear(final, sizeX, sizeZ, centre, 1.5f);
            Vector2 across = new Vector2(-tangent.y, tangent.x);
            Section(final, sizeX, sizeZ, centre, across, bed, out float relief, out float[] left, out float[] right);
            string kind = trunk ? "trunk" : "tributary";
            var line = new StringBuilder(FormattableString.Invariant(
                $"river {r.Number} station {Stations[s]:F1} {kind} at {Fmt(centre)}: depth {relief:F2} m"));
            r.HalfWidth50[s] = float.NaN;
            for (int k = 0; k < Rises.Length; k++)
            {
                line.Append(FormattableString.Invariant($", {Rises[k] * 100:F0}% rise left {left[k]:F1} right {right[k]:F1} cells"));
                if (Rises[k] == 0.5f)
                    r.HalfWidth50[s] = Mean(left[k], right[k]);
            }
            text.AppendLine(line.ToString());
            if (!float.IsNaN(relief))
            {
                scalars.Add(($"valleyDepth.{kind}", relief));
                scalars.Add(("valleyDepth", relief));
                for (int k = 0; k < Rises.Length; k++)
                {
                    scalars.Add(($"rise{Rises[k] * 100:F0}.{kind}", Mean(left[k], right[k])));
                    scalars.Add(($"rise{Rises[k] * 100:F0}", Mean(left[k], right[k])));
                }
            }
        }
        scalars.Add(("courseDeviationP95", p95));
        scalars.Add(("courseDeviationMax", max));
        scalars.Add(("entryDistance", entryGap));
        scalars.Add(("exitDistance", exitGap));
        scalars.Add(("headingTravel", travel));
        scalars.Add(("bedNetRiseSmooth", netSmooth));
        scalars.Add(("bedLargestRiseSmooth", riseSmooth));
        scalars.Add(("bedNetRiseFinal", netFinal));
        scalars.Add(("bedLargestRiseFinal", riseFinal));
    }

    /// <summary>Turns each station-wise scalar list into one case-level number: the mean for distances and depths, the worst for the rest.</summary>
    private static void Summarise(List<River> rivers, List<(string name, float value)> scalars)
    {
        var grouped = scalars.GroupBy(s => s.name).ToList();
        scalars.Clear();
        foreach (var g in grouped)
        {
            IEnumerable<float> values = g.Select(s => s.value).Where(v => !float.IsNaN(v));
            bool mean = g.Key.StartsWith("rise") || g.Key.StartsWith("valleyDepth");
            scalars.Add((g.Key, values.Any() ? (mean ? values.Average() : values.Max()) : float.NaN));
        }
        scalars.Add(("worldRivers", rivers.Count));
        scalars.Add(("worldRiversBuilt", rivers.Count(r => r.HasBuilt)));
    }

    private static void HeadingTravel(River r, out float total, out float net, out float length)
    {
        total = 0f;
        net = 0f;
        float reach = 3f * r.Width;
        List<Vector2> line = Resample(r.Built, 1f);
        int last = Mathf.Min(line.Count - 1, Mathf.Max(2, Mathf.RoundToInt(reach)));
        length = last;
        float previous = float.NaN, first = float.NaN;
        for (int i = 1; i <= last; i++)
        {
            Vector2 d = line[i] - line[i - 1];
            if (d.sqrMagnitude < 1e-6f)
                continue;
            float heading = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
            if (float.IsNaN(first))
                first = heading;
            else
                total += Mathf.Abs(Mathf.DeltaAngle(previous, heading));
            net = Mathf.DeltaAngle(first, heading);
            previous = heading;
        }
    }

    /// <summary>The bed's net rise from the first to the last sample, and the largest climb after a lower point (both zero or less when it only falls).</summary>
    private static void BedRise(float[] bed, out float net, out float largest)
    {
        net = bed.Length > 1 ? bed[bed.Length - 1] - bed[0] : 0f;
        largest = 0f;
        float lowest = float.MaxValue;
        foreach (float b in bed)
        {
            lowest = Mathf.Min(lowest, b);
            largest = Mathf.Max(largest, b - lowest);
        }
    }

    /// <summary>
    /// A cross-section: the bed, the relief (highest ground in the section above the bed) and, for each side, the distances at which the
    /// ground has risen 10, 50 and 90 percent of that relief. A side that runs off the map before the rise is reached reports its
    /// distance to the edge's last sample (the rise was not reached: the valley is wider than the map allows there).
    /// </summary>
    private static void Section(float[] height, int sizeX, int sizeZ, Vector2 centre, Vector2 across, float bed, out float relief,
        out float[] left, out float[] right)
    {
        float reach = SectionReach * sizeX;
        List<float> a = SectionHeights(height, sizeX, sizeZ, centre, -across, reach);
        List<float> b = SectionHeights(height, sizeX, sizeZ, centre, across, reach);
        float top = Mathf.Max(a.Count > 0 ? a.Max() : bed, b.Count > 0 ? b.Max() : bed);
        relief = top - bed;
        left = new float[Rises.Length];
        right = new float[Rises.Length];
        for (int k = 0; k < Rises.Length; k++)
        {
            left[k] = relief < 0.05f ? float.NaN : RiseAt(a, bed + Rises[k] * relief);
            right[k] = relief < 0.05f ? float.NaN : RiseAt(b, bed + Rises[k] * relief);
        }
        if (relief < 0.05f)
            relief = float.NaN;
    }

    private static List<float> SectionHeights(float[] height, int sizeX, int sizeZ, Vector2 from, Vector2 direction, float reach)
    {
        var values = new List<float>();
        for (float s = 0f; s <= reach; s += Step)
        {
            Vector2 p = from + direction * s;
            if (p.x < 0f || p.y < 0f || p.x > sizeX - 1 || p.y > sizeZ - 1)
                break;
            values.Add(Sample(height, sizeX, sizeZ, p));
        }
        return values;
    }

    private static float RiseAt(List<float> heights, float level)
    {
        for (int i = 0; i < heights.Count; i++)
        {
            if (heights[i] >= level)
                return i * Step;
        }
        return heights.Count > 0 ? (heights.Count - 1) * Step : float.NaN;
    }

    // ------------------------------------------------------------------------------------------------ valley share and seam

    private static void ValleyShares(List<River> rivers, float[] valley, float[] smooth, float[] water, int sizeX, int sizeZ,
        StringBuilder text, List<(string, float)> scalars)
    {
        int n = sizeX * sizeZ;
        int weighted = 0;
        foreach (float w in valley)
            weighted += w >= 0.5f ? 1 : 0;
        // The cells within the 50 percent rise distance of a course (interpolated between its stations).
        var inside = new bool[n];
        foreach (River r in rivers)
        {
            if (r.HalfWidth50 == null || r.HalfWidth50.All(float.IsNaN))
                continue;
            float length = Length(r.Course);
            float walked = 0f;
            for (int i = 0; i < r.Course.Count; i++)
            {
                if (i > 0)
                    walked += Vector2.Distance(r.Course[i - 1], r.Course[i]);
                float half = HalfWidthAt(r.HalfWidth50, length > 0f ? walked / length : 0f);
                int cx = Mathf.RoundToInt(r.Course[i].x), cz = Mathf.RoundToInt(r.Course[i].y);
                int reach = Mathf.CeilToInt(half);
                for (int dz = -reach; dz <= reach; dz++)
                {
                    for (int dx = -reach; dx <= reach; dx++)
                    {
                        int x = cx + dx, z = cz + dz;
                        if (x >= 0 && z >= 0 && x < sizeX && z < sizeZ && dx * dx + dz * dz <= half * half)
                            inside[z * sizeX + x] = true;
                    }
                }
            }
        }
        int risen = inside.Count(b => b);
        text.AppendLine(FormattableString.Invariant(
            $"valley share: {100f * weighted / n:F1}% of the map has a combined world-river-valley relative weight of at least 0.5; {100f * risen / n:F1}% lies inside the 50 percent rise distance"));
        scalars.Add(("valleyShare", 100f * weighted / n));
        scalars.Add(("valleyShare50Rise", 100f * risen / n));

        // The seam: the largest height step between neighbouring dry cells across the valley's outer edge (relative weight 0.2, where
        // the rim begins) against the same step between dry cells well outside the valley.
        var edge = new List<float>();
        var away = new List<float>();
        void Pair(int i, int j)
        {
            if (water[i] > 0f || water[j] > 0f)
                return;
            bool a = valley[i] >= RegionExpectationMath.RimFrom, b = valley[j] >= RegionExpectationMath.RimFrom;
            float step = Mathf.Abs(smooth[i] - smooth[j]);
            if (a != b)
                edge.Add(step);
            else if (!a && valley[i] < RegionExpectationMath.RimFrom * 0.5f && valley[j] < RegionExpectationMath.RimFrom * 0.5f)
                away.Add(step);
        }
        for (int z = 0; z < sizeZ; z++)
        {
            for (int x = 0; x < sizeX; x++)
            {
                int i = z * sizeX + x;
                if (x + 1 < sizeX)
                    Pair(i, i + 1);
                if (z + 1 < sizeZ)
                    Pair(i, i + sizeX);
            }
        }
        float edgeMax = edge.Count > 0 ? edge.Max() : float.NaN, awayMax = away.Count > 0 ? away.Max() : float.NaN;
        float edgeP95 = Percentile(edge, 0.95f), awayP95 = Percentile(away, 0.95f);
        text.AppendLine(FormattableString.Invariant(
            $"seam: height step across the valley's outer edge max {edgeMax:F3} m, p95 {edgeP95:F3} m ({edge.Count} pairs); away from it max {awayMax:F3} m, p95 {awayP95:F3} m ({away.Count} pairs)"));
        scalars.Add(("seamStepMax", edgeMax));
        scalars.Add(("seamStepP95", edgeP95));
        scalars.Add(("awayStepMax", awayMax));
        scalars.Add(("awayStepP95", awayP95));
        scalars.Add(("seamStepRatio", awayMax > 0f ? edgeMax / awayMax : float.NaN));
    }

    private static float HalfWidthAt(float[] perStation, float fraction)
    {
        int count = Stations.Length;
        float before = float.NaN, after = float.NaN;
        int lo = -1, hi = -1;
        for (int s = 0; s < count; s++)
        {
            if (float.IsNaN(perStation[s]))
                continue;
            if (Stations[s] <= fraction)
                lo = s;
            else if (hi < 0)
                hi = s;
        }
        if (lo >= 0) before = perStation[lo];
        if (hi >= 0) after = perStation[hi];
        if (lo < 0) return after;
        if (hi < 0) return before;
        float t = (fraction - Stations[lo]) / (Stations[hi] - Stations[lo]);
        return Mathf.Lerp(before, after, t);
    }

    // ------------------------------------------------------------------------------------------------ delta and edge

    /// <summary>The numbers of the generation log's "Delta report" line (copied as read; none on a map without a river mouth).</summary>
    private static void Delta(StringBuilder text, List<(string, float)> scalars)
    {
        string line = null;
        foreach (LogMessage message in Log.Messages)
        {
            if (message.type == LogMessageType.Message && message.text.Contains("Delta report:"))
                line = message.text;
        }
        if (line == null)
        {
            text.AppendLine("delta: no report");
            return;
        }
        text.AppendLine("delta: " + line.Substring(line.IndexOf("Delta report:", StringComparison.Ordinal) + "Delta report:".Length).Trim());
        scalars.Add(("deltaMouths", First(line, @"mouths (\d+)")));
        scalars.Add(("deltaMainBranches", First(line, @"main branches reaching the sea (\d+)")));
        scalars.Add(("deltaBuiltLandShare", First(line, @"built land \d+ cells \(([\d.]+) % of the map\)")));
        scalars.Add(("deltaLobeSolidity", First(line, @"solidity ([\d.]+)")));
        scalars.Add(("deltaLobeAspect", First(line, @"\(aspect ([\d.]+)\)")));
        scalars.Add(("deltaLedgerClosure", First(line, @"ledger closure ([\d.]+)")));
    }

    /// <summary>
    /// The narrowest point on the widest way by water from each world river to the open sea (issue 418), at the sea cell most of its
    /// water ends in; the case-level number is the narrowest of them. Rivers that meet before the coast share a mouth and read the same.
    /// </summary>
    private static void Mouths(MapComponent_Environment environment, float[] water, int sizeX, int sizeZ, StringBuilder text, List<(string, float)> scalars)
    {
        bool[] sea = environment.PlannedRivers?.WorldExitSea;
        float[] flow = Grid(environment, EnvironmentLayerDefOf.LL_WaterFlow);
        if (sea == null || flow == null)
        {
            text.AppendLine("river mouths: no world river ends in the sea");
            return;
        }
        float[] offshore = GridMath.DistanceTo(i => !sea[i], sizeX, sizeZ);
        float narrowest = float.NaN;
        foreach (WorldRiverWater river in environment.PlannedRivers.WorldDischarge)
        {
            var ends = river.Ends.Where(e => sea[e.cell]).ToList();
            if (ends.Count == 0)
                continue;
            int mouth = ends.OrderByDescending(e => e.water).First().cell;
            float FromMouth(int i) => Vector2.Distance(new Vector2(i % sizeX, i / sizeX), new Vector2(mouth % sizeX, mouth / sizeX));
            float passage = WaterPassage.Widest(i => water[i] > 0f,
                i => flow[i] > 0f && !sea[i] && FromMouth(i) >= MouthInlandFrom && FromMouth(i) <= MouthInlandTo,
                i => sea[i] && offshore[i] > OpenSea && FromMouth(i) < MouthSea, sizeX, sizeZ);
            string entry = river.Entry < 0 ? "rising on the map" : $"entering at ({river.Entry % sizeX},{river.Entry / sizeX})";
            text.AppendLine(FormattableString.Invariant(
                $"river mouth at ({mouth % sizeX},{mouth / sizeX}) of the world river {entry}: narrowest point on the way to the open sea {passage:F1} cells"));
            if (!float.IsNaN(passage) && !(passage >= narrowest))
                narrowest = passage;
        }
        scalars.Add(("mouthPassage", narrowest));
    }

    private static float First(string line, string pattern)
    {
        System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(line, pattern);
        return m.Success && float.TryParse(m.Groups[1].Value, NumberStyles.Float, Inv, out float v) ? v : float.NaN;
    }

    /// <summary>
    /// The outer tenth of the map against the interior: how aligned the slope directions are (1 all the same way, 0 evenly spread) and the
    /// mean drainage area. An edge that shows as a landform makes the outer band differ from the inside.
    /// </summary>
    private static void Edge(MapComponent_Environment environment, int sizeX, int sizeZ, StringBuilder text, List<(string, float)> scalars)
    {
        float[] aspect = Grid(environment, EnvironmentLayerDefOf.LL_Aspect);
        float[] area = Grid(environment, EnvironmentLayerDefOf.LL_DrainageArea);
        if (aspect == null || area == null)
        {
            text.AppendLine("edge: aspect or drainage area layer missing");
            return;
        }
        int band = Mathf.Max(1, Mathf.RoundToInt(0.1f * Mathf.Min(sizeX, sizeZ)));
        double[] sin = new double[2], cos = new double[2], logArea = new double[2];
        int[] count = new int[2];
        for (int z = 0; z < sizeZ; z++)
        {
            for (int x = 0; x < sizeX; x++)
            {
                int i = z * sizeX + x;
                int k = x < band || z < band || x >= sizeX - band || z >= sizeZ - band ? 0 : 1;
                sin[k] += Math.Sin(aspect[i]);
                cos[k] += Math.Cos(aspect[i]);
                logArea[k] += area[i];
                count[k]++;
            }
        }
        float Concentration(int k) => count[k] > 0 ? (float)(Math.Sqrt(sin[k] * sin[k] + cos[k] * cos[k]) / count[k]) : float.NaN;
        float MeanArea(int k) => count[k] > 0 ? (float)(logArea[k] / count[k]) : float.NaN;
        text.AppendLine(FormattableString.Invariant(
            $"edge (outer {band} cells): slope direction concentration edge {Concentration(0):F3} interior {Concentration(1):F3}; mean log10 drainage area edge {MeanArea(0):F3} interior {MeanArea(1):F3}"));
        scalars.Add(("edgeAspectConcentration", Concentration(0)));
        scalars.Add(("interiorAspectConcentration", Concentration(1)));
        scalars.Add(("edgeFlowAccumulation", MeanArea(0)));
        scalars.Add(("interiorFlowAccumulation", MeanArea(1)));
        scalars.Add(("edgeAspectRatio", Concentration(1) > 0f ? Concentration(0) / Concentration(1) : float.NaN));
        scalars.Add(("edgeFlowRatio", MeanArea(1) > 0f ? MeanArea(0) / MeanArea(1) : float.NaN));
    }

    // ------------------------------------------------------------------------------------------------ geometry helpers

    private static string Fmt(Vector2 v) => FormattableString.Invariant($"({v.x:F1},{v.y:F1})");

    private static float Mean(float a, float b) =>
        float.IsNaN(a) ? b : float.IsNaN(b) ? a : 0.5f * (a + b);

    private static float Percentile(List<float> values, float share)
    {
        if (values.Count == 0)
            return float.NaN;
        var sorted = values.OrderBy(v => v).ToList();
        return sorted[Mathf.Min(sorted.Count - 1, (int)(share * sorted.Count))];
    }

    private static float Length(List<Vector2> line)
    {
        float total = 0f;
        for (int i = 1; i < line.Count; i++)
            total += Vector2.Distance(line[i - 1], line[i]);
        return total;
    }

    /// <summary>The part of a polyline inside the map, as points at most <see cref="Step"/> apart.</summary>
    private static List<Vector2> Densify(IReadOnlyList<Vector2> line, int sizeX, int sizeZ)
    {
        var result = new List<Vector2>();
        bool Inside(Vector2 v) => v.x >= 0f && v.y >= 0f && v.x <= sizeX - 1 && v.y <= sizeZ - 1;
        for (int i = 0; i < line.Count; i++)
        {
            Vector2 a = line[Mathf.Max(0, i - 1)], b = line[i];
            float length = Vector2.Distance(a, b);
            int steps = i == 0 ? 1 : Mathf.Max(1, Mathf.CeilToInt(length / Step));
            for (int s = i == 0 ? 0 : 1; s <= steps; s++)
            {
                Vector2 p = i == 0 ? b : Vector2.Lerp(a, b, s / (float)steps);
                if (Inside(p))
                    result.Add(p);
            }
        }
        return result;
    }

    /// <summary>The point where a course crosses the map edge: its first (or last) point inside the map.</summary>
    private static Vector2 Crossing(List<Vector2> leg, int sizeX, int sizeZ, bool atStart)
    {
        List<Vector2> inside = Densify(leg, sizeX, sizeZ);
        return inside.Count == 0 ? Vector2.zero : atStart ? inside[0] : inside[inside.Count - 1];
    }

    private static float DistanceToLine(List<Vector2> line, Vector2 p)
    {
        float best = float.MaxValue;
        foreach (Vector2 q in line)
            best = Mathf.Min(best, (q - p).sqrMagnitude);
        return Mathf.Sqrt(best);
    }

    private static int NearestIndex(List<Vector2> line, Vector2 p)
    {
        int best = 0;
        float bestD = float.MaxValue;
        for (int i = 0; i < line.Count; i++)
        {
            float d = (line[i] - p).sqrMagnitude;
            if (d < bestD)
            {
                bestD = d;
                best = i;
            }
        }
        return best;
    }

    /// <summary>The distance along a course of the point on it nearest to <paramref name="p"/>.</summary>
    private static float AlongCourse(List<Vector2> course, Vector2 p)
    {
        int index = NearestIndex(course, p);
        float along = 0f;
        for (int i = 1; i <= index; i++)
            along += Vector2.Distance(course[i - 1], course[i]);
        return along;
    }

    private static Vector2 PointAlong(List<Vector2> line, float distance, out Vector2 tangent)
    {
        float walked = 0f;
        for (int i = 1; i < line.Count; i++)
        {
            float segment = Vector2.Distance(line[i - 1], line[i]);
            if (walked + segment >= distance || i == line.Count - 1)
            {
                int a = Mathf.Max(0, i - 6), b = Mathf.Min(line.Count - 1, i + 6);
                tangent = (line[b] - line[a]).normalized;
                return segment > 0f ? Vector2.Lerp(line[i - 1], line[i], Mathf.Clamp01((distance - walked) / segment)) : line[i];
            }
            walked += segment;
        }
        tangent = Vector2.right;
        return line[0];
    }

    /// <summary>Points on a polyline every <paramref name="spacing"/> cells of its length (its first point and its last).</summary>
    private static List<Vector2> Resample(List<Vector2> line, float spacing)
    {
        var result = new List<Vector2> { line[0] };
        float carried = 0f;
        for (int i = 1; i < line.Count; i++)
        {
            carried += Vector2.Distance(line[i - 1], line[i]);
            if (carried >= spacing)
            {
                result.Add(line[i]);
                carried = 0f;
            }
        }
        if (carried > 0f)
            result.Add(line[line.Count - 1]);
        return result;
    }

    private static float Sample(float[] values, int sizeX, int sizeZ, Vector2 p)
    {
        float x = Mathf.Clamp(p.x, 0f, sizeX - 1), z = Mathf.Clamp(p.y, 0f, sizeZ - 1);
        int x0 = (int)x, z0 = (int)z, x1 = Mathf.Min(x0 + 1, sizeX - 1), z1 = Mathf.Min(z0 + 1, sizeZ - 1);
        float fx = x - x0, fz = z - z0;
        return Mathf.Lerp(Mathf.Lerp(values[z0 * sizeX + x0], values[z0 * sizeX + x1], fx),
                          Mathf.Lerp(values[z1 * sizeX + x0], values[z1 * sizeX + x1], fx), fz);
    }

    /// <summary>The lowest cell value within <paramref name="radius"/> cells of a point: the bed under a channel's centre line.</summary>
    private static float LowestNear(float[] values, int sizeX, int sizeZ, Vector2 p, float radius)
    {
        float lowest = float.MaxValue;
        int cx = Mathf.RoundToInt(p.x), cz = Mathf.RoundToInt(p.y), reach = Mathf.CeilToInt(radius);
        for (int dz = -reach; dz <= reach; dz++)
        {
            for (int dx = -reach; dx <= reach; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if (x >= 0 && z >= 0 && x < sizeX && z < sizeZ && dx * dx + dz * dz <= radius * radius)
                    lowest = Mathf.Min(lowest, values[z * sizeX + x]);
            }
        }
        return lowest == float.MaxValue ? Sample(values, sizeX, sizeZ, p) : lowest;
    }
}
