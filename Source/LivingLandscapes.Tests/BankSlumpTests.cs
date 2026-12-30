using System.Linq;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>Undercut river banks fall as far as their material cannot hold them up (issue #447).</summary>
public class BankSlumpTests
{
    private const int Size = 41, Middle = 20;

    /// <summary>A river one column wide at level 0 through a plain <paramref name="bank"/> metres above it.</summary>
    private static (float[] height, float fallen, int lowered) Run(float bank, float loose, bool beach = false)
    {
        int n = Size * Size;
        int[] river = Enumerable.Range(0, n).Select(i => i % Size == Middle ? i : -1).ToArray();
        float[] height = Enumerable.Range(0, n).Select(i => i % Size == Middle ? -2f : bank).ToArray(), fallen = new float[n];
        float before = height.Sum();
        int lowered = BankSlump.Apply(river, new float[n], height, Enumerable.Repeat(loose, n).ToArray(),
            Enumerable.Repeat(beach, n).ToArray(), 5f, _ => false, Size, Size, 1f, new BankSlumpSettings(), fallen);
        Assert.Equal(before - height.Sum(), fallen.Sum(), 0.05f);
        Assert.All(Enumerable.Range(0, n).Where(i => river[i] < 0), i => Assert.Equal(0f, fallen[i]));
        return (height, fallen.Sum(), lowered);
    }

    [Fact]
    public void ALowSoilBank_Stands() => Assert.Equal(0, Run(0.9f, 10f).lowered);

    [Fact]
    public void TheSameBankOfLooseSand_Falls() => Assert.True(Run(0.9f, 10f, beach: true).lowered > 0);

    [Fact]
    public void AHighSoilBank_FallsToTheAngleOfRepose_AndTheRiverTakesTheGround()
    {
        (float[] height, float fallen, _) = Run(5f, 20f);
        float grade = (float)System.Math.Tan(33 * System.Math.PI / 180);
        for (int k = 1; k <= 12; k++)
            Assert.Equal(System.Math.Min(5f, k * grade), height[20 * Size + Middle + k], 3);
        Assert.True(fallen > 0f);
    }

    [Fact]
    public void SoilOnRock_FallsOnlyDownToTheRock()
    {
        float[] height = Run(8f, 4f).height;
        Assert.Equal(4f, height[20 * Size + Middle + 1], 3);
        Assert.Equal(8f, height[20 * Size + Middle + 10], 3);
    }

    [Fact]
    public void ARockCliff_Stands() => Assert.Equal(0, Run(20f, 0f).lowered);

    [Fact]
    public void ASecondRound_ChangesNothing()
    {
        int n = Size * Size;
        int[] river = Enumerable.Range(0, n).Select(i => i % Size == Middle ? i : -1).ToArray();
        float[] height = Enumerable.Range(0, n).Select(i => i % Size == Middle ? -2f : 6f).ToArray(), loose = Enumerable.Repeat(3f, n).ToArray(), fallen = new float[n];
        int Once() => BankSlump.Apply(river, new float[n], height, loose, null, 5f, _ => false, Size, Size, 1f, new BankSlumpSettings(), fallen);
        Assert.True(Once() > 0);
        Assert.Equal(0, Once());
    }

    [Fact]
    public void WhatFloodsMayLay_StandsAtRepose_AndNeverFallsAgain()
    {
        int n = Size * Size;
        int[] river = Enumerable.Range(0, n).Select(i => i % Size == Middle ? i : -1).ToArray();
        float[] height = Enumerable.Range(0, n).Select(i => i % Size == Middle ? -2f : 0f).ToArray(), loose = Enumerable.Repeat(1f, n).ToArray();
        float[] top = BankSlump.StandingSurface(river, new float[n], height, loose, null, 5f, _ => false, Size, Size, 1f, new BankSlumpSettings());
        float grade = (float)System.Math.Tan(33 * System.Math.PI / 180), face = Principles.SlopeStability.StandingBankHeightFloat(5f, 18f, 33f);
        for (int k = 1; k <= 12; k++)
            Assert.Equal(System.Math.Max(face, k * grade), top[20 * Size + Middle + k], 3);
        // Beach sand does not hold together: it stands only at the angle it rests at, as where it falls.
        var sand = new bool[n];
        System.Array.Fill(sand, true);
        top = BankSlump.StandingSurface(river, new float[n], height, loose, sand, 5f, _ => false, Size, Size, 1f, new BankSlumpSettings());
        for (int k = 1; k <= 12; k++)
            Assert.Equal(k * grade, top[20 * Size + Middle + k], 3);
        for (int i = 0; i < n; i++)
        {
            if (river[i] >= 0) continue;
            loose[i] += top[i] - height[i];
            height[i] = top[i];
        }
        Assert.Equal(0, BankSlump.Apply(river, new float[n], height, loose, null, 5f, _ => false, Size, Size, 1f, new BankSlumpSettings(), new float[n]));
    }

    [Fact]
    public void AVerticalBank_StandsAsHighAsThornesFormulaSays()
    {
        // Lawler 1995, p. 179: c = 12 kPa, 16 kN/m3 and 16 degrees give 1.99 m.
        Assert.Equal(1.99, Principles.SlopeStability.StandingBankHeight(12, 16, 16), 2);
    }

    [Fact]
    public void Roots_HoldABank_AsMeasured()
    {
        double Of(double cover) => Principles.SlopeStability.CohesionUnderTreesFloat((float)cover);
        Assert.Equal(1.0, Of(0), 6);
        Assert.InRange(Of(0.03), 1.5, 2.3);
        Assert.InRange(Of(0.275), 2.5, 3.8);
        Assert.InRange(Of(0.75), 3.0, 4.5);
        Assert.Equal(4.5, Of(1), 6);
        for (double c = 0; c < 1; c += 0.05)
            Assert.True(Of(c + 0.05) > Of(c));
    }

    [Fact]
    public void WetGround_RestsAboutHalfAsSteep_AndDryCountrySteeperThanWet()
    {
        float dry = Principles.SlopeStability.SeepingReposeGradeFloat(0f, 18f, 33f), full = Principles.SlopeStability.SeepingReposeGradeFloat(1f, 18f, 33f);
        Assert.Equal(System.Math.Tan(33 * System.Math.PI / 180), dry, 4);
        Assert.Equal((18 - 9.81) / 18, full / dry, 4); // buoyant over wet weight
        BankWater Of(float climate) => new BankWater(new[] { 3f }, climate, 3f, 18f);
        Assert.Equal(full, Of(1f).Grade(0, 0f), 5);   // at the water every bank is wet
        Assert.True(Of(0f).Grade(0, 1f) > Of(1f).Grade(0, 1f));
        Assert.True(Of(1f).Grade(0, 2f) > Of(1f).Grade(0, 1f));
        Assert.Equal(dry, default(BankWater).Grade(0, 1f), 5);
    }

    [Fact]
    public void AWetHighBank_FallsToAGentlerSlope_AndFloodSoilOnItStays()
    {
        int n = Size * Size;
        bool[] beach = null;
        int[] river = Enumerable.Range(0, n).Select(i => i % Size == Middle ? i : -1).ToArray();
        var wet = new BankWater(Enumerable.Repeat(4f, n).ToArray(), 1f, 3f, 18f);
        float[] Bank() => Enumerable.Range(0, n).Select(i => i % Size == Middle ? -2f : 3f).ToArray();
        float[] Deep() => Enumerable.Repeat(20f, n).ToArray();
        float[] dryGround = Bank(), wetGround = Bank();
        BankSlump.Apply(river, new float[n], dryGround, Deep(), beach, 5f, _ => false, Size, Size, 1f, new BankSlumpSettings(), new float[n]);
        BankSlump.Apply(river, new float[n], wetGround, Deep(), beach, 5f, _ => false, Size, Size, 1f, new BankSlumpSettings(), new float[n], wet);
        int beside = Size * (Size / 2) + Middle + 1;
        Assert.Equal(wet.Grade(0, 0f), wetGround[beside], 4);
        Assert.True(wetGround[beside] < 0.6f * dryGround[beside]);
        Assert.True(wetGround[beside + 1] < dryGround[beside + 1]);

        // What a flood lays up to the standing surface does not fall again.
        float[] ground = Enumerable.Range(0, n).Select(i => i % Size == Middle ? -2f : 0f).ToArray();
        float[] top = BankSlump.StandingSurface(river, new float[n], ground, Deep(), beach, 5f, _ => false, Size, Size, 1f, new BankSlumpSettings(), wet);
        float[] built = Enumerable.Range(0, n).Select(i => river[i] >= 0 ? ground[i] : System.Math.Min(top[i], 3f)).ToArray();
        Assert.Equal(0, BankSlump.Apply(river, new float[n], built, Deep(), beach, 5f, _ => false, Size, Size, 1f, new BankSlumpSettings(), new float[n], wet));
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(3000f)]
    [InlineData(5e6f)]
    public void FloodScale_IsTheSameInSinglePrecision(float area) =>
        Assert.Equal(Principles.TerrainWetness.FloodScale(2, 0.4, area, 316), Principles.TerrainWetness.FloodScaleFloat(2f, 0.4f, area, 316f), 4);
}
