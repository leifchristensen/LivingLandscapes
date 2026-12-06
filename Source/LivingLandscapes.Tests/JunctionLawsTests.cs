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

    [Fact]
    public void JunctionAngleDegrees_DefaultLimitsAreToday()
    {
        // Defaults 15..165 give the same angle as before the optional limits existed.
        foreach (double push in new[] { 0.0, 0.01, 0.2, 0.5, 0.9, 1.0, 2.0 })
            Assert.Equal(JunctionAngleDegrees_Original(push, 0.5), ConfluenceHydraulics.JunctionAngleDegrees(push, 0.5));
        Assert.Equal(15.0, ConfluenceHydraulics.JunctionAngleDegrees(0.0, 0.5));
        Assert.Equal(20.0, ConfluenceHydraulics.JunctionAngleDegrees(0.0, 0.5, 20, 100));
        Assert.Equal(60.0, ConfluenceHydraulics.JunctionAngleDegrees(1.0, 1.0, 20, 60));
    }

    private static double JunctionAngleDegrees_Original(double sidewaysPush, double tributaryMomentum)
    {
        if (tributaryMomentum <= 0) return 90;
        double s = Math.Max(-1, Math.Min(1, sidewaysPush / tributaryMomentum));
        return Math.Max(15, Math.Min(165, Math.Asin(s) * 180.0 / Math.PI));
    }

    [Fact]
    public void JunctionAngleDegreesFloat_MatchesTheOldFloatArithmeticBitForBit()
    {
        // The junction code wrote Clamp(Mathf.Asin(Clamp01(f / max(share, 1e-6))) * Mathf.Rad2Deg, 15, 165) in float.
        float rad2Deg = (float)(180.0 / Math.PI);
        for (float share = 0.01f; share <= 1f; share += 0.031f)
            for (float f = 0f; f <= 1f; f += 0.0137f)
            {
                float ratio = f / Math.Max(share, 1e-6f);
                float clamped = ratio < 0f ? 0f : ratio > 1f ? 1f : ratio;
                float raw = (float)Math.Asin(clamped) * rad2Deg;
                float old = raw < 15f ? 15f : raw > 165f ? 165f : raw;
                Assert.Equal(old, ConfluenceHydraulics.JunctionAngleDegreesFloat(f, Math.Max(share, 1e-6f), 15f, 165f));
            }
    }
}
