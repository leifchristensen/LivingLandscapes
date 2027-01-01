using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>One channel across the map: its centre line and width, and where it ends.</summary>
public class RiverPlan
{
    /// <summary>Centre line of the main channel, upstream to downstream (map cells; ends may lie beyond the map).</summary>
    public List<Vector2> Main = new List<Vector2>();

    /// <summary>Channel width at each main point (narrower where a side branch takes part of the flow).</summary>
    public List<float> MainWidth = new List<float>();

    public float NominalWidth;

    /// <summary>Index of the channel this one joins at its last point (-1: it leaves the map).</summary>
    public int Parent = -1;

    /// <summary>Drainage area (map cells) the channel brings in from beyond the map; 0 if it starts inside.</summary>
    public float EntryArea;

    /// <summary>Drainage area (map cells) the channel's own sources supply inside the map (the springs a headwater river rises from).</summary>
    public float SourceArea;

    public bool WorldRiver;

    /// <summary>The world map's river comes onto the map along this channel (<see cref="RiverEntryRules.WorldEntries"/>); false for a creek
    /// from beyond the map's edge, also one that runs on into a river rising here.</summary>
    public bool WorldEntry;

    /// <summary>Vanilla's width for a world river along this channel (0 for the map's own channels).</summary>
    public float VanillaWidth;
}

/// <summary>The map's channels, larger first, and what carving them left in each cell.</summary>
public class RiverSystem
{
    public WaterRegimeDef Regime;

    public List<RiverPlan> Channels = new List<RiverPlan>();

    /// <summary>Base level of each cell (P1, <see cref="Outlets"/>): water leaves once its surface reaches it; NaN where it cannot leave.</summary>
    public float[] BaseLevel;

    /// <summary>Water surface height in each cell of a live channel (NaN elsewhere), set when the channels are carved.</summary>
    public float[] WaterLevel;

    /// <summary>Cells of a live channel's bed from bank to bank, under water or dry at the ordinary level (<see cref="OrdinaryWater"/>).</summary>
    public bool[] Bed;

    /// <summary>
    /// Whether a cell is river bed the water has left (a bar, the edge of the bed). A hollow there holds no water of its own: river sand and gravel let it
    /// sink to the river's level, and below that level the river has it already.
    /// </summary>
    public bool DryBed(int cell) => Bed != null && Bed[cell] && (WaterLevel == null || float.IsNaN(WaterLevel[cell]));

    /// <summary>Downstream direction (unit) in each cell of a live channel, set when the channels are carved.</summary>
    public Vector2[] Flow;

    /// <summary>Channel index in each cell of a live channel (-1 elsewhere).</summary>
    public int[] ChannelOf;

    /// <summary>Cells of a channel's still water (a source lake): no current.</summary>
    public bool[] Still;

    /// <summary>
    /// Drainage lines whose water the ground absorbs before it can run as a channel at least two cells wide: seeps,
    /// saturated ground (marsh, mud) rather than moving water.
    /// </summary>
    public bool[] Seep;

    /// <summary>Cells the channel stage left to the lake model (a hollow that can hold a lake, <see cref="Standing"/>).</summary>
    public bool[] HandedToLake;

    /// <summary>Cells the sediment budget treated as base level (<see cref="Standing"/>, outlets, source lakes).</summary>
    public bool[] CountedStanding;

    /// <summary>Cells of closed basins that keep their water (P23, #99): outlets at the lake's level, a dry basin's floor.</summary>
    public bool[] Sink;

    /// <summary>The tile's yield scale, the share of the map's own runoff its world flow lets through (#216, <see cref="Environment.MapComponent_Environment.PlannedYieldScale"/>).</summary>
    public float YieldScale = 1f;

    /// <summary>How close each seep comes to running water, 0..1 (its width as a share of moving water's); 0 elsewhere.</summary>
    public float[] SeepWater;

