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
}
