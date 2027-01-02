using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// The hydraulic quantities of a routed network, defined once (tools/Docs/HYDRO-UNIFICATION.md, E2): the slope of a reach, the
/// speed the water runs at (P4, Manning) and the momentum it carries (P5). Impact, the sediment budget, Spread, the channel
/// shape and the confluence zones each used to rebuild their own copy; they all call these functions now. Game-free (cells
/// are indices into row-major arrays of width <c>sizeX</c>), so unit tests can run them.
/// </summary>
/// <remarks>
/// Step S2a is a pure extraction: every function here is the old inline code, moved, so results are unchanged. The
/// definitions that still differ between consumers (Impact reads the slope upstream, the budget the slope downstream) are
/// separate functions on purpose, until step S2b picks one.
/// </remarks>
public static class Hydraulics
{
    /// <summary>Gravity (m / s^2), for the critical speed sqrt(g d); the value lives in <see cref="Principles.PhysicalConstants"/>.</summary>
    public const float Gravity = (float)Principles.PhysicalConstants.Gravity;

    /// <summary>Cells downstream over which the transport slope is read (single D8 steps across filled flats are nearly zero).</summary>
    public const int TransportSteps = 5;

    /// <summary>
    /// A graded bed never rises downstream (invariant 1): deposits raise a reach together with the reach above it, so a deposit
    /// cannot stand higher than the bed upstream and dam it into a lake (#217: the feedback passes raised the lower valley of a
    /// world river above its upper reaches, drowning the river). Caps <paramref name="rises"/> in place: each way's receiver
    /// (<paramref name="receiver"/> and <paramref name="secondary"/>, which may be null) rises at most to its donor's raised
    /// surface. <paramref name="cells"/> must be ordered highest first, so every donor is final before its receiver is reached.
    /// The law is about the water's surface. A bed under still water (<paramref name="underWater"/>, optional) lies below a surface
    /// that does not rise with it, so its deposit cannot dam the reach above: its surface stays where it is for the cells below
    /// it, and its own rise is not capped here (the room under the still water limits it).
    /// </summary>
    /// <param name="handOver">Cells whose water is a river's (<see cref="RiverBodies"/>), or null: their surface is that river's own,
    /// so they limit nothing themselves; the reach above the bank limits them and the river they hand to.</param>
    public static void GradeRises(List<int> cells, int[] receiver, int[] secondary, float[] surface, float[] rises, bool[] underWater = null,
        bool[] handOver = null)
    {
        foreach (int c in cells)
        {
            if (handOver != null && handOver[c])
                continue;
            float top = underWater != null && underWater[c] ? surface[c] : surface[c] + rises[c];
            int r = receiver[c];
            CapRise(r, top, surface, rises, underWater);
            for (; handOver != null && r >= 0 && handOver[r]; r = receiver[r])
                CapRise(receiver[r], top, surface, rises, underWater);
            if (secondary != null)
                CapRise(secondary[c], top, surface, rises, underWater);
        }
    }

    /// <summary>
    /// The same law where a river enters the map: the reach above its first cell lies beyond the map's edge, so nothing on the map limits what that
    /// cell lays, and a river that drops a little of its load there would stand on a heap of its own (issue 391: 6 m, and a fall of 6 m behind it).
    /// Caps <paramref name="room"/> in place: the surface rises no higher than the river came in at.
    /// </summary>
    /// <param name="entersAt">The level of the water each river enters the map with, by the cell it enters at.</param>
    public static void RoomAtEntries(IReadOnlyDictionary<int, float> entersAt, float[] surface, float[] room)
    {
        foreach (KeyValuePair<int, float> entry in entersAt)
            room[entry.Key] = Mathf.Min(room[entry.Key], Principles.SedimentBudget.GradedRiseFloat(entry.Value, surface[entry.Key]));
    }

    private static void CapRise(int r, float top, float[] surface, float[] rises, bool[] underWater)
    {
        if (r >= 0 && underWater != null && underWater[r])
            return;
        if (r >= 0 && surface[r] + rises[r] > top)
            rises[r] = Principles.SedimentBudget.GradedRiseFloat(top, surface[r]);
    }

