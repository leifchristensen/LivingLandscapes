using System;
using System.Collections.Generic;
using System.Linq;
using LivingLandscapes.Geology;
using UnityEngine;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>Floods settle from the bank, and the higher a bank the fewer floods top it (issue 447).</summary>
public class FloodPlainsTests
{
    private const int SizeX = 60, SizeZ = 41, Row = 20;

    /// <summary>A straight river toward +x along the middle row, 6 cells wide and 3 m deep, on level ground.</summary>
    private sealed class River
    {
        public readonly List<int> Cells = new List<int>();
        public readonly int[] Receiver = new int[SizeX * SizeZ];
        public readonly float[] Width = new float[SizeX * SizeZ], Depth = new float[SizeX * SizeZ], Filled = new float[SizeX * SizeZ];
        public readonly float[] Ground = new float[SizeX * SizeZ];
        public readonly SedimentSettings P = new SedimentSettings();

        public River()
        {
            for (int i = 0; i < Receiver.Length; i++)
            {
                Receiver[i] = -1;
                Width[i] = 6f;
                Depth[i] = 3f;
            }
            for (int x = 0; x < SizeX; x++)
            {
                Cells.Add(Row * SizeX + x);
                Receiver[Row * SizeX + x] = x < SizeX - 1 ? Row * SizeX + x + 1 : -1;
            }
        }

        public FloodPlains Plains()
        {
            var plains = new FloodPlains(Cells, Receiver, Width, Depth, Filled, Ground, null, null, SizeX, SizeZ, P, _ => 0.035f, c => 60f);
            foreach (int c in Cells)
                plains.Carries(c, k => 1f);
            return plains;
        }

        public float[] Sheet(FloodPlains plains, float[][] over, out float[][] settles, out float[][] stays) =>
            plains.Sheet(over, Filled, SizeX, SizeZ, (i, c) => 1f, c => new Vector2(1f, 0f), out settles, out stays);
    }

    private static float[][] Over(Func<int, int, float> units)
    {
        var over = new float[3][];
        for (int k = 0; k < 3; k++)
        {
            over[k] = new float[SizeX * SizeZ];
            for (int x = 0; x < SizeX; x++)
                over[k][Row * SizeX + x] = units(k, x);
        }
        return over;
    }

    private static int At(int x, int fromRow) => (Row + fromRow) * SizeX + x;

    [Fact]
    public void ABankIsHighestAtTheRiverAndFallsAwaySmoothly()
    {
        var river = new River();
        FloodPlains plains = river.Plains();
        float[] builds = river.Sheet(plains, Over((k, x) => k == 0 ? 0f : 1f), out _, out _);
        Assert.True(builds[At(30, 4)] > 0.1f, $"a bank stands beside the river ({builds[At(30, 4)]})");
        for (int d = 4; d < 19; d++)
        {
            Assert.True(builds[At(30, d + 1)] <= builds[At(30, d)] + 1e-4f, $"no higher farther out ({d})");
            Assert.InRange(builds[At(30, -d)], builds[At(30, d)] - 0.01f, builds[At(30, d)] + 0.01f);
        }
        Assert.True(builds[At(30, 19)] < builds[At(30, 4)] - 0.01f, $"far out {builds[At(30, 19)]}, at the bank {builds[At(30, 4)]}");
    }

    /// <summary>
    /// A large river's sand thins evenly across the line where a side river's plain begins, also where that river is too slow to lift sand:
    /// it once stopped there along a ruled line (issue 391).
    /// </summary>
    [Theory]
    [InlineData(120f)]
    [InlineData(40f)]
    public void SandOfALargeRiverThinsEvenlyOntoASideRiversPlain(float sideFlow)
    {
        const int size = 140, row = 40, column = 70, n = size * size;
        var cells = new List<int>();
        var receiver = new int[n];
        float[] width = new float[n], depth = new float[n], level = new float[n];
        Array.Fill(receiver, -1);
        for (int z = size - 1; z > row; z--)
        {
            int c = z * size + column;
            cells.Add(c);
            (receiver[c], width[c], depth[c]) = (c - size, 10f, 2f);
        }
        for (int x = 0; x < size; x++)
        {
            int c = row * size + x;
            cells.Add(c);
            (receiver[c], width[c], depth[c]) = (x < size - 1 ? c + 1 : -1, 24f, 8f);
        }
        bool Large(int c) => width[c] > 20f;
        var plains = new FloodPlains(cells, receiver, width, depth, level, new float[n], null, null, size, size, new SedimentSettings(), _ => 0.033f,
            c => Large(c) ? 120f : 28f, null, real => real > 50f ? 3000f : sideFlow);
        var over = new[] { new float[n], new float[n], new float[n] };
        foreach (int c in cells)
        {
            plains.Carries(c, k => 1f);
            over[1][c] = Large(c) ? 25f : 0f;
        }
        plains.Sheet(over, level, size, size, (i, c) => 1f, c => Large(c) ? new Vector2(1f, 0f) : new Vector2(0f, -1f), out float[][] settles, out _);
        float Falls(int z) => settles[1][z * size + 40] / Mathf.Max(settles[1][(z + 1) * size + 40], 1e-12f);
        for (int z = 56; z < 88; z++) // the side river's plain begins near 75
        {
            float change = Falls(z + 1) / Falls(z);
            Assert.True(change < 1.2f, $"the sand falls {Falls(z):F2} times over one cell and {Falls(z + 1):F2} over the next, {z - row} cells out");
        }
    }

