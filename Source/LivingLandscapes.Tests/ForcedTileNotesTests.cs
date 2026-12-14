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
        Assert.Contains("-ll-rivers=River,River,~HugeRiver", warning);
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

    [Theory]
    [InlineData(1, 0, true)]
    [InlineData(1, 1, true)]
    [InlineData(0, 0, false)]
    [InlineData(2, 0, false)]
    [InlineData(3, 1, false)]
    public void HeadwaterNote_OnlyForASingleLink(int links, int mouths, bool expected)
    {
        string note = ForcedTileNotes.HeadwaterNote(links, mouths);
        Assert.Equal(expected, note != null);
        if (note != null)
        {
            Assert.Contains("starts on this map", note);
            Assert.Contains("-ll-rivers=LargeRiver,LargeRiver", note);
            Assert.Equal(mouths > 0, note.Contains("runs to the sea"));
        }
    }
}
