using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>Tuning of <see cref="Sediment"/>, set with the channel settings in XML. Units are relative; thickness comes out in metres.</summary>
public class SedimentSettings
{
    /// <summary>A channel can carry this much sediment per unit of stream power (discharge times slope).</summary>
    public float capacityPerPower = 1f;

    /// <summary>Sediment a channel cell erodes from its bed and banks per unit of stream power, on the weakest rock (none on the strongest).</summary>
    public float erosionPerPower = 0.08f;

    /// <summary>
    /// Water entering the map arrives loaded from the land upstream (P7, a graded river): a river from far away neither builds
    /// nor cuts its bed on average, so it carries its capacity on the reach it runs down, capacityPerPower x q x S, with S its
    /// mean slope from the entry to base level or the map's edge. This multiplies that load: above 1 the river arrives
    /// overloaded (it aggrades), below 1 hungry.
    /// </summary>
    public float entryGrade = 1f;

    /// <summary>Share of the excess load (load over capacity) that settles in one cell; the rest goes on.</summary>
    public float settleShare = 0.04f;

    /// <summary>Slope (metres per cell) at which eroded sediment is coarsest; gentler ground supplies finer.</summary>
    public float coarseSlope = 0.15f;

    /// <summary>
    /// Floodplain: a channel cell's deposit spreads over ground no higher than this (metres) above its water, out to
    /// <see cref="floodplainWidths"/> channel widths (Gaussian, most near the channel), at most <see cref="maxReach"/> cells.
    /// </summary>
    public float floodHeight = 1.5f;
    public float floodplainWidths = 4f;
    public float maxReach = 30f;

    /// <summary>
    /// Point bars: in a bend the flow spirals and sweeps sediment to the inner bank. A deposit's spread leans toward the inside of
    /// the bend by this much at full curvature, and stays coarse there, while the outer (cut) bank gets little and fine.
    /// </summary>
    public float bendBias = 2.5f;

    /// <summary>
    /// Where a river meets still water (base level) its load leaves the mouth as a plane turbulent jet: the jet's half-width
    /// grows as b(x) = w / 2 + jetSpreadRate x along its axis, and the load settles over jetSettleWidths channel widths, so the
    /// deposit falls as exp(-x / L) along the axis and as a Gaussian of half-width b across it (a mouth bar and the lobe beyond),
    /// out to jetReachLengths settling lengths.
    /// </summary>
    public float jetSpreadRate = 0.12f;
    public float jetSettleWidths = 5f;
    public float jetReachLengths = 3f;

    /// <summary>Grain size falls off with distance from the channel over this many channel widths (levees and bars coarse, back swamps fine).</summary>
    public float finingWidths = 1.5f;

    /// <summary>
    /// Map scale over physics (owner, 2026-10-20): deposits are scaled so the alluvium of the 90th percentile of covered ground is
    /// this many metres, so every map that has deposition shows it; the pattern within the map stays the budget's.
    /// </summary>
    public float typicalThickness = 1f;
    public float maxThickness = 3f;

    /// <summary>
    /// The ledger's kappa (metres per unit of the budget, see <see cref="DepositLedger"/>) is clamped to this range, so a map with
    /// almost no deposit does not blow a trace up to <see cref="typicalThickness"/>.
    /// </summary>
    public float kappaMin = 1e-3f;
    public float kappaMax = 1e3f;

    /// <summary>Thinner than this (metres, after scaling) counts as no alluvium.</summary>
    public float minThickness = 0.05f;

    /// <summary>Main river network for the log's branch count: channels carrying at least this share of the world river's water.</summary>
    public float mainRiverShare = 0.12f;

    /// <summary>
    /// Grain loads (HYDRO-UNIFICATION S3a, #186): the load is carried as one number per grain class (<see cref="grains"/>) instead of
    /// one lumped load with a mean grain. Capacity is shared among the classes the water is fast enough to carry. Default on (grain-5, #186). Off
    /// (-ll-grains=none): the old scalar load.
    /// </summary>
    public bool grainClasses = true;

    /// <summary>
    /// The settling-length law (S3b, P27): each class relaxes toward its capacity over its own settling length
    /// ell = <see cref="settlingCompression"/> x u d / w_s (the distance the water travels while the grain falls the depth), instead of
    /// the common <see cref="settleShare"/>. Gravel drops in a short length, sand in a middle one, fines far downstream and far from
    /// the channel. Needs <see cref="grainClasses"/>.
    /// </summary>
    public bool settlingLength = true;

