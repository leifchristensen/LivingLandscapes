using System;
using System.Globalization;

namespace LivingLandscapes.Geology;

/// <summary>
/// Measures where a finished model landscape's height comes from: uneven uplift (ground that stands high because it rose
/// faster) or carving (ground that stands high because erosion has not removed it). Geology keeps three movements apart:
/// surface uplift = uplift of rock - rock removed (England and Molnar 1990). The erosion model knows all three per cell: how
/// far the rock rose, how high the surface stands, and the difference. It only counts and reports (issue 401, step 0 of
/// Docs/RELIEF-FROM-EROSION.md in the knowledge repository): no pass or fail, no threshold, and nothing in generation reads it.
/// "Rock removed" is everything that leaves the surface below where the rock rose to: stream cutting, soil creep, outlets
/// held at their level and a world river's bed pushed down along its course; sediment that stays on a cell counts against it.
/// Game-free so it can be unit tested.
/// </summary>
public static class ReliefSource
{
    /// <summary>What <see cref="Measure"/> found. Heights are the erosion model's own units.</summary>
    public readonly struct Result
    {
        /// <summary>Land cells measured.</summary>
        public readonly int Cells;

        /// <summary>Highest minus lowest land surface.</summary>
        public readonly float Relief;

        /// <summary>
        /// Share of the differences in land height that the differences in rock rise account for (the squared correlation of
        /// height with rise over the land cells): 1 when the hills are the uplift pattern, 0 when the land rose evenly and
        /// every difference in height was carved. NaN when the land is level or rose evenly to the last digit.
        /// Negative when the ground that rose most stands lowest (height runs against the rise): the share with a minus sign.
        /// </summary>
        public readonly float UpliftShare;

        /// <summary>Share of the rock that rose under the highest land cell which erosion removed from it.</summary>
        public readonly float TopRemoved;

        /// <summary>Rock removed, averaged over the land, as a share of the relief.</summary>
        public readonly float MeanRemoved;

        /// <summary>
        /// The largest rise of rock under any land cell divided by the relief: how far the cutting has got. A model of this
        /// kind reaches balance between uplift and erosion at about 3 (Howard 1994, abstract).
        /// </summary>
        public readonly float RiseOverRelief;

        public Result(int cells, float relief, float upliftShare, float topRemoved, float meanRemoved, float riseOverRelief)
        {
            Cells = cells;
            Relief = relief;
            UpliftShare = upliftShare;
            TopRemoved = topRemoved;
            MeanRemoved = meanRemoved;
            RiseOverRelief = riseOverRelief;
        }
    }

    /// <param name="height">Surface height per cell.</param>
    /// <param name="risen">How far the rock under each cell rose over the run.</param>
    /// <param name="sea">Cells under the sea (left out); null when there is none.</param>
    public static Result Measure(float[] height, float[] risen, bool[] sea)
    {
        int cells = 0, top = -1;
        double sumH = 0.0, sumR = 0.0, removed = 0.0;
        float low = float.MaxValue, high = float.MinValue, mostRisen = 0f;
        for (int i = 0; i < height.Length; i++)
        {
            if (sea != null && sea[i])
                continue;
            cells++;
            sumH += height[i];
            sumR += risen[i];
            removed += risen[i] - height[i];
            low = Math.Min(low, height[i]);
            mostRisen = Math.Max(mostRisen, risen[i]);
            if (height[i] > high)
            {
                high = height[i];
                top = i;
            }
        }
        if (cells == 0)
            return new Result(0, 0f, float.NaN, float.NaN, float.NaN, float.NaN);
        double meanH = sumH / cells, meanR = sumR / cells, hh = 0.0, rr = 0.0, hr = 0.0;
        for (int i = 0; i < height.Length; i++)
        {
            if (sea != null && sea[i])
                continue;
            double dh = height[i] - meanH, dr = risen[i] - meanR;
            hh += dh * dh;
            rr += dr * dr;
            hr += dh * dr;
        }
        float relief = high - low;
        float share = hh > 0.0 && rr > 0.0 ? (float)(Math.Sign(hr) * hr * hr / (hh * rr)) : float.NaN;
        float topRemoved = risen[top] > 0f ? (risen[top] - height[top]) / risen[top] : float.NaN;
        float meanRemoved = relief > 0f ? (float)(removed / cells) / relief : float.NaN;
        float stage = relief > 0f ? mostRisen / relief : float.NaN;
        return new Result(cells, relief, share, topRemoved, meanRemoved, stage);
    }

    /// <summary>The report line for a run's log.</summary>
    public static string Line(Result r)
    {
        // Adding 0 turns a rounded "-0" into "0".
        string Share(float v) => float.IsNaN(v) ? "n/a" : ((float)Math.Round(v * 100f) + 0f).ToString("F0", CultureInfo.InvariantCulture) + " %";
        string Number(float v) => float.IsNaN(v) ? "n/a" : v.ToString("F2", CultureInfo.InvariantCulture);
        return $"[LivingLandscapes] Relief source (report only): {Share(Math.Abs(r.UpliftShare))} of the differences in land height {(r.UpliftShare < 0f ? "run against" : "follow")} uneven uplift; " +
               $"the highest point lost {Share(r.TopRemoved)} of the rock that rose under it; rock removed averages {Number(r.MeanRemoved)} of the relief; " +
               $"rise over relief {Number(r.RiseOverRelief)} ({r.Cells} land cells of the erosion model).";
    }
}
