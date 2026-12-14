using System;
using System.Collections.Generic;

namespace LivingLandscapes.Geology;

/// <summary>What <see cref="SeaFill.Apply"/> did with a river's load. delivered = Retained + RemovedByWaves + Washload + NoRoom, always.</summary>
public sealed class SeaFillResult
{
    /// <summary>Load actually laid on the sea floor (the beds rose by exactly this much in total).</summary>
    public double Retained;
    /// <summary>Load the waves carry away (delivered minus the part the mouth keeps).</summary>
    public double RemovedByWaves;
    /// <summary>Kept load that no cell could take (no room, or the kernel was empty).</summary>
    public double NoRoom;
    /// <summary>
    /// Kept load that does not settle within the jet's reach (the settling law, P27: fine grains fall too slowly to reach the
    /// bed there): it stays suspended and leaves with the sea, as the map-drawing step's washload does. 0 unless the caller gives a
    /// settling share below 1.
    /// </summary>
    public double Washload;
    /// <summary>Cells raised in this call whose bed is now at or above L - epsT, in kernel order: candidates to become land.</summary>
    public readonly List<int> Promoted = new List<int>();
    /// <summary>Largest distance along the jet axis of a cell that received load: how far the front reached.</summary>
    public float FrontDistance;
}

/// <summary>
/// The sea keeps part of what a river delivers and lays it on the sea floor with the jet kernel, never above the room each cell has
/// (rules E4 and E6 of DELTA-MODEL-PLAN). Game-free and not called by generation yet (step D2).
/// </summary>
public static class SeaFill
{
    /// <summary>Cap on the number of times load a full cell refused is moved on to cells that still have room.</summary>
    public const int MaxFrontPasses = 64;
    /// <summary>A cell with less room than this (metres) counts as full.</summary>
    public const double FullRoom = 1e-6;
    /// <summary>Load below this is not worth another pass; it is reported as noRoom.</summary>
    public const double NegligibleLoad = 1e-12;

    /// <summary>Room (metres) a cell has between its bed and sea level L: max(0, L - bed).</summary>
    public static double Room(double level, double bed) => Principles.SedimentBudget.Room(level, bed, 0.0, 0.0);

    /// <summary>
    /// The share of the delivered load the mouth keeps (stand-in rule R27): Q_r = Q_s (1 - exp(-Q_s / Q_w)) with Q_w = waveCapacity x
    /// max(frontWidth, mouthWidth). No kink at Q_s = Q_w; Q_r is always below Q_s; with no wave capacity everything is kept.
    /// </summary>
    public static double RetainedLoad(double delivered, double waveCapacityPerWidth, double frontWidth, double mouthWidth)
    {
        if (delivered <= 0.0)
            return 0.0;
        // Wave energy 1: the per-width capacity already holds the exposure (k x 1.0 x W = k x W exactly). RetainedLoad keeps
        // everything when qw <= 0, as before.
        double qw = Principles.MouthAndShore.WaveCapacity(waveCapacityPerWidth, 1.0, Math.Max(frontWidth, mouthWidth));
        return Principles.MouthAndShore.RetainedLoad(delivered, qw);
    }

    /// <summary>
    /// Lays the kept part of <paramref name="delivered"/> on <paramref name="bed"/> (metres, below sea level; raised in place) along
    /// <paramref name="kernel"/> (cell, weight, distance along the axis; not normalised). Each pass spreads the remaining load over the
    /// cells that still have room in proportion to their weights; a cell takes min(share, room) and what it refuses is spread again, so
    /// the front advances. With <paramref name="levelPerCell"/> (one per kernel entry) each cell has its own top, <paramref name="level"/> being
    /// the default: a delta's graded top, highest at the mouth and falling to the sea level at the front. <paramref name="settlingShare"/>
    /// (0..1, default 1) is the share of the kept load that settles within the kernel's reach; the rest is <see cref="SeaFillResult.Washload"/>.
    /// Deterministic: kernel order, no random.
    /// </summary>
    public static SeaFillResult Apply(float[] bed, float level, IReadOnlyList<(int cell, float weight, float d)> kernel, double delivered,
        double waveCapacityPerWidth, double frontWidth, double mouthWidth, float epsT = 0f, float[] levelPerCell = null, double settlingShare = 1.0)
    {
        var result = new SeaFillResult();
        if (delivered <= 0.0)
            return result;
        float LevelOf(int k) => levelPerCell != null ? levelPerCell[k] : level;
        double kept = RetainedLoad(delivered, waveCapacityPerWidth, frontWidth, mouthWidth);
        result.RemovedByWaves = delivered - kept;
        // What does not settle within reach stays suspended and leaves (a NaN share settles nothing, so nothing is laid from it).
        double settles = settlingShare >= 1.0 ? 1.0 : settlingShare > 0.0 ? settlingShare : 0.0;
        result.Washload = kept - kept * settles;
        double toLay = kept - result.Washload;
        double remaining = toLay;
        var raised = new bool[kernel.Count];
        for (int pass = 0; pass < MaxFrontPasses && remaining > NegligibleLoad; pass++)
        {
            double sum = 0.0;
            for (int k = 0; k < kernel.Count; k++)
            {
                if (kernel[k].weight > 0f && Room(LevelOf(k), bed[kernel[k].cell]) > FullRoom)
                    sum += kernel[k].weight;
            }
            if (sum <= 0.0)
                break;
            double laidThisPass = 0.0;
            for (int k = 0; k < kernel.Count; k++)
            {
                int cell = kernel[k].cell;
                float top = LevelOf(k);
                double room = Room(top, bed[cell]);
                if (kernel[k].weight <= 0f || room <= FullRoom)
                    continue;
                double dz = Math.Min(remaining * kernel[k].weight / sum, room);
                float before = bed[cell];
                float after = Math.Min((float)(before + dz), top);
                bed[cell] = after;
                double actual = (double)after - before;
                if (actual <= 0.0)
                    continue;
                laidThisPass += actual;
                raised[k] = true;
                if (kernel[k].d > result.FrontDistance)
                    result.FrontDistance = kernel[k].d;
            }
            result.Retained += laidThisPass;
            remaining -= laidThisPass;
            if (laidThisPass <= 0.0)
                break;
        }
        // Beds are floats, so the laid total can exceed the load to lay by a float rounding step: it is capped here so that delivered =
        // Retained + RemovedByWaves + Washload + NoRoom closes exactly (the beds carry that rounding, far below a millimetre).
        result.Retained = Math.Min(result.Retained, toLay);
        result.NoRoom = toLay - result.Retained;
        for (int k = 0; k < kernel.Count; k++)
        {
            if (raised[k] && bed[kernel[k].cell] >= LevelOf(k) - epsT)
                result.Promoted.Add(kernel[k].cell);
        }
        return result;
    }
}
