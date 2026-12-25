using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace LivingLandscapes.Geology;

/// <summary>One region of a feature type, placed on one map: its shape resolved to a direction and origin, and what it contributes.</summary>
public class FeatureRegion : RegionShape
{
    public FeatureTypeDef type;

    /// <summary>Metres its type's draw added to the map's relief (the draw is shared by all the regions it laid).</summary>
    public float extraRelief;

    public List<FeatureContribution> contributions = new List<FeatureContribution>();
}

/// <summary>
/// The feature regions of one map, planned before terrain (FEATURE-REGIONS.md, phase 1): every feature type whose anchor the
/// tile has, placed in a fixed order (tile mutators, the world river, the water regime's centre feature, the plains choice),
/// with its requirements checked first. <see cref="Fields"/> lays them on the erosion model's grid as condition contributions.
/// </summary>
public class FeaturePlan
{
    private readonly List<FeatureRegion> regions = new List<FeatureRegion>();
    private readonly Perlin warpX;
    private readonly Perlin warpZ;

    /// <summary>The plains feature this map got, or null.</summary>
    public FeatureTypeDef PlainsFeature { get; }

    /// <summary>Metres the features add to the map's relief (0 without any, and with <see cref="FeatureSwitches.On"/> off).</summary>
    public float ExtraRelief { get; }

    /// <summary>
    /// Metres the planned features would add, whether or not they act. The rock beds are built for this height, so a
    /// test switch that turns a feature off leaves the beds, and every random number drawn after them, as they were.
    /// </summary>
    public float PlannedExtraRelief { get; }

    public IReadOnlyList<FeatureRegion> Regions => regions;

    /// <summary>
    /// The world rivers' grown centre lines (map-width fractions from the map centre, one piece per course), on which every
    /// region placed along world rivers is laid as one bending band (design PHASE2-DESIGN.md 4.2). Null on a tile with no river.
    /// </summary>
    private readonly List<List<Vector2>> worldCourse;

    /// <param name="water">The water regime: its basin or knob at the river centre is a region (W5, <see cref="WaterFeatureMath"/>).</param>
    /// <param name="settings">The generation settings: the river's depth and the world tile's size place a delta. Null lays no delta.</param>
    /// <param name="worldCourse">The world rivers' bent centre lines (see <see cref="worldCourse"/>), or null on a tile with no river.</param>
    public FeaturePlan(Map map, WorldContext world, WaterRegimeDef water = null, GeologyGenerationExtension settings = null,
        List<List<Vector2>> worldCourse = null)
    {
        this.worldCourse = worldCourse;
        warpX = new Perlin(4.0, 2.0, 0.5, 3, Rand.Int, QualityMode.Medium);
        warpZ = new Perlin(4.0, 2.0, 0.5, 3, Rand.Int, QualityMode.Medium);
        WorldFacts facts = FactsOf(map, world);
        List<FeatureTypeDef> all = DefDatabase<FeatureTypeDef>.AllDefsListForReading;
        float extraRelief = 0f;

        // Tile mutators, in the tile's order: one region per mutator a type is anchored on.
        foreach (TileMutatorDef mutator in map.TileInfo.Mutators)
        {
            foreach (FeatureTypeDef type in FeatureTypeDef.For(mutator))
            {
                if (Formed(type, facts, $"mutator {mutator.defName}"))
                    extraRelief += Lay(type, world, map);
            }
        }
        // The world river: types laid once when the tile has one.
        if (world.HasRiver)
        {
            foreach (FeatureTypeDef type in all.Where(d => d.anchor.kind == AnchorKind.WorldRiver))
            {
                if (Formed(type, facts, "the world river"))
                    extraRelief += Lay(type, world, map);
            }
        }
        // The water regime's basin or knob at the river centre: its size and contributions come from the regime (P23, P2).
        if (water != null && world.HasRiver && (water.basinUpliftDrop > 0f || water.knobErodibility < 1f))
        {
            foreach (FeatureTypeDef type in all.Where(d => d.anchor.kind == AnchorKind.WaterRegimeCentre))
            {
                if (Formed(type, facts, $"water regime {water.defName}"))
                    LayRegimeCentre(type, world, map, water);
            }
        }
        // Low country gets its rock from one plains feature: remnant hills, an escarpment or river bluffs.
        FeatureTypeDef plains = ChoosePlains(all, facts, out bool discard);
        float plainsRelief = 0f;
        if (plains != null)
        {
            int first = regions.Count;
            plainsRelief = Lay(plains, world, map);
            // -ll-plains=off: laid and then thrown away, so the same random numbers are drawn as with it.
            if (discard)
                regions.RemoveRange(first, regions.Count - first);
        }
        // Where the world river meets the sea: the delta (issue #274). Laid last, so every region that raises
        // the ground, the plains feature's too, is there to bound it.
        if (world.HasRiver && world.Mouth.Present && settings != null)
        {
            foreach (FeatureTypeDef type in all.Where(d => d.anchor.kind == AnchorKind.RiverMouth))
            {
                if (Formed(type, facts, "the river mouth"))
                    LayRiverMouth(type, world, map, settings);
            }
        }
        PlannedExtraRelief = extraRelief + plainsRelief;
        PlainsFeature = discard || !FeatureSwitches.On ? null : plains;
        ExtraRelief = FeatureSwitches.On ? extraRelief + (discard ? 0f : plainsRelief) : 0f;
    }

