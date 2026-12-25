using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>Issue 400, stage 0: the counts behind the report that compares the landscape model's water with the map's.</summary>
public class StageAgreementTests
{
    private const int X = 10, Z = 8;

    private static bool[] Mask(params (int x, int z)[] cells)
    {
        var mask = new bool[X * Z];
        foreach ((int x, int z) in cells)
            mask[z * X + x] = true;
        return mask;
    }

    [Fact]
    public void ALineIsMarkedCellByCellAndOnlyOnTheMap()
    {
        var mask = new bool[X * Z];
        // From two cells west of the map to its fourth column, along row 3.
        StageAgreement.MarkLine(mask, -2.5f, 3.5f, 3.5f, 3.5f, X, Z);
        for (int i = 0; i < mask.Length; i++)
            Assert.Equal(i / X == 3 && i % X <= 3, mask[i]);
    }

    [Fact]
    public void ADiagonalLineLeavesNoGap()
    {
        var mask = new bool[X * Z];
        StageAgreement.MarkLine(mask, 0.5f, 0.5f, 6.5f, 6.5f, X, Z);
        for (int k = 0; k <= 6; k++)
            Assert.True(mask[k * X + k]);
    }

    [Fact]
    public void LineCellsAreCoveredOnlyByWaterWithinReach()
    {
        bool[] line = Mask((1, 1), (2, 1), (3, 1), (8, 6));
        bool[] water = Mask((3, 3));
        // Reach 2: (1,1) is two columns and two rows away, (2,1) and (3,1) nearer; (8,6) is five columns away.
        Assert.Equal(3, StageAgreement.Covered(line, water, X, Z, 2, out int cells));
        Assert.Equal(4, cells);
        Assert.Equal(0, StageAgreement.Covered(line, water, X, Z, 1, out _));
        Assert.Equal(0, StageAgreement.Covered(line, new bool[X * Z], X, Z, 2, out _));
    }

    [Fact]
    public void TouchingCellsAreOneGroupDiagonalsIncluded()
    {
        Assert.Equal(0, StageAgreement.Groups(new bool[X * Z], X, Z));
        Assert.Equal(1, StageAgreement.Groups(Mask((1, 1), (2, 2), (3, 2)), X, Z));
        Assert.Equal(2, StageAgreement.Groups(Mask((1, 1), (2, 2), (5, 5)), X, Z));
        // The last column and the first column of the next row are neighbours in the array, not on the map.
        Assert.Equal(2, StageAgreement.Groups(Mask((X - 1, 2), (0, 3)), X, Z));
    }

    [Fact]
    public void AGroupCountsAsSharedWhenAnyOfItsCellsIsWithinReachOfTheOther()
    {
        bool[] model = Mask((1, 1), (2, 1), (7, 6));
        bool[] map = Mask((4, 1));
        Assert.Equal(1, StageAgreement.GroupsNear(model, map, X, Z, 2));
        Assert.Equal(0, StageAgreement.GroupsNear(model, map, X, Z, 1));
        Assert.Equal(1, StageAgreement.GroupsNear(map, model, X, Z, 2));
    }

    [Fact]
    public void TheReportCountsEachStageInsideTheMapAndNeverJudges()
    {
        var model = new ModelWaterOnMap
        {
            Stream = Mask((1, 1), (2, 1), (3, 1), (4, 1)), WorldRiver = new bool[X * Z], Closed = Mask((8, 6), (8, 7)),
            Reach = 2, SizeX = X, SizeZ = Z,
        };
        bool[] running = Mask((1, 2));
        bool[] anyWater = Mask((1, 2), (5, 1));
        var lines = StageAgreement.Lines(model, running, anyWater, null);
        Assert.Equal(3, lines.Count);
        Assert.Contains("own streams: 3 of 4 map cells on their lines have running water within 2 cells (75%), 4 have any water (100%)", lines[0]);
        Assert.Contains("world rivers in the landscape model: none on this map", lines[1]);
        Assert.Contains("landscape model 1 (2 cells), map river step 0 (0 cells); 0 of the model's", lines[2]);
        foreach (string line in lines)
        {
            Assert.StartsWith("stage agreement (report, issue 400): ", line);
            Assert.DoesNotContain("FAIL", line);
            Assert.DoesNotContain(" ok", line);
        }
    }
}
