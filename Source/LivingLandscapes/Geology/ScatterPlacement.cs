namespace LivingLandscapes.Geology;

/// <summary>
/// Where a ground scatter rule (<see cref="GroundScatterRule"/>) may lay its thing, as pure logic so it can be unit tested
/// without the game.
/// </summary>
public static class ScatterPlacement
{
    /// <summary>
    /// A cell takes a scattered thing only where a pawn can stand (so deep water never does), and only on the side of the
    /// water line the rule asks for: dry ground by default, shallow water when <paramref name="inShallowWater"/> is set.
    /// </summary>
    /// <param name="inShallowWater">The rule's <c>inShallowWater</c>.</param>
    /// <param name="isWater">The cell's terrain is water (still or moving, rivers included).</param>
    /// <param name="standable">A pawn can stand on the cell.</param>
    public static bool Allows(bool inShallowWater, bool isWater, bool standable) => standable && isWater == inShallowWater;
}