    public bool Any => regions.Count > 0;

    /// <summary>The world facts the requirements read.</summary>
    private static WorldFacts FactsOf(Map map, WorldContext world) => new WorldFacts
    {
        hasRiver = world.HasRiver,
        hasCoast = world.SeaDirection != Vector2.zero,
        hasSlope = world.Downhill != Vector2.zero,
        hilliness = world.Hilliness.ToString(),
        rocks = FeatureSwitches.RocksOf(map).Select(r => (r.defName, RockProperties.Of(r).solubility)).ToList(),
    };

    /// <summary>Whether an anchored type's requirements hold; if not, the log says why and the feature is not formed.</summary>
    private static bool Formed(FeatureTypeDef type, WorldFacts facts, string anchor)
    {
        List<string> unmet = FeatureRequirements.Unmet(type.requirements, facts);
        if (unmet.Count == 0)
            return true;
        Log.Message($"[LivingLandscapes] Feature {type.defName} (called by {anchor}) is not formed on this map: {string.Join("; ", unmet)}.");
        return false;
    }

    /// <summary>
    /// The plains feature for a map, drawn by weight among those whose requirements hold; null if none does. Test runs:
    /// "-ll-plains=off" asks for it to be thrown away (<paramref name="discard"/>) and "-ll-plains=&lt;defName&gt;" picks
    /// that one instead, if its requirements hold. Both still draw by weight, so no later random number moves.
    /// </summary>
    private static FeatureTypeDef ChoosePlains(List<FeatureTypeDef> all, WorldFacts facts, out bool discard)
    {
        List<FeatureTypeDef> fitting = all.Where(d => d.anchor.kind == AnchorKind.PlainsChoice && FeatureRequirements.Unmet(d.requirements, facts).Count == 0).ToList();
        FeatureTypeDef drawn = fitting.Count == 0 ? null : fitting.RandomElementByWeight(d => d.anchor.weight);
        discard = false;
        if (!GenCommandLine.TryGetCommandLineArg("ll-plains", out string mode))
            return drawn;
        if (mode == "off")
        {
            discard = true;
            return drawn;
        }
        FeatureTypeDef forced = all.Find(d => d.anchor.kind == AnchorKind.PlainsChoice && d.defName == mode);
        if (forced == null)
        {
            Log.Error($"[LivingLandscapes] -ll-plains: no plains feature named {mode}.");
            return drawn;
        }
        return Formed(forced, facts, "-ll-plains") ? forced : null;
    }

    /// <summary>Lays a type's regions on this map; returns the metres it adds to the relief.</summary>
    private float Lay(FeatureTypeDef type, WorldContext world, Map map)
    {
        FeatureScale scale = type.ScaleFor(world.Hilliness);
        FloatRange reliefRange = scale?.extraRelief ?? type.extraRelief;
        float extra = FeatureShape.IsSet(reliefRange) ? reliefRange.RandomInRange : 0f;
        int first = regions.Count;
        FeatureShape s = type.shape;
        switch (s.placement)
        {
            case Placement.AlongWorldRivers:
            {
                // One bending band over every course, so where courses meet or run close the weight is the strongest, not the sum.
                FeatureRegion template = Draw(type, scale, world, map);
                if (worldCourse != null && worldCourse.Count > 0)
                    regions.Add(Banded(template, worldCourse));
                else
                    Log.Warning($"[LivingLandscapes] {type.defName} is placed along world rivers, but this map has no world river course; not laid.");
                break;
            }
            case Placement.RiverCentre:
                regions.Add(Placed(Draw(type, scale, world, map), Vector2.zero, world.RiverCentre));
                break;
            default:
            {
                // A chosen feature lays several instances, each its own way; an anchored one lays one.
                int n = type.anchor.kind == AnchorKind.PlainsChoice ? (scale?.count ?? type.count).RandomInRange : 1;
                for (int k = 0; k < n; k++)
                {
                    FeatureRegion region = Draw(type, scale, world, map);
                    region.direction = Direction(s.orientation, world);
                    regions.Add(region);
                }
                break;
            }
        }
        for (int r = first; r < regions.Count; r++)
            regions[r].extraRelief = extra;
        return extra;
    }

