using System;
using System.Collections.Generic;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>#315: the climate across a map is a plane fitted to the neighbouring tiles' differences.</summary>
public class ClimateFieldTests
{
    private static List<(double x, double z, double difference)> Ring(Func<double, double, double> field, int count = 6)
    {
        var ring = new List<(double, double, double)>();
        for (int k = 0; k < count; k++)
        {
            double a = 2 * Math.PI * k / count, x = Math.Sin(a), z = Math.Cos(a);
            ring.Add((x, z, field(x, z)));
        }
        return ring;
    }

    [Fact]
    public void ALinearFieldIsRecoveredExactlyFromASurroundingRing()
    {
        var (gx, gz) = Principles.ClimateField.Gradient(Ring((x, z) => 2.0 * x - 1.0 * z));
        Assert.Equal(2.0, gx, 4);
        Assert.Equal(-1.0, gz, 4);
    }

    [Fact]
    public void NeighboursAllTheSameTemperatureGiveNoSlide()
    {
        var (gx, gz) = Principles.ClimateField.Gradient(Ring((x, z) => 3.0));
        Assert.Equal(0.0, gx, 4);
        Assert.Equal(0.0, gz, 4);
    }

    [Fact]
    public void ColderNeighbourToTheNorthCoolsTheNorthEdge()
    {
        var gradient = Principles.ClimateField.Gradient(new List<(double, double, double)> { (0, 1, -4) });
        Assert.Equal(-2.0, Principles.ClimateField.Change(gradient, 0, 0.5), 3);   // half way to it, half the difference
        Assert.Equal(2.0, Principles.ClimateField.Change(gradient, 0, -0.5), 3);
        Assert.Equal(0.0, Principles.ClimateField.Change(gradient, 0, 0), 9);
    }

    [Fact]
    public void ThePlaneKeepsTheTilesOwnValueAtTheCentre() =>
        Assert.Equal(0.0, Principles.ClimateField.Change((5.0, -3.0), 0, 0), 12);
}
