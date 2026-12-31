using System.Collections.Generic;
using LivingLandscapes.Geology;
using UnityEngine;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// Step S5 of the hydrology unification: junction zones read the tributaries' lost cross momentum (<see cref="Hydraulics.JoinPush"/>):
/// strength from f = |push| / Q, zone side from the push, slow-water speed u (1 - f). The old field-angle path stays for the flag off.
/// </summary>
public class ConfluencesTests
{
    private const int SizeX = 21, SizeZ = 11, JoinCell = 5 * SizeX + 10;

    /// <summary>Every river at its real size (landscape scale 1:1), widths 4.5 cells per root unit of water.</summary>
    private static readonly ChannelGeometry Rivers = ChannelGeometry.TrueScale(4.5f);

    private static int At(int x, int z) => z * SizeX + x;

    /// <summary>A main river east along row 5 (discharge 10) and a tributary falling from the north (row 0..4, x 10) into (10,5).</summary>
    private static (List<int> cells, int[] receiver, int[] main, float[] discharge, Vector2[] direction, float[] width) Tee(float tributaryQ, float arriveDx = 0f)
    {
        int n = SizeX * SizeZ;
        var receiver = new int[n];
        var main = new int[n];
        for (int i = 0; i < n; i++)
            receiver[i] = main[i] = -1;
        var discharge = new float[n];
        var direction = new Vector2[n];
        var cells = new List<int>();
        for (int x = 0; x < SizeX; x++)
        {
            int c = At(x, 5);
            discharge[c] = x < 10 ? 10f : 10f + tributaryQ;
            if (x < SizeX - 1)
            {
                receiver[c] = At(x + 1, 5);
                main[At(x + 1, 5)] = c;
            }
            direction[c] = new Vector2(1f, 0f);
        }
        for (int z = 1; z < 5; z++)
        {
            int c = At(10, z);
            discharge[c] = tributaryQ;
            receiver[c] = z < 4 ? At(10, z + 1) : JoinCell;
            direction[c] = new Vector2(0f, 1f);
        }
        main[JoinCell] = At(9, 5);
        for (int i = 0; i < n; i++)
        {
            if (discharge[i] > 0f)
                cells.Add(i);
        }
        // Highest first: a stand-in height, upstream cells first.
        var order = new Dictionary<int, int>();
        for (int x = 0; x < SizeX; x++)
            order[At(x, 5)] = 100 - x;
        for (int z = 1; z < 5; z++)
            order[At(10, z)] = 110 - z;
        cells.Sort((a, b) => order[b].CompareTo(order[a]));
        var width = new float[n];
        for (int i = 0; i < n; i++)
            width[i] = 2f;
        return (cells, receiver, main, discharge, direction, width);
    }

    private static ConfluenceZones Zones(float tributaryQ, out Vector2[] push)
    {
        var (cells, receiver, main, discharge, _, width) = Tee(tributaryQ);
        Vector2[] total = Hydraulics.Momentum(cells, receiver, discharge, SizeX);
        push = Hydraulics.JoinPush(cells, receiver, main, discharge, SizeX, null, null, total, out _);
        return Confluences.Find(cells, receiver, main, discharge, width, null, SizeX, new ConfluenceSettings(), push, Rivers, 1f);
    }

    [Fact]
    public void FromPush_TheZoneLiesOnTheTributarysBank()
    {
        ConfluenceZones now = Zones(6f, out _);
        int below = At(11, 5);
        Assert.True(now.SlowShare[below] > 0f);
        // The tributary comes from the north (smaller z): both place the slow side toward it.
        Assert.True(now.SlowSide[below].y < 0f);
    }

    [Fact]
    public void FromPush_StrengthIsTheCrossShare_NotTheShareAlone()
    {
        // The tributary arrives square across the stem: f = Q_t / Q_join = 6 / 16 = 0.375 (above fullShare 0.3: full strength).
        var (cells, receiver, main, discharge, _, _) = Tee(6f);
        Vector2[] total = Hydraulics.Momentum(cells, receiver, discharge, SizeX);
        Vector2[] push = Hydraulics.JoinPush(cells, receiver, main, discharge, SizeX, null, null, total, out _);
        Assert.Equal(6f / 16f, push[JoinCell].magnitude / discharge[JoinCell], 2);
    }

