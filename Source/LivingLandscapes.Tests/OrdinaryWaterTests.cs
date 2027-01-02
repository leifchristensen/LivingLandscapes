using System;
using System.Collections.Generic;
using System.Linq;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>Rivers stand at their ordinary level on the bed their bankfull flow made (issue 391, owner 2027-01-01).</summary>
public class OrdinaryWaterTests
{
    private static float[] Levels(float[] full, float[] depth, int[] receiver, Func<int, bool> stands = null, int[] secondary = null, float share = 0.25f, float[] deepest = null)
    {
        var cells = new List<int>();
        for (int i = 0; i < full.Length; i++)
            cells.Add(i);
        return OrdinaryWater.Levels(cells, receiver, secondary, new int[full.Length], full, depth, deepest ?? depth, stands ?? (_ => false),
            d => (float)Principles.BankLimitedRiver.DepthAtFlowShare(d, share), 0.15f, out dry);
    }

    private static bool[] dry;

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
    public void AShallowSideArm_DoesNotHoldTheRiverUp_AndStandsDry()
    {
        // Cell 0 divides: the river goes on through 1, a shallow arm through 2 and 3. Each ends off the map.
        int[] on = { 1, -1, 3, -1 }, arm = { 2, -1, -1, -1 };
        float[] full = { 10f, 9.9f, 9.9f, 9.8f }, depth = { 3f, 3f, 0.3f, 0.3f };
        float[] level = Levels(full, depth, on, secondary: arm), alone = Levels(new[] { 10f, 9.9f }, new[] { 3f, 3f }, new[] { 1, -1 });
        Assert.Equal(alone[0], Levels(full, depth, on, secondary: arm)[0], 4);
        Assert.True(level[2] <= level[0] && level[3] <= level[2]);
        Assert.Equal(new[] { false, false, true, true }, dry); // the river stands below its inlet
    }

    [Fact]
    public void AWideSideArm_RunsInItsDeepestThread()
    {
        // As above, but the arm's bed has a thread 2.9 m deep beside its shallow mean.
        int[] on = { 1, -1, 3, -1 }, arm = { 2, -1, -1, -1 };
        float[] full = { 10f, 9.9f, 9.9f, 9.8f }, depth = { 3f, 3f, 0.3f, 0.3f };
        Levels(full, depth, on, secondary: arm, deepest: new[] { 3f, 3f, 2.9f, 2.9f });
        Assert.Equal(new bool[4], dry);
    }

    [Fact]
    public void ADrySideArm_RunsAgainBelowAStreamThatJoinsIt_AndADeepOneRuns()
    {
        // Cell 0 divides into the river (1) and an arm (2, 4); a stream (3) joins the arm at 4.
        int[] on = { 1, -1, 4, 4, -1 }, arm = { 2, -1, -1, -1, -1 };
        float[] full = { 10f, 9.9f, 9.9f, 9.9f, 9.8f };
        Levels(full, new[] { 3f, 3f, 0.3f, 0.3f, 0.3f }, on, secondary: arm);
        Assert.Equal(new[] { false, false, true, false, false }, dry);
        Levels(full, new[] { 3f, 3f, 2.5f, 0.3f, 2.5f }, on, secondary: arm);
        Assert.DoesNotContain(true, dry);
    }

    [Fact]
    public void TheRiver_BacksUpIntoTheLowerEndOfADryArm()
    {
        // Cell 0 divides into the river (1) and an arm (2, 3) that comes back to it at 4; the arm's last cell lies low.
        int[] on = { 1, 4, 3, 4, -1 }, arm = { 2, -1, -1, -1, -1 };
        float[] level = Levels(new[] { 10f, 9.9f, 9.9f, 8.3f, 9.8f }, new[] { 3f, 3f, 0.3f, 0.3f, 3f }, on, secondary: arm);
        Assert.Equal(new[] { false, false, true, false, false }, dry);
        Assert.Equal(level[4], level[3], 4);
    }

    [Fact]
    public void ManningsLaw_GivesTheSameShareOfTheFlow()
    {
        double low = Principles.FlowResistance.DepthAtFlowShare(3, 0.12);
        Assert.Equal(0.12, low * Principles.FlowResistance.ManningSpeed(low, 0.002, 0.035) / (3 * Principles.FlowResistance.ManningSpeed(3, 0.002, 0.035)), 9);
    }

