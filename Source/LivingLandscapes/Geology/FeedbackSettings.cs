namespace LivingLandscapes.Geology;

/// <summary>Tuning of TerrainChannels' feedback passes (P7 deposits change the ground the water is routed over).</summary>
public class FeedbackSettings
{
    /// <summary>Routing passes in which the network's deposits raise the ground before the water is routed again (0: none).</summary>
    public int passes = 3;

    /// <summary>
    /// The span of the river's history one pass stands for, as a share of the accumulation time: the passes share it evenly, so together
    /// they raise the ground by the rivers' load once (conservation of sediment). It was a hand-set 0.6 of the whole load in every pass,
    /// 1.8 times the load over three passes (owner decision 2026-12-17: count the sediment once).
    /// </summary>
    public float PassShare => passes > 0 ? 1f / passes : 0f;
}