    /// <summary>Alluvium (metres) the channels deposited, per cell (<see cref="Sediment"/>).</summary>
    public float[] Alluvium;

    /// <summary>Grain size of that alluvium, 0 clay and silt to 1 gravel (0 where there is none).</summary>
    public float[] GrainSize;

    /// <summary>
    /// Measurement only (L17, owner decision 2026-12-12): the part of <see cref="Alluvium"/> each cell took from deposits of its own
    /// channel (<see cref="ChannelOf"/> as it stood when the deposits were laid), and that part's grain index. Invariant 9 (grain
    /// does not coarsen downstream) walks these: what the river itself laid, before other channels' deposits mix in
    /// (<see cref="ChannelDeposit"/>). "Its own" is booked by the cell being walked when the load settles: load carried in from
    /// upstream (a tributary's load handed on to the main stem below the junction, or load a seep passes on) that settles from the
    /// main stem's water counts as the main stem's own deposit. Nothing reads them back into the map.
    /// </summary>
    public float[] OwnAlluvium, OwnGrainSize;

    /// <summary>
    /// Metres the feedback passes raised the ground with the channels' deposits (<see cref="DepositLedger.Aggraded"/>); every cell's deposit,
    /// the traces thinner than the alluvium layer shows included.
    /// </summary>
    public float[] Aggraded;

    /// <summary>
    /// Where the world rivers' courses run as moving water: the cell, the width its discharge gave it (cells) and the unit
    /// vector across the flow. Read by the placed-width invariant (13).
    /// </summary>
    public List<(int cell, float planned, Vector2 across)> WorldCourseWidths = new List<(int, float, Vector2)>();

    /// <summary>The first and last of those cells on each world river's course, with their widths: its water runs unbroken from the one to the other (invariant 13).</summary>
    public List<(int first, float firstWidth, int last, float lastWidth)> WorldCourseEnds = new List<(int, float, int, float)>();

    /// <summary>Where each world river's water ends after the final routing (invariant 14); empty without a world river's water.</summary>
    public List<WorldRiverWater> WorldDischarge = new List<WorldRiverWater>();

    /// <summary>The cell the first world course's water ends in (-1: no course): the exit crossing of invariant 14.</summary>
    public int WorldCourseEnd = -1;

    /// <summary>The sea's water cells where the world course ends in the sea, else null.</summary>
    public bool[] WorldExitSea;

    /// <summary>Map edge cells where a world river's own water comes in (invariant 11: never more than the world map's rivers).</summary>
    public int WorldEdgeSources;

    /// <summary>The junction invariant's findings on the final network (invariant 10).</summary>
    public JunctionAudit Junctions;

    /// <summary>(D5, accommodation) Standing land-water cells whose bed the feedback passes raised (each counted once).</summary>
    public int AccommodationRaisedCells;

    /// <summary>Metres times cells of that rise (a cell is 1 m², so this is m³); 0 with the setting off.</summary>
    public float AccommodationRaisedVolume;

    /// <summary>Of those raised cells, the ones still standing water when the passes end: the rest filled up to marsh or ground.</summary>
    public int AccommodationStillStanding;

    /// <summary>
    /// Alluvium cells thicker than 0.05 m by the grain index of their deposit (below 0.33, 0.33 to 0.5, above 0.5), as the
    /// sediment layers counted them; for the water-energy report (#275).
    /// </summary>
    public int SiltyCells, MidGrainCells, CoarseGrainCells;

    /// <summary>
    /// Water-energy report lines (WATER-ENERGY.md section 11, #275): measured during generation, printed in the export summary.
    /// Reporting only: nothing reads them back into the map.
    /// </summary>
    public List<string> WaterEnergyReport = new List<string>();

    /// <summary>
    /// One line per channel cell of the finished network: its water, real flow, width, depth, speed and slope (issue 391). Written to
    /// <c>rivers.csv</c> by a test run (-ll-export), null otherwise; nothing reads it back into the map.
    /// </summary>
    public string RiverTable;

