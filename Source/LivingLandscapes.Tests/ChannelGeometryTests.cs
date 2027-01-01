using LivingLandscapes.Geology;
using LivingLandscapes.Principles;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// A river at the landscape scale (issue 388, owner 2026-12-24): it keeps its real depth, speed and bed slope, and only its
/// width is shortened. So the same real river has the same depth and the same bed slope at every setting of the scale, and
/// the width it is drawn is the only thing that changes.
/// </summary>
public class ChannelGeometryTests
{
    private const float K = 0.04f;
    private const double Tile = 30000, TrueScale = 8;
    private static readonly double[] Ratios = { 1, 10, 30, 60, 120 };

    /// <summary>The geometry at the scale 1 : ratio.</summary>
    private static ChannelGeometry At(double ratio) => new ChannelGeometry(K, 1f, Tile, ratio, TrueScale);

    /// <summary>Every scale with rivers sized by their flow alone, and as in the game: held by soil banks (5 mm gravel) or by their gravel bed (30 mm).</summary>
    public static TheoryData<double, double, double> EveryLaw()
    {
        var all = new TheoryData<double, double, double>();
        foreach (double ratio in Ratios)
        {
            all.Add(ratio, 0, 0);
            all.Add(ratio, 10, 0.005);
            all.Add(ratio, 10, 0.03);
        }
        return all;
    }

    private static ChannelGeometry At(double ratio, double bank, double grain) => new ChannelGeometry(K, 1f, Tile, ratio, TrueScale, bankStress: bank, bedGrain: grain);

    /// <summary>Issue 391: however a river divides, the widths its arms are drawn stand for all its water, and two equal rivers joining for twice theirs.</summary>
    [Theory]
    [MemberData(nameof(EveryLaw))]
    public void ArmsCarryAllTheWaterOfTheirRiver_WhateverHoldsIt(double ratio, double bank, double grain)
    {
        ChannelGeometry g = At(ratio, bank, grain);
        foreach (float flow in new[] { 4f, 120f, 3000f })
        {
            float river = flow * g.ModelDischargePerCubicMetre;
            foreach (float share in new[] { 0.5f, 0.3f, 0.05f })
                Assert.Equal(river, g.DischargeOfMapWidth(g.MapWidth(river * share)) + g.DischargeOfMapWidth(g.MapWidth(river * (1f - share))), river * 2e-3f);
            Assert.Equal(2f * river, g.DischargeOfMapWidth(g.MapWidth(2f * river)), river * 4e-3f);
        }
    }

    /// <summary>What a cell of the drawn width carries is what a metre of the real river does, never more than all its water.</summary>
    [Theory]
    [MemberData(nameof(EveryLaw))]
    public void ACellOfWidthCarriesWhatAMetreOfTheRiverDoes_WhateverHoldsIt(double ratio, double bank, double grain)
    {
        ChannelGeometry g = At(ratio, bank, grain);
        for (float q = 1000f; q < 2e8f; q *= 1.5f)
        {
            Assert.Equal(1f, g.RealWater(q) / g.MapWidth(q) / (q / g.RealWidth(q)), 2e-3f);
            Assert.InRange(g.RealWater(q), 0f, q * 1.0001f);
        }
    }

    /// <summary>More water never makes a river shallower, narrower or steeper.</summary>
    [Theory]
    [MemberData(nameof(EveryLaw))]
    public void MoreWaterMakesARiverDeeperAndWiderAndNoSteeper_WhateverHoldsIt(double ratio, double bank, double grain)
    {
        ChannelGeometry g = At(ratio, bank, grain);
        for (float q = 100f; q < 2e8f; q *= 1.5f)
        {
            Assert.True(g.Depth(1.5f * q) > g.Depth(q) && g.RealWidth(1.5f * q) > g.RealWidth(q) && g.MapWidth(1.5f * q) > g.MapWidth(q), $"at discharge {q}");
            Assert.True(g.GradedSlope(1.5f * q) <= g.GradedSlope(q) * 1.0001f, $"steeper at discharge {q}");
        }
    }

