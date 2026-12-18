using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// The map edge a world river comes from never drains that river's water (fr2-2a): <see cref="Outlets.KeepOneOutlet"/> must
/// not reopen a closed upstream edge cell, and must report a land area it then leaves without an outlet.
/// </summary>
public class UpstreamEdgeTests
{
    private const int Size = 6;

    [Fact]
    public void KeepOneOutlet_OpensTheLowestAllowedEdgeCell()
    {
        var ground = new float[Size * Size];
        var baseLevel = new float[Size * Size];
        var regions = new int[Size * Size];
        for (int i = 0; i < baseLevel.Length; i++)
        {
            ground[i] = 10f;
            baseLevel[i] = float.NaN;
        }
        ground[0] = 1f; // lowest edge cell, on the upstream side: it must stay closed
        ground[Size - 1] = 2f; // next lowest, allowed
        int opened = Outlets.KeepOneOutlet(baseLevel, ground, Size, Size, regions, 1, i => i == 0);
        Assert.Equal(1, opened);
        Assert.True(float.IsNaN(baseLevel[0]));
        Assert.Equal(2f, baseLevel[Size - 1]);
    }

    [Fact]
    public void KeepOneOutlet_ReportsAnAreaWhoseEveryEdgeCellMustStayClosed()
    {
        var ground = new float[Size * Size];
        var baseLevel = new float[Size * Size];
        var regions = new int[Size * Size];
        for (int i = 0; i < baseLevel.Length; i++)
            baseLevel[i] = float.NaN;
        int reported = -1;
        int opened = Outlets.KeepOneOutlet(baseLevel, ground, Size, Size, regions, 1, i => true, r => reported = r);
        Assert.Equal(0, opened);
        Assert.Equal(0, reported);
        Assert.All(baseLevel, b => Assert.True(float.IsNaN(b)));
    }

    // A toy world: the neighbour to the east (dx > 0, within 45 degrees) and the one to the north (dz < 0) are river sources.
    private static bool East(float dx, float dz) => dx > 0f && System.Math.Abs(dz) <= dx;
    private static bool North(float dx, float dz) => dz < 0f && System.Math.Abs(dx) <= -dz;

    [Fact]
    public void UpstreamEdge_ClosesOnlyTheEdgeCellsFacingTheSource_CornersIncluded()
    {
        bool[] mask = Outlets.UpstreamEdge(Size, Size, 2.5f, 2.5f, East);
        Assert.NotNull(mask);
        for (int i = 0; i < mask.Length; i++)
            Assert.Equal(Outlets.IsEdge(i, Size, Size) && i % Size - 2.5f > 0f && System.Math.Abs(i / Size - 2.5f) <= i % Size - 2.5f, mask[i]);
        Assert.True(mask[Size - 1]); // the north-east corner sits on the diagonal and belongs to the east sector
        Assert.True(mask[Size * Size - 1]);
        Assert.False(mask[0]);
    }

    [Fact]
    public void UpstreamEdge_IsNullWhenNoTileIsASource_AsForSeaOrARiverStartingOnTheMap()
    {
        Assert.Null(Outlets.UpstreamEdge(Size, Size, 2.5f, 2.5f, (dx, dz) => false));
    }

    [Fact]
    public void UpstreamEdge_ClosesEveryUpstreamSide()
    {
        bool[] mask = Outlets.UpstreamEdge(Size, Size, 2.5f, 2.5f, (dx, dz) => East(dx, dz) || North(dx, dz));
        Assert.True(mask[Size * 2 + Size - 1]); // east side
        Assert.True(mask[2]);                   // north side
        Assert.False(mask[Size * (Size - 1) + 2]); // south side stays open
    }

    [Fact]
    public void UpstreamEdge_NeverClosesTheRiversExit()
    {
        int exit = Size * 2 + Size - 1;
        bool[] mask = Outlets.UpstreamEdge(Size, Size, 2.5f, 2.5f, East, exit);
        Assert.False(mask[exit]);
        Assert.True(mask[Size * 3 + Size - 1]);
    }

    [Fact]
    public void UpstreamEdge_FollowsAnOffCentreRiverCentre()
    {
        // Centre moved to the east side: the north-east corner cell is no longer on the diagonal of the east sector.
        bool[] mask = Outlets.UpstreamEdge(Size, Size, 4.5f, 2.5f, East);
        Assert.False(mask[Size - 1]);
    }
}
