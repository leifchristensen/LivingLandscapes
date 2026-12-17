using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace LivingLandscapes.Flora;

/// <summary>
/// The sun and cloud the canopy light model reads (P12, issue 103): sun height, its direction on the ground and cloud cover.
/// With Celestial Lighting active its own sun position (latitude, axial tilt, day length) and cloud cover are used, so the
/// shade agrees with the sky it draws; without it the sun comes from latitude, day of year and hour with vanilla's year of
/// 60 days, and cloud is the share of the sun's glow that weather removes. All equations are in <see cref="Principles"/>.
/// </summary>
public readonly struct CanopySun
{
    /// <summary>Tilt of the earth's axis, the largest declination (degrees).</summary>
    private const double AxialTilt = 23.44;

    /// <summary>Numerical floor of sin(sun height): below it (3 degrees) the beam carries under 0.1% of the light.</summary>
    public const double SinElevationFloor = 0.05;

    public readonly double SinElevation, SinElevationNoon, CloudCover, GroundEast, GroundNorth;

    /// <summary>Whether the real sun is above the floor height; below it the beam carries nothing and shadows are not restamped.</summary>
    public readonly bool SunUp;

    /// <summary>Sun height in degrees (floored, for shadow lengths).</summary>
    public double ElevationDegrees => Math.Asin(SinElevation) * 180.0 / Math.PI;

    public CanopySun(double sinElevation, double sinElevationNoon, double cloudCover, double groundEast, double groundNorth)
    {
        SunUp = sinElevation > SinElevationFloor;
        SinElevation = Math.Max(sinElevation, SinElevationFloor);
        SinElevationNoon = Math.Max(sinElevationNoon, SinElevationFloor);
        CloudCover = cloudCover;
        GroundEast = groundEast;
        GroundNorth = groundNorth;
    }

    /// <summary>The sun built from latitude, declination and hour angle: the tested core of <see cref="Read"/>.</summary>
    public static CanopySun From(double latitude, double declination, double hourAngle, double cloudCover)
    {
        (double east, double north) = Principles.SolarGeometry.SunGroundDirection(latitude, declination, hourAngle);
        return new CanopySun(Principles.SolarGeometry.SinElevation(latitude, declination, hourAngle),
            Principles.SolarGeometry.SinElevation(latitude, declination, 0.0), cloudCover, east, north);
    }

    // Celestial Lighting hooks, found by reflection (a soft integration: nothing here needs the mod).
    private static bool bound;
    private static MethodInfo inputsForMap, cloudForMap;
    private static FieldInfo latitudeField, declinationField, dayPercentField;

    private static void Bind()
    {
        bound = true;
        if (!ModsConfig.IsActive("joof.celestiallighting") && !ModsConfig.IsActive("joof.celestiallighting_steam"))
            return;
        try
        {
            Type position = AccessTools.TypeByName("CelestialLighting.SolarPosition");
            inputsForMap = AccessTools.Method(position, "InputsForMap", new[] { typeof(Map) });
            Type inputs = AccessTools.TypeByName("CelestialLighting.SolarPosition+Inputs");
            latitudeField = AccessTools.Field(inputs, "Latitude");
            declinationField = AccessTools.Field(inputs, "Declination");
            dayPercentField = AccessTools.Field(inputs, "DayPercent");
            cloudForMap = AccessTools.Method(AccessTools.TypeByName("CelestialLighting.CloudCoverClock"), "FractionForMap", new[] { typeof(Map) });
            if (inputsForMap == null || latitudeField == null || declinationField == null || dayPercentField == null)
                inputsForMap = null;
        }
        catch (Exception e)
        {
            inputsForMap = cloudForMap = null;
            Log.Warning("[LivingLandscapes] Celestial Lighting sun hooks not usable, using vanilla sun: " + e.Message);
        }
    }

    /// <summary>The sun and cloud over the map now.</summary>
    public static CanopySun Read(Map map, float latitude)
    {
        if (!bound)
            Bind();
        double lat = latitude, decl, dayPercent = GenLocalDate.DayPercent(map);
        if (inputsForMap != null)
        {
            try
            {
                object inputs = inputsForMap.Invoke(null, new object[] { map });
                lat = (float)latitudeField.GetValue(inputs);
                decl = (float)declinationField.GetValue(inputs);
                dayPercent = (float)dayPercentField.GetValue(inputs);
                return From(lat, decl, (dayPercent - 0.5) * 2.0 * Math.PI, ReadCloud(map));
            }
            catch (Exception e)
            {
                Log.Warning("[LivingLandscapes] Celestial Lighting sun read failed, using vanilla sun: " + e.Message);
                inputsForMap = null;
            }
        }
        int dayOfYear = GenDate.DayOfYear(Find.TickManager.TicksAbs, Find.WorldGrid.LongLatOf(map.Tile).x);
        decl = Principles.SolarGeometry.DeclinationDegrees(dayOfYear, GenDate.DaysPerYear, AxialTilt);
        return From(lat, decl, (dayPercent - 0.5) * 2.0 * Math.PI, ReadCloud(map));
    }

    private static double ReadCloud(Map map)
    {
        if (cloudForMap != null)
        {
            try
            {
                return Mathf.Clamp01((float)cloudForMap.Invoke(null, new object[] { map }));
            }
            catch (Exception)
            {
                cloudForMap = null;
            }
        }
        // Vanilla: weather dims the sky below what the sun alone gives; that missing share is the cloud.
        float clear = GenCelestial.CurCelestialSunGlow(map);
        return clear < 0.25f ? 0.0 : Mathf.Clamp01(1f - map.skyManager.CurSkyGlow / clear);
    }
}
