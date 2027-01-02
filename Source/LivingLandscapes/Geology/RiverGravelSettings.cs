namespace LivingLandscapes.Geology;

/// <summary>
/// The size of the gravel the rivers of a map carry, from the hills and rock upstream (issue 399, owner 2026-12-31: "Estimate from hills and rock"):
/// coarser below steep, hard land and finer far from the hills (<see cref="Principles.SedimentTransport.RiverGravel"/>). It sets their slope
/// (Parker and others 2007). Studies agree on the direction, but no published formula gives millimetres: these values are a stand-in.
/// Set in XML on the LL_Landform layer.
/// </summary>
public class RiverGravelSettings
{
    /// <summary>
    /// Median size (mm) of the gravel below the steepest, hardest land: 100, the middle of the river beds Attal and others (2015, Earth Surface
    /// Dynamics 3, 201, table A2) measured among steep granite-like hills (31 to 186 mm at the surface of the bed; 2 to 25 mm on the gentle plateau above).
    /// </summary>
    public float coarsestMillimetres = 100f;

    /// <summary>
    /// Hillside slope (m per m) that gives the coarsest stone: 0.8, where hillsides there begin to fail as landslides, which give stone more than
    /// ten times coarser than soil does. Gentler land gives finer stone in proportion (<see cref="Principles.SedimentTransport.SupplyGrain"/>).
    /// </summary>
    public float steepLand = 0.8f;

    /// <summary>
    /// Share of its size gravel loses in a kilometre: 0.007, a third of the 2% of its weight reported for most rocks of the Himalaya (Attal and Lave,
    /// known from a summary only).
    /// </summary>
    public float wearPerKilometre = 0.007f;

    /// <summary>Median size (m) of the stone land of this hillside slope and rock strength gives its rivers.</summary>
    public double SizeFrom(double landSlope, double rockStrength) =>
        coarsestMillimetres / 1000.0 * Principles.SedimentTransport.SupplyGrain(landSlope, steepLand, rockStrength);
}
