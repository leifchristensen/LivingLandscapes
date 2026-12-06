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
}
