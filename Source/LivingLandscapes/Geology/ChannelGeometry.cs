using System;

namespace LivingLandscapes.Geology;

/// <summary>
/// A channel's real size at the landscape scale (issue 388, owner 2026-12-24): a river keeps its real depth, speed and bed
/// slope, and only its width is shortened. Game-free; the laws are in <see cref="Principles.LandscapeScale"/>,
/// <see cref="Principles.HydraulicGeometry"/> and <see cref="Principles.FlowResistance"/>, and this binds them to one map's
/// values so every stage asks the same thing: the real river this channel is drawn from, its real depth and its real slope.
/// <para>
/// The model's discharge is relative, in the unit in which a channel is drawn <c>widthPerSqrtDischarge x sqrt(Q)</c> cells
/// wide; water is routed and joined in that unit, so drawn widths add as they always did. The real river is read from the
/// drawn width: a channel no wider than the true-scale length is its real size, a wider one is a wider real river drawn
/// narrower (<see cref="Principles.LandscapeScale.RealLength"/>).
/// </para>
/// <para>
/// The scale shortens a river as one feature. A channel wider than the tile's largest world river is that river with more
/// water in it (tributaries, rejoined branches), so it is read at that river's shortening: real width grows in proportion to
/// drawn width beyond it, as joined water widens a river at true scale. Read through the curve instead, a river half again as
/// wide as its class would stand for one three times as wide and far too deep. On a tile without a world river the map's own
/// streams are their real size at any width. A rule, tracked in issue 391: each river's own shortening should travel with its
/// water; until the routing carries that, the tile's largest river stands for all.
/// </para>
/// <para>
/// The same reading sets a channel's sediment (<see cref="RealWater"/>), so the rule's weak points show there too: a branch
/// narrower than the tile's largest river is read as a smaller real river and credited with less water per cell than its
/// parent, so where a shortened river divides its branches together can carry less than the river above them (two equal
/// branches of a huge river at 1 : 120 about two fifths less; nothing at true scale), and a world river whose water enters
/// over several cells brings in less load than one entering at a single cell. Each river's own shortening travelling with its
/// water would remove both.
/// </para>
/// </summary>
public sealed class ChannelGeometry
{
    private readonly float widthPerSqrtDischarge, cellSize;
    private readonly double tileMetres, ratio, trueScaleMetres;
    private readonly float largestRiverCells;
    private readonly double depthCoefficient, depthExponent;

    /// <param name="widthPerSqrtDischarge">Hydraulic geometry calibration: width in cells for a discharge of 1 (<see cref="TerrainChannelSettings.widthPerSqrtDischarge"/>).</param>
    /// <param name="cellSize">Metres per map cell.</param>
    /// <param name="tileMetres">The real distance between neighbouring world tile centres (m).</param>
    /// <param name="ratio">R of the landscape scale 1 : R (1 = true scale).</param>
    /// <param name="trueScaleMetres">The longest real length drawn at its real size (m).</param>
    /// <param name="largestRiverCells">The width (cells) the tile's largest world river is drawn; 0 without a world river.</param>
    /// <param name="depthCoefficient">A real river's depth (m) at a discharge of 1 m^3 / s (<see cref="TerrainChannelSettings.realDepthCoefficient"/>).</param>
    /// <param name="depthExponent">How fast a real river's depth grows with its discharge (<see cref="TerrainChannelSettings.realDepthExponent"/>).</param>
    public ChannelGeometry(float widthPerSqrtDischarge, float cellSize, double tileMetres, double ratio, double trueScaleMetres,
        float largestRiverCells = 0f, double depthCoefficient = Principles.HydraulicGeometry.RealDepthCoefficient,
        double depthExponent = Principles.HydraulicGeometry.RealDepthExponent)
    {
        this.largestRiverCells = largestRiverCells;
        this.depthCoefficient = depthCoefficient;
        this.depthExponent = depthExponent;
        this.widthPerSqrtDischarge = widthPerSqrtDischarge;
        this.cellSize = cellSize;
        this.tileMetres = tileMetres;
        this.ratio = ratio;
        this.trueScaleMetres = trueScaleMetres;
    }

    /// <summary>A geometry that shortens nothing (true scale): every channel is its real size.</summary>
    public static ChannelGeometry TrueScale(float widthPerSqrtDischarge, float cellSize = 1f,
        double depthCoefficient = Principles.HydraulicGeometry.RealDepthCoefficient, double depthExponent = Principles.HydraulicGeometry.RealDepthExponent) =>
        new ChannelGeometry(widthPerSqrtDischarge, cellSize, 0, Principles.LandscapeScale.TrueScaleRatio, 0, 0f, depthCoefficient, depthExponent);

