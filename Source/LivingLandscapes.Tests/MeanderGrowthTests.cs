using System;
using System.Collections.Generic;
using System.Linq;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

public class MeanderGrowthTests
{
    /// <summary>A straight line along x, 120 cells long, 5 cells wide, with a small sideways seed of the bend length rivers that wide have (11 widths).</summary>
    private static List<MeanderGrowth.Node> Line(float seed, float erodibility = 1f, float room = 30f)
    {
        double wavelength = Principles.ChannelPlanform.MeanderWavelength(5.0);
        float memory = (float)Principles.ChannelPlanform.AdaptationLength(wavelength, 0.0, 2.89);
        var line = new List<MeanderGrowth.Node>();
        for (int i = 0; i <= 120; i++)
        {
            float toEnd = Math.Min(i, 120 - i);
            line.Add(new MeanderGrowth.Node
            {
                X = i, Z = 50f + seed * (float)Math.Sin(i * 2.0 * Math.PI / wavelength) * Math.Min(1f, toEnd / 20f), Width = 5f, Speed = 1f, Erodibility = erodibility,
                Memory = memory, Free = Math.Min(1f, toEnd / 20f), Room = room, AxisX = i, AxisZ = 50f, Index = i,
            });
        }
        return line;
    }

    [Fact]
    public void AStraightChannelStaysStraight()
    {
        var result = MeanderGrowth.Grow(Line(0f), new MeanderGrowth.Settings { MaxSteps = 300 });
        Assert.InRange(result.Sinuosity, 1f, 1.001f);
    }

    [Fact]
    public void ASeededChannelWindsAsItAges()
    {
        var result = MeanderGrowth.Grow(Line(0.8f), new MeanderGrowth.Settings { AgeInWidths = 90f, RiverGoesOnUpstream = true });
        Assert.True(result.ReachedAge, $"stopped at {result.Sinuosity} after {result.Steps} steps");
        Assert.InRange(result.Sinuosity, 1.3f, 2.2f); // 1.87 on 2026-12-30: bends grow for the age alone, no longer to an asked winding
        Assert.All(result.Line, n => Assert.False(float.IsNaN(n.X) || float.IsNaN(n.Z)));
    }

    [Fact]
    public void TheEndsStayWhereTheyAre()
    {
        var result = MeanderGrowth.Grow(Line(0.8f), new MeanderGrowth.Settings { AgeInWidths = 90f, RiverGoesOnUpstream = true });
        Assert.Equal(0f, result.Line.First().X, 3);
        Assert.Equal(50f, result.Line.First().Z, 3);
        Assert.Equal(120f, result.Line.Last().X, 3);
        Assert.Equal(50f, result.Line.Last().Z, 3);
    }

    [Fact]
    public void RockBanksDoNotMove()
    {
        var result = MeanderGrowth.Grow(Line(0.8f, erodibility: 0f), new MeanderGrowth.Settings { MaxSteps = 200 });
        Assert.False(result.ReachedAge);
        Assert.InRange(result.Sinuosity, 1f, 1.1f);
    }

    [Fact]
    public void TheValleyWallStopsTheBends()
    {
        var result = MeanderGrowth.Grow(Line(0.8f, room: 4f), new MeanderGrowth.Settings { MaxSteps = 1500 });
        Assert.All(result.Line, n => Assert.True(Math.Abs(n.Z - n.AxisZ) <= 4.01f, $"{n.Z - n.AxisZ} off the axis"));
    }

    [Fact]
    public void ARiverKeepsOffAHighBank_ButHighBanksNeverStopIt()
    {
        // 1 m of water; the land north of the river stands 9 m higher, so its bank holds ten times the ground per metre.
        Assert.Equal(0.1, Principles.BankStress.HighBankRetreat(1, 9), 9);
        Assert.Equal(1.0, Principles.BankStress.HighBankRetreat(1, -3), 9);
        List<MeanderGrowth.Node> line = Line(1.5f).Select(n => { n.Depth = 1f; return n; }).ToList();
        var result = MeanderGrowth.Grow(line, new MeanderGrowth.Settings { MaxSteps = 250 }, bankHeight: (_, _, z) => z > 52f ? 9f : 0f);
        float north = result.Line.Max(n => n.Z - 50f), south = result.Line.Max(n => 50f - n.Z);
        Assert.True(south > 1.5f * north, $"{north} toward the high bank, {south} toward the low one");
        // High ground on both sides from 5 cells off the axis (the bank is half a width, 2.5 cells, from the line): the bends still cut into it.
        float BankAfter(int steps) => 2.5f + MeanderGrowth.Grow(line, new MeanderGrowth.Settings { MaxSteps = steps, RiverGoesOnUpstream = true },
            bankHeight: (_, _, z) => Math.Abs(z - 50f) > 5f ? 9f : 0f).Line.Max(n => Math.Abs(n.Z - 50f));
        float early = BankAfter(500), late = BankAfter(3000);
        Assert.True(early > 5f && late > early + 0.5f, $"banks {early} then {late} from the axis: the high ground must keep giving way");
    }

    [Fact]
    public void BendsLast_OnlyWhereTheRiverGoesOnUpstream()
    {
        // Bends travel downstream. With a straight inflow they pass out and the river is straight again; with the same river above, new ones come in.
        float Winding(bool goesOn) => MeanderGrowth.Grow(Line(1.5f, room: 1000f), new MeanderGrowth.Settings { MaxSteps = 2000, RiverGoesOnUpstream = goesOn }).Sinuosity;
        float without = Winding(false), with = Winding(true);
        Assert.True(without < 1.1f && with > 1.5f, $"{without} with a straight inflow, {with} with the river going on");
    }

