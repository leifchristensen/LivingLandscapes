using System;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

public class SpillPathsTests
{
    private const int GX = 40, GZ = 31;

    /// <summary>
    /// The spill routes are the closed-basin fill: each cell's level equals the depression fill from the same outlets (no gradient), the
    /// next cell's level is never higher, and following the next cells always ends at an outlet.
    /// </summary>
    [Fact]
    public void SpillRoutes_AreTheDepressionFill_AndNeverRiseOrLoop()
    {
        var rng = new Random(2305);
        for (int trial = 0; trial < 50; trial++)
        {
            int n = GX * GZ;
            var height = new float[n];
            var outlet = new bool[n];
            for (int i = 0; i < n; i++)
            {
                height[i] = (float)rng.NextDouble();
                outlet[i] = i % GX >= GX - 2 || rng.NextDouble() < 0.01;
            }
            int[] next = SpillPaths.SpillRoutes(height, outlet, GX, GZ, out float[] level);
            var filled = (float[])height.Clone();
            GridMath.FillDepressions(filled, GX, GZ, i => outlet[i], 0f, includeEdges: false);
            for (int i = 0; i < n; i++)
            {
                Assert.Equal(filled[i], level[i]);
                Assert.True(level[i] >= height[i]);
                int c = i, steps = 0;
                while (!outlet[c])
                {
                    Assert.True(level[next[c]] <= level[c]);
                    c = next[c];
                    Assert.True(++steps <= n, $"trial {trial}: the route from cell {i} loops");
                }
            }
        }
    }
}
