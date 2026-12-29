using System;
using LivingLandscapes.Principles;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>The laws of a river bed's shape across its width (issue #447): bends lean the bed.</summary>
public class RiverBedShapeTests
{
    private const double Slope = 1.86e-3, N = 0.035, Sand = 0.0005;

    private static double Side(double depth) => RiverBedShape.SideSlopeFactor(Sand, depth, RiverBedShape.ShieldsStress(depth, Slope, Sand));

    [Fact]
    public void ShieldsStress_OfAHugeRiverOnGravel() =>
        // 3 m of water on 16 mm gravel at 1.86 m per km: 3 x 0.00186 / (1.65 x 0.016).
        Assert.Equal(0.211, RiverBedShape.ShieldsStress(3, Slope, 0.016), 2);

    [Theory]
    [InlineData(0.7)]
    [InlineData(1.6)]
    public void AChannelOfAnotherWidth_CarriesTheSameWater(double share)
    {
        double depth = HydraulicGeometry.DepthAtWidth(1.4, 80, 80 * share);
        double Flow(double w, double d) => w * d * FlowResistance.ManningSpeed(d, Slope, N);
        Assert.Equal(Flow(80, 1.4), Flow(80 * share, depth), 9);
        Assert.Equal((float)depth, HydraulicGeometry.DepthAtWidthFloat(1.4f, 80f, (float)(80 * share)), 5);
    }

    [Fact]
    public void TheFloatTwins_AgreeWithTheirLaws()
    {
        foreach (float a in new[] { -0.4f, -0.01f, 0f, 0.05f, 0.2f })
            foreach (float x in new[] { -1f, -0.3f, 0.5f, 1f })
                Assert.Equal(RiverBedShape.BendDepthRatio(x, a, 8), RiverBedShape.BendDepthRatioFloat(x, a, 8f), 3);
        foreach (float x in new[] { 0f, 0.4f, 2f, 9f })
            Assert.Equal(RiverBedShape.BankDepthRatio(x, 1.5, 0.65), RiverBedShape.BankDepthRatioFloat(x, 1.5f, 0.65f), 5);
        foreach (float h in new[] { -1f, 0f, 3f, 40f })
            Assert.Equal(BankStress.HighBankRetreat(1.2, h), BankStress.HighBankRetreatFloat(1.2f, h), 5);
    }

    [Fact]
    public void SpiralFlow_IsAboutNineToTenInRealRivers()
    {
        Assert.InRange(RiverBedShape.SpiralFlowFactor(0.6, N), 8, 10);
        Assert.InRange(RiverBedShape.SpiralFlowFactor(3.0, N), 9, 10.5);
        Assert.Equal(0, RiverBedShape.SpiralFlowFactor(1e-9, N));
    }

    [Fact]
    public void BendSideSlope_IsSteeperInATighterBend_AndGoneInAStraightReach()
    {
        double a = RiverBedShape.SpiralFlowFactor(1, N), f = Side(1);
        Assert.Equal(2, RiverBedShape.BendSideSlope(a, f, 1, 100) / RiverBedShape.BendSideSlope(a, f, 1, 200), 9);
        Assert.Equal(0, RiverBedShape.BendSideSlope(a, f, 1, double.PositiveInfinity));
    }

    [Fact]
    public void AWideRiver_TakesFarLongerToLeanThanItsBendsAreLong()
    {
        // In widths: a small river's bed follows its bends, a huge river's cannot.
        Assert.True(RiverBedShape.BedAdaptationLength(15, 0.42, Side(0.42)) / 15 < 5);
        Assert.True(RiverBedShape.BedAdaptationLength(400, 3.0, Side(3.0)) / 400 > 15);
    }
}
