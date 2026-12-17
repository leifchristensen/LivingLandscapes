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

    /// <summary>Metres of sediment the sea fill laid on each cell, over all passes (a promoted cell keeps what it had when it became land).</summary>
    public readonly float[] Laid;

    /// <summary>
    /// Sum over the sea fill's deposits of thickness x grain index (the grain table's scale), per cell: <see cref="Laid"/> divides it into
    /// the mean grain of the deposit, so the drawing step can tell a sand bar from a silty flat.
    /// </summary>
    public readonly float[] LaidGrain;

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
        Laid = new float[gx * gz];
        LaidGrain = new float[gx * gz];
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
    /// <summary>
    /// delivered = Retained + RemovedByWaves + Washload + NoRoom + PastMapEdge. Washload: what the settling law leaves suspended past the jet's
    /// reach. PastMapEdge: what the delta front carried past the map's edge (it builds the next world tile's delta). Retained includes
    /// <see cref="Prograded"/>, the part laid by the front's advance.
    /// </summary>
    public double Delivered, Retained, RemovedByWaves, Washload, NoRoom, PastMapEdge, Prograded;
    /// <summary>
    /// The part of <see cref="Retained"/> the waves laid round the mouth (the share they take from the jet, no longer removed): in
    /// model units. RemovedByWaves is now 0 unless the waves find no sea to lay it in.
    /// </summary>
    public double WaveSpread;
    /// <summary>The world rivers' load reaching the sea in this pass in real units (metres of model-cell floor summed over cells); 0 without them.</summary>
    public double RealMetres;
    /// <summary>How far from its mouth the biggest mouth's front was built in this pass (map cells; 0 when nothing prograded).</summary>
    public double MainFrontReach;
    /// <summary>What the pass delivered, in metres of sea floor summed over cells (delivered x metresPerHeight); 0 with no valid metresPerHeight.</summary>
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
/// The sea keeps part of what the model's rivers deliver to it on every erosion step and lays it on the sea floor with the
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
        public double WaveShare;              // E / E_ref = 1/R: wave capacity of the main mouth as a share of its own delivered load (rule, issue #331)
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
        // Real units (owner 2026-12-17: the sea gets the same units as the map's river deposits). The world river leaving the map into
        // the sea carries all the world water that crosses the map; its load is its capacity k q S on the reach it runs down (the map
        // step's graded-river law). RiverMetresPerSlope: the metres of model-cell sea floor one pass of that load makes per unit of
        // slope, kappa x k x q x entryGrade / passes / (map cells per model cell)^2, kappa the map step's one conversion
        // (DepositLedger.KappaOf, Bagnold over the accumulation time), q the leaving river's discharge in the map step's units.
        // RiverFrom: where its reach on the map starts (the widest world river's entry), or -1 when it rises on the map (its source is
        // then found up the largest donors from the exit). RiverMetresPerSlope 0: the caller hands the load already in metres
        // (delivered x metresPerHeight; tests and the game-free path).
        public double RiverMetresPerSlope;
        public int RiverFrom;
    }

    /// <summary>
    /// The world river's load reaching the sea in one pass, in metres of model-cell sea floor summed over cells (real units): its
    /// capacity k q S (the map step's graded-river law, <c>SedimentSettings.entryGrade</c>), S its mean slope over its reach on the map,
    /// from <see cref="Settings.RiverFrom"/> (or its source up the largest donors from the exit) down the model's receivers to base level.
    /// </summary>
    public static double RealLoadMetres(Settings s, int[] receiver, float[] area, float[] height, float metresPerHeight, bool[] outlet, int gx, int gz)
    {
        if (!(s.RiverMetresPerSlope > 0.0))
            return 0.0;
        int start = s.RiverFrom;
        if (start < 0 && s.KeepExit >= 0)
        {
            // The river rises on the map: follow the largest donor up from the exit to the source.
            start = s.KeepExit;
            for (int guard = 0; guard < height.Length; guard++)
            {
                int cx = start % gx, cz = start / gx, best = -1;
                for (int dz = -1; dz <= 1; dz++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = cx + dx, z = cz + dz;
                        if ((dx == 0 && dz == 0) || x < 0 || z < 0 || x >= gx || z >= gz)
                            continue;
                        int nb = z * gx + x;
                        if (receiver[nb] == start && (best < 0 || area[nb] > area[best]))
                            best = nb;
                    }
                }
                if (best < 0)
                    break;
                start = best;
            }
        }
        if (start < 0 || start >= height.Length)
            return 0.0;
        int k = start, steps = 0;
        double length = 0.0;
        while (!outlet[k] && receiver[k] >= 0 && steps++ < height.Length)
        {
            int r = receiver[k];
            int dx = r % gx - k % gx, dz = r / gx - k / gx;
            length += Math.Sqrt(dx * dx + dz * dz);
            k = r;
        }
        if (length <= 0.0)
            return 0.0;
        double slope = Math.Max(0.0, (height[start] - height[k]) * (double)metresPerHeight / (length * s.MetresPerModelCell));
        return s.RiverMetresPerSlope * slope;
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
    /// The open-sea cells a mouth's waves can reach (connected to it through sea inside the map window), nearest first by distance
    /// from the mouth; ties in index order (deterministic).
    /// </summary>
    private static List<int> ShoreOrder(SeaState sea, int mouth, Settings s)
    {
        int gx = sea.Gx, gz = sea.Gz;
        var seen = new bool[sea.Sea.Length];
        var found = new List<int>();
        var stack = new Stack<int>();
        stack.Push(mouth);
        seen[mouth] = true;
        while (stack.Count > 0)
        {
            int i = stack.Pop();
            if (i != mouth)
                found.Add(i);
            int x = i % gx, z = i / gx;
            for (int d = 0; d < 4; d++)
            {
                int nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0), nz = z + (d == 2 ? 1 : d == 3 ? -1 : 0);
                if (nx < 0 || nz < 0 || nx >= gx || nz >= gz)
                    continue;
                int nb = nz * gx + nx;
                if (seen[nb] || !sea.Sea[nb] || !InWindow(s, nb, gx))
                    continue;
                seen[nb] = true;
                stack.Push(nb);
            }
        }
        int mx = mouth % gx, mz = mouth / gx;
        found.Sort((a, b) =>
        {
            int da = (a % gx - mx) * (a % gx - mx) + (a / gx - mz) * (a / gx - mz);
            int db = (b % gx - mx) * (b % gx - mx) + (b / gx - mz) * (b / gx - mz);
            return da != db ? da.CompareTo(db) : a.CompareTo(b);
        });
        return found;
    }

    private static int RingOf(int cell, int mx, int mz, int gx)
    {
        int dx = cell % gx - mx, dz = cell / gx - mz;
        return (int)Math.Sqrt(dx * dx + dz * dz);
    }

    private static bool InWindow(Settings s, int cell, int gx)
    {
        if (!(s.WindowMaxX > s.WindowMinX))
            return true;
        float x = cell % gx, z = cell / gx;
        return x >= s.WindowMinX && z >= s.WindowMinZ && x <= s.WindowMaxX && z <= s.WindowMaxZ;
    }

    private static bool OnWindowEdge(Settings s, int cell, int gx, int gz)
    {
        float x = cell % gx, z = cell / gx;
        if (!(s.WindowMaxX > s.WindowMinX))
            return x == 0 || z == 0 || x == gx - 1 || z == gz - 1;
        return x < s.WindowMinX + 1f || z < s.WindowMinZ + 1f || x > s.WindowMaxX - 1f || z > s.WindowMaxZ - 1f;
    }

    /// <summary>
    /// How far along the axis the map's edge lies (model cells): the map window's edge when there is one, the model grid's edge always.
    /// No margin and no cap: the delta front may grow up to the edge, and what it carries farther leaves the map.
    /// </summary>
    private static float ToMapEdge(Settings s, int cell, float ax, float az, int gx, int gz)
    {
        float x = cell % gx, z = cell / gx;
        float minX = 0f, minZ = 0f, maxX = gx - 1, maxZ = gz - 1;
        if (s.WindowMaxX > s.WindowMinX)
        {
            minX = Math.Max(minX, s.WindowMinX);
            minZ = Math.Max(minZ, s.WindowMinZ);
            maxX = Math.Min(maxX, s.WindowMaxX);
            maxZ = Math.Min(maxZ, s.WindowMaxZ);
        }
        float toEdge = float.MaxValue;
        if (ax > 1e-4f) toEdge = Math.Min(toEdge, (maxX - x) / ax);
        else if (ax < -1e-4f) toEdge = Math.Min(toEdge, (minX - x) / ax);
        if (az > 1e-4f) toEdge = Math.Min(toEdge, (maxZ - z) / az);
        else if (az < -1e-4f) toEdge = Math.Min(toEdge, (minZ - z) / az);
        return toEdge == float.MaxValue ? Math.Max(gx, gz) : Math.Max(1f, toEdge);
    }

    /// <summary>
    /// One pass: every sea outlet cell holding delivered load hands it, converted to metres of sea floor with the model's own
    /// <paramref name="metresPerHeight"/> (conservation of sediment: the real load, no hand-set amount and no width weight, issue #274 layer 24), to <see cref="SeaFill.Apply"/>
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
        double mainLoad = 0.0; // the biggest mouth's delivered load this pass (model units): the wave capacity is set against it (rule, issue #331)
        for (int c = 0; c < n; c++)
        {
            if (delivered[c] > 0f && sea.Sea[c])
            {
                reference = Math.Max(reference, area[c]);
                mainLoad = Math.Max(mainLoad, (double)delivered[c]);
            }
        }
        // The load in its own units: model height units x metres per height unit = metres of sea floor per model cell (as SeaSupply and the
        // log's "sediment delivered to the sea" compute it). Nothing rescales it: the map's limits (room, the reach cap and margin of #311,
        // the ceiling behind the mouth) and the waves decide how much is laid.
        double scale = metresPerHeight > 0f && !float.IsInfinity(metresPerHeight) ? metresPerHeight : 0.0;
        if (s.RiverMetresPerSlope > 0.0)
        {
            // Real units: the model decides which mouth gets what share (its own load at each), the world rivers' real load decides
            // how much there is. scale is then metres of model-cell sea floor per unit of the model's delivered load in this pass.
            double real = RealLoadMetres(s, receiver, area, height, metresPerHeight, outlet, sea.Gx, sea.Gz), sum = 0.0;
            for (int c = 0; c < n; c++)
            {
                if (delivered[c] > 0f && sea.Sea[c])
                    sum += delivered[c];
            }
            scale = sum > 0.0 ? real / sum : 0.0;
            result.RealMetres = real;
        }
        if (scale <= 0.0 || !(mainLoad > 0.0) || double.IsInfinity(mainLoad))
        {
            // No valid unit: nothing can be laid, so every load that reached the sea is booked as noRoom (the ledger still closes).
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
        float[] jetSpeed = null, jetHalfWidth = null, jetBinSum = null, laidClass = null, laidAll = null, laidIndex = null;
        var bar = new List<(int cell, float weight, float d)>();
        var barTops = new List<float>();
        var frontShape = new List<(int cell, int bin, float gauss)>();
        var waveOrder = new Dictionary<int, List<int>>();
        int waveOrderVersion = sea.Version;
        float[] frontSpeed = null, frontHalfWidth = null, frontBinSum = null;
        // Wave capacity per model cell of front (Principles.MouthAndShore.WaveCapacity, Q_w = k x E x W). Its coefficient k has no derived
        // value, so the waves are scaled to this map's biggest mouth: there they carry WaveShare (wave energy / waveEnergyReference) times
        // that mouth's own real load over its own width, so its river-to-wave ratio is R = 1/WaveShare (4.5 sheltered, 0.5 open). Every
        // other mouth meets the same waves per width, so a smaller mouth on the same coast keeps less. A rule: a per-map scaling of the
        // waves to the river, authorised by the owner 2026-12-17 and tracked in issue #331 (to be replaced by wave exposure per shore cell, D5).
        double capacityPerWidth = s.WaveShare * mainLoad * scale / Math.Max(1.0, s.ReferenceWidthModelCells);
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
                laidIndex = new float[steps];
            }
            JetProfile.March(u0, depth, w, s.SpreadRate, s.ManningN, steps, jetSpeed, jetHalfWidth, s.MetresPerModelCell);
            // Where the jet can lay: the sea cells (finite ground) of each step, with their Gaussian across the axis.
            JetKernel.ProfileShape(c, ax, az, depth, ground, sea.Gx, sea.Gz, jetHalfWidth, steps, jetShape, jetBinSum);
            float grain = deliveredGrain != null ? deliveredGrain[c] : referenceGrain;
            grains.Mix(grain, shares);
            Array.Clear(laidAll, 0, steps);
            Array.Clear(laidIndex, 0, steps);
            float suspended = 0f;
            for (int k = 0; k < classes; k++)
            {
                if (shares[k] <= 0f)
                    continue;
                int cls = k;
                float left = JetProfile.Settle(jetSpeed, steps, u => grains.Length(cls, u, depth) / mapPerModel, laidClass);
                float index = grains.P.grains[k].index;
                for (int b = 0; b < steps; b++)
                {
                    laidAll[b] += shares[k] * laidClass[b];
                    laidIndex[b] += shares[k] * laidClass[b] * index;
                }
                suspended += shares[k] * left;
            }
            JetKernel.ProfileWeights(jetShape, jetBinSum, laidAll, steps, kernel, out float unlaid);
            // The part of the load that settles on sea floor within reach; the rest (still suspended at the reach, or over a step with no
            // sea cell) leaves with the sea as washload.
            double settling = Math.Max(0.0, 1.0 - suspended - unlaid);
            var bedBefore = new float[kernel.Count];
            for (int k = 0; k < kernel.Count; k++)
                bedBefore[k] = sea.Bed[kernel[k].cell];
            // The delta's graded top: highest (the mouth's depth) where the river enters, falling to the least bar height at the front (the topset
            // slope), never below that. Not capped by the land behind the mouth: on a flat coast the new plain still has the mouth's depth of room.
            var tops = new float[kernel.Count];
            float minTop = MinMouthDepth * MinCeilingShare;
            for (int k = 0; k < kernel.Count; k++)
                tops[k] = Math.Max(minTop, depth * (1f - Math.Min(1f, kernel[k].d / Math.Max(1f, reach))));
            // Under water, the mouth-bar law (Principles.MouthAndShore.BarStagnationDepth, Edmonds and Slingerland 2007): the jet builds the
            // sea floor up only until the water over it is 0.4 of the mouth's depth. There the flow goes round the bar instead of over it,
            // so the floor stops rising and the load moves on: a wide shallow fan, not dry land. Nothing laid under water becomes land.
            float platform = -(float)Principles.MouthAndShore.BarStagnationDepth(depth);
            SeaFillResult r = SeaFill.Apply(sea.Bed, platform, kernel, metres, capacityPerWidth, w, w, 0f, null, settling);
            r.Promoted.Clear();
            // When the fan is at that depth all through the jet's reach, the bar that stalled keeps catching what the river brings (the
            // paper's runaway aggradation) and grows up out of the water into an island, up to the delta's graded top (highest at the mouth,
            // falling to the front); the channel then splits round it in the next pass. The bar is where the jet drops most of its
            // load (the bin of the settling profile with the largest share), across the jet's own width there; the mouth's own cell stays water.
            if (r.NoRoom > SeaFill.NegligibleLoad)
            {
                int barBin = -1;
                for (int b = 0; b < steps; b++)
                {
                    if (jetBinSum[b] > 0f && (barBin < 0 || laidAll[b] > laidAll[barBin]))
                        barBin = b;
                }
                bar.Clear();
                barTops.Clear();
                float barEdge = barBin >= 0 ? (float)Principles.PrincipleMath.Gaussian(jetHalfWidth[barBin], jetHalfWidth[barBin]) : 0f;
                for (int k = 0; k < kernel.Count; k++)
                {
                    // The bar spans the jet's own width (its half-width either side of the axis), as the paper's bar stands in front of
                    // the channel; the kernel lists the cells in the order of the shape, so jetShape[k] is kernel[k]'s Gaussian.
                    if ((int)kernel[k].d == barBin && kernel[k].cell != c && kernel[k].weight > 0f && jetShape[k].gauss >= barEdge)
                    {
                        bar.Add(kernel[k]);
                        barTops.Add(tops[k]);
                    }
                }
                if (bar.Count > 0)
                {
                    SeaFillResult island = SeaFill.Apply(sea.Bed, ceiling, bar, r.NoRoom, 0.0, w, w, 0f, barTops.ToArray());
                    r.Retained += island.Retained;
                    r.NoRoom = island.NoRoom;
                    r.Promoted.AddRange(island.Promoted);
                }
            }
            // What each cell received, and the grain of it (the settling profile's mix at the cell's distance from the mouth), for the
            // drawing step: a sand bar near the mouth, finer flats farther out.
            for (int k = 0; k < kernel.Count; k++)
            {
                int cell = kernel[k].cell;
                float d = sea.Bed[cell] - bedBefore[k];
                if (d <= 0f)
                    continue;
                int b = Math.Min(steps - 1, Math.Max(0, (int)kernel[k].d));
                float g = laidAll[b] > 0f ? laidIndex[b] / laidAll[b] : grain;
                sea.Laid[cell] += d;
                sea.LaidGrain[cell] += d * g;
            }
            // Progradation (Principles.MouthAndShore.FrontAdvance): what still has no room once the delta's top within the jet's reach is at
            // the bar's stall depth (and the stalled bar has grown into an island) is carried across the top and laid down the front into
            // the deeper water ahead. Band by band along the jet's axis, across the jet's own width there, each band is filled to the stall
            // depth before the front moves to the next (the advance is volume / (width x water to fill)); the last band is filled only by
            // the share the volume left reaches, so the front shelves into the deep water. What the front would carry past the map's edge
            // leaves the map: it builds the delta of the next world tile, as a world river carries its sediment from tile to tile.
            if (r.NoRoom > SeaFill.NegligibleLoad)
            {
                double carried = r.NoRoom;
                int far = Math.Max(1, (int)ToMapEdge(s, c, ax, az, sea.Gx, sea.Gz) + 1);
                if (frontSpeed == null || frontSpeed.Length < far)
                {
                    frontSpeed = new float[far];
                    frontHalfWidth = new float[far];
                    frontBinSum = new float[far];
                }
                JetProfile.March(u0, depth, w, s.SpreadRate, s.ManningN, far, frontSpeed, frontHalfWidth, s.MetresPerModelCell);
                JetKernel.ProfileShape(c, ax, az, depth, ground, sea.Gx, sea.Gz, frontHalfWidth, far, frontShape, frontBinSum);
                // The grain of what is carried over the top: the mix that settles in the jet's reach (fines past it are washload already).
                double settledAll = 0.0, settledIndex = 0.0;
                for (int b = 0; b < steps; b++)
                {
                    settledAll += laidAll[b];
                    settledIndex += laidIndex[b];
                }
                float frontGrain = settledAll > 0.0 ? (float)(settledIndex / settledAll) : grain;
                var byBin = new List<int>[far];
                for (int k = 0; k < frontShape.Count; k++)
                {
                    (int cell, int bin, float gauss) = frontShape[k];
                    if (cell == c || !sea.Sea[cell] || gauss < (float)Principles.PrincipleMath.Gaussian(frontHalfWidth[bin], frontHalfWidth[bin]))
                        continue;
                    (byBin[bin] ??= new List<int>()).Add(cell);
                }
                double depthOverTop = -platform;
                int lastBand = -1;
                for (int b = 0; b < far && carried > SeaFill.NegligibleLoad; b++)
                {
                    if (byBin[b] == null)
                        continue;
                    double roomSum = 0.0;
                    int cells = 0;
                    foreach (int cell in byBin[b])
                    {
                        double room = platform - sea.Bed[cell];
                        if (room > SeaFill.FullRoom)
                        {
                            roomSum += room;
                            cells++;
                        }
                    }
                    if (cells == 0)
                        continue;
                    // The band's width is its cell count (one model cell of front per cell); the depth ahead its mean depth.
                    double advance = Principles.MouthAndShore.FrontAdvance(carried, cells, depthOverTop + roomSum / cells, depthOverTop);
                    double share = Math.Min(1.0, advance);
                    double laidBand = 0.0;
                    foreach (int cell in byBin[b])
                    {
                        double room = platform - sea.Bed[cell];
                        if (room <= SeaFill.FullRoom)
                            continue;
                        float before = sea.Bed[cell];
                        float after = Math.Min(platform, (float)(before + room * share));
                        float dz = after - before;
                        if (dz <= 0f)
                            continue;
                        sea.Bed[cell] = after;
                        ground[cell] = after;
                        sea.Laid[cell] += dz;
                        sea.LaidGrain[cell] += dz * frontGrain;
                        laidBand += dz;
                    }
                    laidBand = Math.Min(laidBand, carried);
                    carried -= laidBand;
                    r.Retained += laidBand;
                    result.Prograded += laidBand / scale;
                    lastBand = b;
                }
                r.NoRoom = 0.0;
                // Sea still reaches the map's edge along the axis: the rest goes on to the next tile. Land in the way: it has no room.
                if (frontBinSum[far - 1] > 0f)
                    result.PastMapEdge += carried / scale;
                else
                    r.NoRoom = carried;
                if (c == mainCell)
                    result.MainFrontReach = Math.Max(0, lastBand) * mapPerModel;
            }
            // Waves (owner 2026-12-17): what the waves take from the jet is not removed but carried along the shore and laid on the
            // nearest sea floor that still has room, round the mouth, ring by ring outward, up to the delta top (the bar's stall depth):
            // conservation of sediment with alongshore transport (Principles.MouthAndShore.AlongshoreSpread in its short-reach limit,
            // the nearest room first). It rounds the river's strip into a lobe; strong waves (an open coast) round it most.
            if (r.RemovedByWaves > SeaFill.NegligibleLoad)
            {
                if (sea.Version != waveOrderVersion)
                {
                    waveOrder.Clear();
                    waveOrderVersion = sea.Version;
                }
                if (!waveOrder.TryGetValue(c, out List<int> order))
                {
                    order = ShoreOrder(sea, c, s);
                    waveOrder[c] = order;
                }
                double settledAll = 0.0, settledIndex = 0.0;
                for (int b = 0; b < steps; b++)
                {
                    settledAll += laidAll[b];
                    settledIndex += laidIndex[b];
                }
                float waveGrain = settledAll > 0.0 ? (float)(settledIndex / settledAll) : grain;
                double carried = r.RemovedByWaves, laidWaves = 0.0;
                int cx = c % sea.Gx, cz = c / sea.Gx, j = 0;
                bool reachedEdge = false;
                while (j < order.Count && carried > SeaFill.NegligibleLoad)
                {
                    // One ring: the cells at the same whole distance from the mouth.
                    int ringStart = j;
                    int ring = RingOf(order[j], cx, cz, sea.Gx);
                    while (j < order.Count && RingOf(order[j], cx, cz, sea.Gx) == ring)
                        j++;
                    double roomSum = 0.0;
                    for (int q = ringStart; q < j; q++)
                    {
                        int cell = order[q];
                        if (!sea.Sea[cell])
                            continue;
                        if (OnWindowEdge(s, cell, sea.Gx, sea.Gz))
                            reachedEdge = true;
                        roomSum += Math.Max(0.0, platform - sea.Bed[cell]);
                    }
                    if (roomSum <= SeaFill.FullRoom)
                        continue;
                    double share = Math.Min(1.0, carried / roomSum);
                    double laidRing = 0.0;
                    for (int q = ringStart; q < j; q++)
                    {
                        int cell = order[q];
                        double room = sea.Sea[cell] ? platform - sea.Bed[cell] : 0.0;
                        if (room <= SeaFill.FullRoom)
                            continue;
                        float before = sea.Bed[cell];
                        float after = Math.Min(platform, (float)(before + room * share));
                        float dz = after - before;
                        if (dz <= 0f)
                            continue;
                        sea.Bed[cell] = after;
                        ground[cell] = after;
                        sea.Laid[cell] += dz;
                        sea.LaidGrain[cell] += dz * waveGrain;
                        laidRing += dz;
                    }
                    laidRing = Math.Min(laidRing, carried);
                    carried -= laidRing;
                    laidWaves += laidRing;
                }
                r.Retained += laidWaves;
                result.WaveSpread += laidWaves / scale;
                // What the waves still carry when every reachable cell is full: past the map's edge to the next tile when the shore
                // they work reaches it; otherwise it stays removed (a closed bay full to the top).
                if (reachedEdge)
                {
                    result.PastMapEdge += carried / scale;
                    r.RemovedByWaves = 0.0;
                }
                else
                {
                    r.RemovedByWaves = carried;
                }
            }
            if (c == mainCell)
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
/// eroded + yield = kept + lake + retainedAtSea + removedByWaves + washloadAtSea + noRoom + pastMapEdge + landEdgeOutlet + lost + dropped. <see cref="Dropped"/> is the
/// height the outlet clamp and the bed cap take off ground; it is a sink like the others. The world rivers' yield is thousands to millions of
/// times the eroded ground, so <see cref="Closure"/> alone cannot see an error in the eroded terms; <see cref="ErodedClosure"/> is reported beside it.
/// </summary>
public sealed class ErosionLedger
{
    public double Eroded, Yield, Kept, Lake, RetainedAtSea, RemovedByWaves, WashloadAtSea, NoRoom, PastMapEdge, LandEdgeOutlet, Lost, Dropped;

    private double Sinks => Kept + Lake + RetainedAtSea + RemovedByWaves + WashloadAtSea + NoRoom + PastMapEdge + LandEdgeOutlet + Lost + Dropped;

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
