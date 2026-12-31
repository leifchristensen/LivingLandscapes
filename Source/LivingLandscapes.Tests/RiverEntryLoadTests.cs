using System;
using System.Collections.Generic;
using System.Linq;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>What a river carries when it enters the map, and what it takes from its bed on the way (issue 422, owner 2026-12-28).</summary>
public class RiverEntryLoadTests
{
    private static readonly ChannelGeometry Geometry = ChannelGeometry.TrueScale(0.04f);
    private static readonly float River = 100f * Geometry.ModelDischargePerCubicMetre;
    private const float Graded = 0.002f, N = 0.035f;

    /// <summary>A river down one row whose water stands at <paramref name="level"/>; it enters at the first cell and leaves at the last.</summary>
    private static GrainLoads Walk(float[] level, float graded = Graded, bool threshold = false, float entryGrade = 1f, RiverSupply from = null)
    {
        int n = level.Length;
        var cells = Enumerable.Range(0, n).ToList();
        int[] receiver = Enumerable.Range(0, n).Select(i => i + 1 < n ? i + 1 : -1).ToArray();
        float[] discharge = Enumerable.Repeat(River, n).ToArray(), depth = Enumerable.Repeat(Geometry.Depth(River), n).ToArray(), inflow = new float[n];
        float[] width = Enumerable.Repeat(Geometry.MapWidth(River), n).ToArray();
        inflow[0] = River;
        // Without the threshold of motion the entry load is the law's alone; the game runs with it on.
        var p = new SedimentSettings { motionThreshold = threshold, entryGrade = entryGrade };
        // As in the game: its depth and speed are those its own water takes on the ground (issue 275).
        RiverFlow flow = RiverFlow.Solve(cells, receiver, level, discharge, 1f, new float[n], width, depth, n, Geometry, 0.15f);
        GrainLoads grains = GrainLoads.Create(p, N, cells, receiver, null, null, discharge, level, depth, n, flow);
        if (from != null)
        {
            grains.Upstream = new RiverSupply[n];
            grains.Upstream[0] = from;
        }
        Sediment.Deposits(cells, receiver, discharge, 1f, level, inflow, null, null, n, p, out _, out _, out _, out _, out _, out _,
            grains: grains, gradedSlope: _ => graded);
        return grains;
    }

    /// <summary>What the river carries at its own depth and speed on this slope, from the laws themselves (budget units).</summary>
    private static float Carries(float slope)
    {
        var p = new SedimentSettings();
        float perWidth = (float)Principles.HydraulicGeometry.RealDischargeForWidth(Geometry.RealWidth(River)) / Geometry.RealWidth(River);
        float depth = Math.Min(Geometry.Depth(River), Principles.FlowResistance.DepthForFlowFloat(perWidth, slope, N)), speed = perWidth / depth;
        float share = Principles.MovingBed.SandShareOfWater(speed, depth, (float)Principles.FlowResistance.DragCoefficient(depth, N), 0.0005f);
        return Principles.SedimentTransport.SandCapacityFloat(River, share, p.capacityPerPower, p.transportEfficiency);
    }

    /// <summary>Sand and gravel the river has when it leaves cell <paramref name="c"/>'s bed for the next: what fills its capacity. Mud is carried on top.</summary>
    private static float SandAndGravel(float[][] byClass, int c) => byClass[0][c] + byClass[1][c];

    private static float[] Falling(int n, Func<int, float> slope)
    {
        var level = new float[n];
        for (int i = 1; i < n; i++)
            level[i] = level[i - 1] - slope(i);
        return level;
    }

    [Fact]
    public void TheLoadARiverBringsDoesNotDependOnTheGroundItEnters()
    {
        GrainLoads plain = Walk(Falling(60, _ => Graded));
        float gentle = SandAndGravel(plain.Added, 0), all = plain.SuppliedByEntry;
        float cliffBelow = SandAndGravel(Walk(Falling(60, i => i == 40 ? 5f : Graded)).Added, 0);
        // Mud comes on top of the sand, never more of it than of what the river can carry in sand.
        Assert.InRange(all, gentle, 2f * gentle);
        Assert.InRange(gentle, 0.999f * Carries(Graded), 1.001f * Carries(Graded));
        Assert.Equal(gentle, cliffBelow);
    }

