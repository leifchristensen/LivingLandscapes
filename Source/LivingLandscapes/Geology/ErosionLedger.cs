using System;

namespace LivingLandscapes.Geology;

/// <summary>
/// The erosion model's sediment ledger over a whole run, in model height units with double accumulators (plan section 4):
/// eroded + yield = kept + lake + sea + landEdgeOutlet + lost + dropped. Sea: what the rivers hand to the sea leaves this model; the map's
/// river step lays the rivers' load on the sea floor (owner decision 2026-12-17). <see cref="Dropped"/> is the
/// height the outlet clamp and the bed cap take off ground; it is a sink like the others. The world rivers' yield is thousands to millions of
/// times the eroded ground, so <see cref="Closure"/> alone cannot see an error in the eroded terms; <see cref="ErodedClosure"/> is reported beside it.
/// </summary>
public sealed class ErosionLedger
{
    public double Eroded, Yield, Kept, Lake, Sea, LandEdgeOutlet, Lost, Dropped;

    private double Sinks => Kept + Lake + Sea + LandEdgeOutlet + Lost + Dropped;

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
