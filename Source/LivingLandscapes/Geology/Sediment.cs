using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>Tuning of <see cref="Sediment"/>, set with the channel settings in XML. Units are relative; thickness comes out in metres.</summary>
public class SedimentSettings
{
    /// <summary>A channel can carry this much sediment per unit of stream power (discharge times slope).</summary>
    public float capacityPerPower = 1f;

    /// <summary>
    /// Sediment clear water erodes from a channel cell's bed and banks per unit of stream power, on the weakest rock (none on the
    /// strongest). Water that arrives loaded takes less, none at its capacity (<see cref="Principles.SedimentTransport.SparePickupShareFloat"/>).
    /// </summary>
    public float erosionPerPower = 0.08f;

    /// <summary>
    /// Water entering the map arrives loaded from the land upstream (P7, a graded river): a river from far away neither builds
    /// nor cuts its bed on average, so it carries its capacity on its own graded slope, capacityPerPower x q x S, with S from
    /// <see cref="ChannelGeometry.GradedSlope"/>. This multiplies that load: above 1 the river arrives
    /// overloaded (it aggrades), below 1 hungry.
    /// </summary>
    public float entryGrade = 1f;

    /// <summary>Slope (metres per cell) at which eroded sediment is coarsest; gentler ground supplies finer.</summary>
    public float coarseSlope = 0.15f;

    /// <summary>
    /// Floodplain: a channel cell's deposit spreads over ground no higher than its flood stage above its water, out to
    /// <see cref="floodplainWidths"/> channel widths times the grain's lateral reach (Gaussian, most near the channel), at most
    /// <see cref="maxReach"/> cells. The flood stage is this many of the channel's own bankfull depths above its water
    /// (<see cref="Principles.SedimentTransport.FloodStage"/>): 1 is Rosgen's (1994) flood-prone area, the ground below twice the
    /// bankfull depth from the thalweg, about the 50-year flood (owner 2026-12-10: flood reach follows each channel, not one
    /// height for every river). It replaced one flood height of 1.5 m for every channel.
    /// </summary>
    public float floodStageDepths = 1f;
    public float floodplainWidths = 4f;

    /// <summary>
    /// Stand-in (a cost cap, not a law): the floodplain search never looks further than this many cells. With the flood reach
    /// following the channel width the fines' reach on the widest rivers would otherwise search hundreds of cells per channel cell.
    /// </summary>
    public float maxReach = 30f;

    /// <summary>
    /// Point bars: in a bend the flow spirals and sweeps sediment to the inner bank. A deposit's spread leans toward the inside of
    /// the bend by this much at full curvature, and stays coarse there, while the outer (cut) bank gets little and fine.
    /// </summary>
    public float bendBias = 2.5f;

    /// <summary>
    /// Where a river meets still water (base level) its load leaves the mouth as a plane turbulent jet: the jet's half-width
    /// grows as b(x) = w / 2 + jetSpreadRate x along its axis, and each grain class settles over its own settling length along
    /// the march, so the deposit falls along the axis and is a Gaussian of half-width b across it (a mouth bar and the lobe beyond).
    /// </summary>
    public float jetSpreadRate = 0.12f;

    /// <summary>
    /// Real units (owner 2026-12-10, reversing the per-map scale of 2026-10-20): one conversion from the budget's units to metres,
    /// the same on every map (<see cref="Principles.SedimentBudget.MetresPerBudgetUnit"/>, <see cref="DepositLedger.Kappa"/>). A map
    /// with only small streams may show little or no alluvium; a big lowland river shows metres.
    ///
    /// accumulationYears: the time the deposits gathered over, the Holocene, 11,700 years (Walker et al. 2009, J. Quaternary
    /// Science 24, 3-17, the GSSP of the Holocene base). Tuning value.
    /// </summary>
    public float accumulationYears = 11700f;

    /// <summary>
    /// Bagnold's transport efficiency e (immersed weight rate over stream power) for the load the budget carries: about 0.01 for
    /// the suspended load of sand-bed rivers, e_s (1 - e_b) = 0.015 x 0.85 in Bagnold (1966, USGS Professional Paper 422-I).
    /// </summary>
    public float transportEfficiency = 0.01f;

    /// <summary>
    /// Calibration constant (the one tuning value of the real units). Plainly: an empirical scale factor for the model budget, not a
    /// measured intermittency. It stands for everything the conversion leaves out: the budget's capacity k q S is a stream-power
    /// index, not a flux, so Bagnold's suspended-load factor u / w_s (10 to 1000 for sand and fines) is dropped, and the model's
    /// discharge units per m^3/s were taken as one number. Restated 2026-12-25 (owner: "Restate in 396") from 1.7e-5 to 1.377e-4,
    /// 8.1 times larger, together with <see cref="dischargePerCubicMetre"/> (4000 to 32,400, 8.1 times larger): the deposit
    /// thickness depends only on their quotient, which is unchanged, so the calibration below still stands. 1.377e-4 of the
    /// Holocene is about 590 days of sustained transport. Fitted once, never per map, so that the 90th percentile of the
    /// covered ground on the stack's flat maps with a large lowland river lies in the published range of Holocene floodplain
    /// alluvium of lowland rivers, 1 to 3 m of overbank fines (Brown 1997, Alluvial Geoarchaeology, Cambridge University Press,
    /// chapter 2; Notebaert and Verstraeten 2010, Earth-Science Reviews 103, 163-182; both cited from memory). Measured at the layer
    /// 14 review (battery st14-exp3, kappa 15.85 m per budget unit): 90th percentile of covered ground d1 2.61 m, r1 1.58 m,
    /// f1 1.71 m, h1 1.03 m (median 1.65 m).
    /// </summary>
    public float activeShare = 1.377e-4f;

    /// <summary>
    /// The model's discharge units per m^3/s (M). The model's water is tied to real flow by the width relation alone: a channel
    /// is 0.04 sqrt(q) cells wide (<see cref="TerrainChannelSettings.widthPerSqrtDischarge"/>) and a real river 7.2 sqrt(Q) m, so
    /// M = (7.2 / 0.04)^2 = 32,400 (<see cref="Principles.HydraulicGeometry.ModelDischargePerCubicMetre"/>). A model fact, not a
    /// tuning value: it changes only with those two, and is set from them when a map's generation starts
    /// (<see cref="ChannelGeometry.ModelDischargePerCubicMetre"/>); the value here is the shipped settings' result. It is listed on the
    /// Generation tuning page like every number of the tuning, but a value typed there is overwritten when the next map starts:
    /// change the channel width setting instead. Unit tests and tools that start no map use the value here. Until 2026-12-25 it was 4000, worked out with the depth rule that has since
    /// been replaced by real depths (issue 388); restated together with <see cref="activeShare"/>.
    /// </summary>
    public float dischargePerCubicMetre = 32400f;

    /// <summary>Pore fraction of a fresh alluvial deposit, 0.4 (sand and gravel 0.25-0.45, Wu and Wang 2006, J. Hydraulic Engineering 132, 1015-1016).</summary>
    public float porosity = 0.4f;

    /// <summary>Area of one map cell (m^2): one tile is one metre (owner decision 2026-12-04).</summary>
    public float cellArea = 1f;

    /// <summary>
    /// Accommodation and bypass (P28, sediment budget conservation; L14b, #186): a deposit fills at most the room under the flood
    /// surface that lays it (flood stage above the channel's water, or the mouth's for the jet), level - (ground + what is already
    /// laid there) (<see cref="Principles.SedimentBudget.RoomFloat"/>). Vertical accretion of a floodplain slows to nothing as it
    /// nears the flood level (Wolman and Leopold 1957, USGS Professional Paper 282-C). What finds no room is not lost: it stays in
    /// the water and travels on downstream, settling again where the water cannot carry it (the walk's capacity and settling law,
    /// P27) and there is room, until it reaches the
    /// sea, a lake or the map exit (<see cref="LayTotals"/>). There is no thickness cap besides the room (the old 3 m maxThickness
    /// stand-in was removed in L14b). False: no room limit, every deposit is laid where the settling law puts it.
    /// </summary>
    public bool accommodation = true;

    /// <summary>
    /// Thinner than this (metres) does not show as alluvium in the layer (a trace; booked as <see cref="LayTotals.Trace"/>, part of
    /// what is laid). A display threshold of the layer only (L14b review): the aggradation passes raise the ground by every deposit,
    /// traces included, so no volume is lost to it. A fixed number with no law behind it (pre-existing; listed for the owner).
    /// </summary>
    public float minThickness = 0.05f;

    /// <summary>
    /// The visible deposit line (metres): the ground rules draw alluvium (gravel bar, sandy bank, alluvial soil) and let rock give
    /// way only where the deposit is at least this thick. A deposit thinner than the plough layer (the Ap horizon, 20-30 cm; Soil
    /// Survey Staff 1999, Soil Taxonomy, USDA Agriculture Handbook 436) is mixed into the soil below it and does not make ground
    /// of its own. GroundRules.xml and GroundScatter.xml use the same number (a unit test checks it).
    /// </summary>
    public float visibleThickness = 0.25f;

