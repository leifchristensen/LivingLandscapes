using System;

namespace LivingLandscapes.Geology;

/// <summary>
/// Measurement only (issue 379): the books of the laying step (<see cref="Sediment.Spread"/>) per grain class. For every channel
/// cell whose deposit is laid (the source cell): what the walk dropped there (<see cref="Offered"/>), what arrived with the water
/// because it found no room upstream (<see cref="Carried"/>), what the laws say is to be laid from it (<see cref="Due"/>), what
/// the ground took (<see cref="Laid"/>) and what left the cell with the water or left the map (<see cref="Out"/>). All in the
/// budget's units, [class][cell]. <see cref="OnBed"/> is what every cell of the map took, by class. Nothing reads these back into
/// the map.
/// </summary>
public sealed class LaidBooks
{
    /// <summary>What kind of water laid a source cell's deposit: running water, still water, or a seep (which lays nothing).</summary>
    public const byte None = 0, Running = 1, StillWater = 2, Seep = 3;

    public float[][] Offered, Carried, Due, OnBed;

    /// <summary>In double: thousands of small amounts are added up here (one source can lay over a whole lake), and in float their rounding alone broke the check.</summary>
    public double[][] Laid, Out;

    /// <summary>Per class, the units that ended off the bed: in the sea, held by a closed basin, off the map's edge, washed off as washload, or booked unplaced.</summary>
    public float[] Sea, Lake, Exit, Washload, Unplaced;

    /// <summary>Units of a deposit with no class record (booked unplaced by the spread; none on a valid walk).</summary>
    public float UnplacedNoClass;

    /// <summary>Per source cell, the kind of water that laid its deposit (<see cref="Running"/>, <see cref="StillWater"/>, <see cref="Seep"/>).</summary>
    public byte[] Kind;

    /// <summary>Per source cell, what the floodplain took from its floods, by class: part of <see cref="Laid"/>, laid beside the channel by the overbank law, not on its bed.</summary>
    public float[][] FloodLaid;

    private int source = -1, cls = -1;

    internal void Start(int classes, int n)
    {
        float[][] Make()
        {
            var a = new float[classes][];
            for (int k = 0; k < classes; k++)
                a[k] = new float[n];
            return a;
        }
        Offered = Make();
        Carried = Make();
        Due = Make();
        Laid = System.Array.ConvertAll(Make(), a => new double[n]);
        Out = System.Array.ConvertAll(Make(), a => new double[n]);
        OnBed = Make();
        Sea = new float[classes];
        Lake = new float[classes];
        Exit = new float[classes];
        Washload = new float[classes];
        Unplaced = new float[classes];
        UnplacedNoClass = 0f;
        Kind = new byte[n];
        FloodLaid = Make();
        source = cls = -1;
    }

    /// <summary>Everything booked from here on comes from source cell <paramref name="c"/>; the class is named by what is booked first (<see cref="Flooded"/>, <see cref="Arrives"/>).</summary>
    internal void From(int c)
    {
        source = c;
        cls = -1;
    }

    /// <summary>The part of what floods took over the bank at the source cell that came down on the plains.</summary>
    internal void Flooded(int k, float units)
    {
        cls = k;
        Laid[k][source] += units;
        FloodLaid[k][source] += units;
    }

    /// <summary>What a sheet of flood water laid on a cell of ground; the river cells it came from book their part (<see cref="Flooded"/>).</summary>
    internal void OnGround(int k, int cell, float units) => OnBed[k][cell] += units;

    internal void Offer(int k, float units, bool due)
    {
        Offered[k][source] += units;
        if (due)
            Due[k][source] += units;
    }

    internal void Arrives(int k, float carried, float due, byte kind)
    {
        cls = k;
        Carried[k][source] = carried;
        Due[k][source] += due;
        Kind[source] = kind;
    }

    internal void Lay(int cell, float units)
    {
        if (source < 0 || cls < 0)
            return;
        Laid[cls][source] += units;
        OnBed[cls][cell] += units;
    }

    internal void Leaves(int k, float units) => Out[k][source] += units;

    /// <summary>The source cell and class the books stood at (<see cref="EntersStill"/>, <see cref="Back"/>).</summary>
    internal readonly struct Source
    {
        public readonly int Cell, Class;
        public Source(int cell, int cls) { Cell = cell; Class = cls; }
    }

