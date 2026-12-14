using System;
using System.Collections.Generic;

namespace LivingLandscapes.Geology;

/// <summary>
/// The sea of the erosion model as it fills (DELTA-MODEL-PLAN.md sections 2 and 4, step D3). Every sea cell keeps height 0 and stays an
/// outlet, so the model never sees a closed basin; its real floor is kept apart in <see cref="Bed"/> (metres relative to sea level, below
/// 0), and rises when the sea keeps river sediment. A cell whose bed reaches the promotion height becomes land, once, never again sea
/// (<see cref="Promote"/>). Game-free: tested alone.
/// </summary>
public sealed class SeaState
{
    public readonly int Gx, Gz;

    /// <summary>True where the cell is sea (a base level at 0). Only <see cref="Promote"/> turns a cell false.</summary>
    public readonly bool[] Sea;

    /// <summary>Sea floor in metres relative to sea level (negative); the bed of a promoted cell stays as it was when it became land.</summary>
    public readonly float[] Bed;

    /// <summary>Cells that began as land (never sea) or were promoted: not part of the sea.</summary>
    public int Promoted { get; private set; }

    /// <summary>Counts promotions, so a reader that caches something about the land (its regions) knows when to look again.</summary>
    public int Version { get; private set; }

    /// <summary>Sea cells at the start (the shore the model was given).</summary>
    public readonly int Initial;

    public SeaState(int gx, int gz, float[] depthMetres)
    {
        Gx = gx;
        Gz = gz;
        Sea = new bool[gx * gz];
        Bed = new float[gx * gz];
        for (int i = 0; i < Sea.Length; i++)
        {
            if (depthMetres[i] > 0f)
            {
                Sea[i] = true;
                Bed[i] = -depthMetres[i];
                Initial++;
            }
        }
    }

    public bool IsRegionEdge(int cell)
    {
        int x = cell % Gx, z = cell / Gx;
        return x == 0 || z == 0 || x == Gx - 1 || z == Gz - 1;
    }

    /// <summary>
    /// Turns a sea cell into land, once. Refused (false) for a cell that is not sea (already land or promoted), on the region's edge (a sea
    /// outlet must always remain) or <paramref name="keep"/> (the river's exit).
    /// </summary>
    public bool Promote(int cell, int keep = -1)
    {
        if (!Sea[cell] || cell == keep || IsRegionEdge(cell))
            return false;
        Sea[cell] = false;
        Promoted++;
        Version++;
        return true;
    }

    /// <summary>
    /// Turns into land the sea cells that were joined to the open sea (<paramref name="openBefore"/>, from <see cref="SeaExit.OpenSea"/>) and
    /// no longer are: new land cut them off. The region edge is always open; <paramref name="keep"/> (the river's exit, which <see cref="SeaExit.Extend"/> carries on over the new land) stays. Returns how many.
    /// </summary>
    public int ReleaseEnclosed(bool[] openBefore, int keep = -1)
    {
        bool[] open = SeaExit.OpenSea(this);
        int released = 0;
        for (int i = 0; i < Sea.Length; i++)
        {
            if (Sea[i] && openBefore[i] && !open[i] && i != keep)
            {
                Sea[i] = false;
                released++;
            }
        }
        if (released > 0)
        {
            Promoted += released;
            Version++;
        }
        return released;
    }
}

/// <summary>What one pass of the sea fill did, in the erosion model's height units (the units of the load the model hands over).</summary>
public sealed class SeaPassResult
{
    /// <summary>delivered = Retained + RemovedByWaves + Washload + NoRoom. Washload: what the settling law leaves suspended past the jet's reach.</summary>
    public double Delivered, Retained, RemovedByWaves, Washload, NoRoom;
    /// <summary>What the pass delivered, in metres of sea floor summed over cells (delivered x scale); 0 with no scale.</summary>
    public double Metres;

    // The biggest mouth's terms of the chain, for the report: load it delivers (metres summed over cells), the waves' capacity at its width
    // (same unit), their ratio R = Q_s / Q_w, what it kept (metres), the cells its jet raised, and the mean rise of those cells.
    public double MainQs, MainQw, MainR, MainRetainedMetres, MainRaisedCells, MainThickness;

