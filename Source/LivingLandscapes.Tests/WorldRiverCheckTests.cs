using System.Collections.Generic;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>The rules behind invariant 11 (where a world river leaves) and invariant 14 (its water reaches the exit).</summary>
public class WorldRiverCheckTests
{
    private static RiverExitRule.Link Land(float heading, int riverDist) =>
        new RiverExitRule.Link { Heading = heading, RiverDist = riverDist };

    private static RiverExitRule.Link Water(float heading) =>
        new RiverExitRule.Link { Heading = heading, RiverDist = 0, Water = true };

    private static (bool found, bool sea, float heading) Exit(bool delta, bool coastal, params RiverExitRule.Link[] links)
    {
        bool found = RiverExitRule.TryExpected(links, delta, coastal, out bool sea, out float heading);
        return (found, sea, heading);
    }

    [Fact]
    public void NoLinkNoExit() => Assert.False(Exit(true, true).found);

    [Fact]
    public void CoastalDeltaEndsInTheSeaWhateverItsLinks() =>
        Assert.True(Exit(true, true, Land(10f, 5), Land(100f, 3), Land(200f, 9)).sea);

    // World seed "pond", tile 92882, as the summary's "world river facts" line records it: a coastal delta tile with sea
    // to the south and south-east, one link to the sea tile and two to land.
    [Fact]
    public void Tile92882EndsInTheSea()
    {
        var south = new RiverExitRule.Link { Heading = 180.1f, RiverDist = 0, Water = true };
        Assert.True(Exit(true, true, south, Land(298.4f, 2), Land(0.1f, 2)).sea);
    }

    [Fact]
    public void InlandDeltaFollowsTheDownstreamLink() =>
        Assert.Equal((true, false, 100f), Exit(true, false, Land(10f, 5), Land(100f, 3), Land(200f, 9)));

    [Fact]
    public void CoastWithoutDeltaFollowsTheDownstreamLink() =>
        Assert.Equal((true, false, 100f), Exit(false, true, Land(10f, 5), Land(100f, 3)));

    [Fact]
    public void AWaterLinkIsTheMouth() =>
        Assert.Equal((true, false, 90f), Exit(false, true, Land(10f, 0), Water(90f), Land(200f, 9)));

    [Fact]
    public void ASingleLinkOnTheCoastEndsInTheSea() => Assert.True(Exit(false, true, Land(10f, 5)).sea);

    [Fact]
    public void ASingleLinkInlandIsTheExit() => Assert.Equal((true, false, 10f), Exit(false, false, Land(10f, 5)));

    // The check's own answer for a link into the sea stays that link's side (AWaterLinkIsTheMouth); whether the sea lies there is asked apart.
    [Fact]
    public void AnUnmarkedRiverReachesTheSeaByItsLinkIntoTheSea()
    {
        var sea = new RiverExitRule.Link { Heading = 90f, Water = true, Sea = true };
        Assert.True(RiverExitRule.ReachesSea(new[] { Land(10f, 1), sea }, false, true));
        Assert.True(RiverExitRule.ReachesSea(new[] { Land(10f, 1) }, false, true));
        Assert.True(RiverExitRule.ReachesSea(new[] { Land(10f, 5), Land(100f, 3) }, true, true));
    }

    [Fact]
    public void ARiverIntoALakeOrOnToAnotherTileDoesNotReachTheSea()
    {
        Assert.False(RiverExitRule.ReachesSea(new[] { Land(10f, 1), Water(90f) }, false, true));
        Assert.False(RiverExitRule.ReachesSea(new[] { Land(10f, 5), Land(100f, 3) }, false, true));
        Assert.False(RiverExitRule.ReachesSea(new RiverExitRule.Link[0], true, true));
    }

    // A river of 6 cells in a line from the west edge (cell 0) to the east end (cell 5), and 4 more cells: 6..9.
    private static int[] Line()
    {
        return new[] { 1, 2, 3, 4, 5, -1, 7, -1, -1, -1 };
    }

    private static List<WorldRiverWater> Trace(int[] receiver, int[] secondary, float[] share, bool backwater, bool[] course = null)
    {
        int n = receiver.Length;
        var inflow = new float[n];
        var source = new bool[n];
        inflow[0] = 100f;
        source[0] = true;
        return WorldDischarge.Trace(receiver, secondary, share, inflow, source, i => i == 0, course, _ => backwater);
    }