    /// <summary>Stretches of river whose bed was made by their moving water and sand (<see cref="RiverBedFlow"/>, issue #446). For checks and reports.</summary>
    public readonly List<RiverBedReach> MovingBeds = new List<RiverBedReach>();

    /// <summary>
    /// The grain loads of the final sediment walk (speed, depth, slope, per-class deposit, local pick-up and load carried in per
    /// cell; #186 grain order 4). Its speed and depth are the river's own speed the wading rule reads when the ground is
    /// classified (<see cref="WadingField"/>, issue 389); the rest is measurement only, kept for the invariant 9 diagnosis table.
    /// Null until the sediment walk has run.
    /// </summary>
    public GrainLoads FinalGrains;

    /// <summary>
    /// Measurement only (issue 379): what the last pass's laying step was offered, laid and sent on per grain class and source cell,
    /// for the sediment checks (invariants 15 to 20, <see cref="SedimentChecks"/>). The sediment is laid by the passes; the checks
    /// judge the last one (owner decision 2026-12-22), with its own river walk (<see cref="LaidGrains"/>). Null until the layers
    /// are built, or when no pass ran. Nothing reads it back into the map.
    /// </summary>
    public LaidBooks Laid;

    /// <summary>Measurement only (issue 379): the river walk of the last pass, whose laying step <see cref="Laid"/> records. Null when no pass ran.</summary>
    public GrainLoads LaidGrains;

    /// <summary>
    /// Measurement only (#186 grain order 4): ground and water surface before the first feedback (aggradation) pass and after
    /// each, for the invariant 2 and dry-hollow diagnosis lines. Null when no feedback pass ran. Nothing reads it back.
    /// </summary>
    public AggradationTrace Aggradation;


    public RiverPlan WorldRiver => Channels.Find(c => c.WorldRiver);
}

/// <summary>
/// Measurement only (#186 grain order 4): what each feedback (aggradation) pass did to the ground and the water surface. Snapshot 0
/// is the ground before the first pass; snapshot p + 1 the ground after pass p and its re-routing. Per pass also the rise it laid,
/// which cells it treated as standing water (their water surface is not raised with the bed), which ran as moving water, and the
/// deposit of each grain class the budget dropped in each cell. Copies only: nothing here is read back into the map.
/// </summary>
public sealed class AggradationTrace
{
    /// <summary>Ground height and water surface (spill surface the water was routed over), one copy per snapshot.</summary>
    public readonly List<float[]> Bed = new List<float[]>(), Water = new List<float[]>();

    /// <summary>Per pass: the graded rise of each cell (m).</summary>
    public readonly List<float[]> Rise = new List<float[]>();

    /// <summary>Per pass: cells treated as standing water (bed fills under the water) and cells of moving water.</summary>
    public readonly List<bool[]> Standing = new List<bool[]>(), Moving = new List<bool[]>();

    /// <summary>Per pass: [class][cell] deposit of the pass's sediment walk in the budget's units (null when the grain loads are off).
    /// This is the walk's raw drop, before Aggrade sets the deposit to zero on cells that are not moving water and before Spread:
    /// on standing water none of it is laid, and the alluvium spread in from moving neighbours is not recorded here.</summary>
    public readonly List<float[][]> ClassDeposit = new List<float[][]>();

    public int Passes => Rise.Count;

    public void Snapshot(float[] bed, float[] water)
    {
        Bed.Add((float[])bed.Clone());
        Water.Add((float[])water.Clone());
    }
}

/// <summary>Cell index of a map position (clamped to the map).</summary>
public static class RiverGrid
{
    public static int Index(Vector2 v, int sizeX, int sizeZ) =>
        Mathf.Clamp((int)v.y, 0, sizeZ - 1) * sizeX + Mathf.Clamp((int)v.x, 0, sizeX - 1);
}
