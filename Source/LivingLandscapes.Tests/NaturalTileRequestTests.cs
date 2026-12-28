using System.Linq;
using LivingLandscapes.DevTools;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>River tests start on tiles the generated world really has; a request no tile meets is refused with the reason (issue 419).</summary>
public class NaturalTileRequestTests
{
    private static TileFacts Tile(string rivers, string hilliness = "Flat", string biome = "Tundra", string coast = "", string mutators = "") => new TileFacts
    {
        Rivers = rivers.Length == 0 ? new string[0] : rivers.Split(','),
        Hilliness = hilliness,
        Biome = biome,
        Coast = coast,
        Mutators = mutators.Split('+'),
    };

    [Theory]
    [InlineData("LargeRiver", "LargeRiver", true)]
    [InlineData("LargeRiver", "LargeRiver,Creek", true)]
    [InlineData("Creek,LargeRiver", "LargeRiver,Creek", true)]
    [InlineData("largeriver", "LargeRiver", true)]
    [InlineData("LargeRiver,LargeRiver", "LargeRiver", false)]
    [InlineData("LargeRiver,LargeRiver", "LargeRiver,River,LargeRiver", true)]
    [InlineData("LargeRiver", "River", false)]
    [InlineData("LargeRiver", "HugeRiver,HugeRiver", false)]
    [InlineData("~River", "River", false)]
    [InlineData("River", "~River", false)]
    [InlineData("~River", "~lake:River", false)]
    [InlineData("none", "", true)]
    [InlineData("none", "Creek", false)]
    [InlineData("Creek", "", false)]
    public void Rivers_TheTileHasAtLeastTheLinksAsked(string asked, string has, bool expected)
        => Assert.Equal(expected, new NaturalTileRequest(rivers: asked).Matches(Tile(has)));

    [Theory]
    [InlineData("any", "West", true)]
    [InlineData("any", "", false)]
    [InlineData("none", "", true)]
    [InlineData("none", "West", false)]
    [InlineData("North", "North", true)]
    [InlineData("North", "West", false)]
    public void Coast_ASideAnyOrNone(string asked, string has, bool expected)
        => Assert.Equal(expected, new NaturalTileRequest(coast: asked).Matches(Tile("", coast: has)));

    [Fact]
    public void EveryConditionMustHoldOnTheSameTile()
    {
        var request = new NaturalTileRequest("River", "Flat", "Tundra", "none", "Headwater+Caves");
        Assert.True(request.Matches(Tile("River", mutators: "Caves+Fertile+Headwater")));
        Assert.False(request.Matches(Tile("River", mutators: "Headwater")));
        Assert.False(request.Matches(Tile("River", "SmallHills", mutators: "Caves+Headwater")));
        Assert.False(request.Matches(Tile("River", biome: "Desert", mutators: "Caves+Headwater")));
    }

    [Fact]
    public void NoConditions_IsEmpty()
    {
        Assert.True(new NaturalTileRequest(null, "", null).Empty);
        Assert.False(new NaturalTileRequest(rivers: "none").Empty);
    }

    [Theory]
    [InlineData(true, false, "", "", "-ll-rivers was removed")]
    [InlineData(false, true, "ll-hilliness,ll-tile", "", "-ll-hilliness, -ll-tile would change the real tile")]
    [InlineData(false, false, "ll-mutators", "RiverDelta", "-ll-natural-mutators=RiverDelta")]
    [InlineData(false, false, "ll-hilliness,ll-mutators", "", null)]
    [InlineData(false, true, "", "", null)]
    public void MadeUp_RefusesInventedRivers_AndChangesToARealTile(bool links, bool asks, string forced, string features, string expected)
    {
        string[] List(string names) => names.Split(',', System.StringSplitOptions.RemoveEmptyEntries);
        string reason = NaturalTileRequest.MadeUp(links, asks, List(forced), List(features));
        if (expected == null)
            Assert.Null(reason);
        else
            Assert.Contains(expected, reason);
    }

    [Fact]
    public void Refusal_SaysWhatWasAsked_AndWhichConditionStandsInTheWay()
    {
        var tiles = new[] { Tile("HugeRiver", "Flat"), Tile("HugeRiver", "Flat"), Tile("", "Mountainous") };
        string text = new NaturalTileRequest("HugeRiver", "Mountainous").Refusal(tiles);
        Assert.Contains("no settleable tile with rivers HugeRiver, hilliness Mountainous (3 settleable tiles)", text);
        Assert.Contains("2 have rivers HugeRiver", text);
        Assert.Contains("1 have hilliness Mountainous", text);
        Assert.DoesNotContain("\n", text);
    }

    [Fact]
    public void Census_CountsRiverSetsWhateverTheirOrder_MostCommonFirst()
    {
        var lines = NaturalTileRequest.RiverCensus(new[] { Tile(""), Tile("River,Creek"), Tile("Creek,River", "SmallHills", coast: "West") }).ToList();
        Assert.Equal("Creek,River: 2 (Flat 1, SmallHills 1; coast West 1, none 1)", lines[0]);
        Assert.StartsWith("none: 1 ", lines[1]);
    }
}