    [Theory]
    [InlineData(0.00005f)]
    [InlineData(0.0005f)]
    [InlineData(0.01f)]
    public void ARiverBringsWhatItWouldCarryHereOnTheSameSlope(float slope)
    {
        // One depth rule on both sides of the map's edge (bug hunt 2026-12-31): on gentle slopes the river upstream was taken to run deeper than
        // the same river on the map, so it arrived with a ninth of what it could carry and dug the rest out of its bed.
        GrainLoads g = Walk(Falling(60, _ => slope), graded: slope);
        Assert.InRange(SandAndGravel(g.Added, 0), 0.99f * g.DropCapacity[0], 1.01f * g.DropCapacity[0]);
    }

    [Fact]
    public void ARiverOnItsOwnSlopeTakesNothingFromItsBedAndIsNeverOverloaded()
    {
        GrainLoads g = Walk(Falling(60, _ => Graded));
        // Rounding of the level leaves a trace of room; without the law the bed supplied 4% of the load in every cell.
        Assert.True(g.SuppliedByBed < 0.01f * g.SuppliedByEntry, $"bed {g.SuppliedByBed} of an entry load {g.SuppliedByEntry}");
    }

    [Fact]
    public void WithTheThresholdOfMotionOnAsInTheGameARiverOnItsOwnSlopeStillEntersLoadedAndLeavesItsBedAlone()
    {
        GrainLoads g = Walk(Falling(60, _ => Graded), threshold: true);
        // The threshold keeps back only the sizes the flow cannot move, so the river enters with some of the graded load, never more.
        Assert.InRange(SandAndGravel(g.Added, 0), 0.5f * Carries(Graded), 1.0001f * Carries(Graded));
        Assert.True(g.SuppliedByBed < 0.04f * g.SuppliedByEntry, $"bed {g.SuppliedByBed} of an entry load {g.SuppliedByEntry}");
        Assert.Equal(g.SuppliedByEntry, Walk(Falling(60, i => i == 40 ? 5f : Graded), threshold: true).SuppliedByEntry);
    }

    [Fact]
    public void TheSlopeARiverIsLoadedOnIsThatOfTheWidthItsWaterDraws()
    {
        foreach ((double bank, double grain) in new[] { (0.0, 0.0), (10.0, 0.005), (10.0, 0.03) })
        {
            var g = new ChannelGeometry(0.04f, 1f, 30000, 30, 8, bankStress: bank, bedGrain: grain);
            foreach (float q in new[] { 100f, 5000f, 200000f })
                Assert.Equal(1f, g.GradedSlopeOfMapWidth(g.MapWidth(q)) / g.GradedSlope(q), bank > 0 ? 3 : 7);
        }
    }

    [Fact]
    public void TheTrenchOfAMovedBendRisesFromTheWaterLineItIsGiven()
    {
        Assert.Equal(12f, MeanderGrowth.TrenchLevel(12f, 0f));
        for (float across = 0f; across <= 1f; across += 0.1f)
            Assert.True(MeanderGrowth.TrenchLevel(12f, across) >= 12f);
    }

    [Fact]
    public void AHungryRiverTakesUpSedimentTowardItsCapacityAndNoFurther()
    {
        const float steep = 4f * Graded;
        GrainLoads g = Walk(Falling(400, _ => steep));
        Assert.True(g.SuppliedByBed > 0f);
        float carried = SandAndGravel(g.Onward, 390), capacity = Carries(steep);
        Assert.InRange(carried, 0.9f * capacity, 1.001f * capacity);
    }

