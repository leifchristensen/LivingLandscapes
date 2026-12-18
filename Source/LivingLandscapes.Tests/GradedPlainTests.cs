using System.Collections.Generic;
using LivingLandscapes.Geology;
using LivingLandscapes.Principles;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>A river's slope from its flow (Manning read from flow to slope) and the valley grade made from it (issue 352).</summary>
public class GradedPlainTests
{
    [Fact]
    public void SlopeForDischarge_MatchesManningSpeedForward()
    {
        double w = 20, d = 1.8, n = 0.035, q = 55;
        double s = FlowResistance.SlopeForDischarge(q, w, d, n);
        Assert.Equal(q / (w * d), FlowResistance.ManningSpeed(d, s, n), 9);
    }

    [Fact]
    public void SlopeForDischarge_ALakeNeedsNone_MoreWaterInTheSameChannelNeedsMore()
    {
        Assert.Equal(0.0, FlowResistance.SlopeForDischarge(0, 20, 1.8, 0.035));
        Assert.True(FlowResistance.SlopeForDischarge(100, 20, 1.8, 0.035) > FlowResistance.SlopeForDischarge(50, 20, 1.8, 0.035));
    }

    [Fact]
    public void RealRiverGeometry_InvertsTheWidthLaw_DepthGrowsWithDischarge()
    {
        double q = HydraulicGeometry.RealDischargeForWidth(72);
        Assert.Equal(100.0, q, 9);
        Assert.Equal(72.0, HydraulicGeometry.RealWidthCoefficient * System.Math.Sqrt(q), 9);
        Assert.Equal(0.27 * System.Math.Pow(100, 0.39), HydraulicGeometry.RealDepthForDischarge(100), 12);
        Assert.Equal(0.0, HydraulicGeometry.RealDepthForDischarge(0));
    }

    [Fact]
    public void GradedSlopeForWidth_AWiderRiverNeedsAGentlerSlope_NoRiverNone()
    {
        double creek = FlowResistance.GradedSlopeForWidth(5, 0.035), river = FlowResistance.GradedSlopeForWidth(28, 0.035),
            huge = FlowResistance.GradedSlopeForWidth(60, 0.035);
        Assert.True(creek > river && river > huge && huge > 0);
        Assert.Equal(0.0, FlowResistance.GradedSlopeForWidth(0, 0.035));
        // The composed law is Manning forward: the speed Q / (w d) at that slope.
        double q = HydraulicGeometry.RealDischargeForWidth(28), d = HydraulicGeometry.RealDepthForDischarge(q);
        Assert.Equal(q / (28 * d), FlowResistance.ManningSpeed(d, river, 0.035), 9);
        Assert.Equal((float)river, FlowResistance.GradedSlopeForWidthFloat(28f, 0.035));
    }

    [Fact]
    public void GradedPlainHeight_ClimbsFromTheOutlet()
    {
        Assert.Equal(4.37, FlowResistance.GradedPlainHeight(4.37, 1e-3, 0), 12);
        Assert.Equal(4.37 + 0.285, FlowResistance.GradedPlainHeight(4.37, 1e-3, 285), 12);
        Assert.Equal(4.655f, FlowResistance.GradedPlainHeightFloat(4.37f, 1e-3f, 285f), 4);
    }

    private static IReadOnlyList<(float x, float z)> Line(params (float, float)[] p) => p;

    [Fact]
    public void CourseRise_GrowsUpstreamFromTheSea_NothingBeyondTheOutlet()
    {
        // One river along z = 0 from x = 6 (entry) to x = 0; the sea is x <= 2.
        var course = Line((6, 0), (5, 0), (4, 0), (3, 0), (2, 0), (1, 0), (0, 0));
        List<float[]> rise = GradedPlain.CourseRise(new[] { course }, new[] { 10f }, w => 0.5f, (x, z) => x <= 2f);
        Assert.Equal(new[] { 2f, 1.5f, 1f, 0.5f, 0f, 0f, 0f }, rise[0]);
    }

    [Fact]
    public void CourseRise_BelowAMeetingTheJoinedRiverIsWiderAndItsSlopeGentler()
    {
        // Two rivers of width 3 and 4 share the points (1,0) and (0,0); slope = 1 / width.
        var a = Line((2, 1), (1, 0), (0, 0));
        var b = Line((2, -1), (1, 0), (0, 0));
        List<float[]> rise = GradedPlain.CourseRise(new[] { a, b }, new[] { 3f, 4f }, w => 1f / w, (x, z) => false);
        Assert.Equal(0f, rise[0][2]);
        Assert.Equal(0.2f, rise[0][1], 5);                          // joined width 5 over one cell
        Assert.Equal(0.2f + 1.41421f / 3f, rise[0][0], 4);          // its own width above the meeting
        Assert.Equal(0.2f + 1.41421f / 4f, rise[1][0], 4);
        Assert.Equal(rise[0][1], rise[1][1]);
    }

    [Fact]
    public void RiseField_EachCellTakesItsNearestCoursePoint()
    {
        var course = Line((0, 1), (4, 1));
        float[] field = GradedPlain.RiseField(new[] { course }, new[] { new[] { 0f, 2f } }, 5, 3);
        Assert.Equal(0f, field[0]);
        Assert.Equal(2f, field[2 * 5 + 4]);
        Assert.Equal(0f, field[1 * 5 + 1]);
        Assert.Equal(2f, field[1 * 5 + 3]);
        Assert.Null(GradedPlain.RiseField(new IReadOnlyList<(float, float)>[0], new float[0][], 5, 3));
    }
}
