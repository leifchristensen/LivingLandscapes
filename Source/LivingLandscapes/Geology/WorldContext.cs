using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace LivingLandscapes.Geology;

/// <summary>
/// What the world says about the slice of terrain a map shows. A map (~1 m per cell) is a small window into a world
/// tile tens of kilometres across, so the world sets the absolute elevation, how rugged the ground is, which way the
/// region slopes, and where a river enters and leaves; the map itself supplies the local landforms.
/// Directions are unit vectors in map space (x east, z north).
/// </summary>
public class WorldContext
{
    /// <summary>Tile elevation above sea level, metres.</summary>
    public float Elevation;

    public Hilliness Hilliness;

    /// <summary>
    /// Direction the region slopes down towards (lower neighbours of a different ruggedness, the sea, the river), or zero
    /// where the tile is surrounded by ground like its own (<see cref="RegionalSlopeMath"/>).
    /// </summary>
    public Vector2 Downhill;

    /// <summary>Regional fall per metre towards <see cref="Downhill"/>, from neighbouring tile elevations weighted by relief contrast.</summary>
    public float RegionalGradient;

    /// <summary>Direction the sea lies in, or zero if no neighbouring tile is sea.</summary>
    public Vector2 SeaDirection;

    public bool HasRiver;

    /// <summary>Vanilla's world river flow through the tile (<see cref="WorldFlow"/>), in the river defs' units.</summary>
    public float Flow;

    /// <summary>A world river entering the map: the side it comes from and the width vanilla gives it.</summary>
    public struct RiverInflow
    {
        public Vector2 From;
        public float Width;

        /// <summary>Vanilla's world flow through the tile the river comes from (<see cref="WorldFlow"/>): the water it brings.</summary>
        public float Flow;

        /// <summary>What that tile passes on with the water; null where only the river's course was asked for.</summary>
        public RiverSupply Supply;
    }

    /// <summary>World rivers entering the map, the main one first. Empty at a headwater, where the river rises on the map.</summary>
    public List<RiverInflow> RiverInflows = new List<RiverInflow>();

    /// <summary>Median size (m) of the gravel in this tile's rivers, from the hills and rock of the tile and all the land that drains to it (<see cref="RiverGravelSettings"/>).</summary>
    public float RiverGravel;

    /// <summary>Direction in which the world river leaves the map (toward the sea at a river mouth), and its width there.</summary>
    public Vector2 RiverExit;
    public float RiverExitWidth;

    /// <summary>
    /// Where the world rivers meet, as a fraction of the map width from its centre. As in vanilla, each river runs
    /// from its own side of the map to this point (vanilla picks it between 0.3 and 0.7 of the map), and the river
    /// leaves from here toward its exit. Fixed per tile, so every part of generation agrees.
    /// </summary>
    public Vector2 RiverCentre;

    /// <summary>Direction the river flows (towards its downstream neighbour).</summary>
    public Vector2 RiverFlow;

    /// <summary>
    /// What the world says about where the river meets the sea (DELTA-MODEL-PLAN.md section 3): whether the tile carries the RiverDelta
    /// feature, how many river links it has, the direction the sea lies in, and the discharge and width the river leaves with.
    /// Nothing reads it yet except the "Delta report" log line. Absent (<see cref="RiverMouth.Present"/> false) where no river meets the sea.
    /// </summary>
    public struct RiverMouth
    {
        public bool Present;
        /// <summary>The tile has the RiverDelta mutator (three or more river links meeting the sea).</summary>
        public bool DeltaFeature;
        public int Links;
        public Vector2 SeaDirection;
        /// <summary>Vanilla's world flow through the tile (<see cref="WorldFlow"/>), in the river defs' units.</summary>
        public float Q;
        /// <summary>The widest river link's width on the map.</summary>
        public float Width;
    }

    public RiverMouth Mouth;

    /// <summary>
    /// Each neighbouring tile: its heading from here (a map-space unit vector), whether a world river comes from it, and whether
    /// it is water-covered (sea or lake). Used to tell which side of the map is upstream of a world river.
    /// </summary>
    public List<(Vector2 heading, bool riverFrom, bool water)> Neighbours = new List<(Vector2 heading, bool riverFrom, bool water)>();