    // The biggest mouth's jet, for the report (layer 21, the settling law): its speed at the mouth (m/s, Manning from its depth and the
    // drop behind it), its mouth depth (m), the grain index of its load, the share of its load that settles within the reach (the rest is
    // washload), the mean distance from the mouth (map cells) at which that settling part comes down, and the reach (map cells).
    public double MainSpeed, MainDepth, MainGrain, MainSettlingShare, MainSettleDistance, MainReach;
    public int PromotedCells;
    /// <summary>Sea cells the promoted land cut off from the open sea in this pass; they became land (see <see cref="SeaState.ReleaseEnclosed"/>).</summary>
    public int EnclosedCells;
    /// <summary>The cells turned into land by this pass, in the order they were promoted.</summary>
    public readonly List<int> Cells = new List<int>();
}

/// <summary>
/// The sea keeps part of what the model's rivers deliver to it during the stillstand window (rule R26) and lays it on the sea floor with the
/// jet kernel (rules E4 to E6 of the plan); cells it fills to the promotion height become land. The loop over the mouths and the metre
/// conversion live here so a test can run them without the game.
/// </summary>
public static class SeaFillPass
{
    /// <summary>Mouth depth (metres) = this x sqrt(width in map cells): hydraulic geometry fitted to the mouths D1 measured (width 9.7 cells, depth 1.0 m; 25.8 and 1.9; 4.4 and 1.0).</summary>
    public const float MouthDepthPerRootWidth = 0.35f;

    /// <summary>Least mouth depth (metres): a creek's bar still rises above the water.</summary>
    public const float MinMouthDepth = 0.15f;

    /// <summary>The ceiling of a new land cell is never below this share of the least mouth depth (a bar still rises above the water).</summary>
    public const float MinCeilingShare = 0.5f;

    /// <summary>The settings a pass reads (game-free copy of what <c>GeologyGenerationExtension</c> holds).</summary>
    public struct Settings
    {
        public double WaveShare;              // E / E_ref = 1/R: wave capacity of the main mouth as a share of its delivered load (R3 to 5 sheltered, below 1 open)
        public float SpreadRate;              // the jet's half-width grows by this per cell along its axis (the map-drawing step's jetSpreadRate)
        public float MapCellsPerModelCell;
        public float MetresPerModelCell;       // one model cell in metres: the jet's step length in the bed-drag law and the run of the mouth's slope
        public float ManningN;                 // bed roughness of the mouth and the jet (the map-drawing step's Manning n)
        public SedimentSettings Sediment;      // the grain table and the settling-length floors the map-drawing step uses (null: the defaults)
        public float ReferenceWidthModelCells; // width of the largest mouth, model cells
        public int KeepExit;                   // the river's exit cell, never promoted
        public float WindowMinX, WindowMinZ, WindowMaxX, WindowMaxZ; // the map window on the model grid (model cells); a lobe keeps a margin of open sea inside it
        public float WindowMargin;             // model cells
        public float MaxReach;                 // the jet never reaches farther than this from the mouth (model cells; a rule tracked in #311); what would settle farther is washload
        public float ReferenceRiverWidthMapCells; // map width of the reference river (the Large class): a river of this width has discharge weight 1
        public float MetresPerReferenceRiver;  // ONE constant for every map: metres of sea floor (summed over cells) a reference river (the Large class) delivers to its mouth in one pass
    }

