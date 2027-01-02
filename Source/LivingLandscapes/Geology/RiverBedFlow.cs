using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;

namespace LivingLandscapes.Geology;

/// <summary>
/// Settings of the river bed made by moving water and sand (<see cref="RiverBedFlow"/>, issue #446). The laws are in
/// <see cref="Principles.MovingBed"/>; what stands here is how they are worked out, and the assumptions no law gives
/// (owner 2026-12-30, tracked in issue 446).
/// </summary>
public class RiverBedFlowSettings
{
    public bool enabled = true;

    /// <summary>Roughness (Manning's n) of the sand itself. The river's own n also holds its bends, bars and uneven banks, which are worked out here.
    /// 0.022 is the base value for 0.5 mm sand (Arcement and Schneider 1989, from a search extract).</summary>
    public float sandRoughness = 0.022f;
    /// <summary>Share of the bed that is gaps between the grains.</summary>
    public float porosity = 0.4f;
    /// <summary>Sideways mixing of the flow (<see cref="Principles.MovingBed.Mixing"/>).</summary>
    public float mixing = 0.15f;

    /// <summary>
    /// Grid cells across the river; the time grows with about the third power. At 8 the island in the middle of a river 185 m wide is lost and a delta's
    /// main river does not settle; from 12 on the bed no longer depends on the grid (tried at 8, 10, 12, 14, 16 and 24; issue 446).
    /// </summary>
    public float cellsAcross = 12f;
    /// <summary>A river with fewer grid cells across than this is too narrow to work out bars in, and keeps <see cref="RiverBedForm"/>'s section.
    /// The grid is never finer than the map. A rule, authorized by the owner 2026-12-30, tracked in issue 446.</summary>
    public float leastCellsAcross = 6f;
    /// <summary>A stretch shorter than this many widths keeps <see cref="RiverBedForm"/>'s section too: its two ends would touch. A rule, authorized with the one above.</summary>
    public float leastLengthWidths = 2f;

    /// <summary>The river above the map is taken to look like the river this many widths down: the bed at the top end copies that place.</summary>
    public float bedAboveFromWidths = 5f;
    /// <summary>In a short stretch that place lies at most this share of the way down.</summary>
    public float bedAboveWithinShare = 0.6f;
    /// <summary>Unevenness of the bed at the start, as a share of the mean depth: something for the first bars to grow from.</summary>
    public float startUnevenness = 0.2f;

    /// <summary>
    /// The bed has settled when it changes by less than this share of its own relief while the river moves enough sand to fill
    /// a stretch of itself one width long
    /// (<see cref="RiverBedFlow.Time"/>). Owner 2026-12-30: "Stop when the bed stops changing", at one tenth.
    /// </summary>
    public float settledChange = 0.1f;
    /// <summary>A bed whose bars keep travelling never settles: the longest it is worked on, in the same unit (owner 2026-12-30: 12).</summary>
    public float longestTime = 12f;

    /// <summary>Steps of the water for each step of the bed.</summary>
    public int waterSteps = 4;
    /// <summary>Largest change of the bed in one step, as a share of the mean depth.</summary>
    public float largestBedStep = 0.03f;
    /// <summary>
    /// Processor cores that work on one river together, at most. The result is the same to the last digit with any number of them. Chosen by timing (2026-12-31):
    /// three large rivers were done 1.9 to 3.1 times sooner in the game with six.
    /// </summary>
    public int threads = 6;
    /// <summary>A core is added for every so many grid cells: a small river is done sooner by fewer. It changes the time only, never the bed.</summary>
    public int cellsPerThread = 120;
    /// <summary>Water shallower than this share of the mean depth neither flows nor carries sand.</summary>
    public float filmShare = 0.01f;
}

/// <summary>
/// Water flowing over a bed of sand in a river of any outline, and the bed it leaves (issue #446). The water runs in two directions, piles up against
/// what stands in its way and keeps its momentum (shallow water equations); it carries sand by its speed, drops it where it slows, and turns it to
/// the inside wherever its path curves, around a bar as in a bend. Shallow places slow the water and catch sand: bars grow by themselves until
/// the slope of their sides sends as much sand back. The river runs at its highest level outside floods the whole time.
/// <para>
/// Real metres and seconds; one square grid, speeds on the cell sides, single precision, several cells at a time. The bed moves far slower than the water, so
/// each bed step stands for as much time as keeps the change small. Game-free, so the unit tests run it.
/// </para>
/// </summary>
public sealed class RiverBedFlow
{
    /// <summary>Empty cells round the river on the grid: the furthest neighbour a step reads lies two cells off.</summary>
    public const int Margin = 3;

    // Share of the longest stable step taken: the fastest wave crosses less than one cell a step, along x and y together.
    private const float WaterStep = 0.65f, BedWaveStep = 0.5f, SideSlopeStep = 0.15f;
    // Bed waves travel at about 6 q / h where the sand carried grows with the fifth power of speed.
    private const float BedWaveSpeed = 6f;
    // Cells shallower than this share of the mean depth do not set the bed's step: their exchange with the water is taken implicitly.
    private const float StepSettingDepth = 0.5f;
    private const float Still = 1e-5f;
    // Times the water's own starting time it runs before the sand is let go: 5 leaves less than 1% to come (e^-5).
    private const float Accelerates = 5f;

