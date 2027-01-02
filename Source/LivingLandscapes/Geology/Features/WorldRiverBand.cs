using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace LivingLandscapes.Geology;

/// <summary>The erosion model's grid and where the map sits in it: what the band needs to move between model and map cells.</summary>
public readonly struct ModelGrid
{
    public readonly int Gx, Gz, SizeX, SizeZ;
    public readonly float OriginX, OriginZ, MapCellsPerModelCell;

    public ModelGrid(int gx, int gz, int sizeX, int sizeZ, float originX, float originZ, float mapCellsPerModelCell)
    {
        Gx = gx;
        Gz = gz;
        SizeX = sizeX;
        SizeZ = sizeZ;
        OriginX = originX;
        OriginZ = originZ;
        MapCellsPerModelCell = mapCellsPerModelCell;
    }

    public Vector2 At(int cell) => new Vector2(cell % Gx, cell / Gx);
    public Vector2 ToMap(Vector2 model) => new Vector2((model.x - OriginX) * MapCellsPerModelCell, (model.y - OriginZ) * MapCellsPerModelCell);
    public Vector2 ToModel(Vector2 map) => new Vector2(map.x / MapCellsPerModelCell + OriginX, map.y / MapCellsPerModelCell + OriginZ);

    /// <summary>The middle (map coordinates) of the model cell a map position lies in: where the model holds a river's line.</summary>
    public Vector2 HeldAt(Vector2 map)
    {
        Vector2 model = ToModel(map);
        return ToMap(new Vector2(Mathf.RoundToInt(model.x), Mathf.RoundToInt(model.y)));
    }

    /// <summary>A map position from map-width fractions from the map centre (the units regions are laid in).</summary>
    public Vector2 FromFraction(Vector2 f) => new Vector2(f.x * SizeX + SizeX * 0.5f, f.y * SizeX + SizeZ * 0.5f);

    /// <summary>The map window in model cells.</summary>
    public Rect Window => new Rect(OriginX, OriginZ, SizeX / MapCellsPerModelCell, SizeZ / MapCellsPerModelCell);
}

/// <summary>
/// The world river's band (design PHASE2-DESIGN.md 4.2 and 5.1; issue 293): each world river is drawn
/// from the world map as a line from its entry to its exit, and every region placed along world rivers is laid on that line first (issue 447).
/// The river's own bends are grown afterwards, inside the region (<see cref="WorldRiverCourse"/>). The valley's width varies along the river with the land it crosses
/// (<see cref="ValleyWidth"/>): wide where the rock is soft and the land low, slim where it is hard or rising.
/// </summary>
public sealed class WorldRiverBand
{
    /// <summary>Each course in model cells: entries first (from the model border, through the entry, to the meeting), the exit last.</summary>
    public readonly List<List<Vector2>> ModelPieces = new List<List<Vector2>>();

    /// <summary>The same courses in map-width fractions from the map centre, thinned: the band's vertices.</summary>
    public readonly List<List<Vector2>> FractionPieces = new List<List<Vector2>>();

    /// <summary>The planned channel width (map cells) of each course: the entry river's, or the trunk's below the meeting.</summary>
    public readonly List<float> Channel = new List<float>();

    /// <summary>The bent legs in model cells, for the course the erosion model is bound to: entry to meeting, and meeting to the window exit.</summary>
    public readonly List<List<Vector2>> BentEntryLegs = new List<List<Vector2>>();
    public List<Vector2> BentExitLeg;

    /// <summary>What the growth of the bends did, for the log.</summary>
    public string Growth = "not grown";

    /// <summary>The straight runs beyond the window that the band adds to the courses: before each entry, and after the exit.</summary>
    private readonly List<Vector2> beforeEntry = new List<Vector2>();
    private readonly List<Vector2> afterExit = new List<Vector2>();
    private readonly List<int> entryInflows = new List<int>();
    private int seed;

    /// <summary>The headings (degrees) where rivers meet: each one's own where it ends and the widest river's where that water reaches it; with a single river, into and out of the point where its line is parted.</summary>
    public string MeetingHeadings = "";

    /// <summary>Band vertices this many map cells apart: close enough to follow a river's bends (about 11 channel widths long).</summary>
    private const int VertexSpacing = 4;