    /// <summary>
    /// Threshold of motion (owner 2026-12-10, bank logic review): erosion and transport capacity act per grain class only on the
    /// shear stress above the class's critical stress (Shields), through the excess-shear factor 1 - tau_c / tau
    /// (<see cref="Principles.SedimentTransport.ExcessShearFactorFloat"/>); a flow below a class's threshold neither picks that class
    /// up nor carries it. False: the old stream-power laws without a threshold.
    /// </summary>
    public bool motionThreshold = true;

    /// <summary>Main river network for the log's branch count: channels carrying at least this share of the world river's water.</summary>
    public float mainRiverShare = 0.12f;

    /// <summary>
    /// The grain table (HYDRO-UNIFICATION S3, #186): the load is carried as one number per grain class, and the capacity is shared
    /// among the classes the water is fast enough to carry. Coarsest first (the middle row is the reference grain: sand; it must stay sand when the table is changed, because
    /// <see cref="GrainLoads.SandClass"/> books loose beach sand to it and the settling constants are calibrated on it). <c>index</c> is the grain size the layers report
    /// for a pure class (inside the ground-rule bands of GroundRules.xml: gravel from 0.53, sand from 0.285), <c>diameter</c> the grain diameter in millimetres (the fall
    /// speed comes from the shared law, <see cref="GrainClass.FallSpeed"/>), and <c>criticalSpeed</c> the flow speed (m/s) at which
    /// the class starts to move (Hjulstrom/Shields). With <see cref="motionThreshold"/> on (the default), the
    /// one threshold of motion is the Shields critical stress of the diameter (<see cref="GrainClass.CriticalStress"/>), which takes the
    /// place of the speed logistic on criticalSpeed in the capacity share and the entry mix (L14 review: two thresholds disagreed,
    /// gravel 0.9 m/s against 14 Pa); criticalSpeed then only rules with the threshold off.
    /// </summary>
    public System.Collections.Generic.List<GrainClass> grains = new System.Collections.Generic.List<GrainClass>
    {
        new GrainClass { name = "gravel", index = 0.8f, diameter = 16f, criticalSpeed = 0.9f },
        new GrainClass { name = "sand", index = 0.42f, diameter = 0.5f, criticalSpeed = 0.4f },
        new GrainClass { name = "fines", index = 0.15f, diameter = 0.03f, criticalSpeed = 0.1f },
    };

    /// <summary>
    /// Multiplier on the physical settling length (one tile = one metre, owner decision 2026-12-04): the length is
    /// settlingCompression x u d / w_s cells, so 1 is true metres. Clamped below by <see cref="ellMin"/> cells.
    /// </summary>
    public float settlingCompression = 1f;
    public float ellMin = 1f;

    /// <summary>
    /// Floor on any speed (m/s) the grain model reads: the water speed in the settling length (GrainLoads.Length), and a class's
    /// speed of first movement where it sets the width of the competence logistic (GrainLoads.Competence) and sits in a
    /// denominator. Standing water (u = 0) would give a settling length of 0, which <see cref="GrainLoads.Settled"/> divides by:
    /// the load would settle in no distance at all, or the number would come out NaN. At this floor the length is the shortest the
    /// model allows (<see cref="ellMin"/> cells): still water still drops its load, just over a cell rather than instantly.
    /// </summary>
    public float uMin = 0.05f;

    /// <summary>
    /// Still-water floor on the flow depth (m) in the settling length (GrainLoads.Length): the length is the
    /// distance travelled while the grain falls through the depth, so a dry or film-thin cell (d = 0) would settle everything in
    /// one step; at this depth the length stays finite and is clamped by <see cref="ellMin"/> anyway.
    /// </summary>
    public float dMin = 0.05f;

    /// <summary>How sharply a class switches on around its critical speed (logistic steepness); a smooth weight, not a step.</summary>
    public float competenceSharpness = 6f;

    /// <summary>
    /// Overbank floods (we-8, issues #275 and #186; WATER-ENERGY.md section 7): how much of a river's mud passes in flood, 0..1.
    /// Each running channel cell leaves floodShare x (1 - exp(-w A / Q)) of the fines passing it on its
    /// floodplain (w the fines' fall speed, A the floodable ground belonging to that cell, Q the water passing), laid by the
    /// floodplain spread with the fines' grain. Small rivers keep silty plains, big ones much less. Only fines flood; sand and
    /// gravel already lie by the channel. 0: no floods. The one tuning value of the floods
    /// (the -ll-flood=share switch overrides it for calibration).
    /// </summary>
    public float floodShare = 1f;

    /// <summary>The number of cells the jet marches (the jet's length, in cells); the march's steps are the bins the deposit is spread over.</summary>
    public float jetMaxReach = 60f;

    /// <summary>
    /// Invariant 9 (DevTools, HYDRO-UNIFICATION S3 #186): how much the running mean of the deposit grain index along a channel
    /// may rise while walking downstream, in grain-index units (0..1, see <see cref="grains"/>). A river drops its gravel first
    /// and its fines last, so its deposits fine toward the mouth; a running mean that climbs more than this means gravel turning
    /// up downstream of sand. The check reads this default from the settings (the generator's copy is not kept on the map).
    /// </summary>
    public float coarsenTolerance = 0.15f;

    /// <summary>
    /// Invariant 9 ignores deposits thinner than this share of the channel's thickest deposit (#186): the few-centimetre lag at the
    /// edge of a bar says nothing about sorting, and on the failing maps it alone starts the running mean 0.2 to 0.3 below the bar
    /// that follows (f1, c4, f8; owner decision 2026-11-10 to make the check physically right, not looser: the tolerance is unchanged).
    /// </summary>
    public float minDepositShare = 0.2f;

    /// <summary>
    /// Invariant 9 ends a depositional reach after this many cells in a row with no deposit to speak of (#186): sorting is a property
    /// of a continuous reach, and the bar laid after a gap is a new one. Five is the look-ahead the model's own slope uses
    /// (<see cref="Hydraulics.TransportSteps"/>).
    /// </summary>
    public int depositGapCells = 5;
}

/// <summary>One row of the grain table (<see cref="SedimentSettings.grains"/>).</summary>
public class GrainClass
{
    public string name;
    public float index;
    public float diameter;

    /// <summary>Fall velocity (m/s) of this class in still water, from the shared law (Ferguson and Church 2004).</summary>
    public float FallSpeed => (float)Principles.SedimentTransport.FallVelocity(diameter / 1000.0);
    public float criticalSpeed;

    /// <summary>
    /// Critical bed shear stress (Pa) of this class: the Shields criterion with the Shields number from the grain size
    /// (Soulsby and Whitehouse 1997): gravel 16 mm about 14 Pa, sand 0.5 mm about 0.25 Pa, fines 0.03 mm about 0.08 Pa.
    /// </summary>
    public float CriticalStress
    {
        get
        {
            double d = diameter / 1000.0;
            return (float)Principles.BankStress.ShieldsCriticalStress(d, Principles.BankStress.ShieldsParameter(d));
        }
    }
}

/// <summary>
/// The sediment budget of the channel network (Docs/SEDIMENT-PLAN.md, issues #16 and #36). Every channel cell carries a load
/// downstream and has a capacity, its stream power (discharge x slope); where the load exceeds the capacity the excess
/// settles, coarsest first. Capacity is zero at base level (sea, lakes), so a river drops everything there (a delta); it falls
/// where the slope eases (fans, bars) and rises on steep reaches (erosion, coarse supply). Each deposit spreads over the ground
/// near its water (floodplain), coarse by the channel, fine farther out. The result is two fields: alluvium thickness and its
/// grain size, from which ground, soil and plants can follow. Nothing here names a delta, a levee or a bank: they are where
/// the budget puts sediment.
/// </summary>
public static partial class Sediment
{
    /// <summary>
    /// The grain of the sediment a cell's erosion supplies (0 mud .. 1 gravel): steep ground cuts coarser material than gentle
    /// (fully coarse at <paramref name="coarseSlope"/>, a fifth of that at none), and softer rock yields coarser than hard at
    /// the same slope. Extracted verbatim from <see cref="Deposits"/> (issue #186, G1/G2: the erosion model must remember the
    /// grain of what it moves, so the same number is reused for the deposited grain and the supply delivered to the sea).
    /// </summary>
    public static float SupplyGrain(float slope, float rock, float coarseSlope) =>
        Principles.SedimentTransport.SupplyGrainFloat(slope, coarseSlope, rock, 1e-4f);

