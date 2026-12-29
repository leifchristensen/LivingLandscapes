using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>The river-mouth laws the delta work rests on (Principles.MouthAndShore).</summary>
public class MouthLawsTests
{
    [Fact]
    public void FrontAdvance_IsTheVolumeOverTheFrontsWidthAndTheWaterItFills()
    {
        // dx = V / (W (h_ahead - h_top)): 12 m^3 over a 3 m front filling from 3 m deep to 1 m deep advances 2 m.
        Assert.Equal(2.0, Principles.MouthAndShore.FrontAdvance(12.0, 3.0, 3.0, 1.0), 12);
        // Twice the depth ahead to fill: a slower front.
        Assert.True(Principles.MouthAndShore.FrontAdvance(12.0, 3.0, 5.0, 1.0) < 2.0);
        // Nothing to fill (water ahead no deeper than over the top) or nothing carried: no advance.
        Assert.Equal(0.0, Principles.MouthAndShore.FrontAdvance(12.0, 3.0, 1.0, 1.0));
        Assert.Equal(0.0, Principles.MouthAndShore.FrontAdvance(0.0, 3.0, 3.0, 1.0));
    }

    [Fact]
    public void WindWaves_GrowWithOpenWaterAndLevelOffAtWhatTheWindHoldsUp()
    {
        double Height(double km) => Principles.MouthAndShore.WindWaveHeight(7.0, km * 1000.0);
        Assert.Equal(0.0, Height(0.0));
        Assert.True(Height(20.0) < Height(100.0) && Height(100.0) < Height(500.0));
        // 0.283 u^2 / g = 1.41 m at 7 m/s, however far the sea is open.
        Assert.Equal(0.283 * 49.0 / 9.81, Height(1e9), 6);
    }

    [Fact]
    public void DeltaChance_IsThePublishedOne()
    {
        // Caldwell et al. 2019, equation 1: nothing but the constant, ln(p / (1 - p)) = 1.45.
        Assert.Equal(1.45, System.Math.Log(Odds(0, 0, 0, 0) / (1 - Odds(0, 0, 0, 0))), 9);
        Assert.Equal(1.45 + 0.589 + 0.256 - 0.974 - 0.187, System.Math.Log(Odds(1000, 0.1, 1, 1) / (1 - Odds(1000, 0.1, 1, 1))), 9);
        // More water and sediment for it, waves and tides against it.
        Assert.True(Odds(3000, 0, 1, 1) > Odds(100, 0, 1, 1) && Odds(100, 0, 2, 1) < Odds(100, 0, 1, 1) && Odds(100, 0, 1, 4) < Odds(100, 0, 1, 1));
    }

    private static double Odds(double water, double sediment, double waves, double tide) =>
        Principles.MouthAndShore.DeltaChance(water, sediment, waves, tide);
}