    [Fact]
    public void SlowWaterSpeed_FollowsTheLostCrossMomentum()
    {
        var settings = new ConfluenceSettings();
        ConfluenceZones z = Zones(6f, out Vector2[] push);
        var (_, _, _, discharge, _, _) = Tee(6f);
        float f = push[JoinCell].magnitude / discharge[JoinCell];
        float expected = Mathf.Pow(Mathf.Max(settings.slowSpeed, 1f - f), 2f);
        Assert.NotNull(z.SlowCapacityAt);
        Assert.Equal(expected, z.SlowCapacityAt[At(11, 5)], 3);
        // A bigger tributary loses more momentum, so its slow water is slower.
        ConfluenceZones big = Zones(30f, out _);
        Assert.True(big.SlowCapacityAt[At(11, 5)] < z.SlowCapacityAt[At(11, 5)]);
    }

    [Fact]
    public void ATrickle_ChangesNothing()
    {
        ConfluenceZones z = Zones(0.2f, out _);
        Assert.Equal(0, z.Junctions);
        foreach (float s in z.Scour)
            Assert.Equal(1f, s);
    }

    [Fact]
    public void FromPush_IsDeterministic()
    {
        ConfluenceZones a = Zones(6f, out _), b = Zones(6f, out _);
        Assert.Equal(a.SlowShare, b.SlowShare);
        Assert.Equal(a.SlowCapacityAt, b.SlowCapacityAt);
        Assert.Equal(a.Scour, b.Scour);
        Assert.Equal(a.SlowSide, b.SlowSide);
    }

    [Fact]
    public void ScourIsDeepestAtTheJunction_AndNeverBelowOne()
    {
        ConfluenceZones z = Zones(8f, out _);
        float max = 0f;
        int at = -1;
        for (int i = 0; i < z.Scour.Length; i++)
        {
            Assert.True(z.Scour[i] >= 1f);
            if (z.Scour[i] > max)
            {
                max = z.Scour[i];
                at = i;
            }
        }
        Assert.Equal(JoinCell, at);
        Assert.True(max > 1f);
    }

    [Fact]
    public void TheHole_IsSizedFromTheRiversFlowingIn()
    {
        // Two equal rivers dig the full angle ratio times their own depth, not the deeper joined river's.
        float own = Rivers.Depth(10f);
        Assert.Equal(4.1f * own, Confluences.HoleDepth(10f, 10f, 4.1f, Rivers), 4);
        Assert.True(own < Rivers.Depth(20f));
        // Which of the two the routing calls the stem does not matter.
        Assert.Equal(Confluences.HoleDepth(10f, 4f, 4.1f, Rivers), Confluences.HoleDepth(4f, 10f, 4.1f, Rivers));
    }

    [Fact]
    public void TheHole_ShrinksWithTheSideRiver_AndIsGoneForAWeakOne()
    {
        float last = float.MaxValue;
        foreach (float side in new[] { 10f, 7f, 4f, 2f, 1f, 0.1f })
        {
            float hole = Confluences.HoleDepth(10f, side, 4.1f, Rivers);
            Assert.True(hole < last, $"side river {side}: {hole} m after {last} m");
            last = hole;
        }
        // A side river with a tenth of the water leaves no hole deeper than the joined river itself.
        Assert.True(Confluences.HoleDepth(10f, 1f, 4.1f, Rivers) < Rivers.Depth(11f));
    }

