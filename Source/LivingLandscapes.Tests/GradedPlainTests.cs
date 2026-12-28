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
        // The default depth relation: d = 0.27 Q^0.30 (owner 2026-12-25, issue 398; 0.39 before).
        Assert.Equal(0.27 * System.Math.Pow(100, 0.30), HydraulicGeometry.RealDepthForDischarge(100), 12);
        Assert.Equal(0.27 * System.Math.Pow(100, 0.30), HydraulicGeometry.RealDepthForWidth(72, HydraulicGeometry.RealDepthCoefficient, HydraulicGeometry.RealDepthExponent), 12);
        Assert.Equal(0.5 * System.Math.Pow(100, 0.4), HydraulicGeometry.RealDepthForWidth(72, 0.5, 0.4), 12);
        Assert.Equal(0.0, HydraulicGeometry.RealDepthForDischarge(0));
    }

    /// <summary>
    /// The graded slope follows the depth relation. With width as Q^0.5, depth as Q^f and one roughness, Manning's law gives a
    /// slope that goes as Q^(1 - 10 f / 3). So with a depth exponent above 0.3 a wider river needs a gentler slope (0.39, the
    /// mod's value until 2026-12-25, and Leopold and Maddock's 0.4), and at 0.3, the default since the owner's decision on issue
    /// 398, every river needs the same slope. That equal fall is a known gap, tracked in issue 399 (roughness should follow river
    /// size or bed grain). This test replaces "a wider river needs a gentler slope", which asserted the ordering for the default
    /// relation; the ordering is still asserted here for every exponent under which the law gives it.
    /// </summary>
    [Fact]
    public void GradedSlopeForWidth_FollowsTheDepthRelation_GentlerForAWiderRiverAboveExponentPointThree_NoRiverNone()
    {
        const double n = 0.035, c = HydraulicGeometry.RealDepthCoefficient;
        double[] widths = { 5, 28, 60, 400 };
        foreach (double f in new[] { 0.30, 0.35, 0.39, 0.40 })
        {
            for (int k = 1; k < widths.Length; k++)
            {
                double narrow = FlowResistance.GradedSlopeForWidth(widths[k - 1], n, c, f), wide = FlowResistance.GradedSlopeForWidth(widths[k], n, c, f);
                Assert.True(narrow > 0 && wide > 0);
                // The law's own scaling, for any exponent.
                double flowRatio = HydraulicGeometry.RealDischargeForWidth(widths[k]) / HydraulicGeometry.RealDischargeForWidth(widths[k - 1]);
                Assert.Equal(System.Math.Pow(flowRatio, 1 - 10 * f / 3), wide / narrow, 9);
                if (f > 0.30)
                    Assert.True(wide < narrow, $"exponent {f}: a {widths[k]} m river must fall more gently than a {widths[k - 1]} m one");
                else
                    Assert.Equal(narrow, wide, narrow * 1e-9);
            }
        }
        // The default relation (exponent 0.30): every river the same slope, about 1.86 m per km at this roughness.
        double creek = FlowResistance.GradedSlopeForWidth(5, n), river = FlowResistance.GradedSlopeForWidth(28, n), huge = FlowResistance.GradedSlopeForWidth(60, n);
        Assert.Equal(creek, river, creek * 1e-9);
        Assert.Equal(creek, huge, creek * 1e-9);
        Assert.Equal(1.86e-3, river, 5e-6);
        Assert.Equal(river, FlowResistance.GradedSlopeForWidth(28, n, c, HydraulicGeometry.RealDepthExponent), 15);
        Assert.Equal(0.0, FlowResistance.GradedSlopeForWidth(0, n));
        Assert.Equal(0.0, FlowResistance.GradedSlopeForWidth(0, n, c, 0.39));
        // The composed law is Manning forward: the speed Q / (w d) at that slope.
        double q = HydraulicGeometry.RealDischargeForWidth(28), d = HydraulicGeometry.RealDepthForDischarge(q);
        Assert.Equal(q / (28 * d), FlowResistance.ManningSpeed(d, river, n), 9);
        double d39 = HydraulicGeometry.Depth(q, c, 0.39);
        Assert.Equal(q / (28 * d39), FlowResistance.ManningSpeed(d39, FlowResistance.GradedSlopeForWidth(28, n, c, 0.39), n), 9);
        Assert.Equal((float)river, FlowResistance.GradedSlopeForWidthFloat(28f, n));
        Assert.Equal((float)FlowResistance.GradedSlopeForWidth(28, n, c, 0.39), FlowResistance.GradedSlopeForWidthFloat(28f, n, c, 0.39));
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

    /// <summary>
    /// The land takes the river's fall once (issue 388): beside a world river's grade the regional tilt adds nothing, so two cells
    /// along the river differ by the river's own slope only. Without a grade the regional tilt is all there is.
    /// </summary>
    [Fact]
    public void LandRise_TakesTheRiversFallOnce()
    {
        float[] river = { 0f, 0.4f };
        Assert.Equal(0.4f, GradedPlain.LandRise(river, 1, 1f, 0.6f) - GradedPlain.LandRise(river, 0, 1f, 0f), 6);
        Assert.Equal(0.2f, GradedPlain.LandRise(river, 1, 0.5f, 0.6f), 6);
        Assert.Equal(0.6f, GradedPlain.LandRise(null, 1, 1f, 0.6f), 6);
    }
}
