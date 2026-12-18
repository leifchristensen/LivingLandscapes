using System.Collections.Generic;
using System.Linq;
using LivingLandscapes.Flora;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>The cover reference and the refill death rate (#85, #158).</summary>
public class CoverReferenceTests
{
    private static float Share(float capacity, float reference) => System.Math.Clamp(capacity / reference, 0f, 1f);

    [Fact]
    public void ReferenceIsEightiethPercentileOfSamples()
    {
        var capacities = Enumerable.Range(1, 100).Select(i => i / 100f).ToList();
        var (capacity, _) = CoverReference.Of(capacities, Share, 0.02f, 0.05f);
        Assert.Equal(0.81f, capacity, 3);
    }

    [Fact]
    public void ReferenceDoesNotDependOnSampleOrder()
    {
        var a = new List<float> { 0.9f, 0.1f, 0.5f, 0.7f, 0.3f };
        var b = new List<float>(a);
        b.Reverse();
        Assert.Equal(CoverReference.Of(a, Share, 0.02f, 0.05f), CoverReference.Of(b, Share, 0.02f, 0.05f));
    }

    [Fact]
    public void ReferenceIsIdenticalForIdenticalGround()
    {
        // The same species on the same ground give the same reference: nothing standing on it changes the answer (#85).
        var ground = new List<float> { 0.2f, 0.4f, 0.6f, 0.8f, 1f };
        Assert.Equal(CoverReference.Of(ground, Share, 0.02f, 0.05f), CoverReference.Of(new List<float>(ground), Share, 0.02f, 0.05f));
    }

    [Fact]
    public void EachSpeciesListGetsItsOwnReference()
    {
        // Forest species carry far more on this ground than grass: each is scored against its own best ground (#158).
        var forest = new List<float> { 0.6f, 0.7f, 0.8f, 0.9f, 1f };
        var grass = new List<float> { 0.1f, 0.15f, 0.2f, 0.25f, 0.3f };
        var f = CoverReference.Of(forest, Share, 0.02f, 0.05f);
        var g = CoverReference.Of(grass, Share, 0.02f, 0.05f);
        Assert.True(f.capacity > 2f * g.capacity);
        // Measured against the forest's reference the grass would average a share near 0.3 and be thinned twice.
        Assert.True(g.meanShare > 0.6f);
        Assert.True(CoverReference.Of(grass, Share, 0.02f, 0.05f).meanShare > CoverReference.Of(grass, (c, r) => Share(c, f.capacity), 0.02f, 0.05f).meanShare * 1.5f);
    }

    [Fact]
    public void ReferenceIsFlooredAndEmptyIsNeutral()
    {
        Assert.Equal(0.02f, CoverReference.Of(new List<float> { 0f, 0f, 0f }, Share, 0.02f, 0.05f).capacity);
        Assert.Equal((1f, 1f), CoverReference.Of(new List<float>(), Share, 0.02f, 0.05f));
    }

    [Fact]
    public void MeanShareIsFloored()
    {
        Assert.Equal(0.05f, CoverReference.Of(new List<float> { 0f, 0f }, (c, r) => 0f, 0.02f, 0.05f).meanShare);
    }

    [Fact]
    public void DeathRateUsesOnlyLimitedLifespans()
    {
        var (shares, deaths) = CoverReference.Deaths(new[] { (0.5f, 10f), (0.3f, 0f), (0.2f, 20f) });
        Assert.Equal(1.0f, shares, 5);
        Assert.Equal(0.5f / 10f + 0.2f / 20f, deaths, 5);
    }

    [Fact]
    public void DeathRateOfLongLivedPoolIsZero()
    {
        Assert.Equal(0f, CoverReference.Deaths(new[] { (1f, 0f) }).deaths);
    }
}
