using System.Collections.Generic;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

/// <summary>
/// L19 (L14 deep review F2): a grain keeps its size when it is picked up. Sand a river takes up from a beach is booked as the sand
/// class, not split with the bedrock's grain mix (which booked most of it as gravel at delta mouths).
/// </summary>
public class BeachSandGrainTests
{
    /// <summary>
    /// A straight channel over beach sand on unerodible rock (rock strength 1: the bed and banks supply nothing), no river entering and
    /// nothing gouged: the whole supply is the beach top-up, so only the sand class is supplied and deposited, with the threshold of
    /// motion on and off.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SupplyThatIsAllBeachTopUp_IsOnlySand(bool motionThreshold)
    {
        const int n = 12;
        var cells = new List<int>();
        var receiver = new int[n];
        var filled = new float[n];
        var discharge = new float[n];
        var speed = new float[n];
        var depth = new float[n];
        var rock = new float[n];
        var beach = new bool[n];
        for (int x = 0; x < n; x++)
        {
            cells.Add(x);
            receiver[x] = x < n - 1 ? x + 1 : -1;
            filled[x] = 3f - 0.02f * x;
            discharge[x] = 10f;
            speed[x] = 1.2f;
            depth[x] = 1f;
            rock[x] = 1f;
            beach[x] = true;
        }
        var p = new SedimentSettings { motionThreshold = motionThreshold };
        var grains = new GrainLoads(p, speed, depth);
        Sediment.Deposits(cells, receiver, discharge, 1f, filled, new float[n], rock, null, n, p,
            out float[] deposit, out _, out _, out _, out float eroded, out _, sand: beach, grains: grains);

        int sandClass = grains.SandClass;
        Assert.Equal("sand", p.grains[sandClass].name);
        Assert.True(eroded > 0f, "the beach top-up must supply something");
        Assert.Equal(0f, grains.SuppliedByBed);
        Assert.True(grains.SuppliedByLooseSand > 0f);
        for (int i = 0; i < grains.Count; i++)
        {
            if (i == sandClass)
            {
                Assert.True(grains.Supplied[i] > 0f);
                continue;
            }
            Assert.Equal(0f, grains.Supplied[i]);
            Assert.Equal(0f, grains.Deposited[i]);
            for (int c = 0; c < n; c++)
                Assert.Equal(0f, grains.Deposit[i][c]);
        }
    }

    /// <summary>The beach mix is one-hot on the sand class of the default table.</summary>
    [Fact]
    public void BeachMix_IsAllSand()
    {
        var p = new SedimentSettings();
        var grains = new GrainLoads(p, new float[1], new float[1]);
        var shares = new float[grains.Count];
        grains.BeachMix(shares);
        for (int i = 0; i < shares.Length; i++)
            Assert.Equal(p.grains[i].name == "sand" ? 1f : 0f, shares[i]);
    }
}
