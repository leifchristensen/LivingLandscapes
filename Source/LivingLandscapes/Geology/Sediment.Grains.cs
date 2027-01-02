using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// The sediment of a network carried as separate loads per grain class (HYDRO-UNIFICATION S3a-S3c, #186): gravel, sand and fines,
/// each with its own fall speed and its own speed of first movement (<see cref="SedimentSettings.grains"/>). The loads are extensive
/// (they add at a join and divide with the water at a split), the capacity is shared among the classes the water is fast enough to
/// carry, and each class settles over its own length (P27). Game-free, so unit tests can run it. Made by the caller with
/// <see cref="Create"/>, filled by <see cref="Sediment.Deposits"/> and read by <see cref="Sediment.Spread"/>.
/// </summary>
public sealed class GrainLoads
{
    public readonly SedimentSettings P;

    /// <summary>The speed (m/s) the water runs at in each cell, from <see cref="Hydraulics.Speeds"/> (the speed Impact uses), and the depth before scour (m).</summary>
    public readonly float[] Speed, Depth;

    /// <summary>What each class deposited per cell, [class][cell], in the budget's units; filled by <see cref="Sediment.Deposits"/>.</summary>
    public float[][] Deposit;

    /// <summary>Per class, the budget's units supplied (eroded and entering), deposited, and left the network at its end.</summary>
    public float[] Supplied, Deposited, Exits;

    /// <summary>
    /// Measurement only (L14 review): the supply split by where it came from, in the budget's units, after the threshold of motion:
    /// the bed and banks (erosion), loose sand taken up, ground the impact gouged, and rivers entering the map loaded.
    /// </summary>
    public float SuppliedByBed, SuppliedByLooseSand, SuppliedByGouging, SuppliedByEntry;

    /// <summary>Budget units that left the map as washload (set by <see cref="Sediment.Spread"/>: the part of a class that would settle beyond the jet's reach).</summary>
    public float Washload;

    /// <summary>Per class, the budget units that left the map as washload (set by <see cref="Sediment.Spread"/>).</summary>
    public float[] WashloadByClass;

    /// <summary>
    /// The Manning n the speeds were computed with (set by <see cref="Create"/>); the jet marches with it. Defaults to the
    /// clean natural channel value so an object built directly still has bed drag.
    /// </summary>
    public float ManningN = (float)Principles.FlowResistance.DefaultManningN;

    /// <summary>
    /// Per still-water cell, the speed, depth and discharge of the donor that brought the most water into it (null until
    /// <see cref="Sediment.DepositsByClass"/> fills them); the mouth jet starts its march from this speed and depth.
    /// </summary>
    public float[] MouthSpeed, MouthDepth, MouthFlow;

    /// <summary>
    /// Measurement only (#186 diagnosis, grain order 4): per cell of the last <see cref="Sediment.DepositsByClass"/> walk, the reach
    /// slope the capacity used, the load picked up there (erosion, entry, gouged ground, loose sand; all classes) and the load
    /// carried in from upstream before it. Nothing reads these back into the map; null until the walk fills them.
    /// </summary>
    public float[] Slope, PickedUp, CarriedIn;

    /// <summary>How much deeper (m) the water stands than the channel dug there: over 0 inside a hollow the routing filled (diagnosis only).</summary>
    public float[] HollowDepth;

    /// <summary>Measurement only (#186): per cell, how many walked cells hand their load to it (main or second way); more than
    /// one is a junction of the routing network. Any walked network cell counts, so a one-cell side rill counts as a donor. The
    /// main-way receiver is counted even when it was already walked (routing changed after a split): that load is added to a cell
    /// the walk has passed and is never carried on, a sediment loss on the main route that predates this record (#186).</summary>
    public int[] Donors;

    /// <summary>Measurement only (#186): the cells the last deposit walk visited (network cells).</summary>
    public bool[] Walked;

    /// <summary>
    /// Overbank floods (we-8, #275 #186): per channel cell, what its floods took over the bank, by class (budget units), in the last
    /// <see cref="Sediment.DepositsByClass"/> walk; <see cref="Sediment.Spread"/> lays it beside the river. Null until a
    /// walk with <see cref="Floods"/> set and <see cref="SedimentSettings.floodShare"/> above 0.
    /// </summary>
    public float[][] Overbank;

    /// <summary>Per class, the budget units floods left on the floodplains (grains held in suspension only); part of the books:
    /// supplied = deposited + overbank + left at the network's end.</summary>
    public float[] Overbanked;

    /// <summary>Floodplain context for the overbank floods (set by <see cref="Floods"/>; null means no floods).</summary>
    private float[] floodGround, floodWidth;
    private bool[] floodMoving;
    private int floodSizeZ;

    public GrainLoads(SedimentSettings p, float[] speed, float[] depth)
    {
        P = p;
        Speed = speed;
        Depth = depth;
        WashloadByClass = new float[P.grains.Count];
        Overbanked = new float[P.grains.Count];
        // The classes' critical stresses depend on the grain table only: computed once, not per cell and pass.
        criticalStress = new float[P.grains.Count];
        for (int i = 0; i < criticalStress.Length; i++)
            criticalStress[i] = P.grains[i].CriticalStress;
    }

    private readonly float[] criticalStress;

    /// <summary>
    /// Switches the overbank floods on for the next walks (we-8): <paramref name="ground"/> the ground the floodplain spread lays on
    /// (the same array <see cref="Sediment.Spread"/> gets), <paramref name="width"/> the channel widths, <paramref name="moving"/>
    /// the running-water cells (only running water floods; a seep builds no floodplain, as in the final layers).
    /// </summary>
    public void Floods(float[] ground, float[] width, bool[] moving, int sizeZ)
    {
        floodGround = ground;
        floodWidth = width;
        floodMoving = moving;
        floodSizeZ = sizeZ;
    }

    internal void PrepareFloods(List<int> cells, int[] receiver, float[] filled, bool[] still, int sizeX) =>
        Plains = new FloodPlains(cells, receiver, floodWidth, Depth, filled, floodGround, still, floodMoving, sizeX, floodSizeZ, P, Roughness, RealWidth, SectionWidth, FlowOfWidth);

    /// <summary>True when the walk floods cell <paramref name="c"/>: context set, floods switched on, running water, more than one class
    /// (<paramref name="c"/> below 0 asks whether the walk floods at all).</summary>
    internal bool FloodsAt(int c) =>
        floodGround != null && P.floodShare > 0f && Count > 1 && (c < 0 || floodMoving == null || floodMoving[c]);

    /// <summary>
    /// Share of a passing grain floods leave on the floodplain of one channel cell: floodShare x (1 - exp(-w A / Q)), the
    /// settling law over an area (<see cref="Principles.SedimentTransport.OverbankSettledShare"/>). 0..floodShare.
    /// </summary>
    /// <param name="floodShare">How much of the river's load passes in flood (0..1, <see cref="SedimentSettings.floodShare"/>).</param>
    /// <param name="fallSpeed">w: the grain's fall speed (m/s).</param>
    /// <param name="area">A: the ground of this cell of river the grain settles over (m^2).</param>
    /// <param name="discharge">Q: the water passing (m^3/s).</param>
    public static float OverbankShare(float floodShare, float fallSpeed, float area, float discharge) =>
        Mathf.Clamp01(floodShare) * (float)Principles.SedimentTransport.OverbankSettledShare(fallSpeed, area, discharge);

