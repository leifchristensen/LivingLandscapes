using System.Collections.Generic;
using System.Linq;
using LivingLandscapes.Geology;
using Xunit;

namespace LivingLandscapes.Tests;

public class ChannelTreeTests
{
    [Fact]
    public void ACellWhoseDonorHasALargerAreaStaysOnItsOwnRiver()
    {
        // Issue #377. Cell 0 is an unrelated one-cell stream, the smallest in the region. The river runs 1 -> 2 -> 3 -> 4, and
        // cell 2's drainage area is too large (a river counted twice), so the area falls from cell 2 to cell 3. Taken in order of
        // area, cell 3 came before its donor and was attached to the unrelated stream.
        int[] receiver = { -1, 2, 3, 4, -1 };
        float[] area = { 1f, 100f, 300f, 200f, 250f };
        ChannelTree.Channels channels = ChannelTree.Assign(receiver, area, c => true);
        Assert.Equal(2, channels.Courses.Count);
        Assert.Contains(channels.Courses, course => course.SequenceEqual(new[] { 0 }));
        Assert.Contains(channels.Courses, course => course.SequenceEqual(new[] { 1, 2, 3, 4 }));
    }

    [Fact]
    public void UpstreamFirstKeepsEveryDonorBeforeItsReceiverWhateverTheAreas()
    {
        // 0 -> 1 -> 2 -> 3 and 4 -> 2, with areas that fall downstream in two places.
        int[] receiver = { 1, 2, 3, -1, 2 };
        float[] area = { 50f, 10f, 5f, 1f, 7f };
        List<int> order = ChannelTree.UpstreamFirst(receiver, area, c => true);
        Assert.Equal(5, order.Count);
        for (int c = 0; c < receiver.Length; c++)
        {
            if (receiver[c] >= 0)
                Assert.True(order.IndexOf(c) < order.IndexOf(receiver[c]), $"cell {c} comes after its receiver {receiver[c]}");
        }
    }

    [Fact]
    public void UpstreamFirstIsTheOrderByAreaWhereAreaGrowsDownstream()
    {
        // Two branches joining at 4, then on to 5; equal areas (3 and 4's donors) are ranked by the tree.
        int[] receiver = { 1, 4, 3, 4, 5, -1 };
        float[] area = { 2f, 6f, 1f, 6f, 13f, 14f };
        Assert.Equal(new[] { 2, 0, 1, 3, 4, 5 }, ChannelTree.UpstreamFirst(receiver, area, c => true).ToArray());
    }

    [Fact]
    public void AtAJunctionTheLargerDonorKeepsItsChannelAndTheSmallerEndsThere()
    {
        // 0 -> 1 -> 4 (large) and 2 -> 3 -> 4 (small), then 4 -> 5.
        int[] receiver = { 1, 4, 3, 4, 5, -1 };
        float[] area = { 5f, 6f, 1f, 2f, 9f, 10f };
        ChannelTree.Channels channels = ChannelTree.Assign(receiver, area, c => true);
        int large = channels.Courses.FindIndex(course => course[0] == 0), small = channels.Courses.FindIndex(course => course[0] == 2);
        Assert.Equal(new[] { 0, 1, 4, 5 }, channels.Courses[large].ToArray());
        Assert.Equal(new[] { 2, 3, 4 }, channels.Courses[small].ToArray());
        Assert.Equal(large, channels.Parents[small]);
        Assert.Equal(-1, channels.Parents[large]);
        Assert.Equal(1, channels.Orders[small]);
        Assert.Equal(2, channels.Orders[large]);
    }

    [Fact]
    public void CellsBelowTheChannelThresholdAreLeftOut()
    {
        int[] receiver = { 1, 2, -1 };
        float[] area = { 1f, 5f, 6f };
        ChannelTree.Channels channels = ChannelTree.Assign(receiver, area, c => area[c] >= 5f);
        Assert.Equal(new[] { 1, 2 }, channels.Courses.Single().ToArray());
    }
}