    /// <summary>
    /// The strength of a river's banks (issue 390, owner 2026-12-31: "by local ground"): soil where they are soil, the river's own sand and mud or
    /// gravel where it has laid them, half and half where a deposit reaches halfway down; hard rock is counted apart.
    /// </summary>
    [Fact]
    public void BanksAreAsStrongAsTheGroundTheyAreMadeOf()
    {
        const int size = 21, middle = 10 * size + 10;
        var banks = new BankStrengthSettings();
        float gravel = At(120, 10, 0.03).GravelStress;
        Assert.True(gravel > banks.soil);
        var classes = new System.Collections.Generic.List<GrainClass> { new GrainClass { name = "sand", index = 0.5f }, new GrainClass { name = "gravel", index = 1f } };
        // The ground beside the river stands at the water's level, 1 m above its bed.
        float Strength(float laid, float grain, bool rock, out float rockShare)
        {
            float[] ground = new float[size * size], loose = new float[size * size], thick = new float[size * size], grains = new float[size * size];
            var hard = new bool[size * size];
            for (int i = 0; i < ground.Length; i++)
            {
                thick[i] = laid;
                grains[i] = laid * grain;
                hard[i] = rock;
            }
            rockShare = banks.RockShare(ground, 0f, 1f, middle, new UnityEngine.Vector2(0f, 1f), 5f, hard, loose, thick, grains, classes, gravel, size, size, out float strength);
            return strength;
        }
        Assert.Equal(banks.soil, Strength(0f, 0f, false, out float share), 4);
        Assert.Equal(0f, share);
        Assert.Equal(banks.sandAndMud, Strength(5f, 0.5f, false, out _), 4);
        Assert.Equal(gravel, Strength(5f, 1f, false, out _), 3);
        Assert.Equal(0.5f * (banks.sandAndMud + banks.soil), Strength(0.5f, 0.5f, false, out _), 3);
        Strength(0f, 0f, true, out float allRock);
        Assert.Equal(1f, allRock, 4);
    }

    /// <summary>The width (cells) a real river of this width is drawn at the scale 1 : ratio.</summary>
    private static float Drawn(double realWidth, double ratio) => (float)LandscapeScale.MapLength(realWidth, Tile, ratio, TrueScale);