    /// <summary>The Nth axis for a sea outlet cell: the way its biggest donor drains into it (null where nothing drains into it).</summary>
    public static bool Axis(int cell, int[] receiver, float[] area, int gx, int gz, out float ax, out float az, out int donor)
    {
        ax = az = 0f;
        donor = -1;
        int cx = cell % gx, cz = cell / gx, best = -1;
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if ((dx == 0 && dz == 0) || x < 0 || z < 0 || x >= gx || z >= gz)
                    continue;
                int n = z * gx + x;
                if (receiver[n] == cell && (best < 0 || area[n] > area[best]))
                    best = n;
            }
        }
        if (best < 0)
            return false;
        float vx = cx - best % gx, vz = cz - best / gx, len = (float)Math.Sqrt(vx * vx + vz * vz);
        ax = vx / len;
        az = vz / len;
        donor = best;
        return true;
    }

    /// <summary>
    /// How far the jet reaches (model cells): the modelled region at most, never beyond the cap and the margin that keep a lobe inside
    /// the map (rules tracked in #311). What would settle farther leaves suspended (washload).
    /// </summary>
    private static float Reach(Settings s, int cell, float ax, float az, int gx, int gz)
    {
        float reach = Math.Max(gx, gz);
        if (s.MaxReach > 0f)
            reach = Math.Min(reach, s.MaxReach);
        if (s.WindowMaxX > s.WindowMinX)
        {
            // Along the axis to the map window's edge, less a margin: the sea the river ends in stays on the map.
            float x = cell % gx, z = cell / gx, toEdge = float.MaxValue;
            if (ax > 1e-4f) toEdge = Math.Min(toEdge, (s.WindowMaxX - x) / ax);
            else if (ax < -1e-4f) toEdge = Math.Min(toEdge, (s.WindowMinX - x) / ax);
            if (az > 1e-4f) toEdge = Math.Min(toEdge, (s.WindowMaxZ - z) / az);
            else if (az < -1e-4f) toEdge = Math.Min(toEdge, (s.WindowMinZ - z) / az);
            reach = Math.Min(reach, Math.Max(1f, toEdge - s.WindowMargin));
        }
        return reach;
    }

    /// <summary>
    /// The discharge of the main mouth against the reference river's: hydraulic geometry gives width ~ sqrt(discharge), so the ratio is (width /
    /// reference width) squared. 0 when a width is missing. Note (issue #274, layer 20): the erosion model's own inflow follows each world
    /// river's flow (its old floor of 8 x the region's cells set the inflow on none of the logged maps, and is gone), so this width-class
    /// weight and <see cref="Scale"/> (70 m per pass, R24 in this code, not the register's R24) replace a load that already carries the
    /// river's size. They are rules without a law; removing them waits for the owner's decision on the units of that load (one worldwide
    /// factor turning the model's load into metres of sea floor, and how much time one pass stands for).
    /// </summary>
    public static double DischargeWeight(Settings s)
    {
        if (!(s.ReferenceRiverWidthMapCells > 0f) || !(s.ReferenceWidthModelCells > 0f) || !(s.MapCellsPerModelCell > 0f))
            return 0.0;
        // P3 inverted: discharge from width. The width ratio is formed in float as before, so the result is unchanged (#262).
        return Principles.HydraulicGeometry.DischargeForWidth(
            s.ReferenceWidthModelCells * s.MapCellsPerModelCell / s.ReferenceRiverWidthMapCells, widthPerSqrtDischarge: 1.0);
    }

    /// <summary>
    /// Metres of sea floor (summed over cells) per unit of the model's load this pass: the biggest mouth delivers
    /// <see cref="Settings.MetresPerReferenceRiver"/> times its discharge weight, every other mouth its share of the biggest's load. The model's load
    /// itself has no defined physical size yet (no worldwide load-to-metres factor and no time per pass, issue #274; it spans about seven
    /// orders of magnitude between the logged maps), so only its proportions between mouths are used. 0 when anything is missing or not a finite positive number (no scale: every load is booked as
    /// noRoom, never lost and never NaN).
    /// </summary>
    public static double Scale(Settings s, double mainLoad)
    {
        double weight = DischargeWeight(s);
        if (!(mainLoad > 0.0) || double.IsInfinity(mainLoad) || !(s.MetresPerReferenceRiver > 0f) || float.IsInfinity(s.MetresPerReferenceRiver)
            || !(weight > 0.0) || double.IsInfinity(weight))
            return 0.0;
        return s.MetresPerReferenceRiver * weight / mainLoad;
    }

    /// <summary>
    /// One pass: every sea outlet cell holding delivered load hands it (x the supply scale) to <see cref="SeaFill.Apply"/>
    /// along its own jet; the cells filled to the promotion height (the mouth's depth) become land with the height their bed reached.
    /// <paramref name="landHeight"/> receives that height (model units) for each promoted cell. Cells are visited in index order (deterministic).
    /// <paramref name="deliveredGrain"/> is the grain index (the grain table's scale) of the load each cell delivers; null: every load is the
    /// reference grain (sand). Each grain class settles along the jet over its own settling length (layer 21, P27).
    /// </summary>
    public static SeaPassResult Run(SeaState sea, float[] delivered, bool[] outlet, int[] receiver, float[] area, float[] height, float metresPerHeight,
        Settings s, float[] landHeight, float[] deliveredGrain = null)
    {
        var result = new SeaPassResult();
        int n = sea.Sea.Length;
        bool[] openBefore = SeaExit.OpenSea(sea);
        var kernel = new List<(int cell, float weight, float d)>();
        var ground = new float[n];
        for (int i = 0; i < n; i++)
            ground[i] = sea.Sea[i] ? sea.Bed[i] : float.PositiveInfinity;
        float reference = 0f;
        double mainLoad = 0.0; // the biggest mouth's delivered load this pass, in metres: the wave capacity is set against it, so both share one unit
        for (int c = 0; c < n; c++)
        {
            if (delivered[c] > 0f && sea.Sea[c])
            {
                reference = Math.Max(reference, area[c]);
                mainLoad = Math.Max(mainLoad, (double)delivered[c]);
            }
        }
        // Capacity per model cell of front: the main mouth (width = the reference width) has Q_w = WaveShare x its own load, so R = Q_s/Q_w = 1/WaveShare there.
        double scale = Scale(s, mainLoad);
        if (scale <= 0.0)
        {
            // No scale: nothing can be laid, so every load that reached the sea is booked as noRoom (the ledger still closes).
            for (int c = 0; c < n; c++)
            {
                if (delivered[c] > 0f && sea.Sea[c])
                {
                    result.Delivered += delivered[c];
                    result.NoRoom += delivered[c];
                }
            }
            return result;
        }
        // The grain classes the map-drawing step uses: their fall speeds and the floors of the settling length.
        var grains = new GrainLoads(s.Sediment ?? new SedimentSettings(), null, null) { ManningN = s.ManningN };
        int classes = grains.Count;
        var shares = new float[classes];
        float referenceGrain = grains.P.grains[grains.SandClass].index;
        // Map cells per model cell: the settling length is in map cells (one cell, one metre), the march in model cells.
        float mapPerModel = Math.Max(1e-6f, s.MapCellsPerModelCell);
        var jetShape = new List<(int cell, int bin, float gauss)>();
        float[] jetSpeed = null, jetHalfWidth = null, jetBinSum = null, laidClass = null, laidAll = null;
        // Wave capacity per model cell of front: ONE absolute figure for every river. The reference river (the Large class, whose mouth is
        // ReferenceRiverWidthMapCells wide) delivers MetresPerReferenceRiver, and the waves can carry WaveShare times that over its own width, so its
        // river-to-wave ratio is 1/WaveShare. A bigger river is wider by sqrt(discharge) and carries more per width, so its ratio R and its retained
        // share rise with size; a small river on the same coast keeps less. No per-map or per-hilliness factor.
        double referenceWidthModelCells = Math.Max(1.0, s.ReferenceRiverWidthMapCells / Math.Max(1e-6f, s.MapCellsPerModelCell));
        double capacityPerWidth = s.WaveShare * s.MetresPerReferenceRiver / referenceWidthModelCells;
        int mainCell = -1;
        for (int c = 0; c < n; c++)
        {
            if (delivered[c] > 0f && sea.Sea[c] && (mainCell < 0 || delivered[c] > delivered[mainCell]))
                mainCell = c;
        }
        // Which cells were sea when the pass began: a cell a neighbouring mouth fills during the pass still counts as sea for its own load.
        var seaAtStart = (bool[])sea.Sea.Clone();
        for (int c = 0; c < n; c++)
        {
            if (delivered[c] <= 0f || !seaAtStart[c])
                continue;
            double metres = delivered[c] * scale;
            result.Metres += metres;
            result.Delivered += delivered[c];
            // Width (model cells) from the drainage area against the biggest mouth's: hydraulic geometry, w ~ sqrt(Q).
            float w = Math.Max(1f, s.ReferenceWidthModelCells
                                   * (float)Principles.HydraulicGeometry.Width(area[c] / Math.Max(reference, 1f), seepLoss: 0.0, widthPerSqrtDischarge: 1.0));
            float depth = Math.Max(MinMouthDepth, MouthDepthPerRootWidth * (float)Math.Sqrt(w * s.MapCellsPerModelCell));
            if (!Axis(c, receiver, area, sea.Gx, sea.Gz, out float ax, out float az, out int donor))
            {
                result.NoRoom += delivered[c];
                continue;
            }
            // New land never stands higher than the ground behind the mouth (the land the river comes down), and never below the sea.
            float ceiling = Math.Min(depth, Math.Max(MinMouthDepth * MinCeilingShare, height[donor] * metresPerHeight));
            // The settling law (P27, layer 21): the river enters at the Manning speed of its mouth depth down the drop behind the mouth
            // (P4, at most the critical speed), the jet slows by bed drag and by spreading into the still sea, and each grain class falls
            // out over its own settling length u d / w_s at the speed the jet has there. Slower water drops the same load closer to the
            // mouth; a finer grain goes farther.
            int dxDonor = c % sea.Gx - donor % sea.Gx, dzDonor = c / sea.Gx - donor / sea.Gx;
            float run = (float)Math.Sqrt(dxDonor * dxDonor + dzDonor * dzDonor) * s.MetresPerModelCell;
            float drop = Math.Max(0f, height[donor] - height[c]) * metresPerHeight;
            float slope = run > 0f ? drop / run : 0f;
            float u0 = (float)Principles.FlowResistance.Speed(depth, slope, s.ManningN);
            float reach = Reach(s, c, ax, az, sea.Gx, sea.Gz);
            int steps = Math.Max(1, (int)reach + 1);
            if (jetSpeed == null || jetSpeed.Length < steps)
            {
                jetSpeed = new float[steps];
                jetHalfWidth = new float[steps];
                jetBinSum = new float[steps];
                laidClass = new float[steps];
                laidAll = new float[steps];
            }
            JetProfile.March(u0, depth, w, s.SpreadRate, s.ManningN, steps, jetSpeed, jetHalfWidth, s.MetresPerModelCell);
            // Where the jet can lay: the sea cells (finite ground) of each step, with their Gaussian across the axis.
            JetKernel.ProfileShape(c, ax, az, depth, ground, sea.Gx, sea.Gz, jetHalfWidth, steps, jetShape, jetBinSum);
            float grain = deliveredGrain != null ? deliveredGrain[c] : referenceGrain;
            grains.Mix(grain, shares);
            Array.Clear(laidAll, 0, steps);
            float suspended = 0f;
            for (int k = 0; k < classes; k++)
            {
                if (shares[k] <= 0f)
                    continue;
                int cls = k;
                float left = JetProfile.Settle(jetSpeed, steps, u => grains.Length(cls, u, depth) / mapPerModel, laidClass);
                for (int b = 0; b < steps; b++)
                    laidAll[b] += shares[k] * laidClass[b];
                suspended += shares[k] * left;
            }
            JetKernel.ProfileWeights(jetShape, jetBinSum, laidAll, steps, kernel, out float unlaid);
            // The part of the load that settles on sea floor within reach; the rest (still suspended at the reach, or over a step with no
            // sea cell) leaves with the sea as washload.
            double settling = Math.Max(0.0, 1.0 - suspended - unlaid);
            // Shallow cells first from the mouth: the kernel's cells are sea (finite ground) at or below the promotion height.
            float[] bedBefore = null;
            if (c == mainCell)
            {
                bedBefore = new float[kernel.Count];
                for (int k = 0; k < kernel.Count; k++)
                    bedBefore[k] = sea.Bed[kernel[k].cell];
            }
            // The delta's graded top: highest (the mouth's depth) where the river enters, falling to the least bar height at the front (the topset
            // slope), never below that. Not capped by the land behind the mouth: on a flat coast the new plain still has the mouth's depth of room.
            var tops = new float[kernel.Count];
            float minTop = MinMouthDepth * MinCeilingShare;
            for (int k = 0; k < kernel.Count; k++)
                tops[k] = Math.Max(minTop, depth * (1f - Math.Min(1f, kernel[k].d / Math.Max(1f, reach))));
            SeaFillResult r = SeaFill.Apply(sea.Bed, ceiling, kernel, metres, capacityPerWidth, w, w, 0f, tops, settling);
            if (bedBefore != null)
            {
                double rise = 0.0;
                int raised = 0;
                for (int k = 0; k < kernel.Count; k++)
                {
                    float d = sea.Bed[kernel[k].cell] - bedBefore[k];
                    if (d > 0f)
                    {
                        raised++;
                        rise += d;
                    }
                }
                double qw = capacityPerWidth * w;
                result.MainQs = metres;
                result.MainQw = qw;
                result.MainR = qw > 0.0 ? metres / qw : double.PositiveInfinity;
                result.MainRetainedMetres = r.Retained;
                result.MainRaisedCells = raised;
                result.MainThickness = raised > 0 ? rise / raised : 0.0;
                double laidSum = 0.0, laidAlong = 0.0;
                for (int b = 0; b < steps; b++)
                {
                    laidSum += laidAll[b];
                    laidAlong += laidAll[b] * b;
                }
                result.MainSpeed = u0;
                result.MainDepth = depth;
                result.MainGrain = grain;
                result.MainSettlingShare = settling;
                result.MainSettleDistance = laidSum > 0.0 ? laidAlong / laidSum * mapPerModel : 0.0;
                result.MainReach = reach * mapPerModel;
            }
            result.Retained += r.Retained / scale;
            result.RemovedByWaves += r.RemovedByWaves / scale;
            result.Washload += r.Washload / scale;
            result.NoRoom += r.NoRoom / scale;
            foreach (int cell in r.Promoted)
            {
                if (sea.Promote(cell, s.KeepExit))
                {
                    landHeight[cell] = Math.Max(0f, sea.Bed[cell]) / metresPerHeight;
                    ground[cell] = float.PositiveInfinity;
                    result.PromotedCells++;
                    result.Cells.Add(cell);
                }
            }
            // The kernel for later mouths reads the beds this one raised.
            foreach (var k in kernel)
            {
                if (sea.Sea[k.cell])
                    ground[k.cell] = sea.Bed[k.cell];
            }
        }
        // The sea's base level is one connected outlet set: sea the new land cut off from the open sea is no outlet any more. It becomes
        // ordinary low land that drains and fills like any basin (the erosion model's lake rule), not a second way out for the rivers.
        if (result.PromotedCells > 0)
            result.EnclosedCells = sea.ReleaseEnclosed(openBefore, s.KeepExit);
        return result;
    }
}