    /// <summary>
    /// Load of class <paramref name="k"/> that left the source cell runs into still water at <paramref name="cell"/>, which no
    /// channel crosses (a pond or the sea beside the channel): that cell becomes the source, as a still-water cell that was
    /// carried <paramref name="units"/> and is due to lay all of it. Returns where the books stood, for <see cref="Back"/>.
    /// </summary>
    internal Source EntersStill(int cell, int k, float units)
    {
        var from = new Source(source, cls);
        source = cell;
        cls = k;
        Carried[k][cell] += units;
        Due[k][cell] += units;
        Kind[cell] = StillWater;
        return from;
    }

    /// <summary>
    /// Load of class <paramref name="k"/> still in the walk's water runs out of the network into still water at
    /// <paramref name="cell"/>, which the walk never visits (issue 381): the laying step takes it over there. That cell becomes the
    /// source, as a still-water cell offered <paramref name="units"/> and due to lay all of it. Returns where the books stood,
    /// for <see cref="Back"/>.
    /// </summary>
    internal Source TakesFromWalk(int cell, int k, float units)
    {
        var from = new Source(source, cls);
        source = cell;
        cls = k;
        Offered[k][cell] += units;
        Due[k][cell] += units;
        Kind[cell] = StillWater;
        return from;
    }

    /// <summary>Back to the source cell the books stood at before <see cref="EntersStill"/> or <see cref="TakesFromWalk"/>.</summary>
    internal void Back(Source from)
    {
        source = from.Cell;
        cls = from.Class;
    }

    internal void Ends(float[] end, int k, float units) => end[k] += units;
}

/// <summary>
/// Measurement only (issue 379): one pass that laid sediment, as the walk that settled it (<see cref="Grains"/>) and the books of
/// its laying step (<see cref="Books"/>). The ground is built by several such passes, each on the routing the water had then;
/// the sediment checks judge the last one.
/// </summary>
public sealed class LaidPass
{
    public GrainLoads Grains;
    public LaidBooks Books;
}

/// <summary>One sediment check's result: how many cells were measured, how many break the law, and the worst break.</summary>
public sealed class SedimentCheck
{
    public int Cells, Breaks;

    /// <summary>Cells the check could not measure (said in the report, never counted as passing or failing).</summary>
    public int Skipped;

    /// <summary>The largest break (budget units, or a share of the load for <see cref="SedimentChecks.LoadCarriedOn"/>) and where: cell and grain class (-1: none).</summary>
    public float Worst;
    public int WorstCell = -1, WorstClass = -1;

    /// <summary>A per-class figure the check reports with its verdict (see each check).</summary>
    public float[] ByClass;

    public bool Ok => Breaks == 0;

    /// <summary>The cells that break the law (for the diagnosis lines); empty for <see cref="SedimentChecks.MapTotalsLaid"/>.</summary>
    public readonly System.Collections.Generic.List<int> BreakCells = new System.Collections.Generic.List<int>();

    internal void Break(float size, int cell, int k)
    {
        if (cell >= 0 && (BreakCells.Count == 0 || BreakCells[BreakCells.Count - 1] != cell))
            BreakCells.Add(cell);
        if (!float.IsNaN(Worst) && !(size <= Worst))
        {
            Worst = size;
            WorstCell = cell;
            WorstClass = k;
        }
    }
}