    /// <summary>
    /// Jet, entry and washload (S3c): in still water the jet marches (speed relaxing, half-width growing) and each class settles
    /// over its own length along the march; what is left suspended or unlaid spreads over the still-water region (washload when
    /// the region touches the map edge), and a river entering the map arrives with the mix of classes it is fast enough to carry.
    /// Needs <see cref="grainClasses"/>.
    /// </summary>
    public bool jetClasses = true;

    /// <summary>
    /// The grain table, coarsest first (the middle row is the reference grain: sand). <c>index</c> is the grain size the layers report
    /// for a pure class (inside the ground-rule bands 0.5 and 0.33), <c>diameter</c> the grain diameter in millimetres (the fall
    /// speed comes from the shared law, <see cref="GrainClass.FallSpeed"/>), and <c>criticalSpeed</c> the flow speed (m/s) at which
    /// the class starts to move (Hjulstrom/Shields).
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
    /// On the grain path each running channel cell leaves floodShare x (1 - exp(-w A / Q)) of the fines passing it on its
    /// floodplain (w the fines' fall speed, A the floodable ground belonging to that cell, Q the water passing), laid by the
    /// floodplain spread with the fines' grain. Small rivers keep silty plains, big ones much less. Only fines flood; sand and
    /// gravel already lie by the channel. 0: no floods. The one tuning value of the floods; read only
    /// with <see cref="grainClasses"/> on (normal play; off with -ll-grains=none) (the -ll-flood=share switch overrides it for calibration).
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
    /// </summary>
    public static void Deposits(List<int> cells, int[] receiver, float[] discharge, float dischargeScale, float[] filled,
        float[] inflow, float[] rockStrength, bool[] baseLevel, int sizeX, SedimentSettings p,
        out float[] deposit, out float[] depositGrain, out float total, out float atBase, out float eroded, out float exits, float[] gouged = null,
        bool[] sand = null, ConfluenceZones zones = null, int[] secondary = null, float[] secondaryShare = null, GrainLoads grains = null)
    {
        if (grains != null)
        {
            DepositsByClass(cells, receiver, discharge, dischargeScale, filled, inflow, rockStrength, baseLevel, sizeX, p, out deposit, out depositGrain,
                out total, out atBase, out eroded, out exits, gouged, sand, zones, secondary, secondaryShare, grains);
            return;
        }
        int n = filled.Length;
        var load = new float[n];
        var walked = new bool[n];
        var grainLoad = new float[n];
        deposit = new float[n];
        depositGrain = new float[n];
        total = 0f;
        atBase = 0f;
        eroded = 0f;
        exits = 0f;
        foreach (int c in cells)
        {
            walked[c] = true;
            float q = discharge[c] * dischargeScale;
            float slope = Hydraulics.ReachSlope(c, receiver, filled, sizeX);
            bool still = baseLevel != null && baseLevel[c];
            float capacity = still ? 0f : (float)Principles.SedimentTransport.StreamPowerCapacity(p.capacityPerPower, q, slope);
            float rock = rockStrength != null ? rockStrength[c] : 0.5f;
            float supply = Principles.SedimentTransport.SupplyFloat(p.erosionPerPower, rock, q, slope);
            if (inflow[c] > 0f && !still)
                supply += (float)Principles.SedimentTransport.GradedEntryLoad(p.capacityPerPower, inflow[c] * dischargeScale,
                    Hydraulics.ReachSlope(c, receiver, filled, sizeX, filled.Length, baseLevel), p.entryGrade);
            if (gouged != null)
                supply += gouged[c];
            if (sand != null && sand[c] && !still)
                supply = Mathf.Max(supply, capacity - load[c]);
            float grainSupply = SupplyGrain(slope, rock, p.coarseSlope);
            float available = load[c] + supply;
            float grain = available > 0f ? (grainLoad[c] + supply * grainSupply) / available : grainSupply;
            eroded += supply;
            float dropped = still ? (available > capacity ? available : 0f) : Mathf.Max(0f, available - capacity) * p.settleShare;
            // Below a junction the flow splits across the channel (#20): slow water along the tributary's bank (share a) carries
            // its share of the load at (v / v_mean)^2 of the capacity, and the rest runs faster through the narrowed width, so
            // the slow side drops its excess and the fast side carries more.
            float a = zones != null && !still ? zones.SlowShare[c] : 0f;
            if (a > 0f)
                dropped = (Mathf.Max(0f, a * available - a * capacity * (zones.SlowCapacityAt != null ? zones.SlowCapacityAt[c] : zones.SlowCapacity))
                           + Mathf.Max(0f, (1f - a) * available - capacity / (1f - a))) * p.settleShare;
            if (dropped > 0f)
            {
                // The coarsest settles first: a slight excess drops gravel, losing all the power drops everything.
                float share = dropped / Mathf.Max(available, 1e-6f);
                float dropGrain = Principles.SedimentTransport.CoarsestFirstKeptGrainFloat(grain, Mathf.Min(share, 1f));
                deposit[c] = dropped;
                depositGrain[c] = Mathf.Clamp01(dropGrain);
                // Only the mixed mean is clamped; with almost nothing left the grain stays as it was, unclamped, as before.
                grain = available - dropped > 1e-6f
                    ? Mathf.Clamp01(Principles.SedimentTransport.RemainingGrainFloat(grain, available, dropGrain, dropped, 1e-6f))
                    : grain;
                total += dropped;
                if (still)
                    atBase += dropped;
            }
            float carried = available - dropped;
            // The second way takes its share of the load, unless routing changed after the split and it was already walked
            // (then the load stays on the main way, so none is lost).
            int second = secondary != null ? secondary[c] : -1;
            if (second >= 0 && !walked[second])
            {
                float split = carried * secondaryShare[c];
                load[second] += split;
                grainLoad[second] += split * grain;
                carried -= split;
            }
            int r = receiver[c];
            if (r >= 0)
            {
                load[r] += carried;
                grainLoad[r] += carried * grain;
            }
            else
                exits += carried;
        }
    }