    private static readonly int Lanes = Vector<float>.Count;

    private readonly int columns;
    private readonly float cell, meanDepth, film, discharge, grain, fall, startsWithin, standsTo, evenCarried;
    // Sand that fills a stretch one width long to the mean depth, per metre of width (m^2): the measure of Time.
    private readonly float sectionFill;
    private readonly RiverBedFlowSettings settings;
    private readonly int[] cells, rowFrom, rowTo;
    private readonly bool[] river;
    // The river's own even fall; the bed above or below it; water depth; surface.
    private readonly float[] grade, bed, depth, surface;
    // Speeds on the west (u) and south (v) side of each cell, and in its middle; 1 where that side is open water.
    private float[] u, v, nextU, nextV;
    private readonly float[] middleU, middleV, openWest, openSouth, friction, nextDepth;
    // Sand in the water and turn of the sand's path by the spiral flow: now, next, and what the flow here would settle at.
    private float[] sand, nextSand, turn, nextTurn;
    private readonly float[] settledSand, settledTurn;
    private readonly float[] carried, perSpeed, downSlope, usedTurn, sandWest, sandSouth, change, slides, gradX, gradY;
    private readonly List<(int cell, float share)> sideWater = new List<(int, float)>();
    private int[] top = Array.Empty<int>(), bottom = Array.Empty<int>(), copyFrom = Array.Empty<int>(), aboveBottom = Array.Empty<int>();

    /// <summary>Time run, in the time the river's sand takes to fill a stretch of it one width long: width x mean depth / sand carried per metre of width.</summary>
    public float Time { get; private set; }
    public long WaterSteps { get; private set; }
    /// <summary>Whether <see cref="Run"/> ended because the bed settled (false: <see cref="RiverBedFlowSettings.longestTime"/>).</summary>
    public bool Settled { get; private set; }
    /// <summary>Whether the numbers ran away: the bed is then no result, and is not to be used.</summary>
    public bool Failed { get; private set; }
    /// <summary>Per whole unit of time: relief of the bed (standard deviation over mean depth) and its change since the last, as a share of that relief.</summary>
    public readonly List<(float relief, float change)> History = new List<(float, float)>();

    public IReadOnlyList<int> Cells => cells;
    /// <summary>The cells the river comes in through.</summary>
    public IReadOnlyList<int> Top => top;
    /// <summary>The cells it leaves through.</summary>
    public IReadOnlyList<int> Bottom => bottom;
    /// <summary>Water joining along the way, by the part each cell gets of it (m^3 / s; below 0: leaving).</summary>
    public IEnumerable<float> SideWater => sideWater.Select(w => w.share);
    /// <summary>Water depth (m) of a grid cell; next to nothing on a dry bar.</summary>
    public float DepthAt(int k) => depth[k];
    /// <summary>How far the bed of a grid cell stands above the even bed it began from (m; below 0: dug).</summary>
    public float RiseAt(int k) => bed[k];

    /// <param name="river">The river's cells on the grid, row by row, with <see cref="Margin"/> empty cells round them.</param>
    /// <param name="grade">Height of the river's even bed (m) per cell: its own fall along its course.</param>
    /// <param name="cell">Size of a grid cell (m, in the real river's width).</param>
    /// <param name="width">The river's mean width (m).</param>
    /// <param name="meanDepth">Its mean depth (m).</param>
    /// <param name="discharge">Water entering at the top (m^3 / s).</param>
    /// <param name="grain">Grain size of the sand (m).</param>
    public RiverBedFlow(bool[] river, int columns, float[] grade, float cell, float width, float meanDepth, float discharge, float grain, RiverBedFlowSettings settings)
    {
        this.columns = columns;
        this.cell = cell;
        this.meanDepth = meanDepth;
        this.discharge = discharge;
        this.grain = grain;
        this.settings = settings;
        film = settings.filmShare * meanDepth;
        sectionFill = width * meanDepth;
        fall = (float)Principles.SedimentTransport.FallVelocity(grain);
        standsTo = cell * MathF.Tan((float)Principles.SlopeStability.ReposeAngleDegrees * MathF.PI / 180f);
        int n = river.Length + Lanes;
        float[] New() => new float[n];
        this.river = new bool[n];
        Array.Copy(river, this.river, river.Length);
        this.grade = New();
        Array.Copy(grade, this.grade, grade.Length);
        bed = New(); depth = New(); surface = New(); u = New(); v = New(); nextU = New(); nextV = New();
        middleU = New(); middleV = New(); openWest = New(); openSouth = New(); friction = New(); nextDepth = New();
        sand = New(); nextSand = New(); turn = New(); nextTurn = New(); settledSand = New(); settledTurn = New();
        carried = New(); perSpeed = New(); downSlope = New(); usedTurn = New(); sandWest = New(); sandSouth = New(); change = New(); slides = New();
        gradX = New(); gradY = New();

        cells = Enumerable.Range(0, river.Length).Where(k => river[k]).ToArray();
        List<int> from = new List<int>(), to = new List<int>();
        float speed = discharge / (width * meanDepth);
        startsWithin = speed <= 0f ? 0f : meanDepth / ((float)Principles.FlowResistance.DragCoefficient(meanDepth, settings.sandRoughness) * speed);
        float load = Principles.MovingBed.SandShareOfWater(speed, meanDepth, (float)Principles.FlowResistance.DragCoefficient(meanDepth, settings.sandRoughness), grain) / (1f - settings.porosity);
        evenCarried = load * speed * meanDepth;
        foreach (int k in cells)
        {
            openWest[k] = river[k - 1] ? 1f : 0f;
            openSouth[k] = river[k - columns] ? 1f : 0f;
            gradX[k] = (river[k + 1] && river[k - 1] ? 0.5f : 1f) / cell;
            gradY[k] = (river[k + columns] && river[k - columns] ? 0.5f : 1f) / cell;
            depth[k] = meanDepth;
            sand[k] = settledSand[k] = load;
            // Runs of neighbouring cells, taken several at a time.
            if (to.Count > 0 && to[to.Count - 1] == k)
                to[to.Count - 1] = k + 1;
            else
            {
                from.Add(k);
                to.Add(k + 1);
            }
        }
        rowFrom = from.ToArray();
        rowTo = to.ToArray();
    }

