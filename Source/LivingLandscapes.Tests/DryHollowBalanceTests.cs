using LivingLandscapes.DevTools;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// L17 (owner decision 2026-12-12; #152, #234): the dry-hollows check fails a dry hollow only where the closed-basin water balance
/// holds a lake there. A hollow the balance leaves dry (no runoff in a dry climate) is a playa and passes, however large.
/// </summary>
public class DryHollowBalanceTests
{
    // One row of 6 cells: a bowl from x=1 to x=4, floor 0 m at x=2..3, rim 1 m.
    private static readonly float[] Ground = { 1f, 0.5f, 0f, 0f, 0.5f, 1f };
    private static readonly int[] Labels = { -1, 0, 0, 0, 0, -1 };

    private static float[] Level(float level)
    {
        var l = new float[Ground.Length];
        for (int i = 0; i < l.Length; i++)
            l[i] = Labels[i] >= 0 ? level : float.NaN;
        return l;
    }

    private static bool[] Holds(bool holds)
    {
        var h = new bool[Ground.Length];
        for (int i = 0; i < h.Length; i++)
            h[i] = Labels[i] >= 0 && holds;
        return h;
    }

    [Fact]
    public void AHollowTheBalanceLeavesDryIsAPlayaAndPasses()
    {
        // No runoff: the balance level is the floor, and the floor holds no lake.
        DryHollowBalance.Verdict v = DryHollowBalance.Judge(Labels, 1, Ground, Level(0f), Holds(false));
        Assert.False(v.Fails);
        Assert.Equal(1, v.Playas);
        Assert.Equal(4, v.PlayaCells);
        Assert.Equal(0, v.Wet);
    }

    [Fact]
    public void AHollowTheBalanceFillsButTheMapLeavesDryFails()
    {
        // The balance stands the water 0.8 m above the floor, a lake by the lake rule; the map leaves every cell dry.
        DryHollowBalance.Verdict v = DryHollowBalance.Judge(Labels, 1, Ground, Level(0.8f), Holds(true));
        Assert.True(v.Fails);
        Assert.Equal(1, v.Wet);
        Assert.Equal(4, v.WetCells);
        Assert.Equal(1, v.FirstWetAt); // the first cell below the balance level (0.5 m under 0.8 m)
        Assert.Equal(0, v.Playas);
    }

    [Fact]
    public void AHollowOutsideTheBalancedHollowsIsReportedNotFailed()
    {
        var none = new float[Ground.Length];
        for (int i = 0; i < none.Length; i++)
            none[i] = float.NaN;
        DryHollowBalance.Verdict v = DryHollowBalance.Judge(Labels, 1, Ground, none, new bool[Ground.Length]);
        Assert.False(v.Fails);
        Assert.Equal(1, v.Unbalanced);
        Assert.Equal(4, v.UnbalancedCells);
    }

    [Fact]
    public void NoDryHollowsNothingToJudge()
    {
        DryHollowBalance.Verdict v = DryHollowBalance.Judge(new[] { -1, -1 }, 0, new[] { 0f, 0f }, null, null);
        Assert.False(v.Fails);
        Assert.Equal(-1, v.FirstWetAt);
    }
}
