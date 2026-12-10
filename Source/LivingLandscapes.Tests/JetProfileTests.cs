using System;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// Issue #186, order 3a: the jet marching into still water. Speed never rises with drag; with no drag the speed falls
/// as sqrt(w0 / wi); the settled shares sum to 1 and the mean distance grows with the settling length.
/// </summary>
public class JetProfileTests
{
    private const float U0 = 1f, Depth = 0.5f, MouthWidth = 4f, SpreadRate = 0.12f;
    private const int Steps = 60;

    private static void March(float manningN, out float[] speed, out float[] halfWidth)
    {
        speed = new float[Steps];
        halfWidth = new float[Steps];
        JetProfile.March(U0, Depth, MouthWidth, SpreadRate, manningN, Steps, speed, halfWidth);
    }

    [Fact]
    public void March_SpeedNeverRisesWithDrag()
    {
        March(0.035f, out var speed, out _);
        for (int i = 1; i < Steps; i++)
            Assert.True(speed[i] <= speed[i - 1] + 1e-6f, $"speed rose at step {i}: {speed[i - 1]} -> {speed[i]}");
    }

    [Fact]
    public void March_NoDrag_SpeedFallsAsSqrtWidthRatio()
    {
        March(0f, out var speed, out var halfWidth);
        for (int i = 0; i < Steps; i++)
        {
            float expected = U0 * (float)Math.Sqrt(halfWidth[0] / halfWidth[i]);
            Assert.Equal(expected, speed[i], 5);
        }
    }

    [Theory]
    [InlineData(1.71)]
    [InlineData(14.07)]
    [InlineData(1275.0)]
    public void Settle_SharesSumToOne(double length)
    {
        March(0.035f, out var speed, out _);
        float[] laid = new float[Steps];
        float remaining = JetProfile.Settle(speed, Steps, _ => (float)length, laid);
        float sum = 0f;
        for (int i = 0; i < Steps; i++) sum += laid[i];
        Assert.Equal(1f, sum + remaining, 5);
    }

    [Fact]
    public void Settle_MeanDistanceGrowsWithLength()
    {
        March(0.035f, out var speed, out _);
        float[] laid = new float[Steps];
        double mean(double length)
        {
            JetProfile.Settle(speed, Steps, _ => (float)length, laid);
            double num = 0, den = 0;
            for (int i = 0; i < Steps; i++) { num += i * laid[i]; den += laid[i]; }
            return num / den;
        }
        double m1 = mean(1.71), m2 = mean(14.07), m3 = mean(1275.0);
        Assert.True(m1 < m2 && m2 < m3, $"means: {m1} {m2} {m3}");
    }
}