    [Fact]
    public void AStreamOverADryBar_TakesTheLowestWay_CutsThroughItsCrest_AndStandsNoLowerThanTheRiver()
    {
        // Three rows of five: the stream comes in at the left of the middle row, the river runs down the right column. The straight way climbs to 11.
        float[] ground = { 10f, 9.5f, 9.8f, 8.95f, 8f, 10f, 11f, 11f, 11f, 8f, 12f, 12f, 12f, 12f, 8f };
        List<int> way = OrdinaryWater.WayOverBed(5, 5, ground, i => i % 5 < 4, i => i % 5 == 4, new float[15], 10f);
        Assert.Equal(4, way[^1] % 5);
        Assert.All(way, i => Assert.True(ground[i] <= 10f));
        float[] surface = OrdinaryWater.OverBed(new List<int> { 1, 2, 3, 4 }, ground, new[] { float.NaN, float.NaN, float.NaN, float.NaN, 9f }, 10f);
        Assert.Equal(new[] { 9.5f, 9.5f, 9f, 9f }, surface);
    }

    /// <summary>Beside a fall the river's upper water (left) is nearer than its lower water (right): the stream goes down.</summary>
    [Fact]
    public void AStreamBesideAFall_RunsDownToTheLowerWater()
    {
        float[] ground = { 9f, 6f, 5f, 4f, 1f }, water = { 10f, float.NaN, float.NaN, float.NaN, 4.5f };
        bool Runs(int i) => i == 0 || i == 4;
        Assert.Equal(new[] { 2, 3, 4 }, OrdinaryWater.WayOverBed(1, 5, ground, _ => true, Runs, water, 6f));
        Assert.Equal(new[] { 0 }, OrdinaryWater.WayOverBed(1, 5, ground, _ => true, Runs, water, 10f)); // the river really stands that high there
        // Both stand above the stream: it rises the least it can.
        Assert.Equal(new[] { 2, 3, 4 }, OrdinaryWater.WayOverBed(1, 5, ground, _ => true, Runs, water, 4f));
    }

    /// <summary>A stream shut in on the bar beside higher water alone rises to it, and stands at that level all the way: it never dips and rises again.</summary>
    [Fact]
    public void AStreamShutInBesideHigherWater_RisesToItAllTheWay()
    {
        float[] ground = { 6f, 5f, 5.5f, 4f, 9f }, water = { 6.2f, float.NaN, float.NaN, float.NaN, 10f };
        List<int> way = OrdinaryWater.WayOverBed(0, 5, ground, i => i < 4, i => i == 4, water, 6.2f);
        Assert.Equal(new[] { 1, 2, 3, 4 }, way);
        Assert.All(OrdinaryWater.OverBed(way, ground, water, 6.2f), level => Assert.Equal(10f, level));
    }

    /// <summary>Tile nt05: a stream ran from 8.88 m through a pool at 8.72 and then stood at 8.78 on the sand beyond. Below a pool it stands no higher than it.</summary>
    [Fact]
    public void AStreamThroughAPool_LeavesItNoHigherThanItStands_AndRisesToAHigherOne()
    {
        float[] ground = { 8.5f, 8.78f, 8.6f }, water = { 8.72f, float.NaN, 8.69f };
        Assert.Equal(new[] { 8.72f, 8.72f, 8.69f }, OrdinaryWater.OverBed(new List<int> { 0, 1, 2 }, ground, water, 8.88f));
        // Two pools, the second higher than the stream: it has to stand that high from where it comes in.
        ground = new[] { 8.6f, 8.5f, 8.7f, 8.5f, 8.96f, 8.6f };
        water = new[] { float.NaN, 8.72f, float.NaN, 8.95f, float.NaN, 8.69f };
        Assert.Equal(new[] { 8.95f, 8.95f, 8.95f, 8.95f, 8.95f, 8.69f }, OrdinaryWater.OverBed(new List<int> { 0, 1, 2, 3, 4, 5 }, ground, water, 8.8f));
    }

