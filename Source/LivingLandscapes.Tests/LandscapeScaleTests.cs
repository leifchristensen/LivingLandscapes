using LivingLandscapes.Principles;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// The landscape scale (issue 388): small features keep their real size, large ones are shortened, a whole world tile is
/// drawn at the ratio the player chose, and nothing depends on the map's size.
/// </summary>
public class LandscapeScaleTests
{
    private const double Tile = 30000, TrueScale = 8;

    private static double Map(double real, double ratio) => LandscapeScale.MapLength(real, Tile, ratio, TrueScale);

    [Theory]
    [InlineData(0.5)]
    [InlineData(4)]
    [InlineData(400)]
    [InlineData(30000)]
    public void AtTrueScaleEveryLengthIsItsRealLength(double real)
    {
        Assert.Equal(real, Map(real, 1), 9);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(8)]
    public void ASmallFeatureKeepsItsRealSizeAtEveryScale(double real)
    {
        foreach (double ratio in new double[] { 1, 10, 60, 120 })
            Assert.Equal(real, Map(real, ratio), 9);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(30)]
    [InlineData(120)]
    public void AWholeWorldTileIsDrawnAtTheChosenRatio(double ratio)
    {
        Assert.Equal(Tile / ratio, Map(Tile, ratio), 6);
    }

    [Fact]
    public void TheCurveHasNoStepAtTheTrueScaleLength()
    {
        Assert.Equal(TrueScale, Map(TrueScale + 1e-9, 120), 6);
    }

    [Fact]
    public void ALongerFeatureIsNeverDrawnShorterThanAShorterOne()
    {
        foreach (double ratio in new double[] { 1, 10, 60, 120 })
        {
            double last = 0;
            for (double real = 0.5; real <= Tile; real *= 1.3)
            {
                double drawn = Map(real, ratio);
                Assert.True(drawn >= last, $"1:{ratio}: {real} m is drawn {drawn}, shorter than a shorter feature ({last})");
                last = drawn;
            }
        }
    }

    [Fact]
    public void NothingIsDrawnLongerThanItIs()
    {
        foreach (double ratio in new double[] { 1, 10, 60, 120 })
            for (double real = 0.5; real <= Tile; real *= 1.3)
                Assert.True(Map(real, ratio) <= real + 1e-9);
    }

    [Fact]
    public void AStrongerScaleShortensALargeFeatureMore()
    {
        Assert.True(Map(400, 120) < Map(400, 60));
        Assert.True(Map(400, 60) < Map(400, 10));
        Assert.True(Map(400, 10) < Map(400, 1));
    }

    /// <summary>
    /// The world river classes' real widths (4, 15, 80, 400 m) at 1 : 120 with an 8 m true-scale length: the widths the
    /// target maps show. These numbers are the tracked rules of issue 391 (set in EnvironmentLayers.xml), repeated here to
    /// show what the law makes of them; when a rule is replaced, this table changes with it.
    /// </summary>
    [Theory]
    [InlineData(4, 4.0)]
    [InlineData(15, 10.4)]
    [InlineData(80, 21.0)]
    [InlineData(400, 41.1)]
    public void TheRiverClassesComeOutAtTheTargetWidths(double real, double cells)
    {
        Assert.Equal(cells, Map(real, 120), 1);
    }

    [Fact]
    public void TheExponentIsOneAtTrueScaleAndFallsWithTheRatio()
    {
        Assert.Equal(1, LandscapeScale.Exponent(Tile, 1, TrueScale), 12);
        Assert.Equal(1, LandscapeScale.Exponent(Tile, 0.5, TrueScale), 12);
        Assert.Equal(0.418, LandscapeScale.Exponent(Tile, 120, TrueScale), 3);
        Assert.True(LandscapeScale.Exponent(Tile, 60, TrueScale) > LandscapeScale.Exponent(Tile, 120, TrueScale));
    }