    /// <summary>
    /// Lays a deposit where a river enters still water as its jet carries it: exp(-x / L) along the axis, a Gaussian of half-width
    /// w / 2 + jetSpreadRate x across it, on ground no higher than <paramref name="level"/>; coarse near the mouth, finer out.
    /// Returns false when there was no such ground (the amount was not laid). With <paramref name="classGrain"/> of 0 or more (S3c)
    /// the deposit is one grain class and keeps that grain index, not the old fining along the axis.
    /// </summary>
    private static bool Jet(int c, Vector2 axis, float amount, float grain, float w, float level, float[] natural, int sizeX, int sizeZ, SedimentSettings p,
        float[] alluvium, float[] grainSum, List<(int cell, float weight, float d)> weights, float classGrain = -1f)
    {
        float settle = p.jetSettleWidths * w, reach = settle * p.jetReachLengths;
        float sum = JetKernel.Weights(c, axis.x, axis.y, w, level, natural, sizeX, sizeZ, settle, reach, p.jetSpreadRate, weights);
        if (sum <= 0f)
            return false;
        foreach ((int i, float weight, float along) in weights)
        {
            float thickness = amount * weight / sum;
            alluvium[i] += thickness;
            grainSum[i] += thickness * (classGrain >= 0f ? classGrain : (float)Principles.SedimentTransport.DownstreamFining(grain, along, 1.0 / settle));
        }
        return true;
    }

