using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>#315: where two communities compete for a cell, the share goes in proportion to their selection weights.</summary>
public class CompetitiveShareTests
{
    [Fact]
    public void EqualFitSplitsTheCellEvenly() =>
        Assert.Equal(0.5, Principles.NicheResponse.CompetitiveShare(0.7, 0.7, 1.5), 9);

    [Fact]
    public void ABetterFitTakesMoreOfTheCell()
    {
        double better = Principles.NicheResponse.CompetitiveShare(0.9, 0.3, 1.5);
        Assert.True(better < 0.5);
        Assert.True(Principles.NicheResponse.CompetitiveShare(0.3, 0.9, 1.5) > 0.5);
    }

    [Fact]
    public void ACommunityThatCannotGrowGetsNothing()
    {
        Assert.Equal(1.0, Principles.NicheResponse.CompetitiveShare(0.0, 0.4, 1.5), 9);
        Assert.Equal(0.0, Principles.NicheResponse.CompetitiveShare(0.4, 0.0, 1.5), 9);
    }

    [Fact]
    public void WhereNeitherGrowsThereIsNothingToCompare() =>
        Assert.True(double.IsNaN(Principles.NicheResponse.CompetitiveShare(0.0, 0.0, 1.5)));

    [Fact]
    public void SharesFollowTheSelectionWeights()
    {
        // 0.8^1.5 : 0.4^1.5 = 2.83 : 1, so the weaker community holds 1 / 3.83.
        Assert.Equal(1.0 / (1.0 + System.Math.Pow(2.0, 1.5)), Principles.NicheResponse.CompetitiveShare(0.8, 0.4, 1.5), 9);
    }
}
