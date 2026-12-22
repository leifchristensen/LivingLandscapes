using System;
using System.Collections.Generic;
using System.Linq;
using LivingLandscapes.DevTools;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace LivingLandscapes.Geology;

/// <summary>Tuning for geological terrain, set on the height layer Def in XML. Lengths in metres.</summary>
public class GeologyGenerationExtension : DefModExtension
{
    /// <summary>Metres per map cell. A twin bed is 2 x 1 cells, so a cell is about 1 m.</summary>
    public float cellSize = 1f;

    /// <summary>Height difference between the lowest and highest ground on a map, by tile hilliness.</summary>
    public float reliefFlat = 4f;
    public float reliefSmallHills = 20f;
    public float reliefLargeHills = 70f;
    public float reliefMountainous = 180f;
    public float reliefImpassable = 300f;

    /// <summary>How the sea and the land by it are shaped where a coast mutator paints water.</summary>
    public CoastlineExtension coast = new CoastlineExtension();

    /// <summary>Distance between neighbouring world tile centres, used for the regional slope.</summary>
    public float tileSpacingMetres = 30000f;

    /// <summary>
    /// Share of a neighbour's fall a map inherits when both tiles have the same hilliness (<see cref="RegionalSlopeMath"/>).
    /// 0: a plain among plains (hills among hills) takes no regional slope; its own valleys and rises shape it.
    /// </summary>
    public float uniformSlopeShare = 0f;

    /// <summary>Typical spacing of ridges and valleys on hilly and mountainous land.</summary>
    public float landformWavelength = 300f;

    /// <summary>
    /// The main swell's spacing on flat land and on small hills (metres). Compressed to map scale like the relief: a plain
    /// holds two or three gentle rises and lows, so no half of the map drains while the other collects its water.
    /// </summary>
    public float landformWavelengthFlat = 125f;
    public float landformWavelengthSmallHills = 200f;

    /// <summary>
    /// A second, shorter landform scale: spurs, knolls and side hollows on the hillsides between the main ridges and
    /// valleys. Its wavelength (metres) and its share of the uplift. Erosion then cuts gullies around them, so slopes
    /// are not single even planes and cliff lines bend and break with the ground.
    /// </summary>
    public float detailWavelength = 100f;
    public float detailUplift = 0.3f;

    /// <summary>Ruggedness of the uplift pattern (0 smooth swells, 1 sharp ridges); mountains use the upper value.</summary>
    public float ridgedness = 0.2f;
    public float ridgednessMountains = 0.6f;

    /// <summary>Grid spacing of the erosion model; the result is interpolated to map cells.</summary>
    public float erosionCellSize = 2f;

    /// <summary>
    /// The erosion model covers a region this many times the map's width, centred on it, with base level at the
    /// region's edges. The map is a window into that region, so valleys and ridges continue past its edges.
    /// </summary>
    public float regionScale = 2.5f;

    public int erosionIterations = 120;

    /// <summary>Stream-power erodibility (dimensionless model units): higher cuts more, narrower valleys.</summary>
    public float erodibility = 0.02f;

    /// <summary>Stream-power area exponent m (concavity m/n with n = 1); 0.4-0.6 in real rivers.</summary>
    public float areaExponent = 0.5f;

    /// <summary>Hillslope diffusion (model units): higher rounds ridges and widens valleys.</summary>
    public float hillslopeDiffusion = 0.12f;

    /// <summary>
    /// Fluvial deposition, G in the erosion-deposition law (Davy and Lague 2009; Yuan et al. 2019): each step a cell keeps
    /// G x (sediment it receives) / (its drainage area). 0 is the detachment-limited stream power law (no deposits); about 1
    /// balances them, so rivers drop their load where their slope eases and build plains and deltas.
    /// </summary>
    public float deposition = 1f;

    /// <summary>
    /// Rule R26: the sea keeps river sediment only while sea level stands still, the last share of the run (modern deltas formed in the
    /// last ~7 000 years of stable sea level). Earlier the sea only carries what reaches it away. With deltaWaveEnergy and
    /// waveEnergyReference this sets the size of a delta on the map: the one scale (never per hilliness), tuned on the 12-case battery.
    /// </summary>
    public float stillstandShare = 0.03f;

    /// <summary>
    /// ONE constant for every map and every river (rule R24, one deposit scale): metres of sea floor, summed over the cells of the jet, that a
    /// reference river (the Large class) delivers to its mouth in one pass of the stillstand window. A river delivers this times its discharge
    /// against the reference's (width squared, hydraulic geometry), so a Huge river builds more than a Large one on the same coast and the order is
    /// a result, not set per map. The model's own load has no physical size, so only the shares between mouths come from it.
    /// </summary>
    public float seaMetresPerReferenceRiver = 70f;

    /// <summary>Map width (cells) of the reference river, the Large class (worldRiverWidth 14 -> 12): its discharge weight is 1; a Huge river (24) is 4, a River (6) a quarter.</summary>
    public float seaReferenceRiverWidth = 12f;

    /// <summary>
    /// Rule R27 (stand-in until each shore cell has its own wave exposure, step D5): wave energy 0..1 at a river mouth. Tiles with the
    /// RiverDelta feature are river-dominated, sheltered places (low energy); a coast tile with a river but no such feature meets the open
    /// sea (higher). The waves' capacity at the biggest mouth is (energy / waveEnergyReference) x that mouth's own delivered load, so the river-to-wave ratio R there is waveEnergyReference / energy: 4.5 at a sheltered delta tile, 0.5 on an open coast.
    /// </summary>
    public float deltaWaveEnergy = 0.1f;
    public float openWaveEnergy = 0.9f;
    public float waveEnergyReference = 0.45f;

    /// <summary>The farthest the sea fill's jet reaches from the mouth, in map cells: a delta lobe stays inside the map (plan: 40 to 60 cells deep). A rule tracked in #311.</summary>
    public float seaJetMaxReach = 50f;
    /// <summary>Open sea the lobe leaves between its tip and the map edge along the river's direction, in map cells, so the river ends in water on the map. A rule tracked in #311.</summary>
    public float seaJetWindowMargin = 8f;
    /// <summary>
    /// The mouth jet on the sea floor (principle P27, the settling law the map-drawing step uses; layer 21, issue #274): the river enters at
    /// the Manning speed of its mouth, the jet slows by bed drag and by spreading seaJetSpread per cell along its axis, and each grain class of
    /// terrainChannels.sediment settles over its own length u d / w_s. What is still suspended at the reach leaves with the sea (washload).
    /// </summary>
    public float seaJetSpread = 0.12f;

    /// <summary>What the erosion model remembers for the shore pass (issue #186); all off by default.</summary>
    public ErosionKeeps erosionKeeps = new ErosionKeeps();


    /// <summary>How much more the upslope side of the region is uplifted than the downslope side.</summary>
    public float regionalUpliftBias = 0.5f;

    /// <summary>
    /// Antecedent drainage: a world river is older than the relief around it and keeps cutting down as the land rises, so the
    /// erosion model starts with each world river already flowing from where it enters, through the meeting point the world gives,
    /// to its exit (a course falling to base level, antecedentDepth of the starting relief below the ground). Uplift, stream power
    /// and deposition then keep or change it like any other channel. Without it a river follows the region's own slope and can
    /// leave the map before the rivers of a confluence meet.
    /// </summary>
    public bool antecedentRivers = true;
    public float antecedentDepth = 0.5f;

    /// <summary>The channel network: where channels start and how wide each is (V1-V3).</summary>
    public RiverNetworkSettings network = new RiverNetworkSettings();

    /// <summary>Channels from the landform's own drainage: where they form, hydraulic geometry and noise.</summary>
    public TerrainChannelSettings terrainChannels = new TerrainChannelSettings();

    /// <summary>Tilted rock beds and joints: hard beds resist erosion, soft beds wear away (sizes in map cells).</summary>
    public RockStrataSettings strata = new RockStrataSettings();

    /// <summary>Small-scale roughness added after erosion (boulders, hummocks).</summary>
    public float microRelief = 0.3f;
    public float microWavelength = 6f;

    /// <summary>Spacing (metres) of the main ridges and valleys for a hilliness.</summary>
    public float LandformWavelengthFor(Hilliness hilliness)
    {
        switch (hilliness)
        {
            case Hilliness.Flat: return landformWavelengthFlat;
            case Hilliness.SmallHills: return landformWavelengthSmallHills;
            default: return landformWavelength;
        }
    }

    public float ReliefFor(Hilliness hilliness)
    {
        switch (hilliness)
        {
            case Hilliness.Flat: return reliefFlat;
            case Hilliness.SmallHills: return reliefSmallHills;
            case Hilliness.LargeHills: return reliefLargeHills;
            case Hilliness.Mountainous: return reliefMountainous;
            case Hilliness.Impassable: return reliefImpassable;
            default: return reliefSmallHills;
        }
    }
}

/// <summary>
/// What the erosion model remembers beyond the terrain it carves (issue #186, HYDRO-A design): the grain of the
/// sediment it deposits (G1), the sediment it delivers to the sea (G2), and loose ground in the exported erodibility
/// (G4). All off by default: with none on, the model runs its old arithmetic and exports exactly what it always did.
/// Dev: -ll-erosion-keeps=grain,sea,loose|none|all switches them on for a test run.
/// </summary>
public class ErosionKeeps
{
    /// <summary>Track the grain of the sediment through deposition and export it per map cell (G1): the shore pass builds its beaches from it.</summary>
    public bool depositGrain;

    /// <summary>Keep the load each base-level cell hands to the sea, with its grain (G2): the shore pass feeds its nearshore drift from it.</summary>
    public bool seaSupply;

    /// <summary>Write loose ground (river deposit) into the exported erodibility (G4); the model's own K is untouched.</summary>
    public bool looseGround;

    /// <summary>
    /// Grain of the sediment a world river brings in from beyond the region. Its load is the yield of its whole
    /// catchment, mostly gentle lowland ground, so finer than what the region's own steep cells supply; 0.42 sits
    /// between a graded lowland river's load and the model's typical upland supply (tuned with the C6 runs).
    /// </summary>
    public float inflowGrain = 0.42f;

    /// <summary>
    /// Erodibility K of ground buried completely by river deposits, used only in the exported erodibility when
    /// <see cref="looseGround"/> is on (G4); the model's own K is untouched. 8 sits between loose sand's critical
    /// shear stress (~1 Pa) and soil's (~10 Pa), well below rock's 100-1000 Pa (TerrainChannels.Impact.cs:27-31):
    /// deposits erode an order of magnitude easier than the bed under them.
    /// </summary>
    public float kLoose = 8f;

    /// <summary>Thickness of river deposits (metres) at which the ground counts as fully loose (G4).</summary>
    public float looseDepth = 1f;
}

/// <summary>
/// "On" mode height: generates the terrain of the map's slice of the world from geological principles, in metres
/// above sea level. A region larger than the map is modelled and the map cut from its centre, because a map is a
/// small window into a world tile. Rock is uplifted (more on the upslope side of the region), rivers incise by the
/// stream-power law (implicit scheme of Braun and Willett 2013), and hillslopes creep (linear diffusion). Water
/// leaves the region through its edges facing downhill, the sea side and the river's exit; a world river enters as
/// extra discharge on its upstream edge, so it carves its own valley. The map window is then scaled to the relief
/// the tile's hilliness allows.
/// </summary>
public static class LandscapeGenerator
{
    /// <param name="rockStrength">Strength (0..1) of the rock beneath each map cell, from <paramref name="strata"/>.</param>
    /// <param name="rock">Rock type beneath each map cell (null where the tile has no rock types).</param>
    /// <param name="channels">The channel network crossing the map, larger channels first (see <see cref="RiverNetwork"/>).</param>
    /// <param name="water">The map's water regime (Docs/WATER-REGIMES.md), or null if no regime matches.</param>
    /// <summary>Relief (metres) and plains feature of the map generated last, for the log.</summary>
    public static float Relief;
    public static FeatureTypeDef PlainsFeature;

    /// <summary>Where the feature regions of the map generated last lie.</summary>
    public static PlannedRegions Regions { get; private set; }

    /// <summary>The erosion model's sediment ledger of the map generated last (the Delta report prints its closure).</summary>
    public static ErosionLedger LastLedger;

    /// <summary>The sea is kept open round the river's exit as built within this many model cells, so the river ends in water.</summary>
    private const float ExitOpenRadiusModelCells = 1.5f;

