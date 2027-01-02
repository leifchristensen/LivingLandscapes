using UnityEngine;

namespace LivingLandscapes.Geology;

/// <summary>
/// A channel's real size at the landscape scale (issue 388, owner 2026-12-24): a river keeps its real depth, speed and bed
/// slope, and only its width is shortened. Game-free; the laws are in <see cref="Principles.LandscapeScale"/>,
/// <see cref="Principles.HydraulicGeometry"/> and <see cref="Principles.FlowResistance"/>, and this binds them to one map's
/// values so every stage asks the same thing: the real river this channel is drawn from, its real depth and its real slope.
/// <para>
/// The water routed down the map is the real river's own flow (issue 391, owner 2026-12-31), counted in a unit of 1 / 32,400 m^3 / s
/// (<see cref="ModelDischargePerCubicMetre"/>), so it adds up where rivers join and divide. Its real width follows from it, and
/// only then is the river drawn: at its real size up to the true-scale length, shortened beyond it
/// (<see cref="Principles.LandscapeScale.MapLength"/>). Every river is read through the same curve, so a branch with a given flow
/// looks like any other river with that flow.
/// </para>
/// </summary>
public sealed class ChannelGeometry
{
    private readonly float widthPerSqrtDischarge, cellSize;
    private readonly double tileMetres, ratio, trueScaleMetres;
    private readonly double depthCoefficient, depthExponent;

    /// <summary>What the banks withstand (Pa; 0: width and depth follow from the flow alone) and the bed's median gravel (m): <see cref="Principles.BankLimitedRiver"/>.</summary>
    private readonly double bankStress, bedGrain;

    /// <summary>
    /// What the gravel bed of a river of this flow (model units) withstands (Pa): it holds the river where that is more than the banks withstand
    /// (<see cref="Principles.BankLimitedRiver.GravelStress"/>; owner 2026-12-31: "bed counts too").
    /// </summary>
    public float BedStress(float discharge) => ByBanks ? (float)Principles.BankLimitedRiver.GravelStress(discharge / ModelDischargePerCubicMetre, bedGrain) : 0f;

    /// <summary>What the width and depth of a river of this flow are planned for (Pa): its bed or banks of soil, whichever withstands more.</summary>
    public float PlannedStress(float discharge) => Mathf.Max((float)bankStress, BedStress(discharge));

    /// <summary>What the gravel of the bed withstands (Pa), as a bank of it does.</summary>
    public float GravelStress => (float)Principles.BankStress.ShieldsCriticalStress(bedGrain, Principles.BankStress.ShieldsParameter(bedGrain));

    /// <summary>The median gravel of the beds (m).</summary>
    public float BedGrain => (float)bedGrain;

    /// <summary>Width and depth follow from what the banks withstand (issue 390).</summary>
    public bool ByBanks => bankStress > 0;