/// <summary>
/// The river's exit as built (plan risk 5): the sea fill can wall the exit cell in with new land, so the world river has to run on across
/// that land to the open sea, over the lowest gap in it (<see cref="SeaExit.Extend"/>). The cells in between join the drainage as one channel.
/// </summary>
public static class SeaExit
{
    /// <summary>The sea cells joined to the region's border by sea (4-connected): the open sea. Sea the new land enclosed is not in it.</summary>
    public static bool[] OpenSea(SeaState sea)
    {
        int gx = sea.Gx, gz = sea.Gz;
        var open = new bool[gx * gz];
        var queue = new Queue<int>();
        void Seed(int c)
        {
            if (sea.Sea[c] && !open[c])
            {
                open[c] = true;
                queue.Enqueue(c);
            }
        }
        for (int x = 0; x < gx; x++)
        {
            Seed(x);
            Seed((gz - 1) * gx + x);
        }
        for (int z = 0; z < gz; z++)
        {
            Seed(z * gx);
            Seed(z * gx + gx - 1);
        }
        while (queue.Count > 0)
        {
            int c = queue.Dequeue();
            int x = c % gx, z = c / gx;
            if (x > 0) Seed(c - 1);
            if (x < gx - 1) Seed(c + 1);
            if (z > 0) Seed(c - gx);
            if (z < gz - 1) Seed(c + gx);
        }
        return open;
    }