    /// <summary>
    /// Where the water comes in and leaves. Both are rows of cells across the river; the level at the bottom end is held.
    /// </summary>
    /// <param name="copyFrom">For each cell of <paramref name="top"/>, the cell further down whose bed it copies.</param>
    /// <param name="aboveBottom">For each cell of <paramref name="bottom"/>, the cell just up the river: its sand runs on out over the end.</param>
    public void SetEnds(int[] top, int[] bottom, int[] copyFrom, int[] aboveBottom)
    {
        this.top = top;
        this.bottom = bottom;
        this.copyFrom = copyFrom;
        this.aboveBottom = aboveBottom;
    }

    /// <summary>Water joining along the way (m^3 / s; below 0: leaving), spread evenly over these cells.</summary>
    public void AddSideWater(IReadOnlyCollection<int> at, float water)
    {
        foreach (int k in at)
            sideWater.Add((k, water / at.Count));
    }

    /// <summary>Starts from an uneven bed (the same for the same seed) under a level surface.</summary>
    public void Roughen(int seed)
    {
        var random = new Random(seed);
        foreach (int k in cells)
        {
            bed[k] = (float)(settings.startUnevenness * meanDepth * (random.NextDouble() - 0.5));
            depth[k] = meanDepth - bed[k];
        }
    }

    /// <summary>Lets the river work on its bed until the bed has settled, or for <see cref="RiverBedFlowSettings.longestTime"/>.</summary>
    public void Run()
    {
        using RowTeam own = Together();
        Settle();
        team = null;
    }

    private void Settle()
    {
        var before = new float[cells.Length];
        Keep();
        // The water starts from standing still: first it takes up its speed, which the bed's drag sets over about h / (c_f U).
        for (float ran = 0f; ran < Accelerates * startsWithin && discharge > 0f;)
        {
            Middles();
            float dt = WaterTime();
            Water(dt);
            ran += dt;
        }
        CalmStillWater();
        for (int unit = 1; unit <= settings.longestTime && !Settled; unit++)
        {
            while (Time < unit && !Settled && !Failed)
                Step();
            if (Settled || Failed)
                return;
            float mean = 0f, square = 0f, moved = 0f;
            for (int i = 0; i < cells.Length; i++)
                mean += bed[cells[i]] / cells.Length;
            for (int i = 0; i < cells.Length; i++)
            {
                float z = bed[cells[i]] - mean, d = bed[cells[i]] - before[i];
                square += z * z;
                moved += d * d;
            }
            float relief = MathF.Sqrt(square / cells.Length), share = MathF.Sqrt(moved / Math.Max(square, 1e-12f));
            History.Add((relief / meanDepth, share));
            Settled = share < settings.settledChange;
            Keep();
        }

        void Keep()
        {
            for (int i = 0; i < cells.Length; i++)
                before[i] = bed[cells[i]];
        }
    }

    /// <summary>
    /// The uneven bed the river starts from stands for bumps its own sand has made, so each is as large as the water there moves sand, against the river's
    /// even flow (at most the whole bump). Where the water stands still nothing would ever work a bump away, and the random start would show on the map.
    /// </summary>
    private void CalmStillWater()
    {
        if (evenCarried <= 0f)
            return;
        Middles();
        WaterTime();
        SandLaws();
        foreach (int k in cells)
        {
            float calmed = bed[k] * (1f - Math.Min(1f, carried[k] / evenCarried));
            bed[k] -= calmed;
            depth[k] += calmed;
        }
    }

