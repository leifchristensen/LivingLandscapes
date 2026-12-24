using System;
using LivingLandscapes.Geology;
using LivingLandscapes.Principles;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// A river at the landscape scale (issue 388, owner 2026-12-24): it keeps its real depth, speed and bed slope, and only its
/// width is shortened. So the same real river has the same depth, the same slope and the same water through each metre of
/// its width at every setting of the scale.
/// </summary>
public class ChannelGeometryTests
{
    private const float K = 0.04f;
    private const double Tile = 30000, TrueScale = 8;
    private static readonly double[] Ratios = { 1, 10, 30, 60, 120 };

    private static ChannelGeometry At(double ratio) => new ChannelGeometry(K, 1f, Tile, ratio, TrueScale);

    [Theory]
    [InlineData(4)]
    [InlineData(15)]
    [InlineData(80)]
    [InlineData(400)]
    public void TheWaterThroughEachMetreOfWidthIsTheSameAtEveryScale(float realWidth)
    {
        double trueScalePerMetre = At(1).DischargeForRealWidth(realWidth) / realWidth;
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = At(ratio);
            float q = g.DischargeForRealWidth(realWidth);
            Assert.Equal(trueScalePerMetre, q / g.MapWidth(q), trueScalePerMetre * 1e-4);
        }
    }

    [Theory]
    [InlineData(4, 0.17)]
    [InlineData(15, 0.48)]
    [InlineData(80, 1.77)]
    [InlineData(400, 6.20)]
    public void ARiverHasItsRealDepthAtEveryScale(float realWidth, double realDepth)
    {
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = At(ratio);
            Assert.Equal(realDepth, g.Depth(g.DischargeForRealWidth(realWidth)), 2);
        }
    }

    [Theory]
    [InlineData(15)]
    [InlineData(80)]
    [InlineData(400)]
    public void ARiversBedSlopeDoesNotChangeWithTheScale(float realWidth)
    {
        float trueScale = FlowResistance.GradedSlopeForWidthFloat(realWidth, FlowResistance.DefaultManningN);
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = At(ratio);
            float drawn = g.MapWidth(g.DischargeForRealWidth(realWidth));
            Assert.Equal(trueScale, g.GradedSlopeOfMapWidth(drawn, FlowResistance.DefaultManningN), trueScale * 1e-3);
        }
    }

    [Theory]
    [InlineData(4, 4.0)]
    [InlineData(15, 10.4)]
    [InlineData(80, 21.0)]
    [InlineData(400, 41.1)]
    public void TheWaterOfARealRiverDrawsItAtTheScalesWidth(float realWidth, double cells)
    {
        ChannelGeometry g = At(120);
        float q = g.DischargeForRealWidth(realWidth);
        Assert.Equal(cells, g.MapWidth(q), 1);
        Assert.Equal(realWidth, g.RealWidth(q), 2);
    }

    [Fact]
    public void AStreamAtTrueScaleIsThePlainHydraulicGeometryToTheLastDigit()
    {
        // Streams up to the true-scale length must keep the float arithmetic the terrain code always used (#262).
        ChannelGeometry g = At(120);
        foreach (float q in new[] { 1f, 37f, 1500f, 2500f, 9999f, 22500f, 39000f })
        {
            float before = K * (float)HydraulicGeometry.Width(q, seepLoss: 0.0, widthPerSqrtDischarge: 1.0);
            Assert.Equal(before, g.MapWidth(q));
            Assert.Equal(q, g.DischargeOfDrawnWidth(q));
        }
        Assert.Equal(HydraulicGeometry.DischargeForWidthFloat(2f, K), g.DischargeForMapWidth(2f));
        Assert.Equal(HydraulicGeometry.DischargeForWidthFloat(2.5f, K), g.DischargeForMapWidth(2.5f));
    }

    [Fact]
    public void AtTrueScaleNothingIsShortened()
    {
        ChannelGeometry g = At(1);
        float q = g.DischargeForRealWidth(400f);
        Assert.Equal(400f, g.MapWidth(q), 2);
        float plain = HydraulicGeometry.DischargeForWidthFloat(400f, K);
        Assert.Equal(plain, q, plain * 1e-5f);
    }

    [Fact]
    public void WidthNeverFallsWhenWaterIsAdded()
    {
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = At(ratio);
            float lastWidth = 0f, lastDepth = 0f;
            for (float q = 1f; q < 5e8f; q *= 1.5f)
            {
                Assert.True(g.MapWidth(q) >= lastWidth, $"1:{ratio}: width falls at discharge {q}");
                Assert.True(g.Depth(q) >= lastDepth, $"1:{ratio}: depth falls at discharge {q}");
                lastWidth = g.MapWidth(q);
                lastDepth = g.Depth(q);
            }
        }
    }

    [Fact]
    public void WidthAndWaterHaveNoStepWhereShorteningBegins()
    {
        ChannelGeometry g = At(120);
        float atKnee = HydraulicGeometry.DischargeForWidthFloat((float)TrueScale, K);
        Assert.Equal(g.MapWidth(atKnee * 0.999f), g.MapWidth(atKnee * 1.001f), 1);
        Assert.Equal(g.DischargeForMapWidth(7.99f), g.DischargeForMapWidth(8.01f), g.DischargeForMapWidth(8f) * 0.01f);
    }

    [Fact]
    public void RiversThatJoinMakeAWiderRiverThanEitherAndNoWiderThanBothSideBySide()
    {
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = At(ratio);
            float a = g.MapWidth(g.DischargeForRealWidth(80f)), b = g.MapWidth(g.DischargeForRealWidth(400f));
            float joined = g.JoinedMapWidth(new[] { a, b });
            Assert.True(joined > b && joined < a + b, $"1:{ratio}: {a} and {b} join to {joined}");
        }
    }

    [Theory]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(21)]
    [InlineData(41)]
    public void TheRealLengthOfADrawnLengthGivesThatDrawnLengthBack(double drawn)
    {
        foreach (double ratio in Ratios)
        {
            double real = LandscapeScale.RealLength(drawn, Tile, ratio, TrueScale);
            Assert.Equal(drawn, LandscapeScale.MapLength(real, Tile, ratio, TrueScale), 6);
        }
    }

    [Fact]
    public void WithoutAScaleTheGeometryIsThePlainHydraulicGeometry()
    {
        ChannelGeometry g = ChannelGeometry.TrueScale(K);
        float q = HydraulicGeometry.DischargeForWidthFloat(30f, K);
        Assert.Equal(30f, g.MapWidth(q), 3);
        Assert.Equal(30f, g.RealWidth(q), 3);
        Assert.Equal(HydraulicGeometry.RealDepthForWidth(30), g.Depth(q), 3);
    }
}
