using System.Collections.Generic;
using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// Junctions of moving water (#20): wherever a tributary joins a channel, the flow slows in the corner it enters at and in a
/// separation zone along its bank below, and speeds up along the far bank through the narrowed flow, with a scour hole at the
/// junction. Capacity follows the local speed (P7), so the river drops more of its load there and the scour
/// deepens the bed; nothing is drawn. Every junction uses the same rules, sized by its width, discharge share and angle.
/// </summary>
public class ConfluenceZones
{
    /// <summary>Share of the channel's width (0..1) taken by slow water at each channel cell; 0 away from junctions.</summary>
    public float[] SlowShare;

    /// <summary>Unit vector toward the bank the slow water lies along (the tributary's side). What the river drops is not laid by it: on wide rivers
    /// the moving bed places the bars.</summary>
    public Vector2[] SlowSide;

    /// <summary>Multiplier on channel depth (1 away from junctions).</summary>
    public float[] Scour;

    /// <summary>The slow water's speed as a share of the reach's, squared: (v / v_mean)^2, as the stress on its bed goes. The sand it carries is worked out from it (<see cref="Principles.MovingBed.SandAtSpeedRatio"/>).</summary>
    public float SlowCapacity;

    /// <summary>Per cell, the slow water's squared speed share (u_slow / u_reach)^2 from the junction's lost cross momentum (S5); null where <see cref="SlowCapacity"/> applies everywhere.</summary>
    public float[] SlowCapacityAt;

    public int Junctions;

    /// <summary>The cell below each junction that shaped zones (parallel to <see cref="JunctionWidths"/>), for the audit.</summary>
    public List<int> JunctionCells = new List<int>();
    public List<float> JunctionWidths = new List<float>();
    public float Strongest;
}

/// <summary>What the junction invariant (10, CONFLUENCE-ZONES acceptance) found on the final network.</summary>
public class JunctionAudit
{
    /// <summary>Junctions of moving water, and those where the joined channel is narrower than the widest arm (#220).</summary>
    public int Joins, Narrowed;

    public float WorstWidthRatio = 1f;
    public int WorstWidthCell = -1;

    /// <summary>Junctions that shaped zones, those whose scour is not deepest at the junction, and those that laid no deposit in their zone.</summary>
    public int Zoned, ScourOffCentre, NoDeposit;

    /// <summary>Junctions whose scour hole is at least half as deep again as the reach (scour factor 1.5 or more).</summary>
    public int Holes;

    /// <summary>Deposit (budget units) laid in the junction zones (two joined widths below each junction) and on the whole network.</summary>
    public float DepositAtJoins, DepositTotal;
}