    /// <summary>The ground each river cell floods (<see cref="FloodPlains"/>), made by the walk or by <see cref="Sediment.Spread"/>.</summary>
    public FloodPlains Plains;

    /// <summary>Real bankfull width of a river with the water at a cell, in general (m), or null: the drawn width.</summary>
    public System.Func<int, float> RealWidth;

    /// <summary>Width (m) of the real river as wide as it is drawn at a cell: with its depth, its section. Null: as <see cref="RealWidth"/>.</summary>
    public System.Func<int, float> SectionWidth;

    /// <summary>The flow (m^3 / s) of a river of a real width (m) (<see cref="ChannelGeometry.FlowOfRealWidth"/>). Null: the general width relation.</summary>
    public System.Func<float, float> FlowOfWidth;

    internal float FloodedArea(int c, int k, float level, bool[] network, bool[] still) => Plains.FloodedArea(c, k, level, floodGround, network, still);

    public int Count => P.grains.Count;

    /// <summary>The sand class: the middle row of the grain table (coarsest first, the reference grain, <see cref="SedimentSettings.grains"/>).</summary>
    public int SandClass => P.grains.Count / 2;

    /// <summary>
    /// The grain mix of loose beach sand taken up by a river (L19): a grain keeps its size when it is picked up, so what the flow
    /// takes from the beach is all sand class, not the bedrock's mix. The shares add to 1.
    /// </summary>
    public void BeachMix(float[] shares)
    {
        for (int i = 0; i < shares.Length; i++)
            shares[i] = 0f;
        shares[SandClass] = 1f;
    }

    /// <summary>The grain loads of a network walk; never null for a valid grain table (at least one class).</summary>
    public static GrainLoads Create(SedimentSettings p, float manningN, List<int> cells, int[] receiver, int[] secondary, float[] secondaryShare, float[] discharge,
        float[] filled, float[] depth, int sizeX, RiverFlow flow = null)
    {
        if (p.grains == null || p.grains.Count == 0)
            throw new System.ArgumentException("the grain table needs at least one class", nameof(p));
        float[] speed = Hydraulics.Speeds(cells, receiver, secondary, secondaryShare, discharge, filled, depth, sizeX, manningN, flow);
        if (flow != null)
        {
            // Sand is carried by the water as it runs, not as it is drawn: a trickle is thinner and quicker than the least depth of the map.
            depth = (float[])depth.Clone();
            foreach (int c in cells)
            {
                float own = flow.CarryingDepth(c, depth[c]);
                if (own >= depth[c])
                    continue;
                depth[c] = own;
                speed[c] = flow.SpeedAt(c, own);
            }
        }
        var grains = new GrainLoads(p, speed, depth) { ManningN = manningN, flow = flow };
        return grains;
    }

    /// <summary>
    /// Splits a supply of mean grain <paramref name="index"/> over the classes: the two classes either side share it so that the
    /// mean index is kept (a hat function). The shares add to 1.
    /// </summary>
    public void Mix(float index, float[] shares)
    {
        var g = P.grains;
        int k = g.Count;
        for (int i = 0; i < k; i++)
            shares[i] = 0f;
        if (k == 1)
        {
            shares[0] = 1f;
            return;
        }
        index = Mathf.Clamp(index, g[k - 1].index, g[0].index);
        for (int i = 0; i < k - 1; i++)
        {
            if (index <= g[i].index && index >= g[i + 1].index)
            {
                float t = (g[i].index - index) / Mathf.Max(g[i].index - g[i + 1].index, 1e-6f);
                shares[i] = 1f - t;
                shares[i + 1] = t;
                return;
            }
        }
        shares[k - 1] = 1f;
    }

    /// <summary>
    /// How far the water at speed <paramref name="u"/> can move class <paramref name="k"/>, 0..1: a logistic of the speed against the
    /// class's speed of first movement, so a class switches on smoothly (a class with no load can still be picked up). A single class is
    /// the old lumped load and is always competent. The width of the logistic is floored at <see cref="SedimentSettings.uMin"/> so a
    /// class that starts moving at no speed at all cannot divide by zero.
    /// </summary>
    public float Competence(int k, float u)
    {
        if (Count == 1)
            return 1f;
        float uc = P.grains[k].criticalSpeed;
        return Principles.SedimentTransport.CompetenceFloat(u, uc, P.competenceSharpness, P.uMin);
    }

    /// <summary>
    /// What each class cannot carry on (the excess over its share of the capacity). The capacity <paramref name="capacity"/> is
    /// shared among the classes with load by competence times load; the water can use no more of it than its most competent class
    /// present can move, so a load of gravel alone in slow water is carried by none of it. The shares add to at most the capacity.
    /// </summary>
    public void Excess(float[] load, float capacity, float u, float[] excess) => Excess(load, capacity, u, null, excess);

    /// <summary>
    /// <see cref="Excess(float[],float,float,float[])"/> with the threshold of motion (owner 2026-12-10): with <paramref name="motion"/>
    /// (each class's excess-shear factor 0..1, <see cref="MotionFactors"/>) the factor takes the place of the speed logistic
    /// <see cref="Competence"/>, so there is one threshold of motion per class, the Shields stress of its grain size: water below a
    /// class's critical stress gives it no share of the capacity, and water far above it shares the capacity as the logistic did.
    /// Null: the competence by speed, as before.
    /// </summary>
    public void Excess(float[] load, float capacity, float u, float[] motion, float[] excess)
    {
        int k = Count;
        float sum = 0f, best = 0f;
        for (int i = 0; i < k; i++)
        {
            if (load[i] <= 0f)
                continue;
            float c = CompetenceOf(i, u, motion);
            sum += c * load[i];
            best = Mathf.Max(best, c);
        }
        for (int i = 0; i < k; i++)
        {
            float share = sum > 0f && load[i] > 0f
                ? Principles.SedimentTransport.ClassShareFloat(capacity, best, CompetenceOf(i, u, motion), load[i], sum) : 0f;
            excess[i] = Mathf.Max(0f, load[i] - share);
        }
    }

    /// <summary>The one threshold of motion of class <paramref name="i"/>: its excess-shear factor when given, else the speed logistic.</summary>
    private float CompetenceOf(int i, float u, float[] motion) => motion != null ? motion[i] : Competence(i, u);

    /// <summary>
    /// Threshold of motion per class (<see cref="SedimentSettings.motionThreshold"/>): the excess-shear factor 1 - tau_c / tau of each
    /// class at bed stress <paramref name="stress"/> (Pa), 0 where the flow cannot move the class. All 1 with the threshold off.
    /// </summary>
    public void MotionFactors(float stress, float[] factors)
    {
        for (int i = 0; i < Count; i++)
            factors[i] = P.motionThreshold ? Principles.SedimentTransport.ExcessShearFactorFloat(stress, criticalStress[i]) : 1f;
    }

