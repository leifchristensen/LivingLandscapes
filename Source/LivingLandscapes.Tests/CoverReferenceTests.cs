using System.Collections.Generic;
using System.Linq;
using LivingLandscapes.Flora;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>What a cell can carry (#310, with the guards of #85 and #158) and the refill death rate.</summary>
public class CoverReferenceTests
{
    private static double Capacity(params (double weight, double carrying)[] species) => Principles.ResourceLimitation.WinnersCapacity(species);

    [Fact]
    public void CapacityDoesNotDependOnSpeciesOrder()
    {
        var a = new (double, double)[] { (0.9, 0.8), (0.1, 0.2), (0.5, 0.6), (0.7, 0.4), (0.3, 1.0) };
        var b = a.Reverse().ToArray();
        Assert.Equal(Capacity(a), Capacity(b), 12);
    }

    [Fact]
    public void CapacityIsIdenticalForIdenticalGround()
    {
        // The same species on the same ground give the same capacity: the function keeps no state between calls. (That the
        // live grids match a rebuild after a load, #85, is checked in game by the battery's "live grids vs rebuild".)
        var ground = new (double, double)[] { (0.2, 0.3), (0.4, 0.5), (0.6, 0.7), (0.8, 0.9), (1.0, 1.0) };
        Assert.Equal(Capacity(ground), Capacity(((double, double)[])ground.Clone()));
    }

    [Fact]
    public void EachSpeciesListIsScoredOnItsOwn()
    {
        // Forest species carry far more on this ground than grass; neither list is measured against the other (#158).
        var forest = new (double, double)[] { (1, 0.6), (1, 0.7), (1, 0.8), (1, 0.9), (1, 1.0) };
        var grass = new (double, double)[] { (1, 0.1), (1, 0.15), (1, 0.2), (1, 0.25), (1, 0.3) };
        Assert.Equal(0.8, Capacity(forest), 9);
        Assert.Equal(0.2, Capacity(grass), 9);
    }

    [Fact]
    public void ASpeciesThatCannotCompeteDoesNotLowerWhatTheCellCarries()
    {
        // A sun grass with no chance under trees (weight 0) leaves the shade plants' capacity as it is (#310).
        Assert.Equal(Capacity((1, 0.6), (2, 0.7)), Capacity((1, 0.6), (2, 0.7), (0, 0.05)), 12);
        // Counted by commonality alone it would have pulled the cell down.
        Assert.True(Capacity((1, 0.6), (2, 0.7), (0, 0.05)) > (0.6 + 2 * 0.7 + 3 * 0.05) / 6);
    }

    [Fact]
    public void CapacityLiesBetweenThePoorestAndTheBestCandidate()
    {
        double capacity = Capacity((0.2, 0.3), (1.5, 0.9), (0.7, 0.5));
        Assert.InRange(capacity, 0.3, 0.9);
        // Better-placed species count more: nearer the strong species' 0.9 than the plain mean.
        Assert.True(capacity > (0.3 + 0.9 + 0.5) / 3);
    }

    [Fact]
    public void GroundNoSpeciesCanTakeCarriesNothing()
    {
        Assert.Equal(0.0, Capacity((0, 0.8), (0, 0.4)));
        Assert.Equal(0.0, Capacity());
    }

    [Fact]
    public void PoorGroundCarriesLessThanGoodGroundWithoutAnyMapReference()
    {
        // The same two species on poor and on good ground: the result follows each cell's own values (#310).
        Assert.True(Capacity((0.1, 0.2), (0.2, 0.3)) < 0.5 * Capacity((0.8, 0.8), (0.9, 0.9)));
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
