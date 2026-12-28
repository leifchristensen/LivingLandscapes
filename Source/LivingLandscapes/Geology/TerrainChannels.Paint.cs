using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace LivingLandscapes.Geology;

/// <summary>
/// Stage 6, carving: channels are cut into the ground at their water level (never rising downstream), springs pool where a
/// headwater rises in a hollow, and the sediment budget's in-channel deposits build bars and islands.
/// </summary>
public static partial class TerrainChannels
{
    /// <summary>
    /// How far a channel reaches to either side of its centre line at its most (cells): half its width with its bank's
    /// unevenness at full swing. The drawing step digs within this reach, and the routing surface across every river's width
    /// is brought to the river's level within it (issue #403): one figure for both.
    /// </summary>
    internal static float DrawnReach(float width, float bankAmplitude) => width * 0.5f * (1f + bankAmplitude);

    /// <summary>
    /// Bars where the sediment budget deposits in the channel (<see cref="Sediment"/>): where the flow loses the power to carry
    /// its load (an easing slope, a widening, below a confluence whose tributary brings more than the joined flow carries) the bed
    /// rises into mid-channel bars; cells raised above the water become dry (islands). The channel regimes' deposition nudge
    /// scales how readily a deposit forms a bar. A bar's height is its deposit (Exner: the bed rises by the thickness laid): the
    /// crest stands <paramref name="alluvium"/> (the ledger's thickness at the channel cell, in metres) above the bed, at most the
    /// channel's depth plus <see cref="TerrainChannelSettings.barRise"/>; where the ledger holds none there is no bar (S4, #186).
    /// Returns the number of bars.
    /// </summary>
    private static int Bars(float[] height, List<int> cells, float[] width, float[] depth, bool[] moving, float[] deposit,
        float[] deposition, float[] alluvium, Vector2[] direction, int sizeX, int sizeZ, TerrainChannelSettings p, RiverSystem system, out int islands,
        ConfluenceZones zones = null)
    {
        int n = height.Length;
        islands = 0;
        // Deposit per channel width, against the map's typical in-channel deposit (the budget's units are relative).
        var perWidth = new List<float>();
        foreach (int c in cells)
        {
            if (moving[c] && deposit[c] > 0f && width[c] >= p.minBarChannelWidth)
                perWidth.Add(deposit[c] / width[c]);
        }
        if (perWidth.Count == 0)
            return 0;
        perWidth.Sort();
        float reference = Mathf.Max(perWidth[(int)(perWidth.Count * p.barReferenceShare)], 1e-6f);
        var candidates = new List<(int cell, float strength)>();
        foreach (int c in cells)
        {
            if (!moving[c] || width[c] < p.minBarChannelWidth || deposit[c] <= 0f || float.IsNaN(system.WaterLevel[c]))
                continue;
            float drop = Mathf.Clamp01(deposit[c] / width[c] / reference * 0.5f) * deposition[c] * p.deposition;
            if (drop >= p.barThreshold)
                candidates.Add((c, Mathf.Min(drop, 1f)));
        }
        candidates.Sort((a, b) => b.strength.CompareTo(a.strength));

        var placed = new List<(Vector2 at, float length)>();
        var warp = new Perlin(0.15, 2.0, 0.5, 2, Rand.Int, QualityMode.Medium);
        foreach ((int c, _) in candidates)
        {
            if (alluvium[c] <= 0f)
                continue;
            var at = new Vector2(c % sizeX + 0.5f, c / sizeX + 0.5f);
            // Below a junction the bar lies in the slow water along the tributary's bank, not mid-channel.
            if (zones != null && zones.SlowShare[c] > 0f)
                at += zones.SlowSide[c] * width[c] * 0.5f * (1f - zones.SlowShare[c]);
            float length = p.barLengthWidths * width[c], half = p.barWidthShare * width[c] * 0.5f;
            if (placed.Exists(b => (b.at - at).magnitude < Mathf.Max(b.length, length)))
                continue;
            placed.Add((at, length));
            float level = system.WaterLevel[c];
            float bed = level - depth[c];
            float crest = bed + Mathf.Min(alluvium[c], depth[c] + p.barRise);
            Vector2 along = direction[c] == Vector2.zero ? Vector2.right : direction[c], across = new Vector2(-along.y, along.x);
            int reach = Mathf.CeilToInt(length * 0.5f + 1f + (at - new Vector2(c % sizeX + 0.5f, c / sizeX + 0.5f)).magnitude);
            for (int dz = -reach; dz <= reach; dz++)
            {
                for (int dx = -reach; dx <= reach; dx++)
                {
                    int x = c % sizeX + dx, z = c / sizeX + dz;
                    if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ)
                        continue;
                    int i = z * sizeX + x;
                    if (float.IsNaN(system.WaterLevel[i]))
                        continue;
                    var v = new Vector2(x + 0.5f, z + 0.5f) - at;
                    float a = Vector2.Dot(v, along) / (length * 0.5f);
                    // Teardrop: pointed upstream (narrowing toward a < 0), round downstream, as flow-shaped islands are.
                    float taper = a < 0f ? 1f + 1.2f * -a : 1f;
                    float b = Vector2.Dot(v, across) * taper / Mathf.Max(half, 0.5f);
                    float e = Mathf.Sqrt(a * a + b * b) * (1f + 0.3f * (float)warp.GetValue(x, 0.0, z));
                    if (e >= 1f)
                        continue;
                    float surface = Mathf.Lerp(crest, bed, e * e);
                    height[i] = Mathf.Max(height[i], surface);
                    if (height[i] >= system.WaterLevel[i])
                    {
                        // Above the water (that cell's own level, which falls along the bar): an island.
                        system.WaterLevel[i] = float.NaN;
                        system.ChannelOf[i] = -1;
                        system.Flow[i] = Vector2.zero;
                        islands++;
                    }
                }
            }
        }
        return placed.Count;
    }

    /// <summary>
    /// A river rising on the map (headwater) rises from springs; where they rise in a hollow, their water pools to the
    /// hollow's spill level before it flows on: every cell connected to a spring and lying below the filled surface
    /// becomes still water at that level, part of the river that leaves it. Returns the number of lake cells.
    /// </summary>
    private static int SpringLake(float[] natural, Standing standing, float[] inflow, bool[] worldSource, int sizeX, int sizeZ,
        TerrainChannelSettings p, RiverSystem system)
    {
        int n = natural.Length;
        bool InHollow(int i) => standing.InSpringHollow(i, natural[i]);
        var queue = new Queue<int>();
        var seen = new bool[n];
        int plan = -1;
        for (int i = 0; i < n; i++)
        {
            int x = i % sizeX, z = i / sizeX;
            bool edge = x == 0 || z == 0 || x == sizeX - 1 || z == sizeZ - 1;
            if (worldSource[i] && inflow[i] > 0f && !edge && InHollow(i))
            {
                seen[i] = true;
                queue.Enqueue(i);
            }
        }
        for (int i = 0; i < n && plan < 0; i++)
        {
            if (seen[i] && system.ChannelOf[i] >= 0)
                plan = system.ChannelOf[i];
        }
        if (plan < 0)
            plan = system.Channels.FindIndex(c => c.WorldRiver);
        int count = 0;
        while (queue.Count > 0)
        {
            int c = queue.Dequeue();
            system.WaterLevel[c] = standing.LevelAt(c);
            system.Still[c] = true;
            system.Flow[c] = Vector2.zero;
            system.ChannelOf[c] = plan;
            count++;
            GridMath.ForEachNeighbour(c, sizeX, sizeZ, nb =>
            {
                if (!seen[nb] && InHollow(nb))
                {
                    seen[nb] = true;
                    queue.Enqueue(nb);
                }
            });
        }
        return count;
    }

    /// <summary>Labels the connected areas where the filled surface lies above the ground (hollows) and finds each one's floor (its lowest ground).</summary>
    /// <param name="riverBed">Cells that are a running river's bed under its water (<see cref="RiverBodies"/>), no hollow.</param>
    private static void LabelHollows(float[] height, float[] filled, int sizeX, int sizeZ, out int[] hollowOf, out float[] hollowFloor,
        System.Func<int, bool> riverBed)
    {
        int hollowCount = GridMath.LabelRegions(i => filled[i] - height[i] > 1e-4f && !riverBed(i), sizeX, sizeZ, out hollowOf);
        hollowFloor = new float[hollowCount];
        for (int k = 0; k < hollowCount; k++)
            hollowFloor[k] = float.MaxValue;
        for (int i = 0; i < height.Length; i++)
        {
            if (hollowOf[i] >= 0)
                hollowFloor[hollowOf[i]] = Mathf.Min(hollowFloor[hollowOf[i]], height[i]);
        }
    }

    /// <summary>
    /// Lays the water around each channel's centre line: a disc of the channel's width, its edge roughened by bank
    /// noise, each cell taking the channel cell that gives it the deepest water. Depth falls from the centre to the
    /// bank; the bed is lowered to the water surface less that depth (ground is only ever lowered). Where the filled
    /// surface lies deeper above the ground than the channel's own depth the channel crosses a hollow: the lake model
    /// fills it where the hollow can hold a lake (<see cref="Layers.SurfaceWaterExtension.HoldsLake"/> at its spill level,
    /// #180); a hollow too shallow for one keeps the channel painted through it, so the water does not stop at its rim.
    /// Elsewhere high ground stays dry; on a world river's course (<paramref name="onCourse"/>) the whole width is cut.
    /// </summary>
    private static int Paint(float[] height, float[] filled, List<int> cells, float[] width, float[] depth, float[] depthBeforeScour, Standing standing, bool[] moving, float[] bankAmplitude, Vector2[] direction,
        int[] planOf, int sizeX, int sizeZ, TerrainChannelSettings p, RiverSystem system, bool[] onCourse, bool[] still, RiverBodies bodies = null, int[] branchFrom = null, int[] leavesBy = null)
    {
        int n = height.Length;
        var best = new float[n];
        var owner = new int[n];
        var ownerT = new float[n];
        for (int i = 0; i < n; i++)
        {
            best[i] = 0f;
            owner[i] = -1;
            ownerT[i] = float.MaxValue;
        }
        // On its way from the bank to the river it is handed over to, a channel's water has the river's level (issue #403).
        var handedLevel = new float[n];
        var handedPlan = new int[n];
        for (int i = 0; i < n; i++)
        {
            handedLevel[i] = float.MaxValue;
            handedPlan[i] = -1;
        }
        int inHollows = 0;
        // Each hollow's floor (the lowest ground in its connected filled area), to ask whether it can hold a lake.
        var lake = Environment.EnvironmentLayerDefOf.LL_SurfaceWater.GetModExtension<Layers.SurfaceWaterExtension>() ?? new Layers.SurfaceWaterExtension();
        LabelHollows(height, filled, sizeX, sizeZ, out int[] hollowOf, out float[] hollowFloor, i => bodies != null && bodies.Bound[i] && !still[i]);
        var bank = new Perlin(1.0 / p.bankNoiseWavelength, 2.0, 0.5, 2, Rand.Int, QualityMode.Medium);
        var shoalNoise = new Perlin(1.0 / p.shoalWavelength, 2.0, 0.5, 2, Rand.Int, QualityMode.Medium);
        foreach (int c in cells)
        {
            if (hollowOf[c] >= 0 && standing.HandedToLake(c, height[c], depthBeforeScour[c], lake.HoldsLake(hollowFloor[hollowOf[c]], filled[c])))
            {
                system.HandedToLake[c] = true;
                inHollows++;
                continue;
            }
            if (!moving[c])
            {
                system.Seep[c] = true;
                continue;
            }
            // A channel cell handed over to the river it lies in (RiverBodies, issue #403) is the river's water: wherever the
            // river's water reaches, the river's wins. The drawn bank is uneven and only known here, so the narrower channel
            // is drawn on along its hand-over until the river's water takes over, and a branch back to where it left the river.
            bool handedOver = bodies != null && bodies.Bound[c];
            Lay(c, c % sizeX, c / sizeX, handedOver);
            if (handedOver)
                LayAlong(c, c, bodies.Host[c], true);
            if (branchFrom != null && branchFrom[c] >= 0)
            {
                int wayOut = leavesBy?[branchFrom[c]] ?? branchFrom[c];
                if (wayOut != branchFrom[c])
                    Lay(c, wayOut % sizeX, wayOut / sizeX, true);
                LayAlong(c, wayOut == branchFrom[c] ? c : wayOut, branchFrom[c], false);
            }
        }
        // The channel cell's water laid as a disc around (cx, cz); a yielding disc loses every cell another channel's water reaches.
        void Lay(int c, int cx, int cz, bool yields)
        {
            float half = width[c] * 0.5f;
            int reach = Mathf.CeilToInt(DrawnReach(width[c], bankAmplitude[c]) + ChannelReach.HalfCell);
            for (int dz = -reach; dz <= reach; dz++)
            {
                for (int dx = -reach; dx <= reach; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ)
                        continue;
                    float edge = half * (1f + bankAmplitude[c] * (float)bank.GetValue(x, 0.0, z)) + ChannelReach.HalfCell;
                    float r = Mathf.Sqrt(dx * dx + dz * dz);
                    if (r >= edge)
                        continue;
                    // Water spreads over ground near its surface, not through high ground: banks, knobs and valley
                    // sides higher than this stay dry, so the channel narrows there and splits around islands.
                    // The channel is cut to its bankfull depth: its width came from the discharge (hydraulic geometry, where the banks
                    // are in balance with the flow), so the water takes the width it was given in ground up to that far above its surface.
                    // Banks stronger than the flow narrow it through the width itself (the gorge regime), not by refusing the cut here.
                    // Not on a world river's course: its line is prescribed and cut only one cell wide where the ground rises, so
                    // this test would leave all but that cell dry. A river holding its course through rising ground cuts its whole
                    // channel (invariant 13).
                    if (r > 0f && !onCourse[c] && height[z * sizeX + x] > filled[c] + depth[c])
                        continue;
                    float t = r / edge;
                    float d = depth[c] * (1f - t * t);
                    // Shoals are sampled per cell, so their edges follow the noise, not the channel's cells.
                    if (width[c] >= p.minShoalWidth)
                        d *= Mathf.Lerp(1f, p.shoalShare, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(p.shoalThreshold, p.shoalThreshold + 0.25f, (float)shoalNoise.GetValue(x, 0.0, z))));
                    d = Mathf.Max(p.minDepth, d);
                    int i = z * sizeX + x;
                    // A cell takes the water of the channel cell it lies nearest to across the channel (distance over
                    // the channel's own edge): a centre-line cell always keeps its own, never-rising level, and a
                    // river keeps the cells within its width against a creek joining it. A yielding disc counts as
                    // farther than any other channel's edge. A cell in a river's body takes the water of the river's cell the
                    // water was routed to there, wherever that reaches it (issue #403), before any other's: not the lower water of
                    // a cell further down the river, below a fall.
                    float rank = bodies != null && bodies.Bound[i] && bodies.Host[i] == c ? t - 1f : yields ? 1f + t : t;
                    if (rank < ownerT[i] || (rank == ownerT[i] && filled[c] < filled[owner[i]]))
                    {
                        best[i] = d;
                        owner[i] = c;
                        ownerT[i] = rank;
                    }
                }
            }
        }
        // The channel cell's water laid along the straight line between two cells (not those cells themselves), yielding.
        void LayAlong(int c, int from, int to, bool downstream)
        {
            int cx = from % sizeX, cz = from / sizeX, dx = to % sizeX - cx, dz = to / sizeX - cz;
            int steps = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz));
            for (int s = 1; s < steps; s++)
            {
                int x = cx + Mathf.RoundToInt(dx * (float)s / steps), z = cz + Mathf.RoundToInt(dz * (float)s / steps), at = z * sizeX + x;
                Lay(c, x, z, true);
                if (downstream && filled[c] < handedLevel[at])
                {
                    handedLevel[at] = filled[c];
                    handedPlan[at] = planOf[c];
                }
            }
        }
        // A single cell of water touching no other water is not a channel: bank noise and the bank-height test leave such specks
        // along the edge. The channel's own centre line keeps its cells.
        var speck = new bool[n];
        for (int i = 0; i < n; i++)
        {
            if (owner[i] < 0 || owner[i] == i)
                continue;
            bool joined = false;
            GridMath.ForEachNeighbour(i, sizeX, sizeZ, nb => joined |= owner[nb] >= 0);
            if (!joined)
            {
                // The diagonals count too: a stepped one-cell thread is joined corner to corner.
                int x = i % sizeX, z = i / sizeX;
                for (int dz = -1; dz <= 1 && !joined; dz++)
                {
                    for (int dx = -1; dx <= 1 && !joined; dx++)
                    {
                        int nx = x + dx, nz = z + dz;
                        joined = (dx != 0 || dz != 0) && nx >= 0 && nz >= 0 && nx < sizeX && nz < sizeZ && owner[nz * sizeX + nx] >= 0;
                    }
                }
            }
            speck[i] = !joined;
        }
        for (int i = 0; i < n; i++)
        {
            int c = owner[i];
            if (c < 0 || speck[i])
                continue;
            // Water never stands above the surface a cell drains at: below a fall, a cell the upper channel cell's disc reaches
            // (a hollow centre cell left to the lake model, say) keeps its own lower level rather than the water above the fall.
            float level = Mathf.Min(filled[c], filled[i]);
            if (handedPlan[i] == planOf[c])
                level = Mathf.Min(level, handedLevel[i]);
            system.WaterLevel[i] = level;
            system.Flow[i] = direction[c];
            system.ChannelOf[i] = planOf[c];
            height[i] = Mathf.Min(height[i], level - best[i]);
        }
        return inHollows;
    }
}
