using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace LivingLandscapes.Geology;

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

    /// <summary>Legs whose bend amplitude was halved to keep the tightest-bend law, and legs drawn straight.</summary>
    public int Reduced, Straight;

    /// <summary>Band vertices this many map cells apart: close enough to follow a bend no tighter than 2.5 channel widths.</summary>
    private const int VertexSpacing = 4;

    /// <summary>The averaging circle's radius as a share of the valley's outer extent (owner choice 2026-12-17: half).</summary>
    public const double DiscShare = 0.5;

    /// <summary>
    /// Draws the courses from world facts only (no ground): the entries, the meeting and the exit as <c>RiverEnds</c> placed
    /// them. Each bent leg has its own random state, so drawing the band moves no other random number.
    /// </summary>
    public static WorldRiverBand Draw(Map map, WorldContext world, List<(int cell, float width)> entries, List<int> entryInflows,
        Vector2 meeting, int exitOnWindow, int riverExit, float[] seaDepth, int gx, int gz, float originX, float originZ,
        float mapCellsPerModelCell, int sizeX, int sizeZ, SimpleCurve worldRiverWidth)
    {
        var band = new WorldRiverBand();
        if (riverExit < 0 || exitOnWindow < 0)
            return band;
        Vector2 At(int c) => new Vector2(c % gx, c / gx);
        Vector2 ToMap(Vector2 m) => new Vector2((m.x - originX) * mapCellsPerModelCell, (m.y - originZ) * mapCellsPerModelCell);
        Vector2 ToModel(Vector2 q) => new Vector2(q.x / mapCellsPerModelCell + originX, q.y / mapCellsPerModelCell + originZ);
        int seed = Gen.HashCombineInt(Find.World.info.Seed, map.Tile.tileId);

        List<Vector2> BendLeg(Vector2 fromModel, Vector2 toModel, float widthOnMap, float channel, int legIndex)
        {
            Rand.PushState(Gen.HashCombineInt(seed, legIndex));
            // Vanilla's bend noise (TileMutatorWorker_River: frequency 0.007, lacunarity 2, persistence 1, two octaves).
            var perlin = new Perlin(0.007, 2.0, 1.0, 2, Rand.Int, QualityMode.Medium);
            Rand.PopState();
            // The leg's ends are the world's crossings of the map's edge: no point between them leaves the map (invariant 11:
            // world rivers cross the map on the sides the world says).
            List<Vector2> onMap = WorldRiverCourse.Bend(ToMap(fromModel), ToMap(toModel), widthOnMap, channel,
                x => (float)perlin.GetValue(x, 0.0, 0.0), out int halvings,
                onMap: q => q.x >= -0.5f && q.y >= -0.5f && q.x <= sizeX - 0.5f && q.y <= sizeZ - 0.5f);
            if (halvings > WorldRiverCourse.MaxHalvings)
                band.Straight++;
            else if (halvings > 0)
                band.Reduced++;
            if (halvings > 0)
                Log.Message($"[LivingLandscapes] World river band: leg {legIndex} bent {(halvings > WorldRiverCourse.MaxHalvings ? "straight" : $"at 1/{1 << halvings} of vanilla's amplitude")} " +
                            $"to keep its bends no tighter than {WorldRiverCourse.BendRadiusWidths} channel widths ({channel:F0} cells) and its course on the map.");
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
        for (int k = 0; k < entries.Count; k++)
        {
            float widthOnMap = entries[k].width;
            float channel = worldRiverWidth.Evaluate(widthOnMap);
            channels.Add(channel);
            Vector2 entry = At(entries[k].cell);
            Vector2 from = world.RiverInflows[entryInflows[k]].From;
            List<Vector2> bentOnMap = BendLeg(entry, meeting, widthOnMap, channel, k);
            var model = new List<Vector2> { RayEnd(entry, from, false) };
            model.AddRange(bentOnMap.Select(ToModel));
            band.BentEntryLegs.Add(bentOnMap.Select(ToModel).ToList());
            band.ModelPieces.Add(model);
            band.Channel.Add(channel);
        }
        // Below the meeting the channel carries the joined discharge: its width grows as the square root of the summed squares.
        float exitChannel = worldRiverWidth.Evaluate(world.RiverExitWidth);
        float trunk = channels.Count > 0 ? Mathf.Max(exitChannel, (float)Principles.HydraulicGeometry.JoinedWidth(channels.ToArray())) : exitChannel;
        List<Vector2> exitOnMap = BendLeg(meeting, At(exitOnWindow), world.RiverExitWidth, trunk, 1000);
        band.BentExitLeg = exitOnMap.Select(ToModel).ToList();
        var exitModel = new List<Vector2>(band.BentExitLeg);
        if (riverExit != exitOnWindow)
            exitModel.Add(At(riverExit));
        // At the sea the band (not the bound course) runs on through the sea to the first land beyond, so land the river's
        // own mud builds later lies inside it (design 4.3a).
        if (seaDepth != null && seaDepth[riverExit] > 0f)
            exitModel.Add(RayEnd(At(riverExit), world.RiverExit, true));
        band.ModelPieces.Add(exitModel);
        band.Channel.Add(trunk);

        foreach (List<Vector2> piece in band.ModelPieces)
        {
            // Bent legs are one map cell apart; the band needs a vertex only every few cells (the straight rays keep their two ends).
            List<Vector2> onMap = piece.Select(ToMap).ToList();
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
    /// without the regions placed along world rivers), averaged over the land of a disc of the valley's own width.
    /// Returns a line for the log.
    /// </summary>
    /// <param name="others">Other regions on the band (the river bluffs): their size and edge are scaled at each vertex by the
    /// valley's width there over the valley's width on the tile's own land, so their walls stay where the valley's walls are.</param>
    /// <param name="rockErodibility">How easily the rock under a model cell is cut (<see cref="RockStrata.Erodibility"/>): hard
    /// rock less than 1, soft rock more. It multiplies the regions' own erodibility.</param>
    public string SetValleyWidths(FeatureRegion valley, IEnumerable<FeatureRegion> others, ConditionFields withoutRiverRegions,
        System.Func<int, float> rockErodibility, float[] seaDepth, int gx, int gz,
        float originX, float originZ, float mapCellsPerModelCell, Rect mapWindow, int sizeX, int sizeZ, GeologyGenerationExtension p,
        RimWorld.Planet.Hilliness hilliness, SimpleCurve worldRiverWidth)
    {
        if (valley?.points == null || valley.pieceStarts == null)
            return "no band";
        float[] uplift = withoutRiverRegions.UpliftAt(0f);
        float[] erodibility = withoutRiverRegions.ErodibilityAt(0f);
        for (int i = 0; i < erodibility.Length; i++)
            erodibility[i] *= rockErodibility(i);
        bool Land(int i) => seaDepth == null || seaDepth[i] <= 0f;

        double G(RimWorld.Planet.Hilliness h) => ValleyWidth.Gradient(p.ReliefFor(h), p.LandformWavelengthFor(h));
        List<CurvePoint> widths = worldRiverWidth.Points;
        var law = new ValleyWidth(G(RimWorld.Planet.Hilliness.SmallHills), G(RimWorld.Planet.Hilliness.Impassable),
            G(RimWorld.Planet.Hilliness.Flat), widths[0].y, widths[widths.Count - 1].y);
        double tileG = G(hilliness);
        double L = Mathf.Min(sizeX, sizeZ);

        // The tile's own means over the map window's land.
        double uTile = 0, kTile = 0;
        int nTile = 0;
        for (int z = Mathf.Max(0, Mathf.FloorToInt(mapWindow.yMin)); z <= Mathf.Min(gz - 1, Mathf.CeilToInt(mapWindow.yMax)); z++)
        {
            for (int x = Mathf.Max(0, Mathf.FloorToInt(mapWindow.xMin)); x <= Mathf.Min(gx - 1, Mathf.CeilToInt(mapWindow.xMax)); x++)
            {
                int i = z * gx + x;
                if (!Land(i))
                    continue;
                uTile += uplift[i];
                kTile += erodibility[i];
                nTile++;
            }
        }
        if (nTile > 0)
        {
            uTile /= nTile;
            kTile /= nTile;
        }

        float narrowest = float.MaxValue, widest = 0f;
        int piece = 0;
        for (int v = 0; v < valley.points.Count; v++)
        {
            while (piece + 1 < valley.pieceStarts.Count && valley.pieceStarts[piece + 1] <= v)
                piece++;
            double channel = Channel[Mathf.Min(piece, Channel.Count - 1)];
            double outer = law.OuterExtent(tileG, channel, L);
            Vector2 f = valley.points[v];
            float mx = f.x * sizeX + sizeX * 0.5f, mz = f.y * sizeX + sizeZ * 0.5f;
            float cx = mx / mapCellsPerModelCell + originX, cz = mz / mapCellsPerModelCell + originZ;
            // Averaged over a circle half the valley's outer extent across (owner, 2026-12-17), so the width follows the rock
            // over shorter stretches of the river than a circle the valley's full width would.
            float r = (float)(DiscShare * outer) / mapCellsPerModelCell;
            double u = 0, k = 0;
            int n = 0;
            for (int z = Mathf.Max(0, Mathf.FloorToInt(cz - r)); z <= Mathf.Min(gz - 1, Mathf.CeilToInt(cz + r)); z++)
            {
                for (int x = Mathf.Max(0, Mathf.FloorToInt(cx - r)); x <= Mathf.Min(gx - 1, Mathf.CeilToInt(cx + r)); x++)
                {
                    int i = z * gx + x;
                    if (!Land(i) || (x - cx) * (x - cx) + (z - cz) * (z - cz) > r * r)
                        continue;
                    u += uplift[i];
                    k += erodibility[i];
                    n++;
                }
            }
            // A disc with no land keeps the tile's width (design 5.1).
            double g = n > 0 && nTile > 0 ? ValleyWidth.LocalGradient(tileG, u / n, k / n, uTile, kTile) : tileG;
            double wv = law.OuterExtent(g, channel, L);
            foreach (FeatureRegion other in others)
            {
                if (other.sizes == null || v >= other.sizes.Count)
                    continue;
                other.sizes[v] = (float)(other.size * wv / outer);
                other.edges[v] = (float)(other.edge * wv / outer);
            }
            valley.sizes[v] = (float)(ValleyWidth.HalfStrengthShare * wv / sizeX);
            valley.edges[v] = (float)(ValleyWidth.EdgeShare * wv / sizeX);
            narrowest = Mathf.Min(narrowest, (float)(ValleyWidth.HalfStrengthShare * wv));
            widest = Mathf.Max(widest, (float)(ValleyWidth.HalfStrengthShare * wv));
        }
        return $"valley half-strength half-width {narrowest:F0} to {widest:F0} map cells along {valley.points.Count} band vertices " +
               $"(tile gradient {tileG:F3}; {Reduced} legs with gentler bends, {Straight} straight)";
    }
}