    [Fact]
    public void AStreamFullOfGravelLiftsFinerGrainsWhereItDropsGravelAndCarriesNoMoreForIt()
    {
        // Steep, then gentle: the load of the steep reach fills the gentle one, whose bed is finer.
        GrainLoads g = Walk(Falling(80, i => i <= 20 ? 0.1f : 0.02f), graded: 0.1f);
        float swapped = 0f;
        for (int c = 24; c < 79; c++)
        {
            float arrived = 0f, left = 0f, dropped = 0f;
            for (int k = 0; k < g.Count; k++)
            {
                arrived += g.DropLoad[k][c] - g.Added[k][c];
                left += g.Onward[k][c];
                dropped += g.Deposit[k][c];
            }
            if (arrived < g.DropCapacity[c])
                continue;
            Assert.True(left <= arrived * 1.0001f, $"cell {c}: {arrived} came in and {left} went on");
            Assert.True(g.Added[0][c] <= g.Added[1][c] + g.Added[2][c], $"cell {c}: gravel lifted {g.Added[0][c]}");
            swapped += g.Added[1][c] + g.Added[2][c];
        }
        Assert.True(swapped > 0f);
    }

    [Fact]
    public void AStreamFullOfSandOnASteepBedLiftsGravelAndCarriesNoMoreForIt()
    {
        // The exchange works both ways (owner 2026-12-28): far more sand than the flow can carry comes onto a steep bed of gravel.
        GrainLoads g = Walk(Falling(40, i => i <= 1 ? 0.005f : 0.1f), graded: 0.4f, entryGrade: 20f);
        float gravel = 0f;
        for (int c = 2; c < 39; c++)
        {
            float arrived = 0f, left = 0f;
            for (int k = 0; k < g.Count; k++)
            {
                arrived += g.DropLoad[k][c] - g.Added[k][c];
                left += g.Onward[k][c];
            }
            if (arrived < g.DropCapacity[c])
                continue;
            Assert.True(left <= arrived * 1.0001f, $"cell {c}: {arrived} came in and {left} went on");
            gravel += g.Added[0][c];
        }
        Assert.True(gravel > 0f);
    }

    [Theory]
    [InlineData(3f, 4f, 8f, 3f)]   // more settles than the flow would lift: it lifts what it wants
    [InlineData(3f, 4f, 2f, 1.5f)] // less settles: all sizes together lift that much
    [InlineData(3f, 4f, 0f, 0f)]   // nothing settles, nothing is exchanged
    [InlineData(0f, 0f, 2f, 0f)]
    public void TheBedGivesUpAtMostWhatSettles(float wanted, float all, float settling, float lifted) =>
        Assert.Equal(lifted, Principles.SedimentTransport.BedExchangeFloat(wanted, all, settling), 5);

    [Fact]
    public void AWorldRiverBringsTheSandItCouldCarryThroughTheTileItComesFrom()
    {
        // The map's ground is the same; only the country upstream differs (owner 2026-12-31).
        float[] ground = Falling(60, _ => Graded);
        float gentle = Walk(ground, from: new RiverSupply { Slope = 0.5f * Graded }).SuppliedByEntry; // no mud here; the hungry river also takes some from the bed
        float steep = SandAndGravel(Walk(ground, from: new RiverSupply { Slope = 4f * Graded }).Added, 0);
        Assert.True(gentle < 0.5f * steep, $"gentle {gentle}, steep {steep}");
        Assert.InRange(gentle, 0.999f * Carries(0.5f * Graded), 1.001f * Carries(0.5f * Graded));
        Assert.InRange(steep, 0.999f * Carries(4f * Graded), 1.001f * Carries(4f * Graded));
        // Where the world map gives the river no fall it is loaded on its own slope.
        float own = SandAndGravel(Walk(ground).Added, 0);
        Assert.InRange(SandAndGravel(Walk(ground, from: new RiverSupply()).Added, 0), 0.9999f * own, 1.0001f * own);
    }

    [Fact]
    public void ARiverFromSteeperCountryLaysWhatThisMapsSlopeCannotCarry()
    {
        GrainLoads g = Walk(Falling(400, _ => Graded), from: new RiverSupply { Slope = 4f * Graded });
        float laid = Enumerable.Range(0, 400).Sum(c => g.Deposit[0][c] + g.Deposit[1][c]);
        Assert.InRange(laid, 0.9f * (Carries(4f * Graded) - Carries(Graded)), 1.01f * (Carries(4f * Graded) - Carries(Graded)));
    }

