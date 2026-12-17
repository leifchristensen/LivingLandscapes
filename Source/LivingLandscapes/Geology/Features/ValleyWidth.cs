using System;

namespace LivingLandscapes.Geology;

/// <summary>
/// How wide a world river's valley is (design PHASE2-DESIGN.md 5.1, owner decisions 2, 5 and 11): wider on flat land than in
/// mountains, wider for a big river than a small one. Game-free. The count of channel widths is the empirical relation in
/// <see cref="Principles.ChannelPlanform.ValleyWidthInChannelWidths"/>; spacing the result between 5 and 20 percent of the map
/// is map scale (a rules-register row, owner decision 11) and lives here, not in Principles.cs.
/// </summary>
public sealed class ValleyWidth
{
    /// <summary>Owner decision 5: the channel-width count at the reference gradient, and how fast it falls with steepness.</summary>
    public const double ReferenceCount = 12.5, Exponent = 0.41, MinCount = 3, MaxCount = 24;

    /// <summary>Owner decision 11: the half-strength half-width runs from this share of the map (smallest valley)...</summary>
    public const double FloorShare = 0.05;

    /// <summary>...to this share (largest), spaced by ratio and leaning wide with this exponent.</summary>
    public const double CeilingShare = 0.20, LeanExponent = 0.7;

    /// <summary>The valley footprint: half strength at this share of the outer extent (size), the falloff half-width (edge).</summary>
    public const double HalfStrengthShare = 0.6, EdgeShare = 0.4;

    private readonly double referenceGradient;
    private readonly double xMin, xMax;

    /// <param name="referenceGradient">The hillslope gradient of the reference class (SmallHills), metres per metre.</param>
    /// <param name="steepestGradient">The steepest class's gradient (Impassable): with the narrowest river, the smallest valley.</param>
    /// <param name="flattestGradient">The flattest class's gradient (Flat): with the widest river, the largest valley.</param>
    /// <param name="narrowestRiver">Channel width (map cells) of the smallest world river (a creek).</param>
    /// <param name="widestRiver">Channel width (map cells) of the largest world river (a huge river).</param>
    public ValleyWidth(double referenceGradient, double steepestGradient, double flattestGradient, double narrowestRiver, double widestRiver)
    {
        this.referenceGradient = referenceGradient;
        xMin = Count(steepestGradient) * narrowestRiver;
        xMax = Count(flattestGradient) * widestRiver;
    }

    /// <summary>The erosion model's slope exponent n: its implicit step is linear in slope (n = 1).</summary>
    public const double ModelSlopeExponent = 1;

    /// <summary>A hillslope gradient from relief over half the landform wavelength (metres per metre).</summary>
    public static double Gradient(double relief, double wavelength) => Principles.ChannelPlanform.HillslopeGradient(relief, wavelength);

    /// <summary>Valley outer extent in channel widths at hillslope gradient <paramref name="gradient"/>.</summary>
    public double Count(double gradient) =>
        Principles.ChannelPlanform.ValleyWidthInChannelWidthsAtGradient(gradient, ReferenceCount, referenceGradient, Exponent, MinCount, MaxCount);

    /// <summary>
    /// The half-strength half-width (map cells) of the valley of a river <paramref name="width"/> map cells wide at hillslope gradient
    /// <paramref name="gradient"/>, on a map <paramref name="mapWidth"/> cells wide (the shorter side).
    /// </summary>
    public double HalfStrength(double gradient, double width, double mapWidth)
    {
        double x = Count(gradient) * width;
        // Where the smallest and largest valleys coincide (a degenerate width curve) there is no spacing to place x in.
        double f = xMin > 0 && xMax > xMin ? Math.Max(0, Math.Min(1, Math.Log(x / xMin) / Math.Log(xMax / xMin))) : (x >= xMax ? 1 : 0);
        return FloorShare * mapWidth + (CeilingShare - FloorShare) * mapWidth * Math.Pow(f, LeanExponent);
    }

    /// <summary>The valley's outer extent W_v (map cells): where the lowering of the land reaches zero.</summary>
    public double OuterExtent(double gradient, double width, double mapWidth) => HalfStrength(gradient, width, mapWidth) / HalfStrengthShare;

