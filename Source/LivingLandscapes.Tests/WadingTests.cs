using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using LivingLandscapes.Geology;
using LivingLandscapes.Principles;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// The wading rule (issue 389): water is deep when it is deeper than the depth limit, or when its depth times its speed passes
/// the flow limit. A river cell's speed is its river's own speed scaled to the cell's depth (owner, 2026-12-25). One depth
/// limit serves rivers, lakes, ponds and the sea.
/// </summary>
public class WadingTests
{
    // ---- the law -------------------------------------------------------------------------------------------------

    [Fact]
    public void TheLimitsAreThePublishedAdultValues()
    {
        Assert.Equal(1.2, Wading.AdultDepthLimit, 6);
        Assert.Equal(0.6, Wading.AdultFlowLimit, 6);
        var p = new WadingSettings();
        Assert.Equal(1.2f, p.depthLimit, 6);
        Assert.Equal(0.6f, p.flowLimit, 6);
    }

    [Theory]
    [InlineData(1.2, 0.0)]   // still water at the depth limit
    [InlineData(0.6, 1.0)]   // knee to thigh deep at a walking pace
    [InlineData(0.3, 2.0)]   // shin deep and fast
    [InlineData(1.2, 0.5)]   // both limits at once
    public void WaterAtEitherLimitIsTooDeep(double depth, double speed)
    {
        Assert.Equal(1.0, Wading.Hazard(depth, speed), 9);
    }

    [Theory]
    [InlineData(1.19, 0.0)]
    [InlineData(0.5, 1.0)]
    [InlineData(0.29, 2.0)]
    [InlineData(0.01, 0.0)]
    public void WaterUnderBothLimitsCanBeWaded(double depth, double speed)
    {
        double hazard = Wading.Hazard(depth, speed);
        Assert.InRange(hazard, 0.0, 0.9999);
    }

    [Fact]
    public void StillWaterIsJudgedByItsDepthAlone()
    {
        Assert.Equal(0.5, Wading.Hazard(0.6, 0), 9);
        Assert.Equal(1.5, Wading.Hazard(1.8, 0), 9);
        // Speed only ever adds: the same depth is never safer when the water runs.
        Assert.True(Wading.Hazard(0.6, 2.0) > Wading.Hazard(0.6, 0));
    }

    [Fact]
    public void DryGroundIsNoHazard()
    {
        Assert.Equal(0.0, Wading.Hazard(0, 3.0), 9);
        Assert.Equal(0.0, Wading.Hazard(-0.2, 3.0), 9);
    }

    [Fact]
    public void TheLimitsAreParameters()
    {
        // The working limit for trained people, 0.8, tried against 0.6 on the tuning page.
        Assert.Equal(0.75, Wading.Hazard(0.6, 1.0, 1.2, 0.8), 9);
        Assert.Equal(1.0, Wading.Hazard(1.0, 0, 1.0, 0.6), 9);
    }

    // ---- speed across a river's width ----------------------------------------------------------------------------

    [Fact]
    public void SpeedAtTheReferenceDepthIsTheReferenceSpeed()
    {
        Assert.Equal(1.3, FlowResistance.SpeedAtDepth(1.3, 0.9, 0.9), 9);
    }

    [Fact]
    public void SpeedFollowsManningsDepthPower()
    {
        // depth to the power 2/3: an eighth of the depth runs at a quarter of the speed.
        Assert.Equal(0.25, FlowResistance.SpeedAtDepth(1.0, 1.0, 0.125), 9);
        // The same as Manning's speeds at one slope and one roughness.
        double slope = 0.0018, n = FlowResistance.DefaultManningN;
        double middle = FlowResistance.ManningSpeed(1.1, slope, n), margin = FlowResistance.ManningSpeed(0.3, slope, n);
        Assert.Equal(margin, FlowResistance.SpeedAtDepth(middle, 1.1, 0.3), 9);
    }

    [Fact]
    public void SpeedNeverPassesTheCriticalSpeedOfItsDepth()
    {
        // 3 m/s at 1 m deep would scale to 12 m/s at 8 m; a surface wave there runs at sqrt(g x 8).
        Assert.Equal(FlowResistance.CriticalSpeed(8), FlowResistance.SpeedAtDepth(3.0, 1.0, 8.0), 9);
    }

    [Fact]
    public void NoWaterOrNoReferenceIsNoSpeed()
    {
        Assert.Equal(0.0, FlowResistance.SpeedAtDepth(1.0, 1.0, 0), 9);
        Assert.Equal(0.0, FlowResistance.SpeedAtDepth(0, 1.0, 0.5), 9);
        Assert.Equal(0.0, FlowResistance.SpeedAtDepth(1.0, 0, 0.5), 9);
    }

