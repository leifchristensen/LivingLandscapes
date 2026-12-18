using LivingLandscapes.Geology;
using LivingLandscapes.Principles;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>A river's slope from its flow (Manning read from flow to slope) and the alluvial plain graded to it (issue 352).</summary>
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
    public void RealDischargeForWidth_InvertsTheLeopoldMaddockWidthLaw()
    {
        double q = HydraulicGeometry.RealDischargeForWidth(27);
        Assert.Equal(100.0, q, 9);
        Assert.Equal(27.0, HydraulicGeometry.RealWidthPerSqrtDischarge * System.Math.Sqrt(q), 9);
    }

    [Fact]
    public void GradedPlainHeight_ClimbsFromTheOutlet()
    {
        Assert.Equal(4.37, FlowResistance.GradedPlainHeight(4.37, 1e-3, 0), 12);
        Assert.Equal(4.37 + 0.285, FlowResistance.GradedPlainHeight(4.37, 1e-3, 285), 12);
        Assert.Equal(4.655f, FlowResistance.GradedPlainHeightFloat(4.37f, 1e-3f, 285f), 4);
    }

    [Fact]
    public void DistanceToOutlet_CountsStepsDownTheCourse_TributaryJoinsItsRiver()
    {
        // One row of 6 cells: main course 0-1-2-3 (outlet 3), tributary 4 joins it at 2; cell 5 is off the course.
        int[] receivers = { 1, 2, 3, -1, 2, -1 };
        var legs = new System.Collections.Generic.List<System.Collections.Generic.IReadOnlyList<int>> { new[] { 0, 1, 2, 3 }, new[] { 4, 2 } };
        float[] d = GradedPlain.DistanceToOutlet(receivers, legs, 6);
        Assert.Equal(3f, d[0]);
        Assert.Equal(0f, d[3]);
        Assert.Equal(1f, d[2]);
        Assert.Equal(2f, d[4]);
        Assert.True(float.IsNaN(d[5]));
    }

    [Fact]
    public void Lift_RaisesOnlyLevelGroundTheCourseReaches()
    {
        // 5 x 3 map, course along the middle row from x=4 (entry) to x=0 (outlet at level 0); slope 0.1 per cell.
        int sx = 5, sz = 3;
        var ground = new float[sx * sz];
        for (int i = 0; i < ground.Length; i++) ground[i] = 0f;
        for (int x = 0; x < sx; x++) ground[0 * sx + x] = 2f;      // a wall along row 0, above the graded plain
        ground[2 * sx + 0] = -5f;                                    // a pit, the sea: never raised
        var dist = new float[ground.Length];
        for (int i = 0; i < dist.Length; i++) dist[i] = float.NaN;
        for (int x = 0; x < sx; x++) dist[sx + x] = x;
        int raised = GradedPlain.Lift(ground, dist, 0f, 0.1f, sx, sz, i => i == 2 * sx);
        Assert.True(raised > 0);
        Assert.InRange(ground[2 * sx + 4], 0.3f - 1e-5f, 0.4f + 1e-5f);   // beside the entry the plain stands 0.3 to 0.4 high (its nearest course cells)
        Assert.Equal(2f, ground[4]);                  // the wall is untouched
        Assert.Equal(-5f, ground[2 * sx]);            // kept cell untouched
    }
}
