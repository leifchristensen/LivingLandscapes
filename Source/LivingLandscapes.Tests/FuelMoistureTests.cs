using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>#315 fire: dead-fuel moisture from ground moisture, and fire stopping at the moisture of extinction.</summary>
public class FuelMoistureTests
{
    [Fact]
    public void EndValuesAreThePublishedOnes()
    {
        Assert.Equal(0.03, Principles.FireSpread.FuelMoisture(0, 0.03, 0.35), 9);
        Assert.Equal(0.35, Principles.FireSpread.FuelMoisture(1, 0.03, 0.35), 9);
    }

    [Fact]
    public void WetterGroundNeverGivesDrierFuel()
    {
        double last = double.MinValue;
        for (double m = -0.2; m <= 1.2; m += 0.05)
        {
            double fuel = Principles.FireSpread.FuelMoisture(m, 0.03, 0.35);
            Assert.True(fuel >= last);
            Assert.InRange(fuel, 0.03, 0.35);
            last = fuel;
        }
    }

    [Fact]
    public void FireDoesNotSpreadAtOrAboveTheMoistureOfExtinction()
    {
        Assert.Equal(0.0, Principles.FireSpread.SpreadRate(1, 1, 0.25, 0.25), 9);
        Assert.Equal(0.0, Principles.FireSpread.SpreadRate(1, 1, 0.30, 0.25), 9);
        Assert.True(Principles.FireSpread.SpreadRate(1, 1, 0.10, 0.25) > 0);
    }

    [Fact]
    public void GrassStopsBurningOnDrierGroundThanWoodyFuel()
    {
        // Ground moisture at which fuel reaches each class's limit: (limit - dry) / (saturated - dry).
        double ground = 0.75;   // fuel 0.27: above tall grass's 0.25, below litter's 0.30
        double fuel = Principles.FireSpread.FuelMoisture(ground, 0.03, 0.35);
        Assert.Equal(0.0, Principles.FireSpread.SpreadRate(1, 1, fuel, 0.25), 9);
        Assert.True(Principles.FireSpread.SpreadRate(1, 1, fuel, 0.30) > 0);
    }

    [Fact]
    public void NoFuelOrNoCoverMeansNoSpread()
    {
        Assert.Equal(0.0, Principles.FireSpread.SpreadRate(0, 1, 0.05, 0.25), 9);
        Assert.Equal(0.0, Principles.FireSpread.SpreadRate(1, 0, 0.05, 0.25), 9);
    }
}
