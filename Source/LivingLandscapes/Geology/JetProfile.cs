using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// A river jet marching into still water (issue #186, order 3a): one step = one cell = one metre. The jet spreads
/// (half-width grows at spreadRate per metre) and its speed relaxes toward the uniform Manning speed over the step.
/// Game-free: no RimWorld or Verse types.
/// </summary>
public static class JetProfile
{
    /// <summary>
    /// Fills <paramref name="speed"/> and <paramref name="halfWidth"/> (length <paramref name="steps"/>) with the jet's
    /// speed and half-width at each step. One step = one cell; <paramref name="stepMetres"/> is how many metres a cell is
    /// (1 on the map, where one cell is one metre; the erosion model's sea fill passes its own cell size). The half-width is in
    /// cells (the mouth width's unit), so the spreading is the same shape at any cell size.
    /// </summary>
    public static void March(float u0, float depth, float mouthWidth, float spreadRate, float manningN, int steps,
        float[] speed, float[] halfWidth, float stepMetres = 1f)
    {
        for (int i = 0; i < steps; i++)
            halfWidth[i] = (float)Principles.SedimentTransport.JetHalfWidth(mouthWidth, spreadRate, i);
        speed[0] = u0;
        for (int i = 1; i < steps; i++)
        {
            float v = (float)Principles.FlowMomentum.SpeedAfterStep(speed[i - 1], 0, depth,
                Principles.FlowResistance.DragCoefficient(depth, manningN), stepMetres);
            speed[i] = (float)Principles.FlowMomentum.SpreadingSpeed(v, halfWidth[i - 1], halfWidth[i]);
        }
    }

    /// <summary>
    /// Settles the jet's load along its length: each step lays down a share of what remains suspended,
    /// share = Settled(1, 0, 1, lengthAtSpeed(speed[i])) = 1 - exp(-1 / length). Returns the part still suspended after the last step.
    /// </summary>
    public static float Settle(float[] speed, int steps, System.Func<float, float> lengthAtSpeed, float[] laid)
    {
        float remaining = 1f;
        for (int i = 0; i < steps; i++)
        {
            float share = (float)Principles.SedimentTransport.Settled(1, 0, 1, lengthAtSpeed(speed[i]));
            laid[i] = remaining * share;
            remaining -= laid[i];
        }
        return remaining;
    }
}