    [Fact]
    public void MudAndGrainSizesComeFromTheLandUpstream()
    {
        float[] ground = Falling(60, _ => Graded);
        GrainLoads plain = Walk(ground, from: new RiverSupply { Slope = Graded, LandSlope = 0.01f, Rock = 0.5f, MudShare = 1e-4f });
        GrainLoads hills = Walk(ground, from: new RiverSupply { Slope = Graded, LandSlope = 0.15f, Rock = 0.5f, MudShare = 3e-4f });
        // The entry alone: the bed also gives up a little mud for the gravel the hills' river drops at once.
        float unit = River * 1e-4f * 165f;
        Assert.InRange(hills.SuppliedByEntry - plain.SuppliedByEntry, 1.98f * unit, 2.02f * unit);
        Assert.InRange(plain.Added[2][0], 0.99f * unit, 1.01f * unit); // 1.65 / 0.01 units a volume
        Assert.True(hills.Added[0][0] > plain.Added[0][0], "steep land gives more gravel");
        Assert.InRange(SandAndGravel(hills.Added, 0), 0.99f * SandAndGravel(plain.Added, 0), 1.01f * SandAndGravel(plain.Added, 0));
    }

    [Fact]
    public void TheCatchmentLawGivesTheMississippiItsLoadBeforeTheDams()
    {
        // About 490 km3 a year from 3.3 million km2 rising 4 km, at 13 C: about 400 million tonnes a year (from memory). This is what settles
        // that Q is in km3 a year: in m3 / s the law would give three times as much.
        double tonnes = Principles.SedimentTransport.CatchmentSedimentLoad(490, 3.3e6, 4, 13, 1) * 365.25 * 86400 / 1000;
        Assert.InRange(tonnes, 3e8, 5e8);
        Assert.InRange(Principles.SedimentTransport.ShareOfWater(tonnes * 1000 / (365.25 * 86400), 490) * 2650e3, 600, 1100); // mg / l
    }

    [Fact]
    public void ColdLandCountsAsTwoDegreesAndDryLandGivesNothing()
    {
        Assert.Equal(Principles.SedimentTransport.CatchmentSedimentLoad(1, 1000, 1, 2, 1), Principles.SedimentTransport.CatchmentSedimentLoad(1, 1000, 1, -20, 1));
        Assert.Equal(0, Principles.SedimentTransport.CatchmentSedimentLoad(0, 1000, 1, 10, 1));
        Assert.Equal(0, Principles.SedimentTransport.ShareOfWater(5, 0));
    }

    [Fact]
    public void ACatchmentIsEveryTileThatDrainsToItsOutletButNotTheMapsOwn()
    {
        // 0 -> 1 -> 2 -> 3 (the map) and 4 -> 1; 5 drains elsewhere; 6 -> 3 -> 2 would run through the map; 7 and 8 drain in a circle.
        int[] downstream = { 1, 2, 3, -1, 1, -1, 3, 8, 7 };
        Assert.Equal(new[] { 0, 1, 2, 4 }, RiverSupply.Catchment(downstream, 2, 3).OrderBy(i => i));
        downstream[3] = 2;
        Assert.Equal(new[] { 0, 1, 2, 4 }, RiverSupply.Catchment(downstream, 2, 3).OrderBy(i => i));
        Assert.Equal(new[] { 7, 8 }, RiverSupply.Catchment(downstream, 7, 3).OrderBy(i => i));
    }

    [Fact]
    public void ALakeOnTheWayPassesItsLandsWaterOn()
    {
        // 0 -> 1 (the lake's deepest tile, drains nowhere); 2, the lake's exit, slopes into it; the lake spills to 3. 4 is a lake with no way out.
        int[] downstream = { 1, -1, 1, -1, -1 }, lake = { -1, 7, 7, -1, 9 };
        int[] joined = RiverSupply.ThroughLakes(downstream, lake, new Dictionary<int, int> { [7] = 3 });
        Assert.Equal(new[] { 1, 3, 1, -1, -1 }, joined);
        Assert.Equal(new[] { 0, 1, 2, 3 }, RiverSupply.Catchment(joined, 3, -1).OrderBy(i => i));
    }