    /// <summary>The averaging circle's radius as a share of the valley's outer extent (owner choice 2026-12-17: half).</summary>
    public const double DiscShare = 0.5;

    /// <summary>The seed index of the exit leg; entry legs use their world inflow's index.</summary>
    private const int ExitLegSeed = 1000;

    /// <summary>
    /// Draws the courses from world facts only (no ground): the entries, the meeting and the exit as <c>RiverEnds</c> placed
    /// them. Each bent leg has its own random state, so drawing the band moves no other random number.
    /// </summary>
    public static WorldRiverBand Draw(Map map, WorldContext world, List<(int cell, float width)> entries, List<int> entryInflows,
        Vector2 meeting, int exitOnWindow, int riverExit, float[] seaDepth, ModelGrid grid, SimpleCurve worldRiverWidth, ChannelGeometry geometry)
    {
        var band = new WorldRiverBand();
        if (riverExit < 0 || exitOnWindow < 0)
            return band;
        int seed = Gen.HashCombineInt(Find.World.info.Seed, map.Tile.tileId);
        int sizeX = grid.SizeX, sizeZ = grid.SizeZ, gx = grid.Gx, gz = grid.Gz;

        band.seed = seed;

        // Where a straight line from a point along a direction leaves the model grid (or, at the sea, first meets land).
        Vector2 RayEnd(Vector2 from, Vector2 direction, bool stopAtLand)
        {
            Vector2 pos = from, step = direction.normalized * 0.5f;
            if (step == Vector2.zero)
                return from;
            for (int i = 0; i < (gx + gz) * 4; i++)
            {
                Vector2 next = pos + step;
                int x = Mathf.RoundToInt(next.x), z = Mathf.RoundToInt(next.y);
                if (x < 0 || z < 0 || x >= gx || z >= gz)
                    break;
                pos = next;
                if (stopAtLand && (seaDepth == null || seaDepth[z * gx + x] <= 0f))
                    break;
            }
            return pos;
        }

        var channels = new List<float>();
        for (int k = 0; k < entries.Count; k++)
        {
            float widthOnMap = entries[k].width;
            float channel = worldRiverWidth.Evaluate(widthOnMap);
            channels.Add(channel);
            Vector2 entry = grid.At(entries[k].cell);
            Vector2 from = world.RiverInflows[entryInflows[k]].From;
            band.entryInflows.Add(entryInflows[k]);
            band.beforeEntry.Add(RayEnd(entry, from, false));
            band.BentEntryLegs.Add(WorldRiverCourse.Straight(grid.ToMap(entry), grid.ToMap(meeting)).Select(grid.ToModel).ToList());
            band.Channel.Add(channel);
        }
        // Below the meeting the channel carries the joined discharge: it is as wide as a river of that flow.
        float exitChannel = worldRiverWidth.Evaluate(world.RiverExitWidth);
        float trunk = channels.Count > 0 ? Mathf.Max(exitChannel, geometry.JoinedMapWidth(channels)) : exitChannel;
        band.BentExitLeg = WorldRiverCourse.Straight(grid.ToMap(meeting), grid.ToMap(grid.At(exitOnWindow))).Select(grid.ToModel).ToList();
        if (riverExit != exitOnWindow)
            band.afterExit.Add(grid.At(riverExit));
        // At the sea the band (not the bound course) runs on through the sea to the first land beyond, so land the river's
        // own mud builds later lies inside it (design 4.3a).
        if (seaDepth != null && seaDepth[riverExit] > 0f)
            band.afterExit.Add(RayEnd(grid.At(riverExit), world.RiverExit, true));
        band.Channel.Add(trunk);
        band.Lay(grid);
        return band;
    }

    /// <summary>The courses as the band draws them, from the legs and the straight runs beyond the window.</summary>
    private void Lay(ModelGrid grid)
    {
        ModelPieces.Clear();
        FractionPieces.Clear();
        for (int k = 0; k < BentEntryLegs.Count; k++)
            ModelPieces.Add(new List<Vector2> { beforeEntry[k] }.Concat(BentEntryLegs[k]).ToList());
        ModelPieces.Add(BentExitLeg.Concat(afterExit).ToList());
        foreach (List<Vector2> piece in ModelPieces)
        {
            // Legs are one map cell apart; the band needs a vertex only every few cells (the straight runs keep their two ends).
            List<Vector2> onMap = piece.Select(grid.ToMap).ToList();
            var thinned = new List<Vector2> { onMap[0] };
            for (int i = 1; i < onMap.Count - 1; i++)
            {
                if ((onMap[i] - thinned[thinned.Count - 1]).magnitude >= VertexSpacing)
                    thinned.Add(onMap[i]);
            }
            thinned.Add(onMap[onMap.Count - 1]);
            FractionPieces.Add(thinned.Select(m => FeatureShapeMath.MapFraction(m.x, m.y, grid.SizeX, grid.SizeZ)).ToList());
        }
    }

