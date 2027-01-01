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

    [Fact]
    public void TheWaterNearACourseCell_IsFoundWithinTheRiversWidth_AndNoFarther()
    {
        // One row: water body 0 at the left, a dry gap, body 1 at the right.
        int[] body = { 0, 0, -1, -1, -1, -1, 1, 1 };
        Assert.Equal(new[] { 0 }, WorldWidthMath.BodiesNear(3, 2f, body, 8, 1));
        Assert.Equal(new[] { 1 }, WorldWidthMath.BodiesNear(5, 1f, body, 8, 1));
        Assert.Empty(WorldWidthMath.BodiesNear(4, 1f, body, 8, 1));
        // A river broken in the middle has no water common to both its ends.
        Assert.False(WorldWidthMath.BodiesNear(0, 2f, body, 8, 1).Overlaps(WorldWidthMath.BodiesNear(7, 2f, body, 8, 1)));
    }
}
