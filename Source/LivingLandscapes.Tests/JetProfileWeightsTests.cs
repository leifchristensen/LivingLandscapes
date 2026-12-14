using System;
using System.Collections.Generic;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// Issue #186, order 3b: JetKernel.ProfileWeights spreads a jet profile over map cells. The laid shares sum to the
/// supply, the Gaussian is symmetric across the axis, and cells blocked by natural ground or off the map are reported
/// as unlaid.
/// </summary>
public class JetProfileWeightsTests
{
    private const int Size = 80;
    private const int Steps = 20;

    private static float[] Laid()
    {
        var laid = new float[Steps];
        for (int i = 0; i < Steps; i++) laid[i] = 1f / Steps;
        return laid;
    }

    private static float[] HalfWidth()
    {
        var hw = new float[Steps];
        for (int i = 0; i < Steps; i++) hw[i] = 2f + 0.12f * i;
        return hw;
    }

    private static float[] Natural(float value, Func<int, int, bool>? mask = null)
    {
        var natural = new float[Size * Size];
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                natural[z * Size + x] = mask != null && mask(x, z) ? value : 0f;
        return natural;
    }

    private static (float sum, float unlaid, List<(int cell, float weight, float d)> weights) Run(
        int mouthX, int mouthZ, float axisX, float axisZ, float[] natural, float level = 1f)
    {
        var weights = new List<(int cell, float weight, float d)>();
        float sum = JetKernel.ProfileWeights(mouthX + mouthZ * Size, axisX, axisZ, level, natural, Size, Size,
            Laid(), HalfWidth(), Steps, weights, out float unlaid);
        return (sum, unlaid, weights);
    }

    [Fact]
    public void SumAndUnlaid()
    {
        var (sum, unlaid, _) = Run(5, 40, 1f, 0f, Natural(0f));
        Assert.Equal(0f, unlaid, 5);
        Assert.Equal(1f, sum, 5);
    }

    [Fact]
    public void BinsAddUpToLaid()
    {
        var (_, _, weights) = Run(5, 40, 1f, 0f, Natural(0f));
        var perBin = new float[Steps];
        foreach (var (_, weight, d) in weights) perBin[(int)d] += weight;
        for (int i = 0; i < Steps; i++)
            Assert.Equal(1f / Steps, perBin[i], 5);
    }

    [Fact]
    public void SymmetricAcrossAxis()
    {
        var (_, _, weights) = Run(5, 40, 1f, 0f, Natural(0f));
        var byCell = new Dictionary<int, float>();
        foreach (var (cell, weight, _) in weights) byCell[cell] = weight;
        for (int d = 0; d < 10; d++)
        {
            int left = (40 + 3) * Size + (5 + d), right = (40 - 3) * Size + (5 + d);
            Assert.True(byCell.ContainsKey(left) && byCell.ContainsKey(right), $"missing cell at d={d}");
            Assert.Equal(byCell[left], byCell[right], 6);
        }
    }

    [Fact]
    public void BlockedCellsAreUnlaid()
    {
        var natural = Natural(5f, (x, _) => x >= 15);
        var (sum, unlaid, _) = Run(5, 40, 1f, 0f, natural);
        Assert.Equal(0.5f, unlaid, 5);
        Assert.Equal(0.5f, sum, 5);
    }

    [Fact]
    public void OffMapBinsAreUnlaid()
    {
        var (sum, unlaid, _) = Run(70, 40, 1f, 0f, Natural(0f));
        Assert.True(unlaid > 0f, "bins past the map edge must be reported as unlaid");
        Assert.Equal(1f, sum + unlaid, 5);
    }
}