    /// <summary>
    /// Grows the river's bends inside the regions laid for it (<see cref="WorldRiverCourse.Grow"/>), before any ground exists. The
    /// regions stay where they are: the river moves in its valley, the valley does not follow the river (issue 447). The
    /// widest entry and the exit are one river, and it bends freely: only a feature that stands in the river holds it in place there.
    /// Every other river ends where its water first touches a river already laid (<see cref="WorldRiverCourse.Joined"/>), so rivers the world
    /// map joins always meet, and where they do follows from how they bend (owner 2027-01-02). Each river has its own random state,
    /// so growing the band moves no other random number.
    /// </summary>
    /// <param name="holdMeeting">A feature of the water regime (an island, a basin) lies at the meeting.</param>
    /// <param name="rockWear">How easily the rock at a model position wears, against river sediment (1).</param>
    /// <param name="landHeight">Height (m) the land is expected to stand at a model position, regions included.</param>
    /// <param name="depth">Water depth (m) of a channel of a width (map cells).</param>
    /// <param name="ageInWidths">The age of a river of a width (map cells), in the times it could have moved by its own width.</param>
    /// <param name="flow">The flow of the real river drawn at a width (map cells).</param>
    /// <param name="widthOfFlow">The width (map cells) a river of a flow is drawn at.</param>
    public void Grow(ModelGrid grid, bool holdMeeting, MeanderSettings meander, System.Func<Vector2, float> rockWear,
        System.Func<Vector2, float> landHeight, System.Func<float, float> depth,
        System.Func<float, float> ageInWidths, System.Func<float, float> flow, System.Func<float, float> widthOfFlow)
    {
        if (BentExitLeg == null)
            return;
        meander.growth.MapSizeX = grid.SizeX;
        meander.growth.MapSizeZ = grid.SizeZ;
        var log = new List<string>();
        List<Vector2> GrowLine(List<Vector2> line, List<float> width, int held, Vector2 leaving, int lineSeed, out int split)
        {
            Rand.PushState(Gen.HashCombineInt(seed, lineSeed));
            var perlin = new Perlin(0.25, 2.0, 0.5, 2, Rand.Int, QualityMode.Medium);
            Rand.PopState();
            List<Vector2> grown = WorldRiverCourse.Grow(line, width, held, leaving, new WorldRiverCourse.Conditions
            {
                Erodibility = _ => 1f, RockWear = q => rockWear(grid.ToModel(q)),
                Seed = x => (float)perlin.GetValue(x, 0.0, 0.0), SeedWidths = meander.seedWidths, Growth = meander.growth,
                LandHeight = q => landHeight(grid.ToModel(q)), Depth = depth, AgeInWidths = ageInWidths,
            }, out split, out MeanderGrowth.Result result);
            log.Add($"{result.Sinuosity:F2} in {result.Steps} steps, age {result.AgeInWidths:F0} widths{(result.ReachedAge ? "" : " (stopped)")}, {result.Cutoffs.Count} cutoffs");
            return grown;
        }

        int entries = BentEntryLegs.Count, main = -1;
        for (int k = 0; k < entries; k++)
        {
            if (main < 0 || Channel[k] > Channel[main])
                main = k;
        }
        float trunk = Channel[entries];
        var headings = new List<string>();
        var flux = new List<double>();
        var dx = new List<double>();
        var dz = new List<double>();
        Vector2 hub = grid.ToMap(BentExitLeg[0]);
        for (int k = 0; k < entries; k++)
        {
            // Momentum flux: discharge times speed, at one speed for all.
            Vector2 d = (hub - grid.ToMap(BentEntryLegs[k][0])).normalized;
            flux.Add(flow(Channel[k]));
            dx.Add(d.x);
            dz.Add(d.y);
        }
        List<Vector2> line = main >= 0 ? BentEntryLegs[main].Select(grid.ToMap).ToList() : new List<Vector2> { hub };
        int meeting = line.Count - 1;
        List<float> widths = Enumerable.Repeat(main >= 0 ? Channel[main] : trunk, meeting).ToList();
        line.AddRange(BentExitLeg.Skip(1).Select(grid.ToMap));
        widths.AddRange(Enumerable.Repeat(trunk, line.Count - meeting));
        bool hold = main >= 0 && holdMeeting;
        Vector2 leaving = Vector2.zero;
        if (entries > 1)
        {
            (double x, double z) = Principles.FlowMomentum.JoinedDirection(flux, dx, dz);
            leaving = new Vector2((float)x, (float)z).normalized;
        }
        List<Vector2> river = GrowLine(line, widths, hold ? meeting : -1, leaving, main >= 0 ? entryInflows[main] : ExitLegSeed, out int at);
        if (main >= 0)
        {
            if (at < 0)
            {
                // Free at the meeting: the two legs part where the river passes nearest to it.
                at = 1;
                for (int i = 1; i + 1 < river.Count; i++)
                {
                    if ((river[i] - hub).sqrMagnitude < (river[at] - hub).sqrMagnitude)
                        at = i;
                }
            }
            // The other rivers come down their own valleys towards the meeting and end where their water first touches another river, the
            // wider of the two running on. From there each runs in that river's bed, to the exit.
            List<int> order = Enumerable.Range(0, entries).OrderByDescending(k => k == main ? float.MaxValue : Channel[k]).ToList();
            var lines = new List<List<Vector2>> { river };
            foreach (int k in order.Skip(1))
            {
                List<Vector2> own = WorldRiverCourse.Straight(grid.ToMap(BentEntryLegs[k][0]), river[at]);
                lines.Add(GrowLine(own, Enumerable.Repeat(Channel[k], own.Count).ToList(), -1, Vector2.zero, entryInflows[k], out _));
            }
            var joined = new WorldRiverCourse.Joined(lines, order.Select(k => flow(Channel[k])).ToList(), widthOfFlow, grid.HeldAt);
            if (!joined.Settled)
                log.Add("the places where rivers meet still moved in the last round");
            // Below the last of the places where others reach the widest river it carries them all: the exit leg.
            int parts = entries > 1 ? 0 : at;
            for (int n = 1; n < entries; n++)
            {
                int reaches = joined.ReachesFirstAt(n);
                parts = Mathf.Max(parts, reaches);
                log.Add($"river {order[n]} reaches river {main} at ({river[reaches].x:F0}, {river[reaches].y:F0}), {(river[reaches] - hub).magnitude:F0} cells from the regions' meeting");
                headings.Add($"river {order[n]} in {joined.Arrives(n):F0}, river {main} there {WorldRiverCourse.Heading(river.GetRange(Mathf.Min(reaches, river.Count - 2), 2), false):F0}");
            }
            parts = Mathf.Min(parts, river.Count - 2);
            for (int n = 0; n < entries; n++)
            {
                List<Vector2> course = joined.Course(n);
                BentEntryLegs[order[n]] = course.Take(course.Count - river.Count + parts + 1).Select(grid.ToModel).ToList();
            }
            BentExitLeg = river.Skip(parts).Select(grid.ToModel).ToList();
        }
        else
            BentExitLeg = river.Select(grid.ToModel).ToList();
        if (headings.Count == 0)
        {
            foreach (List<Vector2> leg in BentEntryLegs)
                headings.Add($"in {WorldRiverCourse.Heading(leg, true):F0}");
            headings.Add($"out {WorldRiverCourse.Heading(BentExitLeg, false):F0}");
        }
        MeetingHeadings = string.Join(", ", headings);
        Growth = "bends grown for the river's age, sinuosity " + string.Join("; ", log);
    }

