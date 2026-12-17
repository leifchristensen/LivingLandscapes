using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using LivingLandscapes.Principles;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// #299 (rule R20 replaced): a plant that the game kills when it drops its leaves dies where the coldest month is colder than
/// its minimum growth temperature plus the game's per-plant leaf-drop offset (-18 to -10 K).
/// </summary>
public class ColdDeathTests
{
    /// <summary>A plant with minimum growth 18 C has leaf-drop thresholds between 0 and 8 C.</summary>
    [Theory]
    [InlineData(9.0, 1.0)]    // above every threshold: all live
    [InlineData(8.0, 1.0)]
    [InlineData(4.0, 0.5)]    // halfway: half of the plants have dropped their leaves for good
    [InlineData(0.0, 0.0)]    // at the lowest threshold: all die
    [InlineData(-10.0, 0.0)]
    public void ShareSurvivingTheColdestMonth(double coldest, double expected) =>
        Assert.Equal(expected, ColdDeath.Survival(coldest, 18, -18, -10), 6);

    /// <summary>The same winter kills a tender plant and leaves a hardier one untouched: each plant's own minimum decides.</summary>
    [Fact]
    public void LowerMinimumSurvivesColderWinters()
    {
        Assert.Equal(0.25, ColdDeath.Survival(2, 18, -18, -10), 6);  // thresholds 0..8: a quarter live
        Assert.Equal(1.0, ColdDeath.Survival(2, 10, -18, -10), 6);   // thresholds -8..0: all live
    }

    [Fact]
    public void RisesWithTheColdestMonth()
    {
        double last = -1;
        for (double t = -20; t <= 20; t += 1)
        {
            double s = ColdDeath.Survival(t, 12, -18, -10);
            Assert.True(s >= last);
            last = s;
        }
    }

    /// <summary>Every species the patch marks frost-sensitive has growth temperatures in the temperature patch (or is a mod plant that carries its own).</summary>
    [Fact]
    public void FrostSensitivePlantsHaveGrowthTemperatures()
    {
        string dir = System.AppContext.BaseDirectory;
        string frost = File.ReadAllText(Path.Combine(dir, "PlantFrostSensitivity.xml"));
        string temps = File.ReadAllText(Path.Combine(dir, "PlantTemperature.xml"));
        var flagged = new List<string>();
        foreach (Match m in Regex.Matches(frost, @"<xpath>/Defs/ThingDef\[defName=""([^""]+)""\]/plant</xpath>\s*<match"))
            flagged.Add(m.Groups[1].Value);
        Assert.True(flagged.Count >= 20, "expected the frost-sensitive list, found " + flagged.Count);
        foreach (string name in flagged)
            Assert.Contains($"defName=\"{name}\"]/plant/minGrowthTemperature", temps);
    }
}
