using System;

namespace LivingLandscapes.Geology;

/// <summary>
/// A channel's shape from the water it carries, at the landscape scale (issue 388, owner 2026-12-24): a river keeps its real
/// depth, speed and bed slope, and only its width is shortened. Game-free; the laws are in <see cref="Principles.LandscapeScale"/>
/// and <see cref="Principles.HydraulicGeometry"/>, and this binds them to one map's values so every stage asks the same thing:
/// the real river that carries this much water on the map, its width as drawn, and its real depth.
/// <para>
/// Discharge is in the model's units, in which a channel at true scale is <c>widthPerSqrtDischarge x sqrt(Q)</c> cells wide.
/// A channel no wider than the true-scale length is drawn at its real size, so for it nothing here differs from the plain
/// hydraulic geometry.
/// </para>
/// </summary>
public sealed class ChannelGeometry
{
    private readonly float widthPerSqrtDischarge, cellSize;
    private readonly double tileMetres, ratio, trueScaleMetres;

    /// <param name="widthPerSqrtDischarge">Hydraulic geometry calibration: width in cells for a discharge of 1 (<see cref="TerrainChannelSettings.widthPerSqrtDischarge"/>).</param>
    /// <param name="cellSize">Metres per map cell.</param>
    /// <param name="tileMetres">The real distance between neighbouring world tile centres (m).</param>
    /// <param name="ratio">R of the landscape scale 1 : R (1 = true scale).</param>
    /// <param name="trueScaleMetres">The longest real length drawn at its real size (m).</param>
    public ChannelGeometry(float widthPerSqrtDischarge, float cellSize, double tileMetres, double ratio, double trueScaleMetres)
    {
        this.widthPerSqrtDischarge = widthPerSqrtDischarge;
        this.cellSize = cellSize;
        this.tileMetres = tileMetres;
        this.ratio = ratio;
        this.trueScaleMetres = trueScaleMetres;
    }

    /// <summary>A geometry that shortens nothing (true scale): the plain hydraulic geometry.</summary>
    public static ChannelGeometry TrueScale(float widthPerSqrtDischarge, float cellSize = 1f) =>
        new ChannelGeometry(widthPerSqrtDischarge, cellSize, 0, Principles.LandscapeScale.TrueScaleRatio, 0);

    /// <summary>Hydraulic geometry calibration in metres: width in metres for a discharge of 1.</summary>
    private double MetresPerSqrtDischarge => (double)widthPerSqrtDischarge * cellSize;

    /// <summary>The real width (m) of the river that carries <paramref name="discharge"/> on the map.</summary>
    public float RealWidth(float discharge) =>
        (float)Principles.LandscapeScale.RealWidthForMapDischarge(discharge, MetresPerSqrtDischarge, tileMetres, ratio, trueScaleMetres);

    /// <summary>
    /// The width (cells) a channel carrying <paramref name="discharge"/> is drawn. A channel at true scale gets the float
    /// arithmetic the terrain code always used (coefficient x sqrt(Q) in single precision), so small streams keep their
    /// cells (#262); a wider river is its real width drawn at the landscape scale.
    /// </summary>
    public float MapWidth(float discharge)
    {
        if (discharge <= 0f)
            return 0f;
        float unshortened = widthPerSqrtDischarge * (float)Principles.HydraulicGeometry.Width(discharge, seepLoss: 0.0, widthPerSqrtDischarge: 1.0);
        if (trueScaleMetres <= 0 || unshortened * cellSize <= trueScaleMetres)
            return unshortened;
        return (float)(Principles.LandscapeScale.MapLength(RealWidth(discharge), tileMetres, ratio, trueScaleMetres) / cellSize);
    }

    /// <summary>The real mean depth (m) of the river that carries <paramref name="discharge"/> on the map.</summary>
    public float Depth(float discharge) =>
        discharge <= 0f ? 0f : (float)Principles.HydraulicGeometry.RealDepthForWidth(RealWidth(discharge));

    /// <summary>The real width (m) of a river drawn <paramref name="mapWidth"/> cells wide.</summary>
    public float RealWidthOfMapWidth(float mapWidth) =>
        (float)Principles.LandscapeScale.RealLength((double)mapWidth * cellSize, tileMetres, ratio, trueScaleMetres);

    /// <summary>The water (model discharge units) a river of this real width (m) carries on the map.</summary>
    public float DischargeForRealWidth(float realWidth) =>
        (float)Principles.LandscapeScale.MapDischargeForRealWidth(realWidth, MetresPerSqrtDischarge, tileMetres, ratio, trueScaleMetres);

    /// <summary>
    /// The water (model discharge units) a channel drawn <paramref name="mapWidth"/> cells wide carries. For a channel at
    /// true scale this is the float arithmetic the terrain code always used (<see cref="Principles.HydraulicGeometry.DischargeForWidthFloat"/>).
    /// </summary>
    public float DischargeForMapWidth(float mapWidth)
    {
        if (mapWidth <= 0f)
            return 0f;
        if (trueScaleMetres <= 0 || mapWidth * cellSize <= trueScaleMetres)
            return Principles.HydraulicGeometry.DischargeForWidthFloat(mapWidth, widthPerSqrtDischarge);
        return DischargeForRealWidth(RealWidthOfMapWidth(mapWidth));
    }

    /// <summary>
    /// A channel's size as the water regimes read it: the discharge the plain hydraulic geometry gives its drawn width, the
    /// unit the regimes' thresholds were set in. For a channel at true scale that is its own discharge.
    /// </summary>
    public float DischargeOfDrawnWidth(float discharge)
    {
        if (discharge <= 0f)
            return discharge;
        float unshortened = widthPerSqrtDischarge * (float)Principles.HydraulicGeometry.Width(discharge, seepLoss: 0.0, widthPerSqrtDischarge: 1.0);
        if (trueScaleMetres <= 0 || unshortened * cellSize <= trueScaleMetres)
            return discharge;
        return Principles.HydraulicGeometry.DischargeForWidthFloat(MapWidth(discharge), widthPerSqrtDischarge);
    }

    /// <summary>
    /// The width (cells) of the river below a junction of rivers drawn these widths: their water adds, and the joined water
    /// makes its own width.
    /// </summary>
    public float JoinedMapWidth(System.Collections.Generic.IEnumerable<float> mapWidths)
    {
        float sum = 0f;
        foreach (float w in mapWidths)
            sum += DischargeForMapWidth(w);
        return MapWidth(sum);
    }

    /// <summary>
    /// The bed slope (m per m) a river drawn <paramref name="mapWidth"/> cells wide falls at: the graded slope of the real
    /// river (<see cref="Principles.FlowResistance.GradedSlopeForWidthFloat"/>), unchanged by the landscape scale.
    /// </summary>
    public float GradedSlopeOfMapWidth(float mapWidth, double manningN) =>
        Principles.FlowResistance.GradedSlopeForWidthFloat(RealWidthOfMapWidth(mapWidth), manningN);
}
