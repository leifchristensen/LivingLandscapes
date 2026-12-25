using UnityEngine;
using Verse;

namespace LivingLandscapes.Geology;

/// <summary>Tuning for soil depth and bedrock exposure, set on the soil depth layer Def in XML. Lengths in metres.</summary>
public class SoilModelExtension : DefModExtension
{
    /// <summary>Soil depth on level, well-drained ground.</summary>
    public float baseSoilDepth = 1.2f;

    /// <summary>Slope (rise over run) at which no soil can stay: bare rock face. 0.84 is about 40 degrees.</summary>
    public float bareRockSlope = 0.84f;

    /// <summary>Extra soil in hollows and valley floors, where creep and wash collect it (fraction of base depth).</summary>
    public float hollowBonus = 1.0f;

    /// <summary>Soil missing on crests and noses, where it is shed (fraction of base depth).</summary>
    public float crestLoss = 0.5f;

    /// <summary>
    /// Soil depth multiplier on the weakest and the strongest rock: weak rock weathers into deep soil, strong rock
    /// stays bare, so hard beds show as rock ridges.
    /// </summary>
    public float soilOnWeakRock = 1.5f;
    public float soilOnStrongRock = 0.3f;

    /// <summary>
    /// The rock's effect on soil depth grows with slope over this range (rise over run): on level ground soil weathers in
    /// place and covers any rock, so a hard bed shows as bare rock only where it cuts a slope. With near-horizontal beds
    /// that draws the bands of rock along the contours.
    /// </summary>
    public FloatRange rockEffectSlope = new FloatRange(0.03f, 0.25f);

    /// <summary>
    /// Bare-rock slope multiplier on the weakest and strongest rock: strong rock weathers too slowly to keep soil on
    /// moderate slopes, so it is bare at gentler slopes than weak rock.
    /// </summary>
    public float bareSlopeOnWeakRock = 1.3f;
    public float bareSlopeOnStrongRock = 0.5f;

    /// <summary>Below this soil depth bedrock is bare (ground rules: RockDepth, RockDistance).</summary>
    public float rockWallDepth = 0.05f;

    /// <summary>Metres of bare rock from soil at which ground becomes mountain (the ground rules' mountain class).</summary>
    public float mountainDepth = 4f;

    /// <summary>
    /// Passes (without a Z-level mod a ridge, bluff or canyon rim must not cut a map in two): every walkable area of at least
    /// this share of the map is joined to the largest by a col, the cheapest way over the rock, preferring thin rock and
    /// gentle climbs. The col is mountain rock thinned to bare rock (walkable); it widens wherever the rock beside it is no
    /// thicker, so it follows the terrain, at least one cell wide. Smaller pockets stay hidden in the rock. 0: no passes.
    /// </summary>
    public float passMinAreaShare = 0.05f;

    /// <summary>Path cost per metre of rock crossed and per metre climbed, against 1 per cell of open ground.</summary>
    public float passRockCost = 3f;
    public float passClimbCost = 2f;

    /// <summary>How far (cells) a col may widen to each side into rock no thicker than itself.</summary>
    public int passWiden = 2;
}

/// <summary>
/// Soil depth from landform: soil thins with slope (none stays above the bare-rock slope), collects where flow
/// converges (hollows, valley floors) and is shed from divergent crests. A standard steady-state hillslope
/// approximation; exact soil production models can replace it without changing callers.
/// </summary>
public static class SoilModel
{
    /// <summary>Share of the land (cells not under the sea) that stands as mountain rock, from each cell's distance to soil in cells.</summary>
    public static float RockShare(float[] depthCells, float cellSize, SoilModelExtension p, bool[] sea)
    {
        int rock = 0, land = 0;
        for (int i = 0; i < depthCells.Length; i++)
        {
            if (sea != null && sea[i])
                continue;
            land++;
            if (depthCells[i] * cellSize >= p.mountainDepth)
                rock++;
        }
        return rock / (float)Mathf.Max(land, 1);
    }

    /// <param name="slope">Slope of the landform (LL_Slope).</param>
    /// <param name="area">Upslope area of each cell, in cells (<see cref="GridMath.FlowAccumulationMfd"/>).</param>
    /// <param name="rockStrength">Rock strength (0..1) per cell, or null when unknown (no rock effect).</param>
    public static float[] SoilDepth(float[] slope, float[] area, float cellSize, SoilModelExtension p, float[] rockStrength = null)
    {
        var soil = new float[slope.Length];
        for (int i = 0; i < soil.Length; i++)
        {
            float gradient = slope[i] / cellSize;
            // 0 on divergent crests (area ~1 cell), 1 in strongly convergent hollows (area >= 1000 cells).
            float convergence = Principles.SoilProduction.ConvergenceFloat(area[i], 3f);
            float strength = rockStrength == null ? -1f : rockStrength[i];
            float bareSlope = strength < 0f ? p.bareRockSlope : p.bareRockSlope * Mathf.Lerp(p.bareSlopeOnWeakRock, p.bareSlopeOnStrongRock, strength);
            float onSlope = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(p.rockEffectSlope.min, p.rockEffectSlope.max, gradient));
            float rock = strength < 0f ? 1f : Mathf.Lerp(1f, Mathf.Lerp(p.soilOnWeakRock, p.soilOnStrongRock, strength), onSlope);
            soil[i] = Principles.SoilProduction.StandInDepthFloat(p.baseSoilDepth, convergence, p.hollowBonus, p.crestLoss, gradient, bareSlope, rock);
        }
        return soil;
    }
}