    /// <summary>Lets only the water run, over the bed as it is.</summary>
    public void RunWater(int steps)
    {
        using RowTeam own = Together();
        for (int i = 0; i < steps; i++)
        {
            Middles();
            Water(WaterTime());
        }
        team = null;
    }

    // The threads that share the rows while the river runs; without it the caller does them all.
    private RowTeam team;

    private RowTeam Together()
    {
        int threads = Math.Min(Math.Min(settings.threads, System.Environment.ProcessorCount), 1 + cells.Length / Math.Max(1, settings.cellsPerThread));
        return team = new RowTeam(threads, rowFrom.Length, r => rowTo[r] - rowFrom[r] + Lanes);
    }

    private void Rows(Action<int, int> work)
    {
        if (team == null)
            work(0, rowFrom.Length);
        else
            team.Run(work);
    }

    /// <summary>A few steps of the water, then one of the bed.</summary>
    private void Step()
    {
        float dt = WaterTime();
        for (int s = 0; s < settings.waterSteps; s++)
            Water(dt);
        MoveSand(dt * settings.waterSteps);
    }

    /// <summary>The drag of the bed everywhere, and the longest step the water allows: no wave crosses a whole cell.</summary>
    private float WaterTime()
    {
        var thinnest = new Vector<float>(film);
        var gravity = new Vector<float>((float)Principles.PhysicalConstants.Gravity);
        float top = 0f;
        Rows((from, to) =>
        {
            var fastest = Vector<float>.Zero;
            for (int r = from; r < to; r++)
            {
                for (int k = rowFrom[r]; k < rowTo[r]; k += Lanes)
                {
                    var h = Vector.Max(new Vector<float>(depth, k), thinnest);
                    Principles.MovingBed.Friction(h, settings.sandRoughness).CopyTo(friction, k);
                    fastest = Vector.Max(fastest, new Vector<float>(2f) * Vector.SquareRoot(gravity * h)
                        + Vector.Abs(new Vector<float>(middleU, k)) + Vector.Abs(new Vector<float>(middleV, k)));
                }
            }
            lock (cells)
            {
                for (int i = 0; i < Lanes; i++)
                    top = Math.Max(top, fastest[i]);
            }
        });
        return WaterStep * cell / top;
    }

    private void Water(float dt)
    {
        LetIn(dt);
        Rows((from, to) =>
        {
            for (int r = from; r < to; r++)
            {
                for (int k = rowFrom[r]; k < rowTo[r]; k += Lanes)
                    (new Vector<float>(depth, k) + new Vector<float>(bed, k) + new Vector<float>(grade, k)).CopyTo(surface, k);
            }
        });
        Momentum(u, v, openWest, 1, columns, nextU, dt);
        Momentum(v, u, openSouth, columns, 1, nextV, dt);
        (u, nextU) = (nextU, u);
        (v, nextV) = (nextV, v);
        Carry(dt);
        WaterSteps++;
    }

    /// <summary>
    /// Water in at the top, spread as a river's water is over its section: more where the bed lies deep under the one level the river above the map
    /// stands at. Side water. Shared out by the depth of each cell itself, a corner that leads nowhere filled up, got the more for it, and burst.
    /// </summary>
    private void LetIn(float dt)
    {
        float room = 0f, perArea = dt / (cell * cell), held = 0f;
        foreach (int k in top)
            held += depth[k];
        float level = LevelHolding(held);
        foreach (int k in top)
            room += Principles.FlowResistance.ConveyanceFloat(Math.Max(0f, level - bed[k]), 1f, 1f);
        foreach (int k in top)
            depth[k] += discharge * perArea * Principles.FlowResistance.ConveyanceFloat(Math.Max(0f, level - bed[k]), 1f, 1f) / Math.Max(room, 1e-12f);
        foreach ((int k, float share) in sideWater)
            depth[k] = Math.Max(0f, depth[k] + share * perArea);
    }

    /// <summary>The level over the river's even bed at which the top end's cells hold this much water together (sum of their depths, m).</summary>
    private float LevelHolding(float held)
    {
        // Bars that stand above the level hold none: leaving them out lowers it, until no more drop out.
        float level = float.MaxValue;
        for (int under = top.Length, before = -1; under != before && under > 0;)
        {
            float beds = 0f;
            int count = 0;
            foreach (int k in top)
            {
                if (bed[k] >= level)
                    continue;
                beds += bed[k];
                count++;
            }
            before = under;
            under = count;
            if (count > 0)
                level = (held + beds) / count;
        }
        return level;
    }

    /// <summary>At the bottom end the water stands at the river's own level, whatever has gathered there.</summary>
    private void HoldLevel()
    {
        foreach (int k in bottom)
            depth[k] = Math.Max(film, meanDepth - bed[k]);
    }

