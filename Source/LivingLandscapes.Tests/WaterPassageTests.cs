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
}