    /// <summary>
    /// The gradient where the land differs from the tile's: at steady state a hillslope's relief scales with uplift over
    /// erodibility at steady state (<see cref="Principles.StreamPowerErosion.SteadyStateSlopeRatio"/>), so
    /// G_local = G ((U_loc / K_loc) / (U_tile / K_tile))^(1/n), with the model's n.
    /// </summary>
    public static double LocalGradient(double tileGradient, double upliftHere, double erodibilityHere, double upliftTile, double erodibilityTile) =>
        tileGradient * Principles.StreamPowerErosion.SteadyStateSlopeRatio(upliftHere, erodibilityHere, upliftTile, erodibilityTile, ModelSlopeExponent);
}

/// <summary>
/// Means of uplift and erodibility over the land of the erosion model's grid (never the sea), for the valley width law: over
/// a window (the tile's own land) or a disc round a point of the band. Game-free.
/// </summary>
public sealed class LandMeans
{
    private readonly float[] uplift, erodibility;
    private readonly System.Func<int, bool> land;
    private readonly int gx, gz;

    /// <param name="uplift">Uplift per model cell (the mean over the run's time samples).</param>
    /// <param name="erodibility">Erodibility per model cell (regions and rock beds, the mean over the time samples).</param>
    /// <param name="land">Whether a model cell is land.</param>
    public LandMeans(float[] uplift, float[] erodibility, System.Func<int, bool> land, int gx, int gz)
    {
        this.uplift = uplift;
        this.erodibility = erodibility;
        this.land = land;
        this.gx = gx;
        this.gz = gz;
    }

    /// <summary>Means over the land cells of the box [x0, x1] x [z0, z1] (model cells, clipped to the grid); 0 cells: false.</summary>
    public bool InBox(int x0, int z0, int x1, int z1, out double u, out double k) => Over(x0, z0, x1, z1, null, out u, out k);

    /// <summary>Means over the land cells of the disc of radius <paramref name="r"/> round (cx, cz) (model cells); no land: false.</summary>
    public bool InDisc(float cx, float cz, float r, out double u, out double k) =>
        Over((int)Math.Floor(cx - r), (int)Math.Floor(cz - r), (int)Math.Ceiling(cx + r), (int)Math.Ceiling(cz + r),
            (x, z) => (x - cx) * (x - cx) + (z - cz) * (z - cz) <= r * r, out u, out k);

    private bool Over(int x0, int z0, int x1, int z1, System.Func<int, int, bool> inside, out double u, out double k)
    {
        u = 0;
        k = 0;
        int n = 0;
        for (int z = Math.Max(0, z0); z <= Math.Min(gz - 1, z1); z++)
        {
            for (int x = Math.Max(0, x0); x <= Math.Min(gx - 1, x1); x++)
            {
                int i = z * gx + x;
                if (!land(i) || (inside != null && !inside(x, z)))
                    continue;
                u += uplift[i];
                k += erodibility[i];
                n++;
            }
        }
        if (n == 0)
            return false;
        u /= n;
        k /= n;
        return true;
    }

    /// <summary>
    /// The valley's outer extent (map cells) at a band point (cx, cz, model cells) for a channel <paramref name="channel"/> map
    /// cells wide: the tile's gradient changed by the land in a disc of <paramref name="discShare"/> of the tile's outer extent
    /// round the point, against the tile's own means (design 5.1). A disc with no land, or a tile with none, keeps the tile's width.
    /// </summary>
    public double OuterExtentAt(ValleyWidth law, double tileGradient, double channel, double mapWidth, float cx, float cz,
        double mapCellsPerModelCell, double discShare, bool tileHasLand, double uTile, double kTile)
    {
        double tileExtent = law.OuterExtent(tileGradient, channel, mapWidth);
        float r = (float)(discShare * tileExtent / mapCellsPerModelCell);
        if (!tileHasLand || !InDisc(cx, cz, r, out double u, out double k))
            return tileExtent;
        return law.OuterExtent(ValleyWidth.LocalGradient(tileGradient, u, k, uTile, kTile), channel, mapWidth);
    }
}

