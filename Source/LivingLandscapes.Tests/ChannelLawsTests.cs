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
    public void SplitShareFloat_TinyPowersUnderflowToNoSplit()
    {
        // 1e-10 ^ 6 = 1e-60: 0 in float, so the routing does not split; the double law keeps it and splits evenly.
        Assert.Equal(0f, FlowResistance.SplitShareFloat(1e-10f, 1e-10f, 6f));
        Assert.Equal(0.5, FlowResistance.SplitShare(1e-10f, 1e-10f, 6.0), 12);
    }

    [Fact]
    public void DischargeForWidthFloat_DividesInFloatAsTheMapCodeDid()
    {
        // The map code wrote Mathf.Pow(width / k, 2f): 2.5f / 0.04f rounds to exactly 62.5 in float, so Q = 3906.25.
        // Dividing in double (the double law) gives 3906.2502 after rounding to float: a different last digit (#262).
        Assert.Equal(3906.25f, HydraulicGeometry.DischargeForWidthFloat(2.5f, 0.04f));
        Assert.NotEqual(3906.25f, (float)HydraulicGeometry.DischargeForWidth(2.5f, 0.04f));
    }
}