    /// <summary>
    /// The load and capacity walk down the network: what each channel cell deposits, and its grain size. The load is conserved:
    /// what the water erodes (its bed and banks, <paramref name="gouged"/> ground its impact cut away, in the budget's units)
    /// joins it, and what settles leaves it. On loose sand (<paramref name="sand"/>) erosion is limited only by transport: the
    /// flow takes up as much as it can carry. Where the water divides (<paramref name="secondary"/>), the load divides with it,
    /// by the same share (#118). Conservation (P28): <paramref name="eroded"/> (the supply) equals <paramref name="total"/> (deposited)
    /// plus <paramref name="exits"/> (the load that leaves the network where a channel has no receiver), up to rounding.
    /// <paramref name="realWater"/> turns a channel's relative discharge into the water the real river carries through its drawn
    /// width (<see cref="ChannelGeometry.RealWater"/>, issue 388): capacity, supply and the load a river brings in are worked out
    /// from that, so a river drawn narrower than it is carries a real river's sediment through each cell of its width. Without
    /// one every channel is taken at its real size. <paramref name="gradedSlope"/> gives the slope the river of a relative discharge
    /// runs at in balance (<see cref="ChannelGeometry.GradedSlope"/>): the load water enters the map with is worked out on it, so it is
    /// required where <paramref name="inflow"/> brings any in over land.
    /// </summary>
    public static void Deposits(List<int> cells, int[] receiver, float[] discharge, float dischargeScale, float[] filled,
        float[] inflow, float[] rockStrength, bool[] baseLevel, int sizeX, SedimentSettings p,
        out float[] deposit, out float[] depositGrain, out float total, out float atBase, out float eroded, out float exits, float[] gouged = null,
        bool[] sand = null, ConfluenceZones zones = null, int[] secondary = null, float[] secondaryShare = null, GrainLoads grains = null,
        System.Func<float, float> realWater = null, System.Func<float, float> gradedSlope = null)
    {
        if (grains == null)
            throw new System.ArgumentNullException(nameof(grains), "the sediment walk carries its load per grain class: make the loads with GrainLoads.Create");
        DepositsByClass(cells, receiver, discharge, dischargeScale, filled, inflow, rockStrength, baseLevel, sizeX, p, out deposit, out depositGrain,
            out total, out atBase, out eroded, out exits, gouged, sand, zones, secondary, secondaryShare, grains, realWater, gradedSlope);
    }

