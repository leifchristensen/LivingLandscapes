using System;

namespace LivingLandscapes.Geology;

/// <summary>
/// The level rivers stand at on an ordinary day (<see cref="OrdinaryWater"/>), part of <see cref="TerrainChannelSettings"/> and set in XML. The generator,
/// the mod-options slider and the slider's texts all read these values here.
/// </summary>
public class OrdinaryWaterSettings
{
    /// <summary>
    /// The share of its bankfull flow a river carries where the player has not moved the slider: the average of a year. Measured averages: 0.14 in the
    /// Colorado Front Range, 0.12 in the eastern United States, 0.03 in the Coast Range of California (Leopold 1994, as quoted in the USDA stream corridor
    /// handbook, chapter 7), 0.10 in New Brunswick (Caissie, Technical Report 2637, 23 stations). Owner 2027-01-01.
    /// </summary>
    public float share = 0.12f;

    /// <summary>The lowest share the player can choose: the middle day of a year (0.05 to 0.07 on four rivers, Caissie, Technical Report 2637).</summary>
    public float lowestShare = 0.06f;

    /// <summary>The highest share the player can choose. 1: full to the brim.</summary>
    public float highestShare = 1f;

    /// <summary>The share for what the player chose (0 or less: nothing chosen), kept inside the slider's range.</summary>
    public float ShareFor(float chosen) => chosen > 0f ? Math.Min(Math.Max(chosen, lowestShare), highestShare) : share;
}
