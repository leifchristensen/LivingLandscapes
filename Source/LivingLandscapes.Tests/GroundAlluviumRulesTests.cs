using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// Layer 13 (#186, stack playtest 1): the grain model's deposits must reach the visible ground. The ground rules in
/// 1.7/Defs/GroundRules/GroundRules.xml and the scatter rules in GroundScatter.xml read the deposit fields (LL_Alluvium,
/// LL_GrainSize); these tests pin how their lines relate to the sediment model and to each other, so a later edit cannot
/// silently hide the deposit again (a gap between two classes, rock drawn over a deposit, chunks missing from gravel bars).
/// </summary>
public class GroundAlluviumRulesTests
{
    private const string Alluvium = "LL_Alluvium";
    private const string Grain = "LL_GrainSize";

    [Theory]
    [InlineData(false, false, true, true)]   // dry rule, dry standable ground
    [InlineData(false, true, true, false)]   // dry rule, shallow water
    [InlineData(true, true, true, true)]     // shallow-water rule, shallow water
    [InlineData(true, false, true, false)]   // shallow-water rule, dry ground
    [InlineData(true, true, false, false)]   // deep water (not standable) never
    [InlineData(false, false, false, false)] // dry ground a pawn cannot stand on never
    public void ScatterPlacement_KeepsToItsSideOfTheWaterLine_AndNeverDeepWater(bool inShallowWater, bool isWater, bool standable, bool expected)
    {
        Assert.Equal(expected, ScatterPlacement.Allows(inShallowWater, isWater, standable));
    }

    /// <summary>
    /// Every deposit at or above the sediment model's visible line (visibleThickness, the plough-layer depth; layer 14) is drawn as one
    /// of the three alluvium classes, not hidden by a thicker line; the visible line is itself a written deposit (not below the
    /// model's minThickness, under which nothing is written).
    /// </summary>
    [Fact]
    public void AlluviumClasses_StartAtTheSedimentModelsVisibleLine()
    {
        var p = new SedimentSettings();
        Assert.True(p.visibleThickness >= p.minThickness, "the visible line must be a deposit the model writes");
        foreach (string label in new[] { "gravel bar", "sandy bank", "alluvial soil" })
            Assert.Equal(p.visibleThickness, Bound(Rule(label), Alluvium, "min"), 4);
    }

    /// <summary>
    /// Cover follows only the deposit's thickness and grain (owner 2026-12-10: bank deposits from principles, not distance rules):
    /// no alluvium class and no rock rule that gives way to one tests the distance to water.
    /// </summary>
    [Fact]
    public void AlluviumClasses_HaveNoDistanceToWater()
    {
        foreach (string label in new[] { "gravel bar", "sandy bank", "alluvial soil", "bare rock", "outcrop" })
        {
            XElement rule = Rule(label);
            Assert.DoesNotContain(rule.Element("conditions").Elements("li"), c => (string)c.Element("field") == "WaterDistance");
        }
    }

    /// <summary>
    /// Swampy ground is where groundwater stands high and the rivers laid little (owner 2026-12-30): marsh and marshy soil read the
    /// groundwater whatever the slope, and give way to a visible deposit at exactly the line the alluvium classes start.
    /// </summary>
    [Fact]
    public void SwampyGround_FollowsGroundwater_AndGivesWayToADeposit()
    {
        float start = Bound(Rule("alluvial soil"), Alluvium, "min");
        foreach (string label in new[] { "marsh", "marshy soil", "mud", "shore mud" })
            Assert.Equal(start, Bound(Rule(label), Alluvium, "max"), 4);
        foreach (string label in new[] { "marsh", "marshy soil" })
            Assert.DoesNotContain(Rule(label).Element("conditions").Elements("li"), c => (string)c.Element("field") == "Stagnation");
        Assert.True(Bound(Rule("marsh"), "LL_Wetness", "min") > Bound(Rule("marshy soil"), "LL_Wetness", "min"), "a marsh is wetter than marshy soil");
    }

    /// <summary>
    /// No share of the map is filled with rich soil or held back from it (owner 2026-12-30): the ground rules give a river's fine
    /// deposit ordinary soil, and the soil law alone (<see cref="RichSoil"/>) makes ground rich.
    /// </summary>
    [Fact]
    public void RichSoil_IsLeftToTheSoilLaw()
    {
        Assert.Equal("Soil", (string)Rule("alluvial soil").Element("cover"));
        Assert.DoesNotContain(Rules(), r => (string)r.Element("cover") == "RichSoil");
    }

    /// <summary>Bare rock and outcrop give way where a deposit lies on the rock, at exactly the line the alluvium classes start.</summary>
    [Fact]
    public void RockRules_GiveWayToADeposit_AtTheSameLine()
    {
        float start = Bound(Rule("alluvial soil"), Alluvium, "min");
        foreach (string label in new[] { "bare rock", "outcrop" })
            Assert.Equal(start, Bound(Rule(label), Alluvium, "max"), 4);
    }

