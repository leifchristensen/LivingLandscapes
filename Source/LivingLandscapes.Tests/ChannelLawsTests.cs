using LivingLandscapes.Principles;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// River channel laws the terrain core calls from Principles.cs (issue 262): the float split share the routing uses and the
/// discharge that gives a channel its width (the inverse of hydraulic geometry, width = k x sqrt(Q)).
/// </summary>
public class ChannelLawsTests
{
    [Fact]
    public void SplitShareFloat_NoSplitWhereBothPowersAreZero()
    {
        Assert.Equal(0f, FlowResistance.SplitShareFloat(0f, 0f, 3f));
    }

    [Fact]
    public void SplitShareFloat_EqualWaysShareEvenly()
    {
        Assert.Equal(0.5f, FlowResistance.SplitShareFloat(1f, 1f, 2f));
    }

    [Fact]
    public void DischargeForWidth_InvertsWidth()
    {
        Assert.Equal(9.0, HydraulicGeometry.DischargeForWidth(6, 2), 12);
        Assert.Equal(9f, HydraulicGeometry.DischargeForWidthFloat(6f, 2f));
        Assert.Equal(6.0, HydraulicGeometry.Width(HydraulicGeometry.DischargeForWidth(6, 2), 0, 2), 12);
    }

    [Fact]
    public void DischargeForWidthFloat_DividesInFloatAsTheMapCodeDid()
    {
        // The map code wrote Mathf.Pow(width / k, 2f): float division, then the power in double, rounded to float.
        float width = 2.5f, k = 0.04f;
        Assert.Equal((float)System.Math.Pow(width / k, 2.0), HydraulicGeometry.DischargeForWidthFloat(width, k));
    }
}
