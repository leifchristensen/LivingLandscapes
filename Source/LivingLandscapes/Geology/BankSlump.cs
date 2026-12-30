using System;
using System.Collections.Generic;

namespace LivingLandscapes.Geology;

/// <summary>Strength of river banks against slumping (<see cref="BankSlump"/>): how well each material holds together.</summary>
public class BankSlumpSettings
{
    public bool enabled = true;

    /// <summary>
    /// Cohesion (kPa) of soil and river sediment in a bank with plants on it. Whole banks of rivers under grass to woodland back-calculate
    /// to 1.0 to 4.5 kPa (Eaton 2006, after Hey and Thorne 1986); clay banks hold more (12 kPa in Lawler 1995). Assumption: 5.
    /// </summary>
    public float soilCohesion = 5f;

    /// <summary>Cohesion (kPa) of loose beach sand: none.</summary>
    public float sandCohesion;

    /// <summary>Unit weight (kN/m3) of wet soil.</summary>
    public float soilUnitWeight = 18f;
}

/// <summary>
/// Undercut banks fall (issue #447). A river's bank stands as a steep face only as high as its material holds together
/// (<see cref="Principles.SlopeStability.StandingBankHeight"/>). A higher one falls, the river carries the fallen ground away, and
/// the bank is left at the angle its loose ground rests at. The rock under it stands: even very poor rock (59 kPa and more by Hoek's
/// equation 17) holds a face of about 8 m, common rock tens of metres, and the mountainsides above belong to the landscape model,
/// whose distances are compressed to the map: judged as they stand in map cells they would all come down. The bank under the water is part of the bed's own form (<see cref="RiverBedForm"/>), so the face counts from the water's level up.
/// </summary>
public static class BankSlump
{
    private static readonly float LooseGrade = (float)Math.Tan(Principles.SlopeStability.ReposeAngleDegrees * Math.PI / 180.0);

    /// <summary>Lowers the banks that cannot stand and adds the ground that fell to the load of the river cell it fell into.</summary>
    /// <param name="river">Per map cell the channel cell whose water covers it; -1: dry.</param>
    /// <param name="level">Per channel cell its water level (m).</param>
    /// <param name="height">Ground (m); lowered.</param>
    /// <param name="loose">Thickness (m) of soil and sediment on the rock, per cell.</param>
    /// <param name="sand">Loose beach sand; null: none.</param>
    /// <param name="held">Cells that are not a river's bank (the sea, lakes).</param>
    /// <param name="fallen">Metres of ground per channel cell, added to.</param>
    /// <returns>Cells lowered.</returns>
    public static int Apply(int[] river, float[] level, float[] height, float[] loose, bool[] sand, Func<int, bool> held,
        int sizeX, int sizeZ, float cellSize, BankSlumpSettings p, float[] fallen)
    {
        int n = height.Length;
        // The slope a failed bank is left with, spreading up from the water: the lowest reaches each cell first.
        var open = new PriorityQueue<(int cell, float top, int into), float>();
        bool Dry(int i) => river[i] < 0 && !held(i);
        // The slope goes on into a cell a run away; the rock there stands up out of it.
        void Reach(int i, float from, float run, int into)
        {
            float top = Math.Max(from + LooseGrade * run, height[i] - loose[i]);
            if (top < height[i])
                open.Enqueue((i, top, into), top);
        }
        for (int i = 0; i < n; i++)
        {
            if (!Dry(i))
                continue;
            ForEachAround(i, sizeX, sizeZ, (nb, step) =>
            {
                if (river[nb] < 0 || held(nb))
                    return;
                float foot = level[river[nb]], face = height[i] - Math.Max(foot, height[i] - loose[i]);
                float cohesion = sand != null && sand[i] ? p.sandCohesion : p.soilCohesion;
                if (face > Principles.SlopeStability.StandingBankHeightFloat(cohesion, p.soilUnitWeight, (float)Principles.SlopeStability.ReposeAngleDegrees))
                    Reach(i, foot, step * cellSize, river[nb]);
            });
        }
        var done = new bool[n];
        int lowered = 0;
        while (open.TryDequeue(out var next, out _))
        {
            int i = next.cell;
            if (done[i])
                continue;
            float top = next.top;
            done[i] = true;
            fallen[next.into] += height[i] - top;
            loose[i] -= height[i] - top;
            height[i] = top;
            lowered++;
            ForEachAround(i, sizeX, sizeZ, (nb, step) =>
            {
                if (!done[nb] && Dry(nb))
                    Reach(nb, top, step * cellSize, next.into);
            });
        }
        return lowered;
    }

    /// <summary>
    /// How high (m) loose ground can stand at each dry cell beside the rivers: rising from the water at the angle it rests at, over any
    /// rock that stands higher, and nowhere held to less than the face its cohesion holds up. What a flood lays keeps under it, so a
    /// bank is not built up again to a face that would fall. Infinite where no river's water is within reach.
    /// </summary>
    /// <inheritdoc cref="Apply" path="/param"/>
    public static float[] StandingSurface(int[] river, float[] level, float[] height, float[] loose, bool[] sand, Func<int, bool> held, int sizeX, int sizeZ,
        float cellSize, BankSlumpSettings p)
    {
        int n = height.Length;
        var surface = new float[n];
        var open = new PriorityQueue<(int cell, float top, float foot), float>();
        float Face(float cohesion) => Principles.SlopeStability.StandingBankHeightFloat(cohesion, p.soilUnitWeight, (float)Principles.SlopeStability.ReposeAngleDegrees);
        float soilFace = Face(p.soilCohesion), sandFace = Face(p.sandCohesion);
        var slope = new float[n];
        void Reach(int i, float from, float run, float foot)
        {
            float top = Math.Max(from + LooseGrade * run, height[i] - loose[i]);
            if (river[i] >= 0 || held(i) || top >= slope[i])
                return;
            slope[i] = top;
            surface[i] = Math.Max(top, Math.Max(foot, height[i] - loose[i]) + (sand != null && sand[i] ? sandFace : soilFace));
            open.Enqueue((i, top, foot), top);
        }
        for (int i = 0; i < n; i++)
            surface[i] = slope[i] = float.PositiveInfinity;
        for (int i = 0; i < n; i++)
        {
            if (river[i] >= 0 && !held(i))
                ForEachAround(i, sizeX, sizeZ, (nb, step) => Reach(nb, level[river[i]], step * cellSize, level[river[i]]));
        }
        while (open.TryDequeue(out var next, out _))
        {
            if (next.top <= slope[next.cell])
                ForEachAround(next.cell, sizeX, sizeZ, (nb, step) => Reach(nb, next.top, step * cellSize, next.foot));
        }
        return surface;
    }

    private static void ForEachAround(int i, int sizeX, int sizeZ, Action<int, float> visit)
    {
        int x = i % sizeX, z = i / sizeX;
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = x + dx, nz = z + dz;
                if ((dx != 0 || dz != 0) && nx >= 0 && nz >= 0 && nx < sizeX && nz < sizeZ)
                    visit(nz * sizeX + nx, dx != 0 && dz != 0 ? 1.41421356f : 1f);
            }
        }
    }
}
