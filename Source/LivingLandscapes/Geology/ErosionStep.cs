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
        /// Orders the cells from base level upstream (breadth-first over the receiver tree) into <paramref name="stack"/> and returns how
        /// many were ordered. A cell whose receiver chain runs into a loop is never reached, so the count is then below the cell count.
        /// </summary>
        public static int Order(int[] receiver, int[] donorCount, int[] donorStart, int[] donors, int[] stack)
        {
            int n = receiver.Length;
            System.Array.Clear(donorCount, 0, n);
            for (int c = 0; c < n; c++)
            {
                if (receiver[c] >= 0)
                    donorCount[receiver[c]]++;
            }
            donorStart[0] = 0;
            for (int c = 0; c < n; c++)
                donorStart[c + 1] = donorStart[c] + donorCount[c];
            System.Array.Clear(donorCount, 0, n);
            for (int c = 0; c < n; c++)
            {
                int r = receiver[c];
                if (r >= 0)
                    donors[donorStart[r] + donorCount[r]++] = c;
            }
            int count = 0;
            for (int c = 0; c < n; c++)
            {
                if (receiver[c] < 0)
                    stack[count++] = c;
            }
            for (int head = 0; head < count; head++)
            {
                int c = stack[head];
                for (int k = donorStart[c]; k < donorStart[c + 1]; k++)
                    stack[count++] = donors[k];
            }
            return count;
        }

        /// <summary>
        /// Water cannot circle: a loop in the receivers (only possible where a world river's fixed course meets steepest-descent routing,
        /// for example a walled-in river exit whose lowest neighbour on the filled surface is the course cell that drains into it, L15
        /// round 3, #305) is opened by the closed-basin fill. Each cell of a loop, and each cell on its way out, takes the next cell of
        /// the path whose highest point on <paramref name="filled"/> is lowest (<see cref="SpillPaths.SpillRoutes"/>) to a cell that already
        /// drains to a base level (the first <paramref name="count"/> cells of <paramref name="stack"/>, from <see cref="Order"/>). Those
        /// paths form a tree that ends in draining cells, so no loop is left; nothing else changes. Returns the number of loops opened.
        /// </summary>
        public static int BreakLoops(float[] filled, int[] receiver, float[] receiverDist, int[] stack, int count, int gx, int gz)
        {
            int n = receiver.Length;
            var drains = new bool[n];
            for (int k = 0; k < count; k++)
                drains[stack[k]] = true;
            // Find the loops: follow each undrained cell's chain until it meets a cell already seen.
            var state = new byte[n]; // 0 not seen, 1 on the chain being followed, 2 finished
            var loopCells = new System.Collections.Generic.List<int>();
            var path = new System.Collections.Generic.List<int>();
            int loops = 0;
            for (int c = 0; c < n; c++)
            {
                if (drains[c] || state[c] != 0)
                    continue;
                path.Clear();
                int x = c;
                while (x >= 0 && !drains[x] && state[x] == 0)
                {
                    state[x] = 1;
                    path.Add(x);
                    x = receiver[x];
                }
                if (x >= 0 && !drains[x] && state[x] == 1)
                {
                    loops++;
                    for (int i = path.IndexOf(x); i < path.Count; i++)
                        loopCells.Add(path[i]);
                }
                foreach (int y in path)
                    state[y] = 2;
            }
            if (loops == 0)
                return 0;
            int[] next = SpillPaths.SpillRoutes(filled, drains, gx, gz, out _);
            var rerouted = new bool[n];
            foreach (int start in loopCells)
            {
                int c = start;
                while (!drains[c] && !rerouted[c])
                {
                    rerouted[c] = true;
                    int nb = next[c];
                    receiver[c] = nb;
                    if (nb < 0)
                        break; // no draining cell reachable: the cell becomes a closed basin of its own
                    float dx = c % gx - nb % gx, dz = c / gx - nb / gx;
                    receiverDist[c] = Mathf.Sqrt(dx * dx + dz * dz);
                    c = nb;
                }
            }
            return loops;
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
                float f = Principles.StreamPowerErosion.ImplicitStepFactorFloat(erodibility * rockK[c], area[c], areaExponent, receiverDist[c]);
                float before = h[c];
                h[c] = Principles.StreamPowerErosion.ImplicitStepFloat(h[c], h[r], f);
                eroded[c] = Mathf.Max(0f, before - h[c]);
                // Cutting into a cell removes its deposit first.
                deposited[c] = Mathf.Max(0f, deposited[c] - eroded[c]);
            }
        }
    }
}