    /// <summary>
    /// Length of the step from <paramref name="from"/> to <paramref name="to"/>, in cells: 1 to a neighbour side by side, 1.414 to a
    /// diagonal one, the straight distance where the water is handed over a river's width or leaves over its bank (<see cref="RiverBodies"/>).
    /// </summary>
    public static float StepLength(int from, int to, int sizeX)
    {
        int dx = to % sizeX - from % sizeX, dz = to / sizeX - from / sizeX;
        if (RiverBodies.Adjacent(from, to, sizeX))
            return dx != 0 && dz != 0 ? 1.414f : 1f;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>The unit vector of the step from <paramref name="from"/> to <paramref name="to"/>: a neighbour, or the river cell it is handed over to.</summary>
    public static Vector2 Step(int from, int to, int sizeX) =>
        new Vector2(to % sizeX - from % sizeX, to / sizeX - from / sizeX).normalized;

    /// <summary>
    /// The water's drop per cell over the next <paramref name="steps"/> receivers of <paramref name="c"/> (never negative), or up
    /// to the first cell marked in <paramref name="stopAt"/> (base level): the reach it runs down. With
    /// <see cref="TransportSteps"/> it is the transport slope of the budget and the shape; with every cell and base level it is
    /// the mean slope of the whole reach a river entering at <paramref name="c"/> runs down.
    /// </summary>
    public static float ReachSlope(int c, int[] receiver, float[] filled, int sizeX, int steps = TransportSteps, bool[] stopAt = null)
    {
        int d = c;
        float run = 0f;
        for (int s = 0; s < steps && receiver[d] >= 0 && (stopAt == null || !stopAt[d]); s++)
        {
            int r = receiver[d];
            run += StepLength(d, r, sizeX);
            d = r;
        }
        return run > 0f ? Mathf.Max(0f, filled[c] - filled[d]) / run : 0f;
    }

    /// <summary>
    /// The speed (m / s) of water of <paramref name="depth"/> down <paramref name="slope"/> (P4): Manning,
    /// u = d^(2/3) S^(1/2) / n, at most the critical speed sqrt(g d) (rivers rarely run supercritical).
    /// </summary>
    public static float Speed(float depth, float slope, float manningN)
    {
        // The 0.01 depth floor stays here: this wrapper promises a non-zero speed; Principles returns 0 at depth 0.
        return (float)Principles.FlowResistance.Speed(Mathf.Max(depth, 0.01f), slope, manningN);
    }

    /// <summary>
    /// The direction the water carries into each cell (P5): the discharge-weighted sum of the steps it took in, down the
    /// receivers (each step averaged with the momentum arriving at its cell, so it follows the flow's bends). Cells are
    /// ordered highest first, so donors come before their receivers; <c>Vector2.zero</c> where no water arrives.
    /// With <paramref name="secondary"/> and <paramref name="secondaryShare"/> (the routing's splits) a split cell sends its
    /// second way the share of its water that takes it, re-aimed along that way's own step, and the receiver the rest (S2b);
    /// without them every cell sends all its water down its receiver (the form Spread used before S2b).
    /// </summary>
    public static Vector2[] Momentum(List<int> cells, int[] receiver, float[] discharge, int sizeX, int[] secondary = null, float[] secondaryShare = null,
        bool[] handOver = null)
    {
        var momentum = new Vector2[receiver.Length];
        foreach (int c in cells)
        {
            int r = receiver[c];
            if (r < 0)
                continue;
            float share = 0f;
            if (secondary != null && secondaryShare != null && secondary[c] >= 0)
            {
                share = secondaryShare[c];
                Carry(momentum, c, secondary[c], discharge[c] * share, sizeX);
            }
            Carry(momentum, c, r, discharge[c] * (1f - share), sizeX, handOver != null && handOver[c]);
        }
        return momentum;
    }

    /// <summary>Adds the momentum the water of <paramref name="from"/> carries into its neighbour <paramref name="to"/>: its step, averaged with what arrived at <paramref name="from"/>, times <paramref name="weight"/>.</summary>
    /// <param name="keeps">The water is handed over to the river it lies in (<see cref="RiverBodies"/>): it keeps the direction it arrived with.</param>
    private static void Carry(Vector2[] momentum, int from, int to, float weight, int sizeX, bool keeps = false)
    {
        if (keeps && momentum[from] != Vector2.zero)
        {
            momentum[to] += momentum[from].normalized * weight;
            return;
        }
        Vector2 step = Step(from, to, sizeX);
        Vector2 carried = momentum[from] == Vector2.zero ? step : momentum[from].normalized;
        momentum[to] += (carried + step).normalized * weight;
    }

    /// <summary>
    /// What the tributaries of each junction push sideways (S2b, join weight): the momentum every non-main arrival brings, less the
    /// part along the main stem's own direction. A tributary of discharge Q_t joining at the angle theta to the main stem brings
    /// Q_t cos(theta) along the stem, which adds to its momentum, and Q_t sin(theta) across it, which the stem cannot take
    /// without being pushed: that lost cross component is what deflects the main stem here (and what slows the water so the
    /// junction's load settles: step S5 reads the same vector). The result is that cross momentum summed over the tributaries
    /// (discharge units, pointing to the tributary's side). <paramref name="mainDirection"/> receives the unit direction of the
    /// main stem alone (tributaries ignored; <c>zero</c> where a cell has no main donor). <paramref name="total"/> is
    /// <see cref="Momentum"/> of the same network. A cell's main stem is the donor <paramref name="main"/> names.
    /// </summary>
    public static Vector2[] JoinPush(List<int> cells, int[] receiver, int[] main, float[] discharge, int sizeX, int[] secondary, float[] secondaryShare,
        Vector2[] total, out Vector2[] mainDirection, bool[] handOver = null)
    {
        var stem = new Vector2[receiver.Length];
        var brought = new Vector2[receiver.Length];
        void Arrive(int from, int to, float weight, bool isMain)
        {
            Vector2 step = Step(from, to, sizeX);
            if (isMain)
                stem[to] = ((stem[from] == Vector2.zero ? step : stem[from]) + step).normalized;
            // Water handed over to the river it lies in brings the direction it arrived with, not the hand-over's (issue #403).
            else if (handOver != null && handOver[from] && total[from] != Vector2.zero)
                brought[to] += total[from].normalized * weight;
            else
                brought[to] += ((total[from] == Vector2.zero ? step : total[from].normalized) + step).normalized * weight;
        }
        foreach (int c in cells)
        {
            int r = receiver[c];
            if (r < 0)
                continue;
            float share = secondary != null && secondaryShare != null && secondary[c] >= 0 ? secondaryShare[c] : 0f;
            if (share > 0f)
                Arrive(c, secondary[c], discharge[c] * share, false);
            Arrive(c, r, discharge[c] * (1f - share), main[r] == c);
        }
        var push = new Vector2[receiver.Length];
        for (int i = 0; i < push.Length; i++)
        {
            if (stem[i] != Vector2.zero && brought[i] != Vector2.zero)
                push[i] = brought[i] - stem[i] * Vector2.Dot(brought[i], stem[i]);
        }
        mainDirection = stem;
        return push;
    }

    /// <summary>
    /// The speed each channel cell runs at (S2b, one slope; momentum balance, #262): the water arrives with the discharge-weighted
    /// speed of its donors (momentum kept where flows join, <see cref="Principles.FlowMomentum.JoinedSpeed"/>) and the bed pulls it
    /// towards the uniform (Manning, critical-capped) speed of this cell over the step it took in
    /// (<see cref="Principles.FlowMomentum.SpeedAfterStep"/>): it slows gradually where the channel gets shallower or flatter and
    /// speeds up gradually where it gets steeper, so wide deep rivers keep their speed further. A cell no water arrives at starts
    /// at its uniform speed. Every donor counts: a cell hands its water (<paramref name="discharge"/>) and speed on to its
    /// receiver and, at a split, the <paramref name="secondaryShare"/> of it to its <paramref name="secondary"/> way. Cells are
    /// ordered highest first. Where <paramref name="flow"/> knows a cell's own water (rivers), its speed is that water over its depth
    /// (<see cref="RiverFlow.SpeedAt"/>, issue 275); the balance above is for cells without one (seeps) and for callers that give none.
    /// </summary>
    public static float[] Speeds(List<int> cells, int[] receiver, int[] secondary, float[] secondaryShare, float[] discharge, float[] filled,
        float[] depth, int sizeX, float manningN, RiverFlow flow = null)
    {
        var speeds = new float[filled.Length];
        var sumQ = new float[filled.Length];
        var sumQu = new float[filled.Length];
        var sumQLength = new float[filled.Length];
        // The place for the spreading step into still water (water drags more water along as it widens) if that is ever added.
        void Hand(int from, int to, float q)
        {
            sumQ[to] += q;
            sumQu[to] += q * speeds[from];
            sumQLength[to] += q * StepLength(from, to, sizeX);
        }
        foreach (int c in cells)
        {
            float uniform = Speed(depth[c], ReachSlope(c, receiver, filled, sizeX), manningN);
            float speed = uniform;
            if (sumQ[c] > 0f)
            {
                float incoming = (float)Principles.FlowMomentum.JoinedSpeed(sumQu[c], sumQ[c]);
                float step = sumQLength[c] / sumQ[c];
                float d = Mathf.Max(depth[c], 0.01f);
                speed = (float)Principles.FlowMomentum.SpeedAfterStep(incoming, uniform, d, Principles.FlowResistance.DragCoefficient(d, manningN), step);
            }
            if (flow != null && flow.PerWidth[c] > 0f)
                speed = flow.SpeedAt(c, depth[c]);
            speeds[c] = speed;
            float share = secondary != null && secondaryShare != null && secondary[c] >= 0 ? secondaryShare[c] : 0f;
            if (receiver[c] >= 0)
                Hand(c, receiver[c], discharge[c] * (1f - share));
            if (share > 0f)
                Hand(c, secondary[c], discharge[c] * share);
        }
        return speeds;
    }

    /// <summary>Downstream direction of each channel cell, averaged over a few steps up and down the channel.</summary>
    public static Vector2[] Directions(List<int> cells, int[] receiver, int[] main, int sizeX, int steps, bool[] handOver = null)
    {
        var direction = new Vector2[receiver.Length];
        Vector2 At(int c) => new Vector2(c % sizeX, c / sizeX);
        foreach (int c in cells)
        {
            int down = c, up = c;
            for (int s = 0; s < steps; s++)
            {
                // Not across a hand-over into a river (RiverBodies): that link is no stretch of this channel's course.
                if (receiver[down] >= 0 && (handOver == null || !handOver[down]))
                    down = receiver[down];
                if (main[up] >= 0)
                    up = main[up];
            }
            Vector2 v = At(down) - At(up);
            direction[c] = v == Vector2.zero ? Vector2.zero : v.normalized;
        }
        return direction;
    }

    /// <summary>
    /// (D5, #186) Channel cells along one centre line whose water level stands higher than the level of the cell immediately
    /// upstream: the feedback passes raise beds after the water levels were chosen, and the never-rising profile must survive
    /// that; the summary line's K, expected 0.
    /// Walks the centre line as the downhill invariant does: one-metre steps, only cells of this channel, comparing neighbours;
    /// cells without a water level (NaN, not carved) never count and are not compared across.
    /// </summary>
    public static int WaterLevelClimbs(List<Vector2> main, int[] channelOf, int channel, float[] waterLevel, int sizeX, int sizeZ, float tolerance)
    {
        int climbs = 0, prev = -1;
        for (int i = 0; i + 1 < main.Count; i++)
        {
            Vector2 a = main[i], b = main[i + 1];
            float segment = (b - a).magnitude;
            for (float t = 0f; t <= segment + 1e-3f; t += 1f)
            {
                float s = Mathf.Clamp01(t / Mathf.Max(segment, 1e-3f));
                int x = (int)(a.x + (b.x - a.x) * s), y = (int)(a.y + (b.y - a.y) * s);
                if (x < 0 || y < 0 || x >= sizeX || y >= sizeZ)
                    continue;
                int index = y * sizeX + x;
                if (channelOf[index] != channel || index == prev)
                    continue;
                if (prev >= 0 && !float.IsNaN(waterLevel[prev]) && !float.IsNaN(waterLevel[index])
                    && waterLevel[index] > waterLevel[prev] + tolerance)
                    climbs++;
                prev = index;
            }
        }
        return climbs;
    }
}
