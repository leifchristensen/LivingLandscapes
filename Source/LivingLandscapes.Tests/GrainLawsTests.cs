using System;
using LivingLandscapes.Principles;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// The grain laws of the sediment model (#186): the fall velocity of a grain in still water (Ferguson and Church 2004), the
/// half width of a plane mouth jet, and how the sideways length of a deposit scales with the fall velocity. Nothing in the game
/// calls these yet; they are pinned here so a later step can move the equations out of the generators without changing them.
/// The reference values are the published ones (Ferguson and Church's own worked examples and the two limits of their formula).
/// </summary>
public class GrainLawsTests
{
    /// <summary>Relative error, so the same tolerance means the same thing at 1e-7 and at 1 m / s.</summary>
    private static double RelativeError(double value, double reference) =>
        Math.Abs(value - reference) / Math.Abs(reference);

    [Theory]
    [InlineData(0.016, 0.5861)]     // coarse sand, 16 mm: falls about half a metre per second
    [InlineData(0.0005, 0.07105)]   // medium silt, 0.5 mm
    [InlineData(0.00003, 0.0007844)] // clay, 30 micrometres: still settling after an hour
    public void FallVelocity_MatchesPublishedValues(double grainDiameter, double expected)
    {
        double w = SedimentTransport.FallVelocity(grainDiameter);
        Assert.True(RelativeError(w, expected) < 0.001,
            $"w_s({grainDiameter}) = {w}, expected {expected} (relative error {RelativeError(w, expected):G3})");
    }

    [Fact]
    public void FallVelocity_FineLimitIsStokesLaw()
    {
        // A grain so small that the sqrt term vanishes: w = R g D^2 / (18 v) with R = 1.65, v = 1e-6.
        double stokes = 1.65 * 9.81 * 1e-12 / (18 * 1e-6);
        double w = SedimentTransport.FallVelocity(1e-6);
        Assert.True(RelativeError(w, stokes) < 0.001,
            $"w_s(1e-6) = {w}, Stokes {stokes} (relative error {RelativeError(w, stokes):G3})");
    }

    [Fact]
    public void FallVelocity_CoarseLimitIsConstantDrag()
    {
        // A grain so large that viscosity vanishes: w = sqrt(R g D / 0.75) with D = 1 and R = 1.65.
        double newton = Math.Sqrt(1.65 * 9.81 / 0.75);
        double w = SedimentTransport.FallVelocity(1.0);
        Assert.True(RelativeError(w, newton) < 0.001,
            $"w_s(1) = {w}, constant drag {newton} (relative error {RelativeError(w, newton):G3})");
    }

    [Fact]
    public void FallVelocity_RisesWithDiameterAndIsZeroWithoutAGrain()
    {
        double[] diameters = { 1e-6, 1e-5, 1e-4, 1e-3, 1e-2, 1e-1 };
        double previous = 0;
        foreach (double d in diameters)
        {
            double w = SedimentTransport.FallVelocity(d);
            Assert.True(w > previous, $"w_s({d}) = {w} does not exceed the finer grain's {previous}");
            previous = w;
        }
        Assert.Equal(0.0, SedimentTransport.FallVelocity(0));
        Assert.Equal(0.0, SedimentTransport.FallVelocity(-1));
    }

    [Fact]
    public void JetHalfWidth_GrowsLinearlyWithDistance()
    {
        Assert.Equal(4.2, SedimentTransport.JetHalfWidth(6, 0.12, 10), 9);
        Assert.Equal(3.0, SedimentTransport.JetHalfWidth(6, 0.12, 0), 9);
    }

    [Theory]
    [InlineData(4, 1, 2.0)] // a grain falling four times as fast is carried half as far sideways
    [InlineData(1, 1, 1.0)]
    public void LateralLengthRatio_IsTheSquareRootOfTheFallVelocityRatio(double reference, double fallVelocity, double expected)
    {
        Assert.Equal(expected, SedimentTransport.LateralLengthRatio(reference, fallVelocity), 9);
    }

    [Fact]
    public void LateralLengthRatio_WashloadIsCarriedForEver()
    {
        Assert.Equal(double.PositiveInfinity, SedimentTransport.LateralLengthRatio(1, 0));
    }
}
