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

    [Theory]
    [InlineData(1f, 0f)]
    [InlineData(1f, 1f)]
    [InlineData(2f, 1f)]
    [InlineData(1f, 3f)]
    public void AJetInAnyDirectionLaysNoStripes(float dirX, float dirZ)
    {
        // An even load per step along a jet of even width: along its middle the thickness is even too, whatever the direction. With each cell
        // in its nearest step only, a slanting jet laid neighbouring steps on one and two rows of cells in turn: twice the thickness apart.
        float length = (float)Math.Sqrt(dirX * dirX + dirZ * dirZ), ax = dirX / length, az = dirZ / length;
        var halfWidth = new float[Steps];
        Array.Fill(halfWidth, 4f);
        var weights = new List<(int cell, float weight, float d)>();
        JetKernel.ProfileWeights(30 + 30 * Size, ax, az, 1f, Natural(0f), Size, Size, Laid(), halfWidth, Steps, weights, out _);
        var thickness = new Dictionary<int, float>();
        foreach (var (cell, weight, _) in weights)
            thickness[cell] = (thickness.TryGetValue(cell, out float t) ? t : 0f) + weight;
        float least = float.MaxValue, most = 0f;
        foreach (var (cell, t) in thickness)
        {
            float dx = cell % Size - 30, dz = cell / Size - 30, along = dx * ax + dz * az, side = -dx * az + dz * ax;
            if (along < 3f || along > Steps - 4f || Math.Abs(side) > 3f)
                continue;
            float even = t / (float)Principles.PrincipleMath.Gaussian(side, 4f);
            least = Math.Min(least, even);
            most = Math.Max(most, even);
        }
        Assert.True(most / least < 1.25f, $"thickness varies {most / least:F2} times along the jet");
    }
}
