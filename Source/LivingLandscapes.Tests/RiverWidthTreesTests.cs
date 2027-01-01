using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>Trees on the banks and river width (issue 447, owner 2026-12-30): the measured widths come out, and no water is lost.</summary>
public class RiverWidthTreesTests
{
    [Fact]
    public void MeasuredWidthsComeOut_AndHoldBeyondTheMeasuredClasses()
    {
        Assert.Equal(5.19 / 4.24, Principles.HydraulicGeometry.WidthUnderTrees(0.25), 6);
        Assert.Equal(3.31 / 4.24, Principles.HydraulicGeometry.WidthUnderTrees(0.75), 6);
        Assert.Equal(Principles.HydraulicGeometry.WidthUnderTrees(0.25), Principles.HydraulicGeometry.WidthUnderTrees(0), 6);
        Assert.Equal(Principles.HydraulicGeometry.WidthUnderTrees(0.75), Principles.HydraulicGeometry.WidthUnderTrees(1), 6);
    }

    [Fact]
    public void MoreTrees_NarrowerAndDeeper_WithTheSameWater()
    {
        double last = double.PositiveInfinity;
        for (double cover = 0.25; cover <= 0.76; cover += 0.05)
        {
            double width = Principles.HydraulicGeometry.WidthUnderTrees(cover);
            Assert.True(width < last);
            last = width;
            double depth = Principles.HydraulicGeometry.DepthAtWidth(1.0, 1.0, width);
            Assert.Equal(1.0, width * System.Math.Pow(depth, 5.0 / 3.0), 6); // Manning's water at one slope and roughness
        }
    }

    [Fact]
    public void Roots_HoldTheWholeBankOfAShallowRiver_AndFadeBelowTheirReach()
    {
        double trees = Principles.HydraulicGeometry.WidthUnderTrees(0.75), last = trees;
        Assert.Equal(trees, Principles.HydraulicGeometry.WidthWithinRoots(trees, 1), 9);
        Assert.Equal(trees, Principles.HydraulicGeometry.WidthWithinRoots(trees, Principles.HydraulicGeometry.TreeRootDepth), 9);
        for (double depth = 4; depth <= 40; depth *= 1.5)
        {
            double held = Principles.HydraulicGeometry.WidthWithinRoots(trees, depth);
            Assert.InRange(held, last, 1.0);
            last = held;
        }
        Assert.InRange(last, 0.97, 1.0);
        Assert.Equal(1.0, Principles.HydraulicGeometry.WidthWithinRoots(trees, 2, 0), 9); // no roots, no hold
    }

    [Fact]
    public void Rock_CountsOverBedAndBanksTogether()
    {
        Assert.Equal(1.0, Principles.HydraulicGeometry.RockExposure(100, 5, 1, 1), 9);
        Assert.Equal(0.0, Principles.HydraulicGeometry.RockExposure(100, 5, 0, 0), 9);
        Assert.Equal(10.0 / 110, Principles.HydraulicGeometry.RockExposure(100, 5, 0, 1), 9); // a gravel bed between rock banks: an almost loose river
        Assert.Equal(100.0 / 110, Principles.HydraulicGeometry.RockExposure(100, 5, 1, 0), 9);
    }

    [Theory]
    [InlineData(0f, 1f, 1f)]      // rock bed, nothing laid
    [InlineData(0.015f, 1f, 0.5f)]  // half a layer of 30 mm gravel
    [InlineData(0.2f, 1f, 0f)]    // covered
    [InlineData(0f, 3f, 0f)]      // the bed lies in soil
    public void BareBed_IsRockNotCoveredByTheRiversOwnGravel(float laidThickness, float soil, float expected)
    {
        const int size = 9;
        bool[] hard = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Repeat(true, size * size));
        float[] ground = new float[size * size], laid = new float[size * size], loose = new float[size * size];
        System.Array.Fill(laid, laidThickness);
        System.Array.Fill(loose, soil + laidThickness);
        float Bare(float[] sediment, bool[] rock) => Geology.BankStrengthSettings.BareBed(ground, 0f, 2f, 40, new UnityEngine.Vector2(0f, 1f), 3f, rock, loose, sediment, 0.03f, size, size);
        Assert.Equal(expected, Bare(laid, hard), 4);
        Assert.Equal(0f, Bare(null, hard));                    // before anything is laid: the gravel bed it is planned on
        Assert.Equal(0f, Bare(laid, new bool[size * size]));  // soft rock does not narrow a river
    }

    [Fact]
    public void CrownCover_RisesWithTrees_AndNeverPassesAll()
    {
        Assert.Equal(0.0, Principles.LightTransmission.CrownCover(0, 2.2), 6);
        double few = Principles.LightTransmission.CrownCover(0.007, 2.2), many = Principles.LightTransmission.CrownCover(0.086, 2.2);
        Assert.InRange(few, 0.05, 0.15);   // a desert's trees
        Assert.InRange(many, 0.65, 0.8);   // a temperate forest's
        Assert.True(Principles.LightTransmission.CrownCover(5, 2.2) <= 1.0);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(100)]
    [InlineData(300)]
    public void HardRock_NarrowsAsMeasured_AndHalfRockMatchesTheMixedReaches(double km2)
    {
        double loose = 4.61 * System.Math.Pow(km2, 0.41), rock = Principles.HydraulicGeometry.WidthInHardRock(loose);
        Assert.Equal(4.57 * System.Math.Pow(km2, 0.30), loose * rock, 4);
        double half = loose * Principles.HydraulicGeometry.WidthBetweenBanks(1, rock, 0.5), mixed = 4.35 * System.Math.Pow(km2, 0.37);
        Assert.InRange(half / mixed, 0.95, 1.05);
    }

    [Fact]
    public void HardRock_NeverWidens_AndHoldsBeyondTheMeasuredRivers()
    {
        Assert.Equal(1.0, Principles.HydraulicGeometry.WidthInHardRock(0.5), 6);
        Assert.Equal(Principles.HydraulicGeometry.WidthInHardRock(48), Principles.HydraulicGeometry.WidthInHardRock(500), 2);
    }

    [Fact]
    public void RockShareOfABank_FollowsTheLooseCover_AndMixedBanksWearByShare()
    {
        Assert.Equal(1.0, Principles.BankStress.RockShare(1, 2, 0.5), 6);  // rock stands above the water
        Assert.Equal(0.5, Principles.BankStress.RockShare(1, 0, 0.5), 6);
        Assert.Equal(0.0, Principles.BankStress.RockShare(1, 0, 3), 6);    // loose below the bed
        Assert.Equal(0.6, Principles.BankStress.MixedBankErodibility(1, 0.2, 0.5), 6);
    }
}