    // ---- the field on a map ----------------------------------------------------------------------------------------

    private const int SizeX = 9, SizeZ = 9;

    private static int At(int x, int z) => z * SizeX + x;

    /// <summary>A river three cells wide along the row <paramref name="z"/>: its middle row walked at the given speed and depth, its margins shallower.</summary>
    private static void River(float[] depth, float[] moving, float[] walkSpeed, float[] walkDepth, int z, float speed, float middleDepth, float marginDepth, bool walked = true)
    {
        for (int x = 0; x < SizeX; x++)
        {
            for (int dz = -1; dz <= 1; dz++)
            {
                depth[At(x, z + dz)] = dz == 0 ? middleDepth : marginDepth;
                moving[At(x, z + dz)] = 1f;
            }
            if (walked)
            {
                walkSpeed[At(x, z)] = speed;
                walkDepth[At(x, z)] = middleDepth;
            }
        }
    }

    [Fact]
    public void ARiverCellRunsAtItsRiversSpeedScaledToItsDepth()
    {
        float[] depth = new float[SizeX * SizeZ], moving = new float[SizeX * SizeZ], walkSpeed = new float[SizeX * SizeZ], walkDepth = new float[SizeX * SizeZ];
        River(depth, moving, walkSpeed, walkDepth, 4, speed: 1.2f, middleDepth: 1.0f, marginDepth: 0.125f);
        float[] speed = WadingField.Speeds(depth, moving, walkSpeed, walkDepth, SizeX, SizeZ, out int unreached);
        Assert.Equal(0, unreached);
        Assert.Equal(1.2f, speed[At(4, 4)], 5);
        Assert.Equal(0.3f, speed[At(4, 3)], 5);
        Assert.Equal(0.3f, speed[At(4, 5)], 5);
        Assert.Equal(0f, speed[At(4, 1)], 5); // dry ground
    }

    [Fact]
    public void ARiverNeverBorrowsAnotherRiversSpeedAcrossDryGround()
    {
        float[] depth = new float[SizeX * SizeZ], moving = new float[SizeX * SizeZ], walkSpeed = new float[SizeX * SizeZ], walkDepth = new float[SizeX * SizeZ];
        River(depth, moving, walkSpeed, walkDepth, 1, speed: 2.0f, middleDepth: 1.0f, marginDepth: 1.0f);
        River(depth, moving, walkSpeed, walkDepth, 7, speed: 0.5f, middleDepth: 1.0f, marginDepth: 1.0f);
        float[] speed = WadingField.Speeds(depth, moving, walkSpeed, walkDepth, SizeX, SizeZ, out int unreached);
        Assert.Equal(0, unreached);
        for (int x = 0; x < SizeX; x++)
        {
            Assert.Equal(2.0f, speed[At(x, 2)], 5);
            Assert.Equal(0.5f, speed[At(x, 6)], 5);
        }
    }

    [Fact]
    public void RunningWaterNoWalkedCellReachesIsCountedAndJudgedByDepthAlone()
    {
        float[] depth = new float[SizeX * SizeZ], moving = new float[SizeX * SizeZ], walkSpeed = new float[SizeX * SizeZ], walkDepth = new float[SizeX * SizeZ];
        River(depth, moving, walkSpeed, walkDepth, 1, speed: 2.0f, middleDepth: 1.0f, marginDepth: 1.0f);
        River(depth, moving, walkSpeed, walkDepth, 7, speed: 0f, middleDepth: 0.9f, marginDepth: 0.9f, walked: false);
        float[] speed = WadingField.Speeds(depth, moving, walkSpeed, walkDepth, SizeX, SizeZ, out int unreached);
        Assert.Equal(3 * SizeX, unreached);
        Assert.Equal(0f, speed[At(4, 7)], 5);
        float[] hazard = WadingField.Hazard(depth, speed, new WadingSettings());
        Assert.Equal(0.75f, hazard[At(4, 7)], 5);
    }