    /// <summary>Tile nt05: the hollow a creek's springs rise in was filled to its brim, 8 cm above the creek that had cut through its rim.</summary>
    [Fact]
    public void ASpringPool_StandsAtTheLevelOfTheRiverThatLeavesIt()
    {
        // The river runs through cells 1 and 2 of the hollow 0 to 6; a rise at 4 holds the water beyond it up, and 6 lies too high for a pool.
        float[] river = { float.NaN, 7.72f, 7.69f, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN }, ground = { 7.5f, 7.5f, 7.4f, 7.5f, 7.73f, 7.5f, 7.7f, 7.9f };
        List<(int cell, float level)> Pool(float[] runs, params int[] springs) =>
            OrdinaryWater.SpringPool(springs, 8, i => i < 7, _ => 7.78f, runs, ground, (i, level) => level - ground[i] > 0.1f).OrderBy(c => c.cell).ToList();
        var expected = new[] { (0, 7.72f), (1, 7.72f), (2, 7.69f), (3, 7.69f), (5, 7.73f) };
        // Springs are a patch of cells, on the river and beside it: which of them come first makes no difference.
        foreach (int[] springs in new[] { new[] { 1 }, new[] { 0, 1, 2, 3 }, new[] { 3, 5, 0 } })
            Assert.Equal(expected, Pool(river, springs));
        // Brim full, and where no river runs, the hollow stands at its brim.
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6 }.Select(i => (i, 7.78f)), Pool(Enumerable.Repeat(7.78f, 8).ToArray(), 1));
        Assert.Equal(new[] { 0, 1, 2, 3, 5 }.Select(i => (i, 7.78f)), Pool(Enumerable.Repeat(float.NaN, 8).ToArray(), 3, 0));
    }

    /// <summary>A pool on the bar that stands higher than the stream counts by its water, not by its bottom: the stream goes round it.</summary>
    [Fact]
    public void AStream_GoesRoundAPoolThatStandsHigher()
    {
        // Two rows of four, the river at the right. The pool (1) has the lowest bottom; the way below it climbs to 6.
        float[] ground = { 5f, 1f, 5f, 1f, 9f, 6f, 9f, 9f }, water = { float.NaN, 8f, float.NaN, 4f, float.NaN, float.NaN, float.NaN, float.NaN };
        Assert.Equal(new[] { 5, 2, 3 }, OrdinaryWater.WayOverBed(0, 4, ground, _ => true, i => i == 3, water, 5f));
        water[1] = 4.5f;
        Assert.Equal(new[] { 1, 2, 3 }, OrdinaryWater.WayOverBed(0, 4, ground, _ => true, i => i == 3, water, 5f));
    }

    /// <summary>A river falling 10 cm a cell along the row, its dry edge 20 cm below its level: a mouth's water follows that level down and up the river.</summary>
    [Fact]
    public void WaterBackedUpIntoAMouth_NeverStandsAboveTheRiverBesideIt()
    {
        const int size = 9;
        float[] river = new float[size], ground = new float[size];
        for (int x = 0; x < size; x++)
            (river[x], ground[x]) = (10f - 0.1f * x, 9.8f - 0.1f * x);
        river[8] = float.NaN; // an arm without water
        var spread = OrdinaryWater.BackedUp(new[] { 3 }, river[3], size, ground, river, _ => true, 0.15f);
        Assert.Equal(new[] { 2, 4, 5, 6, 7 }, spread.Select(s => s.cell).OrderBy(i => i));
        foreach ((int cell, float level, int via) in spread)
        {
            Assert.Equal(System.Math.Min(river[3], river[cell]), level, 4);
            Assert.Equal(1, System.Math.Abs(via - cell));
        }
        // Dry bed that stands above the river's level there stays dry, also where the mouth's level would cover it, and lets nothing past.
        ground[5] = river[5] + 0.05f;
        Assert.DoesNotContain(OrdinaryWater.BackedUp(new[] { 3 }, river[3], size, ground, river, _ => true, 0.15f), s => s.cell >= 5);
    }

    [Fact]
    public void AStreamOverADryBar_LeavesTheBedOfItsOwnLineAboveAlone()
    {
        // A hairpin on a 9 x 9 bed: the stream comes down column 2, turns along row 1 and runs on over the dry bed up column 5.
        int Cell(int x, int z) => z * 9 + x;
        var above = new List<int> { Cell(4, 1), Cell(3, 1), Cell(2, 1), Cell(2, 2), Cell(2, 3), Cell(2, 4), Cell(2, 5), Cell(2, 6) };
        var way = new List<int> { Cell(5, 1), Cell(5, 2), Cell(5, 3), Cell(5, 4), Cell(5, 5), Cell(5, 6) };
        Dictionary<int, (float t, int k)> beside = OrdinaryWater.Beside(way, above, 9, 9, 3.5f, _ => true);
        Assert.Equal((0f, 3), beside[Cell(5, 4)]);
        Assert.Equal(3, beside[Cell(7, 4)].k);
        Assert.Equal(3, beside[Cell(4, 4)].k);           // one cell from the way, two from the line above
        Assert.DoesNotContain(Cell(2, 4), beside.Keys);  // on the line above
        Assert.DoesNotContain(Cell(3, 4), beside.Keys);  // nearer to it
        Assert.DoesNotContain(Cell(5, 6), beside.Keys.Where(i => beside[i].t == 0f));  // the water it meets
    }

    [Fact]
    public void AStreamWithNoWaterToReach_HasNoWay() =>
        Assert.Empty(OrdinaryWater.WayOverBed(0, 3, new float[9], i => i < 3, _ => false, new float[9], 0f));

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