/// <summary>
/// The sediment checks that replace "grain does not coarsen downstream" (issue 379, owner decisions 2026-12-22). Water carries
/// every grain class at once and any of them can settle in any cell, so a finer deposit upstream of a coarser one breaks no law.
/// What must hold, on what the river walk settled (<see cref="GrainLoads"/>) and on what the laying step deposited
/// (<see cref="LaidBooks"/>):
/// 1. Conservation, one way down the size ladder: sediment is neither created nor lost, and mass moves only from a coarser class
///    to a finer one (grains wear down, they do not grow). Per cell: for every size, the classes that coarse or coarser leaving
///    the cell (settled, flooded, handed on) are no more than what arrived plus what the cell added; all classes together are
///    exactly equal. Erosion on the map is supply, in the mix of the ground it came from.
/// 2. A class settles only where the flow allows: no more than the excess over what the water can carry of it, times the share
///    that reaches the bed within the step (P27 settling length with the threshold of motion, <see cref="GrainLoads.DropAt"/>).
/// 3. Selective deposition: the load left in the water after the bed has taken its share is never coarser than the load that
///    reached the cell. A coarser class is harder to move and falls faster, so a larger share of it stays on the bed; the load
///    can only fine until new sediment joins. This is the law behind "finer downstream", with no fixed limit and no assumption
///    about the flow. What floods take is counted with the load left in the water: only grains held in suspension leave, by their
///    own law (overbank settling), onto the floodplain and not the bed.
/// The only allowance is <see cref="RoundingGuard"/> for single-precision sums. Game-free, so unit tests can run them.
/// </summary>
public static class SedimentChecks
{
    /// <summary>
    /// Numerical guard, not a rule: the walk and the spread add up loads in single precision, so two sums of the same sediment can
    /// differ by rounding. A break counts only beyond 1e-4 of the amount compared plus 1e-4 units. The fixed part is there because
    /// a small load is often the difference of two large numbers (what arrived = load there minus what the cell added; a lake's
    /// overfill = load minus the room of its cells), whose rounding does not shrink with the load: measured on the battery, 4e-6
    /// and 6e-5 units on loads under 0.03 units (f7, c4; 2026-12-22). 1e-4 units is 1.6 mm of ground on one cell at the default kappa.
    /// </summary>
    public static float RoundingGuard(float amount) => 1e-4f * Math.Abs(amount) + 1e-4f;

    /// <summary>Whether a book is out by more than <paramref name="allowed"/>. A sum that is no number is out too: it must never pass as balanced.</summary>
    private static bool Beyond(float over, float allowed) => !(over <= allowed);

    /// <summary>
    /// What a difference of two sums as large as <paramref name="sum"/> can be off by, however small the difference itself is: a
    /// single-precision number is right to 2^-24 of itself, and the walk rounds such a sum up to four times (the load, what the cell
    /// adds, what its bed gives in exchange, and the sum of the last two). Not a tolerance: it is
    /// how finely the number itself can be written (owner 2026-12-30).
    /// </summary>
    public static float DifferenceRounding(float sum) => 4f / (1 << 24) * Math.Abs(sum);

    /// <summary>
    /// Check 1 on the walk, per cell: with in = arrived + added (<see cref="GrainLoads.DropLoad"/>) and out = settled + flooded +
    /// handed on, the ladder holds and the total closes. <c>ByClass</c>: per class, out - in summed over the cells (0 for books
    /// that close per class, as they do while no wear is modelled).
    /// </summary>
    public static SedimentCheck ConservationSettled(GrainLoads g)
    {
        int k = g.Count, n = g.Walked.Length, fines = k - 1;
        var result = new SedimentCheck { ByClass = new float[k] };
        var byClass = new double[k];
        for (int c = 0; c < n; c++)
        {
            if (!g.Walked[c])
                continue;
            result.Cells++;
            double cumIn = 0, cumOut = 0;
            bool broke = false;
            for (int i = 0; i < k; i++)
            {
                double into = g.DropLoad[i][c];
                double outOf = g.Deposit[i][c] + g.Onward[i][c] + g.OnwardSecond[i][c] + (g.Overbank != null ? g.Overbank[i][c] : 0f);
                byClass[i] += outOf - into;
                cumIn += into;
                cumOut += outOf;
                // Coarse classes may lose mass to finer ones, never gain; all classes together neither gain nor lose.
                float over = (float)(i < fines ? cumOut - cumIn : Math.Abs(cumOut - cumIn));
                if (Beyond(over, RoundingGuard((float)cumIn)))
                {
                    broke = true;
                    result.Break(over, c, i);
                }
            }
            if (broke)
                result.Breaks++;
        }
        for (int i = 0; i < k; i++)
            result.ByClass[i] = (float)byClass[i];
        return result;
    }

