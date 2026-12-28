using System;
using LivingLandscapes.Geology;

namespace LivingLandscapes.Tests;

/// <summary>The graded slope a test's entering river is loaded on.</summary>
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
}
