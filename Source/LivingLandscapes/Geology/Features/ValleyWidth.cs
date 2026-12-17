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

    /// <summary>A hillslope gradient from relief over half the landform wavelength (metres per metre).</summary>
    public static double Gradient(double relief, double wavelength) => relief / Math.Max(wavelength / 2, 1e-6);

    /// <summary>Valley outer extent in channel widths at hillslope gradient <paramref name="gradient"/>.</summary>
    public double Count(double gradient) =>
        // ValleyWidthInChannelWidths takes relief and wavelength; a relief equal to the gradient over a wavelength of 2 is the gradient.
        Principles.ChannelPlanform.ValleyWidthInChannelWidths(gradient, 2.0, ReferenceCount, referenceGradient, Exponent, MinCount, MaxCount);

    /// <summary>
    /// The half-strength half-width (map cells) of the valley of a river <paramref name="width"/> map cells wide at hillslope gradient
    /// <paramref name="gradient"/>, on a map <paramref name="mapWidth"/> cells wide (the shorter side).
    /// </summary>
    public double HalfStrength(double gradient, double width, double mapWidth)
    {
        double x = Count(gradient) * width;
        double f = Math.Max(0, Math.Min(1, Math.Log(x / xMin) / Math.Log(xMax / xMin)));
        return FloorShare * mapWidth + (CeilingShare - FloorShare) * mapWidth * Math.Pow(f, LeanExponent);
    }

    /// <summary>The valley's outer extent W_v (map cells): where the lowering of the land reaches zero.</summary>
    public double OuterExtent(double gradient, double width, double mapWidth) => HalfStrength(gradient, width, mapWidth) / HalfStrengthShare;

    /// <summary>
    /// The gradient where the land differs from the tile's: at steady state a hillslope's relief scales with uplift over
    /// erodibility (<see cref="Principles.StreamPowerErosion"/>), so G_local = G (U_loc / K_loc) / (U_tile / K_tile).
    /// </summary>
    public static double LocalGradient(double tileGradient, double upliftHere, double erodibilityHere, double upliftTile, double erodibilityTile)
    {
        if (upliftHere <= 0 || erodibilityHere <= 0 || upliftTile <= 0 || erodibilityTile <= 0)
            return tileGradient;
        return tileGradient * (upliftHere / erodibilityHere) / (upliftTile / erodibilityTile);
    }
}