    /// <summary>
    /// Check 1 on the walk, between cells: what a cell's donors handed to it (main and second way) is what arrived there
    /// (<see cref="GrainLoads.DropLoad"/> minus <see cref="GrainLoads.Added"/>), per class. <c>Cells</c> counts the cells handed
    /// anything; <c>ByClass</c> is the units handed on that never arrived (a cell handed load after the walk had passed it, or a
    /// cell the walk never visits). With the books of the laying step (<paramref name="b"/>): where the walk's water runs out of
    /// the network into still water it never visits, what arrived there is what the laying step took over from the walk
    /// (<see cref="LaidBooks.Offered"/> at that cell, issue 381), so a handover that loses or adds load still breaks the check.
    /// </summary>
    public static SedimentCheck HandedOn(GrainLoads g, LaidBooks b = null)
    {
        int k = g.Count, n = g.Walked.Length;
        var result = new SedimentCheck { ByClass = new float[k] };
        var handed = new float[k][];
        var any = new bool[n];
        for (int i = 0; i < k; i++)
            handed[i] = new float[n];
        for (int c = 0; c < n; c++)
        {
            if (!g.Walked[c])
                continue;
            int r = g.WalkReceiver[c], second = g.WalkSecondary != null ? g.WalkSecondary[c] : -1;
            for (int i = 0; i < k; i++)
            {
                if (r >= 0 && g.Onward[i][c] > 0f)
                {
                    handed[i][r] += g.Onward[i][c];
                    any[r] = true;
                }
                if (second >= 0 && g.OnwardSecond[i][c] > 0f)
                {
                    handed[i][second] += g.OnwardSecond[i][c];
                    any[second] = true;
                }
            }
        }
        var lost = new double[k];
        for (int c = 0; c < n; c++)
        {
            if (!any[c])
                continue;
            result.Cells++;
            bool broke = false;
            for (int i = 0; i < k; i++)
            {
                float arrived = g.Walked[c] ? g.DropLoad[i][c] - g.Added[i][c] : b != null ? b.Offered[i][c] : 0f;
                float gap = handed[i][c] - arrived;
                lost[i] += gap;
                if (Beyond(Math.Abs(gap), RoundingGuard(Math.Max(handed[i][c], arrived)) + (g.Walked[c] ? DifferenceRounding(g.DropLoad[i][c]) : 0f)))
                {
                    broke = true;
                    result.Break(Math.Abs(gap), c, i);
                }
            }
            if (broke)
                result.Breaks++;
        }
        for (int i = 0; i < k; i++)
            result.ByClass[i] = (float)lost[i];
        return result;
    }

    /// <summary>
    /// Check 1 on the laying step, per source cell: with in = what the walk dropped there + what was carried to it and out = what
    /// the ground took from it + what went on with the water or left the map, the ladder holds and the total closes.
    /// <c>ByClass</c>: per class, out - in summed over the cells.
    /// </summary>
    public static SedimentCheck ConservationLaid(LaidBooks b)
    {
        int k = b.Offered.Length, n = b.Kind.Length, fines = k - 1;
        var result = new SedimentCheck { ByClass = new float[k] };
        var byClass = new double[k];
        for (int c = 0; c < n; c++)
        {
            double cumIn = 0, cumOut = 0;
            bool broke = false, any = false;
            for (int i = 0; i < k; i++)
            {
                double into = b.Offered[i][c] + b.Carried[i][c], outOf = b.Laid[i][c] + b.Out[i][c];
                any |= into > 0 || outOf > 0;
                byClass[i] += outOf - into;
                cumIn += into;
                cumOut += outOf;
                float over = (float)(i < fines ? cumOut - cumIn : Math.Abs(cumOut - cumIn));
                if (Beyond(over, RoundingGuard((float)cumIn)))
                {
                    broke = true;
                    result.Break(over, c, i);
                }
            }
            if (any)
                result.Cells++;
            if (broke)
                result.Breaks++;
        }
        for (int i = 0; i < k; i++)
            result.ByClass[i] = (float)byClass[i];
        return result;
    }