    /// <summary>
    /// Lays one deposit of a channel cell over the floodplain: ground near its water, within reach, Gaussian, leaning to the inside
    /// of a bend or the slow side of a junction, and only across and down the flow, never on ground upstream of the cell (sediment
    /// moves with the water, L18). The deposit is one grain class: <paramref name="classGrain"/> is its grain index and
    /// its lateral reach is <paramref name="lateral"/> times the common one (S3b): coarse stays by the channel, fines are carried
    /// across the plain. The flood surface stands <paramref name="stage"/> metres above the channel's water and its reach follows the
    /// channel's width with no floor (<see cref="Principles.SedimentTransport.FloodReach"/>); a cell takes at most
    /// the room under it (<see cref="SpreadBed.Lay"/>). Returns the part of <paramref name="amount"/> that found no room or no ground
    /// at all (all of it when no ground lies within reach under the flood surface): it stays in the water and travels on (L14b).
    /// Where this cell's water cannot go (L18) is judged two ways, both from the water itself: a cell whose water surface stands
    /// above this cell's flood surface (hydraulic head: this cell's water cannot rise to it), and ground behind the line across
    /// this cell's own flow (advection: the load moves with the water).
    /// </summary>
    private static float Floodplain(int c, float amount, float width, Vector2[] flow, int[] receiver, ConfluenceZones zones, float[] filled,
        float[] natural, int sizeX, int sizeZ, SedimentSettings p, SpreadBed bed, List<(int cell, float weight, float d)> weights,
        float classGrain, float lateral, float stage, System.Func<int, bool> stillWater = null)
    {
        float reach = Mathf.Min((float)Principles.SedimentTransport.FloodReach(width, p.floodplainWidths, lateral), p.maxReach);
        float level = filled[c] + stage;
        // The inside of the bend: the side the flow turns toward over the next few cells, and how sharply.
        Vector2 inner = Vector2.zero;
        if (flow != null && flow[c] != Vector2.zero)
        {
            int ahead = c;
            for (int s = 0; s < 3 && receiver[ahead] >= 0; s++)
                ahead = receiver[ahead];
            Vector2 f1 = flow[c], f2 = flow[ahead] != Vector2.zero ? flow[ahead] : f1;
            float turn = f1.x * f2.y - f1.y * f2.x;
            inner = new Vector2(-f1.y, f1.x) * turn;
        }
        // Below a junction the slow water lies along the tributary's bank: the deposit leans there instead (the stronger
        // of the two, not both).
        if (zones != null && zones.SlowShare[c] > 0f && zones.SlowShare[c] > inner.magnitude)
            inner = zones.SlowSide[c] * zones.SlowShare[c];
        int cx = c % sizeX, cz = c / sizeX, r = Mathf.CeilToInt(reach);
        // Sediment moves with the water (advection, L18): the deposit goes across the flow onto the floodplain and on down it,
        // never back up against it. The flow's direction here is the water's own (flow[c]); where it has none, the step to the
        // cell the water runs to. Cells behind the line across the flow through this cell get nothing. With no direction at
        // all (no flow and no receiver) the water has no "upstream" and the spread stays all round. The receiver step is the
        // primary way only: where the water divides (#118), ground along the second way can fall behind this line; production
        // passes the smoothed flow (Hydraulics.Directions), so the fallback is rare.
        Vector2 downstream = flow != null ? flow[c] : Vector2.zero;
        if (downstream == Vector2.zero && receiver[c] >= 0)
            downstream = new Vector2(receiver[c] % sizeX - cx, receiver[c] / sizeX - cz);
        weights.Clear();
        float sum = 0f;
        for (int dz = -r; dz <= r; dz++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ)
                    continue;
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                int i = z * sizeX + x;
                // Hydraulic head (L18): the flood water stands at level; ground above it, and water standing above it (filled: a
                // lake, a hollow's spill surface or another channel's water), lie higher than this cell's water can rise.
                if (d > reach || natural[i] > level || filled[i] > level)
                    continue;
                if (downstream.x * dx + downstream.y * dz < 0f)
                    continue; // upstream of the dropping cell: the water does not carry its load there
                float lean = d > 0f ? Vector2.Dot(inner, new Vector2(dx, dz)) / d : 0f;
                // The floodplain law (Principles.SedimentTransport.FloodplainDeposit): a Gaussian of sigma = reachWidths x channelWidth
                // / 2. floodReach is floodplainWidths x width x the grain's lateral ratio (FloodReach), capped at maxReach (the cost
                // cap), so it is passed as one reach (reachWidths 1) of "channel width" floodReach: the same float sigma as before.
                float floodReach = reach;
                float weight = Principles.SedimentTransport.FloodplainDepositFloat(d, floodReach, 1f) * Mathf.Max(0.1f, 1f + p.bendBias * lean);
                weights.Add((i, weight, d));
                sum += weight;
            }
        }
        if (sum <= 0f)
            return amount;
        // With the graded-bed limit a river cell's room depends on what the cells running into it hold, so the river's cells are
        // laid first and in order: by the water surface, highest first, and on a level surface by how far down the flow they lie
        // (then by index, so the order is fixed). Ground beside the river has no such limit and no cell runs into a river cell
        // from it, so its order does not matter and it is laid after, unsorted (sorting every cell cost half a second a map).
        if (bed.DonorStart != null)
        {
            int rivers = 0;
            for (int j = 0; j < weights.Count; j++)
            {
                if (!bed.InNetwork[weights[j].cell])
                    continue;
                (weights[rivers], weights[j]) = (weights[j], weights[rivers]);
                rivers++;
            }
            if (rivers > 1)
            {
                weights.Sort(0, rivers, Comparer<(int cell, float weight, float d)>.Create((a, b) =>
                {
                    int byLevel = filled[b.cell].CompareTo(filled[a.cell]);
                    if (byLevel != 0)
                        return byLevel;
                    float alongA = downstream.x * (a.cell % sizeX - cx) + downstream.y * (a.cell / sizeX - cz);
                    float alongB = downstream.x * (b.cell % sizeX - cx) + downstream.y * (b.cell / sizeX - cz);
                    int byFlow = alongA.CompareTo(alongB);
                    return byFlow != 0 ? byFlow : a.cell.CompareTo(b.cell);
                }));
            }
        }
        float refused = 0f;
        foreach ((int i, float weight, _) in weights)
        {
            // The kernel is divided by its sum, so the deposit is offered in full to the ground that is there; a cell takes what
            // fits under the flood surface and the rest stays in the water. Still water is no floodplain: the share of the kernel
            // that falls on it stays in the water and goes on with it to still water's own law (the jet, P27 and P29). It is neither
            // built up to a flood surface above the sea nor pushed onto the land beside it.
            if (stillWater != null && stillWater(i))
            {
                refused += amount * weight / sum;
                continue;
            }
            refused += bed.Lay(i, amount * weight / sum, level, classGrain);
        }
        return refused;
    }

    /// <summary>
    /// The ground a <see cref="Spread"/> lays on, in the budget's units, with the room under the flood surface that lays each part
    /// (accommodation, P28): a cell takes at most RoomFloat(level, ground + what is already laid there) and refuses the rest. The
    /// room a deposit finds therefore depends on the order things are laid: per channel cell the grain classes coarsest first, and
    /// the cells highest first, so an upstream cell's floodplain kernel fills a cell before that cell's own deposit is laid.
    /// </summary>
    private sealed class SpreadBed
    {
        public float[] Raw, GrainSum, Natural;
        public float Kappa;
        public bool Room;

        /// <summary>Measurement only: cells that refused part of a deposit for want of room.</summary>
        public bool[] Refused;

        /// <summary>
        /// Measurement only (L17, owner decision 2026-12-12): each cell's channel (<see cref="RiverSystem.ChannelOf"/>), the channel of
        /// the cell whose deposit is being laid (-1: none), and the units and grain sum each cell took from deposits of its own
        /// channel. Null <see cref="ChannelOf"/>: not recorded. Nothing here changes what is laid.
        /// </summary>
        public int[] ChannelOf;
        public int SourceChannel = -1;
        public float[] OwnRaw, OwnGrainSum;

        /// <summary>Measurement only (issue 379): the books of the laying step per grain class, or null. Nothing here changes what is laid.</summary>
        public LaidBooks Books;

        /// <summary>Lays <paramref name="units"/> of grain <paramref name="index"/> on cell <paramref name="i"/> under the water surface <paramref name="level"/>; returns the units it had no room for.</summary>
        /// <summary>The units cell <paramref name="i"/> still has room for under the water surface <paramref name="level"/> (infinite without accommodation).</summary>
        public float RoomOf(int i, float level)
        {
            float room = float.PositiveInfinity;
            // Accommodation: a deposit cannot build above the water that brings it (room in metres, over kappa in units).
            if (Room)
                room = Principles.SedimentBudget.RoomFloat(level, Natural[i] + Raw[i] * Kappa, 0f, 0f) / Kappa;
            // A standing-water bed rises only through the room left under its water (Cap, metres; D5). What does not fit travels on
            // with the water that brought it, like every other deposit with no room (owner 2026-12-18: it was cut off and lost).
            if (Cap != null && !float.IsPositiveInfinity(Cap[i]))
                room = Mathf.Min(room, Cap[i] / Kappa - Raw[i]);
            // A graded bed never rises downstream (Principles.SedimentBudget.GradedRiseFloat): a channel cell takes a deposit only while its raised water
            // surface stays no higher than that of every cell whose water runs into it. What does not fit stays in the water and
            // travels on (owner decision 2026-12-17: it used to be cut off after the laying and lost). A bed under still water is no
            // part of this: its surface does not rise with it.
            if (DonorStart != null && DonorStart[i + 1] > DonorStart[i] && !(UnderWater != null && UnderWater[i]))
            {
                float top = float.PositiveInfinity;
                for (int j = DonorStart[i]; j < DonorStart[i + 1]; j++)
                {
                    int d = Donors[j];
                    top = Mathf.Min(top, UnderWater != null && UnderWater[d] ? Surface[d] : Surface[d] + Raw[d] * Kappa);
                }
                room = Mathf.Min(room, Principles.SedimentBudget.GradedRiseFloat(top, Surface[i]) / Kappa - Raw[i]);
            }
            // Guard, not a rule: a NaN room (a NaN level or ground, or kappa 0 over a room of 0) is no room, so the load travels on
            // instead of being laid with no limit. Never seen on a valid map; kappa is 15.85 m per unit by default.
            return float.IsNaN(room) ? 0f : room;
        }

        /// <summary>
        /// The graded-bed limit (null: none): the water surface (<see cref="Surface"/>), the cells whose water runs into each cell
        /// (<see cref="Donors"/> from <see cref="DonorStart"/>[i] to <see cref="DonorStart"/>[i + 1]) and the cells under still water.
        /// </summary>
        public float[] Surface;
        public int[] DonorStart, Donors;
        public bool[] UnderWater;

        /// <summary>The river's cells (with <see cref="DonorStart"/>): the only cells another cell's water runs into or out of.</summary>
        public bool[] InNetwork;

        /// <summary>The most each cell may rise in this laying, in metres (null or +infinity: no cap): the room under standing water.</summary>
        public float[] Cap;

        public float Lay(int i, float units, float level, float index)
        {
            float take = units;
            if (Room || DonorStart != null || Cap != null)
            {
                float room = RoomOf(i, level);
                if (room < take)
                {
                    take = room;
                    Refused[i] = true;
                }
            }
            if (take <= 0f)
                return units;
            Raw[i] += take;
            GrainSum[i] += take * index;
            Books?.Lay(i, take);
            if (ChannelOf != null && SourceChannel >= 0 && ChannelOf[i] == SourceChannel)
            {
                OwnRaw[i] += take;
                OwnGrainSum[i] += take * index;
            }
            return units - take;
        }

        /// <summary>
        /// Lays <paramref name="units"/> of grain <paramref name="index"/> over still water's <paramref name="region"/> up to its room
        /// under <paramref name="level"/>, the way still water fills: the load is shared evenly over the cells that still have room,
        /// and what a full cell cannot take is shared again over the others, until the load is placed or every cell is full (L14c
        /// review, #302; P28 with accommodation). Done in one pass: with the rooms sorted, the share s solves sum min(room, s) =
        /// units. Returns only what the whole region has no room for. Without accommodation every cell takes an even share.
        /// </summary>
        public float FillRegion(List<int> region, float units, float level, float index, List<(float room, int cell)> scratch)
        {
            if (units <= 0f || region.Count == 0)
                return units;
            scratch.Clear();
            foreach (int i in region)
                scratch.Add((Mathf.Max(RoomOf(i, level), 0f), i));
            scratch.Sort((a, b) => a.room.CompareTo(b.room));
            float remaining = units, share = float.PositiveInfinity;
            for (int j = 0; j < scratch.Count; j++)
            {
                float even = remaining / (scratch.Count - j);
                if (scratch[j].room >= even)
                {
                    share = even;
                    break;
                }
                remaining -= scratch[j].room;
            }
            // Every cell full: each takes its room and the rest is the overfill.
            float overfill = float.IsPositiveInfinity(share) ? remaining : 0f;
            foreach ((float room, int cell) in scratch)
            {
                if (room < share)
                    Refused[cell] = true; // full: it was offered more than its room (measurement, as in Lay)
                overfill += Lay(cell, Mathf.Min(room, share), level, index);
            }
            return overfill;
        }
    }

    /// <summary>
    /// Flood stage (metres above the channel's water) of a channel of bankfull depth <paramref name="depth"/>: the shared law with the
    /// settings' stage in bankfull depths (Rosgen's flood-prone area).
    /// </summary>
    public static float FloodStage(float depth, SedimentSettings p) => (float)Principles.SedimentTransport.FloodStage(depth, p.floodStageDepths);

    /// <summary>
    /// Spreads each channel cell's deposit over the floodplain: ground near its water, within reach, Gaussian. Each grain
    /// class is laid with its own kernel and keeps its own grain index (<paramref name="grains"/>, filled by <see cref="Deposits"/>;
    /// <paramref name="depositGrain"/> is no longer read here). Where the river meets still water (<paramref name="still"/>) its
    /// deposit spreads with its jet instead, along the flow's direction (the discharge-weighted momentum carried down the network)
    /// and widening downstream. The result is in metres at the ledger's kappa (<see cref="DepositLedger"/>); the totals say where
    /// the volume went.
    ///
    /// Bypass (P28, sediment budget conservation; L14b, #186): a cell takes at most the room under the flood surface that lays the
    /// deposit (<see cref="SedimentSettings.accommodation"/>). What finds no room, or no ground at all, stays in the water and goes
    /// on to the next cell downstream. There it is offered to the walk's capacity (the walk's own drop rule run on its load plus the
    /// carried load, <see cref="GrainLoads.DropAgain"/>): only the excess the water cannot carry settles, by the settling law (P27,
    /// 1 - exp(-dx / ell)), and the rest travels on; in still water all of it settles, by the jet. It is divided with a second way
    /// as the walk divides its own load. Still water enclosed inside the map that has no room left passes the rest on through
    /// its outlet, the cell its water leaves by (L14c, #302). It ends laid, in the sea (an open still region the jet could not
    /// fill), in a lake (only a sink: closed still water with no outlet, or the low point a channel ends in inside the map), at the
    /// map exit (a channel ending at the map's edge) or as washload, each booked in <see cref="LayTotals"/>; nothing is cut off.
    ///
    /// Seeps (P28; owner decision 2026-12-12, L16): where <paramref name="moving"/> is given, a channel cell whose water does not
    /// run (a seep: groundwater trickling out, no flowing river) lays nothing. The load its walk dropped, and any load carried
    /// to it, goes on with the seep's water down its own path (the receivers, divided with a second way as the walk divides its
    /// load) until it reaches running water, still water, the sea, a sink or the map's edge, where the laws above place it.
    /// </summary>
    public static LayTotals Spread(List<int> cells, int[] receiver, Vector2[] flow, float[] deposit, float[] depositGrain, float[] width, float[] filled, float[] natural, int sizeX, int sizeZ,
        SedimentSettings p, DepositLedger ledger, out float[] alluvium, out float[] grainSize, float[] discharge = null, bool[] still = null,
        ConfluenceZones zones = null, int[] secondary = null, float[] secondaryShare = null, GrainLoads grains = null, bool[] moving = null,
        ChannelDeposit byChannel = null, LaidBooks books = null, System.Func<int, float> overflowDepth = null,
        System.Func<int, bool> coastWater = null) =>
        Spread(cells, receiver, flow, deposit, depositGrain, width, filled, natural, sizeX, sizeZ, p, ledger, out alluvium, out grainSize, out _,
            discharge, still, zones, secondary, secondaryShare, grains, moving, byChannel, books: books, overflowDepth: overflowDepth, coastWater: coastWater);

    /// <summary>
    /// <see cref="Spread(List{int},int[],Vector2[],float[],float[],float[],float[],float[],int,int,SedimentSettings,DepositLedger,out float[],out float[],float[],bool[],ConfluenceZones,int[],float[],GrainLoads,bool[])"/>
    /// also giving <paramref name="onGround"/>: every deposit's thickness in metres, the traces thinner than <c>minThickness</c>
    /// included (L14b review). The aggradation passes raise the ground by it, so a trace is on the ground, not lost; the alluvium
    /// layer shows only what is at least <c>minThickness</c> thick.
    /// </summary>
    public static LayTotals Spread(List<int> cells, int[] receiver, Vector2[] flow, float[] deposit, float[] depositGrain, float[] width, float[] filled, float[] natural, int sizeX, int sizeZ,
        SedimentSettings p, DepositLedger ledger, out float[] alluvium, out float[] grainSize, out float[] onGround, float[] discharge = null, bool[] still = null,
        ConfluenceZones zones = null, int[] secondary = null, float[] secondaryShare = null, GrainLoads grains = null, bool[] moving = null,
        ChannelDeposit byChannel = null, bool[] gradeBedsNotUnder = null, float[] riseCap = null, LaidBooks books = null,
        System.Func<int, float> overflowDepth = null, System.Func<int, bool> coastWater = null, bool[] handOver = null)
    {
        int n = filled.Length;
        // Budget units laid on the ground; the ledger converts them to metres (one kappa for the map).
        var bed = new SpreadBed
        {
            Raw = new float[n], GrainSum = new float[n], Natural = natural, Kappa = ledger.Kappa, Room = p.accommodation, Refused = new bool[n],
        };
        bed.Cap = riseCap;
        if (byChannel?.ChannelOf != null)
        {
            bed.ChannelOf = byChannel.ChannelOf;
            bed.OwnRaw = new float[n];
            bed.OwnGrainSum = new float[n];
        }
        float offered = 0f, unplaced = 0f, washload = 0f, sea = 0f, exit = 0f;
        // Lake (L14c, #302): only a closed basin with no outlet (a sink) keeps load it has no room for. By the way it got there: the
        // jet's overfill of a sink's water, a channel ending in a sink's water, a channel ending at a dry low point inside the map.
        float lakeByJet = 0f, lakeAtChannelEnd = 0f, lakeAtLowPoint = 0f;
        // Measurement: what still water with an outlet had no room for and sent on through it, and the regions involved.
        float throughOutlets = 0f;
        // Measurement (L16): the load seeps dropped, and where it first left the seep water: into running water, into still water,
        // or at the end of the network (a dry low point inside the map, the map exit, unplaced). A seep's water that reaches the sea
        // or a lake reaches still water first. Indices of seepEnds: see SeepEnd* below.
        float seepOffered = 0f;
        var seepEnds = new float[5];
        const int SeepEndChannel = 0, SeepEndStill = 1, SeepEndLowPoint = 2, SeepEndExit = 3, SeepEndUnplaced = 4;
        var outletRegions = new HashSet<int>();
        var sinkRegions = new HashSet<int>();
        var lowPointSinks = new HashSet<int>();
        var weights = new List<(int cell, float weight, float d)>();
        var jetShape = new List<(int cell, int bin, float gauss)>();
        var fillScratch = new List<(float room, int cell)>();
        if (grains == null || grains.Deposit == null)
            throw new System.ArgumentException("the spread lays each grain class: pass the loads Sediment.Deposits filled", nameof(grains));
        // The momentum each cell's water carries (cells are ordered highest first, so donors come before receivers).
        Vector2[] momentum = discharge != null && still != null ? Hydraulics.Momentum(cells, receiver, discharge, sizeX, secondary, secondaryShare, handOver) : null;
        int classes = grains.Count;
        // Measurement only (issue 379): what each source cell was offered, laid and sent on, per grain class.
        books?.Start(classes, n);
        bed.Books = books;
        System.Array.Clear(grains.WashloadByClass, 0, grains.WashloadByClass.Length); // a total of this spread, like Washload
        // Bypass: per class, the load that found no room upstream and arrives at each cell with the water.
        var carry = new float[classes][];
        for (int k = 0; k < classes; k++)
            carry[k] = new float[n];
        var inNetwork = new bool[n];
        foreach (int c in cells)
            inNetwork[c] = true;
        // gradeBedsNotUnder: the graded-bed limit is on, for every channel cell but those under standing water (true there).
        if (gradeBedsNotUnder != null)
        {
            // Who runs into whom, along both ways the walk divides its load by.
            int[] second = grains.WalkSecondary ?? secondary;
            var start = new int[n + 1];
            // A cell handed over to the river it lies in (RiverBodies, issue #403) has the river's own surface and limits nothing: the
            // reach above the bank limits it and the river it hands to (as Hydraulics.GradeRises does).
            bool Over(int c) => handOver != null && handOver[c];
            foreach (int c in cells)
            {
                for (int d = c; !Over(c) && receiver[d] >= 0 && inNetwork[receiver[d]] && (d == c || Over(d)); d = receiver[d])
                    start[receiver[d] + 1]++;
                if (second != null && second[c] >= 0 && inNetwork[second[c]])
                    start[second[c] + 1]++;
            }
            for (int i = 0; i < n; i++)
                start[i + 1] += start[i];
            var donors = new int[start[n]];
            var at = (int[])start.Clone();
            foreach (int c in cells)
            {
                for (int d = c; !Over(c) && receiver[d] >= 0 && inNetwork[receiver[d]] && (d == c || Over(d)); d = receiver[d])
                    donors[at[receiver[d]]++] = c;
                if (second != null && second[c] >= 0 && inNetwork[second[c]])
                    donors[at[second[c]]++] = c;
            }
            bed.Surface = filled;
            bed.DonorStart = start;
            bed.InNetwork = inNetwork;
            bed.Donors = donors;
            bed.UnderWater = gradeBedsNotUnder;
        }
        var walked = new bool[n];
        // Still-water regions, cached per region so each is found once (the jet's leftover spreads over its own region).
        int[] regionLabel = new int[n];
        System.Array.Fill(regionLabel, -1);
        var regionCells = new List<List<int>>();
        var regionEdge = new List<bool>();
        bool StillWater(int i) => still != null && still[i];
        bool OnMapEdge(int i) => i % sizeX == 0 || i / sizeX == 0 || i % sizeX == sizeX - 1 || i / sizeX == sizeZ - 1;
        List<int> RegionOf(int c)
        {
            if (regionLabel[c] >= 0)
                return regionCells[regionLabel[c]];
            int id = regionCells.Count;
            var found = new List<int>();
            var stack = new System.Collections.Generic.Stack<int>();
            stack.Push(c);
            regionLabel[c] = id;
            bool edge = false;
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                found.Add(i);
                int x = i % sizeX, z = i / sizeX;
                // Open water: still water the world's coast makes (the sea, or a large lake on a lakeshore tile; owner
                // 2026-12-22), which goes on beyond the map and takes what the map's part of it has no room for. Any other
                // still water is enclosed, also where it touches the map's edge: it fills, and its excess leaves by its outlet.
                // Without the coast's water (coastWater null: game-free callers) the map's edge decides, as before.
                if (coastWater != null ? coastWater(i) : x == 0 || z == 0 || x == sizeX - 1 || z == sizeZ - 1)
                    edge = true;
                if (x > 0 && still[i - 1] && regionLabel[i - 1] < 0) { regionLabel[i - 1] = id; stack.Push(i - 1); }
                if (x < sizeX - 1 && still[i + 1] && regionLabel[i + 1] < 0) { regionLabel[i + 1] = id; stack.Push(i + 1); }
                if (z > 0 && still[i - sizeX] && regionLabel[i - sizeX] < 0) { regionLabel[i - sizeX] = id; stack.Push(i - sizeX); }
                if (z < sizeZ - 1 && still[i + sizeX] && regionLabel[i + sizeX] < 0) { regionLabel[i + sizeX] = id; stack.Push(i + sizeX); }
            }
            regionCells.Add(found);
            regionEdge.Add(edge);
            return found;
        }
        int RegionLabelOf(int c)
        {
            RegionOf(c);
            return regionLabel[c];
        }
        // The cell still water's water leaves it by (L14c, #302): follow the water's own way (the receivers) from c until it reaches
        // a cell that is not still water. That is the spill the lake model fills a hollow to, the same outlet Drainage gives a hollow
        // (the cell its water leaves by); no search, the water's path. -1 where the water ends in still water (a receiver of -1 on
        // a still cell: the sea, or a closed basin's sink); end is that last cell. Receivers fall on the filled surface, so the path
        // visits a cell at most once; the step count is only a guard against a broken network (never seen on a valid map), and a
        // walk that runs out of it returns -2 (booked as unplaced, the term for a broken network, as PassOn does).
        // Receivers may step diagonally while still regions join side by side only, so the path can cross a corner into another
        // still region before reaching dry ground. For the sea and sink cases that region is RegionOf(end); in the outlet case the
        // region counted in OutletRegions is the jet's own (measurement only).
        int OutletOf(int c, out int end)
        {
            int o = c;
            for (int steps = 0; steps < n; steps++)
            {
                int r = receiver[o];
                if (r < 0)
                {
                    end = o;
                    return -1;
                }
                if (!still[r])
                {
                    end = r;
                    return r;
                }
                o = r;
            }
            end = o;
            return -2;
        }
        // The jet of the mouth being laid: marched once per mouth (PrepareJet), then each class is laid by it (LayJet).
        float[] jetSpeed = null, jetHalfWidth = null, jetLaid = null, jetBinSum = null;
        bool[] jetBlocked = null; // per section of the jet: ground of the map lies there, above the level the jet fills to
        int jetSteps = 0;
        float jetDepth = 0f, jetLevel = 0f;
        // Load of class k that still water at c has no room for (L14c, #302; P28 with accommodation): it leaves with the water by
        // the water body's outlet and travels on from there under the bypass and settling laws. Only where the water ends in still
        // water does it stay: carried into the sea where that water is open to the map's edge, or held by a sink (booked as lake).
        void LeaveStillWater(int c, int k, float units)
        {
            if (units <= 0f)
                return;
            int o = OutletOf(c, out int end);
            if (o == -2)
            {
                books?.Leaves(k, units);
                unplaced += units; // the walk ran out of steps: a broken network, booked, not lost
                books?.Ends(books.Unplaced, k, units);
                return;
            }
            // An outlet the network does not trace (the lake spills over ground with no channel on it): the load goes on with the
            // water, down its own way, to the first channel cell, the map's edge or the low point it ends in, and settles along
            // the way by the settling law (owner 2026-12-18, "Settle along the way"): on each cell the share 1 - exp(-dx / ell)
            // of it drops, up to the room under its flood surface. The water there has no channel shaped for it, so its depth is
            // the depth its own discharge makes by the hydraulic-geometry law (overflowDepth; owner 2026-12-22, "Depth from its
            // discharge"), and its speed the uniform speed of that depth on the ground's slope, as the river walk reads a cell
            // no water arrives at with a known speed. Without that depth nothing is known of the water and nothing settles (the
            // load travels on as before). Still water on the way is still water like any other: the spill enters it as a jet
            // with the speed, depth and direction it arrives with (PrepareJet, LayJet), and what that water has no room for
            // leaves by its own outlet. What is laid is laid by the lake's cell (measurement: the books' source); only the
            // rest leaves it.
            int from = -1;
            float arriveSpeed = 0f, arriveDepth = 0f;
            for (int steps = 0; o >= 0 && !inNetwork[o] && steps < n; steps++)
            {
                int next = receiver[o];
                if (still != null && still[o] && from >= 0 && arriveDepth > 0f)
                {
                    // The jet of the mouth being laid belongs to the caller: keep it, lay this one, and give it back.
                    var keep = (jetSpeed, jetHalfWidth, jetLaid, jetBinSum, jetSteps, jetDepth, jetLevel, jetShape, jetBlocked);
                    jetShape = new List<(int cell, int bin, float gauss)>();
                    PrepareJet(o, new Vector2(o % sizeX - from % sizeX, o / sizeX - from / sizeX).normalized, arriveSpeed, arriveDepth, Mathf.Max(width[from], 1f));
                    LayJet(o, k, units);
                    (jetSpeed, jetHalfWidth, jetLaid, jetBinSum, jetSteps, jetDepth, jetLevel, jetShape, jetBlocked) = keep;
                    return;
                }
                float d = overflowDepth != null ? overflowDepth(o) : 0f;
                if (d > 0f && !(still != null && still[o]))
                {
                    float dx = next >= 0 ? Hydraulics.StepLength(o, next, sizeX) : 1f;
                    float u = Hydraulics.Speed(d, Hydraulics.ReachSlope(o, receiver, filled, sizeX), grains.ManningN);
                    float settles = units * grains.Settled(k, u, d, dx);
                    float back = bed.Lay(o, settles, filled[o] + FloodStage(d, p), p.grains[k].index);
                    units -= settles - back;
                    from = o;
                    arriveSpeed = u;
                    arriveDepth = d;
                }
                if (units <= 0f)
                    return;
                if (next < 0)
                {
                    books?.Leaves(k, units);
                    if (o % sizeX == 0 || o / sizeX == 0 || o % sizeX == sizeX - 1 || o / sizeX == sizeZ - 1)
                    {
                        exit += units;
                        books?.Ends(books.Exit, k, units);
                    }
                    else
                    {
                        lowPointSinks.Add(o);
                        lakeAtLowPoint += units;
                        books?.Ends(books.Lake, k, units);
                    }
                    return;
                }
                o = next;
            }
            books?.Leaves(k, units);
            if (o >= 0)
            {
                if (inNetwork[o] && !walked[o])
                {
                    carry[k][o] += units;
                    throughOutlets += units;
                    outletRegions.Add(regionLabel[c]);
                }
                else
                {
                    unplaced += units; // as PassOn: an outlet outside the network or already walked is booked, not lost
                    books?.Ends(books.Unplaced, k, units);
                }
                return;
            }
            RegionOf(end);
            if (regionEdge[regionLabel[end]])
            {
                sea += units;
                books?.Ends(books.Sea, k, units);
            }
            else if (OnMapEdge(end))
            {
                exit += units; // enclosed water whose own water leaves the map there: its excess leaves with it
                books?.Ends(books.Exit, k, units);
            }
            else
            {
                sinkRegions.Add(regionLabel[end]);
                lakeByJet += units;
                books?.Ends(books.Lake, k, units);
            }
        }
        // Load of class k that leaves cell c with its water: to the receiver's carry (divided with the second way by the walk's
        // share, as the walk divides its own load), or, at the end of the network, into the sea or a sink's water (still water),
        // off the map (a channel ending at the map's edge) or into the closed low point a channel ends in inside the map (a sink:
        // a receiver of -1 inside the map is a closed basin's outlet; booked as lake).
        int[] walkSecond = grains.WalkSecondary;
        float[] walkSecondShare = grains.WalkSecondaryShare;
        // fromSeep (measurement only, L16): the load leaves a seep's water; book where it first goes (seepEnds).
        void SeepArrives(int target, float units)
        {
            if (still != null && still[target])
                seepEnds[SeepEndStill] += units; // still water first, as the walk below decides
            else if (moving[target])
                seepEnds[SeepEndChannel] += units;
            // else another seep cell: the load is still in the seep's water and is booked where it leaves it.
        }
        // Running water of speed u0, depth and width w enters still water at the cell mouth along axis: its speed decays as the
        // jet spreads (JetProfile.March), which sets how far each grain class travels while it sinks.
        void PrepareJet(int mouth, Vector2 axis, float u0, float depth, float w)
        {
            jetSteps = Mathf.Max((int)p.jetMaxReach, 1);
            u0 = Mathf.Max(u0, p.uMin);
            jetDepth = Mathf.Max(depth, p.dMin);
            jetSpeed = new float[jetSteps];
            jetHalfWidth = new float[jetSteps];
            jetLaid = new float[jetSteps];
            JetProfile.March(u0, jetDepth, w, p.jetSpreadRate, grains.ManningN, jetSteps, jetSpeed, jetHalfWidth);
            // Where the jet can lay depends on the mouth, not the class: find the cells and their Gaussians once.
            jetBinSum = new float[jetSteps];
            // Under still water the jet builds the floor up only until the water over it is 0.4 of the mouth's depth: there a mouth
            // bar stalls and the flow goes round it (Principles.MouthAndShore.BarStagnationDepth, Edmonds and Slingerland 2007,
            // P29). filled is the still water's surface. It used to be one flood depth ABOVE the water, which built a sand flat
            // across the river's mouth. The same in the sea and in a lake (owner 2026-12-17: the law holds wherever a river meets
            // still water).
            jetLevel = filled[mouth] - Principles.MouthAndShore.BarStagnationDepthFloat(jetDepth);
            jetBlocked = new bool[jetSteps];
            JetKernel.ProfileShape(mouth, axis.x, axis.y, jetLevel, natural, sizeX, sizeZ, jetHalfWidth, jetSteps, jetShape, jetBinSum, jetBlocked, StillWater);
        }
        // Lays amount of class k by the prepared jet. What is left suspended or unlaid spreads over the still region.
        // Coarse first (owner 2026-12-22), in still water as beside running water: the class is laid at no larger share of its
        // amount than the coarser classes before it got (share); the part held back goes where the load with no room goes.
        // Returns the share the next finer class may be laid at (Principles.SedimentTransport.CoarseFirstShareFloat). Only a bed
        // with no room lowers it: in open water the part that stays in suspension past the jet's reach is the settling law's,
        // not a refusal, so the share is what the bed took of what settles within the jet's reach. Load that settles where
        // the jet finds no floor below the bar's level to lay it on (a mouth bar already built up; owner 2026-12-22, "Yes, it
        // is no room") counts as refused: a floor of the still water itself that already stands above the bar's level. Load
        // that settles in a section of the jet off the map, or on ground that is not still water (land: the jet does not
        // reach it at all; this session's reading of the owner's answer, which was about a built-up sea floor), does not: no
        // floor refused it.
        float LayJet(int mouth, int k, float amount, float share = 1f)
        {
            GrainClass g = p.grains[k];
            float offer = amount * share, held = amount - offer;
            float remaining = JetProfile.Settle(jetSpeed, jetSteps, u => grains.Length(k, u, jetDepth), jetLaid);
            float unlaid;
            JetKernel.ProfileWeights(jetShape, jetBinSum, jetLaid, jetSteps, weights, out unlaid);
            float refused = 0f, taken = 0f;
            foreach ((int i, float weight, float d) in weights)
            {
                float back = bed.Lay(i, offer * weight, jetLevel, g.index);
                refused += back;
                taken += offer * weight - back;
            }
            float left = offer * (remaining + unlaid);
            if (left <= 0f && refused <= 0f && held <= 0f)
                return Principles.SedimentTransport.CoarseFirstShareFloat(share, taken, amount);
            List<int> region = RegionOf(mouth);
            if (regionEdge[regionLabel[mouth]])
            {
                // Open water: the fines past the jet's reach leave as washload; what the jet's reach had no room for
                // goes on into the sea. Both leave the map: they are booked (Sea, Washload) but laid nowhere, and
                // no height changes for them.
                washload += left;
                grains.WashloadByClass[k] += left;
                sea += refused + held;
                if (books != null)
                {
                    books.Leaves(k, left + refused + held);
                    books.Ends(books.Washload, k, left);
                    books.Ends(books.Sea, k, refused + held);
                }
                // Of the load in sections with no cell (unlaid), the part in sections where the map's floor stands too high.
                float onFullFloor = 0f;
                for (int bin = 0; bin < jetSteps; bin++)
                    if (jetBinSum[bin] == 0f && jetBlocked[bin])
                        onFullFloor += jetLaid[bin];
                return Principles.SedimentTransport.CoarseFirstShareFloat(share, taken, amount * (1f - remaining - (unlaid - onFullFloor)));
            }
            else
            {
                // Water enclosed inside the map (a lake, or a still reach of a river) lays the load over its region up to
                // the room under the mouth's flood surface (P28 with accommodation). What the whole region has no
                // room for is not kept: it leaves with the water by the outlet (L14c, #302). Only a sink keeps it (lake).
                // The region fills by room (FillRegion): shallow cells that are full do not send load on while deep
                // cells still have room.
                float overfill = bed.FillRegion(region, left + refused, jetLevel, g.index, fillScratch);
                taken += left + refused - overfill;
                LeaveStillWater(mouth, k, overfill + held);
            }
            return Principles.SedimentTransport.CoarseFirstShareFloat(share, taken, amount);
        }
        // The coarse-first share of the load one cell's water carries on into still water beside the channel (reset per cell).
        float sideShare = 1f;
        void PassOn(int c, int k, float units, bool fromSeep = false)
        {
            if (units <= 0f)
                return;
            books?.Leaves(k, units);
            int r = receiver[c];
            int second = walkSecond != null && walkSecondShare != null ? walkSecond[c] : -1;
            if (second >= 0 && inNetwork[second] && !walked[second])
            {
                float split = units * walkSecondShare[c];
                carry[k][second] += split;
                units -= split;
                if (fromSeep)
                    SeepArrives(second, split);
            }
            if (r >= 0 && inNetwork[r] && !walked[r])
            {
                carry[k][r] += units;
                if (fromSeep)
                    SeepArrives(r, units);
            }
            else if (r >= 0)
            {
                // A receiver outside the network or already walked (cells are sorted by filled height only, so on a flat filled
                // surface a receiver can come before its donor): booked, not lost, and reported per map in the log line.
                if (still != null && still[r] && !inNetwork[r])
                {
                    // The water runs on into still water the network does not trace (a lake or the sea beside the channel). It
                    // loses its momentum there like any river entering still water (owner 2026-12-18): the jet is marched from
                    // this cell's own speed, depth and width, along the way its water runs, and each class settles over its own
                    // length; the rest follows the still-water laws (LayJet).
                    Vector2 axis = momentum != null && momentum[c] != Vector2.zero ? momentum[c].normalized
                        : new Vector2(r % sizeX - c % sizeX, r / sizeX - c / sizeX).normalized;
                    PrepareJet(r, axis, grains.Speed[c], grains.Depth[c], Mathf.Max(width[c], 1f));
                    // Measurement only (issue 379): the load has left cell c (booked above); the still-water cell it enters keeps
                    // its own books for what the jet lays there and what goes on, like a still cell of the network.
                    LaidBooks.Source from = books != null ? books.EntersStill(r, k, units) : default;
                    sideShare = LayJet(r, k, units, sideShare);
                    books?.Back(from);
                    return;
                }
                unplaced += units;
                books?.Ends(books.Unplaced, k, units);
                if (fromSeep)
                    seepEnds[SeepEndUnplaced] += units;
            }
            else if (still != null && still[c])
            {
                RegionOf(c);
                if (regionEdge[regionLabel[c]])
                {
                    sea += units;
                    books?.Ends(books.Sea, k, units);
                }
                else if (OnMapEdge(c))
                {
                    exit += units; // enclosed water whose own water leaves the map here: the load leaves with it
                    books?.Ends(books.Exit, k, units);
                }
                else
                {
                    sinkRegions.Add(regionLabel[c]);
                    lakeAtChannelEnd += units;
                    books?.Ends(books.Lake, k, units);
                }
            }
            else if (c % sizeX == 0 || c / sizeX == 0 || c % sizeX == sizeX - 1 || c / sizeX == sizeZ - 1)
            {
                exit += units; // on the map's edge (Outlets.IsEdge; written out here, the sediment code is game-free)
                books?.Ends(books.Exit, k, units);
                if (fromSeep)
                    seepEnds[SeepEndExit] += units;
            }
            else
            {
                lowPointSinks.Add(c);
                lakeAtLowPoint += units;
                books?.Ends(books.Lake, k, units);
                if (fromSeep)
                    seepEnds[SeepEndLowPoint] += units;
            }
        }
        // Issue 381: the load still in the walk's water where it runs out of the network into still water the walk never visits (a
        // pond or the sea beside the channel). The walk handed it to that cell and kept no further record, so it was laid nowhere.
        // It is running water entering still water like any other (owner 2026-12-18): the jet lays it there, from the speed, depth
        // and width it leaves with, and the rest follows the still-water laws (LayJet). Booked as offered, so the ledger closes.
        void WalkLoadEntersStill(int c, int target, float[][] handed)
        {
            if (handed == null || target < 0 || inNetwork[target] || still == null || !still[target])
                return;
            bool prepared = false;
            float share = 1f;
            for (int k = 0; k < classes; k++)
            {
                float units = handed[k][c];
                if (units <= 0f)
                    continue;
                if (!prepared)
                {
                    Vector2 axis = momentum != null && momentum[c] != Vector2.zero ? momentum[c].normalized
                        : new Vector2(target % sizeX - c % sizeX, target / sizeX - c / sizeX).normalized;
                    PrepareJet(target, axis, grains.Speed[c], grains.Depth[c], Mathf.Max(width[c], 1f));
                    prepared = true;
                }
                offered += units;
                LaidBooks.Source from = books != null ? books.TakesFromWalk(target, k, units) : default;
                share = LayJet(target, k, units, share);
                books?.Back(from);
            }
        }
        var own = new float[classes];
        var carriedHere = new float[classes];
        var settlesHere = new float[classes];
        foreach (int c in cells)
        {
            walked[c] = true;
            sideShare = 1f;
            int r = receiver[c];
            if (bed.ChannelOf != null)
                bed.SourceChannel = bed.ChannelOf[c]; // measurement only: everything laid in this iteration comes from cell c
            books?.From(c, classes - 1);
            if (grains.Walked != null && grains.Walked[c])
            {
                WalkLoadEntersStill(c, grains.WalkReceiver != null ? grains.WalkReceiver[c] : r, grains.Onward);
                if (grains.WalkSecondary != null)
                    WalkLoadEntersStill(c, grains.WalkSecondary[c], grains.OnwardSecond);
            }
            // Overbank floods (we-8): the mud a flood left beside this cell is laid by the floodplain spread as fines, whether or
            // not the channel itself dropped anything here; what finds no room travels on with the channel's water.
            if (grains.Overbank != null && grains.Overbank[c] > 0f)
            {
                int fines = grains.Count - 1;
                float mud = grains.Overbank[c];
                offered += mud;
                books?.Offer(fines, mud, due: true);
                float lateral = (float)Principles.SedimentTransport.LateralLengthRatio(grains.ReferenceFall, p.grains[fines].FallSpeed);
                PassOn(c, fines, Floodplain(c, mud, width[c], flow, receiver, zones, filled, natural, sizeX, sizeZ, p, bed, weights,
                    p.grains[fines].index, lateral, FloodStage(grains.Depth[c], p), StillWater));
                sideShare = 1f; // the flood's mud is the finest size and is laid by its own law: it sets no limit for the coarser sizes
            }
            // The cell's own deposit, by class: divided as the classes dropped it.
            System.Array.Clear(own, 0, classes);
            bool anyCarry = false;
            for (int k = 0; k < classes; k++)
                anyCarry |= carry[k][c] > 0f;
            if (deposit[c] > 0f)
            {
                offered += deposit[c];
                float classTotal = 0f;
                for (int k = 0; k < classes; k++)
                    classTotal += grains.Deposit[k][c];
                if (classTotal <= 0f)
                {
                    unplaced += deposit[c];
                    if (books != null)
                        books.UnplacedNoClass += deposit[c];
                }
                else
                {
                    for (int k = 0; k < classes; k++)
                    {
                        own[k] = deposit[c] * grains.Deposit[k][c] / classTotal;
                        books?.Offer(k, own[k], due: false);
                    }
                }
            }
            else if (!anyCarry)
                continue;
            bool stillHere = still != null && still[c];
            if (moving != null && !moving[c] && !stillHere)
            {
                // A seep (L16, owner 2026-12-12): its water does not run, so it lays nothing here. What its walk dropped, and what
                // was carried to it, travels on with its water down its own path to the first cell the laws above place it on.
                for (int k = 0; k < classes; k++)
                {
                    seepOffered += own[k];
                    books?.Arrives(k, carry[k][c], 0f, LaidBooks.Seep);
                    PassOn(c, k, own[k] + carry[k][c], fromSeep: true);
                    carry[k][c] = 0f;
                }
                continue;
            }
            bool jet = momentum != null && stillHere && momentum[c] != Vector2.zero;
            float w = Mathf.Max(width[c], 1f);
            // The jet marches once per mouth cell, not once per class: the speed and half-width profile are shared.
            if (jet)
                PrepareJet(c, momentum[c].normalized, grains.MouthSpeed != null && grains.MouthSpeed[c] > 0f ? grains.MouthSpeed[c] : grains.Speed[c],
                    grains.MouthDepth != null && grains.MouthDepth[c] > 0f ? grains.MouthDepth[c] : grains.Depth[c], w);
            float dx = r >= 0 ? Hydraulics.StepLength(c, r, sizeX) : 1f;
            // The load carried in is offered to the walk's capacity here (GrainLoads.DropAgain, the walk's own drop rule on its load
            // plus the carried one): only the excess the water cannot carry settles, by 1 - exp(-dx / ell); a competent reach carries
            // it on. In still water all of it settles, by the jet.
            bool byCapacity = false;
            if (anyCarry && !stillHere)
            {
                for (int k = 0; k < classes; k++)
                    carriedHere[k] = carry[k][c];
                byCapacity = grains.DropAgain(c, carriedHere, settlesHere);
            }
            // Coarse first (owner 2026-12-22): where the ground has not room for all that is due, beside running water and in
            // still water alike, a finer size is laid at no larger share of its due than the coarser sizes got (Principles.SedimentTransport.
            // CoarseFirstShareFloat). The classes run coarsest first; the share starts at all of it.
            float coarserShare = 1f;
            for (int k = 0; k < classes; k++)
            {
                float carried = carry[k][c];
                float settles = carried <= 0f || stillHere ? carried
                    : byCapacity ? settlesHere[k]
                    : carried * grains.Settled(k, grains.Speed[c], grains.Depth[c], dx); // a cell the walk never visited: no capacity known
                float amount = own[k] + settles;
                float onward = carried - settles;
                GrainClass g = p.grains[k];
                books?.Arrives(k, carried, amount, stillHere ? LaidBooks.StillWater : LaidBooks.Running);
                if (amount > 0f && jet)
                    coarserShare = LayJet(c, k, amount, coarserShare); // the jet settles each class over its own length
                else if (amount > 0f)
                {
                    float lateral = (float)Principles.SedimentTransport.LateralLengthRatio(grains.ReferenceFall, g.FallSpeed);
                    float offer = amount * coarserShare;
                    float refused = offer > 0f ? Floodplain(c, offer, width[c], flow, receiver, zones, filled, natural, sizeX, sizeZ, p, bed, weights, g.index,
                        lateral, FloodStage(grains.Depth[c], p), StillWater) : 0f;
                    onward += refused + (amount - offer);
                    coarserShare = Principles.SedimentTransport.CoarseFirstShareFloat(coarserShare, offer - refused, amount);
                }
                PassOn(c, k, onward);
                carry[k][c] = 0f;
            }
        }
        // Load still carried to a cell that was never walked (none on a valid network): booked, not lost.
        for (int k = 0; k < classes; k++)
        {
            for (int i = 0; i < n; i++)
            {
                unplaced += carry[k][i];
                books?.Ends(books.Unplaced, k, carry[k][i]);
            }
        }
        ledger.Lay(bed.Raw, bed.GrainSum, p, offered, out alluvium, out grainSize, out onGround, out LayTotals totals);
        if (bed.ChannelOf != null)
        {
            // Measurement only (L17): the same conversion and the same thinnest-layer rule as the alluvium layer, on the own part.
            ledger.Lay(bed.OwnRaw, bed.OwnGrainSum, p, 0f, out float[] ownAlluvium, out float[] ownGrain, out _, out _);
            byChannel.Alluvium = ownAlluvium;
            byChannel.GrainSize = ownGrain;
            byChannel.OwnRaw = bed.OwnRaw;
            byChannel.OwnGrainSum = bed.OwnGrainSum;
        }
        if (byChannel != null)
        {
            byChannel.Raw = bed.Raw;
            byChannel.GrainSum = bed.GrainSum;
        }
        float kappa = ledger.Kappa;
        totals.Washload = washload * kappa;
        totals.Sea = sea * kappa;
        totals.Lake = (lakeByJet + lakeAtChannelEnd + lakeAtLowPoint) * kappa;
        totals.LakeByJet = lakeByJet * kappa;
        totals.LakeAtChannelEnd = lakeAtChannelEnd * kappa;
        totals.LakeAtLowPoint = lakeAtLowPoint * kappa;
        totals.ThroughOutlets = throughOutlets * kappa;
        totals.OutletRegions = outletRegions.Count;
        totals.SinkRegions = sinkRegions.Count;
        totals.LowPointSinks = lowPointSinks.Count;
        totals.Exit = exit * kappa;
        totals.Unplaced = unplaced * kappa;
        totals.SeepOffered = seepOffered * kappa;
        totals.SeepToChannel = seepEnds[SeepEndChannel] * kappa;
        totals.SeepToStill = seepEnds[SeepEndStill] * kappa;
        totals.SeepToLowPoint = seepEnds[SeepEndLowPoint] * kappa;
        totals.SeepToExit = seepEnds[SeepEndExit] * kappa;
        totals.SeepUnplaced = seepEnds[SeepEndUnplaced] * kappa;
        for (int i = 0; i < n; i++)
        {
            if (bed.Refused[i])
                totals.RoomCells++;
            if (still != null && still[i] && alluvium[i] > 0f)
                totals.LaidInStillWater += alluvium[i];
        }
        grains.Washload = washload;
        return totals;
    }
}

