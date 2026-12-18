using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>#315 mud: the water table under a seep from the share of its capacity it carries.</summary>
public class SeepTableTests
{
    [Fact]
    public void AFullSeepHasItsWaterTableAtTheSurface() =>
        Assert.Equal(0.0, Principles.TerrainWetness.SeepTableDepth(1, 1.5), 9);

    [Fact]
    public void AnEmptySeepHasItsWaterTableAtTheBaseOfTheSoil() =>
        Assert.Equal(1.5, Principles.TerrainWetness.SeepTableDepth(0, 1.5), 9);

    [Fact]
    public void TheTableRisesInProportionToTheWaterCarried() =>
        Assert.Equal(0.9, Principles.TerrainWetness.SeepTableDepth(0.4, 1.5), 9);

    [Fact]
    public void SharesOutsideZeroToOneAndNegativeSoilAreHeld()
    {
        Assert.Equal(0.0, Principles.TerrainWetness.SeepTableDepth(1.4, 2), 9);
        Assert.Equal(2.0, Principles.TerrainWetness.SeepTableDepth(-0.3, 2), 9);
        Assert.Equal(0.0, Principles.TerrainWetness.SeepTableDepth(0.5, -1), 9);
    }

    [Fact]
    public void AFullerSeepOrThinnerSoilIsWetterAtTheSurface()
    {
        double Wet(double share, double soil) =>
            Principles.TerrainWetness.GroundwaterCloseness(Principles.TerrainWetness.SeepTableDepth(share, soil), 2);
        Assert.True(Wet(0.8, 1) > Wet(0.2, 1));
        Assert.True(Wet(0.2, 0.3) > Wet(0.2, 2));
        Assert.Equal(1.0, Wet(1, 3), 9);
    }

    [Fact]
    public void ASeepOnBareRockHoldsNoWaterTable()
    {
        // No soil, no saturated ground: the seep reads as a dry drainage line whatever it carries (owner 2026-12-18).
        Assert.True(float.IsNaN(LivingLandscapes.Layers.WaterFieldMath.SeepTable(0f, 0f)));
        Assert.True(float.IsNaN(LivingLandscapes.Layers.WaterFieldMath.SeepTable(1f, 0f)));
        Assert.True(float.IsNaN(LivingLandscapes.Layers.WaterFieldMath.SeepTable(0.5f, -0.2f)));
    }

    [Fact]
    public void ASeepOnSoilFollowsTheLaw()
    {
        Assert.Equal(0.9f, LivingLandscapes.Layers.WaterFieldMath.SeepTable(0.4f, 1.5f), 5);
        Assert.Equal(0f, LivingLandscapes.Layers.WaterFieldMath.SeepTable(1f, 0.01f), 5);
    }
}
