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

    /// <summary>A tile without a world river at the scale 1 : ratio.</summary>
    private static ChannelGeometry At(double ratio) => new ChannelGeometry(K, 1f, Tile, ratio, TrueScale);

    /// <summary>A tile whose largest world river is a huge one (400 m) at the scale 1 : ratio.</summary>
    private static ChannelGeometry OnHugeRiverTile(double ratio) => new ChannelGeometry(K, 1f, Tile, ratio, TrueScale, Drawn(400, ratio));

    /// <summary>The width (cells) a real river of this width is drawn at the scale 1 : ratio.</summary>
    private static float Drawn(double realWidth, double ratio) => (float)LandscapeScale.MapLength(realWidth, Tile, ratio, TrueScale);

    [Theory]
    [InlineData(4, 0.19)]
    [InlineData(15, 0.42)]
    [InlineData(80, 1.145)]
    [InlineData(400, 3.01)]
    public void ARiverHasItsRealDepthAtEveryScale(double realWidth, double realDepth)
    {
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = OnHugeRiverTile(ratio);
            float drawn = Drawn(realWidth, ratio);
            Assert.Equal(realDepth, g.DepthOfMapWidth(drawn), 0.005);
            // The same through the water that draws the channel that wide.
            Assert.Equal(realDepth, g.Depth(HydraulicGeometry.DischargeForWidthFloat(drawn, K)), 0.005);
        }
    }

    [Theory]
    [InlineData(15)]
    [InlineData(80)]
    [InlineData(400)]
    public void ARiversBedSlopeDoesNotChangeWithTheScale(double realWidth)
    {
        const double n = FlowResistance.DefaultManningN, c = HydraulicGeometry.RealDepthCoefficient;
        float real = FlowResistance.GradedSlopeForWidthFloat((float)realWidth, n);
        // With an exponent above 0.3 the slope depends on the river's width, so a wrongly read real width would show.
        float real39 = FlowResistance.GradedSlopeForWidthFloat((float)realWidth, n, c, 0.39);
        Assert.NotEqual(real, real39);
        foreach (double ratio in Ratios)
        {
            Assert.Equal(real, OnHugeRiverTile(ratio).GradedSlopeOfMapWidth(Drawn(realWidth, ratio), n), real * 1e-3f);
            var g39 = new ChannelGeometry(K, 1f, Tile, ratio, TrueScale, Drawn(400, ratio), c, 0.39);
            Assert.Equal(real39, g39.GradedSlopeOfMapWidth(Drawn(realWidth, ratio), n), real39 * 2e-3f);
        }
    }

    [Theory]
    [InlineData(4, 4.0)]
    [InlineData(15, 10.4)]
    [InlineData(80, 21.0)]
    [InlineData(400, 41.1)]
    public void ADrawnRiverStandsForTheRealRiverItWasDrawnFrom(float realWidth, float cells)
    {
        Assert.Equal(realWidth, OnHugeRiverTile(120).RealWidthOfMapWidth(cells), realWidth * 0.02f);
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
            Assert.Equal(HydraulicGeometry.RealDepthForWidth(cells, HydraulicGeometry.RealDepthCoefficient, HydraulicGeometry.RealDepthExponent), g.DepthOfMapWidth(cells), 4);
        }
    }

    [Fact]
    public void AtTrueScaleEveryChannelIsItsRealSize()
    {
        ChannelGeometry g = At(1);
        Assert.Equal(400f, g.RealWidthOfMapWidth(400f), 2);
        Assert.Equal(HydraulicGeometry.RealDepthForWidth(400, HydraulicGeometry.RealDepthCoefficient, HydraulicGeometry.RealDepthExponent), g.DepthOfMapWidth(400f), 3);
    }

    [Fact]
    public void DepthNeverFallsWhenWaterIsAdded()
    {
        foreach (double ratio in Ratios)
        {
            foreach (ChannelGeometry g in new[] { At(ratio), OnHugeRiverTile(ratio) })
            {
                float last = 0f;
                for (float q = 1f; q < 5e7f; q *= 1.5f)
                {
                    Assert.True(g.Depth(q) >= last, $"1:{ratio}: depth falls at discharge {q}");
                    last = g.Depth(q);
                }
            }
        }
    }

    [Fact]
    public void DepthHasNoStepWhereShorteningBeginsOrWhereTheTilesRiverIsPassed()
    {
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = OnHugeRiverTile(ratio);
            // At the true-scale length, where shortening begins.
            Assert.Equal(g.DepthOfMapWidth(7.99f), g.DepthOfMapWidth(8.01f), 2);
            // At the width of the tile's largest river, where joined water takes over from the scale's curve.
            float river = Drawn(400, ratio);
            Assert.Equal(g.DepthOfMapWidth(river * 0.999f), g.DepthOfMapWidth(river * 1.001f), 1);
            Assert.Equal(g.RealWidthOfMapWidth(river * 0.999f), g.RealWidthOfMapWidth(river * 1.001f), 400 * 0.01f);
        }
    }

    [Fact]
    public void AWiderDrawnRiverIsDeeper_AndFallsAsTheDepthRelationSays()
    {
        const double n = FlowResistance.DefaultManningN;
        foreach (double ratio in Ratios)
        {
            // The default depth relation (exponent 0.30): every river the same fall (issue 399). With 0.39: a wider river a gentler one.
            foreach (float largest in new[] { 0f, Drawn(400, ratio) })
            {
                // A tile without a world river, and one whose largest river is a huge one.
                var g = new ChannelGeometry(K, 1f, Tile, ratio, TrueScale, largest);
                var steeper = new ChannelGeometry(K, 1f, Tile, ratio, TrueScale, largest, HydraulicGeometry.RealDepthCoefficient, 0.39);
                // Below, at and beyond a huge river's drawn width.
                foreach ((float narrow, float wide) in new[] { (10f, 21f), (21f, Drawn(400, ratio)), (Drawn(400, ratio), Drawn(400, ratio) * 1.5f) })
                {
                    if (wide <= narrow)
                        continue;
                    Assert.True(g.DepthOfMapWidth(wide) > g.DepthOfMapWidth(narrow), $"1:{ratio}: {wide} cells is not deeper than {narrow}");
                    Assert.Equal(g.GradedSlopeOfMapWidth(narrow, n), g.GradedSlopeOfMapWidth(wide, n), g.GradedSlopeOfMapWidth(narrow, n) * 1e-4f);
                    Assert.True(steeper.DepthOfMapWidth(wide) > steeper.DepthOfMapWidth(narrow));
                    Assert.True(steeper.GradedSlopeOfMapWidth(wide, n) < steeper.GradedSlopeOfMapWidth(narrow, n));
                }
            }
        }
    }

    [Fact]
    public void TheModelsWaterUnitFollowsTheWidthSetting()
    {
        // 0.04 cells per sqrt(model unit) against 7.2 m per sqrt(m^3 / s): (7.2 / 0.04)^2 = 32,400, exactly, and it moves with the setting.
        Assert.Equal(32400f, At(120).ModelDischargePerCubicMetre);
        Assert.Equal(32400f, ChannelGeometry.TrueScale(K).ModelDischargePerCubicMetre);
        Assert.Equal(new SedimentSettings().dischargePerCubicMetre, At(120).ModelDischargePerCubicMetre);
        Assert.Equal(8100f, new ChannelGeometry(0.08f, 1f, Tile, 120, TrueScale).ModelDischargePerCubicMetre);
    }

    [Fact]
    public void TheDepthRelationIsTheMapsOwn()
    {
        // The coefficient and exponent come from the map's tuning (XML), not from a number in the code.
        var g = new ChannelGeometry(K, 1f, Tile, 120, TrueScale, 0f, depthCoefficient: 0.5, depthExponent: 0.4);
        Assert.Equal((float)HydraulicGeometry.RealDepthForWidth(6, 0.5, 0.4), g.DepthOfMapWidth(6f));
        Assert.Equal((float)FlowResistance.GradedSlopeForWidth(6, 0.035, 0.5, 0.4), g.GradedSlopeOfMapWidth(6f, 0.035));
        // Without one, the default relation of the principles file.
        Assert.Equal((float)HydraulicGeometry.RealDepthForWidth(6, HydraulicGeometry.RealDepthCoefficient, HydraulicGeometry.RealDepthExponent), At(120).DepthOfMapWidth(6f));
    }

    [Theory]
    [InlineData(80)]
    [InlineData(400)]
    public void WaterJoiningATilesLargestRiverWidensTheRealRiverInProportion(double realWidth)
    {
        // Twice the water draws a river sqrt(2) times as wide, at every scale: the real river it stands for is sqrt(2) times as
        // wide too, as at true scale, not the far wider river the scale's curve would read from that drawn width.
        foreach (double ratio in Ratios)
        {
            float drawn = Drawn(realWidth, ratio);
            var g = new ChannelGeometry(K, 1f, Tile, ratio, TrueScale, largestRiverCells: drawn);
            float joined = g.MapWidth(2f * HydraulicGeometry.DischargeForWidthFloat(drawn, K));
            Assert.Equal(realWidth * System.Math.Sqrt(2), g.RealWidthOfMapWidth(joined), realWidth * 0.01);
            Assert.Equal(realWidth, g.RealWidthOfMapWidth(drawn), realWidth * 0.01);
        }
    }

    [Fact]
    public void ABranchNarrowerThanTheTilesRiverIsReadThroughTheScale()
    {
        var g = new ChannelGeometry(K, 1f, Tile, 120, TrueScale, largestRiverCells: 41.1f);
        Assert.Equal((float)LandscapeScale.RealLength(21, Tile, 120, TrueScale), g.RealWidthOfMapWidth(21f));
        Assert.Equal(4f, g.RealWidthOfMapWidth(4f), 4);
    }

    [Fact]
    public void OnATileWithoutAWorldRiverAStreamIsItsRealSizeAtAnyWidth()
    {
        ChannelGeometry g = At(120);
        Assert.Equal(12f, g.RealWidthOfMapWidth(12f), 3);
        Assert.Equal(HydraulicGeometry.RealDepthForWidth(12, HydraulicGeometry.RealDepthCoefficient, HydraulicGeometry.RealDepthExponent), g.DepthOfMapWidth(12f), 3);
    }

    [Theory]
    [InlineData(15)]
    [InlineData(80)]
    [InlineData(400)]
    public void EachCellOfARiversWidthCarriesTheRealRiversWaterAtEveryScale(double realWidth)
    {
        // What a metre of the real river carries, in the model's unit: its relative water over its width.
        float real = HydraulicGeometry.DischargeForWidthFloat((float)realWidth, K) / (float)realWidth;
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = OnHugeRiverTile(ratio);
            float drawn = Drawn(realWidth, ratio), q = HydraulicGeometry.DischargeForWidthFloat(drawn, K);
            Assert.Equal(real, g.RealWater(q) / drawn, real * 2e-3f);
        }
    }

    [Fact]
    public void AChannelAtItsRealSizeCarriesItsOwnWater()
    {
        foreach (float q in new[] { 1f, 1500f, 22500f, 39000f })
        {
            Assert.Equal(q, At(120).RealWater(q));
            Assert.Equal(q, OnHugeRiverTile(120).RealWater(q));
        }
        // At true scale no river is shortened, and on a tile without a world river no stream is.
        Assert.Equal(1e8f, OnHugeRiverTile(1).RealWater(1e8f));
        Assert.Equal(250000f, At(120).RealWater(250000f));
    }

    [Fact]
    public void ARiverDrawnNarrowerThanItIsNeverCarriesLessThanItsRelativeWater()
    {
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = OnHugeRiverTile(ratio);
            for (float q = 1f; q < 5e7f; q *= 1.5f)
                Assert.True(g.RealWater(q) >= q);
        }
        Assert.Equal(300f, LandscapeScale.WaterThroughDrawnWidthFloat(100f, 30f, 10f), 3);
        Assert.Equal(100f, LandscapeScale.WaterThroughDrawnWidthFloat(100f, 10f, 10f));
        Assert.Equal(100f, LandscapeScale.WaterThroughDrawnWidthFloat(100f, 30f, 0f));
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
        Assert.Equal(HydraulicGeometry.RealDepthForWidth(30, HydraulicGeometry.RealDepthCoefficient, HydraulicGeometry.RealDepthExponent), g.Depth(q), 3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(60)]
    [InlineData(120)]
    public void A_real_width_is_drawn_as_wide_as_the_map_width_it_was_read_from(double ratio)
    {
        // On a tile of its own streams, and on a huge river's, where wider than the river itself is read in proportion.
        foreach (ChannelGeometry g in new[] { At(ratio), OnHugeRiverTile(ratio) })
        {
            foreach (float cells in new[] { 0.5f, 3f, 8f, 15f, 21f, 41f, 60f })
                Assert.InRange(g.MapWidthOfRealWidth(g.RealWidthOfMapWidth(cells)) / cells, 0.9999f, 1.0001f);
        }
    }
}
