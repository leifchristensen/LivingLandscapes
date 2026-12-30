using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>Rich soil from laws (issue 447): each condition on its own can make a place ordinary, and the published numbers come out.</summary>
public class RichSoilTests
{
    private static readonly RichSoilSettings P = new RichSoilSettings();

    /// <summary>A steppe-side temperate place on slate: 750 mm of rain, 1,000 mm of evaporation, 10 degrees.</summary>
    private static RichSoil.Site Good() => new RichSoil.Site
        { Fines = 0.7f, Depth = 1f, Wetness = 0.2f, Rain = 750f, Evaporation = 1000f, Temperature = 10f };

    [Fact]
    public void EachConditionAlone_MakesSoilOrdinary()
    {
        Assert.True(RichSoil.Is(Good(), P));
        RichSoil.Site s = Good(); s.Fines = 0.4f;
        Assert.False(RichSoil.Is(s, P), "sandy soil holds too little organic matter");
        s = Good(); s.Depth = 0.2f;
        Assert.False(RichSoil.Is(s, P), "thin soil");
        s = Good(); s.Rain = 1100f;
        Assert.False(RichSoil.Is(s, P), "rain washes the nutrients out");
        s = Good(); s.Rain = 300f; s.Wetness = 0f;
        Assert.False(RichSoil.Is(s, P), "too dry for plants");
        s = Good(); s.Temperature = 28f; s.Evaporation = 2080f; s.Rain = 1300f;
        Assert.False(RichSoil.Is(s, P), "heat uses the organic matter up");
    }

    [Fact]
    public void RiverSoilStaysRichInAWetClimate_AndGroundwaterMakesUpForLittleRain()
    {
        RichSoil.Site wet = Good(); wet.Rain = 1600f;
        Assert.False(RichSoil.Is(wet, P));
        wet.RiverSoil = true;
        Assert.True(RichSoil.Is(wet, P));
        RichSoil.Site dry = Good(); dry.Rain = 450f; dry.Wetness = 0f;
        Assert.False(RichSoil.Is(dry, P));
        dry.Wetness = 0.4f;
        Assert.True(RichSoil.Is(dry, P));
    }

    [Fact]
    public void PublishedNumbersComeOut()
    {
        Assert.Equal(2.0, Principles.SoilFertility.CarbonHeldByFines(57), 1);          // Hassink with Wenzel: 2% at 57% silt and clay
        Assert.Equal(1.0, Principles.SoilFertility.DecayFactor(9.25, 5, 0) / 0.6, 1);  // RothC: warmth factor 1 at Rothamsted
        Assert.Equal(3000 / (1 + Math.Exp(1.315)), Principles.SoilFertility.PlantGrowth(0, 1e6), 6);
        Assert.Equal(0.0, Principles.WaterBalance.DemandMetByRain(0), 6);
        Assert.True(Principles.WaterBalance.DemandMetByRain(0.1) is > 0.095 and < 0.1); // dry land: nearly all rain evaporates
        Assert.True(Principles.WaterBalance.DemandMetByRain(20) is > 0.99 and <= 1.0);  // wet land: the demand is the limit
        Assert.Equal(1.0, Principles.SoilFertility.WaterMet(0.1, 1), 6);
    }

    [Fact]
    public void GrainIndex_GivesTheFinesOfASandAndMudMix()
    {
        Assert.Equal(0f, RichSoil.FinesOf(0.42f, 0.42f, 0.15f));
        Assert.Equal(1f, RichSoil.FinesOf(0.15f, 0.42f, 0.15f));
        Assert.Equal(0.5f, RichSoil.FinesOf(0.285f, 0.42f, 0.15f), 4);
        Assert.Equal(0f, RichSoil.FinesOf(0.8f, 0.42f, 0.15f));
    }

    /// <summary>The shipped lines are the ones the owner approved on 2026-12-30, in the XML and in the code's defaults.</summary>
    [Fact]
    public void ShippedLinesAreTheApprovedOnes()
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "1.7", "Patches", "RockProperties.xml")))
            dir = Path.GetDirectoryName(dir);
        XElement x = XDocument.Load(Path.Combine(dir, "1.7", "Defs", "EnvironmentLayerDefs", "EnvironmentLayers.xml")).Descendants("richSoil").Single();
        foreach ((string name, float code, float approved) in new[] { ("carbonLine", P.carbonLine, 2f), ("depthLine", P.depthLine, 0.25f),
                     ("waterLine", P.waterLine, 0.5f), ("leachingLine", P.leachingLine, 1f) })
        {
            Assert.Equal(approved, code);
            Assert.Equal(approved, float.Parse(x.Element(name).Value, CultureInfo.InvariantCulture));
        }
        List<float> fines = XDocument.Load(Path.Combine(dir, "1.7", "Patches", "RockProperties.xml")).Descendants("siltAndClay")
            .Select(e => float.Parse(e.Value, CultureInfo.InvariantCulture)).OrderBy(v => v).ToList();
        Assert.Equal(new[] { 0.35f, 0.4f, 0.6f, 0.7f, 0.75f }, fines);
    }
}