    [Fact]
    public void ASideRiverComingInByTwoArms_DigsAsOneRiver()
    {
        // The side river (as big as the main one) divides one cell above the bank: half goes on by (10,4), half by (11,4), both into the join.
        ConfluenceZones whole = Zones(10f, out _);
        var (cells, receiver, main, discharge, _, width) = Tee(10f);
        int divides = At(10, 3), left = At(10, 4), right = At(11, 4);
        for (int z = 2; z <= 4; z++)
            main[At(10, z)] = At(10, z - 1);
        var secondary = new int[receiver.Length];
        for (int i = 0; i < secondary.Length; i++)
            secondary[i] = -1;
        var share = new float[receiver.Length];
        secondary[divides] = right;
        share[divides] = 0.5f;
        discharge[left] = discharge[right] = 5f;
        receiver[right] = JoinCell;
        width[right] = 2f;
        cells.Insert(cells.IndexOf(left) + 1, right);
        Vector2[] total = Hydraulics.Momentum(cells, receiver, discharge, SizeX);
        Vector2[] push = Hydraulics.JoinPush(cells, receiver, main, discharge, SizeX, secondary, share, total, out _);
        ConfluenceZones arms = Confluences.Find(cells, receiver, main, discharge, width, null, SizeX, new ConfluenceSettings(), push, Rivers, 1f, secondary, share);
        ConfluenceZones apart = Confluences.Find(cells, receiver, main, discharge, width, null, SizeX, new ConfluenceSettings(), push, Rivers, 1f);
        Assert.Equal(1, arms.Junctions);
        Assert.Equal(2, apart.Junctions);
        Assert.True(arms.Scour[JoinCell] > 1.2f * apart.Scour[JoinCell], $"{arms.Scour[JoinCell]} against {apart.Scour[JoinCell]}");
        Assert.True(arms.Scour[JoinCell] <= whole.Scour[JoinCell] * 1.001f);
    }

    [Fact]
    public void Audit_FlagsAChannelNarrowerThanItsArms_AndPassesOneThatIsNot()
    {
        var (cells, receiver, main, discharge, _, width) = Tee(6f);
        var moving = new bool[width.Length];
        foreach (int c in cells)
            moving[c] = true;
        Vector2[] total = Hydraulics.Momentum(cells, receiver, discharge, SizeX);
        Vector2[] push = Hydraulics.JoinPush(cells, receiver, main, discharge, SizeX, null, null, total, out _);
        ConfluenceZones zones = Confluences.Find(cells, receiver, main, discharge, width, null, SizeX, new ConfluenceSettings(), push, Rivers, 1f);
        var deposit = new float[width.Length];
        deposit[At(11, 5)] = 1f;
        JunctionAudit fine = Confluences.Audit(zones, cells, receiver, width, moving, deposit, SizeX);
        Assert.Equal(1, fine.Joins);
        Assert.Equal(0, fine.Narrowed);
        Assert.Equal(0, fine.ScourOffCentre);
        Assert.Equal(0, fine.NoDeposit);
        // A thread below the join (the #220 picture): width 1 for the cells below an arm of width 2.
        for (int x = 10; x < SizeX; x++)
            width[At(x, 5)] = 0.5f;
        JunctionAudit thread = Confluences.Audit(zones, cells, receiver, width, moving, deposit, SizeX);
        Assert.Equal(1, thread.Narrowed);
        Assert.True(thread.WorstWidthRatio < 0.8f);
        // No deposit in the zone is reported.
        Assert.Equal(1, Confluences.Audit(zones, cells, receiver, width, moving, new float[width.Length], SizeX).NoDeposit);
    }

    /// <summary>The water of the tee's cells where a width is the root of the water: 16 and the tributary's 4 make 20 below the join.</summary>
    private static float[] TeeWater(List<int> cells)
    {
        var water = new float[SizeX * SizeZ];
        foreach (int c in cells)
            water[c] = c / SizeX != 5 ? 4f : c % SizeX < 10 ? 16f : 20f;
        return water;
    }

    /// <summary>However many arms reach a river inside its width, it stays as wide as its water makes it (issue 391).</summary>
    [Fact]
    public void WidthContinuity_ManyArmsDoNotAddUpToAWiderRiver()
    {
        var (cells, receiver, _, _, _, width) = Tee(6f);
        var moving = new bool[width.Length];
        float[] water = TeeWater(cells), own = System.Array.ConvertAll(water, Mathf.Sqrt);
        foreach (int c in cells)
        {
            moving[c] = true;
            // Every arm is drawn half as wide again as its water makes it, a small one ten times: banks, or a least width.
            width[c] = own[c] * (c / SizeX == 5 ? 1.5f : 10f);
            water[c] = c / SizeX == 5 ? water[c] : 0.01f;
        }
        width[JoinCell] = 1f;
        Confluences.WidthContinuity(cells, receiver, width, moving, 0.04f, water, own, w => w, w => w);
        Assert.InRange(width[JoinCell], 1.5f * Mathf.Sqrt(20f), 1.51f * Mathf.Sqrt(20f));
    }

