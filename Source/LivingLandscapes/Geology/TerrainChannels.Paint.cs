using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace LivingLandscapes.Geology;

/// <summary>
/// Stage 6, carving: channels are cut into the ground at their water level (never rising downstream), and springs pool where a
/// headwater rises in a hollow. No bars are drawn: they form in the moving sand of the wider rivers. The sediment the
/// passes laid has already raised the bed and the water routed over it; ground stays dry where the water runs round it (issue #297).
/// </summary>
public static partial class TerrainChannels
{
    /// <summary>
    /// How far a channel reaches to either side of its centre line at its most (cells): half its width. The drawing step digs within this reach, and the routing surface across every river's width
    /// is brought to the river's level within it (issue #403): one figure for both.
    /// </summary>
    internal static float DrawnReach(float width) => width * 0.5f;

    /// <summary>
    /// How far a channel's water reaches from its centre line (cells): one figure for the
    /// drawing step and for the banks that may fall (<see cref="BankSlump"/>).
    /// </summary>
    internal static float DrawnEdge(float width) => DrawnReach(width) + ChannelReach.HalfCell;

    /// <summary>
    /// A river rising on the map (headwater) rises from springs; where they rise in a hollow, their water pools there before it flows on:
    /// every cell connected to a spring and lying below the filled surface becomes still water, part of the river that leaves it, at that
    /// river's level (<see cref="OrdinaryWater.SpringPool"/>). Returns the number of lake cells.
    /// </summary>
    private static int SpringLake(float[] natural, float[] height, Standing standing, float[] inflow, bool[] worldSource, int sizeX, int sizeZ,
        TerrainChannelSettings p, RiverSystem system)
    {
        int n = natural.Length;
        bool InHollow(int i) => standing.InSpringHollow(i, natural[i]);
        var springs = new List<int>();
        int plan = -1;
        for (int i = 0; i < n; i++)
        {
            int x = i % sizeX, z = i / sizeX;
            bool edge = x == 0 || z == 0 || x == sizeX - 1 || z == sizeZ - 1;
            if (worldSource[i] && inflow[i] > 0f && !edge && InHollow(i))
                springs.Add(i);
        }
        foreach (int i in springs)
        {
            if (plan < 0 && system.ChannelOf[i] >= 0)
                plan = system.ChannelOf[i];
        }
        if (plan < 0)
            plan = system.Channels.FindIndex(c => c.WorldRiver);
        List<(int cell, float level)> pool = OrdinaryWater.SpringPool(springs, sizeX, InHollow, standing.LevelAt, system.WaterLevel,
            height, (i, level) => standing.SpringPools(level, height[i]));
        foreach ((int c, float level) in pool)
        {
            system.WaterLevel[c] = level;
            system.Still[c] = true;
            system.Flow[c] = Vector2.zero;
            system.ChannelOf[c] = plan;
        }
        return pool.Count;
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
    /// noise, each cell taking the channel cell it lies nearest to. The bed's shape across the river is
    /// <see cref="RiverBedForm"/>'s: flat, leaning in bends, and in every river wide enough what its moving water and sand leave (<see cref="RiverBedFlow"/>); the bed is lowered to the water surface less that depth (ground is only ever lowered). Where the filled
    /// surface lies deeper above the ground than the channel's own depth the channel crosses a hollow: the lake model
    /// fills it where the hollow can hold a lake (<see cref="Layers.SurfaceWaterExtension.HoldsLake"/> at its spill level,
    /// #180); a hollow too shallow for one keeps the channel painted through it, so the water does not stop at its rim.
    /// Elsewhere high ground stays dry; on a world river's course (<paramref name="onCourse"/>) the whole width is cut.
    /// </summary>
    private static int Paint(float[] height, float[] filled, List<int> cells, float[] width, float[] depth, float[] depthBeforeScour, Standing standing, bool[] moving, Vector2[] direction,
        int[] planOf, int sizeX, int sizeZ, TerrainChannelSettings p, RiverSystem system, bool[] onCourse, bool[] still, int[] main, int[] receiver, RiverFlow riverFlow, RiverBodies bodies = null, int[] branchFrom = null, float[] branchShare = null, int[] leavesBy = null, int[] secondary = null)
    {
        int n = height.Length;
        RiverBedForm.FollowTheWater(cells, main, receiver, branchFrom, branchShare, riverFlow.Water, out int[] stem, out int[] on);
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
        int[] handedPlan = new int[n], handedBy = new int[n];
        for (int i = 0; i < n; i++)
        {
            handedLevel[i] = float.MaxValue;
            handedPlan[i] = -1;
        }
        int inHollows = 0;
        // Each hollow's floor (the lowest ground in its connected filled area), to ask whether it can hold a lake.
        var lake = Environment.EnvironmentLayerDefOf.LL_SurfaceWater.GetModExtension<Layers.SurfaceWaterExtension>() ?? new Layers.SurfaceWaterExtension();
        LabelHollows(height, filled, sizeX, sizeZ, out int[] hollowOf, out float[] hollowFloor, i => bodies != null && bodies.Bound[i] && !still[i]);
        var bed = new RiverBedForm(cells, stem, direction, width, depthBeforeScour, sizeX, p.Geometry, p.flowSmoothingSteps,
            p.sediment.grains[p.sediment.grains.Count / 2].diameter);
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
        // Water spreads over ground near its surface, not through high ground: banks, knobs and valley
        // sides higher than this stay dry, so the channel narrows there and splits around islands.
        // The channel is cut to its bankfull depth: its width came from the discharge (hydraulic geometry, where the banks
        // are in balance with the flow), so the water takes the width it was given in ground up to that far above its surface.
        // Banks stronger than the flow narrow it through the width itself (the gorge regime), not by refusing the cut here.
        // Not on a world river's course: its line is prescribed and cut only one cell wide where the ground rises, so
        // this test would leave all but that cell dry. A river holding its course through rising ground cuts its whole
        // channel (invariant 13).
        bool TooHigh(int c, int i, float r) => r > 0f && !onCourse[c] && height[i] > filled[c] + depth[c];
        // The channel cell's water laid as a disc around (cx, cz); a yielding disc loses every cell another channel's water reaches, but
        // for the channel's own cell, which only the river's cell it is handed over to takes.
        void Lay(int c, int cx, int cz, bool yields)
        {
            int reach = Mathf.CeilToInt(DrawnReach(width[c]) + ChannelReach.HalfCell);
            for (int dz = -reach; dz <= reach; dz++)
            {
                for (int dx = -reach; dx <= reach; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ)
                        continue;
                    int i = z * sizeX + x;
                    float edge = DrawnEdge(width[c]);
                    float r = Mathf.Sqrt(dx * dx + dz * dz);
                    if (r >= edge || TooHigh(c, i, r))
                        continue;
                    float t = r / edge;
                    float d = bed.DepthAt(c, direction[c].x * dz - direction[c].y * dx, r, edge);
                    // A junction's scour hole is a bowl of its own in that bed.
                    if (depth[c] > depthBeforeScour[c])
                        d = Mathf.Max(d, depth[c] * (1f - t * t));
                    d = Mathf.Max(p.minDepth, d);
                    // A cell takes the water of the channel cell it lies nearest to across the channel (distance over
                    // the channel's own edge): a centre-line cell always keeps its own, never-rising level, and a
                    // river keeps the cells within its width against a creek joining it. A yielding disc counts as
                    // farther than any other channel's edge. A cell in a river's body takes the water of the river's cell the
                    // water was routed to there, wherever that reaches it (issue #403), before any other's: not the lower water of
                    // a cell further down the river, below a fall. A channel's own cell handed over there yields to that cell only.
                    float rank = bodies != null && bodies.Bound[i] && bodies.Host[i] == c ? t - 1f : yields && i != c ? 1f + t : t;
                    if (rank < ownerT[i] || (rank == ownerT[i] && filled[c] < filled[owner[i]]))
                    {
                        best[i] = d;
                        owner[i] = c;
                        ownerT[i] = rank;
                    }
                }
            }
        }
        // The channel cell's water laid along the way between two cells of a river's water (not those cells themselves), yielding.
        void LayAlong(int c, int from, int to, bool downstream)
        {
            foreach (int at in bodies?.Between(from, to, filled, filled[c], out _) ?? new List<int>())
            {
                Lay(c, at % sizeX, at / sizeX, true);
                if (downstream && filled[c] < handedLevel[at])
                {
                    handedLevel[at] = filled[c];
                    handedPlan[at] = planOf[c];
                    handedBy[at] = c;
                }
            }
        }
        // A single cell of water touching no other water is not a channel: the bank-height test leaves such specks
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
        var hole = new float[n];
        BlendSections();
        bool[] bar = MovingSand();
        float[] ordinary = OrdinaryLevels(out bool[] dryArm);
        // Where each channel cell's water stands on an ordinary day. A river whose bed was worked out falls by one depth along it, as its bed was.
        float[] OrdinaryLevels(out bool[] dry)
        {
            var full = (float[])depthBeforeScour.Clone();
            foreach (RiverBedReach reach in system.MovingBeds)
            {
                foreach (int c in reach.Channel)
                    full[c] = reach.MeanDepth;
            }
            var deepest = (float[])full.Clone();
            foreach (RiverBedReach reach in system.MovingBeds)
            {
                foreach (int i in reach.MapCells)
                {
                    if (owner[i] >= 0)
                        deepest[owner[i]] = Mathf.Max(deepest[owner[i]], best[i]);
                }
            }
            return OrdinaryWater.Levels(cells, receiver, secondary, RiverBedForm.RiverOf(cells, stem, n), filled, full, deepest, c => still[c] || system.HandedToLake[c],
                d => p.Geometry.DepthAtFlowShare(d, p.OrdinaryFlow), p.minDepth, out dry);
        }
        // The bed between two sections of one river runs smoothly from the one to the other: every section whose disc reaches a cell
        // counts there, less the farther off it lies and not at all at its own edge. A section alone would end in a step in the bed
        // where the next one's cells begin. Each river keeps to its own sections; a junction's scour holes stay the deepest there.
        void BlendSections()
        {
            int[] river = RiverBedForm.RiverOf(cells, stem, n);
            float[] sum = new float[n], weight = new float[n];
            foreach (int c in cells)
            {
                if (!moving[c] || system.HandedToLake[c])
                    continue;
                int cx = c % sizeX, cz = c / sizeX, reach = Mathf.CeilToInt(DrawnReach(width[c]) + ChannelReach.HalfCell);
                for (int z = Mathf.Max(0, cz - reach); z <= Mathf.Min(sizeZ - 1, cz + reach); z++)
                {
                    for (int x = Mathf.Max(0, cx - reach); x <= Mathf.Min(sizeX - 1, cx + reach); x++)
                    {
                        int i = z * sizeX + x, dx = x - cx, dz = z - cz;
                        if (owner[i] < 0 || river[owner[i]] != river[c])
                            continue;
                        float edge = DrawnEdge(width[c]);
                        float r = Mathf.Sqrt(dx * dx + dz * dz);
                        if (r >= edge || TooHigh(c, i, r))
                            continue;
                        float t = r / edge, near = 1f - t * t, share = near * near, left = direction[c].x * dz - direction[c].y * dx;
                        sum[i] += share * bed.DepthAt(c, left, Mathf.Abs(left), edge);
                        weight[i] += share;
                        if (depth[c] > depthBeforeScour[c])
                            hole[i] = Mathf.Max(hole[i], depth[c] * near);
                    }
                }
            }
            for (int i = 0; i < n; i++)
            {
                if (weight[i] > 0f)
                    best[i] = Mathf.Max(p.minDepth, Mathf.Max(hole[i], sum[i] / weight[i]));
            }
        }
        // A river wide enough to work it out in gets the bed its own water and sand leave (issue #446) instead of a section drawn across it.
        // Returns the bars that stand dry.
        bool[] MovingSand()
        {
            var dry = new bool[n];
            system.MovingBeds.Clear();
            if (!p.movingBed.enabled)
                return dry;
            float grain = p.sediment.grains[p.sediment.grains.Count / 2].diameter / 1000f;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            RiverBedForm.SideArms(cells, receiver, on, branchFrom, branchShare, out int[] side, out float[] sideShare);
            List<RiverBedReach> reaches = RiverBedReach.Find(cells, c => moving[c] && !system.HandedToLake[c] && !still[c], owner, stem, on, width,
                depthBeforeScour, riverFlow.Water, sizeX, sizeZ, p.Geometry, grain, p.movingBed, side, sideShare);
            // Each river works on a grid of its own and touches nothing of the others or of the game: side by side they come out the same as in turn.
            // Several processor cores share each river (movingBed.threads), so only as many rivers run at a time as there are cores for.
            var together = new System.Threading.Tasks.ParallelOptions
            {
                MaxDegreeOfParallelism = System.Math.Max(1, System.Environment.ProcessorCount / System.Math.Max(1, p.movingBed.threads)),
            };
            System.Threading.Tasks.Parallel.ForEach(reaches, together, reach =>
            {
                reach.Flow.Roughen(reach.FirstCell);
                reach.Flow.Run();
            });
            foreach (RiverBedReach reach in reaches)
            {
                if (reach.Flow.Failed)
                {
                    // Not a bed to draw: these cells keep the section drawn across the river. Said in the log, never passed over.
                    Log.Warning($"[LivingLandscapes] River bed from moving sand (issue 446) at ({reach.FirstCell % sizeX},{reach.FirstCell / sizeX}) FAILED, its drawn section stands: {reach.Describe()}");
                    continue;
                }
                // The map draws no water shallower than minDepth: what is shallower is drawn at that depth or dry, whichever is nearer (a stand-in for
                // drawing any depth, tracked in issue 446).
                float drawn = Mathf.Max(p.movingBed.filmShare * reach.MeanDepth, 0.5f * p.minDepth);
                foreach (int i in reach.MapCells)
                {
                    float d = reach.DepthAt(i);
                    if (float.IsNaN(d))
                        continue;
                    // The line the river was planned along too: where a bar has grown over it the water runs beside it.
                    dry[i] = d <= drawn && hole[i] <= 0f;
                    best[i] = Mathf.Max(p.minDepth, Mathf.Max(hole[i], d));
                    reach.Moved.Add((i, reach.MeanDepth - d));
                }
                system.MovingBeds.Add(reach);
                Log.Message($"[LivingLandscapes] River bed from moving sand (issue 446) at ({reach.FirstCell % sizeX},{reach.FirstCell / sizeX}): {reach.Describe()}, {watch.ElapsedMilliseconds} ms for all rivers so far.");
            }
            return dry;
        }
        // The everyday level of the river whose bed a cell is, also where that lies too low to wet it; none on a dry sandbar or in an arm without water.
        var everyday = new float[n];
        System.Array.Fill(everyday, float.NaN);
        for (int i = 0; i < n; i++)
        {
            int c = owner[i];
            if (c < 0 || speck[i])
                continue;
            system.Bed[i] = true;
            if (bar[i])
            {
                // A bar as high as the river: sand level with the water, and no water on it.
                height[i] = Mathf.Min(height[i], Mathf.Min(filled[c], filled[i]));
                continue;
            }
            // Water never stands above the surface a cell drains at: below a fall, a cell the upper channel cell's disc reaches
            // (a hollow centre cell left to the lake model, say) keeps its own lower level rather than the water above the fall.
            int at = RiverBedForm.LowestAsNear(c, i, Mathf.Min(height[i], filled[c] - best[i]), receiver, moving, planOf, filled, depth, sizeX);
            float level = Mathf.Min(filled[at], filled[i]);
            if (handedPlan[i] == planOf[c])
            {
                level = handedLevel[i];
                at = handedBy[i];
            }
            float low = Mathf.Min(ordinary[at], level);
            bool noWater = dryArm[at];
            if (planOf[i] == planOf[c] && handedPlan[i] != planOf[c] && !float.IsNaN(ordinary[i]))
            {
                // On the river's own line the water stands at its level there, not at that of the wider section up or down the line whose bed this is.
                low = Mathf.Min(ordinary[i], level);
                noWater = dryArm[i];
            }
            else if (!float.IsNaN(ordinary[i]))
                low = Mathf.Min(low, ordinary[i]);
            float falls = level - low, water = best[i] - falls;
            height[i] = Mathf.Min(height[i], level - best[i]);
            if (!noWater)
                everyday[i] = low;
            if (noWater || falls > 0f && water < 0.5f * p.minDepth)
                continue; // a side arm without water, a bar or the river's edge, dry at the ordinary level
            system.WaterLevel[i] = low;
            system.Flow[i] = direction[c];
            system.ChannelOf[i] = planOf[c];
            // The map draws no water shallower than minDepth (the stand-in above, tracked in issue 446).
            height[i] = Mathf.Min(height[i], low - Mathf.Min(best[i], p.minDepth));
        }
        StreamsOverBars();
        ReportDryArms();
        // How many lesser arms stand dry, and how wide they are.
        void ReportDryArms()
        {
            int arms = 0;
            var dryWidths = new List<float>();
            foreach (int c in cells)
            {
                int arm = secondary == null ? -1 : secondary[c];
                if (arm < 0 || !moving[arm])
                    continue;
                arms++;
                if (dryArm[arm])
                    dryWidths.Add(width[arm]);
            }
            if (arms > 0)
                Log.Message(System.FormattableString.Invariant($"[LivingLandscapes] Side arms at the ordinary level: {dryWidths.Count} of {arms} dry, drawn widths {string.Join(", ", dryWidths.Select(w => w.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)))} cells."));
        }
        // A stream that came out at the bank of the full river runs on over its dry bed to the water and cuts its depth into it: the lowest way or,
        // where a bar lies over its own line farther up, along its own bed.
        void StreamsOverBars()
        {
            bool Wet(int i) => !float.IsNaN(system.WaterLevel[i]);
            GridMath.LabelRegions(Wet, sizeX, sizeZ, out int[] body, diagonals: true);
            var without = new List<string>();
            var backed = new List<string>();
            var filledPools = new List<string>();
            foreach (int c in cells)
            {
                while (RunsOn(c)) { }
            }
            // Carries the stream on to the river's water. True when it did: another bar may lie farther up its line.
            bool RunsOn(int c)
            {
                int to = receiver[c], from = c;
                if (!moving[c] || dryArm[c] || system.HandedToLake[c] || to < 0 || planOf[to] == planOf[c] || !moving[to] || system.HandedToLake[to])
                    return false;
                // The river's bar may lie over the stream's last cells too.
                while (!Wet(from) && main[from] >= 0 && planOf[main[from]] == planOf[c])
                    from = main[from];
                float start = Wet(from) ? system.WaterLevel[from] : height[from];
                int own = Wet(from) ? body[from] : -1;
                // The river's running water: where its line next meets water, for a bar may lie over the line here. None before the map's edge: both leave there.
                int river = to;
                while (river >= 0 && !Wet(river) && !system.HandedToLake[river])
                    river = receiver[river];
                if (river >= 0 && !Wet(river) && !Wet(from))
                    without.Add(System.FormattableString.Invariant($"({from % sizeX},{from / sizeX}) at {start:F2} m, where the river runs into a lake at ({river % sizeX},{river / sizeX})"));
                if (river < 0 || !Wet(river))
                    return false;
                int running = body[river];
                List<int> ownLine = null;
                if (own == running)
                {
                    // The river's water reaches the stream's last cells, but the stream's own may end at a bar lying over its line farther up.
                    // There it stays in its own bed: the lowest way could lead across a bend.
                    while (main[from] >= 0 && planOf[main[from]] == planOf[c] && !system.HandedToLake[from] && (!Wet(from) || body[from] == running))
                        from = main[from];
                    if (!Wet(from) || body[from] == running || system.HandedToLake[from])
                        return false;
                    own = body[from];
                    start = system.WaterLevel[from];
                    ownLine = new List<int>();
                    for (int i = receiver[from]; ownLine.Count == 0 || body[ownLine[ownLine.Count - 1]] != running; i = receiver[i])
                        ownLine.Add(i);
                }
                // A pool on the bar is no end: the stream runs on through it.
                // It can stand as high as its own last water, or as the river does where it arrives.
                float highest = start;
                foreach (float riverHere in new[] { ordinary[to], everyday[from] })
                {
                    if (riverHere > highest) // not where the river has no level (NaN)
                        highest = riverHere;
                }
                List<int> way = ownLine ?? OrdinaryWater.WayOverBed(from, sizeX, height, i => system.Bed[i], i => body[i] == running, system.WaterLevel, highest);
                if (way.Count == 0)
                    without.Add(System.FormattableString.Invariant($"({from % sizeX},{from / sizeX}) at {start:F2} m, river ({to % sizeX},{to / sizeX}) at {ordinary[to]:F2} m"));
                if (way.Count > 0 && !Wet(from))
                    way.Insert(0, from);
                if (way.Count < 2)
                    return false;
                // Water it still has to run into stands higher than the stream's last water: it backs up into the stream's mouth.
                float needed = OrdinaryWater.Ahead(way, system.WaterLevel)[0];
                bool backsUp = needed > start;
                // Where no lower way is left, or the stream keeps to its own bed, it has risen over the river's level here.
                bool shutIn = needed > highest;
                float[] surface = OrdinaryWater.OverBed(way, height, system.WaterLevel, start);
                float deep = Mathf.Max(p.minDepth, p.Geometry.DepthAtFlowShare(depthBeforeScour[c], p.OrdinaryFlow));
                float edge = DrawnEdge(width[c]);
                var nearest = new Dictionary<int, (float t, int k)>();
                for (int k = 0; k < way.Count - 1; k++)
                    Reach(way[k], k, nearest, edge);
                foreach (KeyValuePair<int, (float t, int k)> cell in nearest)
                {
                    (float t, int k) = cell.Value;
                    int i = cell.Key, a = k == 0 ? from : way[k - 1], b = way[k + 1];
                    // Beside the way, water the river backs up stands no higher than the river itself does here.
                    float here = backsUp && !shutIn && t > 0f && everyday[i] < surface[k] ? everyday[i] : surface[k];
                    system.WaterLevel[i] = here;
                    system.Flow[i] = new Vector2(b % sizeX - a % sizeX, b / sizeX - a / sizeX).normalized;
                    system.ChannelOf[i] = planOf[c];
                    height[i] = Mathf.Min(height[i], here - Mathf.Max(p.minDepth, RiverBedForm.StraightDepth(p.Geometry, width[c], deep, t * edge, edge)));
                }
                // A pool on the way fills to what its water has to run into. Bed beside it floods only where the river's own level there covers it.
                for (int k = 0; k < way.Count - 1; k++)
                {
                    int pool = body[way[k]];
                    if (pool < 0 || pool == own || system.WaterLevel[way[k]] >= surface[k])
                        continue;
                    filledPools.Add(System.FormattableString.Invariant($"({way[k] % sizeX},{way[k] / sizeX}) from {system.WaterLevel[way[k]]:F2} m to {surface[k]:F2} m"));
                    var risen = new List<int>();
                    for (int i = 0; i < n; i++)
                    {
                        if (body[i] != pool || system.WaterLevel[i] > surface[k])
                            continue;
                        system.WaterLevel[i] = surface[k];
                        risen.Add(i);
                    }
                    Flood(risen, surface[k]);
                }
                if (backsUp)
                {
                    float over = BackUp(own, c, needed, nearest.Keys);
                    int meets = way[way.Count - 1];
                    backed.Add(System.FormattableString.Invariant($"{needed - start:F2} m at ({from % sizeX},{from / sizeX}), {(own < 0 ? "dry" : "wet")}{(shutIn ? ", shut in" : "")}, from {start:F2} m to {needed:F2} m, meets water at ({meets % sizeX},{meets / sizeX}); river here {everyday[from]:F2} m{(over > 0f ? $", {over:F2} m ABOVE the stream's full level" : "")}"));
                }
                GridMath.LabelRegions(Wet, sizeX, sizeZ, out body, diagonals: true);
                return body[from] == body[river];
            }
            if (without.Count > 0)
                Log.Message($"[LivingLandscapes] Streams that end on a river's dry bed without a way to its water: {string.Join("; ", without)}.");

            if (backed.Count > 0)
                Log.Message(System.FormattableString.Invariant($"[LivingLandscapes] The river backs up into {backed.Count} stream mouths, {string.Join("; ", backed)}."));

            if (filledPools.Count > 0)
                Log.Message($"[LivingLandscapes] Pools on a stream's way over the dry bed that fill to the water ahead: {string.Join("; ", filledPools)}.");

            // The water of a stream's mouth stands at the river's level, also over the dry bed beside it that lies lower than the river's level there.
            // Returns how far (m) it then stands above the level of the full stream, at most.
            float BackUp(int own, int c, float level, IEnumerable<int> onTheWay)
            {
                var mouth = new List<int>(onTheWay);
                float over = Mathf.Max(0f, level - filled[c]);
                for (int i = 0; i < n && own >= 0; i++)
                {
                    if (body[i] != own || system.ChannelOf[i] != planOf[c])
                        continue;
                    system.WaterLevel[i] = Mathf.Max(system.WaterLevel[i], level);
                    over = Mathf.Max(over, level - filled[i]);
                    mouth.Add(i);
                }
                Flood(mouth, level);
                return over;
            }

            // Risen water spreads over the dry bed that joins it and lies lower, nowhere above the river's level there.
            void Flood(List<int> risen, float level)
            {
                foreach ((int i, float here, int via) in OrdinaryWater.BackedUp(risen, level, sizeX, height, everyday, i => system.Bed[i] && !Wet(i), p.minDepth))
                {
                    system.WaterLevel[i] = here;
                    system.Flow[i] = system.Flow[via];
                    system.ChannelOf[i] = system.ChannelOf[via];
                    height[i] = Mathf.Min(height[i], here - p.minDepth);
                }
            }

            // The dry bed within a stream's drawn width of its way, each cell by the nearest cell of the way.
            void Reach(int at, int k, Dictionary<int, (float t, int k)> nearest, float edge)
            {
                int reach = Mathf.CeilToInt(edge);
                for (int dz = -reach; dz <= reach; dz++)
                {
                    for (int dx = -reach; dx <= reach; dx++)
                    {
                        int x = at % sizeX + dx, z = at / sizeX + dz, i = z * sizeX + x;
                        float t = Mathf.Sqrt(dx * dx + dz * dz) / edge;
                        if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ || t >= 1f && i != at || !system.Bed[i] || Wet(i))
                            continue;
                        if (!nearest.TryGetValue(i, out (float t, int k) known) || t < known.t)
                            nearest[i] = (t, k);
                    }
                }
            }
        }
        return inHollows;
    }
}