    /// <summary>Bed shear stress (Pa) of water <paramref name="depth"/> m deep on slope <paramref name="slope"/> (m/m): rho g d S.</summary>
    public static float BedStress(float depth, float slope) => (float)Principles.SedimentTransport.BedShearStress(depth, slope);

    /// <summary>
    /// Settling length (cells) of class <paramref name="k"/> in water of speed <paramref name="u"/> and depth <paramref name="d"/>: the
    /// distance the water travels while the grain falls the depth, in map cells (P27). Both speed and depth are floored
    /// (<see cref="SedimentSettings.uMin"/>, <see cref="SedimentSettings.dMin"/>) so still or film-thin water cannot give a length of
    /// 0, which <see cref="Settled"/> divides by.
    /// </summary>
    public float Length(int k, float u, float d) =>
        Mathf.Max(P.settlingCompression * (float)Principles.SedimentTransport.SettlingLength(Mathf.Max(u, P.uMin), Mathf.Max(d, P.dMin), P.grains[k].FallSpeed), P.ellMin);

    /// <summary>The share of a class's excess that settles over a step of <paramref name="dx"/> cells: 1 - exp(-dx / ell) (S3b).</summary>
    public float Settled(int k, float u, float d, float dx) =>
        (float)Principles.SedimentTransport.Settled(1, 0, dx, Length(k, u, d));

    /// <summary>
    /// Per cell of the last <see cref="Sediment.DepositsByClass"/> walk, what its drop rule needs to run again on another load (L14b
    /// review: load bypassed in <see cref="Sediment.Spread"/> is offered to the same capacity, not settled regardless of it): the
    /// capacity, the slow-side share below a junction and the slow side's capacity factor, the step length, whether the cell was
    /// base level, whether the threshold of motion applied, and the load of each class there before it settled ([class][cell]).
    /// Null until a walk fills them.
    /// </summary>
    public float[] DropCapacity, DropSlowShare, DropSlowCap, DropStep;

    /// <inheritdoc cref="DropCapacity"/>
    public bool[] DropStill, DropThreshold;

    /// <inheritdoc cref="DropCapacity"/>
    public float[][] DropLoad;

    /// <summary>
    /// Measurement only (issue 379, the sediment checks <see cref="SedimentChecks"/>): per class and cell of the last walk
    /// ([class][cell], budget units), the load the cell itself added (erosion, entry, gouged ground, loose sand), the load it handed
    /// on by the main way (at the end of the network: the load that left it) and by the second way; and the receivers the walk
    /// followed. With <see cref="DropLoad"/> (arrived plus added), <see cref="Deposit"/> and <see cref="Overbank"/> these are the
    /// books of every cell: arrived + added = settled + flooded + handed on. Nothing reads them back into the map.
    /// </summary>
    public float[][] Added, Onward, OnwardSecond;

    /// <inheritdoc cref="Added"/>
    public int[] WalkReceiver;

    /// <summary>The second ways and their shares the last walk divided its load by (null when it had none); the bypass divides the same way.</summary>
    public int[] WalkSecondary;

    /// <inheritdoc cref="WalkSecondary"/>
    public float[] WalkSecondaryShare;

    /// <summary>The water of each river cell (<see cref="Create"/>); null for loads built without one (tests).</summary>
    private RiverFlow flow;

    /// <summary>How rough the rivers' beds are at this depth (m): by their gravel (<see cref="ChannelGeometry.Roughness"/>); <see cref="ManningN"/> for loads built without rivers.</summary>
    internal float Roughness(float depth) => flow != null ? flow.Roughness(depth) : ManningN;

    /// <summary>
    /// Sand the river of cell <paramref name="c"/> can hold as a share of its water, by volume (Engelund and Hansen, issue 458): the
    /// formula the river's bed moves by (<see cref="RiverBedFlow"/>), for the sand size, at this speed and depth.
    /// </summary>
    internal float SandShare(float speed, float depth) => depth <= 0f ? 0f
        : Principles.MovingBed.SandShareOfWater(speed, depth, (float)Principles.FlowResistance.DragCoefficient(depth, Roughness(depth)), P.grains[SandClass].diameter / 1000f);

    /// <summary>What <paramref name="water"/> (model units) can carry through cell <paramref name="c"/> as the river runs there, in the budget's units.</summary>
    public float Capacity(int c, float water) => InUnits(water, SandShare(Speed[c], Depth[c]));

    /// <summary>
    /// What <paramref name="water"/> entering the map at cell <paramref name="c"/> could carry on the slope it comes from, not on the map's
    /// ground (issue 422): the same water per metre of width, at the depth and speed it has there (<see cref="DepthUpstream"/>).
    /// </summary>
    public float CapacityOnSlope(int c, float water, float slope)
    {
        float depth = DepthUpstream(c, slope);
        return depth <= 0f ? 0f : InUnits(water, SandShare(PerWidth(c) / depth, depth));
    }

    /// <summary>
    /// The depth (m) the water entering at cell <paramref name="c"/> has on the slope it comes from; 0 without a slope. By the rule every river of
    /// the map runs by (<see cref="RiverFlow.OwnDepthOn"/>): the tile upstream passes on what the same river would carry there.
    /// </summary>
    internal float DepthUpstream(int c, float slope) => slope <= 0f ? 0f
        : flow != null && flow.PerWidth[c] > 0f ? flow.OwnDepthOn(c, slope) : Principles.FlowResistance.DepthForFlowFloat(PerWidth(c), slope, ManningN);

    private float PerWidth(int c) => flow != null && flow.PerWidth[c] > 0f ? flow.PerWidth[c] : Speed[c] * Depth[c];

    /// <summary>What the world tiles upstream pass on with the rivers that enter at each cell (null, or null at a cell: not known).</summary>
    internal RiverSupply[] Upstream;

    /// <summary>
    /// The slope the river entering at cell <paramref name="c"/> was loaded on: its fall through the upstream tile, or its own graded
    /// slope where the world map gives none (owner 2026-12-31).
    /// </summary>
    internal float EntrySlope(int c, float graded) => Upstream?[c] is { Slope: > 0f } from ? from.Slope : graded;

    /// <summary>The mud entering with <paramref name="water"/> at cell <paramref name="c"/> (budget units), or -1 where the land upstream is not known.</summary>
    internal float EntryMud(int c, float water) => Upstream?[c] is { } from ? InUnits(water, from.MudShare) : -1f;

    private float InUnits(float water, float share) =>
        Principles.SedimentTransport.SandCapacityFloat(water, share, P.capacityPerPower, P.transportEfficiency);

