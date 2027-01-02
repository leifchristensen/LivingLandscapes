using System;
using System.Collections.Generic;

namespace LivingLandscapes.Geology;

/// <summary>
/// Solves a sheet of flood water over the plains (<see cref="Principles.Floods.SheetPointFloat"/>) until it has settled: every cell in keeping with the four
/// beside it, the rivers' beds holding their own values, ground above the flood a wall. Stopped early, the sheet keeps the ruled lines of its first
/// guess, where one river's nearest ground meets another's (issue 391). Numerical only: no law or tuning value lives here. Game-free.
/// The method is BiCGSTAB (van der Vorst 1992), for the current makes the sheet one-sided, helped along by coarser grids (multigrid), for a level has
/// to travel the whole plain. It works in double precision and hands back single: this solves equations and chooses no way by comparing heights, which is
/// where double precision changed maps (issue 262).
/// </summary>
public sealed class SheetSolver
{
    /// <summary>Settled: no cell is out of keeping with its neighbours by more than this share of the largest value.</summary>
    private const double Settled = 1e-9;

    /// <summary>More steps than any sheet needs; reaching it is reported.</summary>
    private const int MostSteps = 500;

    /// <summary>The cells solved, and the four beside each: a place in that list, or -2 - the cell of a fixed value, or -1 for a wall.</summary>
    private readonly int[] plain, beside;
    private readonly float[] across;
    private readonly List<Grid> grids = new List<Grid>();

    /// <summary>Steps of the longest solve, solves done, and those that did not settle.</summary>
    public int Longest, Count, Unsettled;

    /// <summary>Time the whole sheet took, for the log.</summary>
    public long Milliseconds;

    /// <param name="cells">The plains; <paramref name="wet"/>: cells under the sheet, the rivers' beds with them.</param>
    public SheetSolver(List<int> cells, Func<int, bool> wet, int sizeX, int sizeZ)
    {
        const int fixedValue = -2, unplaced = -1;
        var place = new int[sizeX * sizeZ];
        Array.Fill(place, fixedValue);
        foreach (int i in cells)
            place[i] = unplaced;
        int Beside(int i, int s)
        {
            int x = i % sizeX, z = i / sizeX;
            int j = s == 0 ? (x > 0 ? i - 1 : -1) : s == 1 ? (x < sizeX - 1 ? i + 1 : -1) : s == 2 ? (z > 0 ? i - sizeX : -1) : z < sizeZ - 1 ? i + sizeX : -1;
            return j >= 0 && wet(j) ? j : -1;
        }
        // Only ground the sheet joins to a river has an answer; a corner cut off from every one keeps its first guess.
        var joined = new bool[place.Length];
        var open = new Stack<int>();
        foreach (int i in cells)
        {
            for (int s = 0; s < 4 && !joined[i]; s++)
            {
                int j = Beside(i, s);
                joined[i] = j >= 0 && place[j] == fixedValue;
            }
            if (joined[i])
                open.Push(i);
        }
        while (open.Count > 0)
        {
            int i = open.Pop();
            for (int s = 0; s < 4; s++)
            {
                int j = Beside(i, s);
                if (j < 0 || place[j] == fixedValue || joined[j])
                    continue;
                joined[j] = true;
                open.Push(j);
            }
        }
        var solved = new List<int>();
        foreach (int i in cells)
        {
            if (!joined[i])
                continue;
            place[i] = solved.Count;
            solved.Add(i);
        }
        plain = solved.ToArray();
        beside = new int[4 * plain.Length];
        across = new float[4 * plain.Length];
        var inside = new int[4 * plain.Length];
        for (int k = 0; k < plain.Length; k++)
        {
            for (int s = 0; s < 4; s++)
            {
                int j = Beside(plain[k], s);
                beside[4 * k + s] = j < 0 ? -1 : place[j] >= 0 ? place[j] : -2 - j;
                inside[4 * k + s] = Math.Max(beside[4 * k + s], -1);
            }
        }
        var grid = new Grid(plain, inside, sizeX);
        grids.Add(grid);
        while (grid.Cells > 30 && grids.Count < 12)
            grids.Add(grid = grid.Coarser());
    }