    /// <summary>
    /// The path water takes from every cell to the open sea when it must rise over a rim on the way: the priority flood of the closed-basin
    /// fill (the same fill as <see cref="Outlets.Fill"/> and <see cref="GridMath.FillDepressions"/> with no gradient), seeded at the
    /// <paramref name="outlet"/> cells. A cell's <paramref name="level"/> is the lowest height water must reach to leave it: the highest
    /// point on the path whose highest point is lowest (the spill level of the hollow it lies in, base level P1 and closed-basin fill).
    /// The returned array gives each cell the next cell on that path (-1 for an outlet, or a cell no outlet reaches; its level is then
    /// +infinity). The level is exact (tested against <see cref="GridMath.FillDepressions"/>). Among paths with the same spill level the
    /// length is only a tie-break: the queue orders cells by (level, length so far, index) and each cell keeps the one predecessor that won
    /// there, so the path found is the first by that order, usually but not always the shortest of the equal-level paths. The order is fixed,
    /// so the route never depends on the queue's internals. Along the path the level never rises and no loop can form.
    /// </summary>
    public static int[] SpillRoutes(float[] height, bool[] outlet, int gx, int gz, out float[] level)
    {
        int n = gx * gz;
        level = new float[n];
        var length = new float[n];
        var next = new int[n];
        var done = new bool[n];
        var queue = new PriorityQueue<int, (float level, float length, int cell)>();
        for (int i = 0; i < n; i++)
        {
            next[i] = -1;
            length[i] = float.PositiveInfinity;
            level[i] = float.PositiveInfinity;
            if (outlet[i])
            {
                level[i] = height[i];
                length[i] = 0f;
                queue.Enqueue(i, (level[i], 0f, i));
            }
        }
        while (queue.TryDequeue(out int c, out var key))
        {
            if (done[c] || key.level != level[c] || key.length != length[c])
                continue; // an older entry for a cell reached since by a better path
            done[c] = true;
            int cx = c % gx, cz = c / gx;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if ((dx == 0 && dz == 0) || x < 0 || z < 0 || x >= gx || z >= gz)
                        continue;
                    int m = z * gx + x;
                    if (done[m] || outlet[m])
                        continue;
                    float l = Math.Max(level[c], height[m]);
                    float d = length[c] + (dx != 0 && dz != 0 ? 1.4142135f : 1f);
                    if (l < level[m] || (l == level[m] && (d < length[m] || (d == length[m] && c < next[m]))))
                    {
                        level[m] = l;
                        length[m] = d;
                        next[m] = c;
                        queue.Enqueue(m, (l, d, m));
                    }
                }
            }
        }
        return next;
    }

    /// <summary>
    /// Whether the sea fill has walled the river's exit in: the exit is a sea cell (only sea can be walled in; an exit on land keeps its
    /// world-map exit, invariant 7), new land has been made, and the open sea (<paramref name="open"/>, from <see cref="OpenSea"/>) no
    /// longer reaches it. The exit is kept as sea (<see cref="SeaState.ReleaseEnclosed"/>), but it is then a pit in the land, not part
    /// of the sea level that is the base level (P1): its water rises to the pit's spill level and leaves over the lowest gap of the rim.
    /// The erosion model routes it that way while the land is being shaped (L15 round 3, #305), and <see cref="Extend"/> follows the
    /// same route afterwards.
    /// The test does not ask where the new land lies: an exit in a pocket of sea that the open sea never reached side by side counts as
    /// walled in as soon as any land is made. The pocket is then routed like any other closed hollow (over its lowest rim to the open
    /// sea, or diagonally when it touches the open sea at a corner), which is what <see cref="Extend"/> does with it afterwards too.
    /// </summary>
    public static bool WalledIn(SeaState sea, int exit, bool[] open)
    {
        return exit >= 0 && sea.Promoted > 0 && sea.Sea[exit] && !open[exit];
    }

    /// <summary>
    /// When new land walls the exit in (the exit is sea the open sea no longer reaches), the river fills the hollow it ends in up to the
    /// hollow's spill level and leaves over the lowest point of the rim: it follows <see cref="SpillRoutes"/> from the exit to the open sea,
    /// the path whose highest point is lowest (base level P1, closed-basin fill; L15 round 2, #305). Nothing is chosen cell by cell, so the
    /// route never climbs to a rim higher than the hollow's own spill level. The cells on the route get the next cell of the route as their
    /// receiver (the last one the open sea), so the chain from the exit is the route itself and no loop can close, and their drainage area
    /// is raised to the exit's. Nothing is carved here: while the sea fill builds the land, the erosion model already drains the walled-in
    /// exit over this gap (<see cref="WalledIn"/>) and its stream-power step cuts the outlet down (L15 round 3), so the route is found cut.
    /// The open sea is joined side by side (<see cref="OpenSea"/>, the same test <see cref="SeaState.ReleaseEnclosed"/> uses to turn
    /// enclosed sea into land), while water moves to all eight neighbours. So an exit that touches the open sea only at a corner is walled in
    /// like any other, and the route is the one diagonal step into that sea: the exit as built moves there, so the river runs into the open
    /// sea and not into a pool cut off by a pinch of new land.
    /// Only a sea cell can be walled in by the sea fill: an exit on land (where the river's way out never met the sea) keeps its world-map
    /// exit, so the world river still leaves where the world map says (invariant 7).
    /// Returns the new exit (the old one when no new land was made, the exit is land or open sea, or no open sea is reached: then nothing is
    /// changed), and the cells of land crossed (none for the corner step).
    /// </summary>
    public static int Extend(SeaState sea, int[] receiver, float[] area, float[] height, int exit, List<int> walked)
    {
        walked.Clear();
        if (exit < 0 || sea.Promoted == 0 || !sea.Sea[exit])
            return exit; // no new land, or the exit is on land: the world river leaves at its world-map exit
        int gx = sea.Gx, gz = sea.Gz;
        bool[] open = OpenSea(sea);
        if (!WalledIn(sea, exit, open))
            return exit; // the river is in the open sea already
        int[] next = SpillRoutes(height, open, gx, gz, out _);
        if (next[exit] < 0)
            return exit; // no open sea anywhere the water can reach
        var line = new List<int>();
        int c = next[exit];
        while (!open[c])
        {
            line.Add(c);
            c = next[c];
        }
        int from = exit;
        foreach (int cell in line)
        {
            receiver[from] = cell;
            area[cell] = Math.Max(area[cell], area[exit]);
            from = cell;
        }
        receiver[from] = c;
        receiver[c] = -1;
        walked.AddRange(line);
        return c;
    }
}