    public static float[] Generate(Map map, GeologyGenerationExtension p, out WorldContext world, out WaterRegimeDef water,
        out List<ChannelCourse> channels, out RockStrata strata, out float[] rockStrength, out ThingDef[] rock, out int[] rockStage, out ErosionFields erosion)
    {
        world = WorldContext.For(map, p.tileSpacingMetres, p);
        Coastline.LastBuilt = null;
        GenerationWatch = System.Diagnostics.Stopwatch.StartNew();
        Coastline.ExitSea = null;
        Coastline.OriginalWater = null;
        LastLedger = null;
        water = WaterRegimes.Select(map, world);
        int sizeX = map.Size.x, sizeZ = map.Size.z;
        float metresPerModelCell = Mathf.Max(p.erosionCellSize, p.cellSize);
        float mapCellsPerModelCell = metresPerModelCell / p.cellSize;
        float regionScale = Mathf.Max(1f, p.regionScale);
        int gx = Mathf.Max(8, Mathf.CeilToInt(sizeX * regionScale / mapCellsPerModelCell) + 1);
        int gz = Mathf.Max(8, Mathf.CeilToInt(sizeZ * regionScale / mapCellsPerModelCell) + 1);
        // Model coordinates of map cell (0, 0): the map sits in the middle of the region.
        float originX = (gx - 1) * 0.5f - sizeX * 0.5f / mapCellsPerModelCell;
        float originZ = (gz - 1) * 0.5f - sizeZ * 0.5f / mapCellsPerModelCell;

        WorldContext tile = world;
        WaterRegimeDef regime = water;
        // The river centre in model cells: rivers enter and leave along rays from it, as vanilla lays them.
        var riverCentre = new Vector2(originX + (0.5f + world.RiverCentre.x) * sizeX / mapCellsPerModelCell,
                                      originZ + (0.5f * sizeZ + world.RiverCentre.y * sizeX) / mapCellsPerModelCell);
        var mapWindow = new Rect(originX, originZ, sizeX / mapCellsPerModelCell, sizeZ / mapCellsPerModelCell);
        // The sea, on the model's grid, is the base level rivers grade to, and its depth (metres, Coastline's sea floor profile)
        // the room their sediment fills. Draws no random number.
        float[] seaDepth = null, seaGrade = null;
        void SeaOnModel()
        {
            if (!Coastline.TryOffshore(map, out System.Func<float, float, float> offshoreAt))
                return;
            var seaCell = new bool[gx * gz];
            for (int z = 0; z < gz; z++)
            {
                for (int x = 0; x < gx; x++)
                    seaCell[z * gx + x] = offshoreAt((x - originX) * mapCellsPerModelCell, (z - originZ) * mapCellsPerModelCell) > 0f;
            }
            float[] fromLand = GridMath.DistanceTo(i => !seaCell[i], gx, gz);
            seaDepth = new float[gx * gz];
            for (int i = 0; i < seaDepth.Length; i++)
                seaDepth[i] = seaCell[i] ? Mathf.Max(0.01f, p.coast.SeaDepth(fromLand[i] * mapCellsPerModelCell, tile.Hilliness)) : 0f;
            // Ground beside base level is graded (P1): the uplift fades to nothing toward the sea over the coastal plain.
            float plainWidth = p.coast.PlainWidthFor(tile.Hilliness);
            float[] fromSeaModel = GridMath.DistanceTo(i => seaCell[i], gx, gz);
            seaGrade = new float[gx * gz];
            for (int i = 0; i < seaGrade.Length; i++)
                seaGrade[i] = seaCell[i] ? 1f : CoastMath.PlainUplift(fromSeaModel[i] * mapCellsPerModelCell, plainWidth);
        }
        // Where the world rivers enter and leave (world facts, the grid and the coast only; no random number).
        var entryInflows = new List<int>();
        List<(int cell, float width)> entries = null;
        List<float> entryFlows = null;
        int riverExit = -1, exitOnWindow = -1;
        void Ends()
        {
            RiverEnds(tile, regime, gx, gz, riverCentre, out entries, out entryFlows, out riverExit, seaDepth, mapWindow, entryInflows);
            // Where the world says the river leaves the map window: the course passes through it on its way to the region's exit.
            exitOnWindow = riverExit >= 0 ? EdgeCellToward(tile.RiverExit, gx, gz, riverCentre, mapWindow) : -1;
            if (exitOnWindow >= 0 && (new Vector2(riverExit % gx, riverExit / gx) - riverCentre).sqrMagnitude
                <= (new Vector2(exitOnWindow % gx, exitOnWindow / gx) - riverCentre).sqrMagnitude)
                exitOnWindow = riverExit; // the sea comes first, inside the window
        }
        // The world river's band is drawn from the world map before the regions (design PHASE2-DESIGN.md 4.2).
        bool corridor = world.HasRiver;
        var modelGrid = new ModelGrid(gx, gz, sizeX, sizeZ, originX, originZ, mapCellsPerModelCell);
        WorldRiverBand band = null;
        FeatureRegion bandValley = null;
        if (corridor)
        {
            SeaOnModel();
            Ends();
            band = WorldRiverBand.Draw(map, world, entries, entryInflows, riverCentre, exitOnWindow, riverExit, seaDepth, modelGrid,
                p.network.worldRiverWidth);
        }

        // The feature regions, planned before terrain (FEATURE-REGIONS.md): they only change conditions the erosion model reads.
        var plan = new FeaturePlan(map, world, water, band?.FractionPieces);
        Vector2 MapPosition(int x, int z) => new Vector2((x - originX) * mapCellsPerModelCell, (z - originZ) * mapCellsPerModelCell);
        Vector2 Fraction(int x, int z)
        {
            Vector2 m = MapPosition(x, z);
            return FeatureShapeMath.MapFraction(m.x, m.y, sizeX, sizeZ);
        }
        ConditionFields conditions = UpliftField(world, p, gx, gz, metresPerModelCell, plan, Fraction);
        // Rock beds, in map cells around the map's centre; heights in cells above the lowest ground.
        // A plains feature (butte, escarpment, bluffs) stands above or cuts below the tile's own relief.
        float relief = p.ReliefFor(world.Hilliness) + plan.ExtraRelief;
        Relief = relief;
        PlainsFeature = plan.PlainsFeature;
        float reliefCells = relief / p.cellSize;
        // Beds are built for the height the plan asked for, also when a test switch keeps a feature from acting.
        float bedReliefCells = (p.ReliefFor(world.Hilliness) + plan.PlannedExtraRelief) / p.cellSize;
        float extent = Mathf.Max(gx, gz) * mapCellsPerModelCell * 0.75f;
        strata = new RockStrata(p.strata, FeatureSwitches.RocksOf(map), new Vector2(sizeX * 0.5f, sizeZ * 0.5f), extent, bedReliefCells,
            world.Hilliness);
        var sites = new RockStrata.Site[gx * gz];
        for (int z = 0; z < gz; z++)
        {
            for (int x = 0; x < gx; x++)
                sites[z * gx + x] = strata.At((x - originX) * mapCellsPerModelCell, (z - originZ) * mapCellsPerModelCell);
        }
        if (band != null)
        {
            // The valley's width along the band from the land it crosses, as it would be without the regions placed along the river.
            FeatureRegion valley = plan.Regions.FirstOrDefault(r => r.type == FeatureTypeDefOf.LL_WorldRiverValley && r.kind == ShapeKind.Polyline);
            bandValley = valley;
            var alongRiver = new HashSet<int>();
            for (int r = 0; r < plan.Regions.Count; r++)
            {
                if (plan.Regions[r].kind == ShapeKind.Polyline)
                    alongRiver.Add(r);
            }
            ConditionFields withoutRiver = conditions.Without(alongRiver.Contains);
            withoutRiver.grade = seaGrade;
            IEnumerable<FeatureRegion> others = plan.Regions.Where(r => r.kind == ShapeKind.Polyline && r != valley);
            // Means over the time samples at which the model re-reads its conditions (design 5.1): every StrataUpdateInterval iterations,
            // when the rock beds are read again; a single sample when no contribution has a time window.
            var times = new List<float> { 0f };
            if (withoutRiver.ChangeDuringRun)
            {
                for (int it = StrataUpdateInterval; it < p.erosionIterations; it += StrataUpdateInterval)
                    times.Add(it / (float)p.erosionIterations);
            }
            float[] meanUplift = new float[gx * gz], meanErodibility = new float[gx * gz], meanRegionErodibility = new float[gx * gz];
            float[] u = new float[gx * gz], k = new float[gx * gz];
            foreach (float t in times)
            {
                withoutRiver.UpliftAt(t, u);
                withoutRiver.ErodibilityAt(t, k);
                // The rock beds under each model cell, read at the height the land would stand at from its uplift (no ground
                // exists yet; the model reads them at its height over its highest, the same share of the relief).
                float upliftTop = Mathf.Max(1e-6f, u.Max());
                for (int i = 0; i < u.Length; i++)
                {
                    meanUplift[i] += u[i] / times.Count;
                    meanRegionErodibility[i] += k[i] / times.Count;
                    meanErodibility[i] += k[i] * strata.Erodibility(sites[i], u[i] / upliftTop * reliefCells) / times.Count;
                }
            }
            float[] seaNow = seaDepth;
            var land = new LandMeans(meanUplift, meanErodibility, i => seaNow == null || seaNow[i] <= 0f, gx, gz);
            // The valley's bends grow in that rock, by the law the river bends by (owner 2026-12-17), and the regions are laid along them.
            float highest = Mathf.Max(1e-6f, meanUplift.Max());
            int CellAt(Vector2 m) => Mathf.Clamp(Mathf.RoundToInt(m.y), 0, gz - 1) * gx + Mathf.Clamp(Mathf.RoundToInt(m.x), 0, gx - 1);
            RockStrata beds = strata;
            float StrengthAt(Vector2 m) => beds.Strength(sites[CellAt(m)], meanUplift[CellAt(m)] / highest * reliefCells);
            float regionK = Mathf.Max(1e-6f, meanRegionErodibility.Max());
            var reach = new Dictionary<string, float>();
            float SinuosityAt(Vector2 m, float channel)
            {
                // The channel regimes, read with what is known before there is ground: the river's own discharge, the valley width law
                // and the rock. A world river's bed is nearly level at map scale, so the slope is taken as 0.
                reach["Discharge"] = Mathf.Log10(Mathf.Max(1f, Principles.HydraulicGeometry.DischargeForWidthFloat(channel, p.terrainChannels.widthPerSqrtDischarge)));
                reach["Slope"] = 0f;
                reach["BankStrength"] = StrengthAt(m);
                reach["Confinement"] = band.TileValleyInChannelWidths(p, tile.Hilliness, p.network.worldRiverWidth, modelGrid, channel);
                return WaterRegimes.Nudges(reach, regime, out _).sinuosity;
            }
            bool centreFeature = regime != null && (regime.basinUpliftDrop > 0f || regime.knobErodibility < 1f);
            band.Grow(modelGrid, centreFeature, p.terrainChannels.meander, m => (1f - StrengthAt(m)) * meanRegionErodibility[CellAt(m)] / regionK, SinuosityAt);
            foreach (FeatureRegion along in plan.Regions.Where(r => r.kind == ShapeKind.Polyline))
                FeaturePlan.LayBand(along, band.FractionPieces);
            string widths = band.SetValleyWidths(valley, others, land, modelGrid, p, world.Hilliness, p.network.worldRiverWidth);
            // The water regime's basin or knob at the river centre is sized from the valley's width there (design 5.1).
            if (valley != null)
                plan.ResizeRegimeCentre(map, water, WorldRiverBand.OuterExtentNear(valley, modelGrid, riverCentre) * mapCellsPerModelCell
                * (float)(ValleyWidth.HalfStrengthShare / sizeX));
            Log.Message($"[LivingLandscapes] World river band: {band.ModelPieces.Count} courses, {widths}.");
            // The regions laid again with the band's widths; the background is kept (it drew the random numbers).
            ConditionFields banded = plan.Fields(gx, gz, Fraction);
            banded.background = conditions.background;
            conditions = banded;
        }
        // Where each region lies, kept for the dev overlay and the test exports; the generator does not read it.
        Regions = new PlannedRegions(plan, conditions, sizeX, sizeZ, gx, gz, MapPosition);

        if (!corridor)
            SeaOnModel();
        conditions.grade = seaGrade;
        // The sea as the model's own state: a mutable mask and a floor in metres (below 0) that rises where the sea keeps river sediment.
        SeaState sea = seaDepth != null ? new SeaState(gx, gz, seaDepth) : null;
        // Every region's contribution combined by its condition's rule, then the limits last, over the whole map (at the run's start).
        float[] uplift = conditions.UpliftAt(0f);
        float[] erodibility = conditions.ErodibilityAt(0f);
        if (!corridor)
            Ends();
        // Cells at base level from the start: the sea and the river's exit.
        var fixedOutlet = new bool[gx * gz];
        for (int i = 0; i < fixedOutlet.Length; i++)
            fixedOutlet[i] = (seaDepth != null && seaDepth[i] > 0f) || i == riverExit;
        float[] inflow = new float[gx * gz];
        float cellsPerTile = Mathf.Pow(p.tileSpacingMetres / metresPerModelCell, 2f);
        float rainfall = Mathf.Max(1f, map.TileInfo.rainfall);
        // A world river brings the catchment its own upstream flow implies (P2 routing, mass conservation; issue #274, no floor):
        // vanilla's world flow in tiles of this tile's rainfall, times the model cells in a tile (the map-scale factor, here).
        // Where vanilla's world flow cannot be worked out, WorldFlow gives the upstream tile's own rainfall: about one tile of
        // catchment. The course's receivers carry the water to the exit whatever the inflow (invariant 7 does not rest on it).
        for (int k = 0; k < entries.Count; k++)
            inflow[entries[k].cell] += Principles.DrainageNetwork.DrainageAreaFromFlowFloat(entryFlows[k], rainfall) * cellsPerTile;

        float[] courseFlow = null;
        int[] courseReceiver = null;
        float[] courseBed = null;
        // Where each world river's course starts: at the map window's edge crossing for a river that enters; a river that rises
        // on the map (headwater, no entry) starts at its source, the river centre. Either way the course runs on to the exit.
        var courseStarts = entries.Select(e => e.cell).ToList();
        if (courseStarts.Count == 0 && riverExit >= 0)
        {
            int source = Mathf.Clamp(Mathf.RoundToInt(riverCentre.y), 0, gz - 1) * gx + Mathf.Clamp(Mathf.RoundToInt(riverCentre.x), 0, gx - 1);
            if (!fixedOutlet[source])
                courseStarts.Add(source);
        }
        float[] floor = p.antecedentRivers && riverExit >= 0 && courseStarts.Count > 0
            ? AntecedentCourses(courseStarts, riverCentre, exitOnWindow, riverExit, uplift, fixedOutlet, gx, gz, p.antecedentDepth, inflow,
                0f, out courseFlow, out courseReceiver, out courseBed, band?.BentEntryLegs, band?.BentExitLeg) : null;
        // The valley's half-width along the course (model cells): the band's own width there; one width where the plan formed no valley region.
        float fixedHalfWidth = (FeatureTypeDefOf.LL_WorldRiverValley.shape.size + FeatureTypeDefOf.LL_WorldRiverValley.shape.edge) * sizeX / mapCellsPerModelCell;
        FeatureRegion widthValley = bandValley;
        System.Func<int, float> valleyHalfWidth = widthValley != null
            ? c => WorldRiverBand.OuterExtentNear(widthValley, modelGrid, modelGrid.At(c))
            : c => fixedHalfWidth;
        System.Action<float[], float[]> baseLevels = ModelBaseLevels(world, sea, floor, entries, riverExit, gx, gz, valleyHalfWidth, riverCentre);
        // Dev: -ll-export-raw also writes the model's own grid (DevTools/ErosionGridExport).
        ErosionGridExport.Begin();
        System.Action<int, float[], int[], float[], float[]> observe = null;
        if (ErosionGridExport.Enabled)
        {
            ErosionGridExport.Note($"model {gx}x{gz}, {mapCellsPerModelCell:F3} map cells per model cell, map window origin ({originX:F2}, {originZ:F2}), " +
                                   $"meeting ({riverCentre.x:F2}, {riverCentre.y:F2}), exit {riverExit % gx},{riverExit / gx}, " +
                                   $"entries {string.Join(" ", entries.Select(e => $"{e.cell % gx},{e.cell / gx}"))}, downhill ({world.Downhill.x:F2}, {world.Downhill.y:F2}), " +
                                   $"regional gradient {world.RegionalGradient:F5}, iterations {p.erosionIterations}, " +
                                   $"entry inflow {string.Join(" ", entries.Select(e => inflow[e.cell].ToString("G3")))} model cells (region {gx * gz})");
            ErosionGridExport.Write("Uplift", uplift, gx, gz);
            ErosionGridExport.Write("Erodibility", erodibility, gx, gz);
            ErosionGridExport.Write("Floor", floor, gx, gz);
            observe = (iteration, hNow, receiverNow, areaNow, rockKNow) =>
            {
                ErosionGridExport.Write($"H_{iteration}", hNow, gx, gz);
                ErosionGridExport.Write($"Receiver_{iteration}", receiverNow, gx, gz);
                ErosionGridExport.Write($"Area_{iteration}", areaNow, gx, gz);
                ErosionGridExport.Write($"RockK_{iteration}", rockKNow, gx, gz);
            };
        }
        // Dev: -ll-erosion-keeps=grain,sea,loose|none|all switches on what the erosion model remembers (issue #186).
        if (GenCommandLine.TryGetCommandLineArg("ll-erosion-keeps", out string keepsArg))
        {
            bool all = keepsArg == "all";
            p.erosionKeeps.depositGrain = all || keepsArg.Contains("grain");
            p.erosionKeeps.seaSupply = all || keepsArg.Contains("sea");
            p.erosionKeeps.looseGround = all || keepsArg.Contains("loose");
        }
        // Dev: -ll-sea-fill=off keeps the sea a fixed base level, as before deltas (temporary, for A/B; removed in step D6).
        bool seaFillOn = !(GenCommandLine.TryGetCommandLineArg("ll-sea-fill", out string seaFillArg) && seaFillArg == "off");
        // Waves at the mouth (rule R27): sheltered with the RiverDelta tile feature, open without it.
        float waveEnergy = world.Mouth.DeltaFeature ? p.deltaWaveEnergy : p.openWaveEnergy;
        var seaSettings = new SeaFillPass.Settings
        {
            WaveShare = waveEnergy / Mathf.Max(1e-6f, p.waveEnergyReference),
            SpreadRate = p.seaJetSpread,
            MapCellsPerModelCell = mapCellsPerModelCell, MetresPerModelCell = metresPerModelCell,
            ManningN = p.terrainChannels.impact.manningN, Sediment = p.terrainChannels.sediment,
            ReferenceWidthModelCells = Mathf.Max(1f, (world.Mouth.Present ? world.Mouth.Width : world.RiverExitWidth) / mapCellsPerModelCell),
            WindowMinX = mapWindow.xMin, WindowMinZ = mapWindow.yMin, WindowMaxX = mapWindow.xMax, WindowMaxZ = mapWindow.yMax,
            WindowMargin = p.seaJetWindowMargin / mapCellsPerModelCell,
            MaxReach = p.seaJetMaxReach / mapCellsPerModelCell, KeepExit = riverExit, MetresPerReferenceRiver = p.seaMetresPerReferenceRiver, ReferenceRiverWidthMapCells = p.seaReferenceRiverWidth,
        };
        long erosionStart = System.Diagnostics.Stopwatch.GetTimestamp();
        float[] h = Erode(uplift, erodibility, baseLevels, inflow, sea, seaFillOn, seaSettings, relief, gx, gz, p, strata, sites, reliefCells, out int[] receiver,
            out float[] area, out float modelTop, out float[] baseLevel, out float[] deposited, out ErosionKeepsOutput keeps, out ErosionLedger ledger,
            floor, observe, WaterBalance.LakeShare(map, out _), courseFlow, courseReceiver, courseBed,
            conditions.ChangeDuringRun ? conditions : null);
        LastLedger = ledger;
        GenerationTimes.ErosionMs = GenerationTimes.Since(erosionStart);
        // The river's exit as built: land the sea fill put in front of the exit is crossed by the river down to the first sea still open.
        int exitAsBuilt = riverExit;
        if (sea != null && riverExit >= 0)
        {
            var crossed = new List<int>();
            exitAsBuilt = SeaExit.Extend(sea, receiver, area, h, riverExit, crossed);
            if (exitAsBuilt != riverExit)
            {
                if (courseReceiver != null)
                {
                    int prev = riverExit;
                    foreach (int c in crossed)
                    {
                        courseReceiver[prev] = c;
                        prev = c;
                    }
                    courseReceiver[prev] = exitAsBuilt;
                    courseReceiver[exitAsBuilt] = -1;
                }
                Log.Message($"[LivingLandscapes] River exit as built (D3): the sea fill walled in the exit at {riverExit % gx},{riverExit / gx}; the world river runs {crossed.Count + 1} model cells on across the new land to the sea at {exitAsBuilt % gx},{exitAsBuilt / gx}, " +
                            $"over the barrier's lowest gap (highest ground crossed {crossed.Append(exitAsBuilt).Max(c => h[c]):F3} model height units, exit {h[riverExit]:F3}).");
            }
        }
        ErosionGridExport.Write("BaseLevel", baseLevel, gx, gz);
        Log.Message($"[LivingLandscapes] Erosion model base levels (#97), edge cells draining per side: {Outlets.EdgeSummary(baseLevel, h, gx, gz)}.");
        // The map's edge drains where the model's water there flows on out of the map (#97, ADR 0001).
        Vector2 ToMap(int c) => new Vector2((c % gx - originX) * mapCellsPerModelCell, (c / gx - originZ) * mapCellsPerModelCell);
        if (sea != null && exitAsBuilt >= 0)
            Coastline.ExitSea = (ToMap(exitAsBuilt), mapCellsPerModelCell * ExitOpenRadiusModelCells);
        MapEdgeOpen = Outlets.MapEdgesFromModel(sizeX, sizeZ, receiver,
            (x, z) => Mathf.Clamp(Mathf.RoundToInt(originZ + z / mapCellsPerModelCell), 0, gz - 1) * gx
                      + Mathf.Clamp(Mathf.RoundToInt(originX + x / mapCellsPerModelCell), 0, gx - 1),
            ToMap);
        // The map's edge toward a tile a world river comes from never drains (owner-authorized rule, 2026-12-12; the
        // same rule as the model's border in ModelBaseLevels). The water the world brings in there must run on over the map.
        MapEdgeUpstream = null;
        if (world.HasRiver)
        {
            // Seen from where the world rivers meet, as the model's border is (the same sectors).
            MapEdgeUpstream = world.UpstreamEdge(sizeX, sizeZ, new Vector2(sizeX * (0.5f + world.RiverCentre.x), 0.5f * sizeZ + world.RiverCentre.y * sizeX));
            int closedUpstream = 0;
            for (int i = 0; MapEdgeUpstream != null && i < MapEdgeOpen.Length; i++)
            {
                if (MapEdgeOpen[i] && MapEdgeUpstream[i])
                {
                    MapEdgeOpen[i] = false;
                    closedUpstream++;
                }
            }
            Log.Message($"[LivingLandscapes] Map edge toward the tiles world rivers come from closed at {closedUpstream} cell(s).");
        }
        Log.Message($"[LivingLandscapes] Map edge from the model (#97): open per side {OpenPerSide(MapEdgeOpen, sizeX, sizeZ)}; " +
                    $"model cells on the window's border sending water out {ModelOutPerSide(receiver, gx, gz, ToMap, sizeX, sizeZ)}.");
        // The channels the model carved, from its drainage tree; the world river is the one reaching its exit.
        channels = RiverNetwork.Extract(receiver, area, gx, gz,
            c => new Vector2((c % gx - originX) * mapCellsPerModelCell, (c / gx - originZ) * mapCellsPerModelCell),
            mapCellsPerModelCell, sizeX, sizeZ, entries, exitAsBuilt, world.RiverExitWidth,
            water?.sourceShare.RandomInRange ?? p.network.sourceShare, p.network);
        // Each course's river width on the map (cells): its entry's world width; a river that rises on the map has no entry and takes
        // the width the world gives it where it leaves.
        List<float> courseStartWidths = entries.Count > 0
            ? entries.Select(e => p.network.worldRiverWidth.Evaluate(e.width)).ToList()
            : Enumerable.Repeat(p.network.worldRiverWidth.Evaluate(world.RiverExitWidth), courseStarts.Count).ToList();
        WorldCourses = WorldCoursesOnMap(courseStarts, courseReceiver, ToMap, sizeX, sizeZ, courseStartWidths, out List<float> courseWidths);
        if (entries.Count > 0)
            Log.Message($"[LivingLandscapes] World rivers enter the erosion model at {entries.Count} edge cell(s); " +
                        $"{channels.Count} channels extracted, {channels.Count(c => c.VanillaWidth > 0f)} carrying world rivers.");
        if (ErosionGridExport.Enabled)
            ReportRiverBoundary(world, receiver, entries, entryInflows, riverCentre, riverExit, seaDepth, gx, mapWindow, originX, originZ,
                                mapCellsPerModelCell, sizeX, sizeZ);

        // Cut the map window from the region and scale its range to the tile's relief, in metres above sea level.
        var window = new float[sizeX * sizeZ];
        float min = float.MaxValue, max = float.MinValue;
        for (int z = 0; z < sizeZ; z++)
        {
            for (int x = 0; x < sizeX; x++)
            {
                float v = Bilinear(h, gx, gz, originX + x / mapCellsPerModelCell, originZ + z / mapCellsPerModelCell);
                window[z * sizeX + x] = v;
                min = Mathf.Min(min, v);
                max = Mathf.Max(max, v);
            }
        }
        // Bilinear upscaling leaves the erosion grid's D8 pattern as a fine checkerboard in the slopes; smooth it out at
        // the model cell size (features that matter are several model cells wide).
        window = GridMath.Blur(window, sizeX, sizeZ, mapCellsPerModelCell * 0.75f);
        min = float.MaxValue;
        max = float.MinValue;
        foreach (float v in window)
        {
            min = Mathf.Min(min, v);
            max = Mathf.Max(max, v);
        }
        // The tile's elevation is the height of its typical ground. Without a plains feature that is the middle of the relief;
        // with one, the plain (most of the map) keeps the tile's elevation and the feature stands above it or cuts below it,
        // so a butte does not drop the plain below sea level.
        float level = 0.5f;
        if (plan.ExtraRelief > 0f)
        {
            var sorted = (float[])window.Clone();
            System.Array.Sort(sorted);
            level = (sorted[sorted.Length / 2] - min) / Mathf.Max(max - min, 1e-6f);
        }
        ErosionGridExport.Write("Window", window, sizeX, sizeZ);
        // Dev: -ll-tilt=<scale> scales the regional tilt (0 turns it off) to test what it does to the map.
        float tiltScale = GenCommandLine.TryGetCommandLineArg("ll-tilt", out string tiltArg)
            ? float.Parse(tiltArg, System.Globalization.CultureInfo.InvariantCulture) : 1f;
        int microSeed = Rand.Int;
        var micro = new Perlin(p.cellSize / p.microWavelength, 2.0, 0.5, 3, microSeed, QualityMode.Medium);
        // Same seed with and without a region switch: these must not differ (check-battery.py --regions compares them).
        ErosionGridExport.Note($"base noise: background {Fingerprint(conditions.background)}, rock {strata.BedCount} beds dipping {strata.DipDegrees:R}, micro seed {microSeed}");
        Regions.LooseGroundOn = p.erosionKeeps.looseGround;
        var centre = new Vector2(sizeX * 0.5f, sizeZ * 0.5f);
        var result = new float[sizeX * sizeZ];
        var smooth = new float[sizeX * sizeZ];
        rockStrength = new float[sizeX * sizeZ];
        rock = new ThingDef[sizeX * sizeZ];
        rockStage = new int[sizeX * sizeZ];
        erosion = new ErosionFields { Erodibility = new float[sizeX * sizeZ], Deposition = new float[sizeX * sizeZ] };
        // What the model kept for the shore pass (issue #186): the grain of the deposit joins the map fields, the sea
        // supply stays on the model grid (it is handed over beyond the map's edge), with the grid's own coordinates.
        if (keeps is { DepositGrain: not null })
            erosion.DepositionGrain = new float[sizeX * sizeZ];
        if (keeps is { SeaSupply: not null })
        {
            erosion.SeaSupply = keeps.SeaSupply;
            erosion.SeaSupplyGrain = keeps.SeaSupplyGrain;
            erosion.GridX = gx;
            erosion.GridZ = gz;
            erosion.OriginX = originX;
            erosion.OriginZ = originZ;
            erosion.MapCellsPerModelCell = mapCellsPerModelCell;
        }
        // Model height units to metres, as the landform below: (value - min) / (max - min) * relief.
        float metresPerModelHeight = relief / Mathf.Max(max - min, 1e-6f);
        // Dev report: where the regime's basin or knob formed in the model, how far below or above the ground round it.
        if (water != null && world.HasRiver && (water.basinUpliftDrop > 0f || water.knobErodibility < 1f))
        {
            float radius = water.centreRadiusShare * Mathf.Max(sizeX, sizeZ) / mapCellsPerModelCell;
            float rise = WaterFeatureMath.RiseAboveRing(h, gx, gz, riverCentre, radius * 1.2f, radius * 1.8f) * metresPerModelHeight;
            Log.Message($"[LivingLandscapes] Water regime {water.defName} feature formed by erosion at ({riverCentre.x:F1}, {riverCentre.y:F1}) in model cells: " +
                        $"{(water.basinUpliftDrop > 0f ? "basin" : "knob")} radius {radius:F1} cells, ground {rise:+0.0;-0.0} m against the ring round it. " +
                        (WorldCourses != null && WorldCourses.Count > 0
                            ? $"Held world course passes {WaterFeatureMath.DistanceToCourse(WorldCourses, (riverCentre - new Vector2(originX, originZ)) * mapCellsPerModelCell):F1} map cells from the feature centre."
                            : "No held world course (the river rises here)."));
        }
        // Loose ground (G4, issue #186): when on, the exported erodibility softens toward kLoose where the rivers left
        // deposits; the model itself keeps cutting with the rock K.
        ErosionKeeps keepsSettings = p.erosionKeeps;
        var resistant = new float[sizeX * sizeZ];
        // The sea is the model's base level (P1), one height for the whole coast. Beside it the regional slope rises from the
        // sea (CoastMath.RegionalRise) instead of tilting along a plane, which would put part of the shore above the sea and part below.
        bool[] seaWater = Coastline.WaterCells(map);
        float[] fromSea = null;
        if (seaWater != null && seaWater.Any(w => w))
            fromSea = GridMath.DistanceTo(i => seaWater[i], sizeX, sizeZ);
        float seaLevel = CoastMath.ModelToMetres(0f, min, max, world.Elevation, level, relief);
        // The river's grade (#352): a world river's region is laid before the ground, so the ground is made with the fall the river
        // needs. The model's own bed falls next to nothing in metres (its heights are relative), so where they become metres the
        // land climbs along each world river from its outlet at the river's own slope (Manning read from flow to slope, for a
        // river of its width in metres, cells times the cell size), beside the world's regional tilt. Smoothed like the window, at the model
        // cell size. Dev: -ll-grade=<scale> scales it (0 turns it off).
        float gradeScale = GenCommandLine.TryGetCommandLineArg("ll-grade", out string gradeArg)
            ? float.Parse(gradeArg, System.Globalization.CultureInfo.InvariantCulture) : 1f;
        float[] riverRise = null;
        if (WorldCourses.Count > 0 && gradeScale != 0f)
        {
            var coursePoints = WorldCourses.ConvertAll(c => (IReadOnlyList<(float x, float z)>)c.ConvertAll(v => (v.x, v.y)));
            bool Sea(float px, float pz)
            {
                int cx = Mathf.RoundToInt(px), cz = Mathf.RoundToInt(pz);
                return seaWater != null && cx >= 0 && cz >= 0 && cx < sizeX && cz < sizeZ && seaWater[cz * sizeX + cx];
            }
            List<float[]> rises = GradedPlain.CourseRise(coursePoints, courseWidths,
                w => Principles.FlowResistance.GradedSlopeForWidthFloat(w * p.cellSize, Principles.FlowResistance.DefaultManningN) * p.cellSize, Sea);
            riverRise = GridMath.Blur(GradedPlain.RiseField(coursePoints, rises, sizeX, sizeZ), sizeX, sizeZ, mapCellsPerModelCell * 0.75f);
            Log.Message($"[LivingLandscapes] River grade (#352): {string.Join("; ", rises.Select((r, k) => $"river {k} width {courseWidths[k]:F0} cells rises {r.Max():F2} m from its outlet over {WorldCourses[k].Count} course points (slope {Principles.FlowResistance.GradedSlopeForWidth(courseWidths[k], Principles.FlowResistance.DefaultManningN):E2} at its entry)"))}.");
        }
        for (int z = 0; z < sizeZ; z++)
        {
            for (int x = 0; x < sizeX; x++)
            {
                // The bed exposed here, at the same height scale the erosion model used.
                RockStrata.Site site = strata.At(x, z);
                float bedHeight = window[z * sizeX + x] / Mathf.Max(modelTop, 1e-6f) * reliefCells;
                rockStrength[z * sizeX + x] = strata.Strength(site, bedHeight);
                rock[z * sizeX + x] = strata.RockAt(site, bedHeight);
                rockStage[z * sizeX + x] = strata.HardBedsBelow(site, bedHeight);
                // Erodibility K the model used: the landform's factor times the exposed bed's (P2). Deposition: what the rivers laid down and kept.
                float modelX = originX + x / mapCellsPerModelCell, modelZ = originZ + z / mapCellsPerModelCell;
                float rockK = Bilinear(erodibility, gx, gz, modelX, modelZ) * strata.Erodibility(site, bedHeight);
                erosion.Deposition[z * sizeX + x] = Bilinear(deposited, gx, gz, modelX, modelZ) * metresPerModelHeight;
                // Loose ground (G4): with the setting on, the exported K blends toward kLoose by the share of looseDepth
                // the deposit fills; off, it is exactly the rock K the model cut with (P2), as always.
                erosion.Erodibility[z * sizeX + x] = keepsSettings.looseGround
                    ? LooseGround.Erodibility(rockK, erosion.Deposition[z * sizeX + x], keepsSettings.kLoose, keepsSettings.looseDepth)
                    : rockK;
                // The grain of that deposit (0..1, coarse to fine); dimensionless, so no metre factor (issue #186).
                if (erosion.DepositionGrain != null)
                    erosion.DepositionGrain[z * sizeX + x] = Bilinear(keeps.DepositGrain, gx, gz, modelX, modelZ);
                resistant[z * sizeX + x] = site.hard;

                float rel = (window[z * sizeX + x] - min) / Mathf.Max(max - min, 1e-6f);
                float tilt = fromSea != null
                    ? CoastMath.RegionalRise(world.RegionalGradient, p.cellSize, fromSea[z * sizeX + x], tiltScale,
                        p.coast.PlainWidthFor(world.Hilliness), p.coast.plainGradient)
                    : -Vector2.Dot(new Vector2(x, z) - centre, world.Downhill) * p.cellSize * world.RegionalGradient * tiltScale;
                float rough = (float)micro.GetValue(x, 0.0, z) * p.microRelief;
                smooth[z * sizeX + x] = world.Elevation + (rel - level) * relief + tilt + (riverRise != null ? riverRise[z * sizeX + x] * gradeScale : 0f);
                result[z * sizeX + x] = smooth[z * sizeX + x] + rough;
            }
        }
        int textureHollows = FillTextureHollows(result, smooth, sizeX, sizeZ);
        if (textureHollows > 0)
            Log.Message($"[LivingLandscapes] Micro-relief on {map}: {textureHollows} closed hollows it made filled to their rims.");
        ErosionGridExport.Write("Result", result, sizeX, sizeZ);
        int bodies = resistant.Count(v => v >= 0.5f);
        if (bodies > 0)
            Log.Message($"[LivingLandscapes] Resistant rock bodies (plugs, dikes) cover {(float)bodies / resistant.Length:P1} of {map}.");
        // The sea floor the model built: its bed in metres below sea level (land it made counts as 0), on the map's cells.
        float[] modelBed = null;
        if (sea != null && seaFillOn)
        {
            var bedModel = new float[gx * gz];
            for (int i = 0; i < bedModel.Length; i++)
                bedModel[i] = sea.Sea[i] ? Mathf.Min(sea.Bed[i], 0f) : 0f;
            modelBed = new float[sizeX * sizeZ];
            for (int z = 0; z < sizeZ; z++)
            {
                for (int x = 0; x < sizeX; x++)
                    modelBed[z * sizeX + x] = Bilinear(bedModel, gx, gz, originX + x / mapCellsPerModelCell, originZ + z / mapCellsPerModelCell);
            }
        }
        // Built land is only what the sea fill made: map cells within a model cell of a promoted cell (the coast's own fringe where vanilla's
        // water mask and the model's shore differ by a cell is not a delta).
        Coastline.PromotedMask = null;
        if (modelBed != null)
        {
            var promoted = new bool[sizeX * sizeZ];
            for (int z = 0; z < sizeZ; z++)
            {
                for (int x = 0; x < sizeX; x++)
                {
                    int mx = Mathf.RoundToInt(originX + x / mapCellsPerModelCell), mz = Mathf.RoundToInt(originZ + z / mapCellsPerModelCell);
                    for (int dz = -1; dz <= 1 && !promoted[z * sizeX + x]; dz++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int qx = mx + dx, qz = mz + dz;
                            if (qx >= 0 && qz >= 0 && qx < gx && qz < gz && !sea.Sea[qz * gx + qx] && sea.Bed[qz * gx + qx] > 0f)
                            {
                                promoted[z * sizeX + x] = true;
                                break;
                            }
                        }
                    }
                }
            }
            Coastline.PromotedMask = promoted;
        }
        GenerationTimes.GeologyMs = GenerationWatch?.ElapsedMilliseconds ?? 0;
        Log.Message($"[LivingLandscapes] Geology generation took {GenerationWatch?.ElapsedMilliseconds} ms before the coast step.");
        int seaCells = Coastline.Apply(map, result, seaLevel, p.coast, resistant, modelBed != null ? smooth : null, modelBed);
        if (seaCells > 0)
            Log.Message($"[LivingLandscapes] Coastline on {map}: {seaCells} sea cells set below the sea level ({seaLevel:F2} m, the model's base level); the land is the model's own.");
        return result;
    }

    /// <summary>
    /// The micro-relief is surface texture, not a landform process, so it must not make closed hollows of its own (#81):
    /// soil creep wears bumps of its wavelength down within centuries, and real small hollows need a process that keeps
    /// making them (tree throw, wind scour, karst). Each hollow of <paramref name="textured"/> that lies wholly outside the
    /// depressions <paramref name="smooth"/> already had is raised to its spill level; the texture stays on slopes, and the
    /// basins the landform made (roughened floors included) are left to the water balance. Returns the hollows filled.
    /// </summary>
    private static int FillTextureHollows(float[] textured, float[] smooth, int sizeX, int sizeZ)
    {
        const float Tolerance = 1e-4f;
        var landform = (float[])smooth.Clone();
        GridMath.FillDepressions(landform, sizeX, sizeZ, _ => false, 0f);
        // Filled with the drainage's own gradient, so the floor slopes to its spill point as a graded deposit would, not a flat.
        var spill = (float[])textured.Clone();
        GridMath.FillDepressions(spill, sizeX, sizeZ, _ => false, Drainage.FillGradient);

        int count = GridMath.LabelRegions(i => spill[i] - textured[i] > Tolerance, sizeX, sizeZ, out int[] labels);
        var inLandformBasin = new bool[count];
        for (int i = 0; i < labels.Length; i++)
        {
            if (labels[i] >= 0 && landform[i] - smooth[i] > Tolerance)
                inLandformBasin[labels[i]] = true;
        }
        for (int i = 0; i < labels.Length; i++)
        {
            if (labels[i] >= 0 && !inLandformBasin[labels[i]])
                textured[i] = spill[i];
        }
        return inLandformBasin.Count(b => !b);
    }

    /// <summary>A short hash of a field's exact values, for the test exports.</summary>
    private static string Fingerprint(float[] values)
    {
        var bytes = new byte[values.Length * sizeof(float)];
        System.Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        using var sha = System.Security.Cryptography.SHA256.Create();
        return System.BitConverter.ToString(sha.ComputeHash(bytes), 0, 8).Replace("-", "").ToLowerInvariant();
    }

    /// <summary>
    /// The conditions per model cell: the background rock uplift (fractal noise at landform scale, sharper for mountains,
    /// stronger upslope) and the feature regions' contributions (valleys, mountain fronts, plateaus...: uplift and rock
    /// arrangement), combined later by <see cref="ConditionFields"/>.
    /// </summary>
    private static ConditionFields UpliftField(WorldContext world, GeologyGenerationExtension p, int gx, int gz, float metresPerModelCell,
        FeaturePlan plan, System.Func<int, int, Vector2> mapFraction)
    {
        double frequency = metresPerModelCell / p.LandformWavelengthFor(world.Hilliness);
        var swells = new Perlin(frequency, 2.0, 0.5, 4, Rand.Int, QualityMode.High);
        var ridges = new RidgedMultifractal(frequency, 2.0, 4, Rand.Int, QualityMode.High);
        var detail = new Perlin(metresPerModelCell / Mathf.Max(1f, p.detailWavelength), 2.0, 0.5, 3, Rand.Int, QualityMode.High);
        bool mountains = world.Hilliness >= Hilliness.Mountainous;
        float ridged = mountains ? p.ridgednessMountains : p.ridgedness;

        var centre = new Vector2(gx * 0.5f, gz * 0.5f);
        float half = Mathf.Max(gx, gz) * 0.5f;
        var background = new float[gx * gz];
        for (int z = 0; z < gz; z++)
        {
            for (int x = 0; x < gx; x++)
            {
                float smooth = 0.5f + 0.5f * (float)swells.GetValue(x, 0.0, z);
                float sharp = Mathf.Clamp01(0.5f * (float)ridges.GetValue(x, 0.0, z));
                float u = Mathf.Lerp(smooth, sharp, ridged) + p.detailUplift * (float)detail.GetValue(x, 0.0, z);
                float upslope = -Vector2.Dot(new Vector2(x, z) - centre, world.Downhill) / half;
                u *= Mathf.Max(0.1f, 1f + p.regionalUpliftBias * upslope);
                background[z * gx + x] = Mathf.Lerp(0.15f, 1f, Mathf.Clamp01(u));
            }
        }
        ConditionFields fields = plan.Fields(gx, gz, mapFraction);
        fields.background = background;
        return fields;
    }

    /// <summary>
    /// Where the world river leaves the region (its exit: the edge cell toward the world's exit, or where its way out first
    /// meets the sea) and where world rivers enter (with vanilla's width): the main river, plus every other river link
    /// if the water regime asks for them (a confluence); none if the regime has the river rise on the map (headwater).
    /// </summary>
    /// <summary>World inflows of the last <see cref="Generate"/> whose entry lay in the sea, so they never enter the land (#183).</summary>
    public static int InflowsAtSea { get; internal set; }

    private static void RiverEnds(WorldContext world, WaterRegimeDef water, int gx, int gz, Vector2 riverCentre,
        out List<(int cell, float width)> entries, out List<float> entryFlows, out int riverExit, float[] seaDepth = null, Rect? mapWindow = null, List<int> entryInflows = null)
    {
        entryFlows = new List<float>();
        entries = new List<(int, float)>();
        riverExit = -1;
        InflowsAtSea = 0;
        if (world.HasRiver)
        {
            riverExit = EdgeCellToward(world.RiverExit, gx, gz, riverCentre);
            // A river with its mouth at the sea leaves where its way out first meets the sea, not at the region's edge.
            if (seaDepth != null)
            {
                Vector2 pos = riverCentre, step = world.RiverExit.normalized * 0.5f;
                for (int i = 0; i < (gx + gz) * 4; i++)
                {
                    pos += step;
                    int x = Mathf.RoundToInt(pos.x), z = Mathf.RoundToInt(pos.y);
                    if (x < 0 || z < 0 || x >= gx || z >= gz)
                        break;
                    if (seaDepth[z * gx + x] > 0f)
                    {
                        riverExit = z * gx + x;
                        break;
                    }
                }
            }
            if (water == null || water.riverInflow)
            {
                for (int i = 0; i < world.RiverInflows.Count; i++)
                {
                    // Every world river comes in where its side crosses the map window's edge (P-boundary-first, #186): that crossing
                    // is the boundary condition the world map gives the tile, so the model starts each river there, not at the region's edge.
                    int entry = EdgeCellToward(world.RiverInflows[i].From, gx, gz, riverCentre, mapWindow);
                    if (entry == riverExit)
                        continue;
                    // A river that meets the sea where it would enter has already reached its base level: nothing to route over land.
                    if (seaDepth != null && seaDepth[entry] > 0f)
                    {
                        InflowsAtSea++;
                        continue;
                    }
                    entries.Add((entry, world.RiverInflows[i].Width));
                    entryFlows.Add(world.RiverInflows[i].Flow);
                    entryInflows?.Add(i);
                }
            }
        }
    }

    /// <summary>
    /// Map edge cells the model's water flows out through (#97, <see cref="Outlets.MapEdgesFromModel"/>), from the last
    /// <see cref="Generate"/>; null before. Map size, edge cells only.
    /// </summary>
    public static bool[] MapEdgeOpen { get; private set; }

    /// <summary>Map edge cells toward a tile a world river comes from (R51); null if none. Their water never leaves the map.</summary>
    public static bool[] MapEdgeUpstream { get; private set; }

    /// <summary>
    /// The world rivers' courses as the erosion model laid them (entry, meeting, exit; P-boundary-first, #186), in map coordinates,
    /// one per entry, each cut to the map with one point beyond each edge. The map's drainage binds these cells; empty without a course.
    /// </summary>
    public static List<List<Vector2>> WorldCourses { get; private set; } = new List<List<Vector2>>();

    /// <summary>Times one <see cref="Generate"/> call, for the "took N ms before the coast step" line.</summary>
    private static System.Diagnostics.Stopwatch GenerationWatch;

    private static List<List<Vector2>> WorldCoursesOnMap(List<int> starts, int[] courseReceiver, System.Func<int, Vector2> toMap,
        int sizeX, int sizeZ, List<float> startWidths, out List<float> widths)
    {
        var result = new List<List<Vector2>>();
        widths = new List<float>();
        if (courseReceiver == null)
            return result;
        bool Inside(Vector2 v) => v.x >= 0f && v.y >= 0f && v.x < sizeX && v.y < sizeZ;
        foreach (int cell in starts)
        {
            var chain = new List<Vector2>();
            for (int c = cell, step = 0; c >= 0 && step <= courseReceiver.Length; c = courseReceiver[c], step++)
                chain.Add(toMap(c));
            int first = chain.FindIndex(Inside), last = chain.FindLastIndex(Inside);
            if (first < 0)
                continue;
            int a = Mathf.Max(0, first - 1), b = Mathf.Min(chain.Count - 1, last + 1);
            result.Add(chain.GetRange(a, b - a + 1));
            widths.Add(startWidths[starts.IndexOf(cell)]);
            Log.Message($"[LivingLandscapes] World course on the map: {b - a + 1} points from ({chain[a].x:F0}, {chain[a].y:F0}) to ({chain[b].x:F0}, {chain[b].y:F0}).");
        }
        return result;
    }

    /// <summary>Diagnostic: open map edge cells per side (W, E, S, N).</summary>
    private static string OpenPerSide(bool[] open, int sizeX, int sizeZ)
    {
        int w = 0, e = 0, s = 0, n = 0;
        for (int k = 0; k < sizeZ; k++)
        {
            if (open[k * sizeX]) w++;
            if (open[k * sizeX + sizeX - 1]) e++;
        }
        for (int k = 0; k < sizeX; k++)
        {
            if (open[k]) s++;
            if (open[(sizeZ - 1) * sizeX + k]) n++;
        }
        return $"W {(float)w / sizeZ:P0}, E {(float)e / sizeZ:P0}, S {(float)s / sizeX:P0}, N {(float)n / sizeX:P0}";
    }

    /// <summary>
    /// Diagnostic for <see cref="Outlets.MapEdgesFromModel"/>: per side, the share of model cells along the map window's border
    /// whose receiver lies beyond that side. It should match the map's open share (a mismatch is a window or transform error).
    /// </summary>
    private static string ModelOutPerSide(int[] receiver, int gx, int gz, System.Func<int, Vector2> toMap, int sizeX, int sizeZ)
    {
        int[] count = new int[4], outward = new int[4];
        for (int c = 0; c < receiver.Length; c++)
        {
            Vector2 v = toMap(c);
            if (v.x < -0.5f || v.y < -0.5f || v.x > sizeX - 0.5f || v.y > sizeZ - 0.5f)
                continue;
            int r = receiver[c];
            Vector2 t = r >= 0 ? toMap(r) : v;
            // The border cells of each side: within half a model cell of the map's edge line.
            float half = 0.5f * (toMap(1).x - toMap(0).x);
            if (v.x <= half) { count[0]++; if (t.x < 0f && t.x < v.x) outward[0]++; }
            if (v.x >= sizeX - 1 - half) { count[1]++; if (t.x > sizeX - 1 && t.x > v.x) outward[1]++; }
            if (v.y <= half) { count[2]++; if (t.y < 0f && t.y < v.y) outward[2]++; }
            if (v.y >= sizeZ - 1 - half) { count[3]++; if (t.y > sizeZ - 1 && t.y > v.y) outward[3]++; }
        }
        string Share(int k) => count[k] > 0 ? ((float)outward[k] / count[k]).ToString("P0") : "-";
        return $"W {Share(0)}, E {Share(1)}, S {Share(2)}, N {Share(3)}";
    }

    /// <summary>
    /// The erosion model's base levels (P1, <see cref="Outlets"/>), recomputed from the surface each iteration: the sea and the
    /// river's exit at 0 (the model's base), edges at max(Plane, Bed) with Plane rising from 0 at the most downhill edge along
    /// the surface's own regional trend, and Bed from the world rivers' antecedent courses as they are cut down. Edges whose
    /// base level stands above the ground are closed, and every land area keeps an outlet. The border cells toward
    /// a tile a world river comes from (sea and the river's exit excepted) are never outlets, even as a land area's last resort (R51).
    /// </summary>
    private static System.Action<float[], float[]> ModelBaseLevels(WorldContext world, SeaState sea, float[] floor,
        List<(int cell, float width)> entries, int riverExit, int gx, int gz, System.Func<int, float> valleyHalfWidth, Vector2 riverCentre)
    {
        int n = gx * gz;
        // The border cells toward a tile a world river comes from are never outlets (owner-authorized rule, 2026-12-12).
        bool[] upstream = world.HasRiver ? world.UpstreamEdge(gx, gz, riverCentre, riverExit) : null;
        bool noOutletLogged = false;
        if (upstream != null)
            Log.Message($"[LivingLandscapes] Upstream edge: {upstream.Count(u => u)} border cell(s) of the erosion model's grid toward a tile a world river comes from are closed.");
        float[] offset = Outlets.EdgeOffsets(gx, gz, world.Downhill);
        var entryCells = entries.Select(e => e.cell).ToList();
        var course = new List<int>();
        for (int i = 0; floor != null && i < n; i++)
        {
            if (!float.IsNaN(floor[i]))
                course.Add(i);
        }
        float[] toEntry = null;
        int[][] valley = course.Count > 0 ? Outlets.Valleys(gx, gz, course, entryCells, valleyHalfWidth, out toEntry) : null;
        // The mask is the sea as it stands now: cells the sea filled to land leave it, so the land regions are labelled again then.
        bool Land(int i) => sea == null || !sea.Sea[i];
        int regionCount = GridMath.LabelRegions(Land, gx, gz, out int[] regions);
        int regionsVersion = sea?.Version ?? 0;
        bool[] openSea = null;
        int openVersion = -1;
        bool walledLogged = false;
        return (h, b) =>
        {
            if (sea != null && sea.Version != regionsVersion)
            {
                regionCount = GridMath.LabelRegions(Land, gx, gz, out regions);
                regionsVersion = sea.Version;
            }
            for (int i = 0; i < n; i++)
                b[i] = Land(i) ? float.NaN : 0f;
            float rise = Outlets.RegionalRise(h, gx, gz, world.Downhill, Land);
            float entryLevel = entryCells.Count > 0 ? entryCells.Max(c => h[c]) : 0f;
            // The river's mean fall per cell from its entries to the exit (at 0).
            float riverSlope = course.Count > 0 ? Mathf.Max(0f, entryLevel) * Mathf.Max(1, entryCells.Count) / course.Count : 0f;
            Outlets.EdgeLevels(b, offset, 0f, rise, valley, toEntry, h, entryLevel, riverSlope, 0f, h.Max(), riverExit, 0f, entryCells);
            Outlets.CloseAboveGround(b, h, gx, gz, riverExit);
            if (upstream != null)
            {
                for (int i = 0; i < n; i++)
                {
                    if (upstream[i] && Land(i))
                        b[i] = float.NaN;
                }
            }
            // Sea level is the base level of the open sea (P1). Once the sea fill walls the river's exit in with new land, the exit is a
            // pit in that land, not open sea: it is no outlet, so the routing fills it to its spill level and the water leaves over the
            // lowest gap of its rim to the open sea, where stream-power erosion cuts the outlet down (L15 round 3, #305).
            // The first test repeats the cheap part of SeaExit.WalledIn, so the open-sea flood below runs only once land has been made.
            if (sea != null && riverExit >= 0 && sea.Promoted > 0 && sea.Sea[riverExit])
            {
                if (openVersion != sea.Version)
                {
                    openSea = SeaExit.OpenSea(sea);
                    openVersion = sea.Version;
                }
                if (SeaExit.WalledIn(sea, riverExit, openSea))
                {
                    b[riverExit] = float.NaN;
                    if (!walledLogged)
                    {
                        walledLogged = true;
                        Log.Message($"[LivingLandscapes] River exit walled in (D3, the sea fill stage): the sea fill closed the exit at {riverExit % gx},{riverExit / gx} with new land; " +
                                    "from now on the erosion model drains it over the lowest gap of its rim to the open sea.");
                    }
                }
            }
            Outlets.KeepOneOutlet(b, h, gx, gz, regions, regionCount, upstream == null ? null : i => upstream[i], upstream == null ? null : r =>
            {
                if (noOutletLogged)
                    return;
                noOutletLogged = true;
                Log.Message($"[LivingLandscapes] Upstream edge closed: land area {r} of the erosion model has no outlet left, because every border cell it could drain through lies toward a tile a world river comes from.");
            });
        };
    }

    /// <summary>
    /// The starting floor of the world rivers' antecedent courses (<see cref="GeologyGenerationExtension.antecedentRivers"/>):
    /// straight from each entry (on the map window's edge; a river that rises on the map starts at its source, the meeting point) to the meeting point, then through the point where the world map has
    /// the river leave the window (<paramref name="exitOnWindow"/>) to the exit; the bed only falls (<see cref="RiverBed.Grade"/>)
    /// and lies <paramref name="depth"/> of the starting relief below the ground along it; NaN elsewhere.
    /// </summary>
    private static float[] AntecedentCourses(List<int> starts, Vector2 meeting, int exitOnWindow, int exit, float[] uplift,
        bool[] outlet, int gx, int gz, float depth, float[] inflow, float baseLevel, out float[] courseFlow, out int[] prescribed, out float[] bedOut,
        List<List<Vector2>> bentEntryLegs = null, List<Vector2> bentExitLeg = null)
    {
        int n = gx * gz;
        var floor = new float[n];
        courseFlow = new float[n];
        bedOut = new float[n];
        for (int i = 0; i < n; i++)
        {
            floor[i] = float.NaN;
            bedOut[i] = float.NaN;
        }
        Vector2 At(int c) => new Vector2(c % gx, c / gx);
        // Cells along a segment, in order.
        List<int> Line(Vector2 a, Vector2 b)
        {
            var cells = new List<int>();
            float length = (b - a).magnitude;
            for (float t = 0f; t <= length; t += 0.5f)
            {
                Vector2 v = Vector2.Lerp(a, b, length > 0f ? t / length : 1f);
                int c = Mathf.Clamp(Mathf.RoundToInt(v.y), 0, gz - 1) * gx + Mathf.Clamp(Mathf.RoundToInt(v.x), 0, gx - 1);
                if (cells.Count == 0 || cells[cells.Count - 1] != c)
                    cells.Add(c);
            }
            // The leg ends on b's own cell: legs meet on single shared cells.
            int last = Mathf.Clamp(Mathf.RoundToInt(b.y), 0, gz - 1) * gx + Mathf.Clamp(Mathf.RoundToInt(b.x), 0, gx - 1);
            if (cells[cells.Count - 1] != last)
                cells.Add(last);
            return cells;
        }
        // Erode adds a full step of uplift before it first routes the water, so the course must lie below the ground as it stands
        // then (start height plus one step), below its lowest bank along the course: the river is entrenched from the first routing
        // on, however unevenly the land rises across it. The floor is returned as a start height (less the first step's uplift).
        // The exit leg (meeting -> window exit -> region exit) is one path shared by every entry; each entry has its own leg to the meeting cell.
        // The legs follow the band's grown centre line (design 4.2), cell by cell along its points; a leg that touches itself has
        // the loop cut, so no cell has two successors. A leg the band does not hold (a river that rises on the map) runs straight.
        List<int> Through(List<Vector2> points)
        {
            var cells = new List<int>();
            for (int k = 0; k + 1 < points.Count; k++)
                cells.AddRange(Line(points[k], points[k + 1]));
            return cells;
        }
        List<int> exitLeg = bentExitLeg != null && bentExitLeg.Count > 1
            ? PrescribedCourse.EraseLoops(PrescribedCourse.Dedupe(Through(bentExitLeg).Concat(Line(At(exitOnWindow), At(exit)))))
            : PrescribedCourse.EraseLoops(PrescribedCourse.Dedupe(Line(meeting, At(exitOnWindow)).Concat(Line(At(exitOnWindow), At(exit)))));
        var legs = new List<IReadOnlyList<int>> { exitLeg };
        var entryLegs = new List<List<int>>();
        for (int e = 0; e < starts.Count; e++)
        {
            int start = starts[e];
            List<int> leg = bentEntryLegs != null && e < bentEntryLegs.Count && bentEntryLegs[e].Count > 1
                ? PrescribedCourse.EraseLoops(PrescribedCourse.Dedupe(Through(bentEntryLegs[e]).Concat(new[] { exitLeg[0] })))
                : PrescribedCourse.EraseLoops(PrescribedCourse.Dedupe(Line(At(start), meeting).Concat(new[] { exitLeg[0] })));
            entryLegs.Add(leg);
            legs.Add(leg);
        }
        // Dev check (design 4.2): with the band, no cell is held to the course unless it lies on the bent line (within the
        // rounding of one model cell).
        if (bentExitLeg != null)
        {
            int Off(List<int> cells, List<Vector2> line)
            {
                int count = 0;
                foreach (int c in cells)
                {
                    Vector2 q = At(c);
                    float best = float.MaxValue;
                    for (int k = 0; k + 1 < line.Count && best > 1f; k++)
                    {
                        Vector2 ab = line[k + 1] - line[k];
                        float t = Mathf.Clamp01(Vector2.Dot(q - line[k], ab) / Mathf.Max(ab.sqrMagnitude, 1e-9f));
                        best = Mathf.Min(best, (q - (line[k] + ab * t)).magnitude);
                    }
                    if (best > 1f)
                        count++;
                }
                return count;
            }
            int off = Off(exitLeg, bentExitLeg.Concat(new[] { At(exitOnWindow), At(exit) }).ToList());
            for (int e = 0; e < entryLegs.Count && bentEntryLegs != null && e < bentEntryLegs.Count; e++)
                off += Off(entryLegs[e], bentEntryLegs[e].Concat(new[] { At(exitLeg[0]) }).ToList());
            if (off > 0)
                Log.Warning($"[LivingLandscapes] World river band: {off} model cells held to the course lie off the bent line.");
        }
        prescribed = PrescribedCourse.PrescribedReceivers(n, legs);
        for (int e = 0; e < starts.Count; e++)
        {
            List<int> course = PrescribedCourse.Dedupe(entryLegs[e].Concat(exitLeg));
            float low = float.MaxValue;
            var ground = new float[course.Count];
            for (int k = 0; k < course.Count; k++)
            {
                ground[k] = uplift[course[k]] * 1.01f;
                low = Mathf.Min(low, ground[k]);
            }
            float[] bed = RiverBed.Grade(ground, low * depth, baseLevel);
            for (int k = 0; k < course.Count; k++)
            {
                int c = course[k];
                if (outlet[c])
                    continue;
                float f = bed[k] - uplift[c];
                floor[c] = float.IsNaN(floor[c]) ? f : Mathf.Min(floor[c], f);
                bedOut[c] = float.IsNaN(bedOut[c]) ? bed[k] : Mathf.Min(bedOut[c], bed[k]);
            }
        }
        // The river the course carries is the world river's own discharge (P3): its drainage area, wherever the ground lies. Each
        // river's water is counted once, down the cells its course is bound to (mass conservation, issue #377).
        var flowStarts = new List<int>();
        var flowAmounts = new List<float>();
        for (int e = 0; e < starts.Count; e++)
        {
            // Rivers entering at one cell share its inflow.
            if (starts.IndexOf(starts[e]) != e)
                continue;
            flowStarts.Add(entryLegs[e][0]);
            flowAmounts.Add(inflow[starts[e]]);
        }
        courseFlow = PrescribedCourse.CourseFlow(prescribed, flowStarts, flowAmounts, outlet);
        return floor;
    }

    /// <summary>
    /// Dev report (issue #186, W1 of the river-boundary plan): where each world river's drainage chain in the erosion model crosses the
    /// map window, against where the world map says it should. Only logs; changes no generated value.
    /// </summary>
    private static void ReportRiverBoundary(WorldContext world, int[] receiver, List<(int cell, float width)> entries, List<int> entryInflows,
        Vector2 riverCentre, int riverExit, float[] seaDepth, int gx, Rect window, float originX, float originZ, float scale, int sizeX, int sizeZ)
    {
        if (entries.Count == 0 || riverExit < 0)
            return;
        Vector2 ToMapPt(int c) => new Vector2((c % gx - originX) * scale, (c / gx - originZ) * scale);
        Vector2 centre = new Vector2((riverCentre.x - originX) * scale, (riverCentre.y - originZ) * scale);
        Vector2 CrossingToward(Vector2 direction)
        {
            Vector2 outside = centre + direction.normalized * (sizeX + sizeZ) * 4f;
            RiverEntryRules.EdgeCrossing(outside.x, outside.y, centre.x, centre.y, sizeX, sizeZ, out float cx, out float cz);
            return new Vector2(cx, cz);
        }
        // X: where the world says the river leaves: the sea on the way out if it lies within the map, else the window edge on that ray.
        Vector2 exitPoint = CrossingToward(world.RiverExit);
        if (seaDepth != null && seaDepth[riverExit] > 0f)
        {
            Vector2 sea = ToMapPt(riverExit);
            if (sea.x >= 0f && sea.y >= 0f && sea.x <= sizeX && sea.y <= sizeZ)
                exitPoint = sea;
        }
        string Pt(Vector2 v) => $"({v.x:F0},{v.y:F0})";
        int near = 0, nearExit = 0, meets = 0;
        for (int k = 0; k < entries.Count; k++)
        {
            var c = RiverEntryRules.CrossWindow(receiver, gx, window.x, window.y, window.width, window.height, entries[k].cell);
            Vector2 ci = CrossingToward(world.RiverInflows[entryInflows[k]].From);
            string first = "none", last = "none", dFirst = "-", dLast = "-", exitSide = "-";
            bool entryOk = false, exitOk = false;
            if (c.FirstCell >= 0)
            {
                Vector2 f = ToMapPt(c.FirstCell), l = ToMapPt(c.LastCell);
                first = $"{Pt(f)} {c.FirstSide}";
                last = c.EndsInside ? $"inside: ends at {Pt(ToMapPt(c.EndCell))}" : $"{Pt(l)} {c.LastSide}";
                float df = Vector2.Distance(f, ci), dl = Vector2.Distance(l, exitPoint);
                dFirst = df.ToString("F1");
                dLast = dl.ToString("F1");
                entryOk = df <= 4f;
                exitOk = dl <= 4f;
                float dot = Vector2.Dot((l - centre).normalized, world.RiverExit.normalized);
                exitSide = $"{(dot >= 0.5f ? "pass" : "FAIL")} dot {dot:F2}";
            }
            int meet = k == 0 ? entries[0].cell : RiverEntryRules.ChainsMeet(receiver, entries[0].cell, entries[k].cell);
            string meetText = "no";
            bool meetOk = false;
            if (meet >= 0)
            {
                Vector2 m = ToMapPt(meet);
                meetOk = m.x >= 0f && m.y >= 0f && m.x <= sizeX && m.y <= sizeZ;
                meetText = meetOk ? $"yes at {Pt(m)}" : $"only outside the window at {Pt(m)}";
            }
            if (k == 0)
                meetText = "(entry 0 itself)";
            near += entryOk ? 1 : 0;
            nearExit += exitOk ? 1 : 0;
            meets += meetOk || k == 0 ? 1 : 0;
            Log.Message($"[LivingLandscapes] River boundary: entry {k} (inflow {entryInflows[k]}): entry crossing {first}, world says {Pt(ci)}, off by {dFirst}; " +
                        $"exit crossing {last}, world says {Pt(exitPoint)}, off by {dLast}; meets entry 0: {meetText}; exit side: {exitSide}.");
        }
        Log.Message($"[LivingLandscapes] River boundary summary: {entries.Count} entries; entry crossing within 4 cells of the world's {near}, " +
                    $"exit crossing within 4 cells of the world's {nearExit} (a chain ending in the sea inside the window counts), meets entry 0 {meets}; " +
                    $"verdict {(near == entries.Count && nearExit == entries.Count ? "PASS" : "FAIL")}.");
    }

    private static int EdgeCellToward(Vector2 direction, int gx, int gz, Vector2? from = null, Rect? window = null)
    {
        // Walk from the start (default: the centre) along the direction until leaving the grid.
        Vector2 pos = from ?? new Vector2((gx - 1) * 0.5f, (gz - 1) * 0.5f);
        Vector2 step = direction.normalized * 0.5f;
        int last = Mathf.RoundToInt(pos.y) * gx + Mathf.RoundToInt(pos.x);
        for (int i = 0; i < (gx + gz) * 4; i++)
        {
            pos += step;
            int x = Mathf.RoundToInt(pos.x), z = Mathf.RoundToInt(pos.y);
            if (x < 0 || z < 0 || x >= gx || z >= gz || (window.HasValue && !window.Value.Contains(pos)))
                break;
            last = z * gx + x;
        }
        return last;
    }

    /// <summary>Iterations between updates of the rock erodibility as erosion exposes deeper beds.</summary>
    private const int StrataUpdateInterval = 10;

    /// <summary>Most times an iteration re-routes after lifting sinks a world river ran into (each lift can send the river into the next).</summary>
    private const int MaxFedPasses = 60;

    /// <summary>
    /// Uplift, stream-power incision and hillslope creep. Rock strength is read from the beds exposed at each cell's
    /// current height (scaled to the tile's relief), so cutting down through a hard bed into a soft one speeds up.
    /// </summary>
    private static float[] Erode(float[] uplift, float[] erodibility, System.Action<float[], float[]> baseLevels, float[] inflow, SeaState sea,
        bool seaFillOn, SeaFillPass.Settings seaSettings,
        float relief, int gx, int gz, GeologyGenerationExtension p, RockStrata strata, RockStrata.Site[] sites, float reliefCells,
        out int[] receiverOut, out float[] areaOut, out float modelTop, out float[] baseLevelOut, out float[] depositedOut,
        out ErosionKeepsOutput keepsOut, out ErosionLedger ledgerOut, float[] initialFloor = null,
        System.Action<int, float[], int[], float[], float[]> observe = null, float lakeShare = float.PositiveInfinity, float[] courseFlow = null,
        int[] courseReceiver = null, float[] courseBed = null, ConditionFields changing = null)
    {
        int n = gx * gz;
        // Base levels (P1, Outlets): water leaves a cell once its surface reaches them; NaN where it cannot leave.
        var baseLevel = new float[n];
        var outlet = new bool[n];
        var sink = new bool[n];
        int sinks = 0;
        var h = new float[n];
        var filled = new float[n];
        var receiver = new int[n];
        var receiverDist = new float[n];
        var area = new float[n];
        var stack = new int[n];
        var donorCount = new int[n];
        var donorStart = new int[n + 1];
        var donors = new int[n];

        var rockK = new float[n];
        var creep = new float[n];
        // Explicit diffusion is stable only below 0.25 per step (HillslopeDiffusion.StabilityLimit, 0.25 x 0.96 = 0.24).
        // Kept as float arithmetic on purpose: the terrain-evolution loop below is chaotic (routing comparisons flip on a
        // 1-ulp height change), so evaluating this through double Principles (commit 0d69529) changed maps at fixed seeds.
        // The law is HillslopeDiffusion.StabilityLimit; see issue #262.
        float maxCreepFactor = 0.24f / Mathf.Max(1e-6f, p.hillslopeDiffusion);

        int count = 0;
        int loopsOpened = 0, loopsLeft = 0;
        // A world river's bed is never lifted above its graded height (uplift, deposit or creep): erosion may cut it lower, nothing fills it.
        var ledger = new ErosionLedger();
        void CapAtBed()
        {
            if (courseBed == null)
                return;
            for (int i = 0; i < n; i++)
            {
                if (!float.IsNaN(courseBed[i]) && h[i] > courseBed[i])
                {
                    ledger.Dropped += h[i] - courseBed[i];
                    h[i] = courseBed[i];
                }
            }
        }
        // Routing over the surface filled to the spill levels, and the drainage area it gathers (called again if a sink is lifted).
        void Route()
        {
            Array.Copy(h, filled, n);
            Outlets.Fill(filled, gx, gz, baseLevel, 1e-4f);
            ErosionStep.SteepestReceivers(filled, outlet, gx, gz, receiver, receiverDist);
            // A world river's course is a boundary condition (P-boundary-first, #186): its cells drain to the next cell along the course.
            if (courseReceiver != null)
            {
                for (int c = 0; c < n; c++)
                {
                    int next = courseReceiver[c];
                    if (next < 0 || outlet[c])
                        continue;
                    receiver[c] = next;
                    float dx = c % gx - next % gx, dz = c / gx - next / gx;
                    receiverDist[c] = Mathf.Sqrt(dx * dx + dz * dz);
                }
            }

            // Order cells from base level upstream (breadth-first over the receiver tree). A loop (the course's fixed steps meeting a
            // walled-in exit's steepest descent) is opened over the filled surface's lowest way out, so the water reaches a base level.
            count = ErosionStep.Order(receiver, donorCount, donorStart, donors, stack);
            if (count < n)
            {
                loopsOpened += ErosionStep.BreakLoops(filled, receiver, receiverDist, stack, count, gx, gz);
                count = ErosionStep.Order(receiver, donorCount, donorStart, donors, stack);
                if (count < n)
                    loopsLeft++;
            }

            // Drainage area, accumulated from the top of each tree down.
            for (int i = 0; i < n; i++)
                area[i] = 1f + inflow[i];
            for (int k = count - 1; k >= 0; k--)
            {
                int c = stack[k];
                if (receiver[c] >= 0)
                    area[receiver[c]] += area[c];
            }
            // Uplift yields along a world river's course (P2 bound, #83): its drainage area there is the river's own discharge (P3),
            // so K A^m is large enough that incision keeps pace with uplift, U <= K rockK A^m S_max, wherever the plains feature rises.
            if (courseFlow != null)
            {
                for (int i = 0; i < n; i++)
                    area[i] = Mathf.Max(area[i], courseFlow[i]);
            }
        }


        for (int i = 0; i < n; i++)
        {
            h[i] = sea != null && sea.Sea[i] ? 0f : uplift[i] * 0.01f;
            // A world river's antecedent course (it starts below the ground around it).
            if (initialFloor != null && !float.IsNaN(initialFloor[i]))
                h[i] = Mathf.Min(h[i], initialFloor[i]);
        }
        // Sediment: the load each cell passes on.
        var eroded = new float[n];
        var load = new float[n];
        // Deposit still standing at each cell (model height units): added by Deposit, worn off again when the cell incises. Only read out.
        var deposited = new float[n];
        // What the model remembers for the shore pass (issue #186): the sediment budget and the grain of the sediment,
        // accumulated over the iterations. Off, the model runs exactly its old arithmetic and exports nothing new.
        var keeps = p.erosionKeeps;
        bool keepLedger = keeps.depositGrain || keeps.seaSupply;
        var delivered = new float[n];
        var supplyGrain = new float[n];
        var passGrain = new float[n];      // grain of what this pass deposited at each cell (ApplyWithGrain's output)
        var deliveredGrain = new float[n]; // grain of what this pass reached the sea with at each cell
        var depositGrainMass = new float[n]; // grain x deposit mass, per cell, for the mass-weighted mean grain of the standing deposit
        var depositMass = new float[n];
        var seaMass = new float[n];
        var seaGrainMass = new float[n];
        var depositBefore = new float[n];
        float keptTotal = 0f, deliveredTotal = 0f, sinkFillTotal = 0f, lostTotal = 0f, erodedTotal = 0f, yieldTotal = 0f;
        float passSinkFill = 0f, passLost = 0f;
        // Cells the sea built into land (D3) and the height each took; the rest of the sea fill's own bookkeeping.
        var builtLand = new bool[n];
        var landHeight = new float[n];
        int windowStart = seaFillOn && sea != null ? p.erosionIterations - Mathf.Max(1, Mathf.CeilToInt(p.erosionIterations * p.stillstandShare)) : int.MaxValue;
        int seaPasses = 0;
        int enclosedTotal = 0;
        double seaDeliveredSum = 0.0, seaMetresSum = 0.0;
        SeaPassResult seaLastPass = null;
        float lastMetresPerHeight = 0f;
        float inflowSum = 0f;
        for (int i = 0; i < n; i++)
            inflowSum += inflow[i];
        // Slope (metres per model cell) at which eroded sediment is coarsest: SedimentSettings.coarseSlope's default;
        // the erosion model has no channel settings of its own to read it from.
        const float SupplyCoarseSlope = 0.15f;

        // One deposition pass with the ledger and the grain on (issue #186): the same arithmetic as Deposit (pinned by
        // ErosionDepositTests), plus the sediment budget of the pass and the grain of what each cell deposits and of
        // what reaches the sea. Each pass conserves mass on its own (ApplyCore), so the totals accumulated here close.
        void SupplyGrains()
        {
            float top = Mathf.Max(1e-6f, h.Max());
            float metresPerHeight = relief / top; // model height units to metres, as the strata read them (h/top*reliefCells)
            float metresPerModelCell = Mathf.Max(p.erosionCellSize, p.cellSize);
            for (int i = 0; i < n; i++)
            {
                // Grain of the sediment cell i's own erosion supplies: coarse on steep slopes and hard rock
                // (Sediment.SupplyGrain); slope = the cell's drop to its receiver in metres over the model cell size.
                int r = receiver[i];
                float drop = r >= 0 ? Mathf.Max(0f, h[i] - h[r]) : 0f;
                float slope = drop * metresPerHeight / metresPerModelCell;
                supplyGrain[i] = Sediment.SupplyGrain(slope, strata.Strength(sites[i], h[i] / top * reliefCells), SupplyCoarseSlope);
            }
        }

        void DepositWithKeeps()
        {
            SupplyGrains();
            Array.Copy(deposited, depositBefore, n);
            ErosionDeposit.ApplyWithGrain(h, eroded, load, inflow, receiver, area, stack, count, outlet, sink, baseLevel,
                deposited, p.deposition, delivered, supplyGrain, keeps.inflowGrain, passGrain, deliveredGrain,
                out float sinkFill, out float lostAtSink);
            passSinkFill = sinkFill;
            passLost = lostAtSink;
            float kept = 0f, deliveredSum = 0f, erodedSum = 0f, yieldSum = 0f;
            int land = 0;
            for (int i = 0; i < n; i++)
            {
                float gain = deposited[i] - depositBefore[i]; // what this pass deposited here: a channel keep, or a lake fill at a sink
                if (gain > 0f)
                {
                    depositMass[i] += gain;
                    depositGrainMass[i] += passGrain[i] * gain;
                    if (receiver[i] >= 0)
                        kept += gain;
                }
                if (delivered[i] > 0f)
                {
                    seaMass[i] += delivered[i];
                    seaGrainMass[i] += deliveredGrain[i] * delivered[i];
                    deliveredSum += delivered[i];
                }
                erodedSum += eroded[i];
                if (!outlet[i])
                {
                    yieldSum += eroded[i];
                    land++;
                }
            }
            keptTotal += kept;
            deliveredTotal += deliveredSum;
            sinkFillTotal += sinkFill;
            lostTotal += lostAtSink;
            erodedTotal += erodedSum;
            yieldTotal += yieldSum / Mathf.Max(1, land) * inflowSum; // the world rivers' sediment, as ApplyCore's yield weighs it
        }

        for (int iteration = 0; iteration < p.erosionIterations; iteration++)
        {
            // Contributions with a time window (FEATURE-REGIONS.md 2.1, "Time"): the conditions are combined again for this share
            // of the run, by the same rules. Null when every contribution acts over the whole run (the arrays are then fixed).
            if (changing != null && iteration > 0)
            {
                float t = iteration / (float)p.erosionIterations;
                changing.UpliftAt(t, uplift);
                if (iteration % StrataUpdateInterval == 0)
                    changing.ErodibilityAt(t, erodibility);
            }
            if (iteration % StrataUpdateInterval == 0)
            {
                float top = Mathf.Max(1e-6f, h.Max());
                for (int i = 0; i < n; i++)
                {
                    float k = strata.Erodibility(sites[i], h[i] / top * reliefCells);
                    rockK[i] = erodibility[i] * k;
                    creep[i] = Mathf.Min(k, maxCreepFactor);
                }
            }

            // Uplift (not of the sea floor).
            for (int i = 0; i < n; i++)
            {
                if ((sea == null || !sea.Sea[i]) && !builtLand[i])
                    h[i] += uplift[i];
            }
            CapAtBed();
            // Outlets erode down to their base level; one standing below it is not raised (water ponds up to it instead).
            baseLevels(h, baseLevel);
            // Closed basins (P23, #99): a hollow whose lake evaporates all the runoff its catchment collects sends nothing over
            // its rim. Its lake is a sink at the balance level: still water, so it does not incise (P2), and sediment settles in it.
            Array.Clear(sink, 0, n);
            if (iteration > 0 && !float.IsInfinity(lakeShare))
                sinks = Outlets.CloseBasins(h, baseLevel, area, receiver, lakeShare, gx, gz, i => inflow[i] > 0f, sink);
            for (int i = 0; i < n; i++)
            {
                outlet[i] = !float.IsNaN(baseLevel[i]);
                if (outlet[i] && baseLevel[i] <= h[i])
                {
                    ledger.Dropped += h[i] - baseLevel[i];
                    h[i] = baseLevel[i];
                }
            }

            Route();
            if (sinks > 0)
            {
                // A catchment larger than the region itself holds water from beyond the map (P3): a world river runs into this
                // hollow, which is therefore no closed basin (P23, #83). Lift it, so the river fills it and spills on.
                for (int pass = 0; pass < MaxFedPasses; pass++)
                {
                    int lifted = FedBasinRules.LiftFedSinks(sink, baseLevel, area, n, gx, gz);
                    if (lifted == 0)
                        break;
                    sinks -= lifted;
                    for (int i = 0; i < n; i++)
                        outlet[i] = !float.IsNaN(baseLevel[i]);
                    Route();
                }
            }

            // Stream-power incision, implicit in the receiver's new height (unconditionally stable; ErosionStep, float on purpose, #262).
            ErosionStep.Incise(h, receiver, receiverDist, area, rockK, stack, count, p.erodibility, p.areaExponent, eroded, deposited);
            if (p.deposition > 0f)
            {
                // The ledger path hands back what each base-level cell delivers; its arithmetic is Deposit's (pinned by ErosionDepositTests).
                if (keepLedger)
                    DepositWithKeeps();
                else if (iteration >= windowStart)
                {
                    // The sea fill settles each grain class over its own length (layer 21), so it needs the grain of what each mouth
                    // delivers: the same pass with the grain tracked (bookkeeping only; the heights and loads are Apply's exactly).
                    SupplyGrains();
                    Array.Copy(deposited, depositBefore, n);
                    ErosionDeposit.ApplyWithGrain(h, eroded, load, inflow, receiver, area, stack, count, outlet, sink, baseLevel, deposited,
                        p.deposition, delivered, supplyGrain, keeps.inflowGrain, passGrain, deliveredGrain, out passSinkFill, out passLost);
                }
                else
                {
                    Array.Copy(deposited, depositBefore, n);
                    ErosionDeposit.ApplyWithLedger(h, eroded, load, inflow, receiver, area, stack, count, outlet, sink, baseLevel, deposited,
                        p.deposition, delivered, out passSinkFill, out passLost);
                }
                // The ledger of this pass (double sums): where the load went, before the sea fill changes the mask.
                double deliveredToSea = 0.0, deliveredToLandEdge = 0.0, kept = 0.0, erodedSum = 0.0;
                for (int i = 0; i < n; i++)
                {
                    erodedSum += eroded[i];
                    if (receiver[i] >= 0)
                        kept += Math.Max(0f, deposited[i] - depositBefore[i]);
                    if (delivered[i] > 0f)
                    {
                        if (sea != null && sea.Sea[i])
                            deliveredToSea += delivered[i];
                        else
                            deliveredToLandEdge += delivered[i];
                    }
                }
                // The sea keeps part of what reaches it while sea level stands still (D3); the rest is carried away.
                SeaPassResult seaPass = null;
                if (iteration >= windowStart)
                {
                    float top = Mathf.Max(1e-6f, h.Max());
                    lastMetresPerHeight = relief / top;
                    seaPass = SeaFillPass.Run(sea, delivered, outlet, receiver, area, h, lastMetresPerHeight, seaSettings, landHeight, deliveredGrain);
                    foreach (int cell in seaPass.Cells)
                    {
                        builtLand[cell] = true;
                        h[cell] = landHeight[cell];
                    }
                    seaPasses++;
                    enclosedTotal += seaPass.EnclosedCells;
                }
                ledger.Eroded += erodedSum;
                ledger.Yield += ErosionLedger.YieldDivisor(eroded, outlet, out _) * inflowSum;
                ledger.Kept += kept;
                ledger.Lake += passSinkFill;
                ledger.Lost += passLost;
                ledger.LandEdgeOutlet += deliveredToLandEdge;
                if (seaPass != null)
                {
                    ledger.RetainedAtSea += seaPass.Retained;
                    ledger.RemovedByWaves += seaPass.RemovedByWaves;
                    ledger.WashloadAtSea += seaPass.Washload;
                    ledger.NoRoom += seaPass.NoRoom;
                    seaDeliveredSum += seaPass.Delivered;
                    seaMetresSum += seaPass.Metres;
                    seaLastPass = seaPass;
                }
                else
                {
                    ledger.RemovedByWaves += deliveredToSea;
                }
            }

            // Hillslope creep.
            Diffuse(h, outlet, gx, gz, p.hillslopeDiffusion, creep);
            CapAtBed();

            int quarter = Mathf.Max(1, p.erosionIterations / 4);
            if (observe != null && (iteration == 0 || (iteration + 1) % quarter == 0 || iteration == p.erosionIterations - 1))
                observe(iteration + 1, h, receiver, area, rockK);
        }
        if (ErosionGridExport.Enabled)
        {
            ErosionGridExport.Write("Sink", sink.Select(b => b ? 1f : 0f).ToArray(), gx, gz);
        }
        if (loopsOpened > 0 || loopsLeft > 0)
            Log.Message($"[LivingLandscapes] Erosion model routing: {loopsOpened} loop(s) where a world river's fixed course met the steepest way down " +
                        $"(a walled-in exit draining back into its own course) were opened over the lowest way out; {loopsLeft} routing(s) still had a loop.");
        if (!float.IsInfinity(lakeShare))
            Log.Message($"[LivingLandscapes] Erosion model closed basins (#99): {sinks} keep their water (lake area {lakeShare:G3} x catchment).");
        keepsOut = null;
        if (keepLedger)
        {
            // The sediment budget of the run: everything the model eroded or took in with the world rivers ended up
            // deposited, delivered to the sea, or lost at a sink. Closure 1 says the wiring kept every grain accounted for.
            float closure = (keptTotal + deliveredTotal + sinkFillTotal + lostTotal) / Mathf.Max(1e-9f, erodedTotal + yieldTotal);
            float grainSum = 0f, grainMass = 0f;
            int grainCells = 0;
            for (int i = 0; i < n; i++)
            {
                if (depositMass[i] > 0f)
                {
                    grainSum += depositGrainMass[i];
                    grainMass += depositMass[i];
                    grainCells++;
                }
            }
            float metresPerHeight = relief / Mathf.Max(1e-6f, h.Max());
            float metresPerModelCell = Mathf.Max(p.erosionCellSize, p.cellSize);
            Log.Message($"[LivingLandscapes] Erosion keeps: grain mean {grainSum / Mathf.Max(1e-9f, grainMass):F3} over {grainCells} cells, " +
                $"delivered {deliveredTotal * metresPerHeight * metresPerModelCell * metresPerModelCell:F0} m3-equivalent (closure {closure:F6}), " +
                $"kept {keptTotal * metresPerHeight:F1} m, lake {sinkFillTotal * metresPerHeight:F1} m, lost at sinks {lostTotal * metresPerHeight:F1} m, " +
                $"eroded {erodedTotal * metresPerHeight:F1} m + inflow yield {yieldTotal * metresPerHeight:F1} m (over the whole run).");
            var o = new ErosionKeepsOutput { Kept = keptTotal, Delivered = deliveredTotal, SinkFill = sinkFillTotal, LostAtSink = lostTotal, Eroded = erodedTotal, InflowYield = yieldTotal };
            if (keeps.depositGrain)
            {
                o.DepositGrain = new float[n];
                for (int i = 0; i < n; i++)
                {
                    if (depositMass[i] > 0f)
                        o.DepositGrain[i] = depositGrainMass[i] / depositMass[i];
                }
            }
            if (keeps.seaSupply)
            {
                o.SeaSupply = new float[n];
                o.SeaSupplyGrain = new float[n];
                for (int i = 0; i < n; i++)
                {
                    o.SeaSupply[i] = seaMass[i] * metresPerHeight; // metres of load handed to the sea, summed over the run
                    if (seaMass[i] > 0f)
                        o.SeaSupplyGrain[i] = seaGrainMass[i] / seaMass[i];
                }
            }
            keepsOut = o;
        }
        ledgerOut = ledger;
        if (sea != null)
        {
            float mph = lastMetresPerHeight > 0f ? lastMetresPerHeight : relief / Mathf.Max(1e-6f, h.Max());
            Log.Message($"[LivingLandscapes] Sea fill (D3): {(seaFillOn ? $"on, stillstand window from iteration {windowStart} ({seaPasses} passes)" : "off (-ll-sea-fill=off)")}, " +
                        $"{sea.Initial} sea cells in the model, {sea.Promoted - enclosedTotal} filled to land and {enclosedTotal} cut off from the open sea and made land ({(float)sea.Promoted / Mathf.Max(1, sea.Initial):P1} of the sea), " +
                        $"sediment delivered to the sea in the window {seaDeliveredSum * mph:F1} m of model cell thickness ({seaMetresSum:G4} m summed over cells at {p.seaMetresPerReferenceRiver:G3} m per reference river per pass); " +
                        $"ledger in model height units: eroded {ledger.Eroded:G5} + yield {ledger.Yield:G5} = kept {ledger.Kept:G5} + lake {ledger.Lake:G5} + retained at sea {ledger.RetainedAtSea:G5} " +
                        $"+ removed by waves {ledger.RemovedByWaves:G5} + washload past the jet {ledger.WashloadAtSea:G5} + no room {ledger.NoRoom:G5} + land-edge outlets {ledger.LandEdgeOutlet:G5} + lost at sinks {ledger.Lost:G5} " +
                        $"main mouth, last pass: Q_s {seaLastPass?.MainQs:G4} m, Q_w {seaLastPass?.MainQw:G4} m, R {seaLastPass?.MainR:G4}, kept {seaLastPass?.MainRetainedMetres:G4} m, raised {seaLastPass?.MainRaisedCells:F0} cells by {seaLastPass?.MainThickness:G3} m on average; " +
                        $"its jet (settling law): speed {seaLastPass?.MainSpeed:G3} m/s, depth {seaLastPass?.MainDepth:G3} m, grain {seaLastPass?.MainGrain:F2}, settles within reach {seaLastPass?.MainSettlingShare:P1} at a mean {seaLastPass?.MainSettleDistance:F1} map cells from the mouth (reach {seaLastPass?.MainReach:F0}); " +
                        $"+ dropped by the outlet clamp and bed cap {ledger.Dropped:G5} (closure {ledger.Closure:F6}; against the eroded ground alone {ledger.ErodedClosure:F6}).");
        }
        receiverOut = receiver;
        areaOut = area;
        baseLevelOut = baseLevel;
        depositedOut = deposited;
        modelTop = Mathf.Max(1e-6f, h.Max());
        return h;
    }

    /// <summary>
    /// Deposition (Davy and Lague 2009): the load runs down the drainage tree from the divides; each land cell keeps
    /// G x load / drainage area of it (rivers drop their load where they gather little more water and slow) and passes the
    /// rest on. What reaches base level (the sea, the region's edges) leaves the model; what reaches a closed basin's lake
    /// settles there, up to the lake's level. The arithmetic lives in <see cref="ErosionDeposit"/> (game-free, tested).
    /// </summary>
    private static void Deposit(float[] h, float[] eroded, float[] load, float[] inflow, int[] receiver, float[] area, int[] stack, int count,
        bool[] outlet, bool[] sink, float[] baseLevel, float[] deposited, GeologyGenerationExtension p)
    {
        ErosionDeposit.Apply(h, eroded, load, inflow, receiver, area, stack, count, outlet, sink, baseLevel, deposited, p.deposition);
    }

    /// <summary>Linear hillslope creep; weak rock (higher <paramref name="factor"/>) creeps faster.</summary>
    private static void Diffuse(float[] h, bool[] outlet, int gx, int gz, float k, float[] factor)
    {
        var next = (float[])h.Clone();
        for (int z = 1; z < gz - 1; z++)
        {
            for (int x = 1; x < gx - 1; x++)
            {
                int i = z * gx + x;
                if (outlet[i])
                    continue;
                // Hillslope diffusion (soil creep, Culling 1960), the law of HillslopeDiffusion.Laplacian and Step, kept as
                // float arithmetic on purpose: iterative + routing by height comparison, so double evaluation (commit
                // 0d69529) changed maps at fixed seeds (ulp differences amplified). See issue #262.
                float laplacian = Principles.HillslopeDiffusion.LaplacianFloat(h[i], h[i - 1], h[i + 1], h[i - gx], h[i + gx]);
                next[i] = Principles.HillslopeDiffusion.StepFloat(h[i], laplacian, k, factor[i]);
            }
        }
        Array.Copy(next, h, h.Length);
    }

    private static float Bilinear(float[] g, int gx, int gz, float x, float z)
    {
        x = Mathf.Clamp(x, 0f, gx - 1);
        z = Mathf.Clamp(z, 0f, gz - 1);
        int x0 = (int)x, z0 = (int)z;
        int x1 = Mathf.Min(x0 + 1, gx - 1), z1 = Mathf.Min(z0 + 1, gz - 1);
        float fx = x - x0, fz = z - z0;
        return Mathf.Lerp(Mathf.Lerp(g[z0 * gx + x0], g[z0 * gx + x1], fx), Mathf.Lerp(g[z1 * gx + x0], g[z1 * gx + x1], fx), fz);
    }
}
