using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>Trees on the banks and river width (issue 447, owner 2026-12-30): the measured widths come out, and no water is lost.</summary>
public class RiverWidthTreesTests
{
    [Fact]
    public void MeasuredWidthsComeOut_AndHoldBeyondTheMeasuredClasses()
    {
        Assert.Equal(5.19 / 4.24, Principles.HydraulicGeometry.WidthUnderTrees(0.25), 6);
        Assert.Equal(3.31 / 4.24, Principles.HydraulicGeometry.WidthUnderTrees(0.75), 6);
        Assert.Equal(Principles.HydraulicGeometry.WidthUnderTrees(0.25), Principles.HydraulicGeometry.WidthUnderTrees(0), 6);
        Assert.Equal(Principles.HydraulicGeometry.WidthUnderTrees(0.75), Principles.HydraulicGeometry.WidthUnderTrees(1), 6);
    }

    [Fact]
    public void MoreTrees_NarrowerAndDeeper_WithTheSameWater()
    {
        double last = double.PositiveInfinity;
        for (double cover = 0.25; cover <= 0.76; cover += 0.05)
        {
            double width = Principles.HydraulicGeometry.WidthUnderTrees(cover);
            Assert.True(width < last);
            last = width;
            double depth = Principles.HydraulicGeometry.DepthAtWidth(1.0, 1.0, width);
            Assert.Equal(1.0, width * System.Math.Pow(depth, 5.0 / 3.0), 6); // Manning's water at one slope and roughness
        }
    }

    [Fact]
    public void CrownCover_RisesWithTrees_AndNeverPassesAll()
    {
        Assert.Equal(0.0, Principles.LightTransmission.CrownCover(0, 2.2), 6);
        double few = Principles.LightTransmission.CrownCover(0.007, 2.2), many = Principles.LightTransmission.CrownCover(0.086, 2.2);
        Assert.InRange(few, 0.05, 0.15);   // a desert's trees
        Assert.InRange(many, 0.65, 0.8);   // a temperate forest's
        Assert.True(Principles.LightTransmission.CrownCover(5, 2.2) <= 1.0);
    }
}
