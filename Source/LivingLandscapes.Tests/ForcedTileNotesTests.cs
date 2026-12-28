using LivingLandscapes.DevTools;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// Forced test tiles explain themselves (stack playtest 1, finding F2): f5 asked for RiverDelta with one river link and got
/// [Headwater, Coast] without a word. The notes are log text only.
/// </summary>
public class ForcedTileNotesTests
{
    [Fact]
    public void DeltaWithOneLink_SaysItNeedsAJunctionUpstream_AndHowToAskForIt()
    {
        string warning = ForcedTileNotes.MissingMutatorWarning("RiverDelta", true, 1, 1, new[] { "Headwater", "Coast" });
        Assert.Contains("RiverDelta is not on the forced tile", warning);
        Assert.Contains("[Headwater, Coast]", warning);
        Assert.Contains("junction upstream", warning);
        Assert.Contains("-ll-natural-mutators=RiverDelta", warning);
    }

    [Fact]
    public void DeltaWithoutCoast_SaysItNeedsACoast()
    {
        string warning = ForcedTileNotes.MissingMutatorWarning("RiverDelta", false, 3, 0, new[] { "RiverConfluence" });
        Assert.Contains("needs a coast", warning);
        Assert.Contains("no coast", warning);
    }

    [Theory]
    [InlineData("Headwater", 2, "exactly one river link")]
    [InlineData("River", 3, "exactly two river links")]
    [InlineData("River", 1, "exactly two river links")]
    [InlineData("Coast", 2, "needs -ll-coast")]
    [InlineData("SomethingElse", 2, "shares a category")]
    public void OtherMutators_GiveTheirReason(string forced, int links, string reason)
    {
        Assert.Contains(reason, ForcedTileNotes.MissingMutatorWarning(forced, false, links, 0, new[] { "River" }));
    }

    [Fact]
    public void MixedBiome_SaysItNeedsANeighbourOfAnotherBiome_NotASharedCategory()
    {
        string warning = ForcedTileNotes.MissingMutatorWarning("MixedBiome", true, 0, 0, new[] { "Coast" }, mixedBiome: true);
        Assert.Contains("neighbouring tile of another biome", warning);
        Assert.DoesNotContain("shares a category", warning);
    }

    [Theory]
    [InlineData("Headwater", 1, "exactly one river link")]
    [InlineData("River", 2, "exactly two river links")]
    public void LinkCountReasons_OnlyWhenTheLinkCountIsWrong(string forced, int links, string reason)
    {
        Assert.DoesNotContain(reason, ForcedTileNotes.MissingMutatorWarning(forced, false, links, 0, new[] { "PlantGrove" }));
    }

    [Fact]
    public void ConfluenceOnACoast_SaysItBecomesADelta()
    {
        Assert.Contains("becomes a delta", ForcedTileNotes.MissingMutatorWarning("RiverConfluence", true, 3, 1, new[] { "RiverDelta", "Coast" }));
    }
}
