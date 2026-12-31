using System;
using System.Collections.Generic;
using LivingLandscapes.Geology;

namespace LivingLandscapes.Tests;

/// <summary>What loads a test's river: the slope it enters on, and ground its water cuts loose on the way.</summary>
internal static class RiverSlopes
{
    /// <summary>
    /// A river in balance with the test's own ground: its graded slope is the mean slope of the reach it enters, so what it brings
    /// is what that reach can carry. For tests about what happens to a load; what the load is has its own tests
    /// (<see cref="RiverEntryLoadTests"/>).
    /// </summary>
    public static Func<float, float> InBalance(int[] receiver, float[] filled, float[] inflow, bool[] baseLevel, int sizeX)
    {
        int entry = Array.FindIndex(inflow, q => q > 0f);
        return _ => entry < 0 ? 0f : Hydraulics.ReachSlope(entry, receiver, filled, sizeX, filled.Length, baseLevel);
    }

    /// <summary>
    /// The same river on uneven ground: every cell carries the flow it was given (its speed times its depth), at the depth that flow takes on
    /// the reach's slope and no deeper than it was given (<see cref="RiverFlow"/>, issue 275), so it runs faster and shallower where the
    /// ground is steep. A river with one speed on every slope would carry the same sand everywhere (issue 458).
    /// </summary>
    public static void RunWithTheGround(IEnumerable<int> cells, int[] receiver, float[] filled, float[] speed, float[] depth, int sizeX)
    {
        foreach (int c in cells)
        {
            float flow = speed[c] * depth[c];
            depth[c] = Math.Min(depth[c], Principles.FlowResistance.DepthForFlowFloat(flow, Hydraulics.ReachSlope(c, receiver, filled, sizeX),
                (float)Principles.FlowResistance.DefaultManningN));
            speed[c] = flow / depth[c];
        }
    }

    /// <summary>
    /// Ground the water cuts away along each channel cell (the walk's gouged ground), 4% of its stream power: a source of every grain
    /// size whatever the water already carries, for tests that need all sizes on the move. The bed itself supplies only water with
    /// room for more (<see cref="RiverEntryLoadTests"/>).
    /// </summary>
    public static float[] CutBanks(IEnumerable<int> cells, int[] receiver, float[] filled, float[] discharge, bool[] baseLevel, int sizeX)
    {
        var cut = new float[receiver.Length];
        foreach (int c in cells)
            if (baseLevel == null || !baseLevel[c])
                cut[c] = 0.04f * discharge[c] * Hydraulics.ReachSlope(c, receiver, filled, sizeX);
        return cut;
    }
}
