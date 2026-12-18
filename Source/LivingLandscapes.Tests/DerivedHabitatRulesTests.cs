using System;
using LivingLandscapes.Flora;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>#163: what a mod plant with no habitat XML gets from the fields it already sets.</summary>
public class DerivedHabitatRulesTests
{
    [Fact]
    public void VanillaDefaultGlowLimitsAreNotASignal()
        => Assert.False(DerivedHabitatRules.SetsGlowLimits(DerivedHabitatRules.VanillaGrowMinGlow, DerivedHabitatRules.VanillaGrowOptimalGlow));

    [Theory]
    [InlineData(0.2f, 1f)]
    [InlineData(0.51f, 0.7f)]
    public void OwnGlowLimitsAreASignal(float min, float optimal)
        => Assert.True(DerivedHabitatRules.SetsGlowLimits(min, optimal));

    /// <summary>The light niche reaches vanilla's "no growth" glow two standard deviations below the optimum, and saturates above it.</summary>
    [Fact]
    public void GlowLimitsBecomeASaturatingCurveThatEndsAtTheMinimum()
    {
        CurveSpec c = DerivedHabitatRules.LightFromGlow(0.2f, 0.8f);
        Assert.Equal(0.8f, c.optimum);
        Assert.Equal(0.3f, c.tolerance, 4);
        Assert.True(c.saturating);
        double atMinimum = Math.Exp(-0.5 * Math.Pow((0.2 - c.optimum) / c.tolerance, 2));
        Assert.Equal(Math.Exp(-2), atMinimum, 4);
    }

    [Fact]
    public void ShadeLovingPlantNeedsLessLightThanASunPlant()
        => Assert.True(DerivedHabitatRules.LightFromGlow(0.1f, 0.6f).optimum < DerivedHabitatRules.LightFromGlow(0.51f, 1f).optimum);

    [Fact]
    public void NoPeersGiveNoCurve() => Assert.Null(DerivedHabitatRules.Average(Array.Empty<CurveSpec>()));

    [Fact]
    public void PeersAreAveraged()
    {
        CurveSpec? mean = DerivedHabitatRules.Average(new[] { new CurveSpec(0.8f, 0.2f, true), new CurveSpec(1f, 0.4f, true), new CurveSpec(0.6f, 0.3f, false) });
        Assert.NotNull(mean);
        Assert.Equal(0.8f, mean.Value.optimum, 4);
        Assert.Equal(0.3f, mean.Value.tolerance, 4);
        Assert.True(mean.Value.saturating);
    }

    /// <summary>The coconut palm of Biomes! Core (#163): harvest tag Standard, no forced tree flag, 20 days, regrows its fruit.</summary>
    [Fact]
    public void FruitPalmThatIsNotFelledForWoodIsCanopy()
        => Assert.True(DerivedHabitatRules.IsCanopy(isTree: false, growDays: 20f, blocksWind: false, regrowsAfterHarvest: true));

    [Theory]
    [InlineData(true, 12f, false, false, true)]    // a wood tree, as before
    [InlineData(false, 14f, true, false, true)]    // a trunk that stops wind
    [InlineData(true, 6f, false, false, false)]    // quick-growing dwarf palm (#193)
    [InlineData(false, 3f, false, true, false)]    // a berry bush regrows but is not a tree
    [InlineData(false, 20f, false, false, false)]  // a long-season annual that dies on harvest
    public void CanopyNeedsALongGrowthAndAWoodySignal(bool isTree, float growDays, bool blocksWind, bool regrows, bool expected)
        => Assert.Equal(expected, DerivedHabitatRules.IsCanopy(isTree, growDays, blocksWind, regrows));

    /// <summary>The Odyssey boomshroom grows 60 days and regrows after harvest, but it lives in the dark and is a mushroom, not a tree.</summary>
    [Fact]
    public void LongGrowingMushroomOfTheDarkIsNotCanopy()
        => Assert.False(DerivedHabitatRules.IsCanopy(isTree: false, growDays: 60f, blocksWind: false, regrowsAfterHarvest: true, livesInDark: true));

    /// <summary>A real tree of the dark (wood harvest) stays a tree: only the regrowth sign is set aside.</summary>
    [Fact]
    public void WoodTreeInTheDarkIsStillCanopy()
        => Assert.True(DerivedHabitatRules.IsCanopy(isTree: true, growDays: 30f, blocksWind: false, regrowsAfterHarvest: false, livesInDark: true));
}
