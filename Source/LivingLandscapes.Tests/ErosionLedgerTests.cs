using System;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

public class ErosionLedgerTests
{
    [Fact]
    public void Ledger_ClosesWhenEverythingIsAccountedFor()
    {
        var l = new ErosionLedger { Eroded = 10, Yield = 5, Kept = 6, Lake = 1, Sea = 5.5, LandEdgeOutlet = 1.5, Lost = 1 };
        Assert.True(Math.Abs(1.0 - l.Closure) < 1e-5);
        l.Lost += 0.01;
        Assert.True(Math.Abs(1.0 - l.Closure) > 1e-5);
    }

    [Fact]
    public void Ledger_DroppedIsASinkAndTheErodedTermsCloseOnTheirOwn()
    {
        // The world river's yield is a million times the eroded ground, as in the real logs.
        var l = new ErosionLedger { Eroded = 1e6, Yield = 1e12, Kept = 4e5, Lake = 1e5, Sea = 1e12 + 2.5e5, LandEdgeOutlet = 3e5, Lost = 2e5, Dropped = 1e5 };
        // Computed here so the test reads the ledger, not a magic number.
        double sinks = l.Kept + l.Lake + l.Sea + l.LandEdgeOutlet + l.Lost + l.Dropped;
        l.Eroded = sinks - l.Yield;
        Assert.True(Math.Abs(1.0 - l.Closure) < 1e-12);
        Assert.True(Math.Abs(1.0 - l.ErodedClosure) < 1e-9, $"eroded closure {l.ErodedClosure}");
        // Dropped counts: forget it and the eroded closure shows it.
        double dropped = l.Dropped;
        l.Dropped = 0.0;
        Assert.True(Math.Abs(1.0 - l.ErodedClosure) > 0.05, $"eroded closure {l.ErodedClosure}");
        l.Dropped = dropped;
        // An error of 1% of the eroded ground is invisible to the whole closure and plain to the eroded one.
        l.Lost += 0.01 * l.Eroded;
        Assert.True(Math.Abs(1.0 - l.Closure) < 1e-5);
        Assert.True(Math.Abs(1.0 - l.ErodedClosure) > 0.009);
    }

    [Fact]
    public void YieldDivisor_CountsOnlyCellsThatAreNotOutlets()
    {
        var eroded = new float[] { 1f, 2f, 3f, 4f };
        var outlet = new[] { false, false, true, true };
        Assert.Equal(1.5, ErosionLedger.YieldDivisor(eroded, outlet, out int land), 6);
        Assert.Equal(2, land);
        outlet[2] = false; // one more land cell shares the same eroded total
        Assert.Equal(2.0, ErosionLedger.YieldDivisor(eroded, outlet, out land), 6);
        Assert.Equal(3, land);
    }

    [Fact]
    public void ErosionDeposit_YieldFollowsTheOutletsEachPass()
    {
        // Two land cells in a row draining to a base-level cell; a world river brings 10 cells of inflow into the first.
        float[] Run(bool[] outlet)
        {
            var h = new float[] { 3f, 2f, 0f };
            var eroded = new float[] { 0.5f, 0.9f, 0f };
            var load = new float[3];
            var inflow = new float[] { 10f, 0f, 0f };
            var receiver = new[] { 1, 2, -1 };
            var area = new float[] { 11f, 12f, 13f };
            var stack = new[] { 2, 1, 0 };
            var delivered = new float[3];
            ErosionDeposit.ApplyWithLedger(h, eroded, load, inflow, receiver, area, stack, 3, outlet, new bool[3], new float[3], new float[3],
                1f, delivered, out _, out _);
            return delivered;
        }
        float a = Run(new[] { false, false, true })[2];
        float b = Run(new[] { false, true, true })[2]; // the second cell is an outlet now: fewer land cells, so a bigger yield per cell
        Assert.NotEqual(a, b);
    }
}
