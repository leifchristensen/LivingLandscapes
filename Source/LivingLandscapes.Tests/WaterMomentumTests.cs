using System;
using LivingLandscapes.Principles;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// Issue #262, order 32a: the water momentum laws added to Principles.cs (<see cref="FlowMomentum"/> and
/// <see cref="FlowResistance.DragCoefficient"/>) before any game code calls them. Each test checks the law against the
/// identity it must satisfy: a uniform flow does not change, a flat bed only decays, steps compose, the long step settles
/// at the uniform speed, the drag coefficient matches Manning, spreading conserves momentum flux, joins conserve momentum.
/// </summary>
public class WaterMomentumTests
{
    private const double Tol = 1e-9;

    // 1. A flow already at its uniform speed stays there over any step: gravity and bed drag balance.
    [Theory]
    [InlineData(0.0)]
    [InlineData(0.5)]
    [InlineData(3.0)]
    [InlineData(1000.0)]
    public void SpeedAfterStep_UniformStaysUniform(double step)
    {
        double u = 1.7, un = 1.7, d = 0.8, cf = 0.02;
        Assert.Equal(un, FlowMomentum.SpeedAfterStep(u, un, d, cf, step), 9);
    }

    // 2. On a flat (uniformSpeed 0) the speed decays as exp(-Cf x / d).
    [Fact]
    public void SpeedAfterStep_FlatDecaysExponentially()
    {
        const double u = 2.0, d = 0.6, cf = 0.025, step = 7.0;
        double expected = u * Math.Exp(-cf * step / d);
        Assert.Equal(expected, FlowMomentum.SpeedAfterStep(u, 0.0, d, cf, step), Tol);
    }

    // 3. Two half steps equal one full step: the relaxation composes.
    [Fact]
    public void SpeedAfterStep_TwoHalfStepsEqualOneFullStep()
    {
        const double u = 2.4, un = 1.1, d = 0.9, cf = 0.02, step = 5.0;
        double full = FlowMomentum.SpeedAfterStep(u, un, d, cf, step);
        double half = FlowMomentum.SpeedAfterStep(u, un, d, cf, step / 2);
        double twice = FlowMomentum.SpeedAfterStep(half, un, d, cf, step / 2);
        Assert.Equal(full, twice, Tol);
    }

    // 4. A very long step settles at the uniform speed, whether starting above or below it.
    [Fact]
    public void SpeedAfterStep_LongStepSettlesAtUniform()
    {
        const double un = 1.3, d = 0.7, cf = 0.02, longStep = 1e6;
        Assert.Equal(un, FlowMomentum.SpeedAfterStep(3.0, un, d, cf, longStep), 9);  // from above
        Assert.Equal(un, FlowMomentum.SpeedAfterStep(0.2, un, d, cf, longStep), 9);  // from below
    }

    // 5. The uniform speed implied by the drag coefficient, sqrt(g d S / Cf), is Manning's speed.
    [Theory]
    [InlineData(0.4, 0.002, 0.035)]
    [InlineData(1.2, 0.0005, 0.03)]
    [InlineData(2.5, 0.01, 0.045)]
    public void DragCoefficient_MatchesManning(double d, double slope, double n)
    {
        double cf = FlowResistance.DragCoefficient(d, n);
        double uniform = Math.Sqrt(PhysicalConstants.Gravity * d * slope / cf);
        Assert.Equal(FlowResistance.ManningSpeed(d, slope, n), uniform, Tol);
    }

    // 6. Spreading: width x4 halves the speed; two spreads chain into one; the jet far field is the same law.
    [Fact]
    public void SpreadingSpeed_QuadrupleWidthHalvesSpeed()
    {
        Assert.Equal(1.0, FlowMomentum.SpreadingSpeed(2.0, 0.5, 2.0), Tol);
    }

    [Fact]
    public void SpreadingSpeed_Chains()
    {
        const double u = 2.0, w0 = 0.4, w1 = 1.0, w2 = 3.0;
        double chained = FlowMomentum.SpreadingSpeed(FlowMomentum.SpreadingSpeed(u, w0, w1), w1, w2);
        double direct = FlowMomentum.SpreadingSpeed(u, w0, w2);
        Assert.Equal(direct, chained, Tol);
    }

    [Fact]
    public void SpreadingSpeed_MatchesJetFarField()
    {
        const double u0 = 2.5, b0 = 0.6;
        Assert.Equal(FlowMomentum.JetSpeed(u0, b0, 4 * b0), FlowMomentum.SpreadingSpeed(u0, b0, 4 * b0), Tol);
    }

    // 6b. Joined direction: the momentum vectors add, so the joined flow leaves along their sum.
    [Fact]
    public void JoinedDirection_IsTheSumOfTheMomentumFluxes()
    {
        // Equal fluxes from the south heading north (0,-1) and from the west heading east (1,0): the resultant bisects them.
        var (x, z) = FlowMomentum.JoinedDirection(new[] { 2.0, 2.0 }, new[] { 0.0, 1.0 }, new[] { -1.0, 0.0 });
        Assert.Equal(Math.Sqrt(0.5), x, Tol);
        Assert.Equal(-Math.Sqrt(0.5), z, Tol);
        // A flux three times as big pulls the resultant toward itself.
        var (x2, z2) = FlowMomentum.JoinedDirection(new[] { 6.0, 2.0 }, new[] { 0.0, 1.0 }, new[] { -1.0, 0.0 });
        Assert.True(z2 < -0.9 && x2 > 0.0 && x2 < 0.4);
        // Opposite equal fluxes cancel: the first inflow's direction is kept.
        var (x3, z3) = FlowMomentum.JoinedDirection(new[] { 1.0, 1.0 }, new[] { 1.0, -1.0 }, new[] { 0.0, 0.0 });
        Assert.Equal(1.0, x3, Tol);
        Assert.Equal(0.0, z3, Tol);
    }

    // 7. Joined speed: sum(Q u) / sum(Q); no flow gives 0.
    [Fact]
    public void JoinedSpeed_ConservesMomentumFlux()
    {
        // (Q 3, u 1) and (Q 1, u 2): (3*1 + 1*2) / (3 + 1) = 1.25.
        Assert.Equal(1.25, FlowMomentum.JoinedSpeed(3 * 1 + 1 * 2, 3 + 1), Tol);
        Assert.Equal(0.0, FlowMomentum.JoinedSpeed(0.0, 0.0), Tol);
    }
}
