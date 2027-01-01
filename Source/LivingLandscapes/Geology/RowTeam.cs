using System;
using System.Threading;

namespace LivingLandscapes.Geology;

/// <summary>
/// A few threads that work through the rows of a grid together, for a calculation that does so many thousands of times in a row
/// (<see cref="RiverBedFlow"/>). Each thread always gets the same rows. The threads wait awake between the rounds, because a round lasts well under a
/// millisecond; so the team lives only while the calculation runs and must be disposed of. No piece of work may read
/// what another row writes in the same round, and where it writes past its own rows it must write the same value as they do (<see cref="RiverBedFlow"/>
/// works in blocks that can reach into the next run of cells): then the result does not depend on the number of threads.
/// </summary>
internal sealed class RowTeam : IDisposable
{
    // Where each thread's rows begin; the last entry is the number of rows.
    private readonly int[] starts;
    private Action<int, int> work;
    private Exception fault;
    private int round, busy;
    private volatile bool ended;

    /// <param name="threads">Threads in all, the calling one included; 1 runs everything on the caller.</param>
    /// <param name="rows">Number of rows.</param>
    /// <param name="cost">Work in a row, in any unit: the rows are shared out so that each thread gets about as much.</param>
    public RowTeam(int threads, int rows, Func<int, int> cost)
    {
        starts = Share(Math.Max(1, Math.Min(threads, rows)), rows, cost);
        for (int i = 1; i < starts.Length - 1; i++)
        {
            int own = i;
            new Thread(() => Work(own)) { IsBackground = true, Name = "Living Landscapes river" }.Start();
        }
    }

    /// <summary>Where each thread's rows begin, so that each gets about the same work; one more entry closes the last.</summary>
    internal static int[] Share(int threads, int rows, Func<int, int> cost)
    {
        long all = 0, sum = 0;
        for (int r = 0; r < rows; r++)
            all += cost(r);
        var starts = new int[threads + 1];
        int next = 1;
        for (int r = 0; r < rows; r++)
        {
            sum += cost(r);
            while (next < threads && sum * threads >= all * next)
                starts[next++] = r + 1;
        }
        for (; next <= threads; next++)
            starts[next] = rows;
        return starts;
    }

    /// <summary>Runs the work over all rows, from the first number to before the second, and returns when all of it is done.</summary>
    public void Run(Action<int, int> rows)
    {
        int others = starts.Length - 2;
        if (others == 0)
        {
            rows(0, starts[1]);
            return;
        }
        work = rows;
        Volatile.Write(ref busy, others);
        Interlocked.Increment(ref round);
        try
        {
            rows(starts[0], starts[1]);
        }
        finally
        {
            // Also after a fault here: the others still read and write the grid until they are done.
            var wait = new SpinWait();
            while (Volatile.Read(ref busy) > 0)
                wait.SpinOnce(-1);
        }
        if (fault != null)
            throw new InvalidOperationException("A thread of the river calculation failed.", fault);
    }

    private void Work(int own)
    {
        for (int done = 0; ; done++)
        {
            var wait = new SpinWait();
            while (Volatile.Read(ref round) == done)
                wait.SpinOnce(-1);
            if (ended)
                return;
            try
            {
                work(starts[own], starts[own + 1]);
            }
            catch (Exception e)
            {
                fault = e;
            }
            Interlocked.Decrement(ref busy);
        }
    }

    public void Dispose()
    {
        if (ended)
            return;
        ended = true;
        Interlocked.Increment(ref round);
    }
}