    /// <summary>
    /// The grain lines are a stand-in for Folk's (1954) class boundaries, projected onto the grain table's single index and
    /// exact only for two-class mixes: gravel where gravel is about 30% of a gravel-sand mix (0.534, written 0.53, hence the
    /// 2-decimal tolerance), sand where sand is at least half of a sand-mud mix. With all three classes present one index
    /// cannot represent Folk's classes. Sandy bank and alluvial soil share their line, so no grain falls between them.
    /// </summary>
    [Fact]
    public void GrainLines_AreFolkBoundaries_OfTheGrainTable_WithNoGap()
    {
        List<GrainClass> grains = new SedimentSettings().grains;
        float gravel = grains.Single(g => g.name == "gravel").index;
        float sand = grains.Single(g => g.name == "sand").index;
        float fines = grains.Single(g => g.name == "fines").index;

        Assert.Equal(sand + 0.3f * (gravel - sand), Bound(Rule("gravel bar"), Grain, "min"), 2);
        Assert.Equal((sand + fines) / 2f, Bound(Rule("sandy bank"), Grain, "min"), 2);
        Assert.Equal(Bound(Rule("sandy bank"), Grain, "min"), Bound(Rule("alluvial soil"), Grain, "max"), 4);
        // Each pure class falls in its own band.
        Assert.True(gravel >= Bound(Rule("gravel bar"), Grain, "min"));
        Assert.True(sand >= Bound(Rule("sandy bank"), Grain, "min") && sand < Bound(Rule("gravel bar"), Grain, "min"));
        Assert.True(fines < Bound(Rule("alluvial soil"), Grain, "max"));
    }

    /// <summary>The alluvium classes come after every rock rule they override, and before the default soil.</summary>
    [Fact]
    public void AlluviumClasses_AreOrderedAfterTheRockRules()
    {
        List<string> order = Rules().Select(r => (string)r.Element("label")).ToList();
        int gravelBar = order.IndexOf("gravel bar");
        Assert.True(order.IndexOf("bare rock") < gravelBar && order.IndexOf("outcrop") < gravelBar);
        Assert.True(order.IndexOf("sandy bank") > gravelBar && order.IndexOf("alluvial soil") > order.IndexOf("sandy bank"));
    }

    /// <summary>Every gravel bar can carry chunks and stones, and the gravel shallows rule uses the same gravel and deposit lines.</summary>
    [Fact]
    public void GravelScatter_UsesTheGravelBarLines()
    {
        XElement bar = Rule("gravel bar");
        List<XElement> scatter = XDocument.Load(RepoFile(Path.Combine("1.7", "Defs", "GroundRules", "GroundScatter.xml")))
            .Descendants("rules").Single().Elements("li").ToList();
        string[] gravelRules = { "chunks on gravel bars", "chunks in gravel shallows", "stones on gravel bars" };
        foreach (string label in gravelRules)
        {
            XElement rule = scatter.Single(r => (string)r.Element("label") == label);
            Assert.Equal(Bound(bar, Grain, "min"), Bound(rule, Grain, "min"), 4);
            Assert.Equal(Bound(bar, Alluvium, "min"), Bound(rule, Alluvium, "min"), 4);
        }
        XElement shallows = scatter.Single(r => (string)r.Element("label") == "chunks in gravel shallows");
        Assert.Equal("true", (string)shallows.Element("inShallowWater"));
        Assert.Equal("LocalRockChunk", (string)shallows.Element("thing"));
        // Owner tuning 2026-12-18 (#374): chunk frequency on gravel doubled, so the shallows value is 0.06; the limit follows it.
        Assert.True(float.Parse((string)shallows.Element("chance"), CultureInfo.InvariantCulture) <= 0.06f, "shallows chunks should stay sparse");
    }

    private static IEnumerable<XElement> Rules() =>
        XDocument.Load(RepoFile(Path.Combine("1.7", "Defs", "GroundRules", "GroundRules.xml"))).Descendants("rules").Single().Elements("li");

    private static XElement Rule(string label) => Rules().Single(r => (string)r.Element("label") == label);

    /// <summary>The rule's min or max for a field; fails the test if the rule does not test that field.</summary>
    private static float Bound(XElement rule, string field, string bound)
    {
        XElement condition = rule.Element("conditions")?.Elements("li").SingleOrDefault(c => (string)c.Element("field") == field);
        Assert.True(condition?.Element(bound) != null, $"rule '{(string)rule.Element("label")}' has no {bound} on {field}");
        return float.Parse((string)condition.Element(bound), CultureInfo.InvariantCulture);
    }

    /// <summary>A file of the mod, found by walking up from the test binaries to the checkout root (as WaterDefinitionTests does).</summary>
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
