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

    /// <summary>A map position from map-width fractions from the map centre (the units regions are laid in).</summary>
    public Vector2 FromFraction(Vector2 f) => new Vector2(f.x * SizeX + SizeX * 0.5f, f.y * SizeX + SizeZ * 0.5f);

    /// <summary>The map window in model cells.</summary>
    public Rect Window => new Rect(OriginX, OriginZ, SizeX / MapCellsPerModelCell, SizeZ / MapCellsPerModelCell);
}

/// <summary>
/// The world river's band with "-ll-corridor=on" (design PHASE2-DESIGN.md 4.2 and 5.1; issue 293): each world river is drawn
/// from the world map as a bending centre line (<see cref="WorldRiverCourse"/>), and every region placed along world rivers
/// is laid on it as one bending band. The valley's width then varies along the river with the land it crosses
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

    /// <summary>Legs whose bend amplitude was halved (to keep the tightest-bend law or the course on the map), and legs drawn straight.</summary>
    public int Reduced, Straight;

    /// <summary>The headings (degrees) at the meeting of each entry leg's last segment and the exit leg's first: the junction angle (design 5.4).</summary>
    public string MeetingHeadings = "";

    /// <summary>Band vertices this many map cells apart: close enough to follow a bend no tighter than 2.5 channel widths.</summary>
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
        Vector2 meeting, int exitOnWindow, int riverExit, float[] seaDepth, ModelGrid grid, SimpleCurve worldRiverWidth)
    {
        var band = new WorldRiverBand();
        if (riverExit < 0 || exitOnWindow < 0)
            return band;
        int seed = Gen.HashCombineInt(Find.World.info.Seed, map.Tile.tileId);
        int sizeX = grid.SizeX, sizeZ = grid.SizeZ, gx = grid.Gx, gz = grid.Gz;

        List<Vector2> BendLeg(Vector2 fromModel, Vector2 toModel, float widthOnMap, float channel, int legSeed)
        {
            Rand.PushState(Gen.HashCombineInt(seed, legSeed));
            var perlin = new Perlin(WorldRiverCourse.VanillaFrequency, 2.0, 1.0, 2, Rand.Int, QualityMode.Medium);
            Rand.PopState();
            // The leg's ends are the world's crossings of the map's edge: no point between them leaves the map (invariant 11:
            // world rivers cross the map on the sides the world says). The ends sit on model cell centres, up to one model
            // cell beyond the edge, so points that close to them are not tested.
            List<Vector2> onMap = WorldRiverCourse.Bend(grid.ToMap(fromModel), grid.ToMap(toModel), widthOnMap, channel,
                x => (float)perlin.GetValue(x, 0.0, 0.0), out int halvings, out string reason,
                onMap: q => q.x >= -0.5f && q.y >= -0.5f && q.x <= sizeX - 0.5f && q.y <= sizeZ - 0.5f,
                endReach: grid.MapCellsPerModelCell);
            if (halvings > WorldRiverCourse.MaxHalvings)
                band.Straight++;
            else if (halvings > 0)
                band.Reduced++;
            if (halvings > 0)
                Log.Message($"[LivingLandscapes] World river band: leg {legSeed} bent {(halvings > WorldRiverCourse.MaxHalvings ? "straight" : $"at 1/{1 << halvings} of vanilla's amplitude")} " +
                            $"({reason}: bends no tighter than {WorldRiverCourse.BendRadiusWidths} channel widths of {channel:F0} cells, course on the map).");
            return onMap;
        }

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

        var channels = new List<double>();
        var headings = new List<string>();
        for (int k = 0; k < entries.Count; k++)
        {
            float widthOnMap = entries[k].width;
            float channel = worldRiverWidth.Evaluate(widthOnMap);
            channels.Add(channel);
            Vector2 entry = grid.At(entries[k].cell);
            Vector2 from = world.RiverInflows[entryInflows[k]].From;
            // Seeded by the world inflow, so an inflow left out (at the sea) moves no other leg's bend.
            List<Vector2> bentOnMap = BendLeg(entry, meeting, widthOnMap, channel, entryInflows[k]);
            headings.Add($"in {WorldRiverCourse.Heading(bentOnMap, true):F0}");
            var model = new List<Vector2> { RayEnd(entry, from, false) };
            model.AddRange(bentOnMap.Select(grid.ToModel));
            band.BentEntryLegs.Add(bentOnMap.Select(grid.ToModel).ToList());
            band.ModelPieces.Add(model);
            band.Channel.Add(channel);
        }
        // Below the meeting the channel carries the joined discharge: its width grows as the square root of the summed squares.
        float exitChannel = worldRiverWidth.Evaluate(world.RiverExitWidth);
        float trunk = channels.Count > 0 ? Mathf.Max(exitChannel, (float)Principles.HydraulicGeometry.JoinedWidth(channels.ToArray())) : exitChannel;
        List<Vector2> exitOnMap = BendLeg(meeting, grid.At(exitOnWindow), world.RiverExitWidth, trunk, ExitLegSeed);
        headings.Add($"out {WorldRiverCourse.Heading(exitOnMap, false):F0}");
        band.MeetingHeadings = string.Join(", ", headings);
        band.BentExitLeg = exitOnMap.Select(grid.ToModel).ToList();
        var exitModel = new List<Vector2>(band.BentExitLeg);
        if (riverExit != exitOnWindow)
            exitModel.Add(grid.At(riverExit));
        // At the sea the band (not the bound course) runs on through the sea to the first land beyond, so land the river's
        // own mud builds later lies inside it (design 4.3a).
        if (seaDepth != null && seaDepth[riverExit] > 0f)
            exitModel.Add(RayEnd(grid.At(riverExit), world.RiverExit, true));
        band.ModelPieces.Add(exitModel);
        band.Channel.Add(trunk);

        foreach (List<Vector2> piece in band.ModelPieces)
        {
            // Bent legs are one map cell apart; the band needs a vertex only every few cells (the straight rays keep their two ends).
            List<Vector2> onMap = piece.Select(grid.ToMap).ToList();
            var thinned = new List<Vector2> { onMap[0] };
            for (int i = 1; i < onMap.Count - 1; i++)
            {
                if ((onMap[i] - thinned[thinned.Count - 1]).magnitude >= VertexSpacing)
                    thinned.Add(onMap[i]);
            }
            thinned.Add(onMap[onMap.Count - 1]);
            band.FractionPieces.Add(thinned.Select(m => FeatureShapeMath.MapFraction(m.x, m.y, sizeX, sizeZ)).ToList());
        }
        return band;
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
        double G(RimWorld.Planet.Hilliness h) => ValleyWidth.Gradient(p.ReliefFor(h), p.LandformWavelengthFor(h));
        // The smallest and largest world rivers are the width curve's narrowest and widest channels.
        float narrowestChannel = worldRiverWidth.Points.Min(c => c.y), widestChannel = worldRiverWidth.Points.Max(c => c.y);
        var law = new ValleyWidth(G(RimWorld.Planet.Hilliness.SmallHills), G(RimWorld.Planet.Hilliness.Impassable),
            G(RimWorld.Planet.Hilliness.Flat), narrowestChannel, widestChannel);
        double tileG = G(hilliness);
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
               $"(tile gradient {tileG:F3}; {Reduced} legs with gentler bends, {Straight} straight; headings at the meeting {MeetingHeadings})";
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