    [Fact]
    public void StillWaterHasNoSpeedEvenBesideARiver()
    {
        float[] depth = new float[SizeX * SizeZ], moving = new float[SizeX * SizeZ], walkSpeed = new float[SizeX * SizeZ], walkDepth = new float[SizeX * SizeZ];
        River(depth, moving, walkSpeed, walkDepth, 4, speed: 1.5f, middleDepth: 1.0f, marginDepth: 1.0f);
        // A still pool in the river's margin, and the walked cell under it.
        moving[At(4, 5)] = 0f;
        moving[At(4, 4)] = 0f;
        float[] speed = WadingField.Speeds(depth, moving, walkSpeed, walkDepth, SizeX, SizeZ, out _);
        Assert.Equal(0f, speed[At(4, 5)], 5);
        Assert.Equal(0f, speed[At(4, 4)], 5);
        Assert.Equal(1.5f, speed[At(5, 4)], 5);
    }

    [Fact]
    public void WithoutARiverWalkEveryRunningCellIsUnreached()
    {
        float[] depth = new float[SizeX * SizeZ], moving = new float[SizeX * SizeZ];
        depth[At(3, 3)] = 0.4f;
        moving[At(3, 3)] = 1f;
        float[] speed = WadingField.Speeds(depth, moving, null, null, SizeX, SizeZ, out int unreached);
        Assert.Equal(1, unreached);
        Assert.All(speed, v => Assert.Equal(0f, v));
    }

    [Fact]
    public void TheFieldIsOneAtTheLimitsOfTheSettings()
    {
        var p = new WadingSettings();
        float[] depth = { 0f, 1.2f, 0.6f, 0.5f, 1.19f };
        float[] speed = { 0f, 0f, 1.0f, 1.0f, 0f };
        float[] hazard = WadingField.Hazard(depth, speed, p);
        Assert.Equal(0f, hazard[0], 5);
        Assert.True(hazard[1] >= 1f, "still water at the depth limit is deep");
        Assert.True(hazard[2] >= 1f, "running water at the flow limit is deep");
        Assert.True(hazard[3] < 1f);
        Assert.True(hazard[4] < 1f);
    }

    // ---- the XML ---------------------------------------------------------------------------------------------------

    /// <summary>Both deep-water rules read the one wading field at 1, and no water rule keeps a depth mark of its own.</summary>
    [Fact]
    public void TheDeepWaterRulesReadTheWadingFieldAndNothingElseDecidesDepth()
    {
        var rules = XDocument.Load(RepoFile(Path.Combine("1.7", "Defs", "GroundRules", "GroundRules.xml"))).Descendants("rules").Single().Elements("li").ToList();
        XElement Rule(string label) => rules.Single(r => (string)r.Element("label") == label);
        float Min(XElement rule, string field) => float.Parse((string)rule.Element("conditions").Elements("li").Single(c => (string)c.Element("field") == field).Element("min"),
            CultureInfo.InvariantCulture);
        XElement still = Rule("deep water"), running = Rule("deep moving water");
        Assert.Equal(1f, Min(still, "Wading"), 6);
        Assert.Equal(1f, Min(running, "Wading"), 6);
        Assert.Equal("DeepWater", (string)still.Element("cover"));
        Assert.Equal("DeepMovingWater", (string)running.Element("cover"));
        // The still rule comes first and takes only still water; the running rule takes the rest.
        Assert.True(rules.IndexOf(still) < rules.IndexOf(running));
        Assert.Contains(still.Element("conditions").Elements("li"), c => (string)c.Element("field") == "LL_WaterFlow" && c.Element("max") != null);
        // The only depth marks left on the water rules are "there is water at all".
        foreach (string label in new[] { "deep water", "deep moving water", "stream", "shallow water" })
        {
            foreach (XElement c in Rule(label).Element("conditions").Elements("li").Where(c => (string)c.Element("field") == "LL_SurfaceWater"))
                Assert.True(float.Parse((string)c.Element("min"), CultureInfo.InvariantCulture) <= 0.011f, $"'{label}' keeps its own depth mark");
        }
    }

    [Fact]
    public void TheTuningXmlHoldsThePublishedLimits()
    {
        XElement wading = XDocument.Load(RepoFile(Path.Combine("1.7", "Defs", "EnvironmentLayerDefs", "EnvironmentLayers.xml"))).Descendants("wading").Single();
        Assert.Equal(Wading.AdultDepthLimit, double.Parse((string)wading.Element("depthLimit"), CultureInfo.InvariantCulture), 6);
        Assert.Equal(Wading.AdultFlowLimit, double.Parse((string)wading.Element("flowLimit"), CultureInfo.InvariantCulture), 6);
    }

    /// <summary>A file of the mod, found by walking up from the test binaries to the checkout root.</summary>
    private static string RepoFile(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
                return candidate;
        }
        throw new FileNotFoundException(relative);
    }
}