    [Theory]
    [InlineData(60f, 2f, 0.001f)] // the land falls
    [InlineData(2f, 2f, 0f)]      // only the least fall every river is given
    [InlineData(-30f, 0f, 0f)]    // the world's heights run uphill
    public void ARiversFallUpstreamCountsOnlyWhereTheLandGivesIt(float fall, float least, float slope) =>
        Assert.Equal(slope, RiverSupply.SlopeOf(fall, least, 60000f), 7);

    [Fact]
    public void WaterEnteringWithoutASlopeToLoadItOnIsRefused() =>
        Assert.Throws<ArgumentNullException>(() =>
        {
            var p = new SedimentSettings();
            var cells = new List<int> { 0, 1 };
            int[] receiver = { 1, -1 };
            float[] q = { 1f, 1f }, level = { 1f, 0f }, depth = { 1f, 1f };
            Sediment.Deposits(cells, receiver, q, 1f, level, new[] { 1f, 0f }, null, null, 2, p, out _, out _, out _, out _, out _, out _,
                grains: GrainLoads.Create(p, 0.035f, cells, receiver, null, null, q, level, depth, 2));
        });

    [Theory]
    [InlineData(0f, 10f, 1f)]
    [InlineData(5f, 10f, 0.5f)]
    [InlineData(10f, 10f, 0f)]
    [InlineData(25f, 10f, 0f)]
    [InlineData(0f, 0f, 0f)]
    public void SparePickupShareFallsFromOneToNoneAsTheLoadFillsTheCapacity(float load, float capacity, float share) =>
        Assert.Equal(share, Principles.SedimentTransport.SparePickupShareFloat(load, capacity));

    [Fact]
    public void ACatchmentKnowsHowFarUpstreamEachTileLies()
    {
        int[] downstream = { 1, 2, 3, -1, 1 };
        List<int> tiles = RiverSupply.Catchment(downstream, 3, -1, out List<int> steps);
        Assert.Equal(tiles.Count, steps.Count);
        Assert.Equal(new[] { 3, 2, 1, 3, 0 }, new[] { 0, 1, 2, 4, 3 }.Select(i => steps[tiles.IndexOf(i)]));
    }

    /// <summary>Issue 399, owner 2026-12-31: a river's gravel is coarser below steep, hard land and finer far from the hills.</summary>
    [Fact]
    public void RiverGravelIsCoarserBelowSteepHardLandAndFinerFarFromTheHills()
    {
        const double wear = 7e-6, tile = 30000;
        double From(double slope, double rock) => 0.1 * Principles.SedimentTransport.SupplyGrain(slope, 0.8, rock);
        (double, double, double) Land(double slope, double rock, int steps) => (From(slope, rock), slope, steps * tile);
        double plain = Principles.SedimentTransport.RiverGravel(new[] { Land(0.06, 0.5, 0) }, wear);
        Assert.Equal(From(0.06, 0.5), plain, 9);
        Assert.True(From(1.2, 0.9) > From(1.2, 0.35) && From(1.2, 0.5) > From(0.2, 0.5));
        double last = double.MaxValue;
        for (int steps = 1; steps <= 12; steps++)
        {
            // A river that leaves the mountains and crosses a plain that feeds it along the way.
            double here = Principles.SedimentTransport.RiverGravel(
                Enumerable.Range(0, steps).Select(k => Land(0.06, 0.5, k)).Append(Land(1.2, 0.5, steps)), wear);
            if (steps <= 6)
                Assert.True(here < 0.9 * last);
            else if (steps > 8)
                Assert.InRange(here / last, 0.99, 1.01);
            last = here;
        }
        // Resupplied all along, it does not wear away: it settles a little below the size the plain itself supplies (Sklar and others 2006).
        Assert.InRange(last / plain, 0.8, 0.85);
        Assert.Equal(0, Principles.SedimentTransport.RiverGravel(Array.Empty<(double, double, double)>(), wear));
    }
}