    /// <summary>
    /// The model's discharge units per m^3 / s for this map (<see cref="Principles.HydraulicGeometry.ModelDischargePerCubicMetre"/>):
    /// it follows from the channel width setting and the real width relation, so the sediment conversion
    /// (<see cref="SedimentSettings.dischargePerCubicMetre"/>) is set from it and cannot drift from them. The width setting is
    /// read as the decimal number it was written as (0.04, not single precision's nearest 0.0399999991), so the shipped
    /// setting gives exactly 32,400.
    /// </summary>
    public float ModelDischargePerCubicMetre =>
        (float)Principles.HydraulicGeometry.ModelDischargePerCubicMetre((double)(decimal)widthPerSqrtDischarge * (double)(decimal)cellSize);

    /// <summary>
    /// The width (cells) a channel carrying <paramref name="discharge"/> is drawn: the hydraulic geometry in the model's
    /// unit, with the coefficient applied in single precision as the terrain code always did (#262). This is the width the
    /// flow alone gives, and it is what the real river (depth, slope, the sediment's water) is read from. The shaping stage
    /// (TerrainChannels.Shape) draws the channel itself a little differently: the seep is taken off first, and regime
    /// nudges, noise and a least width are applied.
    /// </summary>
    public float MapWidth(float discharge) =>
        discharge <= 0f ? 0f : widthPerSqrtDischarge * (float)Principles.HydraulicGeometry.Width(discharge, seepLoss: 0.0, widthPerSqrtDischarge: 1.0);

    /// <summary>
    /// The real width (m) of the river a channel drawn <paramref name="mapWidth"/> cells wide stands for: read through the
    /// landscape scale up to the width of the tile's largest world river (or the true-scale length, if that is wider), and in
    /// proportion to the drawn width beyond it.
    /// </summary>
    public float RealWidthOfMapWidth(float mapWidth)
    {
        double metres = (double)mapWidth * cellSize;
        double river = Math.Max(trueScaleMetres, (double)largestRiverCells * cellSize);
        if (river <= 0 || metres <= river)
            return Principles.LandscapeScale.RealLengthFloat(metres, tileMetres, ratio, trueScaleMetres);
        return (float)(Principles.LandscapeScale.RealLength(river, tileMetres, ratio, trueScaleMetres) * (metres / river));
    }

    /// <summary>The width (cells) a river <paramref name="realWidth"/> metres wide is drawn: the inverse of <see cref="RealWidthOfMapWidth"/>.</summary>
    public float MapWidthOfRealWidth(float realWidth)
    {
        double river = Math.Max(trueScaleMetres, (double)largestRiverCells * cellSize), real = river <= 0 ? 0 : Principles.LandscapeScale.RealLength(river, tileMetres, ratio, trueScaleMetres);
        double metres = river <= 0 || realWidth <= real ? Principles.LandscapeScale.MapLength(realWidth, tileMetres, ratio, trueScaleMetres) : river * (realWidth / real);
        return (float)(metres / cellSize);
    }

    /// <summary>The real width (m) of the river a channel carrying <paramref name="discharge"/> stands for.</summary>
    public float RealWidth(float discharge) => RealWidthOfMapWidth(MapWidth(discharge));

    /// <summary>The real mean depth (m) of the river a channel carrying <paramref name="discharge"/> stands for.</summary>
    public float Depth(float discharge) =>
        discharge <= 0f ? 0f : Principles.HydraulicGeometry.RealDepthForWidthFloat(RealWidth(discharge), depthCoefficient, depthExponent);

    /// <summary>The real mean depth (m) of the river a channel drawn <paramref name="mapWidth"/> cells wide stands for.</summary>
    public float DepthOfMapWidth(float mapWidth) =>
        mapWidth <= 0f ? 0f : Principles.HydraulicGeometry.RealDepthForWidthFloat(RealWidthOfMapWidth(mapWidth), depthCoefficient, depthExponent);

    /// <summary>
    /// The water (model units) the real river carries through the drawn width of a channel whose relative discharge is
    /// <paramref name="discharge"/> (<see cref="Principles.LandscapeScale.WaterThroughDrawnWidthFloat"/>): what the river's
    /// sediment amounts are worked out from, so that each cell of its width carries and lays what a metre of the real river
    /// does, at every landscape scale. A channel at its real size returns its discharge unchanged.
    /// </summary>
    public float RealWater(float discharge)
    {
        float drawn = MapWidth(discharge);
        return drawn <= 0f ? discharge : Principles.LandscapeScale.WaterThroughDrawnWidthFloat(discharge, RealWidthOfMapWidth(drawn), drawn * cellSize);
    }

    /// <summary>
    /// The bed slope (m per m) a river drawn <paramref name="mapWidth"/> cells wide falls at: the graded slope of the real
    /// river with this map's depth relation, unchanged by the landscape scale.
    /// </summary>
    public float GradedSlopeOfMapWidth(float mapWidth, double manningN) =>
        Principles.FlowResistance.GradedSlopeForWidthFloat(RealWidthOfMapWidth(mapWidth), manningN, depthCoefficient, depthExponent);

    /// <summary>The bed slope (m per m) of the river a channel carrying <paramref name="discharge"/> (model units) stands for: what a river entering the map is loaded on.</summary>
    public float GradedSlope(float discharge) =>
        GradedSlopeOfMapWidth(MapWidth(discharge), Principles.FlowResistance.DefaultManningN);
}
