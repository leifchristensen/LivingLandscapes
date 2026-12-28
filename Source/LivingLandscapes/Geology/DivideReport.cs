using System;
using System.Globalization;

namespace LivingLandscapes.Geology;

/// <summary>
/// The words of the report on what the world map says about a tile's divide (issue 401; report only). Game-free so the
/// arithmetic is tested: the angle between the line a divide runs along and the direction Living Landscapes' regional slope falls (on a tile with a world river that direction is the river's, not the tilt from neighbouring heights).
/// </summary>
public static class DivideReport
{
    /// <summary>
    /// Degrees (0 to 90) between the line across a divide and the regional downhill direction: 0 when the land falls straight
    /// away from the divide, 90 when it falls along it. -1 when either direction is missing.
    /// </summary>
    public static float DegreesBetween(float acrossX, float acrossY, float downhillX, float downhillY)
    {
        double a = Math.Sqrt(acrossX * acrossX + acrossY * acrossY), d = Math.Sqrt(downhillX * downhillX + downhillY * downhillY);
        if (a <= 0.0 || d <= 0.0)
            return -1f;
        double cos = Math.Abs((acrossX * downhillX + acrossY * downhillY) / (a * d));
        return (float)(Math.Acos(Math.Min(1.0, cos)) * 180.0 / Math.PI);
    }

    /// <summary>Compass heading in degrees (0 north, 90 east) of a map direction (x east, y north); -1 for no direction.</summary>
    public static float Compass(float x, float y)
    {
        if (x == 0f && y == 0f)
            return -1f;
        double degrees = Math.Atan2(x, y) * 180.0 / Math.PI;
        return (float)(degrees < 0.0 ? degrees + 360.0 : degrees);
    }

    public static string Line(bool onDivide, int rank, float acrossCompass, float degreesToDownhill, bool closedBasin,
        float relief, float prominence, float steepness, float ruggedness, int worldDivideTiles, int worldTiles)
    {
        CultureInfo c = CultureInfo.InvariantCulture;
        string divide = !onDivide ? "the tile is not on a divide between river systems"
            : "the tile is on a divide between river systems (rank " + rank + ")"
              + (acrossCompass < 0f ? ", direction not given"
                  : ", crossed at compass " + acrossCompass.ToString("0", c) + " degrees"
                    + (degreesToDownhill < 0f ? "" : ", " + degreesToDownhill.ToString("0", c) + " degrees from Living Landscapes' regional downhill (the river's direction on a tile with a world river)"));
        return "[LivingLandscapes] World map reading from Realistic Planets 2 (report only): " + divide
               + "; " + (closedBasin ? "drains to no sea" : "drains to the sea")
               + "; relief " + relief.ToString("0", c) + " m, prominence " + prominence.ToString("0", c)
               + " m, steepness " + steepness.ToString("0.###", c) + ", ruggedness " + ruggedness.ToString("0.#", c)
               + "; " + worldDivideTiles + " of the world's " + worldTiles + " tiles (sea included) are on a divide.";
    }
}
