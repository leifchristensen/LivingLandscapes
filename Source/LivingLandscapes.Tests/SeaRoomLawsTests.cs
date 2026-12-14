using System;
using LivingLandscapes.Principles;
using UnityEngine;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// Sea floor, wave removal at a mouth, room to fill and bed build-up called from Principles.cs (issue 262, work order 17b).
/// The float twins give exactly what the terrain code computed in float before it called the shared file, so maps do not change.
/// </summary>
public class SeaRoomLawsTests
{
    private static float LogUniform(System.Random r, float lo, float hi) =>
        (float)Math.Exp(Math.Log(lo) + r.NextDouble() * (Math.Log(hi) - Math.Log(lo)));

    [Fact]
    public void SeaFloorDepthFloat_MatchesTheOldSeaDepthBitForBit()
    {
        var r = new System.Random(17);
        float[] shelves = { 1f, 2.5f, 6f, 12f, 24f, 40f };
        for (int i = 0; i < 200_000; i++)
        {
            float shelf = shelves[i % shelves.Length];
            float cells = i % 23 == 0 ? shelf : i % 29 == 0 ? 0f : LogUniform(r, 1e-3f, 300f);
            float shelfDepth = i % 2 == 0 ? 3f : (float)(r.NextDouble() * 5);
            float slope = i % 3 == 0 ? 0.25f : (float)r.NextDouble();
            const float maxDepth = 14f;
            float old = cells <= shelf
                ? shelfDepth * cells / shelf
                : Mathf.Min(maxDepth, shelfDepth + slope * (cells - shelf));
            Assert.Equal(BitConverter.SingleToInt32Bits(old),
                BitConverter.SingleToInt32Bits(BaseLevelHistory.SeaFloorDepthFloat(cells, shelf, shelfDepth, slope, maxDepth)));
        }
    }

    [Fact]
    public void SeaFloorDepthFloat_FollowsTheSharedProfile()
    {
        Assert.Equal(BaseLevelHistory.SeaFloorDepth(5, 10, 3, 0.25, 14), BaseLevelHistory.SeaFloorDepthFloat(5f, 10f, 3f, 0.25f, 14f), 5);
        Assert.Equal(BaseLevelHistory.SeaFloorDepth(30, 10, 3, 0.25, 14), BaseLevelHistory.SeaFloorDepthFloat(30f, 10f, 3f, 0.25f, 14f), 5);
        Assert.Equal(14f, BaseLevelHistory.SeaFloorDepthFloat(500f, 10f, 3f, 0.25f, 14f));
    }

    private static float Signed(System.Random r) =>
        (r.Next(2) == 0 ? -1f : 1f) * LogUniform(r, 1e-6f, 2000f);

    [Fact]
    public void DeltaRoom_MatchesTheOldFloatLineBitForBit()
    {
        var r = new System.Random(171);
        for (int i = 0; i < 200_000; i++)
        {
            float level = i % 31 == 0 ? 0f : Signed(r);
            float bed = i % 37 == 0 ? level : Signed(r);
            float old = Math.Max(0f, level - bed);
            Assert.Equal(BitConverter.SingleToInt32Bits(old), BitConverter.SingleToInt32Bits(LivingLandscapes.Geology.DeltaMath.Room(level, bed)));
        }
    }

    [Fact]
    public void RoomFloat_MatchesTheOldStandingRoomBitForBit()
    {
        var r = new System.Random(172);
        int doubleDiffers = 0;
        for (int i = 0; i < 200_000; i++)
        {
            float level = Signed(r);
            float bed = i % 7 == 0 ? level - LogUniform(r, 1e-4f, 30f) : Signed(r);
            float depth = i % 11 == 0 ? 0f : LogUniform(r, 1e-3f, 8f);
            float minDepth = i % 2 == 0 ? 0.5f : LogUniform(r, 1e-3f, 2f);
            float tolerance = i % 3 == 0 ? 0.25f : LogUniform(r, 1e-4f, 2f);
            float old = Mathf.Max(0f, level - bed - (Mathf.Max(depth, minDepth) + tolerance));
            float twin = SedimentBudget.RoomFloat(level, bed, Mathf.Max(depth, minDepth), tolerance);
            Assert.Equal(BitConverter.SingleToInt32Bits(old), BitConverter.SingleToInt32Bits(twin));
            if ((float)SedimentBudget.Room(level, bed, Mathf.Max(depth, minDepth), tolerance) != old)
                doubleDiffers++;
        }
        // The double law rounds once instead of three times, which is why the game calls the twin.
        Assert.True(doubleDiffers > 0);
    }

    [Fact]
    public void Aggradation_MatchesTheOldFloatRaiseBitForBit()
    {
        var r = new System.Random(173);
        for (int i = 0; i < 200_000; i++)
        {
            float alluvium = LogUniform(r, 1e-7f, 50f);
            float share = i % 2 == 0 ? 0.6f : (float)r.NextDouble();
            float p = alluvium * share;
            float room = i % 5 == 0 ? float.PositiveInfinity : i % 7 == 0 ? p : LogUniform(r, 1e-7f, 50f);
            float old = Mathf.Min(alluvium * share, room);
            float shared = (float)SedimentBudget.Aggradation(alluvium, share, room);
            Assert.Equal(BitConverter.SingleToInt32Bits(old), BitConverter.SingleToInt32Bits(shared));
        }
    }
}