    [Theory]
    [InlineData(4, 0.19)]
    [InlineData(15, 0.42)]
    [InlineData(80, 1.145)]
    [InlineData(400, 3.01)]
    public void ARiverHasItsRealDepthAtEveryScale(double realWidth, double realDepth)
    {
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = At(ratio);
            float drawn = Drawn(realWidth, ratio);
            Assert.Equal(realDepth, g.DepthOfMapWidth(drawn), 0.005);
            // The same through the water that draws the channel that wide.
            Assert.Equal(realDepth, g.Depth(g.DischargeOfMapWidth(drawn)), 0.005);
        }
    }

    [Theory]
    [InlineData(15)]
    [InlineData(80)]
    [InlineData(400)]
    public void ARiversBedSlopeDoesNotChangeWithTheScale(double realWidth)
    {
        const double n = FlowResistance.DefaultManningN, c = HydraulicGeometry.RealDepthCoefficient;
        float real = FlowResistance.GradedSlopeForWidthFloat((float)realWidth, n);
        // With an exponent above 0.3 the slope depends on the river's width, so a wrongly read real width would show.
        float real39 = FlowResistance.GradedSlopeForWidthFloat((float)realWidth, n, c, 0.39);
        Assert.NotEqual(real, real39);
        foreach (double ratio in Ratios)
        {
            Assert.Equal(real, At(ratio).GradedSlopeOfMapWidth(Drawn(realWidth, ratio)), real * 1e-3f);
            var g39 = new ChannelGeometry(K, 1f, Tile, ratio, TrueScale, c, 0.39);
            Assert.Equal(real39, g39.GradedSlopeOfMapWidth(Drawn(realWidth, ratio)), real39 * 2e-3f);
        }
    }

    [Theory]
    [InlineData(4, 4.0)]
    [InlineData(15, 10.4)]
    [InlineData(80, 21.0)]
    [InlineData(400, 41.1)]
    public void ADrawnRiverStandsForTheRealRiverItWasDrawnFrom(float realWidth, float cells)
    {
        Assert.Equal(realWidth, At(120).RealWidthOfMapWidth(cells), realWidth * 0.02f);
    }

    [Fact]
    public void AStreamAtItsRealSizeIsDrawnByThePlainHydraulicGeometryToTheLastDigit()
    {
        // Up to the true-scale length nothing is shortened, and the width keeps the float arithmetic the terrain code always used (#262).
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = At(ratio);
            foreach (float q in new[] { 1f, 37f, 1500f, 2500f, 22500f, 39000f })
            {
                Assert.Equal(K * (float)HydraulicGeometry.Width(q, seepLoss: 0.0, widthPerSqrtDischarge: 1.0), g.MapWidth(q));
                Assert.Equal(g.MapWidth(q), g.RealWidth(q));
            }
        }
    }

    [Theory]
    [InlineData(15)]
    [InlineData(80)]
    [InlineData(400)]
    public void ARiverIsRoutedWithItsRealFlowAndDrawnShortened(double realWidth)
    {
        double flow = HydraulicGeometry.RealDischargeForWidth(realWidth);
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = At(ratio);
            float q = g.DischargeOfMapWidth(Drawn(realWidth, ratio));
            Assert.Equal(flow, q / g.ModelDischargePerCubicMetre, flow * 1e-3);
            Assert.Equal(realWidth, g.RealWidth(q), realWidth * 1e-3);
            Assert.Equal(Drawn(realWidth, ratio), g.MapWidth(q), Drawn(realWidth, ratio) * 1e-3);
        }
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(0.3)]
    [InlineData(0.05)]
    public void ArmsOfADividedRiverCarryAllItsWaterAtEveryScale(double share)
    {
        // Read back from the widths the arms are drawn, they carry what the river above them does (issue 391): two equal arms of a huge
        // river once carried two fifths of it, and two equal rivers joining made more than twice their water.
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = At(ratio);
            float river = g.DischargeOfMapWidth(Drawn(400, ratio));
            float a = g.MapWidth((float)(river * share)), b = g.MapWidth((float)(river * (1 - share)));
            Assert.Equal(river, g.DischargeOfMapWidth(a) + g.DischargeOfMapWidth(b), river * 1e-3f);
            Assert.Equal(2f * river, g.DischargeOfMapWidth(g.MapWidth(2f * river)), river * 2e-3f);
        }
    }

    [Fact]
    public void AStreamAtTrueScaleSizeIsItsOwnRealSize()
    {
        ChannelGeometry g = At(120);
        foreach (float cells in new[] { 1f, 2.5f, 4f, 8f })
        {
            Assert.Equal(cells, g.RealWidthOfMapWidth(cells), 4);
            Assert.Equal(HydraulicGeometry.RealDepthForWidth(cells, HydraulicGeometry.RealDepthCoefficient, HydraulicGeometry.RealDepthExponent), g.DepthOfMapWidth(cells), 4);
        }
    }

    [Fact]
    public void AtTrueScaleEveryChannelIsItsRealSize()
    {
        ChannelGeometry g = At(1);
        Assert.Equal(400f, g.RealWidthOfMapWidth(400f), 2);
        Assert.Equal(HydraulicGeometry.RealDepthForWidth(400, HydraulicGeometry.RealDepthCoefficient, HydraulicGeometry.RealDepthExponent), g.DepthOfMapWidth(400f), 3);
    }

    [Fact]
    public void DepthNeverFallsWhenWaterIsAdded()
    {
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = At(ratio);
            {
                float last = 0f;
                for (float q = 1f; q < 5e8f; q *= 1.5f)
                {
                    Assert.True(g.Depth(q) >= last, $"1:{ratio}: depth falls at discharge {q}");
                    last = g.Depth(q);
                }
            }
        }
    }

    [Fact]
    public void DepthHasNoStepWhereShorteningBegins()
    {
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = At(ratio);
            // At the true-scale length, where shortening begins.
            Assert.Equal(g.DepthOfMapWidth(7.99f), g.DepthOfMapWidth(8.01f), 2);
        }
    }

    [Fact]
    public void AWiderDrawnRiverIsDeeper_AndFallsAsTheDepthRelationSays()
    {
        foreach (double ratio in Ratios)
        {
            // The default depth relation (exponent 0.30): every river the same fall (issue 399). With 0.39: a wider river a gentler one.
            {
                var g = At(ratio);
                var steeper = new ChannelGeometry(K, 1f, Tile, ratio, TrueScale, HydraulicGeometry.RealDepthCoefficient, 0.39);
                // Below, at and beyond a huge river's drawn width.
                foreach ((float narrow, float wide) in new[] { (10f, 21f), (21f, Drawn(400, ratio)), (Drawn(400, ratio), Drawn(400, ratio) * 1.5f) })
                {
                    if (wide <= narrow)
                        continue;
                    Assert.True(g.DepthOfMapWidth(wide) > g.DepthOfMapWidth(narrow), $"1:{ratio}: {wide} cells is not deeper than {narrow}");
                    Assert.Equal(g.GradedSlopeOfMapWidth(narrow), g.GradedSlopeOfMapWidth(wide), g.GradedSlopeOfMapWidth(narrow) * 1e-4f);
                    Assert.True(steeper.DepthOfMapWidth(wide) > steeper.DepthOfMapWidth(narrow));
                    Assert.True(steeper.GradedSlopeOfMapWidth(wide) < steeper.GradedSlopeOfMapWidth(narrow));
                }
            }
        }
    }

    [Fact]
    public void TheModelsWaterUnitFollowsTheWidthSetting()
    {
        // 0.04 cells per sqrt(model unit) against 7.2 m per sqrt(m^3 / s): (7.2 / 0.04)^2 = 32,400, exactly, and it moves with the setting.
        Assert.Equal(32400f, At(120).ModelDischargePerCubicMetre);
        Assert.Equal(32400f, ChannelGeometry.TrueScale(K).ModelDischargePerCubicMetre);
        Assert.Equal(new SedimentSettings().dischargePerCubicMetre, At(120).ModelDischargePerCubicMetre);
        Assert.Equal(8100f, new ChannelGeometry(0.08f, 1f, Tile, 120, TrueScale).ModelDischargePerCubicMetre);
    }

    [Fact]
    public void TheDepthRelationIsTheMapsOwn()
    {
        // The coefficient and exponent come from the map's tuning (XML), not from a number in the code.
        var g = new ChannelGeometry(K, 1f, Tile, 120, TrueScale, depthCoefficient: 0.5, depthExponent: 0.4);
        Assert.Equal((float)HydraulicGeometry.RealDepthForWidth(6, 0.5, 0.4), g.DepthOfMapWidth(6f));
        Assert.Equal((float)FlowResistance.GradedSlopeForWidth(6, 0.035, 0.5, 0.4), g.GradedSlopeOfMapWidth(6f));
        // Without one, the default relation of the principles file.
        Assert.Equal((float)HydraulicGeometry.RealDepthForWidth(6, HydraulicGeometry.RealDepthCoefficient, HydraulicGeometry.RealDepthExponent), At(120).DepthOfMapWidth(6f));
    }

    [Theory]
    [InlineData(80)]
    [InlineData(400)]
    public void TwiceTheWaterMakesTheRealRiverHalfAgainAsWide(double realWidth)
    {
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = At(ratio);
            float q = g.DischargeOfMapWidth(Drawn(realWidth, ratio));
            Assert.Equal(realWidth * System.Math.Sqrt(2), g.RealWidth(2f * q), realWidth * 0.01);
            Assert.Equal(realWidth * System.Math.Sqrt(2), g.RealWidthOfMapWidth(g.MapWidth(2f * q)), realWidth * 0.01);
        }
    }

    [Theory]
    [InlineData(15)]
    [InlineData(80)]
    [InlineData(400)]
    public void EachCellOfARiversWidthCarriesTheRealRiversWaterAtEveryScale(double realWidth)
    {
        // What a metre of the real river carries, in the model's unit: its water over its width.
        float real = HydraulicGeometry.DischargeForWidthFloat((float)realWidth, K) / (float)realWidth;
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = At(ratio);
            float drawn = Drawn(realWidth, ratio), q = g.DischargeOfMapWidth(drawn);
            Assert.Equal(real, g.RealWater(q) / drawn, real * 2e-3f);
        }
    }

    [Fact]
    public void AChannelAtItsRealSizeCarriesItsOwnWater()
    {
        foreach (float q in new[] { 1f, 1500f, 22500f, 39000f })
        {
            Assert.Equal(q, At(120).RealWater(q));
        }
        // At true scale no river is shortened.
        Assert.Equal(1e8f, At(1).RealWater(1e8f));
    }

    [Fact]
    public void ARiverDrawnNarrowerThanItIsCarriesLessThroughItsDrawnWidth()
    {
        foreach (double ratio in Ratios)
        {
            ChannelGeometry g = At(ratio);
            for (float q = 1f; q < 5e7f; q *= 1.5f)
                Assert.InRange(g.RealWater(q), q * g.MapWidth(q) / g.RealWidth(q) * 0.999f, q * 1.0001f);
        }
        Assert.Equal(300f, LandscapeScale.WaterThroughDrawnWidthFloat(100f, 30f, 10f), 3);
        Assert.Equal(100f, LandscapeScale.WaterThroughDrawnWidthFloat(100f, 10f, 10f));
        Assert.Equal(100f, LandscapeScale.WaterThroughDrawnWidthFloat(100f, 30f, 0f));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(21)]
    [InlineData(41)]
    public void TheRealLengthOfADrawnLengthGivesThatDrawnLengthBack(double drawn)
    {
        foreach (double ratio in Ratios)
        {
            double real = LandscapeScale.RealLength(drawn, Tile, ratio, TrueScale);
            Assert.Equal(drawn, LandscapeScale.MapLength(real, Tile, ratio, TrueScale), 6);
        }
    }

    [Fact]
    public void WithoutAScaleEveryChannelIsItsRealSize()
    {
        ChannelGeometry g = ChannelGeometry.TrueScale(K);
        float q = HydraulicGeometry.DischargeForWidthFloat(30f, K);
        Assert.Equal(30f, g.MapWidth(q), 3);
        Assert.Equal(30f, g.RealWidth(q), 3);
        Assert.Equal(HydraulicGeometry.RealDepthForWidth(30, HydraulicGeometry.RealDepthCoefficient, HydraulicGeometry.RealDepthExponent), g.Depth(q), 3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(60)]
    [InlineData(120)]
    public void A_real_width_is_drawn_as_wide_as_the_map_width_it_was_read_from(double ratio)
    {
        ChannelGeometry g = At(ratio);
        {
            foreach (float cells in new[] { 0.5f, 3f, 8f, 15f, 21f, 41f, 60f })
                Assert.InRange(g.MapWidthOfRealWidth(g.RealWidthOfMapWidth(cells)) / cells, 0.9999f, 1.0001f);
        }
    }

    /// <summary>Issues 390, 399: with a gravel size and a bank strength given, size and flow invert each other, the banks stand at their limit and no water is lost.</summary>
    [Theory]
    [InlineData(0.3)]
    [InlineData(4)]
    [InlineData(120)]
    [InlineData(3000)]
    public void ByBanks_TheRiverCarriesItsFlow_WithItsBanksAtTheirLimit(double flow)
    {
        const double grain = 0.005, bank = 8; // fine gravel: the banks withstand more than the bed
        var g = new ChannelGeometry(K, 1f, Tile, 120, TrueScale, bankStress: bank, bedGrain: grain);
        float q = (float)(flow * g.ModelDischargePerCubicMetre), width = g.RealWidth(q), depth = g.Depth(q), slope = g.GradedSlope(q);
        Assert.Equal(1.2 * bank, 1000 * 9.81 * depth * slope, 3);
        Assert.InRange(width * depth * BankLimitedRiver.Speed(depth, slope, grain) / flow, 0.999, 1.001);
        Assert.InRange(g.FlowOfRealWidth(width) / flow, 0.999, 1.001);
        Assert.InRange(g.DischargeOfMapWidth(g.MapWidth(q)) / q, 0.999f, 1.001f);
        Assert.InRange(g.DepthOfMapWidth(g.MapWidthOfFlow((float)flow)) / depth, 0.999f, 1.001f);
    }

    /// <summary>Parker and others 2007, their slope for 30 mm gravel at 120 m^3 / s worked out by hand: Qd = 245,800, S = 0.101 Qd^-0.344.</summary>
    [Fact]
    public void ByBanks_TheSlopeIsParkers() =>
        Assert.Equal(0.00141, BankLimitedRiver.Slope(120, 0.03), 5);

    /// <summary>The width between banks of another strength is the width the law itself gives for that strength, and the same water runs deeper there by as much.</summary>
    [Theory]
    [InlineData(8)]
    [InlineData(27)]
    public void ByBanks_OtherBanks_GiveTheLawsOwnWidthAndDepth(double bank)
    {
        const double grain = 0.03;
        double soil = BankLimitedRiver.Width(120, grain, 10), ratio = BankLimitedRiver.WidthRatio(bank, 10), s = BankLimitedRiver.Slope(120, grain);
        Assert.Equal(1, soil * ratio / BankLimitedRiver.Width(120, grain, bank), 9);
        Assert.Equal(1, BankLimitedRiver.DepthAtWidth(BankLimitedRiver.Depth(s, 10), ratio) / BankLimitedRiver.Depth(s, bank), 9);
        Assert.Equal(1, BankLimitedRiver.WidthRatio(10, 10), 12);
    }

    /// <summary>
    /// Gravel holds the water up (issue 391): the resistance the measured width, depth and slope give together is 3.71 (H / D)^0.263 in friction
    /// speeds. Coarser gravel slows the same water, deep water is held up less, and depth and speed read back to the same flow.
    /// </summary>
    [Fact]
    public void ByBanks_GravelSlowsTheWater_MostWhereItIsShallow()
    {
        const double slope = 0.002;
        Assert.Equal(3.71 * System.Math.Pow(50, 0.263) * System.Math.Sqrt(9.80665 * 1.5 * slope), BankLimitedRiver.Speed(1.5, slope, 0.03), 2);
        Assert.True(BankLimitedRiver.Speed(1.5, slope, 0.06) < BankLimitedRiver.Speed(1.5, slope, 0.03));
        Assert.True(BankLimitedRiver.Roughness(8, 0.03) < BankLimitedRiver.Roughness(0.5, 0.03));
        foreach (double depth in new[] { 0.3, 1.5, 8 })
        {
            double speed = BankLimitedRiver.Speed(depth, slope, 0.03);
            Assert.Equal(1, FlowResistance.ManningSpeed(depth, slope, BankLimitedRiver.Roughness(depth, 0.03)) / speed, 6);
            Assert.Equal(1, BankLimitedRiver.DepthForFlowFloat((float)(depth * speed), (float)slope, 0.03) / depth, 5);
        }
    }

    /// <summary>Two rivers of 60 m^3 / s join into one of 120, whichever law gives the width (issue 391).</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void JoinedMapWidth_IsTheWidthOfTheSummedFlow(double bank)
    {
        var g = new ChannelGeometry(K, 1f, Tile, 120, TrueScale, bankStress: bank, bedGrain: 0.03);
        float arm = g.MapWidthOfFlow(60);
        Assert.InRange(g.JoinedMapWidth(new[] { arm, arm }) / g.MapWidthOfFlow(120), 0.999f, 1.001f);
        Assert.Equal(arm, g.JoinedMapWidth(new[] { arm }));
    }

    /// <summary>
    /// A river adjusts to the most resistant material lining it (Dunne and Jerolmack 2020): on coarse gravel it has the depth measured on gravel
    /// rivers (Parker and others 2007) and their width, B = 4.63 Q^0.4 / g^0.2 x Qd^0.0667; on fine gravel the banks decide.
    /// </summary>
    [Theory]
    [InlineData(4, 0.048, true)]
    [InlineData(120, 0.043, true)]
    [InlineData(3000, 0.035, true)]
    [InlineData(120, 0.005, false)]
    public void ByBanks_AGravelBedHoldsTheRiverWhereItWithstandsMoreThanTheBanks(double flow, double grain, bool bedDecides)
    {
        var g = new ChannelGeometry(K, 1f, Tile, 120, TrueScale, bankStress: 10, bedGrain: grain);
        float q = (float)(flow * g.ModelDischargePerCubicMetre);
        double measured = 0.382 * System.Math.Pow(flow, 0.4) / System.Math.Pow(9.80665, 0.2);
        double qd = flow / (System.Math.Sqrt(9.80665 * grain) * grain * grain), width = measured / 0.382 * 4.63 * System.Math.Pow(qd, 0.0667);
        if (bedDecides)
        {
            Assert.Equal(1, g.Depth(q) / measured, 3);
            Assert.Equal(1, g.RealWidth(q) / width, 3); // and so their speed
        }
        else
        {
            Assert.True(g.Depth(q) > measured);
            Assert.Equal(1.2 * 10, 1000 * 9.80665 * g.Depth(q) * g.GradedSlope(q), 2);
        }
        Assert.InRange(g.FlowOfRealWidth(g.RealWidth(q)) / flow, 0.999, 1.001);
    }

    /// <summary>A stream leaks through the bed it really has: the loss goes by its own width, not by the shortened width it is drawn at.</summary>
    [Theory]
    [MemberData(nameof(EveryLaw))]
    public void AStreamLeaksByItsOwnWidth_NotTheDrawnOne(double ratio, double bank, double grain)
    {
        ChannelGeometry g = At(ratio, bank, grain);
        float big = 3000f * g.ModelDischargePerCubicMetre;
        Assert.Equal(2f * g.OwnCells(big), g.BedLoss(2f, big), 1e-3f * g.OwnCells(big));
        if (ratio > 1)
            Assert.True(g.BedLoss(1f, big) > 1.5f * g.MapWidth(big));
        Assert.Equal(0f, g.BedLoss(1f, 0f));
    }
}