    /// <summary>Two arms that are all but dry, drawn as narrow as any channel is, meet where a little water runs: a stream, not a sea (issue 391).</summary>
    [Fact]
    public void WidthContinuity_TheLeastDrawnWidthIsNotCarriedThroughAJunction()
    {
        var (cells, receiver, _, _, _, width) = Tee(6f);
        const float least = 2f;
        var geometry = ChannelGeometry.TrueScale(0.04f);
        var moving = new bool[width.Length];
        float[] water = new float[width.Length], own = new float[width.Length];
        foreach (int c in cells)
        {
            moving[c] = true;
            width[c] = least;
            water[c] = c / SizeX == 5 && c % SizeX >= 10 ? 3000f : 1e-6f;
            own[c] = Confluences.OwnWidth(water[c], least, geometry);
        }
        Confluences.WidthContinuity(cells, receiver, width, moving, 0.04f, water, own, geometry.RealWidthOfMapWidth, geometry.MapWidthOfRealWidth);
        Assert.InRange(width[JoinCell], least, Mathf.Max(least, geometry.MapWidth(3000f)) + 0.01f);
    }

    [Fact]
    public void WidthContinuity_HoldsTheJoinedWidthBelowAJoin_AndEasesBack_WithoutWideningElsewhere()
    {
        var (cells, receiver, _, _, _, width) = Tee(6f);
        var moving = new bool[width.Length];
        foreach (int c in cells)
            moving[c] = true;
        for (int x = 0; x < SizeX; x++)
            width[At(x, 5)] = x < 10 ? 4f : 1f;
        float[] before = (float[])width.Clone();
        Confluences.WidthContinuity(cells, receiver, width, moving, 0.04f, TeeWater(cells), System.Array.ConvertAll(TeeWater(cells), Mathf.Sqrt), w => w, w => w);
        // The joined width is the root of the arms' squares (4 and the tributary's 2).
        Assert.Equal(Mathf.Sqrt(4f * 4f + 2f * 2f), width[JoinCell], 3);
        for (int x = 11; x < SizeX; x++)
            Assert.True(width[At(x, 5)] >= width[At(x - 1, 5)] - 0.2f && width[At(x, 5)] >= before[At(x, 5)]);
        // Upstream of the join nothing changed.
        for (int x = 0; x < 10; x++)
            Assert.Equal(before[At(x, 5)], width[At(x, 5)]);
        Assert.True(Confluences.Audit(Zones(6f, out _), cells, receiver, width, moving, new float[width.Length], SizeX).Narrowed == 0);
    }

    [Fact]
    public void WidthContinuity_KeepsTheWaterOfTheRealRiver_WhereItWidens()
    {
        var (cells, receiver, _, _, _, width) = Tee(6f);
        var moving = new bool[width.Length];
        var depth = new float[width.Length];
        foreach (int c in cells)
        {
            moving[c] = true;
            depth[c] = 1f;
        }
        for (int x = 0; x < SizeX; x++)
            width[At(x, 5)] = x < 10 ? 4f : 1f;
        float[] before = (float[])width.Clone();
        // A landscape scale under which real width grows faster than the drawn one.
        float Real(float w) => 10f * w * w;
        Confluences.WidthContinuity(cells, receiver, width, moving, 0.04f, TeeWater(cells), System.Array.ConvertAll(TeeWater(cells), q => Real(Mathf.Sqrt(q))), Real, w => Mathf.Sqrt(w / 10f), depth, 0f);
        Assert.True(width[JoinCell] > before[JoinCell]);
        foreach (int c in cells)
            Assert.Equal(Real(before[c]), Real(width[c]) * Mathf.Pow(depth[c], 5f / 3f), 2);
    }
}