    /// <summary>The way the water runs at each cell (unit length): no load goes against it (<see cref="Principles.Floods.ReachesFloat"/>).</summary>
    public void Current(float[] alongX, float[] alongZ)
    {
        for (int k = 0; k < plain.Length; k++)
        {
            int i = plain[k];
            across[4 * k] = Principles.Floods.ReachesFloat(alongX[i]);
            across[4 * k + 1] = Principles.Floods.ReachesFloat(-alongX[i]);
            across[4 * k + 2] = Principles.Floods.ReachesFloat(alongZ[i]);
            across[4 * k + 3] = Principles.Floods.ReachesFloat(-alongZ[i]);
        }
    }

    /// <summary>A level, which nothing takes out of the sheet.</summary>
    public void Level(float[] field) => Solve(field, null);

    /// <summary>A grain that settles over a distance (cells, per cell) as the current carries it.</summary>
    public void Settling(float[] field, float[] distance) => Solve(field, distance);

    /// <summary>The cells of one grid and the four beside each (-1: none). The next coarser grid takes each block of two by two cells as one.</summary>
    private sealed class Grid
    {
        public readonly int Cells;
        public readonly int[] Beside;
        /// <summary>The coarser grid's cell each cell is part of.</summary>
        public int[] Block;
        private readonly int[] at;
        private readonly int sizeX;

        public Grid(int[] at, int[] beside, int sizeX) => (Cells, this.at, Beside, this.sizeX) = (at.Length, at, beside, sizeX);

        public Grid Coarser()
        {
            int wide = (sizeX + 1) / 2;
            var place = new Dictionary<int, int>();
            var cells = new List<int>();
            Block = new int[Cells];
            for (int k = 0; k < Cells; k++)
            {
                int b = at[k] / sizeX / 2 * wide + at[k] % sizeX / 2;
                if (!place.TryGetValue(b, out Block[k]))
                {
                    place[b] = Block[k] = cells.Count;
                    cells.Add(b);
                }
            }
            var beside = new int[4 * cells.Count];
            Array.Fill(beside, -1);
            for (int s = 0; s < Beside.Length; s++)
            {
                if (Beside[s] >= 0 && Block[Beside[s]] != Block[s / 4])
                    beside[4 * Block[s / 4] + s % 4] = Block[Beside[s]];
            }
            return new Grid(cells.ToArray(), beside, wide);
        }
    }

    /// <summary>What one solve asks of each cell of a grid: its own weight times its value, less its neighbours' by theirs, is what it is given.</summary>
    private sealed class Balance
    {
        private readonly Grid grid;
        public readonly double[] Own, Weight, X, Given;

        public Balance(Grid grid, double[] own, double[] weight) =>
            (this.grid, Own, Weight, X, Given) = (grid, own, weight, new double[grid.Cells], new double[grid.Cells]);

        /// <summary>The same for the coarser grid: a block's cells added up, so nothing is lost at its walls.</summary>
        public Balance Coarser(Grid coarse)
        {
            double[] own = new double[coarse.Cells], weight = new double[4 * coarse.Cells];
            for (int k = 0; k < grid.Cells; k++)
            {
                int b = grid.Block[k];
                own[b] += Own[k];
                for (int s = 0; s < 4; s++)
                {
                    int j = grid.Beside[4 * k + s];
                    if (j >= 0 && grid.Block[j] == b)
                        own[b] -= Weight[4 * k + s];
                    else if (j >= 0)
                        weight[4 * b + s] += Weight[4 * k + s];
                }
            }
            return new Balance(coarse, own, weight);
        }

