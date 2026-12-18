using System;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// The sun laws behind canopy light (issue 103): sun height, the way the ground shadow points, the direct share of daylight
/// and the path of the beam through a crown. Properties of the laws, not snapshots of today's numbers.
/// </summary>
public class CanopySunLawsTests
{
    private const double Tolerance = 1e-9;
    private static double H(double hours) => (hours - 12.0) / 24.0 * 2.0 * Math.PI;

    [Fact]
    public void Declination_IsLowestAtDayZeroHighestHalfAYearLaterAndZeroAtTheEquinoxes()
    {
        Assert.Equal(-23.44, Principles.SolarGeometry.DeclinationDegrees(0, 60, 23.44), 9);
        Assert.Equal(23.44, Principles.SolarGeometry.DeclinationDegrees(30, 60, 23.44), 9);
        Assert.Equal(0.0, Principles.SolarGeometry.DeclinationDegrees(15, 60, 23.44), 9);
    }

    [Fact]
    public void SinElevation_IsOneOverheadAtTheEquatorOnAnEquinoxNoon()
        => Assert.Equal(1.0, Principles.SolarGeometry.SinElevation(0, 0, 0), 9);

    [Fact]
    public void SinElevation_AtNoonIsTheCosineOfTheDistanceToTheOverheadLatitude()
    {
        foreach ((double lat, double decl) in new[] { (45.0, 0.0), (60.0, 23.4), (-35.0, -10.0), (10.0, 23.4) })
            Assert.Equal(Math.Cos((lat - decl) * Math.PI / 180.0),
                Principles.SolarGeometry.SinElevation(lat, decl, 0), 9);
    }

    [Fact]
    public void SinElevation_FallsFromNoonAndIsNegativeAtMidnight()
    {
        double noon = Principles.SolarGeometry.SinElevation(40, 10, 0);
        Assert.True(Principles.SolarGeometry.SinElevation(40, 10, H(15)) < noon);
        Assert.True(Principles.SolarGeometry.SinElevation(40, 10, H(9)) < noon);
        Assert.True(Principles.SolarGeometry.SinElevation(40, 10, H(0)) < 0);
    }

    [Fact]
    public void SinElevation_IsSymmetricAboutNoon()
        => Assert.Equal(Principles.SolarGeometry.SinElevation(50, 5, H(9)), Principles.SolarGeometry.SinElevation(50, 5, H(15)), 9);

    [Fact]
    public void SunGroundDirection_IsSouthAtNoonInTheNorthAndNorthInTheSouth()
    {
        Assert.True(Principles.SolarGeometry.SunGroundDirection(45, 0, 0).north < 0);
        Assert.True(Principles.SolarGeometry.SunGroundDirection(-45, 0, 0).north > 0);
    }

    [Fact]
    public void SunGroundDirection_IsEastInTheMorningAndWestInTheAfternoon()
    {
        Assert.True(Principles.SolarGeometry.SunGroundDirection(45, 10, H(8)).east > 0);
        Assert.True(Principles.SolarGeometry.SunGroundDirection(45, 10, H(16)).east < 0);
    }

    [Fact]
    public void SunGroundDirection_IsAUnitVectorOrZeroOverhead()
    {
        (double e, double n) = Principles.SolarGeometry.SunGroundDirection(30, 12, H(10));
        Assert.Equal(1.0, Math.Sqrt(e * e + n * n), 9);
        Assert.Equal((0.0, 0.0), Principles.SolarGeometry.SunGroundDirection(0, 0, 0));
    }

    [Fact]
    public void OpenSkyDirectShare_FallsAsTheSunGetsLower()
    {
        double previous = double.MaxValue;
        foreach (double elevation in new[] { 90.0, 60.0, 40.0, 25.0, 15.0, 8.0, 4.0 })
        {
            double share = Principles.LightTransmission.OpenSkyDirectShare(Math.Sin(elevation * Math.PI / 180.0), 0);
            Assert.InRange(share, 0.0, 1.0);
            Assert.True(share < previous, $"share must fall with a lower sun (at {elevation} degrees)");
            previous = share;
        }
    }

    [Fact]
    public void OpenSkyDirectShare_IsZeroUnderTotalCloudAndFallsWithCloud()
    {
        Assert.Equal(0.0, Principles.LightTransmission.OpenSkyDirectShare(1.0, 1.0), Tolerance);
        Assert.True(Principles.LightTransmission.OpenSkyDirectShare(1.0, 0.5) < Principles.LightTransmission.OpenSkyDirectShare(1.0, 0.2));
    }

    [Fact]
    public void DirectShareNow_KeepsTheAuthoredShareAtAClearNoonWhateverTheShare()
    {
        foreach (double noon in new[] { 0.5, 0.75, 0.9 })
            Assert.Equal(noon, Principles.LightTransmission.DirectShareNow(noon, 1.0, 0.0), 9);
    }

    [Fact]
    public void DirectShareNow_IsNeverAboveTheNoonShare()
    {
        for (double sinH = 0.05; sinH <= 1.0; sinH += 0.05)
            for (double cloud = 0.0; cloud <= 1.0; cloud += 0.25)
                Assert.True(Principles.LightTransmission.DirectShareNow(0.75, sinH, cloud) <= 0.75 + Tolerance);
    }

    [Fact]
    public void PathLengthRatio_IsOneAtNoonAndLongerWhenTheSunIsLow()
    {
        Assert.Equal(1.0, Principles.LightTransmission.PathLengthRatio(0.8, 0.8), 9);
        Assert.Equal(2.0, Principles.LightTransmission.PathLengthRatio(0.8, 0.4), 9);
    }

    [Fact]
    public void BesideACrownInAnOpenSky_ALowSunLeavesMoreOfTheLightDiffuseSoTheShadeIsShallower()
    {
        // Shaded from the beam by a crown but open to the sky: a lower beam share and a longer path through the crown both leave more of the light.
        double depth = 1.5, sky = 0.0;
        double noon = Principles.LightTransmission.GroundLight(Principles.LightTransmission.DirectShareNow(0.75, 1.0, 0), depth, sky);
        double morning = Principles.LightTransmission.GroundLight(Principles.LightTransmission.DirectShareNow(0.75, 0.3, 0)
            , depth * Principles.LightTransmission.PathLengthRatio(1.0, 0.3), sky);
        Assert.True(morning > noon);
        Assert.InRange(morning, 0.0, 1.0);
    }

    [Fact]
    public void InTheOpen_LightIsTheSameAtAnyShare()
    {
        foreach (double d in new[] { 0.0, 0.3, 0.75, 1.0 })
            Assert.Equal(1.0, Principles.LightTransmission.GroundLight(d, 0, 0), 9);
    }

    [Fact]
    public void ShadowLength_TurnsALowSunIntoALongShadow()
        => Assert.True(Principles.SolarGeometry.ShadowLength(1, 20) > Principles.SolarGeometry.ShadowLength(1, 60));
}