/// <summary>
/// The erosion model's sediment ledger over a whole run, in model height units with double accumulators (plan section 4):
/// eroded + yield = kept + lake + retainedAtSea + removedByWaves + washloadAtSea + noRoom + landEdgeOutlet + lost + dropped. <see cref="Dropped"/> is the
/// height the outlet clamp and the bed cap take off ground; it is a sink like the others. The world rivers' yield is thousands to millions of
/// times the eroded ground, so <see cref="Closure"/> alone cannot see an error in the eroded terms; <see cref="ErodedClosure"/> is reported beside it.
/// </summary>
public sealed class ErosionLedger
{
    public double Eroded, Yield, Kept, Lake, RetainedAtSea, RemovedByWaves, WashloadAtSea, NoRoom, LandEdgeOutlet, Lost, Dropped;

    private double Sinks => Kept + Lake + RetainedAtSea + RemovedByWaves + WashloadAtSea + NoRoom + LandEdgeOutlet + Lost + Dropped;

    /// <summary>(everything the load went to) / (everything eroded or brought in): 1 when nothing was forgotten.</summary>
    public double Closure
    {
        get
        {
            double supply = Eroded + Yield;
            return supply > 0.0 ? Sinks / supply : 1.0;
        }
    }

    /// <summary>
    /// The closure seen against the eroded ground alone: (sinks - yield) / eroded, which is 1 when the yield is exactly accounted and nothing
    /// eroded was forgotten. A forgotten 1% of the eroded ground moves this by 0.01 although it moves <see cref="Closure"/> by 1e-9.
    /// </summary>
    public double ErodedClosure => Eroded > 0.0 ? (Sinks - Yield) / Eroded : 1.0;

    /// <summary>The yield each non-outlet cell weighs a world river's inflow with (ErosionDeposit.ApplyCore's divisor), from this pass's outlets.</summary>
    public static double YieldDivisor(float[] eroded, bool[] outlet, out int land)
    {
        double sum = 0.0;
        land = 0;
        for (int i = 0; i < eroded.Length; i++)
        {
            if (!outlet[i])
            {
                sum += eroded[i];
                land++;
            }
        }
        return sum / Math.Max(1, land);
    }
}