    /// <summary>
    /// The share of class <paramref name="i"/> the water holds up as wash load at this speed and depth: silt and clay
    /// (<see cref="SedimentSettings.washLoadFinerThan"/>) by the suspension law; 0 for sand and gravel, whose suspended part is in the
    /// capacity formula. Wash load takes none of the capacity and does not settle here.
    /// </summary>
    internal float Washed(int i, float speed, float depth)
    {
        if (!IsMud(i) || speed <= 0f || depth <= 0f)
            return 0f;
        double shear = Principles.FlowEnergy.ShearSpeed(speed, Principles.FlowResistance.DragCoefficient(depth, Roughness(depth)));
        return shear <= 0 ? 0f : (float)Principles.SedimentTransport.SuspendedShare(Principles.SedimentTransport.RouseNumber(P.grains[i].FallSpeed, shear));
    }

    /// <summary>Whether class <paramref name="i"/> is silt or clay (<see cref="SedimentSettings.washLoadFinerThan"/>).</summary>
    private bool IsMud(int i) => P.grains[i].diameter < P.washLoadFinerThan;

    /// <summary>
    /// What a river brings onto the map, by class: all the sand and gravel it could carry upstream, <paramref name="carries"/>, in the
    /// proportions of <paramref name="mix"/> (sand where the mix has neither), and on top of it <paramref name="mud"/>, or as much as the
    /// land's mix gives where that is not known (below 0: the small streams of this tile's own country).
    /// Mud takes no room from the sand (issue 458), so a river loaded with mud alone would arrive hungry and take its sand from the bed it
    /// should leave alone (issue 422). The settings hold one mud size; with more, the mud would be split evenly between them.
    /// </summary>
    internal void EntryLoad(float carries, float mud, float[] mix, float[] load)
    {
        float coarse = 0f;
        int muds = 0;
        for (int i = 0; i < load.Length; i++)
        {
            coarse += IsMud(i) ? 0f : mix[i];
            muds += IsMud(i) ? 1 : 0;
        }
        for (int i = 0; i < load.Length; i++)
            load[i] = IsMud(i) ? (mud >= 0f ? mud / muds : carries * mix[i]) : coarse > 0f ? carries * mix[i] / coarse : i == SandClass ? carries : 0f;
    }

    private float[] dropSettles, dropMotion, dropSlow, dropFast, dropExcessSlow, dropExcess, dropMotionSlow, dropMotionFast;

    /// <summary>
    /// The walk's drop rule at cell <paramref name="c"/> (P27 with the threshold of motion): of the load <paramref name="avail"/>,
    /// each class drops its excess over its share of the capacity times the settling share 1 - exp(-dx / ell); below a junction
    /// (slow-side share <paramref name="a"/> above 0) the slow and fast sides each do so at their own speed; at base level all of it
    /// drops. The one definition, used by the walk and by the bypass (<see cref="DropAgain"/>).
    /// </summary>
    internal void DropAt(int c, float[] avail, float capacity, float a, float slowCap, float dx, float slope, bool still, bool threshold, float[] drop)
    {
        int k = Count;
        dropMotion ??= new float[k];
        dropSlow ??= new float[k];
        dropFast ??= new float[k];
        dropExcessSlow ??= new float[k];
        dropExcess ??= new float[k];
        dropMotionSlow ??= new float[k];
        dropMotionFast ??= new float[k];
        for (int i = 0; i < k; i++)
            drop[i] = 0f;
        if (still)
        {
            // Base level: all of it settles (the jet lays it out in Spread).
            for (int i = 0; i < k; i++)
                drop[i] = avail[i];
            return;
        }
        float u = Speed[c], d = Depth[c];
        if (a > 0f)
        {
            // Below a junction the flow splits across the channel: a slow side (share a of the width) and a fast one, which by conservation of
            // water runs 1 / (1 - a) faster (owner, 2026-12-04; shared law, channel width 1, the fast side kept at least 5% of it; a is at most
            // 1 - 1/w3 here, so the floor is a safety guard only). What each side carries per metre of its width follows its own speed by the
            // one sand formula (issue 458: the fifth power; before, the slow side's square and the fast side's first power of the old law), and
            // is shared among the classes that side can move.
            float slower = Mathf.Sqrt(Mathf.Max(slowCap, 0f)), faster = (float)Principles.ConfluenceHydraulics.SpeedUp(1.0, a, 0.05);
            float uSlow = u * slower, uFast = u * faster;
            for (int i = 0; i < k; i++)
            {
                dropSlow[i] = a * avail[i] * (1f - Washed(i, uSlow, d));
                dropFast[i] = (1f - a) * avail[i] * (1f - Washed(i, uFast, d));
            }
            if (threshold)
            {
                // Each side's stress follows its speed squared (tau = rho Cf u^2, shared law): the slow side runs sqrt(slowCap)
                // times the mean speed and the fast side SpeedUp times it, so the slow side's threshold is harder to pass.
                float tau = BedStress(d, slope);
                MotionFactors((float)Principles.SedimentTransport.StressAtSpeedRatio(tau, Mathf.Sqrt(Mathf.Max(slowCap, 0f))), dropMotionSlow);
                MotionFactors((float)Principles.SedimentTransport.StressAtSpeedRatio(tau,
                    Principles.ConfluenceHydraulics.SpeedUp(1.0, a, 0.05)), dropMotionFast);
            }
            Excess(dropSlow, a * capacity * Principles.MovingBed.SandAtSpeedRatio(slower), uSlow, threshold ? dropMotionSlow : null, dropExcessSlow);
            Excess(dropFast, (1f - a) * capacity * Principles.MovingBed.SandAtSpeedRatio(faster), uFast, threshold ? dropMotionFast : null, dropExcess);
            for (int i = 0; i < k; i++)
                drop[i] = dropExcessSlow[i] * Settled(i, uSlow, d, dx) + dropExcess[i] * Settled(i, uFast, d, dx);
        }
        else
        {
            if (threshold)
                MotionFactors(BedStress(d, slope), dropMotion);
            dropSettles ??= new float[k];
            for (int i = 0; i < k; i++)
                dropSettles[i] = avail[i] * (1f - Washed(i, u, d));
            Excess(dropSettles, capacity, u, threshold ? dropMotion : null, dropExcess);
            for (int i = 0; i < k; i++)
                drop[i] = dropExcess[i] * Settled(i, u, d, dx);
        }
    }

    private float[] againLoad, againDrop;

