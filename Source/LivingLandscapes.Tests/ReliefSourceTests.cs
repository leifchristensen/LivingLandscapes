using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

public class ReliefSourceTests
{
    [Fact]
    public void HillsThatAreTheUpliftPatternCountAsUplift()
    {
        // Nothing eroded: the surface stands where the rock rose to.
        float[] risen = { 10f, 20f, 30f, 40f };
        ReliefSource.Result r = ReliefSource.Measure((float[])risen.Clone(), risen, null);
        Assert.Equal(1f, r.UpliftShare, 4);
        Assert.Equal(0f, r.TopRemoved, 4);
        Assert.Equal(0f, r.MeanRemoved, 4);
        Assert.Equal(40f / 30f, r.RiseOverRelief, 4);
    }

    [Fact]
    public void EvenRiseMeansEveryHeightDifferenceWasCarved()
    {
        float[] risen = { 100f, 100f, 100f, 100f };
        float[] height = { 100f, 60f, 20f, 60f };
        ReliefSource.Result r = ReliefSource.Measure(height, risen, null);
        Assert.True(float.IsNaN(r.UpliftShare));
        Assert.Equal(0f, r.TopRemoved, 4);
        Assert.Equal(40f / 80f, r.MeanRemoved, 4);
        Assert.Equal(100f / 80f, r.RiseOverRelief, 4);
        Assert.Contains("n/a of the differences", ReliefSource.Line(r));
    }

    [Fact]
    public void HeightUnrelatedToRiseCountsAsCarved()
    {
        // The rise alternates; the height does not follow it.
        float[] risen = { 10f, 20f, 10f, 20f };
        float[] height = { 5f, 5f, 9f, 9f };
        Assert.Equal(0f, ReliefSource.Measure(height, risen, null).UpliftShare, 4);
    }

    [Fact]
    public void HighGroundWhereTheRockRoseLeastRunsAgainstTheUplift()
    {
        float[] risen = { 40f, 30f, 20f, 10f };
        float[] height = { 1f, 2f, 3f, 4f };
        ReliefSource.Result r = ReliefSource.Measure(height, risen, null);
        Assert.Equal(-1f, r.UpliftShare, 4);
        Assert.Contains("100 % of the differences in land height run against uneven uplift", ReliefSource.Line(r));
    }

    [Fact]
    public void SeaCellsAreLeftOut()
    {
        float[] risen = { 10f, 20f, 500f };
        float[] height = { 10f, 20f, 0f };
        ReliefSource.Result r = ReliefSource.Measure(height, risen, new[] { false, false, true });
        Assert.Equal(2, r.Cells);
        Assert.Equal(10f, r.Relief, 4);
        Assert.Equal(1f, r.UpliftShare, 4);
    }

    [Fact]
    public void TheHighestPointReportsTheRockItLost()
    {
        float[] risen = { 100f, 50f };
        float[] height = { 75f, 50f };
        Assert.Equal(0.25f, ReliefSource.Measure(height, risen, null).TopRemoved, 4);
    }
}
