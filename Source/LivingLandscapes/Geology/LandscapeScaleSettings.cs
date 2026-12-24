using System.Globalization;
using Verse;

namespace LivingLandscapes.Geology;

/// <summary>
/// The values of the landscape scale (issue 388; the law is <see cref="Principles.LandscapeScale"/>), part of
/// <see cref="GeologyGenerationExtension"/> and set in XML on the LL_Landform layer. This is the one place they are kept:
/// the generator, the mod-options slider and the slider's texts all read them here, so changing a value in XML changes it
/// everywhere. The real widths of the world river classes are with the river network
/// (<see cref="RiverNetworkSettings.worldRiverMetres"/>).
/// </summary>
public class LandscapeScaleSettings
{
    /// <summary>
    /// The longest real length (metres) drawn at its real size; longer features are shortened. A rule, authorized by the
    /// owner 2026-12-24 and tracked in issue 391: a choice about the map, like the scale of a printed map.
    /// </summary>
    public float trueScaleMetres = 8f;

    /// <summary>The strongest scale the player can choose: R of 1 : R at the far end of the slider (owner, issue 388).</summary>
    public float strongestRatio = 120f;

    /// <summary>The scale of a player who has not moved the slider: R of 1 : R.</summary>
    public float defaultRatio = 120f;

    /// <summary>The launch argument that overrides the scale for a test run: -ll-scale=&lt;R&gt;.</summary>
    public const string RatioArgument = "ll-scale";

    /// <summary>
    /// R of the scale 1 : R for what the player chose (<paramref name="chosen"/>; <see cref="Settings.LivingLandscapesSettings.LandscapeScaleNotChosen"/>
    /// for the default), kept inside the slider's range from true scale to <see cref="strongestRatio"/>.
    /// </summary>
    public float RatioFor(float chosen)
    {
        float ratio = chosen == Settings.LivingLandscapesSettings.LandscapeScaleNotChosen ? defaultRatio : chosen;
        float trueScale = (float)Principles.LandscapeScale.TrueScaleRatio;
        return ratio < trueScale ? trueScale : (ratio > strongestRatio ? strongestRatio : ratio);
    }

    /// <summary>
    /// R of the scale 1 : R for the map being generated: the player's setting, or the default. Dev: -ll-scale=&lt;R&gt;
    /// (<see cref="RatioArgument"/>) overrides it for a test run; anything that is not a number from true scale up is ignored.
    /// </summary>
    public float Ratio
    {
        get
        {
            if (GenCommandLine.TryGetCommandLineArg(RatioArgument, out string text)
                && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float forced)
                && !float.IsNaN(forced) && !float.IsInfinity(forced) && forced >= Principles.LandscapeScale.TrueScaleRatio)
                return forced;
            return RatioFor(LivingLandscapesMod.Settings?.landscapeScale ?? Settings.LivingLandscapesSettings.LandscapeScaleNotChosen);
        }
    }

    /// <summary>
    /// The length on the map (metres of map) of a feature whose real length is <paramref name="realMetres"/>, at the scale
    /// 1 : <paramref name="ratio"/> (<see cref="Principles.LandscapeScale.MapLength"/>).
    /// </summary>
    /// <param name="tileMetres">The real distance between neighbouring world tile centres (m).</param>
    public float MapMetres(float realMetres, float tileMetres, float ratio) =>
        Principles.LandscapeScale.MapLengthFloat(realMetres, tileMetres, ratio, trueScaleMetres);
}