    /// <summary>
    /// How much of the load <paramref name="carried"/> (per class, bypassed from upstream in <see cref="Sediment.Spread"/>) settles at
    /// walked cell <paramref name="c"/> (L14b review): the walk's drop rule (<see cref="DropAt"/>) runs again on the walk's own load
    /// there plus the carried load, against the same capacity, and each class settles what that adds to its drop, at most what it
    /// carried. A competent reach with spare capacity carries the bypassed load on as it carries its own; only the excess settles.
    /// Modelling choice: the walk's own load is not re-deposited (where the extra load takes capacity from another class, that class
    /// keeps what the walk laid), so the bypass never changes the walk's deposit; the finer sizes then settle no faster than it did
    /// (coarse first). Returns false, leaving <paramref name="settles"/>
    /// alone, where the walk did not visit <paramref name="c"/>.
    /// </summary>
    internal bool DropAgain(int c, float[] carried, float[] settles)
    {
        if (DropLoad == null || Walked == null || !Walked[c])
            return false;
        int k = Count;
        againLoad ??= new float[k];
        againDrop ??= new float[k];
        for (int i = 0; i < k; i++)
            againLoad[i] = DropLoad[i][c] + carried[i];
        DropAt(c, againLoad, DropCapacity[c], DropSlowShare[c], DropSlowCap[c], DropStep[c], Slope[c], DropStill[c], DropThreshold[c], againDrop);
        // Coarse first (owner 2026-12-22): where the carried load takes capacity from a coarser size the walk has already sent on, that
        // size does not settle here, so of the whole load in the water a finer size settles at no larger share than the coarser did.
        float share = 1f;
        for (int i = 0; i < k; i++)
        {
            float most = Mathf.Min(carried[i], share * againLoad[i] - Deposit[i][c]);
            settles[i] = Mathf.Max(0f, Mathf.Min(againDrop[i] - Deposit[i][c], most));
            share = Principles.SedimentTransport.CoarseFirstShareFloat(share, Deposit[i][c] + settles[i], againLoad[i]);
        }
        return true;
    }

    /// <summary>
    /// The mix of a river entering the map: the supply's mix weighted by what the entry's speed can carry (a graded river carries the
    /// classes it is competent to move). Falls back to the finest class if none can be moved.
    /// </summary>
    public void EntryMix(float index, float u, float[] shares)
    {
        Mix(index, shares);
        float sum = 0f;
        for (int i = 0; i < Count; i++)
        {
            shares[i] *= Competence(i, u);
            sum += shares[i];
        }
        if (sum <= 1e-6f)
        {
            for (int i = 0; i < Count; i++)
                shares[i] = i == Count - 1 ? 1f : 0f;
            return;
        }
        for (int i = 0; i < Count; i++)
            shares[i] /= sum;
    }

    /// <summary>
    /// Invariant 9 (HYDRO-UNIFICATION S3, #186): grain along a river's deposits fines downstream. Walking the channel's cells
    /// from source to mouth, the running mean of the deposit grain index (<paramref name="grain"/>, per cell, unweighted;
    /// <paramref name="deposit"/> only marks the cells that deposited anything) must not climb above the lowest running mean
    /// already passed: a river drops its gravel first and its fines last. Cells without deposit are skipped. Where the channel
    /// receives load from another channel (<paramref name="inflow"/>, optional, true at the junction cell) the running mean
    /// restarts there: a tributary arriving with gravel is a new source, and the coarser bed there is its load, not the river
    /// coarsening towards its own mouth (#186). The junction cell itself is counted in neither reach: it still holds the bed
    /// from above the junction (or part of the mixed load), so the reach below starts at the first cell below it that deposits
    /// anything, wherever the mixed load first lands (owner decision 2026-12-12, L17; a confluence that scours its own hole waits
    /// the same way, #186).
    /// Fining is still required within every reach between inflows and from each junction to the mouth. Deposits thinner than
    /// <paramref name="minShare"/> of the channel's thickest are ignored (see <see cref="SedimentSettings.minDepositShare"/>), and
    /// <paramref name="gapCells"/> or more such cells in a row end the reach (see <see cref="SedimentSettings.depositGapCells"/>). Returns the worst climb
    /// of the running mean over all reaches (0 for a river that only fines), or NaN when fewer than two cells deposited
    /// anything and there is nothing to measure. Compared against <see cref="SedimentSettings.coarsenTolerance"/> by the
    /// DevTools invariant 9.
    /// </summary>
    public static float WorstDownstreamCoarsening(List<int> cellsDownstream, float[] grain, float[] deposit, bool[] inflow = null)
    {
        int ignored;
        return WorstDownstreamCoarsening(cellsDownstream, grain, deposit, inflow, out ignored);
    }

    /// <summary>
    /// <see cref="WorstDownstreamCoarsening(List{int},float[],float[],bool[])"/> (the same single definition of the rule) also
    /// reporting where the worst climb peaks: the index in <paramref name="cellsDownstream"/> of the cell whose running mean
    /// stands highest above the lowest mean passed (-1 if nothing climbs). The DevTools invariant 9 line uses it to say whether
    /// a flagged climb sits at the channel's mouth or mid-channel (#186 diagnosis).
    /// </summary>
    public static float WorstDownstreamCoarsening(List<int> cellsDownstream, float[] grain, float[] deposit, bool[] inflow, out int worstAt,
        float minShare = 0f, int gapCells = 0) =>
        WorstDownstreamCoarsening(cellsDownstream, grain, deposit, inflow, out worstAt, out _, out _, minShare, gapCells);

    /// <summary>
    /// The same rule, also reporting for the diagnosis where the reach with the worst climb starts (<paramref name="reachStart"/>, an
    /// index in the walk, -1 if nothing climbs) and the thickness (m) below which a deposit is ignored (<paramref name="cutOff"/>).
    /// </summary>
    public static float WorstDownstreamCoarsening(List<int> cellsDownstream, float[] grain, float[] deposit, bool[] inflow, out int worstAt,
        out int reachStart, out float cutOff, float minShare, int gapCells)
    {
        int firstOfReach = -1;
        reachStart = -1;
        float sum = 0f, lowest = float.MaxValue, worst = 0f, thickest = 0f;
        int skipped = 0;
        // A deposit of a few centimetres beside one of several metres is the thin edge where the flow picks up or drops its load, not
        // a bed whose grain says anything about sorting. With minShare the walk ignores cells that lay less than that share of the
        // channel's thickest deposit (#186; measured on f1 ch131: a 5 cm cell of fines starts the running mean 0.27 below the 3 m
        // gravel bar after it).
        if (minShare > 0f)
            foreach (int cell in cellsDownstream)
                thickest = Mathf.Max(thickest, deposit[cell]);
        cutOff = minShare * thickest;
        int seen = 0, reach = 0, at = -1, i = -1;
        bool pendingReset = false;
        foreach (int c in cellsDownstream)
        {
            i++;
            if (inflow != null && inflow[c])
            {
                // The junction cell is where the two loads meet: it still holds the bed from above the junction, or part of the
                // mixed load, so it belongs to neither reach. The reach below starts at the first cell below it that deposits
                // (owner decision 2026-12-12, L17); a junction that scours waits the same way.
                if (reach > 0)
                    pendingReset = true;
                continue;
            }
            if (deposit[c] <= 0f || deposit[c] < minShare * thickest)
            {
                skipped++;
                continue;
            }
            // A stretch of gapCells or more cells with no deposit to speak of ends the depositional reach: the bar after it is a
            // new one, measured on its own, like the reach below a junction (sorting is a property of a continuous reach, #186).
            if (gapCells > 0 && skipped >= gapCells && reach > 0)
                pendingReset = true;
            skipped = 0;
            if (pendingReset)
            {
                // A new source: the reach below the junction is measured on its own, from the mixed load where it first lands (#186).
                sum = 0f;
                reach = 0;
                lowest = float.MaxValue;
                pendingReset = false;
            }
            if (reach == 0)
                firstOfReach = i;
            sum += grain[c];
            seen++;
            reach++;
            float mean = sum / reach;
            lowest = Mathf.Min(lowest, mean);
            if (mean - lowest > worst)
            {
                worst = mean - lowest;
                at = i;
                reachStart = firstOfReach;
            }
        }
        worstAt = at;
        return seen < 2 ? float.NaN : worst;
    }