    [Fact]
    public void ARatioThatWouldDrawTheTileShorterThanTheTrueScaleLengthStopsThere()
    {
        // 1 : 10,000 would draw the tile 3 m long, shorter than the 8 m every feature keeps: the curve goes flat, not backwards.
        Assert.Equal(0, LandscapeScale.Exponent(Tile, 10000, TrueScale), 12);
        Assert.Equal(TrueScale, Map(400, 10000), 9);
    }

    [Fact]
    public void WithoutATrueScaleLengthOrATileNothingIsShortened()
    {
        Assert.Equal(400, LandscapeScale.MapLength(400, Tile, 120, 0), 9);
        Assert.Equal(1, LandscapeScale.Exponent(5, 120, TrueScale), 12);
    }

    [Fact]
    public void UntilThePlayerChoosesTheDefaultScaleApplies()
    {
        Assert.Equal(120, LandscapeScale.ChosenRatio(0, 0, 120, 120), 12);
        Assert.Equal(60, LandscapeScale.ChosenRatio(0, 0, 60, 120), 12);
        Assert.Equal(30, LandscapeScale.ChosenRatio(30, 0, 120, 120), 12);
    }

    [Fact]
    public void AChoiceOutsideTheSliderIsBroughtBackToItsEnds()
    {
        Assert.Equal(120, LandscapeScale.ChosenRatio(500, 0, 120, 120), 12);
        Assert.Equal(LandscapeScale.TrueScaleRatio, LandscapeScale.ChosenRatio(0.2, 0, 120, 120), 12);
        Assert.Equal(LandscapeScale.TrueScaleRatio, LandscapeScale.ChosenRatio(-5, 0, 120, 120), 12);
    }

    [Fact]
    public void TheFloatTwinAgreesWithTheLaw()
    {
        Assert.Equal((float)Map(80, 120), LandscapeScale.MapLengthFloat(80f, 30000f, 120f, 8f));
    }

    /// <summary>
    /// The ceiling on a length that follows river width is a share of the drawn tile (issue 391;
    /// LandscapeScaleSettings.FollowingLengthCeiling): at 1 : 120 the shipped share of 0.6 is 150 cells, under a huge
    /// river's natural bend spacing as drawn there (11 widths of 41 cells) and above a river's (11 widths of 10 cells); at
    /// true scale it is far above a huge river's real bend spacing, so nothing is limited.
    /// </summary>
    [Fact]
    public void AShareOfTheDrawnTileLimitsOnlyRiversShortenedALot()
    {
        const double share = 0.6;
        double atStrongest = share * Map(Tile, 120), atTrueScale = share * Map(Tile, 1);
        Assert.Equal(150.0, atStrongest, 6);
        Assert.True(ChannelPlanform.MeanderWavelength(Map(400, 120)) > atStrongest);
        Assert.True(ChannelPlanform.MeanderWavelength(Map(15, 120)) < atStrongest);
        Assert.True(ChannelPlanform.MeanderWavelength(Map(400, 1)) < atTrueScale);
    }

    [Fact]
    public void TheCeilingIsItsShareOfTheDrawnTileAndAShareOfZeroSwitchesItOff()
    {
        // 0.6 of the 250 cells a world tile is drawn at 1 : 120 is the 150 cells the owner chose.
        float drawnTile = (float)Map(Tile, 120);
        Assert.Equal(150f, LivingLandscapes.Geology.LandscapeScaleRules.FollowingLengthCeiling(0.6f, drawnTile), 3);
        // It grows with the drawn tile: twice the tile, twice the ceiling.
        Assert.Equal(300f, LivingLandscapes.Geology.LandscapeScaleRules.FollowingLengthCeiling(0.6f, 2f * drawnTile), 3);
        // No positive share, no ceiling: 0 is how a test run or the tuning page switches the rule off.
        Assert.True(float.IsPositiveInfinity(LivingLandscapes.Geology.LandscapeScaleRules.FollowingLengthCeiling(0f, drawnTile)));
        Assert.True(float.IsPositiveInfinity(LivingLandscapes.Geology.LandscapeScaleRules.FollowingLengthCeiling(-1f, drawnTile)));
    }
}