    /// <summary>The settled sheet keeps nothing of its first guess, and every cell is in keeping with the four beside it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheSheetForgetsItsFirstGuess(bool settles)
    {
        const int size = 120, n = size * size;
        bool Bed(int i) => i / size == 20 || i % size == 90 && i / size > 20;
        bool Wall(int i) => i % size == 50 && i / size is > 30 and < 80;
        var plain = Enumerable.Range(0, n).Where(i => !Bed(i) && !Wall(i)).ToList();
        float[] distance = new float[n], alongX = new float[n], alongZ = new float[n];
        for (int i = 0; i < n; i++)
            (distance[i], alongX[i], alongZ[i]) = (i % size < 60 ? 8f : 300f, 0.8f, -0.6f);
        float[] Solved(Func<int, float> guess)
        {
            var field = new float[n];
            for (int i = 0; i < n; i++)
                field[i] = Bed(i) ? (i / size == 20 ? 3f : 1f) : guess(i);
            var solver = new SheetSolver(plain, i => !Wall(i), size, size);
            solver.Current(alongX, alongZ);
            if (settles) solver.Settling(field, distance);
            else solver.Level(field);
            Assert.Equal(0, solver.Unsettled);
            return field;
        }
        float[] one = Solved(i => i / size < 60 ? 3f : 1f), other = Solved(_ => 1f);
        foreach (int i in plain)
        {
            Assert.True(Math.Abs(one[i] - other[i]) < 1e-4f, $"cell {i}: {one[i]} from one guess, {other[i]} from the other");
            float sum = 0f, sides = 0f;
            void Side(bool on, int j, float along)
            {
                if (!on || Wall(j)) return;
                float share = settles ? Principles.Floods.ReachesFloat(along) : 1f;
                sum += share * one[j];
                sides += share;
            }
            Side(i % size > 0, i - 1, alongX[i]);
            Side(i % size < size - 1, i + 1, -alongX[i]);
            Side(i / size > 0, i - size, alongZ[i]);
            Side(i / size < size - 1, i + size, -alongZ[i]);
            float law = Principles.Floods.SheetPointFloat(sum, sides, settles ? distance[i] : float.PositiveInfinity);
            Assert.True(Math.Abs(law - one[i]) < 1e-5f, $"cell {i}: {one[i]}, by the four beside it {law}");
        }
    }

    [Fact]
    public void WhatFloodsTakeComesDownOnThePlainAndNoneInTheBed()
    {
        var river = new River();
        FloodPlains plains = river.Plains();
        // Ragged loads, as the walk makes them.
        float[][] over = Over((k, x) => k == 0 ? 0f : x % 7 == 0 ? 20f : 1f);
        river.Sheet(plains, over, out float[][] settles, out float[][] stays);
        for (int k = 1; k < 3; k++)
        {
            float taken = 0f, down = 0f;
            for (int i = 0; i < settles[k].Length; i++)
            {
                taken += over[k][i] - stays[k][i];
                down += settles[k][i];
            }
            Assert.True(k == 1 || taken > 0f, "the mud floods"); // this river hardly lifts sand
            Assert.InRange(down, taken * 0.9999f, taken * 1.0001f);
            foreach (int c in river.Cells)
                foreach (int i in plains.Bed(c))
                    Assert.Equal(0f, settles[k][i]);
        }
    }

    [Fact]
    public void FloodLoadNeverComesDownUpstreamOfWhereItLeftTheRiver()
    {
        var river = new River();
        FloodPlains plains = river.Plains();
        river.Sheet(plains, Over((k, x) => k == 2 && x == 30 ? 50f : 0f), out float[][] settles, out _);
        float below = 0f;
        for (int i = 0; i < settles[2].Length; i++)
        {
            if (i % SizeX < 30)
                Assert.Equal(0f, settles[2][i]);
            else if (i % SizeX > 30)
                below += settles[2][i];
        }
        Assert.True(below > 0f);
    }