    /// <summary>
    /// Check 1 on the laying step, over the map: per class, what the walk dropped is what lies on the map's ground plus what ended
    /// in the sea, in a closed basin, off the map's edge, as washload or unplaced. <c>Cells</c> is the number of classes,
    /// <c>Breaks</c> the sizes at which the ladder (or, for all classes together, the total) does not close; <c>ByClass</c>: on the
    /// ground + ended - dropped.
    /// </summary>
    public static SedimentCheck MapTotalsLaid(LaidBooks b)
    {
        int k = b.Offered.Length, fines = k - 1;
        var result = new SedimentCheck { ByClass = new float[k], Cells = k };
        double cumIn = 0, cumOut = 0;
        for (int i = 0; i < k; i++)
        {
            double offered = 0, onBed = 0;
            for (int c = 0; c < b.Offered[i].Length; c++)
            {
                offered += b.Offered[i][c];
                onBed += b.OnBed[i][c];
            }
            double ended = (double)b.Sea[i] + b.Lake[i] + b.Exit[i] + b.Washload[i] + b.Unplaced[i];
            result.ByClass[i] = (float)(onBed + ended - offered);
            cumIn += offered;
            cumOut += onBed + ended;
            float over = (float)(i < fines ? cumOut - cumIn : Math.Abs(cumOut - cumIn));
            if (Beyond(over, RoundingGuard((float)cumIn)))
            {
                result.Breaks++;
                result.Break(over, -1, i);
            }
        }
        return result;
    }

    /// <summary>
    /// Check 2 on the walk: at every cell, no class settled more than the drop law gives for the load that was there
    /// (<see cref="GrainLoads.DropAt"/> on <see cref="GrainLoads.DropLoad"/> with the flow the walk recorded: capacity, speed, depth,
    /// slope, step and the junction's two sides). <c>ByClass</c>: units settled beyond the law.
    /// </summary>
    public static SedimentCheck SettlesWhereFlowAllows(GrainLoads g)
    {
        int k = g.Count, n = g.Walked.Length;
        var result = new SedimentCheck { ByClass = new float[k] };
        float[] load = new float[k], drop = new float[k];
        for (int c = 0; c < n; c++)
        {
            if (!g.Walked[c])
                continue;
            result.Cells++;
            LawDrop(g, c, null, load, drop);
            bool broke = false;
            for (int i = 0; i < k; i++)
            {
                float over = g.Deposit[i][c] - drop[i];
                if (Beyond(over, RoundingGuard(load[i])))
                {
                    broke = true;
                    result.ByClass[i] += over;
                    result.Break(over, c, i);
                }
            }
            if (broke)
                result.Breaks++;
        }
        return result;
    }

    /// <summary>
    /// Check 2 on the laying step: from a running-water cell the ground takes no more of a class than the drop law gives for the
    /// walk's load there plus the load carried to it (and never less is allowed than the walk's own drop, which check 2 on the walk
    /// covers), plus what its floods laid beside it; a seep lays nothing. Still water lays all it is given (the jet and the
    /// still-water fill), so it is not measured here. <c>ByClass</c>: units laid beyond the law.
    /// </summary>
    public static SedimentCheck LaysWhereFlowAllows(GrainLoads g, LaidBooks b)
    {
        int k = g.Count, n = b.Kind.Length, fines = k - 1;
        var result = new SedimentCheck { ByClass = new float[k] };
        float[] load = new float[k], drop = new float[k], carried = new float[k];
        for (int c = 0; c < n; c++)
        {
            byte kind = b.Kind[c];
            if (kind != LaidBooks.Running && kind != LaidBooks.Seep)
                continue;
            if (kind == LaidBooks.Running && !g.Walked[c])
            {
                result.Skipped++; // the walk recorded no flow here (never on a valid network): nothing to measure against
                continue;
            }
            result.Cells++;
            if (kind == LaidBooks.Running)
            {
                for (int i = 0; i < k; i++)
                    carried[i] = b.Carried[i][c];
                LawDrop(g, c, carried, load, drop);
            }
            bool broke = false;
            for (int i = 0; i < k; i++)
            {
                // What floods carry is laid by the overbank law whatever the cell's own water does, so it is allowed on both kinds.
                float allowed = (kind == LaidBooks.Seep ? 0f : Math.Max(drop[i], g.Deposit[i][c])) + b.FloodLaid[i][c];
                float over = (float)b.Laid[i][c] - allowed;
                if (Beyond(over, RoundingGuard(kind == LaidBooks.Seep ? (float)b.Laid[i][c] : load[i])))
                {
                    broke = true;
                    result.ByClass[i] += over;
                    result.Break(over, c, i);
                }
            }
            if (broke)
                result.Breaks++;
        }
        return result;
    }