    /// <summary>
    /// Trial beside invariant 9 (owner 2026-12-18; reported, not a pass/fail gate): the same walk, the same running mean, the
    /// same reaches and the same thin-deposit and gap rules as <see cref="WorstDownstreamCoarsening(List{int},float[],float[],bool[],out int,out int,out float,float,int)"/>,
    /// but a climb only counts against water that was at least as strong. What a river lays at a cell follows the water's pull
    /// on the bed there, not the distance from the source: where the water speeds up it carries the fines through and leaves
    /// coarser material, which is correct sorting. So the running mean at a cell is compared with the lowest running mean among
    /// the earlier cells of its reach whose water was no weaker (<paramref name="strength"/>, the speed the sediment walk's
    /// competence law reads, <see cref="GrainLoads.Speed"/>): coarser under weaker or equal water is the fault. Cells without a
    /// strength (NaN: not walked by the sediment budget) are left out. <paramref name="inflow"/> should also mark the cells
    /// the walk itself hands a second load to (<see cref="GrainLoads.Donors"/> above 1), a new source the plan's tributaries miss.
    /// Returns the worst such climb, or NaN when fewer than two cells are measured.
    /// </summary>
    public static float WorstCoarseningUnderWeakerWater(List<int> cellsDownstream, float[] grain, float[] deposit, bool[] inflow, float[] strength,
        out int worstAt, float minShare, int gapCells)
    {
        float sum = 0f, worst = 0f, thickest = 0f;
        int skipped = 0, seen = 0, reach = 0, at = -1, i = -1;
        bool pendingReset = false;
        // The reach so far: each measured cell's running mean and the strength of its water.
        var means = new List<float>();
        var pulls = new List<float>();
        if (minShare > 0f)
            foreach (int cell in cellsDownstream)
                thickest = Mathf.Max(thickest, deposit[cell]);
        foreach (int c in cellsDownstream)
        {
            i++;
            if (inflow != null && inflow[c])
            {
                if (reach > 0)
                    pendingReset = true;
                continue;
            }
            if (deposit[c] <= 0f || deposit[c] < minShare * thickest)
            {
                skipped++;
                continue;
            }
            if (float.IsNaN(strength[c]))
                continue;
            if (gapCells > 0 && skipped >= gapCells && reach > 0)
                pendingReset = true;
            skipped = 0;
            if (pendingReset)
            {
                sum = 0f;
                reach = 0;
                means.Clear();
                pulls.Clear();
                pendingReset = false;
            }
            sum += grain[c];
            seen++;
            reach++;
            float mean = sum / reach;
            for (int j = 0; j < means.Count; j++)
            {
                if (pulls[j] >= strength[c] && mean - means[j] > worst)
                {
                    worst = mean - means[j];
                    at = i;
                }
            }
            means.Add(mean);
            pulls.Add(strength[c]);
        }
        worstAt = at;
        return seen < 2 ? float.NaN : worst;
    }
}