    [Fact]
    public void WhereARiverBeginsItsFloodsTakeOnlyWhatTheGroundAheadCanGet()
    {
        // Map rxu3nes, 2026-12-31: the first cell of a spring took sand for the ground behind it and could lay none of it there; what was left to
        // divide by was 5e-29, and the big river's banks went without their sand.
        var river = new River();
        river.Cells.RemoveRange(0, 15);
        FloodPlains plains = river.Plains();
        int first = river.Cells[0], later = river.Cells[10];
        Assert.Contains(plains.Beside(first), b => plains.Behind(b.cell, first));
        Assert.DoesNotContain(plains.Beside(later), b => plains.Behind(b.cell, later));
        foreach (int c in new[] { first, later })
        {
            // Every cell of this ground lies below the flood, so what the floods take is counted over just the ground they lay it on.
            float laidOn = plains.Beside(c).Where(b => !plains.Behind(b.cell, c)).Sum(b => plains.Thins(c, 2, b.fromBank));
            float taken = plains.FloodedArea(c, 2, 10f, river.Ground, new bool[SizeX * SizeZ], null);
            Assert.InRange(taken, laidOn * 0.9999f, laidOn * 1.0001f);
        }
    }

    [Fact]
    public void ARidgeHoldsTheFloodBack()
    {
        var river = new River();
        for (int x = 0; x < SizeX; x++)
            river.Ground[At(x, 8)] = 100f;
        FloodPlains plains = river.Plains();
        float[] builds = river.Sheet(plains, Over((k, x) => 1f), out float[][] settles, out _);
        for (int d = 8; d <= 20; d++)
        {
            Assert.Equal(0f, builds[At(30, d)]);
            Assert.Equal(0f, settles[2][At(30, d)]);
        }
        Assert.True(settles[2][At(30, -10)] > 0f, "the open side is flooded");
    }

    [Fact]
    public void ALowerNeighbourRiversPlainMeetsThisOneWithoutAStep()
    {
        // Two rivers side by side, 20 cells apart, the second 0.6 m lower: the ground between is built in one slope, not two levels.
        var river = new River();
        for (int x = 0; x < SizeX; x++)
        {
            int c = At(x, -16);
            river.Cells.Add(c);
            river.Receiver[c] = x < SizeX - 1 ? c + 1 : -1;
            for (int d = -20; d < -8; d++)
                river.Filled[At(x, d)] = -0.6f;
        }
        float[] builds = river.Sheet(river.Plains(), Over((k, x) => 1f), out _, out _);
        for (int d = -12; d < -4; d++)
            Assert.True(Mathf.Abs(builds[At(30, d + 1)] - builds[At(30, d)]) < 0.25f, $"step at {d}: {builds[At(30, d)]} to {builds[At(30, d + 1)]}");
    }

    [Fact]
    public void TheFloodLaws()
    {
        // Small streams flood many times their bankfull flow, great rivers less so (Sherwood and Huitger 2005).
        Assert.True(Principles.Floods.HundredYearGrowth(1.0, 1.5) > Principles.Floods.HundredYearGrowth(200.0, 1.5));
        // The stage solves the 100-year flood: without a plain, (1 + y)^(5/3) = growth.
        double growth = Principles.Floods.HundredYearGrowth(50.0, 1.5), rise = Principles.Floods.StageRise(2.0, 50.0, 0.0, 1.5);
        Assert.Equal(growth, Math.Pow(1 + rise * Math.Log(100.0 / 1.5) / 2.0, 5.0 / 3.0), 6);
        Assert.True(Principles.Floods.StageRise(2.0, 50.0, 5.0, 1.5) < rise, "a wide plain takes the water at a lower level");
        // dz/dt = a N0 exp(-z / s): the height at 11,700 years solves it.
        double z = Principles.Floods.BankHeight(0.005, 1 / 1.5, 11700, 0.3), dz = Principles.Floods.BankHeight(0.005, 1 / 1.5, 11701, 0.3) - z;
        Assert.Equal(0.005 / 1.5 * Math.Exp(-z / 0.3), dz, 7);
        Assert.Equal(0.0, Principles.Floods.BankHeight(0.0, 1 / 1.5, 11700, 0.3));
        Assert.Equal(0.1 * 0.5 / 0.01, Principles.SedimentTransport.SettlingLength(0.1, 0.5, 0.01), 9);
        foreach (double plain in new[] { 0.0, 5.0, 40.0 })
            Assert.Equal(Principles.Floods.StageRise(2.0, 50.0, plain, 1.5), Principles.Floods.StageRiseFloat(2f, 50f, (float)plain, 1.5f), 4);
        Assert.Equal(z, Principles.Floods.BankHeightFloat(0.005f, 1 / 1.5f, 11700f, 0.3f), 4);
        // The sheet: a level is the mean of its neighbours; a settling grain beside a straight bank thins as exp(-x / L).
        Assert.Equal(2.5f, Principles.Floods.SheetPointFloat(10f, 4f, float.PositiveInfinity));
        float at = Principles.Floods.SheetPointFloat(2f + (float)(Math.Exp(1 / 20.0) + Math.Exp(-1 / 20.0)), 4f, 20f);
        Assert.Equal(1f, at, 4);
        Assert.Equal(0f, Principles.Floods.ReachesFloat(-1f));
        Assert.Equal(1f, Principles.Floods.ReachesFloat(0f));
        Assert.Equal(1f, Principles.Floods.ReachesFloat(1f));
    }
}