/// <summary>
/// Measurement only (L17, owner decision 2026-12-12): what each channel itself laid on its own cells, before the deposits of other
/// channels mix in. <see cref="Sediment.Spread(List{int},int[],Vector2[],float[],float[],float[],float[],float[],int,int,SedimentSettings,DepositLedger,out float[],out float[],float[],bool[],ConfluenceZones,int[],float[],GrainLoads,bool[],ChannelDeposit)"/>
/// books every unit a cell takes from the deposit of a cell of the same channel (its floodplain spread, its jet, its still-water
/// fill, the load that settles there out of its water) and nothing else. Invariant 9 (grain does not coarsen downstream) walks
/// this, so a neighbouring channel's spread deposit is no longer blamed on the river it lies on. Reading it changes nothing laid.
/// </summary>
public sealed class ChannelDeposit
{
    /// <summary>Input: each cell's channel (-1: none), as <see cref="RiverSystem.ChannelOf"/> stands when the deposits are laid.</summary>
    public int[] ChannelOf;

    /// <summary>Output: metres of a cell's own channel's deposit, by the alluvium layer's rule (thinner than its thinnest layer: 0).</summary>
    public float[] Alluvium;

    /// <summary>Output: the mean grain index of that deposit (0 fines to 1 gravel; 0 where there is none).</summary>
    public float[] GrainSize;

    /// <summary>
    /// Output: everything the spread laid on each cell, in budget units, and the sum of units x grain index (no thinnest-layer rule): the
    /// record the deposit ledger keeps of a pass (<see cref="DepositLedger.Keep"/>). Filled with or without <see cref="ChannelOf"/>.
    /// </summary>
    public float[] Raw, GrainSum;

    /// <summary>Output: the part of <see cref="Raw"/> and <see cref="GrainSum"/> each cell took from its own channel; null without <see cref="ChannelOf"/>.</summary>
    public float[] OwnRaw, OwnGrainSum;
}
