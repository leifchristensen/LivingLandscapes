using System;
using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>What a river's floods lay beside it (issue #447). Tuning values; the laws are in Principles.Floods.</summary>
public class FloodPlainSettings
{
    /// <summary>Floods a year that fill the channel to its bank: one in 1.5 years (Wolman and Leopold 1957: every year or every other year).</summary>
    public float floodsPerYear = 1f / 1.5f;

    /// <summary>
    /// Metres one flood lays at the bank: 3 to 10 mm measured on the Ebro (Cabezas et al. 2010), 2 to 35 mm in great floods (Wolman and
    /// Leopold 1957). One value for every river is an assumption.
    /// </summary>
    public float depositPerFlood = 0.005f;

    /// <summary>Speed of the water away from the bank over the plain, as a share of the river's own (Pizzuto 2008, in Han et al. 2025).</summary>
    public float overbankSpeedShare = 0.1f;

    /// <summary>Manning's roughness of the plain (Han et al. 2025).</summary>
    public float plainManning = 0.075f;
}

/// <summary>
/// The ground each stretch of river floods (issue #447). Of one river, ground belongs to the cell whose bank is nearest over ground
/// the flood can cross, so water does not jump a ridge, and there is no fixed reach: a deposit thins away from the bank by the
/// settling law, and a bank grows only by the floods that still top it. The floods
/// themselves are one sheet over the plains of all rivers (<see cref="Sheet"/>).
/// </summary>
public sealed class FloodPlains
{
    private readonly List<int>[] bed;
    private readonly List<(int cell, float fromBank)>[] beside;
    private readonly float[] stageRise, depth, speed, water;
    private readonly bool[] head;
    private readonly int[] owner, bedOf, receiver;
    private readonly int sizeX;
    private readonly float[] distance;
    private readonly SedimentSettings p;
    private readonly float[][] shares, lengths, suspended;
    private readonly Func<float, float> channelRoughness;

    /// <summary>The sheet of flood water each cell lies under (<see cref="Sheet"/>), 0 where no flood comes.</summary>
    public int[] SheetOf { get; private set; }

    /// <summary>The cells of the river's bed at a river cell: those within its width that lie nearest to it.</summary>
    public List<int> Bed(int c) => bed[c] ?? NoBed;

    /// <summary>The ground beside a river cell that its floods can reach, each cell with its distance from the bank (cells).</summary>
    public List<(int cell, float fromBank)> Beside(int c) => beside[c] ?? NoGround;

    private static readonly List<int> NoBed = new List<int>();
    private static readonly List<(int cell, float fromBank)> NoGround = new List<(int cell, float fromBank)>();

    /// <summary>
    /// True for ground behind the cell where a river begins: no water comes in from upstream, so its floods lay nothing there. What the floods take
    /// (<see cref="FloodedArea"/>) and where it comes down (<see cref="Sheet"/>) both leave this ground out: a spring whose sand was taken for
    /// the ground behind it had next to no ground to lay it on, and that quotient outweighed the load of every other river of the sheet.
    /// </summary>
    public bool Behind(int i, int c)
    {
        int to = receiver[c];
        return head[c] && to >= 0
            && (to % sizeX - c % sizeX) * (i % sizeX - c % sizeX) + (to / sizeX - c / sizeX) * (i / sizeX - c / sizeX) < 0;
    }

    /// <summary>The water of the full river that runs through its drawn width (m^3 / s).</summary>
    public float Water(int c) => water[c];

    /// <summary>Metres the flood level rises for each e-fold a flood is rarer.</summary>
    public float StageRise(int c) => stageRise[c];