    /// <param name="widthPerSqrtDischarge">Hydraulic geometry calibration: width in cells for a discharge of 1 (<see cref="TerrainChannelSettings.widthPerSqrtDischarge"/>).</param>
    /// <param name="cellSize">Metres per map cell.</param>
    /// <param name="tileMetres">The real distance between neighbouring world tile centres (m).</param>
    /// <param name="ratio">R of the landscape scale 1 : R (1 = true scale).</param>
    /// <param name="trueScaleMetres">The longest real length drawn at its real size (m).</param>
    /// <param name="depthCoefficient">A real river's depth (m) at a discharge of 1 m^3 / s (<see cref="TerrainChannelSettings.realDepthCoefficient"/>).</param>
    /// <param name="depthExponent">How fast a real river's depth grows with its discharge (<see cref="TerrainChannelSettings.realDepthExponent"/>).</param>
    public ChannelGeometry(float widthPerSqrtDischarge, float cellSize, double tileMetres, double ratio, double trueScaleMetres,
        double depthCoefficient = Principles.HydraulicGeometry.RealDepthCoefficient,
        double depthExponent = Principles.HydraulicGeometry.RealDepthExponent, double bankStress = 0, double bedGrain = 0)
    {
        this.bedGrain = bedGrain;
        this.bankStress = bankStress;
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
        new ChannelGeometry(widthPerSqrtDischarge, cellSize, 0, Principles.LandscapeScale.TrueScaleRatio, 0, depthCoefficient, depthExponent);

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
    /// The real width (m) of the river that carries <paramref name="discharge"/>: the hydraulic geometry in the model's unit, with the
    /// coefficient applied in single precision as the terrain code always did (#262).
    /// </summary>
    public float RealWidth(float discharge) => OwnCells(discharge) * cellSize;

    /// <summary>
    /// The width (cells) a channel carrying <paramref name="discharge"/> is drawn: its real width, shortened by the landscape scale. The
    /// shaping stage (TerrainChannels.Shape) draws the channel itself a little differently: the seep is taken off first, and regime
    /// nudges, noise and a least width are applied.
    /// </summary>
    public float MapWidth(float discharge)
    {
        float cells = OwnCells(discharge);
        return cells * cellSize <= trueScaleMetres || trueScaleMetres <= 0 ? cells : MapWidthOfRealWidth(cells * cellSize);
    }

    /// <summary>The width (cells) of the river that carries <paramref name="discharge"/> at its real size.</summary>
    public float OwnCells(float discharge) =>
        discharge <= 0f ? 0f
        : ByBanks ? (float)(Principles.BankLimitedRiver.Width(discharge / ModelDischargePerCubicMetre, bedGrain, PlannedStress(discharge)) / cellSize)
        : widthPerSqrtDischarge * (float)Principles.HydraulicGeometry.Width(discharge, seepLoss: 0.0, widthPerSqrtDischarge: 1.0);

    /// <summary>The water (model units) a stream loses into its bed per cell of its length: by its own width, not the width it is drawn at.</summary>
    /// <param name="loss">Loss per cell of bed (model units).</param>
    public float BedLoss(float loss, float discharge) => loss * OwnCells(discharge);

    /// <summary>The flow (model units) of a river <paramref name="cells"/> cells wide at its real size: the inverse of <see cref="OwnCells"/>.</summary>
    private float DischargeOfOwnCells(float cells) => ByBanks ? FlowOfRealWidth(cells * cellSize) * ModelDischargePerCubicMetre
        : Principles.HydraulicGeometry.DischargeForWidthFloat(cells, widthPerSqrtDischarge);

    /// <summary>The flow (m^3 / s) of a real river this wide (m).</summary>
    public float FlowOfRealWidth(float realWidth) => (float)(ByBanks
        ? System.Math.Max(Principles.BankLimitedRiver.DischargeForWidth(realWidth, bedGrain, bankStress),
            // Whichever withstands more makes the river narrower, so a river of a given width carries the larger of the two flows.
            Principles.BankLimitedRiver.DischargeForGravelWidth(realWidth, bedGrain))
        : Principles.HydraulicGeometry.RealDischargeForWidth(realWidth));

    /// <summary>The width (cells) a river of this flow (m^3 / s) is drawn: a world river's by its class.</summary>
    public float MapWidthOfFlow(float flow) => ByBanks ? MapWidth(flow * ModelDischargePerCubicMetre)
        : MapWidthOfRealWidth((float)Principles.HydraulicGeometry.Width(flow, 0.0, Principles.HydraulicGeometry.RealWidthCoefficient));

    /// <summary>The real width (m) of the river a channel drawn <paramref name="mapWidth"/> cells wide stands for: read back through the landscape scale.</summary>
    public float RealWidthOfMapWidth(float mapWidth) =>
        Principles.LandscapeScale.RealLengthFloat((double)mapWidth * cellSize, tileMetres, ratio, trueScaleMetres);

    /// <summary>The width (cells) a river <paramref name="realWidth"/> metres wide is drawn: the inverse of <see cref="RealWidthOfMapWidth"/>.</summary>
    public float MapWidthOfRealWidth(float realWidth) =>
        (float)(Principles.LandscapeScale.MapLength(realWidth, tileMetres, ratio, trueScaleMetres) / cellSize);

    /// <summary>The water (model units) of the real river a channel drawn <paramref name="mapWidth"/> cells wide stands for: what a world river of that class brings.</summary>
    public float DischargeOfMapWidth(float mapWidth) =>
        DischargeOfOwnCells(mapWidth * cellSize <= trueScaleMetres ? mapWidth : RealWidthOfMapWidth(mapWidth) / cellSize);

    /// <summary>The width (cells) a river is drawn where rivers drawn these widths have joined: their water adds up (issue 391).</summary>
    public float JoinedMapWidth(System.Collections.Generic.IReadOnlyList<float> mapWidths)
    {
        if (mapWidths.Count == 1)
            return mapWidths[0];
        float flow = 0f;
        foreach (float width in mapWidths)
            flow += DischargeOfMapWidth(width);
        return MapWidth(flow);
    }

    /// <summary>
    /// The water (model units) of a river whose real width is the width <paramref name="discharge"/> is drawn: for relations set on the
    /// size a river has on the map (the channel regimes' discharge limits, how far a river wets its banks and the land along it). A rule,
    /// tracked in issue 391: those limits belong on the real flow.
    /// </summary>
    public float DrawnSizeWater(float discharge)
    {
        float cells = OwnCells(discharge);
        return cells * cellSize <= trueScaleMetres || trueScaleMetres <= 0 ? discharge : DischargeOfOwnCells(MapWidth(discharge));
    }

    /// <summary>The real mean depth (m) of the river a channel carrying <paramref name="discharge"/> stands for.</summary>
    public float Depth(float discharge) =>
        discharge <= 0f ? 0f : ByBanks ? (float)Principles.BankLimitedRiver.Depth(GradedSlope(discharge), PlannedStress(discharge))
        : Principles.HydraulicGeometry.RealDepthForWidthFloat(RealWidth(discharge), depthCoefficient, depthExponent);

    /// <summary>The real mean depth (m) of the river a channel drawn <paramref name="mapWidth"/> cells wide stands for.</summary>
    public float DepthOfMapWidth(float mapWidth) =>
        mapWidth <= 0f ? 0f : ByBanks ? Depth(DischargeOfMapWidth(mapWidth)) : Principles.HydraulicGeometry.RealDepthForWidthFloat(RealWidthOfMapWidth(mapWidth), depthCoefficient, depthExponent);

    /// <summary>
    /// The water (model units) the real river carries through the drawn width of a channel carrying <paramref name="discharge"/>
    /// (<see cref="Principles.LandscapeScale.WaterThroughDrawnWidthFloat"/>): what the river's sediment amounts are worked out from,
    /// so that each cell of its width carries and lays what a metre of the real river does, at every landscape scale. A channel
    /// at its real size returns its discharge unchanged.
    /// </summary>
    public float RealWater(float discharge)
    {
        float drawn = MapWidth(discharge);
        if (ByBanks) // each metre of the drawn width carries what a metre of the real river does
            return drawn <= 0f ? discharge : discharge * System.Math.Min(1f, drawn * cellSize / RealWidth(discharge));
        return drawn <= 0f ? discharge : Principles.LandscapeScale.WaterThroughDrawnWidthFloat(DrawnSizeWater(discharge), RealWidth(discharge), drawn * cellSize);
    }

    /// <summary>How rough the rivers' beds are at this depth (m), as Manning's n: by their gravel, or one value for all where no gravel is given.</summary>
    public float Roughness(float depth) => (float)(ByBanks && depth > 0f ? Principles.BankLimitedRiver.Roughness(depth, bedGrain) : Principles.FlowResistance.DefaultManningN);

    /// <summary>The depth (m) of a river of this depth and real width where the same water runs <paramref name="otherWidth"/> wide.</summary>
    public float DepthAtWidth(float depth, float realWidth, float otherWidth) => ByBanks && realWidth > 0f && otherWidth > 0f
        ? (float)Principles.BankLimitedRiver.DepthAtWidth(depth, (double)otherWidth / realWidth) : Principles.HydraulicGeometry.DepthAtWidthFloat(depth, realWidth, otherWidth);

    /// <summary>The depth (m) of a river this deep at bankfull flow when it carries <paramref name="share"/> of that flow.</summary>
    public float DepthAtFlowShare(float depth, float share) => ByBanks ? (float)Principles.BankLimitedRiver.DepthAtFlowShare(depth, share)
        : (float)Principles.FlowResistance.DepthAtFlowShare(depth, share);

    /// <summary>The depth (m) this much water per metre of width (m^2 / s) takes on this slope.</summary>
    public float DepthForFlow(float unitFlow, float slope) => ByBanks ? Principles.BankLimitedRiver.DepthForFlowFloat(unitFlow, slope, bedGrain)
        : Principles.FlowResistance.DepthForFlowFloat(unitFlow, slope, (float)Principles.FlowResistance.DefaultManningN);

    /// <summary>
    /// The bed slope (m per m) a river drawn <paramref name="mapWidth"/> cells wide falls at: the graded slope of the real
    /// river with this map's depth relation, unchanged by the landscape scale.
    /// </summary>
    public float GradedSlopeOfMapWidth(float mapWidth) =>
        ByBanks ? GradedSlope(DischargeOfMapWidth(mapWidth)) :
        Principles.FlowResistance.GradedSlopeForWidthFloat(RealWidthOfMapWidth(mapWidth), Principles.FlowResistance.DefaultManningN, depthCoefficient, depthExponent);

    /// <summary>The bed slope (m per m) of the river a channel carrying <paramref name="discharge"/> (model units) stands for: what a river entering the map is loaded on.</summary>
    public float GradedSlope(float discharge) =>
        ByBanks ? (float)Principles.BankLimitedRiver.Slope(discharge / ModelDischargePerCubicMetre, bedGrain) :
        Principles.FlowResistance.GradedSlopeForWidthFloat(RealWidth(discharge), Principles.FlowResistance.DefaultManningN, depthCoefficient, depthExponent);
}
