using System.Collections.Generic;
using Verse;

namespace LivingLandscapes.Settings;

/// <summary>When the world watershed rule adds tributaries to a new world's rivers.</summary>
public enum WatershedMode
{
    /// <summary>Never: the world's rivers are whatever vanilla or Realistic Planets 2 draw.</summary>
    Off,
    /// <summary>Supplement Realistic Planets 2's sparse rivers; vanilla's own rivers stay as they are (default).</summary>
    WithRealisticPlanets2,
    /// <summary>Also supplement vanilla's rivers (only the tributaries vanilla leaves undrawn).</summary>
    Always,
}

/// <summary>Player options, saved by RimWorld in the mod's config file.</summary>
public class LivingLandscapesSettings : ModSettings
{
    /// <summary>
    /// Vanilla's scattered ruins and ancient debris (<c>LL_ScatteredRuins</c>). Off for now: they look out of place
    /// until terrain generation is polished.
    /// </summary>
    public bool scatteredRuins;

    /// <summary>
    /// Plant ecology: wild plants follow the ground (wetness, soil, slope, sun), cluster by dispersal and shade each other
    /// (Docs/FLORA-REVIEW.md). Off: vanilla's wild plant placement.
    /// </summary>
    public bool plantEcology = true;

    /// <summary>How strongly the ecology applies, 0 (vanilla) to 1 (full).</summary>
    public float habitatStrength = 1f;

    /// <summary>Pawns walk more slowly uphill than across or downhill, and plan routes over gentle ground.</summary>
    public bool slopeMovement = true;

    /// <summary>Overrides of the generation tuning, as text by the value's path (<see cref="Tuning"/>); empty keeps XML's values.</summary>
    /// <summary>
    /// In-game hours a large fire burns before vanilla's fire response (weather changes sooner, rain 15x likelier) starts.
    /// 0 = vanilla; <see cref="FireRainNever"/> or more = never.
    /// </summary>
    public float fireRainDelayHours;

    public const float FireRainNever = 49f;

    /// <summary>
    /// World rivers: extra tributaries wherever a tile's accumulated flow reaches the channel threshold (Docs/WORLD-WATERSHED.md, #219).
    /// Applies when a world is made; saved worlds keep their rivers.
    /// </summary>
    public WatershedMode watershedRivers = WatershedMode.WithRealisticPlanets2;

    /// <summary>
    /// The landscape scale the player chose: R of 1 : R (issue 388), how much large features are shortened so one map holds
    /// several distinct areas. <see cref="LandscapeScaleNotChosen"/> until the slider is moved: the default then applies.
    /// The range, the default and the law's other values are in <see cref="Geology.LandscapeScaleSettings"/> (XML).
    /// Applies to maps generated afterwards.
    /// </summary>
    public float landscapeScale = LandscapeScaleNotChosen;

    /// <summary>The slider has not been moved: the default scale applies.</summary>
    public const float LandscapeScaleNotChosen = 0f;

    /// <summary>
    /// How full rivers stand on an ordinary day: the share of their full flow the player chose, <see cref="RiverLevelNotChosen"/> until the slider is moved.
    /// The range and the default are in <see cref="Geology.OrdinaryWaterSettings"/> (XML). Applies to maps generated afterwards.
    /// </summary>
    public float riverLevel = RiverLevelNotChosen;

    /// <summary>The slider has not been moved: the default level applies.</summary>
    public const float RiverLevelNotChosen = 0f;

    public Dictionary<string, string> tuning = new();

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref scatteredRuins, "scatteredRuins", false);
        Scribe_Values.Look(ref plantEcology, "plantEcology", true);
        Scribe_Values.Look(ref habitatStrength, "habitatStrength", 1f);
        Scribe_Values.Look(ref slopeMovement, "slopeMovement", true);
        Scribe_Values.Look(ref fireRainDelayHours, "fireRainDelayHours", 0f);
        Scribe_Values.Look(ref watershedRivers, "watershedRivers", WatershedMode.WithRealisticPlanets2);
        Scribe_Values.Look(ref landscapeScale, "landscapeScale", LandscapeScaleNotChosen);
        Scribe_Values.Look(ref riverLevel, "riverLevel", RiverLevelNotChosen);
        Scribe_Collections.Look(ref tuning, "tuning", LookMode.Value, LookMode.Value);
        tuning ??= new Dictionary<string, string>();
    }
}
