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

    /// <summary>
    /// The lake layer splits a hollow where a flowing river crosses it and applies the lake rule to each body on its own. A shallow
    /// body cut off from the deep part stays dry by that same law, so a dry hollow there is not a defect; the deep body is lake water.
    /// One row: deep pit x=1..2 (floor 0), the river at x=3, a shallow dip x=4..5 (floor 0.6), rim at x=0 and x=6 (spill 1 m); the
    /// balance stands the water at 0.8 m, so the deep body is 0.8 m deep (a lake) and the shallow one 0.2 m (under the 0.25 m rule).
    /// </summary>
    [Fact]
    public void ABodyARiverCutsOffIsJudgedByTheLakeRuleOnItsOwn()
    {
        float[] ground = { 1f, 0f, 0f, 0.5f, 0.6f, 0.6f, 1f };
        float[] spill = { 1f, 1f, 1f, 1f, 1f, 1f, 1f };
        var level = new float[ground.Length];
        for (int i = 0; i < level.Length; i++)
            level[i] = spill[i] - ground[i] > 1e-4f ? 0.8f : float.NaN;
        bool Holds(float floor, float l) => l - floor >= 0.25f;
        bool[] lake = DryHollowBalance.LakeWater(ground, spill, level, i => i == 3, i => i == 3, Holds, ground.Length, 1);
        Assert.Equal(new[] { false, true, true, false, false, false, false }, lake);

        // The map leaves the shallow dip dry: a playa, not a failure.
        int[] shallowDry = { -1, -1, -1, -1, 0, 0, -1 };
        DryHollowBalance.Verdict v = DryHollowBalance.Judge(shallowDry, 1, ground, level, lake);
        Assert.False(v.Fails);
        Assert.Equal(1, v.Playas);

        // The map leaves the deep pit dry: the balance holds a lake there, so it fails.
        int[] deepDry = { -1, 0, 0, -1, -1, -1, -1 };
        Assert.True(DryHollowBalance.Judge(deepDry, 1, ground, level, lake).Fails);

        // Without the river the hollow is one body and the shallow dip is part of the lake.
        bool[] whole = DryHollowBalance.LakeWater(ground, spill, level, null, null, Holds, ground.Length, 1);
        Assert.True(whole[4] && whole[5]);
    }

    /// <summary>Several dry hollows at once: one the balance fills, one playa, one outside the balanced hollows, one partly balanced.</summary>
    [Fact]
    public void SeveralHollowsAreCountedEachByItsOwnVerdict()
    {
        // Ten cells: hollow 0 at x=0..1 a playa, hollow 1 at x=3..4 balanced and lake water at x=4, hollow 2 at x=6..7 unbalanced,
        // hollow 3 at x=8..9 partly balanced (x=8 NaN, x=9 a playa cell).
        int[] labels = { 0, 0, -1, 1, 1, -1, 2, 2, 3, 3 };
        var ground = new float[10];
        float nan = float.NaN;
        float[] level = { 0.1f, 0.1f, nan, 1f, 1f, nan, nan, nan, nan, 0.1f };
        var lake = new bool[10];
        lake[4] = true;
        DryHollowBalance.Verdict v = DryHollowBalance.Judge(labels, 4, ground, level, lake);
        Assert.True(v.Fails);
        Assert.Equal(1, v.Wet);
        Assert.Equal(2, v.WetCells);
        Assert.Equal(4, v.FirstWetAt);
        Assert.Equal(2, v.Playas);
        Assert.Equal(4, v.PlayaCells);
        Assert.Equal(1, v.Unbalanced);
        Assert.Equal(2, v.UnbalancedCells);
    }
}
