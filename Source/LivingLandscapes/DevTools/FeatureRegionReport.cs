using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using LivingLandscapes.Environment;
using LivingLandscapes.Geology;
using LivingLandscapes.Overlay;
using UnityEngine;
using Verse;

namespace LivingLandscapes.DevTools;

/// <summary>
/// The feature regions' lines of an export's summary: the self-check and one line per region with the share of the map it
/// covers. With -ll-export-raw, also each region's relative weight per cell (Region_n.f32), whether or not another region
/// is stronger there.
/// </summary>
public static class FeatureRegionReport
{
    public static void Append(Map map, StringBuilder summary)
    {
        // An earlier export of a map with more regions would leave files that belong to no line below.
        foreach (string old in Directory.GetFiles(LayerImageExporter.Folder, "Region_*.f32"))
            File.Delete(old);
        PlannedRegions regions = map.GetComponent<MapComponent_Environment>()?.PlannedRegions;
        if (regions == null)
        {
            summary.AppendLine("feature regions: regions are only known on a freshly generated map");
            return;
        }
        summary.AppendLine(FormattableString.Invariant(
            $"feature regions self-check: {(regions.SelfCheckOk ? "ok" : "FAIL")} (max diff {regions.SelfCheckDiff:G3})"));
        bool raw = GenCommandLine.CommandLineArgPassed("ll-export-raw");
        foreach (PlannedRegion row in regions.Table)
        {
            float[] weights = regions.RelativeWeights(row);
            int core = 0, rim = 0;
            foreach (float w in weights)
            {
                if (w >= RegionExpectationMath.CoreFrom)
                    core++;
                else if (w >= RegionExpectationMath.RimFrom)
                    rim++;
            }
            FeatureRegion r = row.region;
            string colour = ColorUtility.ToHtmlStringRGB(FeatureTypeColours.Of(r.type)).ToLowerInvariant();
            summary.AppendLine(FormattableString.Invariant(
                $"feature region {row.number} {r.type.defName} ({r.kind}, dir ({r.direction.x:F3},{r.direction.y:F3}), offset {r.offset:F3}, size {r.size:F3}, edge {r.edge:F3}, extra relief {r.extraRelief:F1} m): ") +
                FormattableString.Invariant(
                    $"core {100f * core / weights.Length:F1}% of map, rim {100f * rim / weights.Length:F1}%, peak weight {row.peak:F3}, colour #{colour}"));
            if (raw)
                LayerImageExporter.ExportRaw(weights, Path.Combine(LayerImageExporter.Folder, $"Region_{row.number}.f32"));
        }
        AppendExpectations(map, regions, summary);
    }