    /// <summary>
    /// Whether the neighbouring tile nearest in heading to <paramref name="direction"/> (from the map's centre) is one a world
    /// river comes from, and not water-covered. A world river flows from that tile into this one, so the land toward it lies
    /// upstream of the river. False where the tile knows no neighbours.
    /// </summary>
    public bool RiverComesFrom(Vector2 direction)
    {
        if (Neighbours.Count == 0 || direction == Vector2.zero)
            return false;
        direction = direction.normalized;
        int nearest = 0;
        for (int k = 1; k < Neighbours.Count; k++)
        {
            if (Vector2.Dot(Neighbours[k].heading, direction) > Vector2.Dot(Neighbours[nearest].heading, direction))
                nearest = k;
        }
        return Neighbours[nearest].riverFrom && !Neighbours[nearest].water;
    }

    /// <summary>Least fall per metre along a world river's map (the real fall can be a metre in tens of kilometres).</summary>
    private const float MinRiverGradient = 0.0005f;

    /// <summary>
    /// The edge cells of a <paramref name="sizeX"/> x <paramref name="sizeZ"/> grid that face a tile a world river comes from
    /// (<see cref="RiverComesFrom"/>, seen from <paramref name="centre"/>): the upstream side, which water never leaves by. Null if none.
    /// </summary>
    public bool[] UpstreamEdge(int sizeX, int sizeZ, Vector2 centre, params int[] exempt) =>
        HasRiver ? Outlets.UpstreamEdge(sizeX, sizeZ, centre.x, centre.y, (x, z) => RiverComesFrom(new Vector2(x, z)), exempt) : null;