    /// <summary>
    /// Reported with check 2, not a verdict: per class, the units the laws said to lay from running-water cells that the ground had
    /// no room for and that travelled on with the water (<see cref="LaidBooks.Due"/> minus <see cref="LaidBooks.Laid"/>).
    /// </summary>
    public static float[] MovedOnForWantOfRoom(LaidBooks b)
    {
        int k = b.Offered.Length;
        var moved = new double[k];
        for (int c = 0; c < b.Kind.Length; c++)
        {
            if (b.Kind[c] != LaidBooks.Running)
                continue;
            for (int i = 0; i < k; i++)
                moved[i] += Math.Max(0f, b.Due[i][c] - (float)b.Laid[i][c]);
        }
        var result = new float[k];
        for (int i = 0; i < k; i++)
            result[i] = (float)moved[i];
        return result;
    }

    /// <summary>The drop law at walked cell <paramref name="c"/> on the walk's load there plus <paramref name="extra"/> (null: none).</summary>
    private static void LawDrop(GrainLoads g, int c, float[] extra, float[] load, float[] drop)
    {
        for (int i = 0; i < load.Length; i++)
            load[i] = g.DropLoad[i][c] + (extra != null ? extra[i] : 0f);
        g.DropAt(c, load, g.DropCapacity[c], g.DropSlowShare[c], g.DropSlowCap[c], g.DropStep[c], g.Slope[c], g.DropStill[c], g.DropThreshold[c], drop);
    }

    /// <summary>
    /// Check 3: the load left after the bed has taken its share is never coarser than the load that reached the cell. For every
    /// size below the finest, the share of the classes that coarse or coarser in the load left is no larger than their share in the
    /// load that arrived (plus what the cell added). On the walk alone (<paramref name="b"/> null): in =
    /// <see cref="GrainLoads.DropLoad"/>, left = handed on + what floods took. With the laying step: in also counts the load carried to
    /// the cell for want of room upstream, and left what went on again (<see cref="LaidBooks.Out"/>) and what the floodplain
    /// took, so it is the water's whole load less what the laying step put on the bed. <c>Worst</c> is the
    /// largest rise as a share of the load that reached the cell; <c>ByClass</c> the units of each size (that class and coarser)
    /// carried on beyond their share.
    /// </summary>
    public static SedimentCheck LoadCarriedOn(GrainLoads g, LaidBooks b = null)
    {
        int k = g.Count, n = g.Walked.Length, fines = k - 1;
        var result = new SedimentCheck { ByClass = new float[k] };
        float[] into = new float[k], on = new float[k];
        for (int c = 0; c < n; c++)
        {
            bool walked = g.Walked[c];
            if (!walked && (b == null || b.Kind[c] == LaidBooks.None))
                continue;
            float inTotal = 0f, onTotal = 0f;
            for (int i = 0; i < k; i++)
            {
                into[i] = (walked ? g.DropLoad[i][c] : b.Offered[i][c]) + (b != null ? b.Carried[i][c] : 0f);
                on[i] = (walked ? g.Onward[i][c] + g.OnwardSecond[i][c] : 0f) + (b != null ? (float)b.Out[i][c] : 0f);
                // What floods took left the channel with the water, by the overbank law: with the books of the laying step, the part
                // the floodplain took (what it refused is in Out already); on the walk alone, all of it.
                on[i] += b != null ? b.FloodLaid[i][c] : walked && g.Overbank != null ? g.Overbank[i][c] : 0f;
                inTotal += into[i];
                onTotal += on[i];
            }
            if (inTotal <= 0f || onTotal <= 0f)
                continue;
            result.Cells++;
            float cumIn = 0f, cumOn = 0f;
            bool broke = false;
            for (int i = 0; i < k - 1; i++)
            {
                cumIn += into[i];
                cumOn += on[i];
                float rise = cumOn - cumIn * (onTotal / inTotal);
                if (Beyond(rise, RoundingGuard(inTotal)))
                {
                    broke = true;
                    result.ByClass[i] += rise;
                    result.Break(rise / inTotal, c, i);
                }
            }
            if (broke)
                result.Breaks++;
        }
        return result;
    }
}
