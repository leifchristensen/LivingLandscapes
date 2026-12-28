namespace LivingLandscapes.Geology;

/// <summary>
/// The rules of the landscape scale that are not laws (issue 391), as pure arithmetic with no game types, so unit tests link
/// this file. The values live in <see cref="LandscapeScaleSettings"/>; the law is <see cref="Principles.LandscapeScale"/>.
/// </summary>
public static class LandscapeScaleRules
{
    /// <summary>
    /// The longest a length that follows river width is drawn: <paramref name="share"/> of the length a world tile is drawn
    /// (<paramref name="drawnTileLength"/>, in the same unit as the result). No ceiling (infinity) where the share is not
    /// positive: 0 switches the rule off. A rule, authorized by the owner (2026-12-23, 2026-12-25) and tracked in issue 391.
    /// </summary>
    public static float FollowingLengthCeiling(float share, float drawnTileLength) =>
        share > 0f ? share * drawnTileLength : float.PositiveInfinity;
}
