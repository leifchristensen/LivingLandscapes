using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

public class DivideReportTests
{
    [Fact]
    public void LandFallingStraightAwayFromTheDivideIsZeroDegrees()
        => Assert.Equal(0f, DivideReport.DegreesBetween(0f, 1f, 0f, -3f), 3);

    [Fact]
    public void LandFallingAlongTheDivideIsNinetyDegrees()
        => Assert.Equal(90f, DivideReport.DegreesBetween(0f, 1f, 2f, 0f), 3);

    [Fact]
    public void TheAngleIgnoresWhichSideOfTheDivideIsNamed()
        => Assert.Equal(DivideReport.DegreesBetween(1f, 1f, 1f, 0f), DivideReport.DegreesBetween(-1f, -1f, 1f, 0f), 3);

    [Fact]
    public void AMissingDirectionGivesNoAngle()
    {
        Assert.Equal(-1f, DivideReport.DegreesBetween(0f, 0f, 1f, 0f));
        Assert.Equal(-1f, DivideReport.DegreesBetween(1f, 0f, 0f, 0f));
    }

    [Fact]
    public void CompassRunsClockwiseFromNorth()
    {
        Assert.Equal(0f, DivideReport.Compass(0f, 1f), 3);
        Assert.Equal(90f, DivideReport.Compass(1f, 0f), 3);
        Assert.Equal(270f, DivideReport.Compass(-1f, 0f), 3);
        Assert.Equal(-1f, DivideReport.Compass(0f, 0f));
    }

    [Fact]
    public void TheLineSaysWhenTheTileIsNotOnADivide()
    {
        string line = DivideReport.Line(false, 0, -1f, -1f, true, 120f, 0f, 0.01f, 30f, 40, 1000);
        Assert.Contains("not on a divide", line);
        Assert.Contains("drains to no sea", line);
        Assert.Contains("relief 120 m", line);
    }
}
