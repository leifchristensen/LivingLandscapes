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
        foreach (float momentum in new[] { 0f, 1f, 4f, 7.5f })
            foreach (float bend in new[] { 1f, 2.5f, 4f })
                foreach (float cap in new[] { pi * 0.75f, 0.3f, 1.1f })
                    for (float width = 1f; width < 60f; width += 0.37f)
                    {
                        float sum = pi / 4f + momentum / (bend * width);
                        float old = cap < sum ? cap : sum;   // Mathf.Min(a, b) is a < b ? a : b
                        Assert.Equal(old, FlowMomentum.ConeHalfAngleFloat(momentum, bend, width, cap));
                    }
    }

    [Fact]
    public void ConeHalfAngleFloat_NaNCapGivesTheSumAsMathfMinDid()
    {
        // The erode-ahead search capped at half the forced turn with Mathf.Min, which returns the second value for a NaN first.
        Assert.Equal((float)Math.PI / 4f + 4f / 2.5f, FlowMomentum.ConeHalfAngleFloat(4f, 2.5f, 1f, float.NaN));
    }

    [Fact]
    public void ConeHalfAngleFloat_AgreesWithTheDoubleLaw()
    {
        foreach (float width in new[] { 1f, 2.5f, 7f, 30f })
            Assert.Equal(FlowMomentum.ConeHalfAngle(4, 2.5, width, Math.PI * 0.75), FlowMomentum.ConeHalfAngleFloat(4f, 2.5f, width, (float)Math.PI * 0.75f), 5);
    }

    [Fact]
    public void JunctionAngleDegreesFloat_AgreesWithTheDoubleLaw()
    {
        foreach (double push in new[] { 0.0, 0.05, 0.2, 0.37, 0.5, 0.8, 0.99 })
            foreach (double limit in new[] { 15.0, 5.0 })
                Assert.Equal(ConfluenceHydraulics.JunctionAngleDegrees(push, 1.0, limit, 180 - limit),
                    ConfluenceHydraulics.JunctionAngleDegreesFloat((float)push, 1f, (float)limit, (float)(180 - limit)), 3);
        Assert.Equal(90f, ConfluenceHydraulics.JunctionAngleDegreesFloat(0.3f, 0f));
    }

    [Fact]
    public void ScourDepthRatioFloat_AgreesWithTheDoubleLaw()
    {
        foreach (double theta in new[] { 0.0, 15.0, 33.3, 90.0, 140.0, 165.0, 180.0 })
        {
            Assert.Equal(ConfluenceHydraulics.ScourDepthRatio(theta, 4), ConfluenceHydraulics.ScourDepthRatioFloat((float)theta, 4f), 5);
            Assert.Equal(ConfluenceHydraulics.ScourDepthRatio(theta, double.PositiveInfinity),
                ConfluenceHydraulics.ScourDepthRatioFloat((float)theta, float.PositiveInfinity), 5);
        }
    }

    [Fact]
    public void ScourDepthRatioFloat_UsesTheCallersAngleRange()
    {
        // Defaults limit the angle to 15..165; a caller's wider range (the angleRange setting) is honoured instead.
        Assert.Equal(2.24f + 0.031f * 15f, ConfluenceHydraulics.ScourDepthRatioFloat(5f, float.PositiveInfinity));
        Assert.Equal(2.24f + 0.031f * 165f, ConfluenceHydraulics.ScourDepthRatioFloat(175f, float.PositiveInfinity));
        Assert.Equal(2.24f + 0.031f * 5f, ConfluenceHydraulics.ScourDepthRatioFloat(5f, float.PositiveInfinity, 2.24f, 0.031f, 5f, 175f));
        Assert.Equal(2.24f + 0.031f * 175f, ConfluenceHydraulics.ScourDepthRatioFloat(179f, float.PositiveInfinity, 2.24f, 0.031f, 5f, 175f));
    }

    [Fact]
    public void ScourDepthRatioFloat_KeepsNaNAsTheOldSumDid()
    {
        Assert.True(float.IsNaN(ConfluenceHydraulics.ScourDepthRatioFloat(30f, float.PositiveInfinity, float.NaN, 0.031f)));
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

    [Fact]
    public void ScourDepthRatio_DefaultCoefficientsAreToday()
    {
        foreach (double theta in new[] { 0.0, 15.0, 45.0, 90.0, 140.0, 165.0, 180.0 })
        {
            double t = Math.Max(15, Math.Min(165, theta));
            Assert.Equal(Math.Min(4, 2.24 + 0.031 * t), ConfluenceHydraulics.ScourDepthRatio(theta, 4));
            Assert.Equal(Math.Min(4, (2.24 + 0.031 * t) * 0.5), ConfluenceHydraulics.ScourDepthRatio(theta, 4, 0.5));
        }
        Assert.Equal(1.0 + 0.1 * 90, ConfluenceHydraulics.ScourDepthRatio(90, double.PositiveInfinity, null, 1.0, 0.1), 12);
    }

    [Fact]
    public void ScourDepthRatioFloat_MatchesTheOldFloatSumBitForBit()
    {
        // The junction code wrote scourBase + scourPerDegree x theta in float, theta already within 15..165.
        for (float theta = 15f; theta <= 165f; theta += 0.173f)
        {
            float old = 2.24f + 0.031f * theta;
            Assert.Equal(old, ConfluenceHydraulics.ScourDepthRatioFloat(theta, float.PositiveInfinity, 2.24f, 0.031f));
        }
        Assert.Equal(4f, ConfluenceHydraulics.ScourDepthRatioFloat(165f, 4f));
    }

    [Fact]
    public void Recovery_OfFloatDistanceInWidths_MatchesTheOldFloatExpBitForBit()
    {
        // The junction code wrote Mathf.Exp(-d / w3) (float division, then exp rounded to float).
        foreach (float w3 in new[] { 1f, 1.7f, 3f, 6.25f, 13.3f })
            for (float d = 0f; d < 40f; d += 0.41f)
                Assert.Equal((float)Math.Exp(-d / w3), (float)ConfluenceHydraulics.Recovery(d / w3, 1.0));
    }

    [Fact]
    public void JunctionAngleDegreesFloat_MatchesTheOldFloatArithmeticBitForBit()
    {
        // The junction code wrote Clamp(Mathf.Asin(Clamp01(f / max(share, 1e-6))) * Mathf.Rad2Deg, 15, 165) in float.
        float rad2Deg = (float)(180.0 / Math.PI);
        Assert.Equal(57.29578f, rad2Deg);   // Unity's Mathf.Rad2Deg constant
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

    [Fact]
    public void SpeedUp_FastSideOfAJunction_ConservesWater()
    {
        // The grain model's fast side below a junction (width share 1 - a) runs 1 / (1 - a) faster: the same discharge through a
        // narrower way (owner, 2026-12-04). The old code took the square root of this; the shared law has no root.
        foreach (float a in new[] { 0f, 0.1f, 0.25f, 0.4f, 0.6f, 0.9f })
        {
            double v = ConfluenceHydraulics.SpeedUp(1.0, a, 0.05);
            Assert.Equal(1.0 / (1.0 - a), v, 12);
            Assert.Equal(1.0, v * (1.0 - a), 12);   // speed x width = discharge, unchanged
        }
        // The floor keeps the fast side at least 5% of the channel, so the speed-up is at most 20.
        Assert.Equal(20.0, ConfluenceHydraulics.SpeedUp(1.0, 0.99, 0.05), 12);
    }

    private static double JunctionAngleDegrees_Original(double sidewaysPush, double tributaryMomentum)
    {
        if (tributaryMomentum <= 0) return 90;
        double s = Math.Max(-1, Math.Min(1, sidewaysPush / tributaryMomentum));
        return Math.Max(15, Math.Min(165, Math.Asin(s) * 180.0 / Math.PI));
    }
}