    /// <param name="channelRoughness">Manning's roughness of the rivers' beds at a depth (m), as the river step has it.</param>
    /// <param name="realWidth">Width (m) of a river with this water in general: its full discharge. Null: the drawn width.</param>
    /// <param name="sectionWidth">Width (m) of the real river as wide as it is drawn here (narrower under trees and between rock), which
    /// goes with <paramref name="depth"/>: its section. Null: as <paramref name="realWidth"/>.</param>
    /// <param name="flowOfWidth">The flow (m^3 / s) of a river of a real width (m). Null: the general width relation read back.</param>
    public FloodPlains(List<int> cells, int[] receiver, float[] width, float[] depth, float[] filled, float[] ground, bool[] still,
        bool[] moving, int sizeX, int sizeZ, SedimentSettings p, Func<float, float> channelRoughness, Func<int, float> realWidth = null,
        Func<int, float> sectionWidth = null, Func<float, float> flowOfWidth = null)
    {
        int n = ground.Length;
        this.p = p;
        this.receiver = receiver;
        this.sizeX = sizeX;
        this.channelRoughness = channelRoughness;
        this.depth = depth;
        speed = new float[n];
        water = new float[n];
        FloodPlainSettings f = p.floods;
        bed = new List<int>[n];
        beside = new List<(int cell, float fromBank)>[n];
        stageRise = new float[n];
        head = new bool[n];
        shares = new float[n][];
        lengths = new float[n][];
        suspended = new float[n][];
        float Width(int c) => Mathf.Max(realWidth?.Invoke(c) ?? width[c], 1e-3f);
        float Section(int c) => Mathf.Max(sectionWidth?.Invoke(c) ?? Width(c), 1e-3f);
        float Area(int c) => Mathf.Max(Section(c) * depth[c], 1e-3f);
        bool Runs(int c) => (still == null || !still[c]) && (moving == null || moving[c]);
        float FromBank(int i, int c)
        {
            int dx = i % sizeX - c % sizeX, dz = i / sizeX - c / sizeX;
            return Mathf.Sqrt(dx * dx + dz * dz) - 0.5f * width[c];
        }
        var largest = new int[n];
        for (int i = 0; i < n; i++)
            largest[i] = -1;
        foreach (int c in cells)
            head[c] = true;
        foreach (int c in cells)
        {
            int r = receiver[c];
            if (r < 0)
                continue;
            head[r] = false;
            if (largest[r] < 0 || width[c] > width[largest[r]])
                largest[r] = c;
        }
        // Every river's bed first: a bed is no plain, of its own river or of another.
        bedOf = new int[n];
        var nearest = new float[n];
        for (int i = 0; i < n; i++)
            bedOf[i] = -1;
        // Ground the rarest flood of the bank's age can reach, were it held between valley walls (its highest level).
        float rarest = (float)Math.Log(Math.Max(f.floodsPerYear * p.accumulationYears, 1f));
        var top = new float[n];
        int[] stream = ChannelReach.Streams(cells, receiver, largest);
        var rivers = new Dictionary<int, List<int>>();
        foreach (int c in cells)
        {
            if (!Runs(c))
                continue;
            // The river's full flow, evenly through its section: the speed at one cell of the map jumps with the ground's small steps.
            float full = flowOfWidth?.Invoke(Width(c)) ?? (float)Principles.HydraulicGeometry.RealDischargeForWidth(Width(c));
            speed[c] = full / Area(c);
            water[c] = full * width[c] / Section(c);
            top[c] = filled[c] + rarest * Principles.Floods.StageRiseFloat(depth[c], Area(c), 0f, 1f / f.floodsPerYear);
            if (!rivers.TryGetValue(stream[c], out List<int> run))
                rivers[stream[c]] = run = new List<int>();
            run.Add(c);
            int reach = Mathf.CeilToInt(0.5f * width[c]);
            for (int z = Math.Max(c / sizeX - reach, 0); z <= Math.Min(c / sizeX + reach, sizeZ - 1); z++)
            {
                for (int x = Math.Max(c % sizeX - reach, 0); x <= Math.Min(c % sizeX + reach, sizeX - 1); x++)
                {
                    int i = z * sizeX + x;
                    float from = i == c ? float.NegativeInfinity : FromBank(i, c);
                    if (from > 0f || (bedOf[i] >= 0 && from >= nearest[i]))
                        continue;
                    bedOf[i] = c;
                    nearest[i] = from;
                }
            }
        }
        for (int i = 0; i < n; i++)
        {
            if (bedOf[i] >= 0)
                (bed[bedOf[i]] ??= new List<int>()).Add(i);
        }
        // Then the ground the floods can cross to, each cell to the nearest bank.
        owner = new int[n];
        distance = new float[n];
        for (int i = 0; i < n; i++)
        {
            owner[i] = -1;
            distance[i] = float.PositiveInfinity;
        }
        var waiting = new bool[n];
        var open = new Queue<int>();
        void Offer(int i, int c)
        {
            float from = i == c ? float.NegativeInfinity : FromBank(i, c);
            if (from >= distance[i])
                return;
            // The river's own bed is under its water however high the ground still stands there; beyond it the flood must get over.
            if (from > 0f && (ground[i] > top[c] || filled[i] > top[c]))
                return;
            distance[i] = from;
            owner[i] = c;
            if (waiting[i])
                return;
            waiting[i] = true;
            open.Enqueue(i);
        }
        foreach (List<int> run in rivers.Values)
        {
            foreach (int c in run)
                Offer(c, c);
        }
        while (open.Count > 0)
        {
            int i = open.Dequeue(), x = i % sizeX, z = i / sizeX;
            waiting[i] = false;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if ((dx != 0 || dz != 0) && x + dx >= 0 && x + dx < sizeX && z + dz >= 0 && z + dz < sizeZ)
                        Offer(i + dz * sizeX + dx, owner[i]);
                }
            }
        }
        for (int i = 0; i < n; i++)
        {
            if (bedOf[i] >= 0)
                owner[i] = bedOf[i];
            else if (owner[i] >= 0)
                (beside[owner[i]] ??= new List<(int cell, float fromBank)>()).Add((i, distance[i]));
        }
        // The plain's width beside each river: its ground over its length, for the whole river (one stretch is ragged in a bend).
        foreach (List<int> run in rivers.Values)
        {
            float land = 0f, across = 0f;
            foreach (int c in run)
            {
                land += Beside(c).Count;
                across += Mathf.Max(width[c], 1f);
            }
            foreach (int c in run)
                stageRise[c] = Principles.Floods.StageRiseFloat(depth[c], Area(c), land / across * channelRoughness(Mathf.Max(depth[c], p.dMin)) / f.plainManning, 1f / f.floodsPerYear);
        }
    }

    /// <summary>
    /// The floods as one sheet of water over all the plains, once every river cell's load is known (<see cref="Carries"/>): how high the
    /// ground may be built, and how much of each grain comes down on it. Between rivers the sheet's level runs evenly from one to the
    /// other, and a grain thins away from the banks as it settles (<see cref="Principles.Floods.SheetPointFloat"/>). Each cell's nearest
    /// bank gives the first guess, which is right but for the lines where two stretches meet; the relaxation carries those out.
    /// </summary>
    /// <param name="over">Per class, the units floods took over the bank at each river cell.</param>
    /// <param name="lean">How much more than its even share a cell of ground gets from its river cell (1: even, 0: none).</param>
    /// <param name="current">The way the water runs at each river cell (unit length, or zero where it has none): no load goes against it.</param>
    /// <param name="settles">Per class, the units that come down on each cell of ground.</param>
    /// <param name="stays">Per class, the units of a river cell with no ground to flood: they stay in the river.</param>
    /// <returns>The height floods build each cell of ground to, over the rivers' level (<paramref name="filled"/>).</returns>
    public float[] Sheet(float[][] over, float[] filled, int sizeX, int sizeZ, Func<int, int, float> lean, Func<int, Vector2> current,
        out float[][] settles, out float[][] stays)
    {
        int n = owner.Length, k = p.grains.Count;
        var plain = new List<int>();
        for (int i = 0; i < n; i++)
        {
            if (owner[i] >= 0 && !IsBed(i))
                plain.Add(i);
        }
        float[] Field(Func<int, float> atRiver)
        {
            var field = new float[n];
            for (int i = 0; i < n; i++)
                field[i] = owner[i] >= 0 ? atRiver(owner[i]) : 0f;
            return field;
        }
        // Plains that touch flood as one sheet, which shares what its rivers bring; a ridge between two keeps their loads apart.
        SheetOf = new int[n];
        int sheets = 0;
        var walk = new Stack<int>();
        for (int start = 0; start < n; start++)
        {
            if (owner[start] < 0 || SheetOf[start] > 0)
                continue;
            SheetOf[start] = ++sheets;
            walk.Push(start);
            while (walk.Count > 0)
            {
                int i = walk.Pop(), x = i % sizeX, z = i / sizeX;
                void To(int j)
                {
                    if (owner[j] < 0 || SheetOf[j] > 0)
                        return;
                    SheetOf[j] = sheets;
                    walk.Push(j);
                }
                if (x > 0) To(i - 1);
                if (x < sizeX - 1) To(i + 1);
                if (z > 0) To(i - sizeX);
                if (z < sizeZ - 1) To(i + sizeX);
            }
        }
        sheets++;
        // How the water runs over the plain, and how far each grain gets before it settles, change evenly from one river to the next, as the level
        // does (below). With each cell's nearest river's own, sand of a large river stopped along a ruled line where a smaller one's ground began.
        // A river cell whose way is not known (the last one, where the river leaves the map) has no say in it.
        float[] alongX = Field(c => current(c).x), alongZ = Field(c => current(c).y), known = Field(c => current(c) == Vector2.zero ? 0f : 1f);
        var settling = new float[k][];
        // grain -1: a level, which nothing takes out of the sheet.
        void Relax(float[] field, int grain)
        {
            for (int round = 0; round < Rounds; round++)
            {
                foreach (int i in plain)
                {
                    int x = i % sizeX, z = i / sizeX;
                    float sum = 0f, sides = 0f;
                    // along: how far the step from that side to here runs with the current.
                    void Side(int j, float along)
                    {
                        if (owner[j] < 0)
                            return; // ground above every flood: a wall
                        float share = grain < 0 ? 1f : Principles.Floods.ReachesFloat(along);
                        sum += share * field[j];
                        sides += share;
                    }
                    if (x > 0) Side(i - 1, alongX[i]);
                    if (x < sizeX - 1) Side(i + 1, -alongX[i]);
                    if (z > 0) Side(i - sizeX, alongZ[i]);
                    if (z < sizeZ - 1) Side(i + sizeX, -alongZ[i]);
                    if (sides > 0f)
                        field[i] = Principles.Floods.SheetPointFloat(sum, sides, grain < 0 ? float.PositiveInfinity : settling[grain][i]);
                }
            }
        }
        float[] level = Field(c => filled[c]), rise = Field(c => stageRise[c]), perFlood = new float[n];
        Relax(level, -1);
        Relax(rise, -1);
        foreach (float[] field in new[] { alongX, alongZ, known })
            Relax(field, -1);
        foreach (int i in plain)
        {
            if (known[i] <= 0f)
                continue;
            alongX[i] /= known[i];
            alongZ[i] /= known[i];
        }
        settles = new float[k][];
        stays = new float[k][];
        for (int g = 0; g < k; g++)
        {
            int grain = g;
            settling[g] = Field(c => lengths[c]?[grain] ?? 0f);
            Relax(settling[g], -1);
            float[] mix = Field(c => shares[c]?[grain] ?? 0f), down = new float[n];
            var total = new float[sheets];
            var sum = new float[sheets];
            foreach (int i in plain)
                mix[i] *= Thins(owner[i], g, distance[i]);
            stays[g] = new float[n];
            for (int c = 0; c < n; c++)
            {
                if (over == null || over[g][c] <= 0f)
                    continue;
                float weight = 0f;
                foreach ((int i, float fromBank) in Beside(c))
                    weight += Thins(c, g, fromBank) * lean(i, c);
                if (weight <= 0f)
                {
                    stays[g][c] = over[g][c];
                    continue;
                }
                total[SheetOf[c]] += over[g][c];
                foreach (int i in Bed(c))
                    down[i] = over[g][c] / weight;
                foreach ((int i, float fromBank) in Beside(c))
                    down[i] = over[g][c] / weight * Thins(c, g, fromBank) * lean(i, c);
            }
            Relax(mix, g);
            foreach (int i in plain)
                perFlood[i] += mix[i];
            Relax(down, g);
            foreach (int i in plain)
                sum[SheetOf[i]] += down[i];
            foreach (int i in plain)
                down[i] = sum[SheetOf[i]] > 0f ? down[i] * total[SheetOf[i]] / sum[SheetOf[i]] : 0f;
            for (int i = 0; i < n; i++)
                down[i] = IsBed(i) ? 0f : down[i];
            settles[g] = down;
        }
        FloodPlainSettings f = p.floods;
        foreach (int i in plain)
            level[i] += Principles.Floods.BankHeightFloat(f.depositPerFlood * perFlood[i], f.floodsPerYear, p.accumulationYears, rise[i]);
        return level;
    }

    private bool IsBed(int i) => bedOf[i] >= 0;

    private const int Rounds = 100; // numerical: sweeps of the relaxation; a seam is spread over about the square root of twice this many cells

    /// <summary>
    /// The load the river carries at a cell, which decides what its floods lay: only grains the flow holds up leave the channel, each
    /// settling over its own length away from the bank.
    /// </summary>
    public void Carries(int c, Func<int, float> load)
    {
        int k = p.grains.Count;
        // The turbulence that holds grains up, from the river's own speed over its bed (Manning's friction).
        float drag = (float)Principles.FlowResistance.DragCoefficient(Mathf.Max(depth[c], p.dMin), channelRoughness(Mathf.Max(depth[c], p.dMin)));
        float shearSpeed = (float)Principles.FlowEnergy.ShearSpeed(speed[c], drag), sum = 0f;
        shares[c] = new float[k];
        lengths[c] = new float[k];
        suspended[c] = new float[k];
        for (int i = 0; i < k; i++)
        {
            float fall = p.grains[i].FallSpeed;
            float held = shearSpeed > 0f ? (float)Principles.SedimentTransport.SuspendedShare(Principles.SedimentTransport.RouseNumber(fall, shearSpeed)) : 0f;
            suspended[c][i] = held;
            shares[c][i] = held * Mathf.Max(load(i), 0f);
            sum += shares[c][i];
            // The water over a bank stands on average one e-fold of its level above it, whatever the bank's height. A grain this river cannot lift
            // itself settles over a distance here too: another river's floods bring it.
            lengths[c][i] = p.settlingCompression * (float)Principles.SedimentTransport.SettlingLength(p.floods.overbankSpeedShare * speed[c], stageRise[c], fall);
        }
        for (int i = 0; i < k && sum > 0f; i++)
            shares[c][i] /= sum;
    }

    /// <summary>Share of grain <paramref name="k"/> the river holds in suspension here, so that floods can carry it over the bank.</summary>
    public float Suspended(int c, int k) => suspended[c]?[k] ?? 0f;

    /// <summary>Share of what grain <paramref name="k"/> lays at the bank that it lays this far out (1 in the bed).</summary>
    public float Thins(int c, int k, float fromBank) =>
        fromBank <= 0f ? 1f : lengths[c] == null || lengths[c][k] <= 0f ? 0f : Mathf.Exp(-fromBank / lengths[c][k]);

    /// <summary>How high above the river's full level floods have built the ground this far from its bank (m); 0 in its bed, which is under its water.</summary>
    public float BuiltHeight(int c, float fromBank)
    {
        if (fromBank <= 0f || stageRise[c] <= 0f || shares[c] == null)
            return 0f;
        float perFlood = 0f;
        for (int k = 0; k < shares[c].Length; k++)
            perFlood += shares[c][k] * Thins(c, k, fromBank);
        FloodPlainSettings f = p.floods;
        return Principles.Floods.BankHeightFloat(f.depositPerFlood * perFlood, f.floodsPerYear, p.accumulationYears, stageRise[c]);
    }

    /// <summary>
    /// Ground beside the river cell that floods still top, as grain <paramref name="k"/> settles over it: each cell (one square metre) counts by the
    /// share of the grain still in the water there.
    /// </summary>
    public float FloodedArea(int c, int k, float level, float[] ground, bool[] network, bool[] still)
    {
        float area = 0f;
        foreach ((int i, float fromBank) in Beside(c))
        {
            if (!Behind(i, c) && !network[i] && (still == null || !still[i]) && ground[i] < level + BuiltHeight(c, fromBank))
                area += Thins(c, k, fromBank);
        }
        return area;
    }
}
