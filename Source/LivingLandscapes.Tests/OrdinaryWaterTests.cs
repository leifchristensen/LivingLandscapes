using System;
using System.Collections.Generic;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>Rivers stand at their ordinary level on the bed their bankfull flow made (issue 391, owner 2027-01-01).</summary>
public class OrdinaryWaterTests
{
    private static float[] Levels(float[] full, float[] depth, int[] receiver, Func<int, bool> stands = null, int[] secondary = null, float share = 0.25f)
    {
        var cells = new List<int>();
        for (int i = 0; i < full.Length; i++)
            cells.Add(i);
        return OrdinaryWater.Levels(cells, receiver, secondary, new int[full.Length], full, depth, stands ?? (_ => false),
            d => (float)Principles.BankLimitedRiver.DepthAtFlowShare(d, share), 0.15f, out deeper);
    }

    private static float[] deeper;

    [Fact]
    public void TheShareOfTheFlow_IsWhatTheLowerWaterCarries()
    {
        const double slope = 0.002, grain = 0.03, full = 3.0;
        double low = Principles.BankLimitedRiver.DepthAtFlowShare(full, 0.25);
        Assert.Equal(0.25, low * Principles.BankLimitedRiver.Speed(low, slope, grain) / (full * Principles.BankLimitedRiver.Speed(full, slope, grain)), 9);
    }

    [Fact]
    public void AnEvenRiver_FallsByOneDepth_AndAFullOneNotAtAll()
    {
        float[] full = { 10.2f, 10.1f, 10f }, depth = { 2f, 2f, 2f };
        int[] on = { 1, 2, -1 };
        float falls = 2f - (float)Principles.BankLimitedRiver.DepthAtFlowShare(2, 0.25);
        float[] level = Levels(full, depth, on), brim = Levels(full, depth, on, share: 1f);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(full[i] - falls, level[i], 4);
            Assert.Equal(full[i], brim[i], 4);
        }
    }

    [Fact]
    public void TheSeaAndTheRiverBelow_HoldTheWaterUp()
    {
        // A river into the sea (the last cell), and a deep stretch above a shallow one.
        float[] level = Levels(new[] { 10.3f, 10.2f, 10.1f, 10f }, new[] { 4f, 4f, 0.5f, 4f }, new[] { 1, 2, 3, -1 }, c => c == 3);
        Assert.Equal(10f, level[3], 4);
        for (int i = 0; i < 3; i++)
            Assert.True(level[i] >= level[i + 1], $"water climbs from {i}");
    }

    [Fact]
    public void NoStream_IsDrawnShallowerThanTheMapDraws()
    {
        Assert.Equal(5f, Levels(new[] { 5f }, new[] { 0.15f }, new[] { -1 })[0], 4);
        Assert.Equal(5f - 0.05f, Levels(new[] { 5f }, new[] { 0.2f }, new[] { -1 })[0], 4);
    }

    [Fact]
    public void AShallowSideArm_DoesNotHoldTheRiverUp_AndStillRuns()
    {
        // Cell 0 divides: the river goes on through 1, a shallow arm through 2 and 3. Each ends off the map.
        int[] on = { 1, -1, 3, -1 }, arm = { 2, -1, -1, -1 };
        float[] full = { 10f, 9.9f, 9.9f, 9.8f }, depth = { 3f, 3f, 0.3f, 0.3f };
        float[] level = Levels(full, depth, on, secondary: arm), alone = Levels(new[] { 10f, 9.9f }, new[] { 3f, 3f }, new[] { 1, -1 });
        Assert.Equal(alone[0], Levels(full, depth, on, secondary: arm)[0], 4);
        Assert.True(level[2] <= level[0] && level[3] <= level[2]);
        float water = level[2] - (full[2] - depth[2] - deeper[2]); // over the arm's lowered bed
        Assert.Equal(0.15f, water, 3);
    }

    [Fact]
    public void AStreamOverADryBar_CutsThroughItsCrest_AndStandsNoLowerThanTheRiver()
    {
        // Cells 0 to 3 lie on the bar: falling ground, a crest, then a dip below the river (cell 4, at 9).
        float[] ground = { 10f, 9.5f, 9.8f, 8.95f, 8f }, water = { float.NaN, float.NaN, float.NaN, float.NaN, 9f };
        float[] surface = OrdinaryWater.OverDryBed(new List<int> { 0, 1, 2, 3, 4 }, new[] { 1, 2, 3, 4, -1 }, c => c < 2, _ => false, ground,
            new[] { 20f, 20f, 20f, 20f, 9f }, water); // it enters at 0 and runs on along the river's own dry line
        Assert.Equal(new[] { 10f, 9.5f, 9.5f, 9f }, surface[..4]);
        Assert.True(float.IsNaN(surface[4]));
    }

    [Fact]
    public void TheSea_HoldsBothArmsUp()
    {
        float[] level = Levels(new[] { 10f, 9.9f, 9.9f, 9.8f }, new[] { 3f, 3f, 0.3f, 3f }, new[] { 1, 3, 3, -1 }, c => c == 3, new[] { 2, -1, -1, -1 });
        foreach (float l in level)
            Assert.True(l >= 9.8f - 1e-4f);
    }

    [Fact]
    public void TheSlider_KeepsTheDefaultUntilMoved_AndStaysInItsRange()
    {
        var water = new OrdinaryWaterSettings { share = 0.12f, lowestShare = 0.06f, highestShare = 1f };
        Assert.Equal(0.12f, water.ShareFor(0f));
        Assert.Equal(0.3f, water.ShareFor(0.3f));
        Assert.Equal(0.06f, water.ShareFor(0.01f));
        Assert.Equal(1f, water.ShareFor(2f));
    }

    [Fact]
    public void PlantsOnTheRiverBed_AreNoOlderThanTheLastFlood()
    {
        Assert.Equal(1.5f, Principles.Succession.AgeOnRiverBedFloat(200f, 1f / 1.5f), 5);
        Assert.Equal(0.4f, Principles.Succession.AgeOnRiverBedFloat(0.4f, 1f / 1.5f), 5);
        Assert.Equal(200f, Principles.Succession.AgeOnRiverBedFloat(200f, 0f), 5);
    }
}