    /// <summary>
    /// The speed across one set of cell sides after a step: pushed down the surface's slope, carried along by the water itself, mixed sideways and
    /// braked by the bed. The land beside the river lends no drag: a closed side counts as moving like this one.
    /// </summary>
    /// <param name="own">The speed through these sides; <paramref name="other"/> the speed along them.</param>
    /// <param name="open">1 where a side has water on both sides of it.</param>
    /// <param name="along">Steps on the grid across the side; <paramref name="beside"/> along it.</param>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Momentum(float[] own, float[] other, float[] open, int along, int beside, float[] next, float dt)
    {
        var step = new Vector<float>(dt);
        var thinnest = new Vector<float>(film);
        var perCell = new Vector<float>(1f / cell);
        var perCellSquare = new Vector<float>(1f / (cell * cell));
        var push = new Vector<float>((float)Principles.PhysicalConstants.Gravity / cell);
        var half = new Vector<float>(0.5f);
        var quarter = new Vector<float>(0.25f);
        var four = new Vector<float>(4f);
        Rows((from, to) =>
        {
            for (int r = from; r < to; r++)
            {
                for (int k = rowFrom[r]; k < rowTo[r]; k += Lanes)
                {
                    Vector<float> here = new Vector<float>(own, k), level = new Vector<float>(surface, k), levelBack = new Vector<float>(surface, k - along);
                    // Depth over the side: the higher water over the higher bed.
                    var h = Vector.Max(level, levelBack) - Vector.Max(level - new Vector<float>(depth, k), levelBack - new Vector<float>(depth, k - along));
                    var flows = Vector.GreaterThan(h * new Vector<float>(open, k), thinnest);
                    h = Vector.Max(h, thinnest);
                    var across = quarter * (new Vector<float>(other, k) + new Vector<float>(other, k - along)
                        + new Vector<float>(other, k + beside) + new Vector<float>(other, k + beside - along));
                    Vector<float> back = Open(own, open, k - along, here), ahead = Open(own, open, k + along, here);
                    Vector<float> right = Open(own, open, k - beside, here), left = Open(own, open, k + beside, here);
                    var carriedAlong = Vector.Max(here, Vector<float>.Zero) * Rise(Open(own, open, k - 2 * along, back), back, here, ahead)
                        - Vector.Min(here, Vector<float>.Zero) * Rise(Open(own, open, k + 2 * along, ahead), ahead, here, back);
                    var carriedAcross = Vector.Max(across, Vector<float>.Zero) * Rise(Open(own, open, k - 2 * beside, right), right, here, left)
                        - Vector.Min(across, Vector<float>.Zero) * Rise(Open(own, open, k + 2 * beside, left), left, here, right);
                    var drag = half * (new Vector<float>(friction, k) + new Vector<float>(friction, k - along));
                    var speed = Vector.SquareRoot(here * here + across * across);
                    var mixed = Principles.MovingBed.Mixing(h, speed, drag, settings.mixing) * perCellSquare * (back + ahead + right + left - four * here);
                    var after = (here + step * (mixed - perCell * (carriedAlong + carriedAcross) - push * (level - levelBack)))
                        / (Vector<float>.One + step * drag * speed / h);
                    Vector.ConditionalSelect(flows, after, Vector<float>.Zero).CopyTo(next, k);
                }
            }
        });
    }

    /// <summary>The value at k where that side is open, else <paramref name="otherwise"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector<float> Open(float[] value, float[] open, int k, Vector<float> otherwise) =>
        Vector.ConditionalSelect(Vector.GreaterThan(new Vector<float>(open, k), Vector<float>.Zero), new Vector<float>(value, k), otherwise);