    private static (int[] secondary, float[] share) Division(int at, int to, float share)
    {
        var secondary = new int[10];
        var shares = new float[10];
        for (int i = 0; i < 10; i++)
            secondary[i] = -1;
        secondary[at] = to;
        shares[at] = share;
        return (secondary, shares);
    }

    [Fact]
    public void AnUndividedRiverArrivesWhole()
    {
        (int[] secondary, float[] share) = Division(0, -1, 0f);
        WorldRiverWater river = Assert.Single(Trace(Line(), secondary, share, false));
        Assert.Equal(0, river.Entry);
        Assert.Equal(1.0, river.ShareReaching(c => c == 5, null), 9);
    }

    [Fact]
    public void ABranchThatRejoinsCounts()
    {
        // 1 sends a quarter to 6, which runs to 7 and back into cell 4.
        int[] receiver = Line();
        receiver[7] = 4;
        (int[] secondary, float[] share) = Division(1, 6, 0.25f);
        Assert.Equal(1.0, Trace(receiver, secondary, share, false)[0].ShareReaching(c => c == 5, null), 9);
    }

    [Fact]
    public void WaterLeavingElsewhereIsMissing()
    {
        (int[] secondary, float[] share) = Division(1, 6, 0.25f);
        Assert.Equal(0.75, Trace(Line(), secondary, share, false)[0].ShareReaching(c => c == 5, null), 9);
    }

    [Fact]
    public void WaterEndingInTheExitSeaHasArrivedWhereverItLeftTheCourse()
    {
        // Owner decision 2026-12-22: a river that reaches the sea its mouth lies in has arrived, whether the water left the
        // course as a delta's distributary (inside the backwater) or farther upstream. Until then the second case was missing.
        (int[] secondary, float[] share) = Division(1, 6, 0.25f);
        var sea = new bool[10];
        sea[5] = sea[7] = true;
        Assert.Equal(1.0, Trace(Line(), secondary, share, true)[0].ShareReaching(c => c == 5, sea), 9);
        Assert.Equal(1.0, Trace(Line(), secondary, share, false)[0].ShareReaching(c => c == 5, sea), 9);
        // Water that ends on land or in an inland pool is still missing, with the sea known.
        var seaAtTheMouthOnly = new bool[10];
        seaAtTheMouthOnly[5] = true;
        Assert.Equal(0.75, Trace(Line(), secondary, share, false)[0].ShareReaching(c => c == 5, seaAtTheMouthOnly), 9);
        Assert.Equal(0.75, Trace(Line(), secondary, share, true)[0].ShareReaching(c => c == 5, seaAtTheMouthOnly), 9);
    }

    [Fact]
    public void ABranchThatReturnsToTheCourseIsNoLongerStray()
    {
        int[] receiver = Line();
        receiver[7] = 4;
        (int[] secondary, float[] share) = Division(1, 6, 0.25f);
        var course = new[] { true, true, true, true, true, true, false, false, false, false };
        var sea = new bool[10];
        sea[5] = true;
        WorldRiverWater river = Trace(receiver, secondary, share, false, course)[0];
        Assert.DoesNotContain(river.Ends, e => e.strayed);
    }

    [Fact]
    public void SpringsAreOneRiverAndEdgeEntriesOneEach()
    {
        int[] receiver = Line();
        receiver[7] = 4;
        var secondary = new[] { -1, -1, -1, -1, -1, -1, -1, -1, -1, -1 };
        var inflow = new float[10];
        var source = new bool[10];
        inflow[0] = 100f;
        inflow[2] = 10f;
        inflow[6] = 30f;
        source[0] = source[2] = source[6] = true;
        List<WorldRiverWater> rivers = WorldDischarge.Trace(receiver, secondary, new float[10], inflow, source, i => i == 0, null, _ => false);
        Assert.Equal(2, rivers.Count);
        Assert.Equal(100.0, rivers[0].Discharge);
        Assert.Equal(-1, rivers[1].Entry);
        Assert.Equal(40.0, rivers[1].Discharge);
    }
}
