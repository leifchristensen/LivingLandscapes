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
    [InlineData("Headwater", "exactly one river link")]
    [InlineData("River", "exactly two river links")]
    [InlineData("Coast", "needs -ll-coast")]
    [InlineData("SomethingElse", "shares a category")]
    public void OtherMutators_GiveTheirReason(string forced, string reason)
    {
        Assert.Contains(reason, ForcedTileNotes.MissingMutatorWarning(forced, false, 2, 0, new[] { "River" }));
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