    /// <param name="p">The generation settings: each neighbour's fall counts by the relief contrast of the two tiles'
    /// hilliness. Null counts every neighbour fully (callers that only need the river).</param>
    public static WorldContext For(Map map, float tileSpacingMetres, GeologyGenerationExtension p = null)
    {
        Tile tile = map.TileInfo;
        var context = new WorldContext
        {
            Elevation = WorldAltitude.At(map.Tile),
            Hilliness = HillinessFor(tile),
            Flow = WorldFlow.At(map.Tile),
        };

        PlanetTile here = map.Tile;
        if (p != null)
            context.RiverGravel = GravelAt(here, PlanetTile.Invalid, p);
        var neighbours = new List<PlanetTile>();
        Find.WorldGrid.GetTileNeighbors(here, neighbours);

        // The altitude our code reads is the smooth field of WorldAltitude (vanilla's tile elevations jump by hundreds of
        // metres between neighbours, #201), so the fall to a neighbour is the regional slope and not noise.
        float hereHeight = context.Elevation;
        Vector2 downhill = Vector2.zero, sea = Vector2.zero;
        foreach (PlanetTile n in neighbours)
        {
            Tile other = Find.WorldGrid[n];
            Vector2 dir = Heading(Find.WorldGrid.GetHeadingFromTo(here, n));
            // Weight each neighbour by how much lower it is; higher neighbours push the other way. The fall counts by the
            // relief contrast of the two tiles: a foot slope between plain and hills is a landform the map shows, the tilt
            // between two plain tiles' coarse means is not. A coast is always a boundary.
            float weight = p == null || other.WaterCovered ? 1f
                : RegionalSlopeMath.NeighbourWeight(p.ReliefFor(context.Hilliness), p.ReliefFor(other.hilliness), p.uniformSlopeShare);
            downhill += dir * (hereHeight - Mathf.Max(WorldAltitude.At(n), 0f)) * weight;
            if (other.WaterCovered)
                sea += dir;
            context.Neighbours.Add((dir, false, other.WaterCovered));
        }
        if (sea.sqrMagnitude > 1e-6f)
        {
            context.SeaDirection = sea.normalized;
            downhill += context.SeaDirection * Mathf.Max(hereHeight, 1f) * neighbours.Count;
        }
        if (downhill.sqrMagnitude > 1e-6f)
        {
            context.Downhill = downhill.normalized;
            context.RegionalGradient = downhill.magnitude / Mathf.Max(1, neighbours.Count) / tileSpacingMetres;
        }

        if (tile is SurfaceTile surface && !surface.Rivers.NullOrEmpty()
            && tile.Mutators.Any(m => m.Worker is TileMutatorWorker_River))
        {
            // Same ordering vanilla uses to orient the river on the map: upstream links first, the downstream one last.
            // A single link is the river's upstream at a river mouth (by the sea) and its downstream at a headwater.
            // As in vanilla's confluence, a link to a water-covered tile (sea or lake) is the river's mouth, and every
            // link over land flows in, the widest being the main river.
            List<SurfaceTile.RiverLink> links = surface.Rivers.OrderBy(rl => -((SurfaceTile)Find.WorldGrid[rl.neighbor]).riverDist).ToList();
            List<SurfaceTile.RiverLink> toWater = links.Where(rl => Find.WorldGrid[rl.neighbor].WaterCovered).ToList();
            bool mouth = toWater.Count > 0 || (links.Count == 1 && context.SeaDirection != Vector2.zero);
            SurfaceTile.RiverLink downstream = toWater.Count > 0 ? toWater.First() : links.Last();
            List<SurfaceTile.RiverLink> upstream = toWater.Count > 0
                ? links.Where(rl => !toWater.Contains(rl)).OrderByDescending(rl => rl.river.widthOnMap).ToList()
                : mouth ? links : links.Take(links.Count - 1).ToList();
            context.HasRiver = true;
            context.RiverExit = toWater.Count == 0 && mouth ? context.SeaDirection : Heading(Find.WorldGrid.GetHeadingFromTo(here, downstream.neighbor));
            context.RiverExitWidth = links.Max(rl => rl.river.widthOnMap);
            foreach (SurfaceTile.RiverLink link in upstream)
            {
                int side = neighbours.IndexOf(link.neighbor);
                if (side >= 0)
                    context.Neighbours[side] = (context.Neighbours[side].heading, true, context.Neighbours[side].water);
                context.RiverInflows.Add(new RiverInflow
                {
                    From = Heading(Find.WorldGrid.GetHeadingFromTo(here, link.neighbor)),
                    Width = link.river.widthOnMap,
                    Flow = WorldFlow.At(link.neighbor),
                    Supply = p == null ? null : SupplyFrom(here, link.neighbor, p),
                });
            }
            context.RiverFlow = context.RiverInflows.Count > 0
                ? (context.RiverExit - context.RiverInflows[0].From).normalized
                : context.RiverExit;
            // A river's course is the world's to give: it enters where its upstream links lie and leaves toward its downstream
            // one. The map therefore slopes the way the river flows (not the other way round, with the river following
            // whatever slope the neighbours' elevations happen to give), and the fall is the river's own: from where it
            // comes (the mean of its upstream tiles, or this tile at a headwater) to where it goes (the downstream tile,
            // or the sea), over the tile centres between them. Water entering never has to climb to its exit.
            if (context.RiverFlow.sqrMagnitude > 1e-6f)
            {
                context.Downhill = context.RiverFlow.normalized;
                float upHeight = upstream.Count > 0 ? upstream.Average(rl => WorldAltitude.At(rl.neighbor)) : hereHeight;
                bool toSea = toWater.Count > 0 ? Find.WorldGrid[downstream.neighbor].PrimaryBiome == BiomeDefOf.Ocean : mouth;
                float downHeight = toSea ? 0f : Mathf.Max(WorldAltitude.At(downstream.neighbor), 0f);
                float tiles = upstream.Count > 0 ? 2f : 1f;
                context.RegionalGradient = Mathf.Max(MinRiverGradient, (upHeight - downHeight) / (tiles * tileSpacingMetres));
            }
            if (mouth)
            {
                context.Mouth = new RiverMouth
                {
                    Present = true,
                    DeltaFeature = tile.Mutators.Any(m => m.defName == "RiverDelta"),
                    Links = links.Count,
                    SeaDirection = context.SeaDirection != Vector2.zero ? context.SeaDirection : context.RiverExit,
                    Q = context.Flow,
                    Width = context.RiverExitWidth,
                };
            }
            Rand.PushState(Gen.HashCombineInt(Find.World.info.Seed, here.tileId));
            context.RiverCentre = new Vector2(Rand.Range(-0.2f, 0.2f), Rand.Range(-0.2f, 0.2f));
            Rand.PopState();
        }
        return context;
    }

