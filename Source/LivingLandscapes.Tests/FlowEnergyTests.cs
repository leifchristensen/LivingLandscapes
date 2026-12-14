using System;
using LivingLandscapes.Principles;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// The water energy laws (issue 275, Docs/WATER-ENERGY.md): speed lost in a turn (Malone and Parr 2008), the friction slope
/// that sets how much slowed or fast water carries, the Rouse number that says how a grain arrives from upstream, the settled
/// share of mud over flooded ground, and the share of a widening the current does not fill. Nothing in the game calls these yet.
/// </summary>
public class FlowEnergyTests
{
    private static double Rad(double degrees) => degrees * Math.PI / 180;

    [Theory]
    [InlineData(30, 0.5, 0.105)]  // table 3.4 of the report
    [InlineData(45, 0.5, 0.286)]
    [InlineData(90, 0.5, 0.835)]
    [InlineData(90, 0.3, 0.925)]
    public void TurnLoss_MatchesTheReportsTable(double degrees, double froude, double expected)
    {
        double k = FlowEnergy.TurnLossCoefficient(Rad(degrees), froude);
        Assert.True(Math.Abs(k - expected) / expected < 0.04, $"K({degrees} deg, Fr {froude}) = {k}, report {expected}");
    }

    [Fact]
    public void TurnLoss_OutsideTheMeasuredRange()
    {
        Assert.Equal(0, FlowEnergy.TurnLossCoefficient(0, 0.5));
        Assert.Equal(FlowEnergy.TurnLossCoefficient(Rad(30), 0.5) / 2, FlowEnergy.TurnLossCoefficient(Rad(15), 0.5), 9);
        Assert.Equal(FlowEnergy.TurnLossCoefficient(Rad(90.5), 0.5), FlowEnergy.TurnLossCoefficient(Rad(150), 0.5), 9);
        Assert.Equal(FlowEnergy.TurnLossCoefficient(Rad(45), 0.9), FlowEnergy.TurnLossCoefficient(Rad(45), 3), 9);
        Assert.Equal(FlowEnergy.TurnLossCoefficient(Rad(45), 0.5), FlowEnergy.TurnLossCoefficient(Rad(-45), 0.5), 9);
    }

    [Fact]
    public void TurnLoss_NeverNegativeAndGrowsWithTheAngle()
    {
        double last = 0;
        for (double deg = 0; deg <= 120; deg += 5)
        {
            for (double fr = 0; fr <= 1.2; fr += 0.1)
                Assert.True(FlowEnergy.TurnLossCoefficient(Rad(deg), fr) >= 0, $"{deg} deg Fr {fr}");
            double k = FlowEnergy.TurnLossCoefficient(Rad(deg), 0.5);
            Assert.True(k >= last - 1e-12, $"K fell at {deg} degrees");
            last = k;
        }
    }

    [Fact]
    public void SpeedAfterTurn_NeverGainsEnergy()
    {
        Assert.Equal(2.0, FlowEnergy.SpeedAfterTurn(2.0, 0), 12);
        Assert.Equal(2.0, FlowEnergy.SpeedAfterTurn(2.0, -1), 12);   // a negative K is treated as none
        Assert.Equal(1.0, FlowEnergy.SpeedAfterTurn(2.0, 3), 12);    // u / sqrt(1 + 3)
    }

    [Fact]
    public void SpeedLeavingTurn_KeepsLessTheSharperTheTurn()
    {
        const double depth = 1, speed = 1.9; // Froude about 0.6
        double none = FlowEnergy.SpeedLeavingTurn(speed, depth, 0);
        double a30 = FlowEnergy.SpeedLeavingTurn(speed, depth, Rad(30));
        double a45 = FlowEnergy.SpeedLeavingTurn(speed, depth, Rad(45));
        double a90 = FlowEnergy.SpeedLeavingTurn(speed, depth, Rad(90));
        Assert.Equal(speed, none, 12);
        Assert.True(none > a30 && a30 > a45 && a45 > a90 && a90 > 0.6 * speed, $"{none} {a30} {a45} {a90}");
        // The Froude number downstream of the turn solves K = f(u_after): the result satisfies the energy relation.
        double k = FlowEnergy.TurnLossCoefficient(Rad(45), FlowResistance.Froude(a45, depth));
        Assert.Equal(speed, a45 * Math.Sqrt(1 + k), 2);
    }

    [Theory]
    [InlineData(0.5, 0.01)]
    [InlineData(2.0, 0.0005)]
    public void FrictionSlope_IsManningTurnedRound(double depth, double slope)
    {
        double u = FlowResistance.ManningSpeed(depth, slope, 0.035);
        Assert.Equal(slope, FlowEnergy.FrictionSlope(u, depth, 0.035), 9);
        Assert.Equal(0, FlowEnergy.FrictionSlope(1, 0, 0.035));
    }