    /// <summary>The water regime's basin or knob: a region at the river centre sized and valued from the regime (W5).</summary>
    private void LayRegimeCentre(FeatureTypeDef type, WorldContext world, Map map, WaterRegimeDef water)
    {
        float aspect = Mathf.Max(map.Size.x, map.Size.z) / (float)map.Size.x;
        FeatureTypeDef valley = world.HasRiver ? FeatureTypeDefOf.LL_WorldRiverValley : null;
        var disk = WaterFeatureMath.Disk(water.centreRadiusShare * aspect, water.basinUpliftDrop, water.knobErodibility,
            valley != null ? valley.shape.size : float.PositiveInfinity);
        regions.Add(new FeatureRegion
        {
            type = type, kind = type.shape.kind, side = type.shape.side, direction = Vector2.zero, origin = world.RiverCentre,
            size = disk.size, edge = disk.edge, warp = disk.warp,
            contributions =
            {
                new FeatureContribution { condition = Condition.Uplift, inside = disk.upliftInside },
                new FeatureContribution { condition = Condition.RockArrangement, inside = disk.erodibility },
            },
        });
    }

    /// <summary>
    /// A delta (issue #274, owner decision 2026-12-17, option A): the low ground the world river opens onto, from its apex to the
    /// coast, as far as the lobes the river lays from its apex reach (<see cref="DeltaRegionMath.LobeReach"/>). The apex is where the river leaves the high ground that holds it in (a river cannot divide between walls); with no
    /// such ground it is where the river's way enters the map. The region is a front across the river there, facing the sea, kept
    /// where the ground is low (the regions' uplift, graded over the coastal plain as the model grades it, below half), where it
    /// is land, and <see cref="DeltaRegionMath.EdgeMarginCells"/> inside the map's edges. The backwater law's apex
    /// (<see cref="Principles.Backwater.AvulsionNodeDistance"/>) is reported, not used, until the world map's river slopes are
    /// real (then the apex is the law's, pushed out of confinement).
    /// </summary>
    private void LayRiverMouth(FeatureTypeDef type, WorldContext world, Map map, GeologyGenerationExtension p)
    {
        int sizeX = map.Size.x, sizeZ = map.Size.z;
        if (!RiverExitFacts.TryExpected(map, out bool endsInSea, out _, out _, out _, out _) || !endsInSea)
        {
            Log.Message($"[LivingLandscapes] Feature {type.defName} is not formed on this map: the world's facts send the river on to another tile, not into the sea.");
            return;
        }
        if (!Coastline.TryOffshore(map, out System.Func<float, float, float> offshore))
        {
            Log.Message($"[LivingLandscapes] Feature {type.defName} is not formed on this map: the tile has no coast to find the shore on.");
            return;
        }
        float Offshore(Vector2 f) => offshore(f.x * sizeX + sizeX * 0.5f, f.y * sizeX + sizeZ * 0.5f);
        Vector2 exit = world.RiverExit.normalized;
        if (!DeltaRegionMath.TryShore(world.RiverCentre, exit, sizeX, f => Offshore(f) > 0f, out Vector2 shore))
        {
            Log.Message($"[LivingLandscapes] Feature {type.defName} is not formed on this map: the river's way out does not reach the sea.");
            return;
        }
        // The regions already laid that change uplift, graded as the erosion model grades them (CoastMath.PlainUplift): ground
        // at base level keeps none of its uplift at the shore and all of it a coastal plain's width inland, so a river's bluffs
        // end where the plain begins. What stays raised is what holds the river in.
        List<FeatureRegion> raisers = regions.Where(r => r.contributions.Any(c => c.condition == Condition.Uplift)).ToList();
        const int step = 2;
        int gx = 3 * sizeX / step, gz = 3 * sizeZ / step;
        float CellX(int i) => -sizeX + i * step;
        float CellZ(int j) => -sizeZ + j * step;
        float[] fromSea = GridMath.DistanceTo(k => offshore(CellX(k % gx), CellZ(k / gx)) > 0f, gx, gz);
        float plainWidth = p.coast.PlainWidthFor(world.Hilliness);
        float CellsFromSea(Vector2 f)
        {
            int i = Mathf.Clamp(Mathf.RoundToInt((f.x * sizeX + sizeX * 0.5f + sizeX) / step), 0, gx - 1);
            int j = Mathf.Clamp(Mathf.RoundToInt((f.y * sizeX + sizeZ * 0.5f + sizeZ) / step), 0, gz - 1);
            return fromSea[j * gx + i] * step;
        }
        float Grade(Vector2 f) => CoastMath.PlainUplift(CellsFromSea(f), plainWidth);
        float HighGround(Vector2 at, Vector2 warp) => Mathf.Clamp01(Raised(raisers, at, warp) * Grade(at));
        float halfZ = sizeZ * 0.5f / sizeX;
        bool OnMap(Vector2 f) => Mathf.Abs(f.x) <= 0.5f && Mathf.Abs(f.y) <= halfZ;
        Vector2 upstream = world.RiverInflows.Count > 0 ? world.RiverInflows[0].From.normalized : -exit;
        // Up the river along its bent course where the tile has one (its bluffs follow the bends), else straight.
        List<Vector2> way = DeltaRegionMath.UpTheCourse(shore, worldCourse);
        Vector2 BackAlong(float s) => way != null ? DeltaRegionMath.Along(way, s) : DeltaRegionMath.BackAlong(world.RiverCentre, upstream, shore, s);
        float apexDistance = DeltaRegionMath.ConfinementExit(BackAlong, sizeX, OnMap,
            f => HighGround(f, WarpAt(f)) >= FeatureShapeMath.HalfStrength, out bool confined, out bool reachesMap);
        if (!reachesMap)
        {
            Log.Message($"[LivingLandscapes] Feature {type.defName} is not formed on this map: the river's way to the sea does not cross the map.");
            return;
        }
        // Option 3 (owner, 2026-12-23): where nothing hems the river in, the apex is where it comes onto the low coastal plain the
        // game makes (CoastMath: the plain's width from the sea), not where it enters the map.
        bool onPlainEdge = false;
        float highGroundDistance = apexDistance;
        bool plainEdgeOnMap = DeltaRegionMath.FirstAlong(BackAlong, sizeX, OnMap, f => CellsFromSea(f) >= plainWidth, out float plainEdge);
        if (!confined && plainEdgeOnMap)
        {
            apexDistance = plainEdge;
            onPlainEdge = true;
        }
        Vector2 apex = BackAlong(apexDistance);
        Vector2 below = BackAlong(Mathf.Max(0f, apexDistance - 1f / sizeX));
        Vector2 seaward = (apexDistance > 0f ? below - apex : exit).normalized;

        // The backwater law's apex, reported for comparison: the river's depth where it leaves (from its world width, as the
        // channels compute it) over the world slope, as a share of the backwater length drawn in the law's range.
        float discharge = Principles.HydraulicGeometry.DischargeForWidthFloat(p.network.worldRiverWidth.Evaluate(world.RiverExitWidth),
            p.terrainChannels.widthPerSqrtDischarge);
        float depth = p.terrainChannels.depthPerDischarge
            * (float)Principles.HydraulicGeometry.Depth(Mathf.Max(discharge, 0f), depthCoefficient: 1.0, p.terrainChannels.depthExponent);
        Rand.PushState(Gen.HashCombineInt(Gen.HashCombineInt(Find.World.info.Seed, map.Tile.tileId), type.shortHash));
        float nodeFraction = Rand.Range(DeltaRegionMath.NodeFractionMin, DeltaRegionMath.NodeFractionMax);
        Rand.PopState();
        float backwater = DeltaRegionMath.BackwaterLengthMetres(depth, world.RegionalGradient);
        float lawApex = DeltaRegionMath.ApexDistance(backwater, nodeFraction, p.tileSpacingMetres);

        float margin = DeltaRegionMath.EdgeMarginCells / sizeX;
        // The lobes the river lays from its apex each run to the sea, none longer than the law's longest: the delta is the
        // land a lobe crosses, so it widens from the apex to the coast.
        float apexToShore = Mathf.Max((shore - apex).magnitude, 1f / sizeX);
        float edge = type.shape.edge;
        float[] rays = DeltaRegionMath.SeaAlongRays(apex, sizeX, DeltaRegionMath.NodeFractionMax * apexToShore + edge,
            f => Offshore(f) > 0f);
        // Read with the region's share of the domain warp, as every region's outline is, so its sides are not ruled lines.
        float Lobe(Vector2 at, Vector2 warp) => DeltaRegionMath.LobeReach(rays, apex, at + warp * type.shape.warp, apexToShore, edge);
        // The fan's reach round its apex (the longest lobe), so its back is the lobes' own end, not a line across the land; the
        // map's edges are kept out by the margin and faded in over the region's soft edge.
        float InsideEdges(Vector2 at, Vector2 warp)
        {
            Vector2 w = at + warp * type.shape.warp;
            return Mathf.Clamp01(((0.5f - margin) - Mathf.Abs(w.x)) / edge) * Mathf.Clamp01(((halfZ - margin) - Mathf.Abs(w.y)) / edge)
                * (OnMap(at) ? 1f : 0f);
        }
        var delta = new FeatureRegion
        {
            type = type, kind = ShapeKind.Area, origin = apex, direction = seaward,
            size = DeltaRegionMath.NodeFractionMax * apexToShore, edge = edge, warp = type.shape.warp, contributions = type.contributions,
            mask = (at, warp) => Lobe(at, warp) * (1f - HighGround(at, warp)) * (Offshore(at) > 0f ? 0f : 1f) * InsideEdges(at, warp),
        };
        // Below the apex the river no longer runs in its valley between bluffs: it spreads over the delta's low ground (and the
        // sea in front of it). The regions laid along the world rivers give way there; the high ground beside them stays.
        float Below(Vector2 at, Vector2 warp) => delta.WeightAt(at + warp * delta.warp - delta.origin) * Lobe(at, warp) * (1f - HighGround(at, warp));
        foreach (FeatureRegion along in regions.Where(r => r.type.shape.placement == Placement.AlongWorldRivers))
            along.reach = (at, warp) => 1f - Below(at, warp);
        regions.Add(delta);
        // Measurement only (issue #274, the apex decision): the fan each candidate apex would give, in map cells at half strength.
        int FanCells(float distance)
        {
            Vector2 a = BackAlong(distance);
            float toShore = Mathf.Max((shore - a).magnitude, 1f / sizeX);
            float[] r = DeltaRegionMath.SeaAlongRays(a, sizeX, DeltaRegionMath.NodeFractionMax * toShore + edge, f => Offshore(f) > 0f);
            int cells = 0;
            for (int z = 0; z < sizeZ; z++)
            {
                for (int x = 0; x < sizeX; x++)
                {
                    var at = new Vector2((x + 0.5f - sizeX * 0.5f) / sizeX, (z + 0.5f - sizeZ * 0.5f) / sizeX);
                    Vector2 warp = WarpAt(at);
                    float m = DeltaRegionMath.LobeReach(r, a, at + warp * type.shape.warp, toShore, edge) * (1f - HighGround(at, warp))
                        * (Offshore(at) > 0f ? 0f : 1f) * InsideEdges(at, warp);
                    if (m >= FeatureShapeMath.HalfStrength)
                        cells++;
                }
            }
            return cells;
        }
        int landCells = 0;
        for (int z = 0; z < sizeZ; z++)
        {
            for (int x = 0; x < sizeX; x++)
            {
                if (offshore(x + 0.5f, z + 0.5f) <= 0f)
                    landCells++;
            }
        }
        Log.Message(System.FormattableString.Invariant(
            $"[LivingLandscapes] Delta apex candidates (cells up the river from the shore; fan cells at half strength; map land {landCells} cells): high-ground rule {highGroundDistance * sizeX:F0} ({(confined ? "confined" : "map entry")}), fan {FanCells(highGroundDistance)}; coastal plain edge {(plainEdgeOnMap ? (plainEdge * sizeX).ToString("F0", System.Globalization.CultureInfo.InvariantCulture) : "off the map")} (plain width {plainWidth:F0}), fan {(plainEdgeOnMap ? FanCells(plainEdge) : -1)}; backwater law {lawApex * sizeX:F0} (depth {depth:F2} m, slope {world.RegionalGradient:0.000000}, exit width class {world.RiverExitWidth:F1}), fan {FanCells(lawApex)}; used {apexDistance * sizeX:F0}."));
        Log.Message(System.FormattableString.Invariant(
            $"[LivingLandscapes] Delta region: apex {apexDistance * sizeX:F0} cells up the river from the shore, {(confined ? "where it leaves the high ground that holds it in" : onPlainEdge ? $"where it comes onto the coastal plain ({plainWidth:F0} cells from the sea; no high ground holds it in)" : "where it enters the map (no high ground holds it in, and the coastal plain reaches the map's edge)")}; {raisers.Count} regions raise or lower the ground. Backwater law (not used until world slopes are real): river depth {depth:F2} m, world slope {world.RegionalGradient:0.00000}, backwater length {backwater / 1000f:F1} km, apex at {nodeFraction:F2} of it = {lawApex * sizeX:F0} cells."));
    }

    /// <summary>
    /// How much the regions raise the ground at a map fraction (with the domain warp there): the sum of their uplift
    /// contributions, each weighted as <see cref="ConditionFields"/> lays it (inside x weight + outside x (1 - weight)), before a
    /// delta takes over from any of them (their reach is not applied: the delta is found from them). Below 0 where they lower it.
    /// </summary>
    private static float Raised(IReadOnlyList<FeatureRegion> regions, Vector2 at, Vector2 warp)
    {
        float raised = 0f;
        foreach (FeatureRegion r in regions)
        {
            float w = -1f;
            foreach (FeatureContribution c in r.contributions)
            {
                if (c.condition != Condition.Uplift)
                    continue;
                if (w < 0f)
                    w = FeatureShapeMath.WarpedWeight(r, at, warp, withReach: false);
                raised += c.inside * w + c.outside * (1f - w);
            }
        }
        return raised;
    }

    /// <summary>
    /// With the world river's band: the regime's basin or knob sized again from the valley's half-strength half-width at the
    /// meeting (<paramref name="valleySize"/>, map-width fractions) instead of the valley type's one size (design 5.1).
    /// </summary>
    public void ResizeRegimeCentre(Map map, WaterRegimeDef water, float valleySize)
    {
        if (water == null)
            return;
        float aspect = Mathf.Max(map.Size.x, map.Size.z) / (float)map.Size.x;
        foreach (FeatureRegion region in regions.Where(r => r.type.anchor.kind == AnchorKind.WaterRegimeCentre))
        {
            var disk = WaterFeatureMath.Disk(water.centreRadiusShare * aspect, water.basinUpliftDrop, water.knobErodibility, valleySize);
            region.size = disk.size;
            region.edge = disk.edge;
            region.warp = disk.warp;
        }
    }

    /// <summary>One instance of a type's shape, its ranges drawn (offset first, then size scaled for the tile's hilliness).</summary>
    private static FeatureRegion Draw(FeatureTypeDef type, FeatureScale scale, WorldContext world, Map map)
    {
        FeatureShape s = type.shape;
        float offset = FeatureShape.IsSet(s.offsetRange) ? s.offsetRange.RandomInRange : s.offset;
        float size = (FeatureShape.IsSet(s.sizeRange) ? s.sizeRange.RandomInRange : s.size) * (scale?.sizeFactor ?? 1f);
        var region = new FeatureRegion
        {
            type = type, kind = s.kind, side = s.side, offset = offset, size = size, edge = s.edge, warp = s.warp, radius = s.radius,
            contributions = type.contributions,
        };
        if (s.kind == ShapeKind.Scatter)
            region.points = ScatterPoints(type, s, map);
        return region;
    }

    /// <summary>
    /// A scatter's points, uniformly within its radius, drawn in their own random state (seeded by the world, the tile and the
    /// type) so the rest of the map's draws do not shift.
    /// </summary>
    private static List<Vector2> ScatterPoints(FeatureTypeDef type, FeatureShape s, Map map)
    {
        Rand.PushState(Gen.HashCombineInt(Gen.HashCombineInt(Find.World.info.Seed, map.Tile.tileId), type.shortHash));
        int n = s.points.RandomInRange;
        var points = new List<Vector2>(n);
        for (int i = 0; i < n; i++)
        {
            float angle = Rand.Range(0f, 2f * Mathf.PI), r = s.radius * Mathf.Sqrt(Rand.Value);
            points.Add(new Vector2(Mathf.Cos(angle) * r, Mathf.Sin(angle) * r));
        }
        Rand.PopState();
        return points;
    }

    /// <summary>A region laid as one bending band along the world rivers' courses, the template's size and edge at every vertex.</summary>
    private static FeatureRegion Banded(FeatureRegion template, List<List<Vector2>> course)
    {
        var region = new FeatureRegion
        {
            type = template.type, kind = ShapeKind.Polyline, side = template.side, direction = Vector2.zero, origin = Vector2.zero,
            offset = 0f, size = template.size, edge = template.edge, warp = 0f, radius = template.radius,
            contributions = template.contributions,
            points = new List<Vector2>(), sizes = new List<float>(), edges = new List<float>(), pieceStarts = new List<int>(),
        };
        LayBand(region, course);
        return region;
    }

    /// <summary>Lays a band region along courses (again): its vertices, each with the region's own size and edge.</summary>
    public static void LayBand(FeatureRegion region, List<List<Vector2>> course)
    {
        region.points.Clear();
        region.sizes.Clear();
        region.edges.Clear();
        region.pieceStarts.Clear();
        foreach (List<Vector2> piece in course)
        {
            region.pieceStarts.Add(region.points.Count);
            foreach (Vector2 v in piece)
            {
                region.points.Add(v);
                region.sizes.Add(region.size);
                region.edges.Add(region.edge);
            }
        }
    }

    private static FeatureRegion Placed(FeatureRegion template, Vector2 direction, Vector2 origin) => new FeatureRegion
    {
        type = template.type, kind = template.kind, side = template.side, direction = direction, origin = origin,
        offset = template.offset, size = template.size, edge = template.edge, warp = template.warp, radius = template.radius,
        points = template.points, contributions = template.contributions,
    };

    private static Vector2 Direction(ShapeOrientation orientation, WorldContext world)
    {
        Vector2 downhill = world.Downhill != Vector2.zero ? world.Downhill : WorldContext.Heading(Rand.Range(0f, 360f));
        switch (orientation)
        {
            case ShapeOrientation.Upslope: return -downhill;
            case ShapeOrientation.Across: return new Vector2(-downhill.y, downhill.x);
            case ShapeOrientation.Random: return WorldContext.Heading(Rand.Range(0f, 360f));
            default: return downhill;
        }
    }

    /// <summary>The domain warp at a map fraction, which each region scales by its own share. Draws no random number.</summary>
    public Vector2 WarpAt(Vector2 p) => new Vector2((float)warpX.GetValue(p.x, 0.0, p.y), (float)warpZ.GetValue(p.x, 0.0, p.y));

    /// <summary>A region's weight at a map position in cells (not rounded), the same weight <see cref="Fields"/> lays there.</summary>
    public float WeightAtMapCell(RegionShape region, float mx, float mz, int sizeX, int sizeZ)
    {
        Vector2 p = FeatureShapeMath.MapFraction(mx, mz, sizeX, sizeZ);
        return FeatureShapeMath.WarpedWeight(region, p, WarpAt(p));
    }

    /// <summary>
    /// The regions' contributions laid on a grid (the erosion model's), each a weight per cell from its shape at the warped
    /// position <paramref name="mapFraction"/> gives (map-width fractions from the map centre).
    /// </summary>
    public ConditionFields Fields(int gx, int gz, System.Func<int, int, Vector2> mapFraction)
    {
        var fields = new ConditionFields(gx * gz);
        if (regions.Count == 0)
        {
            fields.regionWeights = new float[0][];
            return fields;
        }
        var weights = new float[regions.Count][];
        // A region that contributes nothing (a bay: the type only says the geology models it) needs no weights.
        for (int r = 0; r < regions.Count; r++)
            weights[r] = regions[r].contributions.Count > 0 ? new float[gx * gz] : null;
        for (int z = 0; z < gz; z++)
        {
            for (int x = 0; x < gx; x++)
            {
                Vector2 p = mapFraction(x, z);
                Vector2 warp = WarpAt(p);
                for (int r = 0; r < regions.Count; r++)
                {
                    if (weights[r] != null)
                        weights[r][z * gx + x] = FeatureShapeMath.WarpedWeight(regions[r], p, warp);
                }
            }
        }
        fields.regionWeights = weights;
        // -ll-features=off: the regions are planned and weighed, and change nothing.
        for (int r = 0; FeatureSwitches.On && r < regions.Count; r++)
        {
            float[] w = weights[r];
            // Where another region takes over from this one, its whole contribution fades (outside included), not only its weight.
            float[] reach = null;
            if (w != null && regions[r].reach != null)
            {
                reach = new float[w.Length];
                for (int z = 0; z < gz; z++)
                {
                    for (int x = 0; x < gx; x++)
                    {
                        Vector2 p = mapFraction(x, z);
                        reach[z * gx + x] = FeatureShapeMath.Reach(regions[r], p, WarpAt(p));
                    }
                }
            }
            foreach (FeatureContribution c in regions[r].contributions)
            {
                if (c.condition == Condition.Uplift)
                {
                    var values = new float[w.Length];
                    for (int i = 0; i < w.Length; i++)
                        values[i] = (reach != null ? reach[i] : 1f) * (c.inside * w[i] + c.outside * (1f - w[i]));
                    fields.uplift.Add(new UpliftContribution(values, c.window));
                    fields.upliftRegion.Add(r);
                }
                else if (c.condition == Condition.RockArrangement)
                {
                    fields.rock.Add(new RockContribution(w, c.operation, c.inside, c.window));
                    fields.rockRegion.Add(r);
                }
            }
        }
        return fields;
    }
}

/// <summary>
/// The conditions the erosion model reads, over its grid: the background uplift (noise, set by the generator), every
/// region's contribution, and the limits applied last (<see cref="ConditionCombine"/>).
/// </summary>
public class ConditionFields
{
    private readonly int cells;
    public readonly List<UpliftContribution> uplift = new List<UpliftContribution>();
    public readonly List<RockContribution> rock = new List<RockContribution>();

    /// <summary>Each region's weight per cell, in the plan's order (null for a region that contributes nothing).</summary>
    public float[][] regionWeights;

    /// <summary>The map's own uplift before any region (fractal noise at landform scale, stronger upslope).</summary>
    public float[] background;

    /// <summary>Least uplift anywhere, so no ground sinks by itself.</summary>
    public float floor = 0.02f;

    /// <summary>Uplift fades toward base level over the coastal plain (P1): a factor per cell, or null.</summary>
    public float[] grade;

    /// <summary>Computed upper limits per cell (phase 2: the stream-power cap along a world river's corridor).</summary>
    public readonly List<float[]> caps = new List<float[]>();

    /// <summary>The plan's index of the region each uplift and each rock contribution came from, in the lists' order.</summary>
    public readonly List<int> upliftRegion = new List<int>(), rockRegion = new List<int>();

    public ConditionFields(int cells) => this.cells = cells;

    /// <summary>
    /// The same conditions with the contributions of some regions left out (the land as it would be without them), sharing
    /// the background, floor and coastal grade.
    /// </summary>
    public ConditionFields Without(System.Func<int, bool> leaveOut)
    {
        // No caps: the land as its causes make it (design 5.1), before any limit along the river.
        var f = new ConditionFields(cells) { background = background, floor = floor, grade = grade, regionWeights = regionWeights };
        for (int i = 0; i < uplift.Count; i++)
        {
            if (!leaveOut(upliftRegion[i]))
            {
                f.uplift.Add(uplift[i]);
                f.upliftRegion.Add(upliftRegion[i]);
            }
        }
        for (int i = 0; i < rock.Count; i++)
        {
            if (!leaveOut(rockRegion[i]))
            {
                f.rock.Add(rock[i]);
                f.rockRegion.Add(rockRegion[i]);
            }
        }
        return f;
    }

    /// <summary>True when some contribution acts for part of the run only, so the erosion model re-reads the conditions as it runs.</summary>
    public bool ChangeDuringRun => ConditionCombine.ChangesDuringRun(uplift, rock);

    public float[] UpliftAt(float t, float[] into = null)
    {
        into = into ?? new float[cells];
        ConditionCombine.Uplift(background, uplift, t, floor, grade, caps, into);
        return into;
    }

    public float[] ErodibilityAt(float t, float[] into = null)
    {
        into = into ?? new float[cells];
        ConditionCombine.Rock(rock, t, into);
        return into;
    }
}