public static partial class Sediment
{
    /// <summary>
    /// <see cref="Deposits"/> with the load carried per grain class (S3a-S3c). Same walk, same capacity, same junction zones and
    /// splits; the load is a vector, the capacity is shared among the classes the water can move, and each class settles at its own
    /// rate. <paramref name="deposit"/> is the sum over the classes and <paramref name="depositGrain"/> the mean grain index of a
    /// cell's deposit, so every consumer of the lumped result still works; <paramref name="grains"/> keeps the per-class deposits.
    /// </summary>
    private static void DepositsByClass(List<int> cells, int[] receiver, float[] discharge, float dischargeScale, float[] filled,
        float[] inflow, float[] rockStrength, bool[] baseLevel, int sizeX, SedimentSettings p,
        out float[] deposit, out float[] depositGrain, out float total, out float atBase, out float eroded, out float exits, float[] gouged,
        bool[] sand, ConfluenceZones zones, int[] secondary, float[] secondaryShare, GrainLoads grains, System.Func<float, float> realWater,
        System.Func<float, float> gradedSlope)
    {
        int n = filled.Length, k = grains.Count;
        grains.MouthSpeed = new float[n];
        grains.MouthDepth = new float[n];
        grains.MouthFlow = new float[n];
        var load = new float[k][];
        grains.Deposit = new float[k][];
        for (int i = 0; i < k; i++)
        {
            load[i] = new float[n];
            grains.Deposit[i] = new float[n];
        }
        grains.Supplied = new float[k];
        grains.Deposited = new float[k];
        grains.Exits = new float[k];
        grains.SuppliedByBed = grains.SuppliedByLooseSand = grains.SuppliedByGouging = grains.SuppliedByEntry = 0f;
        var walked = new bool[n];
        // Measurement only (#186 grain order 4): what the walk saw at each cell, for the invariant 9 diagnosis table.
        grains.Walked = walked;
        grains.Slope = new float[n];
        grains.PickedUp = new float[n];
        grains.CarriedIn = new float[n];
        grains.Donors = new int[n];
        // What the drop rule saw at each cell, so the bypass in Spread can offer its load to the same capacity (L14b review).
        grains.DropCapacity = new float[n];
        grains.DropSlowShare = new float[n];
        grains.DropSlowCap = new float[n];
        grains.DropStep = new float[n];
        grains.DropStill = new bool[n];
        grains.DropThreshold = new bool[n];
        grains.DropLoad = new float[k][];
        // Measurement only (issue 379): each cell's books per class, for the sediment checks.
        grains.Added = new float[k][];
        grains.Onward = new float[k][];
        grains.OnwardSecond = new float[k][];
        grains.WalkReceiver = receiver;
        for (int i = 0; i < k; i++)
        {
            grains.DropLoad[i] = new float[n];
            grains.Added[i] = new float[n];
            grains.Onward[i] = new float[n];
            grains.OnwardSecond[i] = new float[n];
        }
        grains.WalkSecondary = secondary;
        grains.WalkSecondaryShare = secondaryShare;
        deposit = new float[n];
        depositGrain = new float[n];
        total = 0f;
        atBase = 0f;
        eroded = 0f;
        exits = 0f;
        if (grains.FloodsAt(-1))
            grains.PrepareFloods(cells, receiver, filled, baseLevel, sizeX);
        var avail = new float[k];
        var drop = new float[k];
        var excess = new float[k];
        var slowLoad = new float[k];
        var fastLoad = new float[k];
        var excessSlow = new float[k];
        var mix = new float[k];
        var entryMix = new float[k];
        var entryLoad = new float[k];
        // L19: loose beach sand keeps its grain when the flow takes it up (all sand class, not the bedrock's mix).
        var beachMix = new float[k];
        grains.BeachMix(beachMix);
        // Threshold of motion (owner 2026-12-10): per class, the excess-shear factor of the bed stress here, at the entry and on
        // the two sides below a junction; and the per-class supply when the threshold is on.
        var motion = new float[k];
        var entryMotion = new float[k];
        var motionSlow = new float[k];
        var motionFast = new float[k];
        var addedByClass = new float[k];
        var wanted = new float[k]; // what the bed would give up of each size in exchange for what settles
        // Overbank floods (we-8): the network's own cells are channel, not floodplain.
        System.Array.Clear(grains.Overbanked, 0, grains.Overbanked.Length);
        grains.Overbank = null;
        bool[] network = null;
        var flood = new float[k];
        if (grains.FloodsAt(-1))
        {
            grains.Overbank = new float[k][];
            for (int i = 0; i < k; i++)
                grains.Overbank[i] = new float[n];
            network = new bool[n];
            foreach (int c in cells)
                network[c] = true;
        }
        foreach (int c in cells)
        {
            walked[c] = true;
            float q = discharge[c] * dischargeScale;
            // The water the real river carries through the channel's drawn width (issue 388): the flow that carries and
            // supplies sediment is the real river's, per cell of width, at every landscape scale.
            float water = realWater != null ? realWater(q) : q;
            float slope = Hydraulics.ReachSlope(c, receiver, filled, sizeX);
            bool still = baseLevel != null && baseLevel[c];
            float capacity = still ? 0f : grains.Capacity(c, water);
            float rock = rockStrength != null ? rockStrength[c] : 0.5f;
            float loadHere = 0f;
            // What it carries that takes up its capacity: all but the mud the water holds up.
            float heldAgainst = 0f;
            for (int i = 0; i < k; i++)
            {
                loadHere += load[i][c];
                heldAgainst += load[i][c] * (1f - grains.Washed(i, grains.Speed[c], grains.Depth[c]));
            }
            float entry = 0f, entrySlope = 0f, entryMud = -1f;
            if (inflow[c] > 0f && !still)
            {
                // The land upstream loaded the river on its own slope: how this map's ground falls says nothing about how much it brings
                // (issue 422). For a world river that land is the tile it comes from (owner 2026-12-31).
                if (gradedSlope == null)
                    throw new System.ArgumentNullException(nameof(gradedSlope), "water enters the map: its load needs the river's graded slope");
                float entering = inflow[c] * dischargeScale;
                entrySlope = grains.EntrySlope(c, gradedSlope(entering));
                float brings = realWater != null ? realWater(entering) : entering;
                entry = p.entryGrade * grains.CapacityOnSlope(c, brings, entrySlope);
                entryMud = grains.EntryMud(c, brings);
            }
            float grainSupply = Principles.SedimentTransport.SupplyGrainFloat(slope, p.coarseSlope, rock, 1e-4f);
            grains.Mix(grainSupply, mix);
            // S3c: without the threshold of motion a river entering the map brings the classes its speed can carry.
            bool threshold = p.motionThreshold && !still;
            float mudHeld = 0f, entryCounts = 0f;
            for (int i = 0; i < k; i++)
                mudHeld += mix[i] * grains.Washed(i, grains.Speed[c], grains.Depth[c]);
            if (entry > 0f)
            {
                // The sizes of the land upstream; of the ground here for the small streams of this tile's own country.
                float entryGrain = grains.Upstream?[c] is { } from
                    ? Principles.SedimentTransport.SupplyGrainFloat(from.LandSlope, p.coarseSlope, from.Rock, 1e-4f) : grainSupply;
                if (threshold)
                    grains.Mix(entryGrain, entryMix);
                else
                    grains.EntryMix(entryGrain, grains.Speed[c], entryMix);
                grains.EntryLoad(entry, entryMud, entryMix, entryLoad);
                entry = 0f;
                for (int i = 0; i < k; i++)
                {
                    entry += entryLoad[i];
                    entryCounts += entryLoad[i] * (1f - grains.Washed(i, grains.Speed[c], grains.Depth[c]));
                }
            }
            float gougedHere = gouged != null ? gouged[c] : 0f;
            // The bed gives up sediment only to water with room for more: none where what it already carries here (the load that
            // arrived, what the river brought in, ground the impact cut loose) fills its capacity (P7, issue 422).
            float clearWaterPickup = Principles.SedimentTransport.PickupFloat(p.erosionPerPower, rock, capacity);
            float erosion = clearWaterPickup
                * Principles.SedimentTransport.SparePickupShareFloat(heldAgainst + entryCounts + gougedHere * (1f - mudHeld), capacity);
            float supply = erosion + entry + gougedHere;
            // Loose sand is limited only by transport: the flow takes up as much as it can carry (the same rule, on the total). The
            // top-up is kept apart so the threshold of motion can act on it (it is loose, but Shields is the criterion for loose grains).
            float sandTopUp = 0f;
            if (sand != null && sand[c] && !still)
            {
                sandTopUp = Mathf.Max(0f, capacity - heldAgainst - entryCounts - (erosion + gougedHere) * (1f - mudHeld));
                supply += sandTopUp;
            }
            // Threshold of motion: the bed, the banks and loose sand give up only the classes the bed stress here can move (excess
            // shear, 1 - tau_c / tau; Shields is the criterion for loose, non-cohesive grains, so loose sand is no exception), and a
            // graded river entering the map carries only what its stress on its own graded slope can move (its plain mix times the factor:
            // the factor is its one threshold, so the speed logistic of EntryMix is not applied as well). Only the ground the impact
            // gouged joins with the plain mix: the impact, not the flow, broke it loose. Loose beach sand joins as sand (L19: a grain
            // keeps its size when it is picked up). With the threshold off the supply is split as before, except that a beach top-up
            // is booked as sand there too. Each part is added on its own (no subtraction), so a cell with nothing gouged adds exactly
            // nothing.
            if (threshold)
            {
                grains.MotionFactors(GrainLoads.BedStress(grains.Depth[c], slope), motion);
                if (entry > 0f)
                    grains.MotionFactors(GrainLoads.BedStress(grains.DepthUpstream(c, entrySlope), entrySlope), entryMotion);
                float sum = 0f;
                for (int i = 0; i < k; i++)
                {
                    addedByClass[i] = gougedHere * mix[i] + erosion * mix[i] * motion[i] + sandTopUp * beachMix[i] * motion[i]
                                      + (entry > 0f ? entryLoad[i] * entryMotion[i] : 0f);
                    sum += addedByClass[i];
                    // Measurement only: the supply by source.
                    grains.SuppliedByBed += erosion * mix[i] * motion[i];
                    grains.SuppliedByLooseSand += sandTopUp * beachMix[i] * motion[i];
                    grains.SuppliedByEntry += entry > 0f ? entryLoad[i] * entryMotion[i] : 0f;
                }
                grains.SuppliedByGouging += gougedHere;
                supply = sum;
            }
            else
            {
                grains.SuppliedByBed += erosion;
                grains.SuppliedByLooseSand += sandTopUp;
                grains.SuppliedByGouging += gougedHere;
                grains.SuppliedByEntry += entry;
            }
            grains.Slope[c] = slope;
            grains.CarriedIn[c] = loadHere;
            for (int i = 0; i < k; i++)
            {
                // Without the threshold: on a beach the top-up with the beach's grain, the entry by competence and the bed and gouged
                // ground with the supply's mix, each part on its own (no subtraction, so no rounding below zero); off a beach exactly
                // the old split.
                float added = threshold ? addedByClass[i]
                    : (erosion + gougedHere) * mix[i] + sandTopUp * beachMix[i] + (entry > 0f ? entryLoad[i] : 0f);
                avail[i] = load[i][c] + added;
                grains.Supplied[i] += added;
                grains.Added[i][c] = added;
            }
            float u = grains.Speed[c], d = grains.Depth[c];
            int r = receiver[c];
            float dx = r >= 0 ? Hydraulics.StepLength(c, r, sizeX) : 1f;
            float a = zones != null && !still ? zones.SlowShare[c] : 0f;
            float slowCap = a > 0f ? (zones.SlowCapacityAt != null ? zones.SlowCapacityAt[c] : zones.SlowCapacity) : 0f;
            // Where the flow drops part of its load, the bed gives up as much of the sizes the flow still has room for (a stream full of
            // gravel drops gravel and lifts sand): what would settle is found first, then the exchanged grains join the load.
            if (!still && clearWaterPickup > 0f)
            {
                grains.DropAt(c, avail, capacity, a, slowCap, dx, slope, still, threshold, drop);
                float settling = 0f, wantedAll = 0f;
                for (int i = 0; i < k; i++)
                {
                    settling += drop[i];
                    float gives = mix[i] * (threshold ? motion[i] : 1f);
                    float room = Principles.SedimentTransport.SparePickupShareFloat(avail[i], mix[i] * capacity);
                    wanted[i] = Mathf.Max(0f, clearWaterPickup * gives * room - erosion * gives);
                    wantedAll += wanted[i];
                }
                for (int i = 0; i < k; i++)
                {
                    float lifted = Principles.SedimentTransport.BedExchangeFloat(wanted[i], wantedAll, settling);
                    avail[i] += lifted;
                    supply += lifted;
                    grains.SuppliedByBed += lifted;
                    grains.Supplied[i] += lifted;
                    grains.Added[i][c] += lifted;
                }
            }
            eroded += supply;
            grains.PickedUp[c] = supply;
            // The drop rule (GrainLoads.DropAt, the one definition the bypass in Spread reuses): the excess over each class's share
            // of the capacity settles by 1 - exp(-dx / ell); below a junction each side at its own speed; at base level all of it.
            grains.DropAt(c, avail, capacity, a, slowCap, dx, slope, still, threshold, drop);
            grains.DropCapacity[c] = capacity;
            grains.DropSlowShare[c] = a;
            grains.DropSlowCap[c] = slowCap;
            grains.DropStep[c] = dx;
            grains.DropStill[c] = still;
            grains.DropThreshold[c] = threshold;
            for (int i = 0; i < k; i++)
                grains.DropLoad[i][c] = avail[i];
            float dropped = 0f, indexSum = 0f;
            for (int i = 0; i < k; i++)
            {
                if (drop[i] <= 0f)
                    continue;
                grains.Deposit[i][c] = drop[i];
                grains.Deposited[i] += drop[i];
                dropped += drop[i];
                indexSum += drop[i] * p.grains[i].index;
            }
            if (dropped > 0f)
            {
                deposit[c] = dropped;
                depositGrain[c] = Mathf.Clamp01(indexSum / dropped);
                total += dropped;
                if (still)
                    atBase += dropped;
            }
            // Overbank floods (we-8, WATER-ENERGY.md section 7): of each grain passing on in suspension, floods leave floodShare x
            // (1 - exp(-w A / Q)) on this cell's floodplain (#447: sand by the same law as mud). A is the ground of this one step the
            // grain settles over (both banks, thinning as the grain settles, FloodPlains); Q is the full river's water through its drawn width in m^3/s (the walk's discharge is the
            // model's relative discharge, about four thousand times m^3/s, which the settling law cannot take). Ground
            // up to the height the floods build to is flooded, the same surface the spread lays on.
            System.Array.Clear(flood, 0, k);
            if (network != null && !still && grains.FloodsAt(c))
            {
                grains.Plains.Carries(c, i => avail[i]);
                for (int i = 0; i < k; i++)
                {
                    float passing = (avail[i] - drop[i]) * grains.Plains.Suspended(c, i);
                    if (passing <= 0f)
                        continue;
                    // The ground the floods still top is the ground the spread lays the grain on.
                    float area = grains.FloodedArea(c, i, filled[c], network, baseLevel);
                    flood[i] = passing * GrainLoads.OverbankShare(p.floodShare, p.grains[i].FallSpeed, area, grains.Plains.Water(c));
                    grains.Overbank[i][c] = flood[i];
                    grains.Overbanked[i] += flood[i];
                }
            }
            // The second way takes its share of every class, unless routing changed after the split and it was already walked
            // (then the load stays on the main way, so none is lost).
            int second = secondary != null ? secondary[c] : -1;
            bool toSecond = second >= 0 && !walked[second];
            if (r >= 0)
                grains.Donors[r]++;
            if (toSecond)
                grains.Donors[second]++;
            // Remember how fast the river arrives at each still-water cell it feeds (the jet marches from this).
            if (!still && baseLevel != null)
            {
                if (r >= 0 && baseLevel[r] && q > grains.MouthFlow[r])
                {
                    grains.MouthFlow[r] = q;
                    grains.MouthSpeed[r] = grains.Speed[c];
                    grains.MouthDepth[r] = grains.Depth[c];
                }
                float secondQ = toSecond ? q * secondaryShare[c] : 0f; // only this share flows down the second way
                if (toSecond && baseLevel[second] && secondQ > grains.MouthFlow[second])
                {
                    grains.MouthFlow[second] = secondQ;
                    grains.MouthSpeed[second] = grains.Speed[c];
                    grains.MouthDepth[second] = grains.Depth[c];
                }
            }
            for (int i = 0; i < k; i++)
            {
                float carried = avail[i] - drop[i] - flood[i];
                if (toSecond)
                {
                    float split = carried * secondaryShare[c];
                    load[i][second] += split;
                    carried -= split;
                    grains.OnwardSecond[i][c] = split;
                }
                grains.Onward[i][c] = carried;
                if (r >= 0)
                    load[i][r] += carried;
                else
                {
                    exits += carried;
                    grains.Exits[i] += carried;
                }
            }
        }
    }
}