    private static ValleyWidth Law(GeologyGenerationExtension p, SimpleCurve worldRiverWidth)
    {
        double G(RimWorld.Planet.Hilliness h) => ValleyWidth.Gradient(p.ReliefFor(h), p.LandformWavelengthFor(h));
        // The smallest and largest world rivers are the width curve's narrowest and widest channels.
        float narrowestChannel = worldRiverWidth.Points.Min(c => c.y), widestChannel = worldRiverWidth.Points.Max(c => c.y);
        return new ValleyWidth(G(RimWorld.Planet.Hilliness.SmallHills), G(RimWorld.Planet.Hilliness.Impassable),
            G(RimWorld.Planet.Hilliness.Flat), narrowestChannel, widestChannel);
    }

    /// <summary>
    /// Sets the valley's size and edge at every band vertex from the valley width law (design 5.1): the tile's hillslope
    /// gradient, changed where the land differs from the tile's by the ratio of uplift to erodibility (the land as it would be
    /// without the regions placed along world rivers, means over the model's time samples), averaged over the land of a
    /// disc round the vertex. Returns a line for the log.
    /// </summary>
    /// <param name="others">Other regions on the band (the river bluffs): their size and edge are scaled at each vertex by the
    /// valley's width there over the valley's width on the tile's own land, so their walls stay where the valley's walls are.</param>
    /// <param name="land">The uplift and erodibility means over the land (<see cref="LandMeans"/>).</param>
    public string SetValleyWidths(FeatureRegion valley, IEnumerable<FeatureRegion> others, LandMeans land, ModelGrid grid,
        GeologyGenerationExtension p, RimWorld.Planet.Hilliness hilliness, SimpleCurve worldRiverWidth)
    {
        if (valley?.points == null || valley.pieceStarts == null)
            return "no band";
        ValleyWidth law = Law(p, worldRiverWidth);
        double tileG = ValleyWidth.Gradient(p.ReliefFor(hilliness), p.LandformWavelengthFor(hilliness));
        double L = Mathf.Min(grid.SizeX, grid.SizeZ);
        Rect w = grid.Window;
        bool tileHasLand = land.InBox(Mathf.FloorToInt(w.xMin), Mathf.FloorToInt(w.yMin), Mathf.CeilToInt(w.xMax), Mathf.CeilToInt(w.yMax),
            out double uTile, out double kTile);

        float narrowest = float.MaxValue, widest = 0f;
        int piece = 0;
        for (int v = 0; v < valley.points.Count; v++)
        {
            while (piece + 1 < valley.pieceStarts.Count && valley.pieceStarts[piece + 1] <= v)
                piece++;
            double channel = Channel[Mathf.Min(piece, Channel.Count - 1)];
            double tileExtent = law.OuterExtent(tileG, channel, L);
            Vector2 c = grid.ToModel(grid.FromFraction(valley.points[v]));
            double wv = land.OuterExtentAt(law, tileG, channel, L, c.x, c.y, grid.MapCellsPerModelCell, DiscShare, tileHasLand, uTile, kTile);
            foreach (FeatureRegion other in others)
            {
                if (other.sizes == null || v >= other.sizes.Count)
                    continue;
                other.sizes[v] = (float)(other.size * wv / tileExtent);
                other.edges[v] = (float)(other.edge * wv / tileExtent);
            }
            valley.sizes[v] = (float)(ValleyWidth.HalfStrengthShare * wv / grid.SizeX);
            valley.edges[v] = (float)(ValleyWidth.EdgeShare * wv / grid.SizeX);
            narrowest = Mathf.Min(narrowest, (float)(ValleyWidth.HalfStrengthShare * wv));
            widest = Mathf.Max(widest, (float)(ValleyWidth.HalfStrengthShare * wv));
        }
        return $"valley half-strength half-width {narrowest:F0} to {widest:F0} map cells along {valley.points.Count} band vertices " +
               $"(tile gradient {tileG:F3}";
    }

    /// <summary>
    /// The valley's outer extent (model cells) nearest a model position: what the model's edge base levels and the edge
    /// valleys (<see cref="Outlets.Valleys"/>) read along the course instead of one fixed width.
    /// </summary>
    public static float OuterExtentNear(FeatureRegion valley, ModelGrid grid, Vector2 model)
    {
        float best = float.MaxValue, extent = 0f;
        for (int v = 0; v < valley.points.Count; v++)
        {
            float d = (grid.ToModel(grid.FromFraction(valley.points[v])) - model).sqrMagnitude;
            if (d < best)
            {
                best = d;
                extent = (valley.sizes[v] + valley.edges[v]) * grid.SizeX / grid.MapCellsPerModelCell;
            }
        }
        return extent;
    }
}