    [Fact]
    public void ARiverGrowsForItsAge_AndNoLonger()
    {
        var young = MeanderGrowth.Grow(Line(1.5f), new MeanderGrowth.Settings { AgeInWidths = 5f, RiverGoesOnUpstream = true });
        var old = MeanderGrowth.Grow(Line(1.5f), new MeanderGrowth.Settings { AgeInWidths = 25f, RiverGoesOnUpstream = true });
        Assert.InRange(young.AgeInWidths, 5f, 7f);
        Assert.True(old.Steps > young.Steps && old.Sinuosity > young.Sinuosity, $"{young.Sinuosity} then {old.Sinuosity}");
        // 100 m wide, 1.2 m/s, E 2e-7, 11,700 years: about 890 widths of ground.
        Assert.InRange(Principles.ChannelPlanform.AgeInWidths(2e-7, 1.2, 11700, 100), 880, 890);
        Assert.Equal(60.0, Principles.ChannelPlanform.SettledAgeInWidths(100, 100), 9);
    }

    [Fact]
    public void BendsMoveTowardTheirOuterBank()
    {
        // A train of natural-length bends: at each apex the line curves back toward the axis, so the outer bank is the far one and
        // the bend grows. The apex also moves downstream (the flow's memory), so the largest offset is looked for over a whole bend.
        var line = Line(3f);
        float before = line.Where(n => n.X > 40 && n.X < 95).Max(n => Math.Abs(n.Z - 50f));
        var result = MeanderGrowth.Grow(line, new MeanderGrowth.Settings { MaxSteps = 40 });
        float after = result.Line.Where(n => n.X > 40 && n.X < 95).Max(n => Math.Abs(n.Z - 50f));
        Assert.True(after > before, $"the bends went from {before} to {after}");
    }

    [Theory]
    [InlineData(4f)]
    [InlineData(7.5f)]
    public void BendsGrowAtTheirOwnLength_ShortWigglesDieOut(float width)
    {
        double wavelength = Principles.ChannelPlanform.MeanderWavelength(width);
        float memory = (float)Principles.ChannelPlanform.AdaptationLength(wavelength, 0.05, 2.89);
        float Growth(double waveLength)
        {
            var line = new List<MeanderGrowth.Node>();
            for (int i = 0; i <= 600; i++)
            {
                line.Add(new MeanderGrowth.Node
                {
                    X = i, Z = 300f + 0.5f * (float)Math.Sin(2.0 * Math.PI * i / waveLength), Width = width, Speed = 1f, Erodibility = 1f, Memory = memory,
                    FroudeSquared = 0.05f, Free = Math.Min(1f, Math.Min(i, 600 - i) / 40f), Room = 100f, AxisX = i, AxisZ = 300f,
                });
            }
            var grown = MeanderGrowth.Grow(line, new MeanderGrowth.Settings { MaxSteps = 12, StepCells = 0.02f, StepWidths = 0f });
            return grown.Line.Where(n => n.X > 250 && n.X < 400).Max(n => Math.Abs(n.Z - 300f)) - 0.5f;
        }
        Assert.True(Growth(wavelength) > 0f, "a bend of the natural length does not grow");
        Assert.True(Growth(wavelength / 3.0) < 0f, "a wiggle a third as long does not die out");
    }

    [Fact]
    public void AdaptationLength_MakesTheAskedWavelengthGrowFastest()
    {
        const double f2 = 0.2, a = 2.89, wavelength = 80.0;
        double l = Principles.ChannelPlanform.AdaptationLength(wavelength, f2, a);
        // Growth of a small sine of wave number K, from the steady response of BendExcessGradient.
        double Rate(double lambda)
        {
            double k = 2.0 * Math.PI / lambda, s = (f2 + a) / (2.0 * l);
            return k * k * (s / l - k * k) / (k * k + 1.0 / (l * l));
        }
        Assert.True(Rate(wavelength) > Rate(wavelength * 0.95) && Rate(wavelength) > Rate(wavelength * 1.05));
    }

    [Theory]
    [InlineData(4f)]
    [InlineData(10f)]
    [InlineData(41f)]
    public void BendSpacing_WithoutACeilingIsTheNaturalNumberOfWidths(float width)
    {
        var settings = new MeanderGrowth.Settings();
        Assert.Equal(Principles.ChannelPlanform.MeanderWavelength(width), settings.BendSpacing(width));
    }

    /// <summary>
    /// The ceiling on lengths that follow river width (issue 391): a creek and a river keep the natural spacing, a large and a
    /// huge river as drawn at 1 : 120 (21 and 41 cells) stop at the ceiling.
    /// </summary>
    [Theory]
    [InlineData(4f, 44f)]
    [InlineData(10f, 110f)]
    [InlineData(21f, 150f)]
    [InlineData(41f, 150f)]
    public void BendSpacing_StopsAtTheCeiling(float width, double expected)
    {
        var settings = new MeanderGrowth.Settings { LongestFollowingLength = 150f };
        Assert.Equal(expected, settings.BendSpacing(width), 3);
    }

    [Fact]
    public void BendSpacing_IsNeverShorterForAWiderChannel()
    {
        var settings = new MeanderGrowth.Settings { LongestFollowingLength = 150f };
        double last = 0;
        for (float width = 1f; width <= 60f; width += 0.5f)
        {
            double spacing = settings.BendSpacing(width);
            Assert.True(spacing >= last, $"a channel {width} cells wide has bends {spacing} apart, a narrower one {last}");
            last = spacing;
        }
    }

    [Fact]
    public void BendSpacing_TheCeilingTravelsWithACopyOfTheSettings()
    {
        var settings = new MeanderGrowth.Settings { LongestFollowingLength = 150f };
        Assert.Equal(150.0, settings.Copy().BendSpacing(41f), 3);
    }
}
