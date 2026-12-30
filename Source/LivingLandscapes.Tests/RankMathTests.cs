using System.Linq;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>Rank mapping: the reference values are kept, in the order of the scores.</summary>
public class RankMathTests
{
    private static float[] Scores(int n) => Enumerable.Range(0, n).Select(i => (float)((i * 37) % n)).ToArray();
    private static float[] Reference(int n) => Enumerable.Range(0, n).Select(i => i / (float)n).ToArray();

    [Fact]
    public void KeepsTheReferenceValues()
    {
        float[] reference = Reference(100);
        Assert.Equal(reference, RankMath.Map(Scores(100), reference).OrderBy(v => v));
    }

    [Fact]
    public void KeepsOrderOfScores()
    {
        float[] score = Scores(500), reference = Reference(500);
        float[] mapped = RankMath.Map(score, reference);
        int[] byScore = Enumerable.Range(0, 500).OrderBy(i => score[i]).ToArray();
        for (int k = 1; k < byScore.Length; k++)
            Assert.True(mapped[byScore[k]] >= mapped[byScore[k - 1]]);
    }
}
