using System;
using LivingLandscapes.DevTools;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>The narrowest point of the widest way through water, reported for each river's mouth (issue #418).</summary>
public class WaterPassageTests
{
    private const int Size = 21;

    // Water everywhere left of x=6 and right of x=14; land between, with gaps cut along z.
    private static float Across(Func<int, int, bool> gap)
    {
        bool Water(int i) => i % Size < 6 || i % Size > 14 || gap(i % Size, i / Size);
        return WaterPassage.Widest(Water, i => i % Size == 0, i => i % Size == Size - 1, Size, Size);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(7)]
    public void AStraightChannelReadsItsWidth(int width) =>
        Assert.Equal(width, Across((x, z) => Math.Abs(z - 10) <= width / 2), 3);

    [Fact]
    public void TheNarrowestPointCounts() =>
        Assert.Equal(3f, Across((x, z) => Math.Abs(z - 10) <= (x == 10 ? 1 : 4)), 3);

    [Fact]
    public void OfTwoWaysTheWiderCounts() =>
        Assert.Equal(5f, Across((x, z) => z == 3 || Math.Abs(z - 13) <= 2), 3);

    [Fact]
    public void AClosedWayReadsZero() => Assert.Equal(0f, Across((x, z) => false));

    [Fact]
    public void WithoutAnEndThereIsNothingToMeasure() =>
        Assert.True(float.IsNaN(WaterPassage.Widest(i => true, i => i == 0, i => false, Size, Size)));

    [Fact]
    public void WithoutAStartThereIsNothingToMeasure() =>
        Assert.True(float.IsNaN(WaterPassage.Widest(i => true, i => false, i => i == 0, Size, Size)));

    [Fact]
    public void AnEvenChannelReadsOneCellLess() => Assert.Equal(3f, Across((x, z) => z >= 9 && z <= 12), 3);

    [Fact]
    public void WaterTouchingAtACornerIsOneCellWide() => Assert.Equal(1f, Across((x, z) => z == x), 3);

    // A coast 50 cells wide and 100 deep (so swapped sizes show): sea below z=30, and a river 9 cells wide running down x=20 to it.
    private const int CoastX = 50, CoastZ = 100, Shore = 30;

    private static bool Sea(int x, int z) => z < Shore;

    private static bool River(int x, int z) => z >= Shore && Math.Abs(x - 20) <= 4;

    private static float Mouth(Func<int, int, bool> land = null, Func<int, int, bool> moreWater = null)
    {
        bool Water(int i)
        {
            int x = i % CoastX, z = i / CoastX;
            return (Sea(x, z) || River(x, z) || (moreWater != null && moreWater(x, z))) && !(land != null && land(x, z));
        }
        var sea = new bool[CoastX * CoastZ];
        for (int i = 0; i < sea.Length; i++)
            sea[i] = Sea(i % CoastX, i / CoastX);
        var course = new System.Collections.Generic.List<int>();
        for (int z = CoastZ - 1; z >= Shore - 1; z--)
            course.Add(z * CoastX + 20);
        return WaterPassage.RiverToSea(Water, sea, course, (Shore - 1) * CoastX + 20, CoastX, CoastZ);
    }

    [Fact]
    public void AnOpenMouthReadsTheRiversWidth() => Assert.Equal(9f, Mouth(), 3);

    [Fact]
    public void ABankInsideTheMouthNarrowsIt() => Assert.Equal(3f, Mouth(land: (x, z) => z >= 35 && z <= 55 && Math.Abs(x - 20) > 1), 3);

    [Fact]
    public void ABankBuiltOutInTheSeaClosesItThoughAPoolIsLeftBehind()
    {
        // The pool inside the bank is more than OpenSea from land at its middle, so only its missing map edge tells it from the sea.
        static int Out(int x, int z) => Math.Max(Math.Abs(x - 20), Shore - 1 - z);
        Assert.Equal(0f, Mouth(land: (x, z) => z < Shore && Out(x, z) is 16 or 17), 3);
    }

    [Fact]
    public void AnotherStreamsMouthDoesNotCount() =>
        Assert.Equal(0f, Mouth(land: (x, z) => z == 40 && x < 30, moreWater: (x, z) => z >= Shore && x >= 35 && x <= 45), 3);
}
