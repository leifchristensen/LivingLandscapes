using System;
using System.Collections.Generic;
using System.Linq;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

public class MeanderGrowthTests
{
    /// <summary>A straight line along x, 120 cells long, 5 cells wide, with a small sideways seed in the middle.</summary>
    private static List<MeanderGrowth.Node> Line(float seed, float target, float erodibility = 1f, float room = 30f)
    {
        var line = new List<MeanderGrowth.Node>();
        for (int i = 0; i <= 120; i++)
        {
            float toEnd = Math.Min(i, 120 - i);
            line.Add(new MeanderGrowth.Node
            {
                X = i, Z = 50f + seed * (float)Math.Sin(i * 0.25) * Math.Min(1f, toEnd / 20f), Width = 5f, Speed = 1f, Erodibility = erodibility,
                Memory = 15f, Free = Math.Min(1f, toEnd / 20f), Room = room, AxisX = i, AxisZ = 50f, Index = i, Target = target,
            });
        }
        return line;
    }

    [Fact]
    public void AStraightChannelStaysStraight()
    {
        var result = MeanderGrowth.Grow(Line(0f, 1.5f), new MeanderGrowth.Settings { MaxSteps = 300 });
        Assert.InRange(result.Sinuosity, 1f, 1.001f);
    }

    [Fact]
    public void ASeededChannelWindsUntilItHasTheSinuosityAskedFor()
    {
        var result = MeanderGrowth.Grow(Line(0.8f, 1.3f), new MeanderGrowth.Settings());
        Assert.True(result.ReachedTarget, $"stopped at {result.Sinuosity} after {result.Steps} steps");
        Assert.InRange(result.Sinuosity, 1.3f, 1.6f);
        Assert.All(result.Line, n => Assert.False(float.IsNaN(n.X) || float.IsNaN(n.Z)));
    }

    [Fact]
    public void TheEndsStayWhereTheyAre()
    {
        var result = MeanderGrowth.Grow(Line(0.8f, 1.3f), new MeanderGrowth.Settings());
        Assert.Equal(0f, result.Line.First().X, 3);
        Assert.Equal(50f, result.Line.First().Z, 3);
        Assert.Equal(120f, result.Line.Last().X, 3);
        Assert.Equal(50f, result.Line.Last().Z, 3);
    }

    [Fact]
    public void RockBanksDoNotMove()
    {
        var result = MeanderGrowth.Grow(Line(0.8f, 1.5f, erodibility: 0f), new MeanderGrowth.Settings { MaxSteps = 200 });
        Assert.False(result.ReachedTarget);
        Assert.InRange(result.Sinuosity, 1f, 1.1f);
    }

    [Fact]
    public void TheValleyWallStopsTheBends()
    {
        var result = MeanderGrowth.Grow(Line(0.8f, 3f, room: 4f), new MeanderGrowth.Settings { MaxSteps = 1500 });
        Assert.All(result.Line, n => Assert.True(Math.Abs(n.Z - n.AxisZ) <= 4.01f, $"{n.Z - n.AxisZ} off the axis"));
    }

    [Fact]
    public void BendsMoveTowardTheirOuterBank()
    {
        // A bump to the left (+z) turns the line left then right; the apex curves toward +z, so the outer bank is on -z and the apex moves -z.
        var line = Line(0f, 1.5f);
        for (int i = 50; i <= 70; i++)
        {
            MeanderGrowth.Node n = line[i];
            n.Z += 3f * (float)Math.Sin((i - 50) / 20.0 * Math.PI);
            line[i] = n;
        }
        var result = MeanderGrowth.Grow(line, new MeanderGrowth.Settings { MaxSteps = 40 });
        // Compare the apex's height before and after: a bend at its apex is curving the other way from the bump, so it grows in amplitude.
        float apexBefore = 3f;
        float apexAfter = result.Line.Where(n => n.X > 55 && n.X < 65).Max(n => n.Z) - 50f;
        Assert.True(apexAfter > apexBefore, $"apex {apexAfter} did not grow from {apexBefore}");
    }
}
