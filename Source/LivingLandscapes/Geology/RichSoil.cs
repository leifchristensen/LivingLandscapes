using System;

namespace LivingLandscapes.Geology;

/// <summary>Tuning for <see cref="RichSoil"/>, set on the wetness layer Def in XML. The five lines are the owner's (2026-12-30, issue 447).</summary>
public class RichSoilSettings
{
    /// <summary>Organic carbon (% of the soil) from which crop yields gain no more (Oldfield, Bradford and Wood 2019).</summary>
    public float carbonLine = 2f;

    /// <summary>Soil depth (m) of a rich topsoil (the dark topsoil of the USDA's soil classes).</summary>
    public float depthLine = 0.25f;

    /// <summary>Share of the water plants could use that must be there: the FAO's line for the growing period.</summary>
    public float waterLine = 0.5f;

    /// <summary>Rain over evaporation from which rain washes the nutrients out of the ground (Slessarev and others 2016).</summary>
    public float leachingLine = 1f;

    /// <summary>Clay as a share of silt and clay together, for soil whose clay is not known on its own.</summary>
    public float clayShareOfFines = 0.5f;

    /// <summary>Easily rotted share of what plants drop: 0.2 under trees, 0.4 in natural grassland (RothC). The lower one.</summary>
    public float easilyRottedShare = 0.2f;
}

/// <summary>
/// Where soil is rich (issue 447, issue 309 part 3): what the soil is made of and the water moving through it decide, with no share of
/// the map to fill. All must hold, for the scarcest thing sets the yield (Liebig): the soil holds enough organic matter, which plants
/// supply, warmth and air use up and fine grains protect; its nutrients are still there, washed out neither by more rain than
/// evaporates nor, on river soil, for good, since floods renew them; it is deep enough; and plants find enough water. Swampy ground is
/// placed before this by the ground rules. The laws are in <see cref="Principles.SoilFertility"/>. Game-free, so unit tests run it.
/// </summary>
public static class RichSoil
{
    /// <summary>What decides at one place.</summary>
    public struct Site
    {
        /// <summary>Silt and clay as a share of the soil's grains, 0..1.</summary>
        public float Fines;
        /// <summary>Soil depth (m).</summary>
        public float Depth;
        /// <summary>Closeness of the groundwater, 0..1.</summary>
        public float Wetness;
        /// <summary>The soil is a river's deposit, renewed by its floods.</summary>
        public bool RiverSoil;
        /// <summary>Yearly rain and evaporation (mm) and mean temperature (degrees C).</summary>
        public float Rain, Evaporation, Temperature;
    }

    /// <summary>Organic carbon (% of the soil) the place settles at: what plants supply against decay, at most what its fine grains can hold.</summary>
    public static double Carbon(Site s, RichSoilSettings p)
    {
        double aridity = Principles.WaterBalance.AridityIndex(s.Rain, s.Evaporation);
        double input = Principles.SoilFertility.CarbonInput(Principles.SoilFertility.PlantGrowth(s.Temperature, s.Rain));
        double decay = Principles.SoilFertility.DecayFactor(s.Temperature, aridity, s.Wetness);
        double settled = Principles.SoilFertility.SettledCarbon(input, decay, 100.0 * p.clayShareOfFines * s.Fines, p.easilyRottedShare);
        return Math.Min(settled, Principles.SoilFertility.CarbonHeldByFines(100.0 * s.Fines));
    }

    public static bool Is(Site s, RichSoilSettings p)
    {
        if (s.Depth < p.depthLine)
            return false;
        double aridity = Principles.WaterBalance.AridityIndex(s.Rain, s.Evaporation);
        if (!s.RiverSoil && aridity >= p.leachingLine)
            return false;
        return Principles.SoilFertility.WaterMet(aridity, s.Wetness) >= p.waterLine && Carbon(s, p) >= p.carbonLine;
    }

    /// <summary>Silt and clay as a share of a deposit of sand and fines, from its place on the grain table's one index (sand 0, fines 1).</summary>
    public static float FinesOf(float grainIndex, float sandIndex, float finesIndex) =>
        Math.Max(0f, Math.Min(1f, (sandIndex - grainIndex) / Math.Max(sandIndex - finesIndex, 1e-6f)));
}