    [Fact]
    public void TransportSlope_IsTheBedSlopeInSteadyFlowAndFollowsSpeedSquared()
    {
        const double n = 0.035, depth = 1, slope = 0.002;
        double u = FlowResistance.Speed(depth, slope, n);
        Assert.Equal(slope, FlowEnergy.TransportSlope(u, u, slope, depth, n), 9);
        Assert.Equal(slope / 4, FlowEnergy.TransportSlope(u / 2, u, slope, depth, n), 9);
        Assert.Equal(slope * 4, FlowEnergy.TransportSlope(u * 2, u, slope, depth, n), 9);
    }

    [Fact]
    public void TransportSlope_FiniteOnFlatsAndKeepsSteepReachesWhole()
    {
        const double n = 0.035, depth = 1;
        // Flat ground: fast water from upstream still carries; a standing flat carries almost nothing.
        double uFlat = FlowResistance.Speed(depth, 0, n);
        Assert.True(FlowEnergy.TransportSlope(1.0, uFlat, 0, depth, n) > 1e-4);
        Assert.True(FlowEnergy.TransportSlope(uFlat, uFlat, 0, depth, n) < 1e-5);
        // Steep reach: speed is capped at the critical speed, but capacity stays that of the bed slope.
        const double steep = 0.05;
        double uCap = FlowResistance.Speed(depth, steep, n);
        Assert.True(uCap < FlowResistance.ManningSpeed(depth, steep, n));
        Assert.Equal(steep, FlowEnergy.TransportSlope(uCap, uCap, steep, depth, n), 9);
    }

    [Fact]
    public void ShearSpeed_IsRootDragTimesSpeed()
    {
        Assert.Equal(0.1, FlowEnergy.ShearSpeed(2, 0.0025), 12);
        Assert.Equal(0, FlowEnergy.ShearSpeed(-1, 0.0025));
    }

    [Theory]
    [InlineData(0.586, 0.0, 13.0)]      // gravel: rolls on the bed
    [InlineData(0.071, 0.54, 1.58)]     // sand: part of each
    [InlineData(0.00078, 1.0, 0.0174)]  // mud: stays suspended
    public void RouseAndSuspendedShare_AtOneMetrePerSecondOneMetreDeep(double fall, double share, double rouse)
    {
        double cf = PhysicalConstants.Gravity * 0.035 * 0.035 / Math.Pow(1, 1.0 / 3.0);
        double p = SedimentTransport.RouseNumber(fall, FlowEnergy.ShearSpeed(1, cf));
        Assert.True(Math.Abs(p - rouse) / rouse < 0.02, $"Rouse {p}, expected {rouse}");
        Assert.Equal(share, SedimentTransport.SuspendedShare(p), 2);
        Assert.Equal(double.PositiveInfinity, SedimentTransport.RouseNumber(fall, 0));
        Assert.Equal(0, SedimentTransport.SuspendedShare(double.PositiveInfinity));
    }

    [Fact]
    public void ClassEntryGrade_BedLoadIsInBalanceAndSuspendedLoadKeepsTheUpstreamGrade()
    {
        Assert.Equal(1.0, SedimentTransport.ClassEntryGrade(3, 0), 12);
        Assert.Equal(3.0, SedimentTransport.ClassEntryGrade(3, 1), 12);
        Assert.Equal(2.0, SedimentTransport.ClassEntryGrade(3, 0.5), 12);
        Assert.Equal(1.0, SedimentTransport.ClassEntryGrade(1, 0.7), 12);
    }

    [Fact]
    public void OverbankSettledShare_IsTheSettlingLawOverAnArea()
    {
        Assert.Equal(0, SedimentTransport.OverbankSettledShare(0.00078, 0, 10));
        Assert.Equal(0, SedimentTransport.OverbankSettledShare(0, 100, 10));
        Assert.Equal(1, SedimentTransport.OverbankSettledShare(0.00078, 100, 0));
        Assert.Equal(1 - Math.Exp(-0.00078 * 12000 / 12.4), SedimentTransport.OverbankSettledShare(0.00078, 12000, 12.4), 12);
        Assert.True(SedimentTransport.OverbankSettledShare(0.00078, 1e9, 1) > 0.999);
        Assert.True(SedimentTransport.OverbankSettledShare(0.00078, 200, 10) < SedimentTransport.OverbankSettledShare(0.00078, 400, 10));
    }

    [Fact]
    public void EddyShare_IsWhatTheJetDoesNotFill()
    {
        Assert.Equal(0.9, FlowEnergy.EddyShare(10, 100, 0, 0.12), 12);          // at the widening: 1 - 10 / 100
        Assert.Equal(0, FlowEnergy.EddyShare(10, 100, 1000, 0.12), 12);        // far on, the jet fills it
        Assert.Equal(0, FlowEnergy.EddyShare(10, 10, 0, 0.12), 12);            // no widening, no eddy
        Assert.Equal(0, FlowEnergy.EddyShare(10, 0, 5, 0.12), 12);
        Assert.True(FlowEnergy.EddyShare(10, 100, 5, 0.12) < FlowEnergy.EddyShare(10, 100, 0, 0.12));
    }
}