    /// <summary>What the tile <paramref name="from"/> passes on to <paramref name="here"/> with its river (owner 2026-12-31), read from the world map.</summary>
    private static RiverSupply SupplyFrom(PlanetTile here, PlanetTile from, GeologyGenerationExtension p)
    {
        // The river's fall through the tile: from the tile its largest branch comes from, or from the tile itself where it rises there.
        PlanetTile above = from;
        int steps = 1;
        float largest = 0f;
        if (Find.WorldGrid[from] is SurfaceTile tile && !tile.Rivers.NullOrEmpty())
        {
            foreach (SurfaceTile.RiverLink link in tile.Rivers)
            {
                if (link.neighbor == here || Find.WorldGrid[link.neighbor].WaterCovered || ((SurfaceTile)Find.WorldGrid[link.neighbor]).riverDist <= tile.riverDist)
                    continue;
                float flow = WorldFlow.At(link.neighbor);
                if (flow <= largest)
                    continue;
                (above, steps, largest) = (link.neighbor, 2, flow);
            }
        }
        float leastFall = WorldAltitude.Active ? WorldAltitudeDef.Current.riverFall * steps : 0f;
        Hilliness hills = HillinessFor(Find.WorldGrid[from]);
        var supply = new RiverSupply
        {
            Slope = RiverSupply.SlopeOf(WorldAltitude.At(above) - Mathf.Max(WorldAltitude.At(here), 0f), leastFall, steps * p.tileSpacingMetres),
            LandSlope = (float)ValleyWidth.Gradient(p.ReliefFor(hills), p.LandformWavelengthFor(hills)),
            Rock = Find.World.NaturalRockTypesIn(from).Average(r => RockProperties.Of(r).strength),
        };
        // The land that drains to it.
        int[] downstream = WorldFlow.Downstream(from.Layer);
        List<int> catchment = downstream == null ? new List<int> { from.tileId } : RiverSupply.Catchment(downstream, from.tileId, here.tileId);
        (float tileArea, float flowUnit) = WorldFlow.TileAreas(from.Layer, p.tileSpacingMetres);
        float highest = 0f, warmth = 0f;
        foreach (int i in catchment)
        {
            var land = new PlanetTile(i, from.Layer);
            // A tile's height is its mean: its hills stand half their relief above that and its valleys as far below.
            highest = Mathf.Max(highest, WorldAltitude.At(land) + 0.5f * p.ReliefFor(HillinessFor(Find.WorldGrid[land])));
            warmth += WorldAltitude.TemperatureAt(land, Find.WorldGrid[land]);
        }
        supply.Area = catchment.Count * tileArea;
        supply.Relief = Mathf.Max(0f, highest - Mathf.Max(WorldAltitude.At(from), 0f) + 0.5f * p.ReliefFor(hills)) / 1000f;
        supply.Temperature = warmth / catchment.Count;
        supply.Water = WorldFlow.At(from) * flowUnit * 1e-6f; // millimetres a year over square kilometres
        supply.SetMud(p.terrainChannels.supply);
        supply.Gravel = GravelAt(from, here, p);
        return supply;
    }

    /// <summary>
    /// Median size (m) of the gravel in the rivers of a tile: what its own land and every tile upstream give, worn on the way
    /// (<see cref="Principles.SedimentTransport.RiverGravel"/>). Steeper land gives more in proportion to its slope. Water gives none.
    /// </summary>
    private static float GravelAt(PlanetTile outlet, PlanetTile without, GeologyGenerationExtension p)
    {
        RiverGravelSettings settings = p.terrainChannels.gravel;
        int[] downstream = WorldFlow.Downstream(outlet.Layer);
        var steps = new List<int> { 0 };
        List<int> tiles = downstream == null ? new List<int> { outlet.tileId } : RiverSupply.Catchment(downstream, outlet.tileId, without.tileId, out steps);
        var land = new List<(double size, double supply, double distance)>();
        for (int k = 0; k < tiles.Count; k++)
        {
            var at = new PlanetTile(tiles[k], outlet.Layer);
            Tile tile = Find.WorldGrid[at];
            if (tile.WaterCovered)
                continue;
            Hilliness hills = HillinessFor(tile);
            double slope = ValleyWidth.Gradient(p.ReliefFor(hills), p.LandformWavelengthFor(hills));
            float rock = Find.World.NaturalRockTypesIn(at).Average(r => RockProperties.Of(r).strength);
            land.Add((settings.SizeFrom(slope, rock), slope, (double)steps[k] * p.tileSpacingMetres));
        }
        return (float)Principles.SedimentTransport.RiverGravel(land, settings.wearPerKilometre / 1000.0);
    }

    /// <summary>
    /// The tile's hilliness for terrain generation. Some mutators (plateau, cliffs) force vanilla's noise flat so it
    /// can't disturb their shape; that doesn't apply to landforms the geology models, so those keep the world's value.
    /// </summary>
    private static Hilliness HillinessFor(Tile tile)
    {
        foreach (TileMutatorDef mutator in tile.Mutators)
        {
            if (mutator.hillinessForElevationGen != Hilliness.Undefined && !FeatureTypeDef.Models(mutator))
                return mutator.hillinessForElevationGen;
        }
        return tile.hilliness;
    }

    /// <summary>World heading in degrees (0 = north, 90 = east) as a map-space unit vector.</summary>
    public static Vector2 Heading(float degrees)
    {
        float r = degrees * Mathf.Deg2Rad;
        return new Vector2(Mathf.Sin(r), Mathf.Cos(r));
    }
}
