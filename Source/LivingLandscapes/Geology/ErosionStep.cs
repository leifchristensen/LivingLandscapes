using UnityEngine;

namespace LivingLandscapes.Geology
{
    /// <summary>
    /// The erosion model's routing and stream-power step, moved out of <see cref="LandscapeGenerator"/> unchanged so tests can run
    /// them without the game (L15 round 3, #305: the outlet of a walled-in river exit is incised by this step). The arithmetic is
    /// float on purpose (issue #262): the loop runs hundreds of times and routes water by comparing heights, so evaluating it in
    /// double flips routing and changes maps at fixed seeds.
    /// </summary>
    public static class ErosionStep
    {
        private static readonly int[] DX = { 1, 1, 0, -1, -1, -1, 0, 1 };
        private static readonly int[] DZ = { 0, 1, 1, 1, 0, -1, -1, -1 };
        private static readonly float[] Dist = { 1f, 1.4142135f, 1f, 1.4142135f, 1f, 1.4142135f, 1f, 1.4142135f };

        /// <summary>Each non-outlet cell's receiver: the neighbour down the steepest slope of <paramref name="filled"/> (-1 if none).</summary>
        public static void SteepestReceivers(float[] filled, bool[] outlet, int gx, int gz, int[] receiver, float[] receiverDist)
        {
            for (int c = 0; c < receiver.Length; c++)
            {
                receiver[c] = -1;
                if (outlet[c])
                    continue;
                int cx = c % gx, cz = c / gx;
                float best = 0f;
                for (int d = 0; d < 8; d++)
                {
                    int nx = cx + DX[d], nz = cz + DZ[d];
                    if (nx < 0 || nz < 0 || nx >= gx || nz >= gz)
                        continue;
                    int nb = nz * gx + nx;
                    float slope = (filled[c] - filled[nb]) / Dist[d];
                    if (slope > best)
                    {
                        best = slope;
                        receiver[c] = nb;
                        receiverDist[c] = Dist[d];
                    }
                }
            }
        }

        /// <summary>
        /// Stream-power incision (P2), implicit in the receiver's new height (Braun and Willett 2013, unconditionally stable), over the
        /// first <paramref name="count"/> cells of <paramref name="stack"/> (ordered from base level upstream). <paramref name="eroded"/>
        /// receives what each cell lost; cutting into a cell removes its <paramref name="deposited"/> first.
        /// </summary>
        public static void Incise(float[] h, int[] receiver, float[] receiverDist, float[] area, float[] rockK, int[] stack, int count,
            float erodibility, float areaExponent, float[] eroded, float[] deposited)
        {
            System.Array.Clear(eroded, 0, eroded.Length);
            for (int k = 0; k < count; k++)
            {
                int c = stack[k];
                int r = receiver[c];
                // Still water (S <= 0, a hollow routed over its fill toward the rim) does not erode (P2); the implicit step would
                // otherwise raise the cell toward its receiver, filling hollows with ground from nowhere.
                if (r < 0 || h[c] <= h[r])
                    continue;
                // Stream power (P2), the law of StreamPowerErosion.Incision and ImplicitStep, kept as float arithmetic on
                // purpose: this loop runs hundreds of times and routes water by comparing heights, so a 1-ulp difference
                // (double evaluation, commit 0d69529) flips routing and changes the map at fixed seeds. See issue #262.
                float f = erodibility * rockK[c] * Mathf.Pow(area[c], areaExponent) / receiverDist[c];
                float before = h[c];
                h[c] = (h[c] + f * h[r]) / (1f + f);
                eroded[c] = Mathf.Max(0f, before - h[c]);
                // Cutting into a cell removes its deposit first.
                deposited[c] = Mathf.Max(0f, deposited[c] - eroded[c]);
            }
        }
    }
}
