using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using LivingLandscapes.Principles;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// #299 (rule R20 replaced): a species survives where the coldest and hottest months are inside its own limits
/// (Woodward 1987); a species without limits is estimated from the species that have them.
/// </summary>
public class ThermalRangeTests
{
    [Fact]
    public void FullSurvivalWellInsideBothLimits() =>
        Assert.Equal(1.0, ThermalRange.Survival(5, 25, -20, 38, 3), 6);

    [Theory]
    [InlineData(-20, 0.0)]
    [InlineData(-18.5, 0.5)]
    [InlineData(-30, 0.0)]
    public void ColdMonthBelowTheLimitKillsIt(double coldest, double expected) =>
        Assert.Equal(expected, ThermalRange.Survival(coldest, 25, -20, 38, 3), 6);

    [Theory]
    [InlineData(38, 0.0)]
    [InlineData(36.5, 0.5)]
    [InlineData(45, 0.0)]
    public void HotMonthAboveTheLimitKillsIt(double hottest, double expected) =>
        Assert.Equal(expected, ThermalRange.Survival(5, hottest, -20, 38, 3), 6);

    /// <summary>The same cold winter that only pauses a hardy plant kills a tropical one: each species' own limit decides, not a class.</summary>
    [Fact]
    public void SameWinterSuitsAHardyPlantNotATropicalOne()
    {
        Assert.Equal(1.0, ThermalRange.Survival(8, 24, -25, 36, 3), 6); // oak
        Assert.Equal(0.0, ThermalRange.Survival(8, 24, 14, 40, 3), 6);  // teak
    }

    [Fact]
    public void FitRecoversALine()
    {
        var x = new List<double> { 3, 5, 10, 18 };
        var y = x.Select(v => 2 * v - 40).ToList();
        Assert.True(ThermalRange.Fit(x, y, out double slope, out double intercept));
        Assert.Equal(2.0, slope, 6);
        Assert.Equal(-40.0, intercept, 6);
    }

    [Fact]
    public void FitOfNothingSaysSo() =>
        Assert.False(ThermalRange.Fit(new List<double>(), new List<double>(), out _, out _));

    /// <summary>
    /// A plant that starts growing at a higher temperature also dies at a higher one: on the shipped data the line through
    /// the species' own limits rises with the minimum growth temperature, and every explicit limit lies on the sensible
    /// side of the plant's own growth temperatures.
    /// </summary>
    [Fact]
    public void ShippedLimitsAreConsistentWithGrowthTemperatures()
    {
        string dir = AppContext_BaseDirectory();
        string habitats = File.ReadAllText(Path.Combine(dir, "PlantHabitats.xml"));
        string temps = File.ReadAllText(Path.Combine(dir, "PlantTemperature.xml"));
        var growth = new Dictionary<string, (double min, double max)>();
        foreach (Match m in Regex.Matches(temps, @"defName=""([^""]+)""\]/plant/(minGrowthTemperature|maxGrowthTemperature)</xpath>\s*<value><\w+>(-?[\d.]+)"))
        {
            var cur = growth.TryGetValue(m.Groups[1].Value, out var g) ? g : (0, 0);
            double v = double.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
            growth[m.Groups[1].Value] = m.Groups[2].Value == "minGrowthTemperature" ? (v, cur.max) : (cur.min, v);
        }
        var x = new List<double>(); var y = new List<double>(); int n = 0;
        foreach (Match m in Regex.Matches(habitats, @"defName=""([^""]+)""\]</xpath>\s*<value>\s*<li Class=""LivingLandscapes\.Flora\.PlantHabitat"">\s*<coldLimit>(-?[\d.]+)</coldLimit><heatLimit>(-?[\d.]+)</heatLimit>"))
        {
            n++;
            string name = m.Groups[1].Value;
            double cold = double.Parse(m.Groups[2].Value), heat = double.Parse(m.Groups[3].Value);
            Assert.True(growth.ContainsKey(name), name + " has no growth temperatures");
            Assert.True(cold < growth[name].max, name + " cold limit above its maximum growth temperature");
            Assert.True(heat > growth[name].min, name + " heat limit below its minimum growth temperature");
            Assert.True(cold < heat, name);
            x.Add(growth[name].min); y.Add(cold);
        }
        Assert.True(n >= 40, "expected the described wild plants to carry limits, found " + n);
        Assert.True(ThermalRange.Fit(x, y, out double slope, out _));
        Assert.True(slope > 0, "cold limit should rise with minimum growth temperature");
    }

    private static string AppContext_BaseDirectory() => System.AppContext.BaseDirectory;
}