    /// <summary>
    /// Lays one deposit of a channel cell over the floodplain: ground near its water, within reach, Gaussian, leaning to the inside
    /// of a bend or the slow side of a junction. Grain fines with distance from the channel, or (<paramref name="classGrain"/> of 0
    /// or more, S3b) is the grain index of one class whose lateral reach is <paramref name="lateral"/> times the common one: coarse
    /// stays by the channel, fines are carried across the plain. Returns false when there was no ground to lay it on.
    /// </summary>
    private static bool Floodplain(int c, float amount, float grain, float width, Vector2[] flow, int[] receiver, ConfluenceZones zones, float[] filled,
        float[] natural, int sizeX, int sizeZ, SedimentSettings p, float[] raw, float[] grainSum, List<(int cell, float weight, float d)> weights,
        float classGrain = -1f, float lateral = 1f)
    {
        float w = Mathf.Max(width, 1f);
        float reach = Mathf.Min(p.floodplainWidths * w * lateral, p.maxReach);
        float sigma = Mathf.Max(reach * 0.5f, 1f);
        float level = filled[c] + p.floodHeight;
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
                if (d > reach || natural[i] > level)
                    continue;
                float lean = d > 0f ? Vector2.Dot(inner, new Vector2(dx, dz)) / d : 0f;
                float weight = Principles.PrincipleMath.GaussianFloat(d, sigma) * Mathf.Max(0.1f, 1f + p.bendBias * lean);
                weights.Add((i, weight, d));
                sum += weight;
            }
        }
        if (sum <= 0f)
            return false;
        foreach ((int i, float weight, float d) in weights)
        {
            // The kernel is divided by its sum, so the deposit is laid in full on the ground that is there.
            float thickness = amount * weight / sum;
            raw[i] += thickness;
            if (classGrain >= 0f)
            {
                grainSum[i] += thickness * classGrain;
                continue;
            }
            int x = i % sizeX - cx, z = i / sizeX - cz;
            float lean = d > 0f ? Mathf.Max(0f, Vector2.Dot(inner, new Vector2(x, z)) / d) : 0f;
            float fining = Mathf.Max(p.finingWidths * w * (1f + p.bendBias * lean), 0.5f);
            grainSum[i] += thickness * (float)Principles.SedimentTransport.DownstreamFining(grain, d, 1.0 / fining);
        }
        return true;
    }

    /// <summary>
    /// Spreads each channel cell's deposit over the floodplain: ground near its water, within reach, Gaussian; grain fines with
    /// distance. Where the river meets still water (<paramref name="still"/>) its deposit spreads with its jet instead, along the
    /// flow's direction (the discharge-weighted momentum carried down the network) and widening downstream. The result is in
    /// metres at the ledger's kappa (<see cref="DepositLedger"/>); the totals say where the volume went. With
    /// <paramref name="grains"/> (S3) each grain class is laid with its own kernel and keeps its own grain index.
    /// </summary>
    public static LayTotals Spread(List<int> cells, int[] receiver, Vector2[] flow, float[] deposit, float[] depositGrain, float[] width, float[] filled, float[] natural, int sizeX, int sizeZ,
        SedimentSettings p, DepositLedger ledger, out float[] alluvium, out float[] grainSize, float[] discharge = null, bool[] still = null,
        ConfluenceZones zones = null, int[] secondary = null, float[] secondaryShare = null, GrainLoads grains = null)
    {
        int n = filled.Length;
        // Budget units laid on the ground; the ledger converts them to metres (one kappa for the map).
        var raw = new float[n];
        float offered = 0f, unplaced = 0f, washload = 0f;
        var grainSum = new float[n];
        var weights = new List<(int cell, float weight, float d)>();
        var jetShape = new List<(int cell, int bin, float gauss)>();
        bool byClass = grains != null && grains.Deposit != null;
        // The momentum each cell's water carries (cells are ordered highest first, so donors come before receivers).
        Vector2[] momentum = discharge != null && still != null ? Hydraulics.Momentum(cells, receiver, discharge, sizeX, secondary, secondaryShare) : null;
        int classes = byClass ? grains.Count : 0;
        if (grains != null)
            System.Array.Clear(grains.WashloadByClass, 0, grains.WashloadByClass.Length); // a total of this spread, like Washload
        // Still-water regions, cached per region so each is found once (the jet's leftover spreads over its own region).
        int[] regionLabel = new int[n];
        System.Array.Fill(regionLabel, -1);
        var regionCells = new List<List<int>>();
        var regionEdge = new List<bool>();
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
                if (x == 0 || z == 0 || x == sizeX - 1 || z == sizeZ - 1)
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
        foreach (int c in cells)
        {
            // Overbank floods (we-8): the mud a flood left beside this cell is laid by the floodplain spread as fines, whether or
            // not the channel itself dropped anything here.
            if (byClass && grains.Overbank != null && grains.Overbank[c] > 0f)
            {
                int fines = grains.Count - 1;
                float mud = grains.Overbank[c];
                offered += mud;
                float lateral = p.settlingLength ? (float)Principles.SedimentTransport.LateralLengthRatio(grains.ReferenceFall, p.grains[fines].FallSpeed) : 1f;
                if (!Floodplain(c, mud, p.grains[fines].index, width[c], flow, receiver, zones, filled, natural, sizeX, sizeZ, p, raw, grainSum, weights,
                        p.grains[fines].index, lateral))
                    unplaced += mud;
            }
            if (deposit[c] <= 0f)
                continue;
            offered += deposit[c];
            bool jet = momentum != null && still[c] && momentum[c] != Vector2.zero;
            float w = Mathf.Max(width[c], 1f);
            if (!byClass)
            {
                if (jet)
                {
                    if (!Jet(c, momentum[c].normalized, deposit[c], depositGrain[c], w, filled[c] + p.floodHeight, natural, sizeX, sizeZ, p, raw, grainSum, weights))
                        unplaced += deposit[c];
                }
                else if (!Floodplain(c, deposit[c], depositGrain[c], width[c], flow, receiver, zones, filled, natural, sizeX, sizeZ, p, raw, grainSum, weights))
                    unplaced += deposit[c];
                continue;
            }
            // By class: the cell's deposit (it may have been cut to none for a seep) divided as the classes dropped it.
            float classTotal = 0f;
            for (int k = 0; k < classes; k++)
                classTotal += grains.Deposit[k][c];
            if (classTotal <= 0f)
            {
                unplaced += deposit[c];
                continue;
            }
            // The jet marches once per mouth cell, not once per class: the speed and half-width profile are shared.
            float[] jetSpeed = null, jetHalfWidth = null, jetLaid = null, jetBinSum = null;
            int jetSteps = 0;
            float jetDepth = 0f;
            Vector2 jetAxis = Vector2.zero;
            if (jet && p.jetClasses)
            {
                jetSteps = Mathf.Max((int)p.jetMaxReach, 1);
                float u0 = grains.MouthSpeed != null && grains.MouthSpeed[c] > 0f ? grains.MouthSpeed[c] : grains.Speed[c];
                u0 = Mathf.Max(u0, p.uMin);
                jetDepth = grains.MouthDepth != null && grains.MouthDepth[c] > 0f ? grains.MouthDepth[c] : grains.Depth[c];
                jetDepth = Mathf.Max(jetDepth, p.dMin);
                jetSpeed = new float[jetSteps];
                jetHalfWidth = new float[jetSteps];
                jetLaid = new float[jetSteps];
                JetProfile.March(u0, jetDepth, w, p.jetSpreadRate, grains.ManningN, jetSteps, jetSpeed, jetHalfWidth);
                jetAxis = momentum[c].normalized;
                // Where the jet can lay depends on the mouth, not the class: find the cells and their Gaussians once.
                jetBinSum = new float[jetSteps];
                JetKernel.ProfileShape(c, jetAxis.x, jetAxis.y, filled[c] + p.floodHeight, natural, sizeX, sizeZ, jetHalfWidth, jetSteps, jetShape, jetBinSum);
            }
            for (int k = 0; k < classes; k++)
            {
                float amount = deposit[c] * grains.Deposit[k][c] / classTotal;
                if (amount <= 0f)
                    continue;
                GrainClass g = p.grains[k];
                if (jet)
                {
                    if (p.jetClasses)
                    {
                        // The jet settles each class over its own length; what is left suspended or unlaid spreads over the still region.
                        float remaining = JetProfile.Settle(jetSpeed, jetSteps, u => grains.Length(k, u, jetDepth), jetLaid);
                        float unlaid;
                        JetKernel.ProfileWeights(jetShape, jetBinSum, jetLaid, jetSteps, weights, out unlaid);
                        foreach ((int i, float weight, float d) in weights)
                        {
                            raw[i] += amount * weight;
                            grainSum[i] += amount * weight * g.index;
                        }
                        float left = amount * (remaining + unlaid);
                        if (left > 0f)
                        {
                            List<int> region = RegionOf(c);
                            if (regionEdge[regionLabel[c]])
                            {
                                washload += left;
                                grains.WashloadByClass[k] += left;
                            }
                            else
                            {
                                float per = left / region.Count;
                                foreach (int i in region)
                                {
                                    raw[i] += per;
                                    grainSum[i] += per * g.index;
                                }
                            }
                        }
                    }
                    else
                    {
                        if (!Jet(c, momentum[c].normalized, amount, depositGrain[c], w, filled[c] + p.floodHeight, natural, sizeX, sizeZ, p, raw, grainSum, weights, g.index))
                            unplaced += amount;
                    }
                }
                else
                {
                    float lateral = p.settlingLength ? (float)Principles.SedimentTransport.LateralLengthRatio(grains.ReferenceFall, g.FallSpeed) : 1f;
                    if (!Floodplain(c, amount, depositGrain[c], width[c], flow, receiver, zones, filled, natural, sizeX, sizeZ, p, raw, grainSum, weights, g.index, lateral))
                        unplaced += amount;
                }
            }
        }
        ledger.Lay(raw, grainSum, p, unplaced, offered, out alluvium, out grainSize, out LayTotals totals);
        totals.Washload = washload * ledger.Kappa;
        if (grains != null)
            grains.Washload = washload;
        return totals;
    }
}