    /// <summary>
    /// Per region (a type that follows the world rivers: all its regions together), its zones and what each measure that
    /// applies to its causes reads on the finished ground. Every line says "report": the game holds no pass limits,
    /// tools/check-battery.py judges against tools/test-expectations.json.
    /// </summary>
    private static void AppendExpectations(Map map, PlannedRegions regions, StringBuilder summary)
    {
        MapComponent_Environment environment = map.GetComponent<MapComponent_Environment>();
        if (!environment.TryGetGrid(EnvironmentLayerDefOf.LL_Landform, out EnvironmentGrid landform)
            || !environment.TryGetGrid(EnvironmentLayerDefOf.LL_SurfaceWater, out EnvironmentGrid water))
            return;
        float[] height = landform.ToArray();
        float[] slope = environment.TryGetGrid(EnvironmentLayerDefOf.LL_Slope, out EnvironmentGrid s) ? s.ToArray() : null;
        float[] rock = environment.TryGetGrid(EnvironmentLayerDefOf.LL_Erodibility, out EnvironmentGrid k) ? k.ToArray() : null;
        float[] deposit = regions.LooseGroundOn && environment.TryGetGrid(EnvironmentLayerDefOf.LL_Deposition, out EnvironmentGrid d)
            ? d.ToArray()
            : null;
        // The land's own relief: water cells hold the water's depth, not the landform (as the "dry ground" line).
        bool Dry(int i) => water[i] <= 0f;
        float relief = RegionExpectationMath.Range(height, Dry);
        int sizeX = map.Size.x, sizeZ = map.Size.z;

        foreach (List<PlannedRegion> group in Groups(regions))
        {
            PlannedRegion head = group[0];
            FeatureTypeDef type = head.region.type;
            var weight = new float[sizeX * sizeZ];
            foreach (PlannedRegion row in group)
                Strongest(weight, regions.RelativeWeights(row));
            // Other instances of the same feature are not "outside" this one.
            float[] others = null;
            foreach (PlannedRegion row in regions.Table.Where(r => r.region.type == type && !group.Contains(r)))
                Strongest(others ??= new float[sizeX * sizeZ], regions.RelativeWeights(row));
            float reach = group.Max(r => r.region.size) * sizeX;
            RegionZone[] zones = RegionExpectationMath.Zones(weight, others, sizeX, sizeZ, reach);
            string name = $"{head.number} {type.defName}";
            summary.AppendLine(FormattableString.Invariant(
                $"region zones {name}: regions {string.Join(",", group.Select(r => r.number))}, reach {reach:F2} cells, core {zones.Count(z => z == RegionZone.Core)}, rim {zones.Count(z => z == RegionZone.Rim)}, outside {zones.Count(z => z == RegionZone.Outside)} cells"));

            float upliftContrast = head.region.contributions.Where(c => c.condition == Condition.Uplift).Sum(c => c.inside - c.outside);
            float rockFactor = head.region.contributions.Where(c => c.condition == Condition.RockArrangement)
                .Aggregate(1f, (product, c) => product * c.inside);
            int intended = Math.Sign(upliftContrast);
            float Zone(float[] values, RegionZone zone, Func<int, bool> include) => RegionExpectationMath.Mean(values, zones, zone, include);

            if (intended != 0 && type.Measured(CriterionCheck.Uplift))
            {
                float core = Zone(height, RegionZone.Core, Dry), outside = Zone(height, RegionZone.Outside, Dry);
                Line(summary, name, "uplift", RegionExpectationMath.UpliftContrast(core, outside, relief, intended), FormattableString.Invariant(
                    $"wants {(intended > 0 ? "higher" : "lower")} inside; core {core:F2} m, outside {outside:F2} m, map relief {relief:F2} m"));
            }
            if (intended != 0 && slope != null && type.Measured(CriterionCheck.ReliefSlope))
            {
                float within = RegionExpectationMath.MeanWithin(slope, zones, Dry), outside = Zone(slope, RegionZone.Outside, Dry);
                Line(summary, name, "reliefSlope", RegionExpectationMath.ReliefSlopeRatio(within, outside), FormattableString.Invariant(
                    $"slope core and rim {within:F3}, outside {outside:F3}"));
            }
            bool Bare(int i) => Dry(i) && (deposit == null || deposit[i] <= 0f);
            if (rockFactor != 1f && rock != null && type.Measured(CriterionCheck.RockContrast))
            {
                float inner = Zone(rock, RegionZone.Core, Bare), around = Zone(rock, RegionZone.Outside, Bare);
                Line(summary, name, "rockContrast", RegionExpectationMath.RockContrast(inner, around), FormattableString.Invariant(
                    $"wants {(rockFactor < 1f ? "below" : "above")} 1; bare rock erodibility core {inner:F3}, outside {around:F3}"));
            }
            if ((intended != 0 || rockFactor != 1f) && slope != null && type.Measured(CriterionCheck.RimSlope))
            {
                float core = Zone(slope, RegionZone.Core, Dry), rim = Zone(slope, RegionZone.Rim, Dry), outside = Zone(slope, RegionZone.Outside, Dry);
                string note = FormattableString.Invariant($"slope core {core:F3}, rim {rim:F3}, outside {outside:F3}");
                if (rock != null)
                {
                    float inner = Zone(rock, RegionZone.Core, Bare), around = Zone(rock, RegionZone.Outside, Bare);
                    note += FormattableString.Invariant(
                        $"; rock erodibility core {inner:F3}, outside {around:F3} (region factor {rockFactor:F2})");
                }
                Line(summary, name, "rimSlope", RegionExpectationMath.RimSlopeRatio(core, rim, outside), note);
            }
            if (type.shape.placement == Placement.AlongWorldRivers && type.Measured(CriterionCheck.PathShare))
            {
                // Every leg of every world river, from each entry to the exit: the course the map's drainage is bound to. Not
                // the built channel flagged WorldRiver, which can turn up a rain-fed side stream at a junction. If the drainage
                // is ever not bound to this course, measure the built river instead.
                IEnumerable<IReadOnlyList<Vector2>> courses = environment.PlannedWorldCourses
                                                              ?? Enumerable.Empty<IReadOnlyList<Vector2>>();
                float share = RegionExpectationMath.PathShare(courses,
                    v => group.Max(r => regions.RelativeWeightAt(r, v)), sizeX, sizeZ);
                Line(summary, name, "pathShare", share, "share of the world rivers' courses on the map, every leg, inside the half-strength edge");
            }
            // The cause itself is checked outside the game, from the erosion model's exported uplift.
            if (intended != 0 && type.Measured(CriterionCheck.Cause))
                Line(summary, name, "cause", intended, "sign the model's uplift inside minus outside should have");
        }
    }

    /// <summary>The regions measured together: each alone, except a type laid along the world rivers (one per river).</summary>
    internal static IEnumerable<List<PlannedRegion>> Groups(PlannedRegions regions) => regions.Table
        .GroupBy(r => r.region.type.shape.placement == Placement.AlongWorldRivers ? (object)r.region.type : r)
        .Select(g => g.ToList());

    private static void Strongest(float[] into, float[] weights)
    {
        for (int i = 0; i < into.Length; i++)
            into[i] = Mathf.Max(into[i], weights[i]);
    }

    private static void Line(StringBuilder summary, string region, string measure, float value, string note)
    {
        string shown = float.IsNaN(value) ? "n/a" : value.ToString("+0.000;-0.000;0.000", CultureInfo.InvariantCulture);
        summary.AppendLine($"region expectation {region}: report {measure} {shown} (limit none) {note}");
    }
}
