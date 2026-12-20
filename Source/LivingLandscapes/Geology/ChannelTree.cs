using System;
using System.Collections.Generic;

namespace LivingLandscapes.Geology;

/// <summary>
/// The channels of a drainage tree (rules V1, V2): each channel runs from its source down to where it joins a larger one, keeping
/// the larger donor's identity through each junction. Pure, no game types, so unit tests link this file.
/// </summary>
public static class ChannelTree
{
    /// <summary>The channels of one drainage tree, by channel index.</summary>
    public sealed class Channels
    {
        /// <summary>Each channel's cells, upstream to downstream; a channel that joins another ends on the junction cell.</summary>
        public readonly List<List<int>> Courses = new List<List<int>>();

        /// <summary>Each channel's stream order (Strahler): 1 for a source channel, one more where two of equal order join.</summary>
        public readonly List<int> Orders = new List<int>();

        /// <summary>The channel each one joins at its last cell (-1: it runs to the end of the tree).</summary>
        public readonly List<int> Parents = new List<int>();
    }

    /// <summary>
    /// The channel cells with every donor before its receiver; among the cells whose donors are all done, the smallest drainage
    /// area comes first. The drainage tree decides the order, the area only ranks cells the tree does not relate: where area
    /// grows downstream (as it does by mass conservation) this is the order by area, and where an area is wrong the order still
    /// follows the water (issue #377: a cell handled before its donor was attached to an unrelated channel).
    /// </summary>
    public static List<int> UpstreamFirst(int[] receiver, float[] area, Func<int, bool> isChannel)
    {
        // Equal areas (a world river's entry makes neighbouring cells' areas equal in a float) are ranked by the tree itself.
        List<int> byTree = RiverEntryRules.DonorsFirst(receiver, isChannel);
        var rank = new int[receiver.Length];
        var pending = new int[receiver.Length];
        for (int i = 0; i < byTree.Count; i++)
        {
            int c = byTree[i];
            rank[c] = i;
            int r = receiver[c];
            if (r >= 0 && isChannel(r))
                pending[r]++;
        }
        var ready = new SortedSet<int>(Comparer<int>.Create((a, b) =>
        {
            int d = area[a].CompareTo(area[b]);
            return d != 0 ? d : rank[a].CompareTo(rank[b]);
        }));
        foreach (int c in byTree)
        {
            if (pending[c] == 0)
                ready.Add(c);
        }
        var order = new List<int>(byTree.Count);
        while (ready.Count > 0)
        {
            int c = ready.Min;
            ready.Remove(c);
            order.Add(c);
            int r = receiver[c];
            if (r >= 0 && isChannel(r) && --pending[r] == 0)
                ready.Add(r);
        }
        return order;
    }

    /// <summary>
    /// Cuts the drainage tree (<paramref name="receiver"/>) into channels over the cells where <paramref name="isChannel"/> holds.
    /// At a junction the donor with the larger drainage area keeps its channel; the others end there, joining it.
    /// </summary>
    public static Channels Assign(int[] receiver, float[] area, Func<int, bool> isChannel)
    {
        int n = receiver.Length;
        // Channel donors of each channel cell.
        var donors = new List<int>[n];
        for (int c = 0; c < n; c++)
        {
            if (!isChannel(c))
                continue;
            int r = receiver[c];
            if (r >= 0 && isChannel(r))
                (donors[r] ??= new List<int>()).Add(c);
        }
        var channelOf = new int[n];
        var order = new int[n];
        var result = new Channels();
        foreach (int c in UpstreamFirst(receiver, area, isChannel))
        {
            List<int> from = donors[c];
            int main = -1, top = 0, topCount = 0;
            if (from != null)
            {
                foreach (int d in from)
                {
                    if (main < 0 || area[d] > area[main])
                        main = d;
                    if (order[d] > top)
                    {
                        top = order[d];
                        topCount = 1;
                    }
                    else if (order[d] == top)
                        topCount++;
                }
            }
            order[c] = Principles.DrainageNetwork.StrahlerOrder(top, topCount);
            if (main < 0)
            {
                channelOf[c] = result.Courses.Count;
                result.Courses.Add(new List<int>());
                result.Orders.Add(0);
                result.Parents.Add(-1);
            }
            else
                channelOf[c] = channelOf[main];
            result.Courses[channelOf[c]].Add(c);
            result.Orders[channelOf[c]] = Math.Max(result.Orders[channelOf[c]], order[c]);
            // The smaller donors end here, joining this channel.
            if (from == null)
                continue;
            foreach (int d in from)
            {
                if (d == main)
                    continue;
                result.Courses[channelOf[d]].Add(c);
                result.Parents[channelOf[d]] = channelOf[c];
            }
        }
        return result;
    }
}
