using System;
using LivingLandscapes.Principles;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// The turning cone of moving water and the river-junction laws the terrain core calls from Principles.cs (issue 262). The
/// float twins must give exactly what the map code computed before it called the shared file, so maps do not change.
/// </summary>
public class JunctionLawsTests
{
    [Fact]
    public void ConeHalfAngleFloat_MatchesTheOldFloatSumBitForBit()
    {
        // The routing and the erode-ahead search wrote Mathf.Min(cap, Mathf.PI / 4f + momentum / (bend x width)) in float.
        float pi = (float)Math.PI;
        foreach (float cap in new[] { pi * 0.75f, 0.3f, 1.1f })
            for (float width = 1f; width < 60f; width += 0.37f)
            {
                float old = Math.Min(cap, pi / 4f + 4f / (2.5f * width));
                Assert.Equal(old, FlowMomentum.ConeHalfAngleFloat(4f, 2.5f, width, cap));
            }
    }

    [Fact]
    public void ConeHalfAngleFloat_AgreesWithTheDoubleLaw()
    {
        foreach (float width in new[] { 1f, 2.5f, 7f, 30f })
            Assert.Equal(FlowMomentum.ConeHalfAngle(4, 2.5, width, Math.PI * 0.75), FlowMomentum.ConeHalfAngleFloat(4f, 2.5f, width, (float)Math.PI * 0.75f), 5);
    }
}
