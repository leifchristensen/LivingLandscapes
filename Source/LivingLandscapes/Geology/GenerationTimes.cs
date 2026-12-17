namespace LivingLandscapes.Geology;

/// <summary>
/// Measurement only: how long the last map's generation stages took, in milliseconds, for the export's metrics file
/// (<see cref="DevTools.RiverMetrics"/>). Nothing reads these back into the map.
/// </summary>
public static class GenerationTimes
{
    /// <summary>The whole geology stage up to the coast step (erosion model, rock, soil, channels' inputs).</summary>
    public static long GeologyMs;

    /// <summary>The erosion model alone (the part a smaller computed area would shorten).</summary>
    public static long ErosionMs;

    /// <summary>The channel stage: routing, carving, sediment and feedback passes.</summary>
    public static long ChannelsMs;

    public static long Since(long startTimestamp) =>
        (System.Diagnostics.Stopwatch.GetTimestamp() - startTimestamp) * 1000 / System.Diagnostics.Stopwatch.Frequency;
}
