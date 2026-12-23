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
}