    /// <summary>Change of a carried value over the cell the water comes from, second order, without new peaks (van Leer 1974's limiter).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector<float> Rise(Vector<float> far, Vector<float> near, Vector<float> here, Vector<float> next)
    {
        var step = here - near;
        return step + new Vector<float>(0.5f) * (Limited(step, next - here) - Limited(near - far, step));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector<float> Limited(Vector<float> a, Vector<float> b)
    {
        var product = a * b;
        return Vector.ConditionalSelect(Vector.GreaterThan(product, Vector<float>.Zero), new Vector<float>(2f) * product / (a + b), Vector<float>.Zero);
    }

    /// <summary>Moves the water between the cells, and with it the sand it holds and the spiral flow, each settling toward what the flow here gives.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Carry(float dt)
    {
        var perCell = new Vector<float>(dt / cell);
        var step = new Vector<float>(dt);
        var falling = new Vector<float>(dt * fall);
        var thinnest = new Vector<float>(film);
        Rows((from, to) =>
        {
            for (int r = from; r < to; r++)
            {
                for (int k = rowFrom[r]; k < rowTo[r]; k += Lanes)
                {
                    Vector<float> h = new Vector<float>(depth, k), west = new Vector<float>(u, k), east = new Vector<float>(u, k + 1),
                        south = new Vector<float>(v, k), north = new Vector<float>(v, k + columns);
                    // Water in through each side; negative: out.
                    var fromWest = Upwind(west, Over(k - 1, k), Over(k, k - 1));
                    var fromEast = -Upwind(east, Over(k, k + 1), Over(k + 1, k));
                    var fromSouth = Upwind(south, Over(k - columns, k), Over(k, k - columns));
                    var fromNorth = -Upwind(north, Over(k, k + columns), Over(k + columns, k));
                    var after = Vector.Max(Vector<float>.Zero, h + perCell * (fromWest + fromEast + fromSouth + fromNorth));
                    after.CopyTo(nextDepth, k);

                    var deep = Vector.Max(h, thinnest);
                    // What came in, as a share of the water that is there after: the sand is mixed through that water and none is lost. Where more ran
                    // through than stays, the cell holds what came in.
                    var came = perCell * (Vector.Max(fromWest, Vector<float>.Zero) + Vector.Max(fromEast, Vector<float>.Zero)
                        + Vector.Max(fromSouth, Vector<float>.Zero) + Vector.Max(fromNorth, Vector<float>.Zero));
                    var share = perCell / Vector.Max(Vector.Max(after, came), thinnest);
                    var settling = falling / deep;
                    ((Mixed(sand) + settling * new Vector<float>(settledSand, k)) / (Vector<float>.One + settling)).CopyTo(nextSand, k);
                    var taking = step * Principles.MovingBed.SpiralGrowth(deep, new Vector<float>(friction, k)) * Vector.SquareRoot(west * west + south * south);
                    ((Mixed(turn) + taking * new Vector<float>(settledTurn, k)) / (Vector<float>.One + taking)).CopyTo(nextTurn, k);

                    Vector<float> Mixed(float[] value)
                    {
                        var own = new Vector<float>(value, k);
                        return own + share * (Vector.Max(fromWest, Vector<float>.Zero) * (new Vector<float>(value, k - 1) - own)
                            + Vector.Max(fromEast, Vector<float>.Zero) * (new Vector<float>(value, k + 1) - own)
                            + Vector.Max(fromSouth, Vector<float>.Zero) * (new Vector<float>(value, k - columns) - own)
                            + Vector.Max(fromNorth, Vector<float>.Zero) * (new Vector<float>(value, k + columns) - own));
                    }
                }
            }
        });
        // The river above the map is in balance with its bed.
        foreach (int k in top)
        {
            nextSand[k] = settledSand[k];
            nextTurn[k] = settledTurn[k];
        }
        (sand, nextSand) = (nextSand, sand);
        (turn, nextTurn) = (nextTurn, turn);
        Rows((from, to) =>
        {
            for (int r = from; r < to; r++)
                Array.Copy(nextDepth, rowFrom[r], depth, rowFrom[r], rowTo[r] - rowFrom[r]);
        });
        HoldLevel();
    }

    /// <summary>
    /// Depth of the water of the cells from <paramref name="k"/> on that stands over the bed of their neighbours from <paramref name="j"/> on: a step up
    /// in the bed holds back what lies below its top (Audusse and others 2004), as it does where the side's speed is worked out.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Vector<float> Over(int k, int j)
    {
        Vector<float> own = new Vector<float>(depth, k), stepTop = new Vector<float>(surface, j) - new Vector<float>(depth, j);
        return Vector.Min(own, Vector.Max(Vector<float>.Zero, new Vector<float>(surface, k) - stepTop));
    }

    /// <summary>What a speed through a side carries of a quantity, taken from the side it comes from.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector<float> Upwind(Vector<float> speed, Vector<float> behind, Vector<float> ahead) =>
        Vector.Max(speed, Vector<float>.Zero) * behind + Vector.Min(speed, Vector<float>.Zero) * ahead;

    private void Middles()
    {
        var half = new Vector<float>(0.5f);
        Rows((from, to) =>
        {
            for (int r = from; r < to; r++)
            {
                for (int k = rowFrom[r]; k < rowTo[r]; k += Lanes)
                {
                    (half * (new Vector<float>(u, k) + new Vector<float>(u, k + 1))).CopyTo(middleU, k);
                    (half * (new Vector<float>(v, k) + new Vector<float>(v, k + columns))).CopyTo(middleV, k);
                }
            }
        });
    }

    /// <summary>One step of the bed: sand settles from the water or is lifted, is swept to the inside of curves and slides down side slopes (Exner's balance).</summary>
    private void MoveSand(float waterTime)
    {
        Middles();
        SandLaws();
        SidewaysSand(middleV, u: true, sandWest, openWest, 1);
        SidewaysSand(middleU, u: false, sandSouth, openSouth, columns);
        var thinnest = new Vector<float>(film);
        var falling = new Vector<float>(fall);
        var perCell = new Vector<float>(1f / cell);
        Rows((from, to) =>
        {
            for (int r = from; r < to; r++)
            {
                for (int k = rowFrom[r]; k < rowTo[r]; k += Lanes)
                {
                    var wet = Vector.GreaterThan(new Vector<float>(depth, k), thinnest);
                    var settles = falling * (new Vector<float>(sand, k) - new Vector<float>(settledSand, k));
                    var arrives = perCell * (new Vector<float>(sandWest, k) - new Vector<float>(sandWest, k + 1)
                        + new Vector<float>(sandSouth, k) - new Vector<float>(sandSouth, k + columns));
                    (arrives + Vector.ConditionalSelect(wet, settles, Vector<float>.Zero)).CopyTo(change, k);
                }
            }
        });
        foreach (int k in top)
            change[k] = 0f;
        foreach (int k in bottom)
            change[k] = 0f;

        float bedTime = BedTime(out float meanCarried), largest = settings.largestBedStep * meanDepth;
        float water = 0f;
        foreach (int k in cells)
            water += depth[k];
        if (!float.IsFinite(water) || !float.IsFinite(meanCarried) || !float.IsFinite(bedTime))
        {
            Failed = true;
            return;
        }
        if (meanCarried <= 0f)
        {
            // Too weak to move its sand: the bed stays as it is.
            Settled = true;
            return;
        }
        Rows((from, to) =>
        {
            for (int r = from; r < to; r++)
            {
                for (int k = rowFrom[r]; k < rowTo[r]; k++)
                {
                    // The bed answers its own change within the step: what thin water lifts or drops falls off as it deepens or shoals.
                    float answer = depth[k] > film ? BedWaveSpeed * fall * settledSand[k] / depth[k] : 0f;
                    float d = Math.Max(-largest, Math.Min(largest, change[k] * bedTime / (1f + answer * bedTime)));
                    bed[k] += d;
                    if (depth[k] > film)
                        depth[k] = Math.Max(0.5f * film, depth[k] - d);
                }
            }
        });
        Slide();
        Time += bedTime * meanCarried / sectionFill;
        for (int i = 0; i < bottom.Length; i++)
            bed[bottom[i]] = bed[aboveBottom[i]];
        HoldLevel();
        CopyBedAbove();
    }

    /// <summary>
    /// Sand that stands steeper than its angle of repose (<see cref="Principles.SlopeStability.ReposeAngleDegrees"/>) slides down to its
    /// neighbour: a hole the water digs is filled from its sides, and none of the sand is lost.
    /// </summary>
    public void Slide()
    {
        bool slid = false, steep = false;
        Rows((from, to) =>
        {
            for (int r = from; r < to; r++)
            {
                for (int k = rowFrom[r]; k < rowTo[r]; k++)
                {
                    if ((openWest[k] > 0f && Excess(k, k - 1) > 0f) || (openSouth[k] > 0f && Excess(k, k - columns) > 0f))
                    {
                        Volatile.Write(ref steep, true);
                        return;
                    }
                }
            }
        });
        if (!steep)
            return;
        foreach (int k in cells)
        {
            if (openWest[k] > 0f)
                Between(k, k - 1);
            if (openSouth[k] > 0f)
                Between(k, k - columns);
        }
        if (!slid)
            return;
        foreach (int k in cells)
        {
            float d = slides[k];
            slides[k] = 0f;
            bed[k] += d;
            if (depth[k] > film)
                depth[k] = Math.Max(0.5f * film, depth[k] - d);
        }

        float Step(int a, int b) => bed[a] + grade[a] - bed[b] - grade[b];
        // How much more than the sand can stand at.
        float Excess(int a, int b) => Math.Abs(Step(a, b)) - standsTo;

        void Between(int a, int b)
        {
            float step = Step(a, b), over = Excess(a, b);
            if (!(over > 0f))
                return;
            // A cell has four neighbours: a quarter of the excess to each never slides past the angle of repose.
            float moved = 0.25f * Math.Sign(step) * over;
            slides[a] -= moved;
            slides[b] += moved;
            slid = true;
        }
    }

    /// <summary>What the flow in each cell would carry, and how its path and its side slopes turn that.</summary>
    private void SandLaws()
    {
        var thinnest = new Vector<float>(film);
        var still = new Vector<float>(Still);
        Rows((from, to) =>
        {
            for (int r = from; r < to; r++)
            {
                for (int k = rowFrom[r]; k < rowTo[r]; k += Lanes)
                {
                    Vector<float> x = new Vector<float>(middleU, k), y = new Vector<float>(middleV, k), h = new Vector<float>(depth, k), drag = new Vector<float>(friction, k);
                    Vector<float> perX = new Vector<float>(gradX, k), perY = new Vector<float>(gradY, k);
                    var speed = Vector.SquareRoot(x * x + y * y);
                    var moves = Vector.GreaterThan(h, thinnest) & Vector.GreaterThan(speed, still) & Vector.GreaterThan(perX, Vector<float>.Zero);
                    speed = Vector.Max(speed, still);
                    h = Vector.Max(h, thinnest);
                    var load = Vector.ConditionalSelect(moves, Principles.MovingBed.SandCarried(speed, drag, grain, settings.porosity), Vector<float>.Zero);
                    load.CopyTo(carried, k);
                    (load / speed).CopyTo(perSpeed, k);
                    (load / (speed * h)).CopyTo(settledSand, k);
                    (load / Vector.Max(Principles.MovingBed.SideSlopeFactor(speed, h, drag, grain), new Vector<float>(1e-3f))).CopyTo(downSlope, k);
                    var curvature = Principles.MovingBed.PathCurvature(x, y, speed,
                        perX * (Open(middleU, openWest, k + 1, 0, x) - Open(middleU, openWest, k, -1, x)),
                        perY * (Open(middleU, openSouth, k + columns, 0, x) - Open(middleU, openSouth, k, -columns, x)),
                        perX * (Open(middleV, openWest, k + 1, 0, y) - Open(middleV, openWest, k, -1, y)),
                        perY * (Open(middleV, openSouth, k + columns, 0, y) - Open(middleV, openSouth, k, -columns, y)));
                    // Water turning about itself: its bend, and the change of its speed across it (the bend parameter takes both).
                    var turning = perX * (Open(middleV, openWest, k + 1, 0, y) - Open(middleV, openWest, k, -1, y))
                        - perY * (Open(middleU, openSouth, k + columns, 0, x) - Open(middleU, openSouth, k, -columns, x));
                    // Where the speed drops fast enough across the bend the sharp-bend law leaves the gentle-curve one whole: the path is turned by at most 45 degrees.
                    var spiral = Vector.Min(Vector<float>.One, Vector.Max(-Vector<float>.One, Principles.MovingBed.SpiralTurn(h, drag, curvature)
                        * Principles.MovingBed.SharpBendShare(h, drag, curvature, turning / speed)));
                    Vector.ConditionalSelect(moves, spiral, Vector<float>.Zero).CopyTo(settledTurn, k);
                    Vector.ConditionalSelect(moves, new Vector<float>(turn, k), Vector<float>.Zero).CopyTo(usedTurn, k);
                }
            }
        });
    }

    /// <summary>The value of the cell at <paramref name="side"/> + <paramref name="offset"/> where that side is open, else <paramref name="otherwise"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector<float> Open(float[] value, float[] open, int side, int offset, Vector<float> otherwise) =>
        Vector.ConditionalSelect(Vector.GreaterThan(new Vector<float>(open, side), Vector<float>.Zero), new Vector<float>(value, side + offset), otherwise);

    /// <summary>
    /// Sand through one set of sides that does not go with the water: turned across the current by the spiral flow, to the left of its path where that turns
    /// left, and down the bed's slope.
    /// </summary>
    /// <param name="other">Speed in the cell's middle along the side.</param>
    /// <param name="u">The west sides (true) or the south sides.</param>
    private void SidewaysSand(float[] other, bool u, float[] through, float[] open, int back)
    {
        var half = new Vector<float>(u ? -0.5f : 0.5f);
        var slope = new Vector<float>(0.5f / cell);
        Rows((from, to) =>
        {
            for (int r = from; r < to; r++)
            {
                for (int k = rowFrom[r]; k < rowTo[r]; k += Lanes)
                {
                    var sideways = half * (new Vector<float>(usedTurn, k) * new Vector<float>(other, k)
                        + new Vector<float>(usedTurn, k - back) * new Vector<float>(other, k - back));
                    var swept = Upwind(sideways, new Vector<float>(perSpeed, k - back), new Vector<float>(perSpeed, k));
                    var slides = slope * (new Vector<float>(downSlope, k) + new Vector<float>(downSlope, k - back))
                        * (new Vector<float>(bed, k) - new Vector<float>(bed, k - back));
                    (new Vector<float>(open, k) * (swept - slides)).CopyTo(through, k);
                }
            }
        });
    }

    /// <summary>How long the bed may go on changing at this rate (s): no bed wave crosses more than part of a cell, no side slope overshoots.</summary>
    private float BedTime(out float meanCarried)
    {
        float time = Limit(true, out float sum);
        meanCarried = sum / cells.Length;
        // Only where no deep cell carries sand do the thin ones set it.
        return time < float.MaxValue ? time : Limit(false, out _);
    }

    private float Limit(bool deepOnly, out float sum)
    {
        // Added up in one order, so that the last digits do not depend on the number of threads.
        sum = 0f;
        foreach (int k in cells)
            sum += carried[k];
        float shortest = float.MaxValue;
        Rows((from, to) =>
        {
            float time = float.MaxValue;
            for (int r = from; r < to; r++)
            {
                for (int k = rowFrom[r]; k < rowTo[r]; k++)
                {
                    if (carried[k] <= 0f || (deepOnly && depth[k] <= StepSettingDepth * meanDepth))
                        continue;
                    float speed = carried[k] / perSpeed[k], settles = speed * depth[k] / fall;
                    time = Math.Min(time, BedWaveStep * cell * depth[k] / (BedWaveSpeed * carried[k] * (Math.Abs(usedTurn[k]) + cell / (settles + cell))));
                    time = Math.Min(time, SideSlopeStep * cell * cell / downSlope[k]);
                }
            }
            lock (cells)
                shortest = Math.Min(shortest, time);
        });
        return shortest;
    }

    /// <summary>The river above the map looks like the river on it: the bed at the top end takes the shape of the bed further down, at its own height.</summary>
    private void CopyBedAbove()
    {
        if (copyFrom.Length == 0)
            return;
        float mean = 0f;
        foreach (int k in copyFrom)
            mean += bed[k] / copyFrom.Length;
        for (int i = 0; i < top.Length; i++)
            bed[top[i]] = bed[copyFrom[i]] - mean;
    }
}