        /// <summary>A cell's neighbours' values by their weights.</summary>
        public double Beside(double[] x, int k)
        {
            double sum = 0;
            for (int s = 4 * k; s < 4 * k + 4; s++)
            {
                int j = grid.Beside[s];
                if (j >= 0)
                    sum += Weight[s] * x[j];
            }
            return sum;
        }

        /// <summary>Puts each cell in keeping with the four beside it, down the list or back up it.</summary>
        public void Sweep(bool back)
        {
            for (int q = 0; q < X.Length; q++)
            {
                int k = back ? X.Length - 1 - q : q;
                X[k] = (Given[k] + Beside(X, k)) / Own[k];
            }
        }

        /// <summary>Gives the coarser grid what is still missing here.</summary>
        public void Hand(Balance coarse)
        {
            Array.Clear(coarse.X, 0, coarse.X.Length);
            Array.Clear(coarse.Given, 0, coarse.Given.Length);
            for (int k = 0; k < X.Length; k++)
                coarse.Given[grid.Block[k]] += Given[k] + Beside(X, k) - Own[k] * X[k];
        }

        public void TakeBack(Balance coarse)
        {
            for (int k = 0; k < X.Length; k++)
                X[k] += coarse.X[grid.Block[k]];
        }
    }

    /// <summary>A rough answer by way of the coarser grids: each is visited twice from the one above it.</summary>
    private static void Visit(Balance[] balances, int g)
    {
        Balance here = balances[g];
        if (g == balances.Length - 1)
        {
            for (int sweep = 0; sweep < 20; sweep++)
                here.Sweep(sweep % 2 == 1);
            return;
        }
        here.Sweep(false);
        for (int visit = 0; visit < 2; visit++)
        {
            here.Hand(balances[g + 1]);
            Visit(balances, g + 1);
            here.TakeBack(balances[g + 1]);
            here.Sweep(true);
        }
    }

    private void Solve(float[] field, float[] distance)
    {
        int m = plain.Length;
        if (m == 0)
            return;
        float Share(int s) => beside[s] == -1 ? 0f : distance == null ? 1f : across[s];
        // By the law for one point a cell is its neighbours' sum times a factor; its own weight is one over that.
        double[] own = new double[m], weight = new double[4 * m];
        double low = double.PositiveInfinity, high = double.NegativeInfinity;
        for (int k = 0; k < m; k++)
        {
            float sides = 0f;
            for (int s = 4 * k; s < 4 * k + 4; s++)
            {
                sides += Share(s);
                if (beside[s] >= -1)
                    continue;
                low = Math.Min(low, field[-2 - beside[s]]);
                high = Math.Max(high, field[-2 - beside[s]]);
            }
            float factor = Principles.Floods.SheetPointFloat(1f, sides, distance == null ? float.PositiveInfinity : distance[plain[k]]);
            own[k] = factor > 0f ? 1.0 / factor : 1;
            for (int s = 4 * k; s < 4 * k + 4; s++)
                weight[s] = factor > 0f ? Share(s) : 0;
        }
        var balances = new Balance[grids.Count];
        balances[0] = new Balance(grids[0], own, weight);
        for (int g = 1; g < balances.Length; g++)
            balances[g] = balances[g - 1].Coarser(grids[g]);

        // A level is solved from its nearest value to zero: all alike then stays exactly alike, and a way and its opposite come out as exact opposites.
        double from = distance != null ? 0 : low > 0 ? low : high < 0 ? high : 0, enough = Settled * Math.Max(high - low, distance == null ? 0 : high);
        double[] x = new double[m], r = new double[m];
        for (int k = 0; k < m; k++)
            x[k] = Math.Max(low, Math.Min(high, field[plain[k]])) - from;
        for (int k = 0; k < m; k++)
        {
            double sum = balances[0].Beside(x, k);
            for (int s = 4 * k; s < 4 * k + 4; s++)
            {
                if (beside[s] < -1)
                    sum += weight[s] * (field[-2 - beside[s]] - from);
            }
            r[k] = sum / own[k] - x[k];
        }
        int steps = Search(balances, x, r, enough, out bool settled);
        bool[] reached = distance == null ? null : Reached(field, weight);
        for (int k = 0; k < m && settled; k++)
            field[plain[k]] = (float)(distance == null ? from + x[k] : reached[k] ? Math.Max(0, x[k]) : 0);
        lock (plain)
        {
            Count++;
            Longest = Math.Max(Longest, steps);
            if (!settled)
                Unsettled++;
        }
    }

