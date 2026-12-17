using LivingLandscapes.Flora;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// #175: cave biomes of other mods (Biomes! Core clears the cave-plants argument for them) must skip the light-based
/// viability filter. #162: vitality must apply once per growth-rate read, even when a plant class overrides the getter
/// and calls its base class's getter.
/// </summary>
public class ModPlantRulesTests
{
    [Theory]
    [InlineData(false, false, true)]   // ordinary ground: filter runs
    [InlineData(true, false, false)]   // vanilla cave cell: filter skipped
    [InlineData(false, true, false)]   // cave biome whose mod cleared the argument: filter skipped
    [InlineData(true, true, false)]
    public void FilterSkipsCaveGroundWhateverTheArgumentSays(bool cavePlants, bool caveBiome, bool applies)
        => Assert.Equal(applies, ModPlantRules.FitnessFilterApplies(cavePlants, caveBiome));

    [Fact]
    public void SingleGetterApplies()
    {
        ModPlantRules.GrowthCallDepth.Enter();
        Assert.True(ModPlantRules.GrowthCallDepth.IsOutermost);
        ModPlantRules.GrowthCallDepth.Exit();
        Assert.Equal(0, ModPlantRules.GrowthCallDepth.Current);
    }

    [Fact]
    public void OverrideCallingBaseAppliesOnlyOnce()
    {
        int applied = 0;
        ModPlantRules.GrowthCallDepth.Enter();          // override getter starts
        ModPlantRules.GrowthCallDepth.Enter();          // it calls the base getter
        if (ModPlantRules.GrowthCallDepth.IsOutermost) applied++;   // base postfix: not outermost
        ModPlantRules.GrowthCallDepth.Exit();
        if (ModPlantRules.GrowthCallDepth.IsOutermost) applied++;   // override postfix: outermost
        ModPlantRules.GrowthCallDepth.Exit();
        Assert.Equal(1, applied);
        Assert.Equal(0, ModPlantRules.GrowthCallDepth.Current);
    }

    [Fact]
    public void ExitNeverGoesNegative()
    {
        ModPlantRules.GrowthCallDepth.Exit();
        Assert.Equal(0, ModPlantRules.GrowthCallDepth.Current);
    }
}
