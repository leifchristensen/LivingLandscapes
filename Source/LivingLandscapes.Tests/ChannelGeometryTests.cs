using LivingLandscapes.Geology;
using LivingLandscapes.Principles;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// A river at the landscape scale (issue 388, owner 2026-12-24): it keeps its real depth, speed and bed slope, and only its
/// width is shortened. So the same real river has the same depth and the same bed slope at every setting of the scale, and
/// the width it is drawn is the only thing that changes.
/// </summary>
public class ChannelGeometryTests
{
    private const float K = 0.04f;
    private const double Tile = 30000, TrueScale = 8;
    private static readonly double[] Ratios = { 1, 10, 30, 60, 120 };

    private static ChannelGeometry At(double ratio) => new ChannelGeometry(K, 1f, Tile, ratio, TrueScale);

    /// <summary>The width (cells) a real river of this width is drawn at the scale 1 : ratio.</summary>
    private static float Drawn(double realWidth, double ratio) => (float)LandscapeScale.MapLength(realWidth, Tile, ratio, TrueScale);

    [Theory]
    [InlineData(4, 0.17)]
    [InlineData(15, 0.48)]
    [InlineData(80, 1.77)]
    [InlineData(400, 6.20)]
    public void ARiverHasItsRealDepthAtEveryScale(double realWidth, double realDepth)
    {
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = At(ratio);
            float drawn = Drawn(realWidth, ratio);
            Assert.Equal(realDepth, g.DepthOfMapWidth(drawn), 2);
            // The same through the water that draws the channel that wide.
            Assert.Equal(realDepth, g.Depth(HydraulicGeometry.DischargeForWidthFloat(drawn, K)), 2);
        }
    }

    [Theory]
    [InlineData(15)]
    [InlineData(80)]
    [InlineData(400)]
    public void ARiversBedSlopeDoesNotChangeWithTheScale(double realWidth)
    {
        float real = FlowResistance.GradedSlopeForWidthFloat((float)realWidth, FlowResistance.DefaultManningN);
        foreach (double ratio in Ratios)
            Assert.Equal(real, At(ratio).GradedSlopeOfMapWidth(Drawn(realWidth, ratio), FlowResistance.DefaultManningN), real * 1e-3f);
    }

    [Theory]
    [InlineData(4, 4.0)]
    [InlineData(15, 10.4)]
    [InlineData(80, 21.0)]
    [InlineData(400, 41.1)]
    public void ADrawnRiverStandsForTheRealRiverItWasDrawnFrom(float realWidth, float cells)
    {
        Assert.Equal(realWidth, At(120).RealWidthOfMapWidth(cells), realWidth * 0.02f);
    }

    [Fact]
    public void TheWidthAChannelIsDrawnIsThePlainHydraulicGeometryToTheLastDigit()
    {
        // Water is routed and joined in the model's unit, so drawn widths must keep the float arithmetic the terrain code
        // always used (#262), at every scale.
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = At(ratio);
            foreach (float q in new[] { 1f, 37f, 1500f, 2500f, 22500f, 39000f, 250000f, 1050000f })
                Assert.Equal(K * (float)HydraulicGeometry.Width(q, seepLoss: 0.0, widthPerSqrtDischarge: 1.0), g.MapWidth(q));
        }
    }

    [Fact]
    public void AStreamAtTrueScaleSizeIsItsOwnRealSize()
    {
        ChannelGeometry g = At(120);
        foreach (float cells in new[] { 1f, 2.5f, 4f, 8f })
        {
            Assert.Equal(cells, g.RealWidthOfMapWidth(cells), 4);
            Assert.Equal(HydraulicGeometry.RealDepthForWidth(cells), g.DepthOfMapWidth(cells), 4);
        }
    }

    [Fact]
    public void AtTrueScaleEveryChannelIsItsRealSize()
    {
        ChannelGeometry g = At(1);
        Assert.Equal(400f, g.RealWidthOfMapWidth(400f), 2);
        Assert.Equal(HydraulicGeometry.RealDepthForWidth(400), g.DepthOfMapWidth(400f), 3);
    }

    [Fact]
    public void DepthNeverFallsWhenWaterIsAdded()
    {
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = At(ratio);
            float last = 0f;
            for (float q = 1f; q < 5e7f; q *= 1.5f)
            {
                Assert.True(g.Depth(q) >= last, $"1:{ratio}: depth falls at discharge {q}");
                last = g.Depth(q);
            }
        }
    }

    [Fact]
    public void DepthHasNoStepWhereShorteningBegins()
    {
        ChannelGeometry g = At(120);
        Assert.Equal(g.DepthOfMapWidth(7.99f), g.DepthOfMapWidth(8.01f), 2);
    }

    [Fact]
    public void AWiderDrawnRiverIsDeeperAndFallsMoreGently()
    {
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = At(ratio);
            Assert.True(g.DepthOfMapWidth(21f) > g.DepthOfMapWidth(10f));
            Assert.True(g.GradedSlopeOfMapWidth(21f, FlowResistance.DefaultManningN) < g.GradedSlopeOfMapWidth(10f, FlowResistance.DefaultManningN));
        }
    }

    [Theory]
    [InlineData(15)]
    [InlineData(80)]
    [InlineData(400)]
    public void TheWaterThroughEachCellOfARiversWidthIsTheSameAtEveryScale(double realWidth)
    {
        // The model's relative water per cell of drawn width, times how much narrower the river is drawn, is the real river's.
        float real = HydraulicGeometry.DischargeForWidthFloat((float)realWidth, K) / (float)realWidth;
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = At(ratio);
            float drawn = Drawn(realWidth, ratio), q = HydraulicGeometry.DischargeForWidthFloat(drawn, K);
            Assert.Equal(real, q / drawn * g.Shortening(q), real * 2e-3f);
        }
    }

    [Fact]
    public void AStreamAtItsRealSizeIsNotShortened()
    {
        ChannelGeometry g = At(120);
        foreach (float q in new[] { 1f, 1500f, 22500f, 39000f })
            Assert.Equal(1f, g.Shortening(q));
        Assert.Equal(1f, At(1).Shortening(1e8f), 4);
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
    public void WithoutAScaleEveryChannelIsItsRealSize()
    {
        ChannelGeometry g = ChannelGeometry.TrueScale(K);
        float q = HydraulicGeometry.DischargeForWidthFloat(30f, K);
        Assert.Equal(30f, g.MapWidth(q), 3);
        Assert.Equal(30f, g.RealWidth(q), 3);
        Assert.Equal(HydraulicGeometry.RealDepthForWidth(30), g.Depth(q), 3);
    }
}