    /// <summary>The cells the current brings any of a load: where it brings none there is exactly none.</summary>
    private bool[] Reached(float[] field, double[] weight)
    {
        // The side of a neighbour that looks back here.
        var opposite = new[] { 1, 0, 3, 2 };
        var reached = new bool[plain.Length];
        var open = new Stack<int>();
        for (int s = 0; s < beside.Length; s++)
        {
            if (beside[s] >= -1 || weight[s] <= 0 || field[-2 - beside[s]] <= 0f || reached[s / 4])
                continue;
            reached[s / 4] = true;
            open.Push(s / 4);
        }
        while (open.Count > 0)
        {
            int k = open.Pop();
            for (int s = 0; s < 4; s++)
            {
                int j = beside[4 * k + s];
                if (j < 0 || reached[j] || weight[4 * j + opposite[s]] <= 0)
                    continue;
                reached[j] = true;
                open.Push(j);
            }
        }
        return reached;
    }

    /// <summary>BiCGSTAB: betters <paramref name="x"/> until what is missing at every cell (<paramref name="r"/>) is small enough.</summary>
    private static int Search(Balance[] balances, double[] x, double[] r, double enough, out bool settled)
    {
        int m = x.Length, steps = 0;
        Balance finest = balances[0];
        void Roughly(double[] missing, double[] result)
        {
            for (int k = 0; k < m; k++)
                finest.Given[k] = missing[k] * finest.Own[k];
            Array.Clear(finest.X, 0, m);
            Visit(balances, 0);
            Array.Copy(finest.X, result, m);
        }
        void Asks(double[] of, double[] result)
        {
            for (int k = 0; k < m; k++)
                result[k] = of[k] - finest.Beside(of, k) / finest.Own[k];
        }
        double[] p = new double[m], v = new double[m], y = new double[m], t = new double[m], start = (double[])r.Clone();
        double rho = 1, alpha = 1, omega = 1, most = Largest(r);
        while (most > enough && steps < MostSteps)
        {
            steps++;
            double next = Dot(start, r);
            if (Math.Abs(next) < 1e-300)
            {
                // The search has lost its way: start it again from here.
                Array.Copy(r, start, m);
                Array.Clear(p, 0, m);
                Array.Clear(v, 0, m);
                (rho, alpha, omega) = (1, 1, 1);
                next = Dot(r, r);
            }
            double beta = next / rho * (alpha / omega);
            rho = next;
            for (int k = 0; k < m; k++)
                p[k] = r[k] + beta * (p[k] - omega * v[k]);
            Roughly(p, y);
            Asks(y, v);
            alpha = rho / Dot(start, v);
            for (int k = 0; k < m; k++)
            {
                x[k] += alpha * y[k];
                r[k] -= alpha * v[k];
            }
            most = Largest(r);
            if (most <= enough)
                break;
            Roughly(r, y);
            Asks(y, t);
            omega = Dot(t, r) / Dot(t, t);
            for (int k = 0; k < m; k++)
            {
                x[k] += omega * y[k];
                r[k] -= omega * t[k];
            }
            most = Largest(r);
        }
        settled = most <= enough;
        return steps;
    }

    private static double Dot(double[] x, double[] y)
    {
        double sum = 0;
        for (int k = 0; k < x.Length; k++)
            sum += x[k] * y[k];
        return sum;
    }

    private static double Largest(double[] x)
    {
        double most = 0;
        for (int k = 0; k < x.Length; k++)
            most = Math.Max(most, Math.Abs(x[k]));
        return most;
    }
}
