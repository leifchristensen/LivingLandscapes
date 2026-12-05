using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

public class WorldWidthTests
{
    private const int Size = 15;

    // A river running along x (across is +z), water in rows z0..z1.
    private static int Wet(int z0, int z1, float planned) =>
        WorldWidthMath.WetAcross(7, 7, 0f, 1f, planned, Size, Size, i => i / Size >= z0 && i / Size <= z1);

    [Fact]
    public void AOneCellSlotUnderASixCellRiverIsAThread()
    {
        Assert.Equal(1, Wet(7, 7, 6f));
        Assert.True(WorldWidthMath.IsThread(Wet(7, 7, 6f), 6f));
    }

    [Fact]
    public void AFullWidthRiverIsNotAThread()
    {
        Assert.False(WorldWidthMath.IsThread(Wet(4, 10, 6f), 6f));
    }

    [Fact]
    public void WaterBeyondThePlannedWidthDoesNotCount()
    {
        Assert.Equal(7, Wet(0, 14, 6f));
    }

    [Fact]
    public void TheWindowStopsAtTheMapEdge()
    {
        Assert.Equal(4, WorldWidthMath.WetAcross(0, 0, 0f, 1f, 6f, Size, Size, _ => true));
    }
}
