using System;
using System.Collections.Generic;
using System.Numerics;

namespace LivingLandscapes.Principles;

// Principles.cs
//
// The natural principles the mod's generators and simulations rest on, one static class per principle (or small family of
// laws that share inputs), written once so every stage can call the same law instead of keeping its own copy.
// Catalogue and rationale: tools/Docs/PRINCIPLES.md (P-numbers are quoted where one exists; "no P-number" means the law is used
// in the code or the design docs but is not yet in the catalogue).
//
// Rules of this file:
//  - Pure functions of numbers: no game types, no state, no randomness, so unit tests can run them.
//  - Every input is a parameter with its meaning and unit in the XML doc. Calibration constants (how strong, how wide) are
//    parameters too, supplied by XML or settings. Only physical constants and literature-fitted constants are built in.
//  - Lengths are in map metres and cells are one map metre unless a parameter says otherwise. Discharge is the model's
//    relative discharge (map scale), not a real cubic metres per second, unless stated.
//  - The game code calls these; a local copy of a law elsewhere is a bug. Calibration (floors on inputs, ceilings, unit
//    conversions, regime nudges) stays at the call site.
//  - These compute in double precision and callers cast to float, so a result can differ in the last digit from float
//    arithmetic. A cell sitting exactly on a yes/no threshold (a hollow at the water table, a plant at its minimum fitness)
//    can then flip. Accepted by the owner as rounding (issue #262).

/// <summary>Small numeric helpers shared by the principles.</summary>
internal static class PrincipleMath
{
    /// <summary>Clamps a value to 0..1.</summary>
    public static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

    /// <summary>Linear interpolation from <paramref name="a"/> to <paramref name="b"/> by <paramref name="t"/> (not clamped).</summary>
    public static double Lerp(double a, double b, double t) => a + (b - a) * t;

    /// <summary>Where <paramref name="v"/> lies between <paramref name="a"/> (0) and <paramref name="b"/> (1), clamped to 0..1.</summary>
    public static double InverseLerp(double a, double b, double v) => a == b ? (v >= b ? 1 : 0) : Clamp01((v - a) / (b - a));

    /// <summary>Smooth 0..1 ramp between two edges (3t^2 - 2t^3).</summary>
    public static double Smoothstep(double edge0, double edge1, double v)
    {
        double t = InverseLerp(edge0, edge1, v);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Gaussian weight exp(-d^2 / 2 sigma^2): 1 at the centre, 0.61 at one sigma.</summary>
    public static double Gaussian(double distance, double sigma) =>
        sigma <= 0 ? (distance == 0 ? 1 : 0) : Math.Exp(-distance * distance / (2 * sigma * sigma));

    /// <summary>Value squared.</summary>
    public static double Sq(double v) => v * v;

    /// <summary>
    /// Float twin of <see cref="Clamp01"/> for the terrain core's float twins: the same comparisons as Unity's Mathf.Clamp01.
    /// </summary>
    public static float Clamp01Float(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

    /// <summary>
    /// Clamped float interpolation for the terrain core's float twins: a + (b - a) x clamp01(t), the arithmetic of Unity's
    /// Mathf.Lerp (unlike <see cref="Lerp"/>, t is clamped to 0..1).
    /// </summary>
    public static float LerpClampedFloat(float a, float b, float t) => a + (b - a) * Clamp01Float(t);

    /// <summary>
    /// Float twin of <see cref="Gaussian"/> for the terrain core: the exponent -d^2 / (2 sigma^2) formed in float and one double
    /// exp (Unity's Mathf.Exp), as the floodplain spread always did. The double law differs in the last digit for about a
    /// quarter of inputs (#262).
    /// </summary>
    public static float GaussianFloat(float distance, float sigma) =>
        sigma <= 0f ? (distance == 0f ? 1f : 0f) : (float)Math.Exp(-distance * distance / (2f * sigma * sigma));
}

/// <summary>Physical constants the principles share.</summary>
internal static class PhysicalConstants
{
    /// <summary>Gravity at the surface (m / s^2).</summary>
    public const double Gravity = 9.81;

    /// <summary>Density of fresh water (kg / m^3).</summary>
    public const double WaterDensity = 1000.0;

    /// <summary>Kinematic viscosity of water at about 20 C (m^2 / s).</summary>
    public const double WaterKinematicViscosity = 1.0e-6;

    /// <summary>Density of quartz sediment grains (kg / m^3).</summary>
    public const double SedimentDensity = 2650.0;

    /// <summary>Density of glacier ice (kg / m^3).</summary>
    public const double IceDensity = 917.0;

    /// <summary>Mean fall in air temperature with height, the environmental lapse rate (K per metre).</summary>
    public const double LapseRate = 0.0065;
}

// =====================================================================================================================
//  A. FLOW AND CHANNEL
// =====================================================================================================================

/// <summary>
/// Hydraulic geometry (P3; Leopold and Maddock 1953). A river adjusts its shape to the water it carries: more discharge makes
/// it wider, deeper and faster, but in fixed proportions. Width grows as Q^0.5, depth as Q^0.3 to 0.4 and speed as Q^0.1 to
/// 0.2. Every channel on the map has the real depth of the real river it is drawn from (<see cref="RealDepthForWidth(double, double, double)"/>,
/// exponent <see cref="RealDepthExponent"/> by default; owner, 2026-12-24, issue 388); <see cref="Depth"/> takes coefficient and exponent
/// as parameters.
/// </summary>
internal static class HydraulicGeometry
{
    /// <summary>Leopold and Maddock's mean width exponent (width ~ Q^0.5).</summary>
    public const double WidthExponent = 0.5;

    /// <summary>
    /// Channel width. A channel carries the discharge it receives minus what soaks into its bed.
    /// </summary>
    /// <param name="discharge">Q, the routed discharge at the cell (model units).</param>
    /// <param name="seepLoss">Water lost into the bed (transmission loss) in the same units as Q; 0 for a gaining or sealed reach.</param>
    /// <param name="widthPerSqrtDischarge">Calibration: width in metres for a discharge of 1 (the 0.04 in the current code).</param>
    /// <returns>Width in metres, 0 when the channel carries nothing.</returns>
    public static double Width(double discharge, double seepLoss, double widthPerSqrtDischarge)
    {
        double q = discharge - seepLoss;
        return q <= 0 ? 0 : widthPerSqrtDischarge * Math.Pow(q, WidthExponent);
    }

    /// <summary>
    /// Width of a sandy river against the general width for its water, by the trees on its banks: roots hold a bank, so a river under
    /// trees runs narrower and deeper (issue 447, owner 2026-12-30). Measured on 58 sand-bed rivers: W = 5.19 Q^0.5 with less than half
    /// of the bank under trees, 3.31 Q^0.5 with more, 4.24 Q^0.5 for all (Soar and Thorne 2001, in the US National Engineering Handbook
    /// 654, chapter 9). Between the middles of the two classes, 25% and 75% cover, the width changes evenly by ratio (this mod's own
    /// step); beyond them it stays at the measured value.
    /// </summary>
    /// <param name="treeCover">Share of the bank under tree crowns, 0..1.</param>
    public static double WidthUnderTrees(double treeCover)
    {
        double t = PrincipleMath.Clamp01((treeCover - 0.25) / 0.5);
        return 5.19 * Math.Pow(3.31 / 5.19, t) / 4.24;
    }

    /// <summary>How deep tree roots reach (m): the average Torok and Parker (2022, Scientific Reports 12, 18141) give for trees.</summary>
    public const double TreeRootDepth = 3.34;

    /// <summary>
    /// The hold of trees (<see cref="WidthUnderTrees"/>) on a river whose bed lies deeper than their roots: it counts for the share of the
    /// bank the roots reach, as ratios multiply (owner 2027-01-01). Roots do not grow with the river (Eaton 2006), and the effect of trees
    /// fades once the river is deeper than about the median root depth (Torok and Parker 2022). The even fading by share is this mod's own step.
    /// </summary>
    /// <param name="widthUnderTrees">Width ratio where the roots reach down the whole bank.</param>
    /// <param name="bankDepth">Height of the bank from the river's bed to its full level (m).</param>
    /// <param name="rootDepth">How deep the roots reach (m).</param>
    public static double WidthWithinRoots(double widthUnderTrees, double bankDepth, double rootDepth = TreeRootDepth) =>
        bankDepth <= rootDepth ? widthUnderTrees : Math.Pow(widthUnderTrees, Math.Max(0, rootDepth) / bankDepth);

    /// <summary>
    /// Share of a river's bed and banks together that is bare rock, by the length of each across the river: the measure the rock reaches of
    /// <see cref="WidthInHardRock"/> were sorted by (Whitbread and others 2015, section 3: rock banks and less than 30% of bed and banks
    /// under sediment). A river on its own gravel between rock banks is therefore nearly a loose one: its banks are a small part of it.
    /// </summary>
    /// <param name="width">Width of the river (m).</param>
    /// <param name="depth">Its depth (m).</param>
    /// <param name="bedRock">Share of the bed that is bare rock, 0..1.</param>
    /// <param name="bankRock">Share of the two banks that is rock, 0..1.</param>
    public static double RockExposure(double width, double depth, double bedRock, double bankRock) =>
        width <= 0 || depth <= 0 ? bankRock : (width * bedRock + 2 * depth * bankRock) / (width + 2 * depth);

    /// <summary>
    /// Width of a river between hard rock (igneous or metamorphic) against its width in loose ground, at the same water: rock gives way
    /// only to more force, so the river runs narrower and deeper (issue 447, owner 2026-12-30). Measured on 139 reaches in the Scottish
    /// Highlands: W = 4.57 A^0.30 in rock and 4.61 A^0.41 in loose ground, A the land drained (km^2; Whitbread and others 2015, table 3).
    /// With A taken out of the two, the ratio follows from the loose width alone. Beyond the largest river measured (300 km^2, 48 m) it
    /// stays as measured there. Studies elsewhere found less or no narrowing, and none in soft sedimentary rock.
    /// </summary>
    /// <param name="looseWidth">Width (m) the river would have in loose ground.</param>
    public static double WidthInHardRock(double looseWidth)
    {
        if (looseWidth <= 0)
            return 1;
        double area = Math.Min(300, Math.Pow(looseWidth / 4.61, 1 / 0.41));
        return Math.Min(1, 4.57 * Math.Pow(area, 0.30) / (4.61 * Math.Pow(area, 0.41)));
    }

    /// <summary>
    /// Width by what holds the banks: each hold by its share of the two banks, as ratios multiply. Half rock comes out at 0.84 to 0.73 of
    /// the loose width for 20 to 300 km^2, where the mixed reaches of the same study (4.35 A^0.37) have 0.84 to 0.75.
    /// </summary>
    /// <param name="loose">Width ratio where the bank is loose (<see cref="WidthUnderTrees"/>).</param>
    /// <param name="rock">Width ratio where it is hard rock (<see cref="WidthInHardRock"/>).</param>
    /// <param name="rockShare">Share of the bed and banks that is bare hard rock, 0..1 (<see cref="RockExposure"/>).</param>
    public static double WidthBetweenBanks(double loose, double rock, double rockShare) =>
        Math.Pow(loose, 1 - rockShare) * Math.Pow(rock, rockShare);

    /// <summary>
    /// The discharge a channel of this width carries: the inverse of <see cref="Width"/> without bed losses,
    /// Q = (width / widthPerSqrtDischarge)^(1 / <see cref="WidthExponent"/>). Used where a width is given (a world river's
    /// width class, a seep's capacity) and the routing needs its discharge.
    /// </summary>
    /// <param name="width">Channel width, in the unit the coefficient is calibrated in (map cells in the terrain code; a
    /// dimensionless width ratio with coefficient 1 in the sea pass).</param>
    /// <param name="widthPerSqrtDischarge">Calibration: width for a discharge of 1, in the same unit as the width.</param>
    /// <returns>Discharge Q in model units.</returns>
    public static double DischargeForWidth(double width, double widthPerSqrtDischarge) =>
        Math.Pow(width / widthPerSqrtDischarge, 1.0 / WidthExponent);

    /// <summary>
    /// Float twin of <see cref="DischargeForWidth"/> for the terrain core: the width is divided in float before the power, as
    /// the map code always did. Dividing in double gives a different last digit about half the time, which moves map
    /// cells (#262).
    /// </summary>
    /// <param name="width">Channel width, in the unit the coefficient is calibrated in (map cells in the terrain code).</param>
    /// <param name="widthPerSqrtDischarge">Calibration: width for a discharge of 1, in the same unit as the width.</param>
    /// <returns>Discharge Q in model units.</returns>
    public static float DischargeForWidthFloat(float width, float widthPerSqrtDischarge) =>
        (float)Math.Pow(width / widthPerSqrtDischarge, 1.0 / WidthExponent);

    /// <summary>Channel depth for a discharge: depth = coefficient x Q^exponent.</summary>
    /// <param name="discharge">Q, the routed discharge (model units).</param>
    /// <param name="depthCoefficient">Depth in metres for a discharge of 1.</param>
    /// <param name="depthExponent">Exponent (0.3 to 0.4; Leopold and Maddock give 0.4).</param>
    /// <returns>Depth in metres, 0 when there is no discharge.</returns>
    public static double Depth(double discharge, double depthCoefficient, double depthExponent) =>
        discharge <= 0 ? 0 : depthCoefficient * Math.Pow(discharge, depthExponent);

    /// <summary>
    /// The depth of the same water in a channel of another width. Conservation of mass with Manning's equation
    /// (<see cref="FlowResistance.ManningSpeed"/>): at one discharge, slope and roughness Q ~ W d^(5/3) stays the same, so
    /// d2 = d1 (W1 / W2)^(3/5). A channel made narrower runs deeper, a wider one shallower; no water is gained or lost.
    /// </summary>
    /// <param name="depth">d1, the mean depth (m) at <paramref name="width"/>.</param>
    /// <param name="width">W1.</param>
    /// <param name="otherWidth">W2, in the same unit.</param>
    public static double DepthAtWidth(double depth, double width, double otherWidth) =>
        depth <= 0 || width <= 0 || otherWidth <= 0 ? 0 : depth * Math.Pow(width / otherWidth, 3.0 / 5.0);

    /// <summary>Float twin of <see cref="DepthAtWidth"/> for the terrain core (issue #262).</summary>
    public static float DepthAtWidthFloat(float depth, float width, float otherWidth) =>
        depth <= 0f || width <= 0f || otherWidth <= 0f ? 0f : depth * MathF.Pow(width / otherWidth, 0.6f);

    /// <summary>
    /// Width of the channel below a confluence. Because width ~ sqrt(Q) and discharge adds, widths add in quadrature.
    /// </summary>
    /// <param name="tributaryWidths">Widths of the channels that join (m).</param>
    /// <returns>Joined width = sqrt(sum of squares) in metres.</returns>
    public static double JoinedWidth(params double[] tributaryWidths)
    {
        double sum = 0;
        foreach (double w in tributaryWidths) sum += w * w;
        return Math.Sqrt(sum);
    }

    /// <summary>
    /// A real river's width for its discharge, in SI units: w = 7.2 x Q^0.5 (m, Q in m^3 / s), the general downstream relation of
    /// Moody and Troutman (2002) over five orders of magnitude of discharge. With <see cref="RealDepthCoefficient"/> it turns a
    /// river's width into the real discharge and depth Manning's law needs, since the model's own discharge is relative.
    /// </summary>
    public const double RealWidthCoefficient = 7.2;

    /// <summary>
    /// A real river's mean depth for its discharge, in SI units: d = 0.27 x Q^<see cref="RealDepthExponent"/> (Moody and Troutman
    /// 2002, as quoted by Andreadis, Schumann and Pavelsky 2013). The default; the map's value is set in XML
    /// (<c>terrainChannels.realDepthCoefficient</c>) and passed to the functions below.
    /// </summary>
    public const double RealDepthCoefficient = 0.27;

    /// <summary>
    /// Exponent of <see cref="RealDepthCoefficient"/>'s relation: 0.30, as Moody and Troutman's relation is quoted by Andreadis,
    /// Schumann and Pavelsky (2013, Water Resources Research 49, equation 2b: d = 0.27 Q^(0.30 +/- 0.01)); the original paper has
    /// not been read (issue 398). Until 2026-12-25 this was 0.39, written from memory and close to Leopold and Maddock's (1953)
    /// average of 0.4; the owner chose 0.30 after seeing both on test maps. The default; the map's value is set in XML
    /// (<c>terrainChannels.realDepthExponent</c>). The depth of every channel on the map and a world river's graded slope use
    /// it. With the width exponent 0.5 and one roughness for all rivers, the graded slope goes as Q^(1 - 10 f / 3)
    /// (<see cref="FlowResistance.GradedSlopeForWidth(double, double, double, double)"/>): at 0.30 every river falls at the same
    /// rate, a known gap (issue 399: roughness should follow river size or bed grain).
    /// </summary>
    public const double RealDepthExponent = 0.30;

    /// <summary>The real discharge (m^3 / s) of a river of this width (m): the inverse of w = <see cref="RealWidthCoefficient"/> x Q^0.5.</summary>
    public static double RealDischargeForWidth(double width) =>
        width <= 0 ? 0 : DischargeForWidth(width, RealWidthCoefficient);

    /// <summary>The mean depth (m) of a real river carrying this discharge (m^3 / s): d = <see cref="RealDepthCoefficient"/> x Q^<see cref="RealDepthExponent"/>.</summary>
    public static double RealDepthForDischarge(double realDischarge) =>
        Depth(realDischarge, RealDepthCoefficient, RealDepthExponent);

    /// <summary>
    /// The mean depth (m) of a real river of this width (m) with the depth relation given: d = coefficient x Q^exponent, Q the
    /// river's real discharge (<see cref="RealDischargeForWidth"/>).
    /// </summary>
    /// <param name="width">The river's real width (m).</param>
    /// <param name="depthCoefficient">Depth (m) at a discharge of 1 m^3 / s (default <see cref="RealDepthCoefficient"/>).</param>
    /// <param name="depthExponent">How fast depth grows with discharge (default <see cref="RealDepthExponent"/>).</param>
    public static double RealDepthForWidth(double width, double depthCoefficient, double depthExponent) =>
        Depth(RealDischargeForWidth(width), depthCoefficient, depthExponent);

    /// <summary>
    /// Float result of <see cref="RealDepthForWidth(double, double, double)"/> for the terrain core: the depth is rounded once and
    /// then used in single precision, where channel depths are compared with heights (#262).
    /// </summary>
    public static float RealDepthForWidthFloat(float width, double depthCoefficient, double depthExponent) =>
        (float)RealDepthForWidth(width, depthCoefficient, depthExponent);

    /// <summary>
    /// The model's discharge units per m^3 / s: a channel is drawn <paramref name="widthPerSqrtDischarge"/> x sqrt(q) wide in the
    /// model's relative discharge q and a real river is <see cref="RealWidthCoefficient"/> x sqrt(Q) wide, so for the same width
    /// q / Q = (<see cref="RealWidthCoefficient"/> / widthPerSqrtDischarge)^2.
    /// </summary>
    /// <param name="widthPerSqrtDischarge">Width in metres for a model discharge of 1.</param>
    public static double ModelDischargePerCubicMetre(double widthPerSqrtDischarge) =>
        widthPerSqrtDischarge <= 0 ? 0 : PrincipleMath.Sq(RealWidthCoefficient / widthPerSqrtDischarge);

    /// <summary>
    /// Mean speed from continuity, u = Q / (w d). The model's Q is relative, so this is only meaningful when Q is in real units.
    /// </summary>
    /// <param name="realDischarge">Q in m^3 / s.</param>
    /// <param name="width">Channel width (m).</param>
    /// <param name="depth">Channel depth (m).</param>
    public static double SpeedFromContinuity(double realDischarge, double width, double depth) =>
        width <= 0 || depth <= 0 ? 0 : realDischarge / (width * depth);
}

/// <summary>
/// The size of a river from its flow, the gravel of its bed and the strength of its banks. Adopted by the owner on
/// 2026-12-31 (issues 390 and 399), the gravel bed's part included; that sandy and muddy rivers borrow the slope measured on gravel rivers is a known gap (issue 399).
/// <para>
/// Slope: S = 0.101 Qd^-0.344 with Qd = Q / (sqrt(g D) D^2), D the median grain of the bed (Parker and others 2007, Journal of Geophysical
/// Research 112, F04005; 72 single-channel gravel reaches, Q 2.7 to 5,440 m^3 / s, D 27 to 168 mm; slopes scatter over a factor of about 15).
/// Not measured on sandy rivers. Depth: banks widen until the water just moves them, rho g d S = 1.2 tau_c (Dunne and Jerolmack 2020,
/// Science Advances 6, eabc1505; the supplement was not read). Width: what carries the flow at that depth and slope over
/// that gravel (<see cref="Speed"/>), where Dunne and Jerolmack use a fixed friction factor.
/// </para>
/// </summary>
internal static class BankLimitedRiver
{
    /// <summary>Water in a river at its bank's limit presses on its bed this many times as hard as the bank withstands (Parker 1978, in Dunne and Jerolmack 2020).</summary>
    public const double StressOverBankStrength = 1.2;

    private const double SlopeCoefficient = 0.101, SlopeExponent = 0.344;

    /// <summary>Slope (m / m) of a gravel river.</summary>
    /// <param name="discharge">Q, bankfull (m^3 / s).</param>
    /// <param name="grain">D, the bed's median grain (m).</param>
    public static double Slope(double discharge, double grain) => discharge <= 0 || grain <= 0 ? 0
        : SlopeCoefficient * Math.Pow(discharge / (Math.Sqrt(PhysicalConstants.Gravity * grain) * grain * grain), -SlopeExponent);

    /// <summary>Mean depth (m) at which water on this slope presses a bank of critical stress <paramref name="bankStress"/> (Pa) to its limit.</summary>
    public static double Depth(double slope, double bankStress) => slope <= 0 ? 0
        : StressOverBankStrength * bankStress / (PhysicalConstants.WaterDensity * PhysicalConstants.Gravity * slope);

    /// <summary>
    /// Mean depth (m) of a river its own gravel holds: H = 0.382 Q^0.4 / g^0.2, measured on the same 72 reaches as <see cref="Slope"/> (Parker and
    /// others 2007); the size of the gravel drops out.
    /// </summary>
    public static double GravelDepth(double discharge) => discharge <= 0 ? 0 : GravelDepthCoefficient * Math.Pow(discharge, GravelDepthExponent) / Math.Pow(PhysicalConstants.Gravity, 0.2);

    private const double GravelDepthCoefficient = 0.382, GravelDepthExponent = 0.4;

    /// <summary>
    /// What a river's gravel bed withstands, as the strength of banks that would hold it at the depth such rivers have (Pa). A river adjusts to the
    /// most resistant material lining it, bed or bank (Dunne and Jerolmack 2020), so it counts where it is more than the banks withstand.
    /// </summary>
    public static double GravelStress(double discharge, double grain) =>
        PhysicalConstants.WaterDensity * PhysicalConstants.Gravity * GravelDepth(discharge) * Slope(discharge, grain) / StressOverBankStrength;

    private const double WidthCoefficient = 4.63, WidthExponent = 0.0667,
        ResistanceExponent = (0.5 * SlopeExponent - WidthExponent) / GravelDepthExponent;

    private static readonly double ResistanceCoefficient = 1.0 / (GravelDepthCoefficient * WidthCoefficient * Math.Sqrt(GravelDepthCoefficient * SlopeCoefficient))
        * Math.Pow(GravelDepthCoefficient, -ResistanceExponent);

    /// <summary>
    /// How a gravel bed holds up the water: speed over friction speed = 3.71 (H / D)^0.263. It is what the three relations measured on the same
    /// reaches (width 4.63 Q^0.4 / g^0.2 x Qd^0.0667, depth and slope; Parker and others 2007) say together, since width x depth x speed is the
    /// flow: coarse gravel in shallow water holds it up most.
    /// </summary>
    /// <param name="depth">H, mean depth (m).</param>
    /// <param name="slope">S (m / m).</param>
    /// <param name="grain">D, the bed's median gravel (m).</param>
    /// <returns>Mean speed (m / s).</returns>
    public static double Speed(double depth, double slope, double grain) => depth <= 0 || slope <= 0 || grain <= 0 ? 0
        : ResistanceCoefficient * Math.Pow(depth / grain, ResistanceExponent) * Math.Sqrt(PhysicalConstants.Gravity * depth * slope);

    /// <summary>The same resistance as Manning's roughness n (s / m^(1/3)) at that depth.</summary>
    public static double Roughness(double depth, double grain) =>
        Math.Pow(depth, 1.0 / 6.0) / (Math.Sqrt(PhysicalConstants.Gravity) * ResistanceCoefficient * Math.Pow(depth / grain, ResistanceExponent));

    /// <summary>
    /// The depth (m) at which a metre of width carries <paramref name="unitFlow"/> (m^2 / s) down this slope over this gravel (<see cref="Speed"/>),
    /// no shallower than the critical depth; as <see cref="FlowResistance.DepthForFlowFloat"/> with a fixed roughness.
    /// </summary>
    public static float DepthForFlowFloat(float unitFlow, float slope, double grain)
    {
        if (unitFlow <= 0f) return 0f;
        if (slope <= 0f) return float.PositiveInfinity;
        double normal = Math.Pow(unitFlow / Speed(1.0, slope, grain), 1.0 / FlowOverDepth);
        return (float)Math.Max(normal, FlowResistance.CriticalDepth(unitFlow));
    }

    /// <summary>The flow of a metre of width goes with depth to this power on one slope (5/3 by Manning's law).</summary>
    private const double FlowOverDepth = 1.5 + ResistanceExponent;

    /// <summary>Width (m) that carries the flow at the depth its bed or banks hold (<see cref="Depth"/>) and its slope.</summary>
    public static double Width(double discharge, double grain, double bankStress)
    {
        if (discharge <= 0) return 0;
        double s = Slope(discharge, grain), d = Depth(s, bankStress);
        return d <= 0 ? 0 : discharge / (d * Speed(d, s, grain));
    }

    /// <summary>The flow (m^3 / s) of a river this wide (m) that its gravel holds: its width grows as Q^(1 - 0.4 (1.5 + 0.263) + 0.344 / 2).</summary>
    public static double DischargeForGravelWidth(double width, double grain) => width <= 0 ? 0
        : Math.Pow(width / Width(1, grain, GravelStress(1, grain)), 1.0 / (1.0 - FlowOverDepth * GravelDepthExponent + 0.5 * SlopeExponent));

    /// <summary>
    /// How much wider the same river runs between banks of another strength, its flow and slope unchanged: depth goes with the strength
    /// (<see cref="Depth"/>) and the flow of a metre of width with depth^1.763, so the width goes with strength^-1.763.
    /// </summary>
    /// <param name="bankStress">What these banks withstand (Pa).</param>
    /// <param name="reference">What the banks the width is known for withstand (Pa).</param>
    public static double WidthRatio(double bankStress, double reference) =>
        bankStress <= 0 || reference <= 0 ? 1 : Math.Pow(bankStress / reference, -FlowOverDepth);

    /// <summary>The depth of the same river, on the same bed and slope, when it carries this share of the flow: the flow of a metre of width goes with depth^1.763.</summary>
    public static double DepthAtFlowShare(double depth, double share) => share <= 0 ? 0 : depth * Math.Pow(share, 1.0 / FlowOverDepth);

    /// <summary>The depth of the same river, on the same slope, where it is <paramref name="ratio"/> times as wide.</summary>
    public static double DepthAtWidth(double depth, double ratio) => ratio <= 0 ? depth : depth * Math.Pow(ratio, -1.0 / FlowOverDepth);

    /// <summary>The flow (m^3 / s) of a river this wide (m) held by its banks: the inverse of <see cref="Width"/>, which grows as Q^(1 - 1.263 x 0.344).</summary>
    public static double DischargeForWidth(double width, double grain, double bankStress) => width <= 0 ? 0
        : Math.Pow(width / Width(1, grain, bankStress), 1.0 / (1.0 - (FlowOverDepth - 0.5) * SlopeExponent));
}

/// <summary>
/// Flow resistance and conveyance (P4; Manning). Rough beds slow water; deep water carries more. Manning's equation gives the
/// mean speed u = d^(2/3) S^(1/2) / n for a wide channel (hydraulic radius ~ depth), and water cannot run faster than the speed
/// of a surface wave, sqrt(g d) (Froude number 1).
/// </summary>
internal static class FlowResistance
{
    /// <summary>Manning's roughness n for a clean natural channel (s / m^(1/3)); the code uses 0.035.</summary>
    public const double DefaultManningN = 0.035;

    /// <summary>
    /// Manning speed of a wide channel.
    /// </summary>
    /// <param name="depth">Flow depth d (m), standing in for the hydraulic radius.</param>
    /// <param name="slope">Energy (surface) slope S (m / m); floored to avoid zero speed on flats.</param>
    /// <param name="manningN">Roughness n (s / m^(1/3)); bed material, vegetation and bars raise it.</param>
    /// <param name="minSlope">Floor for the slope (the code uses 1e-6).</param>
    /// <returns>Mean speed in m / s.</returns>
    public static double ManningSpeed(double depth, double slope, double manningN, double minSlope = 1e-6)
    {
        if (depth <= 0) return 0;
        return Math.Pow(depth, 2.0 / 3.0) * Math.Sqrt(Math.Max(slope, minSlope)) / manningN;
    }

    /// <summary>
    /// The depth (m) at which a wide channel carries its flow down this slope: Manning's equation read from flow to depth,
    /// d = (n q / sqrt(S))^(3/5), and no shallower than the critical depth (q^2 / g)^(1/3), where the water runs at
    /// <see cref="CriticalSpeed"/>. Its speed is then q / d, so width x depth x speed is the flow.
    /// </summary>
    /// <param name="unitFlow">q: the flow per metre of width (m^2 / s).</param>
    /// <param name="slope">S: the fall of the water's surface (m / m).</param>
    /// <param name="manningN">Roughness n (s / m^(1/3)).</param>
    /// <returns>Depth in m; 0 without flow; infinite where the surface does not fall (what holds the water there sets its depth).</returns>
    public static float DepthForFlowFloat(float unitFlow, float slope, float manningN)
    {
        if (unitFlow <= 0f) return 0f;
        if (slope <= 0f) return float.PositiveInfinity;
        double normal = Math.Pow(manningN * unitFlow / Math.Sqrt(slope), 0.6);
        return (float)Math.Max(normal, CriticalDepth(unitFlow));
    }

    /// <summary>The depth of the same channel, on the same slope and roughness, when it carries this share of the flow: by Manning's law q ~ d^(5/3).</summary>
    public static double DepthAtFlowShare(double depth, double share) => share <= 0 ? 0 : depth * Math.Pow(share, 3.0 / 5.0);

    /// <summary>The depth (m) at which this much water per metre of width (m^2 / s) runs at its critical speed: (q^2 / g)^(1/3).</summary>
    public static double CriticalDepth(float unitFlow) => Math.Pow(unitFlow * unitFlow / PhysicalConstants.Gravity, 1.0 / 3.0);

    /// <summary>Bed drag coefficient that matches Manning's equation: Cf = g n^2 / d^(1/3).</summary>
    public static double DragCoefficient(double depth, double manningN) =>
        PhysicalConstants.Gravity * manningN * manningN / Math.Pow(depth, 1.0 / 3.0);

    /// <summary>Critical (shallow-wave) speed sqrt(g d), the most speed open-channel flow can have.</summary>
    /// <param name="depth">Flow depth d (m).</param>
    public static double CriticalSpeed(double depth) =>
        depth <= 0 ? 0 : Math.Sqrt(PhysicalConstants.Gravity * depth);

    /// <summary>Channel speed: Manning's speed capped at the critical speed.</summary>
    /// <param name="depth">Flow depth d (m).</param>
    /// <param name="slope">Energy slope S (m / m).</param>
    /// <param name="manningN">Roughness n.</param>
    public static double Speed(double depth, double slope, double manningN) =>
        Math.Min(ManningSpeed(depth, slope, manningN), CriticalSpeed(depth));

    /// <summary>
    /// The speed at another depth of the same cross-section. Across a river every point shares one surface slope and one bed
    /// roughness, so by Manning's equation (<see cref="ManningSpeed"/>) speed goes with depth^(2/3): shallow margins run slow and
    /// the deep middle fast, u = u_ref (d / d_ref)^(2/3), capped at the critical speed of that depth (<see cref="CriticalSpeed"/>).
    /// Exact when the reference speed is itself a plain Manning speed. A reference that was capped at the critical speed or
    /// relaxed by momentum over distance is below its Manning speed, so shallower points then come out slower than Manning's
    /// equation would give them directly.
    /// </summary>
    /// <param name="referenceSpeed">u_ref: the speed where the depth is <paramref name="referenceDepth"/> (m / s).</param>
    /// <param name="referenceDepth">d_ref: the depth the reference speed belongs to (m).</param>
    /// <param name="depth">d: the depth asked about (m).</param>
    /// <returns>Speed in m / s; 0 without water or without a reference.</returns>
    public static double SpeedAtDepth(double referenceSpeed, double referenceDepth, double depth)
    {
        if (referenceSpeed <= 0 || referenceDepth <= 0 || depth <= 0) return 0;
        return Math.Min(referenceSpeed * Math.Pow(depth / referenceDepth, 2.0 / 3.0), CriticalSpeed(depth));
    }

    /// <summary>
    /// The surface slope a wide channel needs to carry a discharge: Manning's equation read from flow to slope,
    /// S = (n Q / (w d^(5/3)))^2, the inverse of <see cref="ManningSpeed"/> with u = Q / (w d). A lake (no discharge) needs none.
    /// </summary>
    /// <param name="realDischarge">Q in m^3 / s.</param>
    /// <param name="width">Channel width w (m).</param>
    /// <param name="depth">Flow depth d (m).</param>
    /// <param name="manningN">Roughness n (s / m^(1/3)).</param>
    /// <returns>Slope S (m / m); 0 where there is no flow, width or depth.</returns>
    public static double SlopeForDischarge(double realDischarge, double width, double depth, double manningN)
    {
        if (realDischarge <= 0 || width <= 0 || depth <= 0) return 0;
        double r = manningN * realDischarge / (width * Math.Pow(depth, 5.0 / 3.0));
        return r * r;
    }

    /// <summary>
    /// The slope a graded river of this width runs at: its real discharge and depth from its width
    /// (<see cref="HydraulicGeometry.RealDischargeForWidth"/>, <see cref="HydraulicGeometry.RealDepthForDischarge"/>) put through
    /// <see cref="SlopeForDischarge"/>, with the default depth relation. With width as Q^0.5 and depth as Q^f the slope goes as
    /// Q^(1 - 10 f / 3): a wider river needs a gentler slope when f is above 0.3, and every river the same slope at 0.3 (the
    /// default, <see cref="HydraulicGeometry.RealDepthExponent"/>; issue 399).
    /// </summary>
    /// <param name="width">The river's width (m).</param>
    /// <param name="manningN">Roughness n (s / m^(1/3)).</param>
    /// <returns>Slope S (m / m); 0 for no river.</returns>
    public static double GradedSlopeForWidth(double width, double manningN)
    {
        double q = HydraulicGeometry.RealDischargeForWidth(width);
        return SlopeForDischarge(q, width, HydraulicGeometry.RealDepthForDischarge(q), manningN);
    }

    /// <summary>Float result of <see cref="GradedSlopeForWidth"/> for the terrain core (the slope is rounded once, then used in single precision).</summary>
    public static float GradedSlopeForWidthFloat(float width, double manningN) => (float)GradedSlopeForWidth(width, manningN);

    /// <summary>
    /// The slope a graded river of this width runs at, with the depth relation given (<see cref="GradedSlopeForWidth(double, double)"/>
    /// with its defaults replaced): real discharge from width, depth = coefficient x Q^exponent, then <see cref="SlopeForDischarge"/>.
    /// </summary>
    /// <param name="width">The river's width (m).</param>
    /// <param name="manningN">Roughness n (s / m^(1/3)).</param>
    /// <param name="depthCoefficient">Depth (m) at a discharge of 1 m^3 / s.</param>
    /// <param name="depthExponent">How fast depth grows with discharge.</param>
    public static double GradedSlopeForWidth(double width, double manningN, double depthCoefficient, double depthExponent)
    {
        double q = HydraulicGeometry.RealDischargeForWidth(width);
        return SlopeForDischarge(q, width, HydraulicGeometry.Depth(q, depthCoefficient, depthExponent), manningN);
    }

    /// <summary>Float result of <see cref="GradedSlopeForWidth(double, double, double, double)"/> for the terrain core.</summary>
    public static float GradedSlopeForWidthFloat(float width, double manningN, double depthCoefficient, double depthExponent) =>
        (float)GradedSlopeForWidth(width, manningN, depthCoefficient, depthExponent);

    /// <summary>
    /// The height of a graded alluvial plain at a distance along its river from the river's outlet (Mackin's graded stream): the
    /// river deposits until its valley floor climbs at the river's own slope, outlet level + S x distance.
    /// </summary>
    /// <param name="outletLevel">Height of the water where the river leaves (m).</param>
    /// <param name="slope">The river's slope S (m / m), from <see cref="SlopeForDischarge"/>.</param>
    /// <param name="distanceAlong">Distance along the river from its outlet (m).</param>
    public static double GradedPlainHeight(double outletLevel, double slope, double distanceAlong) =>
        outletLevel + Math.Max(slope, 0) * Math.Max(distanceAlong, 0);

    /// <summary>Float twin of <see cref="GradedPlainHeight"/> for the terrain core, which compares heights in single precision (#262).</summary>
    public static float GradedPlainHeightFloat(float outletLevel, float slope, float distanceAlong) =>
        outletLevel + Math.Max(slope, 0f) * Math.Max(distanceAlong, 0f);

    /// <summary>Froude number u / sqrt(g d): below 1 the flow is tranquil, above 1 it is rapid.</summary>
    /// <param name="speed">Mean speed u (m / s).</param>
    /// <param name="depth">Flow depth d (m).</param>
    public static double Froude(double speed, double depth) =>
        depth <= 0 ? 0 : speed / Math.Sqrt(PhysicalConstants.Gravity * depth);

    /// <summary>
    /// Discharge per unit width q = (1 / n) d^(5/3) S^(1/2), Manning's equation for a wide channel: how much water a way
    /// carries, used to share flow where it splits (the splitting code calls this the conveyance).
    /// </summary>
    /// <param name="depth">Flow depth d (m); the water surface height minus the ground height of the way.</param>
    /// <param name="slope">Energy slope S (m / m) along the way.</param>
    /// <param name="manningN">Roughness n (use 1 when only ratios between ways matter).</param>
    public static double Conveyance(double depth, double slope, double manningN) =>
        depth <= 0 ? 0 : Math.Pow(depth, 5.0 / 3.0) * Math.Sqrt(Math.Max(slope, 0)) / manningN;

    /// <summary>Single-precision <see cref="Conveyance"/> for the terrain core (issue #262).</summary>
    /// <param name="depth">Flow depth d (m).</param>
    /// <param name="slope">Energy slope S (m / m) along the way.</param>
    /// <param name="manningN">Roughness n (use 1 when only ratios between ways matter).</param>
    public static float ConveyanceFloat(float depth, float slope, float manningN) =>
        depth <= 0f ? 0f : depth * MathF.Cbrt(depth * depth) * MathF.Sqrt(Math.Max(slope, 0f)) / manningN;

    /// <summary>
    /// Share of a flow taken by way 1 when it splits in two, proportional to conveyance ^ exponent. An exponent above 1 sends
    /// more water down the better way (the channel wins); 1 shares in proportion to conveyance.
    /// Not what the terrain routing uses: that calls <see cref="SplitShareFloat"/>, which answers the OTHER way's share and
    /// 0 (not 0.5) where both powers are 0. Check which share you need before calling either.
    /// </summary>
    /// <param name="conveyance1">Conveyance of way 1 (from <see cref="Conveyance"/>).</param>
    /// <param name="conveyance2">Conveyance of way 2.</param>
    /// <param name="spreadExponent">How strongly the better way is favoured (the code's spread exponent).</param>
    public static double SplitShare(double conveyance1, double conveyance2, double spreadExponent)
    {
        double a = Math.Pow(Math.Max(conveyance1, 0), spreadExponent);
        double b = Math.Pow(Math.Max(conveyance2, 0), spreadExponent);
        return a + b <= 0 ? 0.5 : a / (a + b);
    }

    /// <summary>
    /// Float twin of <see cref="SplitShare"/> for the terrain core, answering the share of the OTHER way:
    /// other^exponent / (main^exponent + other^exponent), each power rounded to float. Two differences are deliberate: where
    /// both powers are 0 (near-flat filled ground with a strong exponent) it answers 0 (no split) instead of 0.5, and the
    /// powers underflow to 0 in float where double would keep a tiny value, so the double law would split water there and
    /// change maps (#262).
    /// </summary>
    /// <param name="main">Measure of the main way (its slope or conveyance).</param>
    /// <param name="other">Measure of the other way.</param>
    /// <param name="exponent">How strongly the better way is favoured (the code's spread exponent over the cell's spread nudge).</param>
    /// <returns>Share of the flow that takes the other way, 0..1; 0 when both powers are 0.</returns>
    public static float SplitShareFloat(float main, float other, float exponent)
    {
        float a = (float)Math.Pow(main, exponent), b = (float)Math.Pow(other, exponent);
        return a + b > 0f ? b / (a + b) : 0f;
    }
}

/// <summary>
/// Momentum limits turning (P5). Water has inertia, so a fast river cannot turn sharply: a bend of radius r needs a sideways
/// surface tilt of u^2 / (g r), and the tighter the bend, the larger the tilt it needs. Slow water turns easily; fast water
/// swings wide. A jet leaving a narrow mouth into open water keeps its direction and slows as it spreads.
/// </summary>
internal static class FlowMomentum
{
    /// <summary>
    /// Sideways tilt of the water surface needed to turn a flow round a bend (centripetal balance).
    /// </summary>
    /// <param name="speed">Mean speed u (m / s).</param>
    /// <param name="bendRadius">Radius of the bend r (m).</param>
    /// <returns>Cross-channel surface slope u^2 / (g r), dimensionless.</returns>
    public static double SurfaceTilt(double speed, double bendRadius) =>
        bendRadius <= 0 ? double.PositiveInfinity : speed * speed / (PhysicalConstants.Gravity * bendRadius);

    /// <summary>
    /// Tightest bend a channel of a given width keeps, a few widths across (rivers bend no tighter than about 2 to 3 widths).
    /// </summary>
    /// <param name="width">Channel width (m).</param>
    /// <param name="bendRadiusWidths">Radius of the tightest bend in widths (2.5 in the code).</param>
    public static double MinBendRadius(double width, double bendRadiusWidths) => width * bendRadiusWidths;

    /// <summary>
    /// How far the heading of water can swing in one step. A cone of allowed headings centred on the current direction that
    /// opens as the water slows. The cone half-angle is pi/4 plus the momentum carried over a bend radius.
    /// </summary>
    /// <param name="momentumCells">Distance (cells) over which the flow remembers its direction.</param>
    /// <param name="bendRadiusWidths">Tightest bend radius in widths.</param>
    /// <param name="width">Channel width (cells).</param>
    /// <param name="maxHalfAngle">Cap on the half-angle (radians); 3 pi / 4 for routing, half the turn angle for impact.</param>
    /// <returns>Cone half-angle in radians.</returns>
    public static double ConeHalfAngle(double momentumCells, double bendRadiusWidths, double width, double maxHalfAngle)
    {
        double radius = Math.Max(bendRadiusWidths * width, 1e-6);
        return Math.Min(maxHalfAngle, Math.PI / 4 + momentumCells / radius);
    }

    /// <summary>
    /// Float twin of <see cref="ConeHalfAngle"/> for the terrain core: pi/4 (rounded to float) plus the momentum over the bend
    /// radius, summed in float as the routing and the erode-ahead search always did. The double law rounds once at the end
    /// instead and can give a different last digit, which moves which neighbours lie inside the cone and so moves map cells (#262).
    /// </summary>
    /// <param name="momentumCells">Distance (cells) over which the flow remembers its direction.</param>
    /// <param name="bendRadiusWidths">Tightest bend radius in widths.</param>
    /// <param name="width">Channel width (cells).</param>
    /// <param name="maxHalfAngle">Cap on the half-angle (radians); 3 pi / 4 for routing, half the turn angle for impact.</param>
    /// <returns>Cone half-angle in radians.</returns>
    /// <remarks>
    /// The bend radius is floored at 1e-6 cells, as in the double law; the old inline code had no floor, but with the shipped
    /// settings (bend radius 2.5 widths, width at least 1) the floor never applies. The cap is taken as
    /// <c>cap &lt; sum ? cap : sum</c>, the same comparison Unity's Mathf.Min made, so even a NaN cap behaves as before.
    /// </remarks>
    public static float ConeHalfAngleFloat(float momentumCells, float bendRadiusWidths, float width, float maxHalfAngle)
    {
        float radius = Math.Max(bendRadiusWidths * width, 1e-6f);
        float sum = (float)Math.PI / 4f + momentumCells / radius;
        return maxHalfAngle < sum ? maxHalfAngle : sum;
    }

    /// <summary>Magnitude of the momentum change when a flow of momentum p turns through an angle: 2 p sin(angle / 2).</summary>
    /// <param name="momentum">Momentum magnitude p (discharge x speed).</param>
    /// <param name="turnAngle">Angle the flow is turned through (radians).</param>
    public static double MomentumChange(double momentum, double turnAngle) =>
        2 * momentum * Math.Sin(Math.Abs(turnAngle) / 2);

    /// <summary>
    /// Centreline speed of a plane turbulent jet, u0 sqrt(b0 / x): a jet from a mouth spreads and slows gradually.
    /// </summary>
    /// <param name="mouthSpeed">Speed at the mouth u0 (m / s).</param>
    /// <param name="mouthHalfWidth">Half width of the jet at the mouth b0 (m).</param>
    /// <param name="distance">Distance from the mouth x (m), at least b0.</param>
    public static double JetSpeed(double mouthSpeed, double mouthHalfWidth, double distance) =>
        distance <= mouthHalfWidth ? mouthSpeed : mouthSpeed * Math.Sqrt(mouthHalfWidth / distance);

    /// <summary>
    /// Speed after a step of channel, from the momentum balance u du/dx = g S - Cf u^2 / d: gravity pushes, the bed resists.
    /// u^2 relaxes towards un^2 over the length d / (2 Cf). un is the uniform (Manning) speed sqrt(g d S / Cf); on a flat un = 0 and
    /// the speed decays as exp(-Cf x / d). Holds for constant depth, slope and drag over the step.
    /// </summary>
    public static double SpeedAfterStep(double speed, double uniformSpeed, double depth, double dragCoefficient, double step)
    {
        if (depth <= 0) return 0;
        double target = uniformSpeed * uniformSpeed;
        return Math.Sqrt(target + (speed * speed - target) * Math.Exp(-2 * dragCoefficient * step / depth));
    }

    /// <summary>
    /// Water spreading into still water keeps its momentum flux while it drags more water along, so its speed falls as the
    /// square root of old width over new width. A width that does not grow changes nothing.
    /// </summary>
    public static double SpreadingSpeed(double speed, double widthBefore, double widthAfter) =>
        widthAfter <= widthBefore || widthBefore <= 0 ? speed : speed * Math.Sqrt(widthBefore / widthAfter);

    /// <summary>Speed where flows join, conserving momentum along the joined way: sum(Q u) / sum(Q).</summary>
    public static double JoinedSpeed(double momentumFluxSum, double dischargeSum) =>
        dischargeSum <= 0 ? 0 : momentumFluxSum / dischargeSum;

    /// <summary>
    /// Direction of the joined flow below a confluence: momentum is a vector and is conserved, so the water leaves along the sum of
    /// the inflows' momentum fluxes, sum(Q u d) (a unit vector). Each inflow is a flux Q u (discharge times speed) along a unit
    /// direction; the result is the unit vector of their sum, or the first inflow's direction where they cancel.
    /// </summary>
    public static (double X, double Z) JoinedDirection(IReadOnlyList<double> flux, IReadOnlyList<double> dirX, IReadOnlyList<double> dirZ)
    {
        double sx = 0, sz = 0;
        for (int i = 0; i < flux.Count; i++)
        {
            sx += flux[i] * dirX[i];
            sz += flux[i] * dirZ[i];
        }
        double length = Math.Sqrt(sx * sx + sz * sz);
        return length < 1e-12 ? (dirX[0], dirZ[0]) : (sx / length, sz / length);
    }
}

/// <summary>
/// Water energy (issue 275, one account of water energy and momentum): what a turn costs the water in speed, the slope that
/// the water's own speed spends (so slowed water carries less and fast water more), how the grains' fall against turbulence
/// sets how a river arrives loaded, and the share of a wide place the current does not fill. Speed and direction together are
/// the water's velocity; these laws change the speed, the direction comes from the flow field. Design: Docs/WATER-ENERGY.md.
/// </summary>
internal static class FlowEnergy
{
    // Malone and Parr (2008), Kansas DOT K-TRAN KU-05-5, equation 3.8: K = 2 (m t^2 + n t + o) Fr^2 + 2 (p t^2 + q t + r),
    // t the bend angle in degrees, measured for abrupt bends of 30 to 90.5 degrees in subcritical rectangular channels.
    private const double M = -3.0702e-5, N = -3.0310e-4, O = -2.0139e-2, P = 8.2164e-6, Q = 6.0159e-3, R = -1.2229e-1;
    private const double MinMeasuredAngle = 30, MaxMeasuredAngle = 90.5, MaxFroude = 0.9;

    private static double MeasuredLoss(double degrees, double froudeSquared) =>
        2 * (M * degrees * degrees + N * degrees + O) * froudeSquared + 2 * (P * degrees * degrees + Q * degrees + R);

    /// <summary>
    /// Head loss coefficient K of an abrupt bend (h = K V^2 / 2g, V and the Froude number taken downstream of the bend).
    /// Below 30 degrees it falls linearly to zero, above 90.5 it holds the 90.5 value, the Froude number is held to 0 to 0.9
    /// and K is never negative: choices outside the measured range.
    /// </summary>
    /// <param name="turnAngle">Angle the flow turns through (radians); the sign is ignored.</param>
    /// <param name="froude">Fr: Froude number downstream of the bend.</param>
    public static double TurnLossCoefficient(double turnAngle, double froude)
    {
        double degrees = Math.Abs(turnAngle) * 180 / Math.PI;
        if (degrees <= 0) return 0;
        double fr = Math.Clamp(froude, 0, MaxFroude);
        double k = degrees >= MinMeasuredAngle
            ? MeasuredLoss(Math.Min(degrees, MaxMeasuredAngle), fr * fr)
            : MeasuredLoss(MinMeasuredAngle, fr * fr) * degrees / MinMeasuredAngle;
        return Math.Max(0, k);
    }

    /// <summary>Speed after a turn from energy: u_before^2 = (1 + K) u_after^2, so u_after = u_before / sqrt(1 + K).</summary>
    /// <param name="speed">u: speed before the turn (m / s).</param>
    /// <param name="lossCoefficient">K: from <see cref="TurnLossCoefficient"/>, at least 0.</param>
    public static double SpeedAfterTurn(double speed, double lossCoefficient) =>
        speed / Math.Sqrt(1 + Math.Max(0, lossCoefficient));

    /// <summary>
    /// Speed after a turn with the Froude number taken downstream, found by three repeats starting from the incoming speed.
    /// Never faster than the incoming speed.
    /// </summary>
    /// <param name="speed">u: speed before the turn (m / s).</param>
    /// <param name="depth">d: flow depth (m).</param>
    /// <param name="turnAngle">Angle the flow turns through (radians).</param>
    public static double SpeedLeavingTurn(double speed, double depth, double turnAngle)
    {
        double after = speed;
        for (int i = 0; i < 3; i++)
            after = SpeedAfterTurn(speed, TurnLossCoefficient(turnAngle, FlowResistance.Froude(after, depth)));
        return Math.Min(after, speed);
    }

    /// <summary>Friction slope Sf = n^2 u^2 / d^(4/3) (m / m): the slope a flow of this speed spends (Manning turned round); 0 for depth 0.</summary>
    public static double FrictionSlope(double speed, double depth, double manningN) =>
        depth <= 0 ? 0 : manningN * manningN * speed * speed / Math.Pow(depth, 4.0 / 3.0);

    /// <summary>
    /// Slope that sets how much a flow carries: Se = Sf(u) x max(1, S / Sf(u_uniform)). Steady flow gives Se = S. Slowed water
    /// has Se below S and drops load; fast water arriving from a steeper reach has Se above S and holds it. The max term keeps
    /// steep reaches, where the speed is capped at the critical speed, from losing capacity (a registered stand-in).
    /// </summary>
    /// <param name="speed">u: speed of the water here (m / s).</param>
    /// <param name="uniformSpeed">u_uniform: the speed the reach's own slope and depth give (m / s).</param>
    /// <param name="bedSlope">S: slope of the reach (m / m).</param>
    /// <param name="depth">d: flow depth (m).</param>
    /// <param name="manningN">Roughness n.</param>
    public static double TransportSlope(double speed, double uniformSpeed, double bedSlope, double depth, double manningN)
    {
        double sf = FrictionSlope(speed, depth, manningN);
        double sfUniform = FrictionSlope(uniformSpeed, depth, manningN);
        return sf * (sfUniform > 0 ? Math.Max(1, bedSlope / sfUniform) : 1);
    }

    /// <summary>Shear speed u* = sqrt(Cf) u (m / s).</summary>
    public static double ShearSpeed(double speed, double dragCoefficient) =>
        Math.Sqrt(Math.Max(0, dragCoefficient)) * Math.Max(0, speed);

    /// <summary>
    /// Share of a wide place the current does not fill, 1 - 2 b(x) / w, with b the half width of a jet leaving the narrow
    /// place (<see cref="SedimentTransport.JetHalfWidth"/>); 0 where the jet has filled it. Slack water holds that share.
    /// </summary>
    /// <param name="narrowWidth">Width of the channel the water comes from (m).</param>
    /// <param name="widthHere">Width of the wide place (m).</param>
    /// <param name="distance">x: distance since the widening began (m).</param>
    /// <param name="spreadRate">Jet spread per metre (0.12 in the code).</param>
    public static double EddyShare(double narrowWidth, double widthHere, double distance, double spreadRate) =>
        widthHere <= 0 ? 0 : Math.Clamp(1 - 2 * SedimentTransport.JetHalfWidth(narrowWidth, spreadRate, distance) / widthHere, 0, 1);
}

/// <summary>
/// Deflect or erode: excess stress on a bank (P6, with the material thresholds of P8). Water turned by a bank pushes on it with
/// a stress proportional to the water's density and the square of its speed, larger the more it is turned. Below the bank
/// material's critical stress the water is deflected and the bank stands; above it the bank erodes at a rate proportional to
/// the excess (an excess-shear law, Partheniades). Soft ground fails at a few pascals, rock needs about a thousand.
/// </summary>
internal static class BankStress
{
    /// <summary>Critical stress of loose sand, about (Pa).</summary>
    public const double SandResistance = 1.0;

    /// <summary>Critical stress of cohesive soil, about (Pa).</summary>
    public const double SoilResistance = 10.0;

    /// <summary>Critical stress of rock, about (Pa).</summary>
    public const double RockResistance = 1000.0;

    /// <summary>
    /// Stress of water turned through an angle against a bank: C rho u^2 sin(angle / 2).
    /// </summary>
    /// <param name="speed">Speed of the water u (m / s).</param>
    /// <param name="turnAngle">Angle the water is turned through (radians); 0 means grazing the bank.</param>
    /// <param name="impactCoefficient">Calibration C: share of the dynamic pressure delivered to the bank (0.03 in the code).</param>
    /// <returns>Stress in pascals.</returns>
    public static double ImpactStress(double speed, double turnAngle, double impactCoefficient) =>
        impactCoefficient * PhysicalConstants.WaterDensity * speed * speed * Math.Sin(Math.Abs(turnAngle) / 2);

    /// <summary>
    /// Critical stress of a material between soil and rock by rock strength, interpolated geometrically so strength 0.5 sits
    /// halfway in the exponent.
    /// </summary>
    /// <param name="soilResistance">Critical stress of the softest ground (Pa).</param>
    /// <param name="rockResistance">Critical stress of the hardest rock (Pa).</param>
    /// <param name="rockStrength">Rock strength 0..1 (0 soil, 1 hard rock).</param>
    public static double MaterialResistance(double soilResistance, double rockResistance, double rockStrength) =>
        soilResistance * Math.Pow(rockResistance / soilResistance, PrincipleMath.Clamp01(rockStrength));

    /// <summary>
    /// Erosion rate of a bank from excess stress: k (tau - tau_c) when above the threshold, else 0.
    /// </summary>
    /// <param name="stress">Applied stress tau (Pa).</param>
    /// <param name="criticalStress">Critical stress tau_c of the material (Pa).</param>
    /// <param name="erodibility">Rate per pascal of excess stress k (calibration).</param>
    public static double ErosionRate(double stress, double criticalStress, double erodibility) =>
        stress <= criticalStress ? 0 : erodibility * (stress - criticalStress);

    /// <summary>
    /// How much slower a bank higher than the river is deep retreats: d / (d + H). Conservation of mass: the flow takes away the same
    /// volume of bank per metre of river, and a bank that stands H above the water holds (d + H) of ground for each metre it retreats,
    /// against d where the ground is level with the water. 1 at a bank no higher than the water; never 0, so no bank stops a river.
    /// </summary>
    /// <param name="depth">Water depth d (m).</param>
    /// <param name="heightAboveWater">Height H of the bank above the water (m); below 0 counts as 0.</param>
    public static double HighBankRetreat(double depth, double heightAboveWater) =>
        depth <= 0 ? 0 : depth / (depth + Math.Max(0, heightAboveWater));

    /// <summary>Float twin of <see cref="HighBankRetreat"/> for the terrain core (issue #262).</summary>
    public static float HighBankRetreatFloat(float depth, float heightAboveWater) =>
        depth <= 0f ? 0f : depth / (depth + Math.Max(0f, heightAboveWater));

    /// <summary>
    /// Share of a bank, from the channel's bed to the water's level, that is rock: the ground stands H above the water and carries loose
    /// sediment of thickness c, so its rock begins H - c above the water. 0: all sediment; 1: rock down to the bed's level.
    /// </summary>
    /// <param name="depth">Water depth d (m).</param>
    /// <param name="heightAboveWater">H (m).</param>
    /// <param name="looseCover">c (m).</param>
    public static double RockShare(double depth, double heightAboveWater, double looseCover) =>
        depth <= 0 ? 1 : PrincipleMath.Clamp01((depth + heightAboveWater - looseCover) / depth);

    /// <summary>Float twin of <see cref="RockShare"/> for the terrain core (issue #262).</summary>
    public static float RockShareFloat(float depth, float heightAboveWater, float looseCover) =>
        depth <= 0f ? 1f : PrincipleMath.Clamp01Float((depth + heightAboveWater - looseCover) / depth);

    /// <summary>
    /// How easily a bank of sediment and rock wears: k = ks (1 - f) + kb f, each by its share (Limaye and Lamb 2014, eq. 7; 2016, eq. 8).
    /// </summary>
    /// <param name="sediment">ks, of loose river sediment.</param>
    /// <param name="rock">kb, of the rock.</param>
    /// <param name="rockShare">f, from <see cref="RockShare"/>.</param>
    public static double MixedBankErodibility(double sediment, double rock, double rockShare) =>
        sediment * (1 - rockShare) + rock * rockShare;

    /// <summary>Float twin of <see cref="MixedBankErodibility"/> for the terrain core (issue #262).</summary>
    public static float MixedBankErodibilityFloat(float sediment, float rock, float rockShare) =>
        sediment * (1f - rockShare) + rock * rockShare;

    /// <summary>
    /// How easily rock wears against river sediment (1), between the weakest and the hardest rock: geometric in the rock's strength, the
    /// form <see cref="MaterialResistance"/> has. Rivers move about 1 m a year in sediment, rarely more than a few cm in weak
    /// sedimentary rock and about 1 mm in resistant rock (Montgomery 2004, as used by Limaye and Lamb 2014, 2016).
    /// </summary>
    public static double RockWear(double weakest, double hardest, double rockStrength) =>
        weakest * Math.Pow(hardest / weakest, PrincipleMath.Clamp01(rockStrength));

    /// <summary>
    /// Critical bed stress of loose grains from the Shields criterion: tau_c = theta_c (rho_s - rho) g d.
    /// </summary>
    /// <param name="grainDiameter">Grain diameter d (m).</param>
    /// <param name="shieldsParameter">Dimensionless critical Shields number theta_c, about 0.045 for sand and gravel.</param>
    /// <returns>Critical stress in pascals.</returns>
    public static double ShieldsCriticalStress(double grainDiameter, double shieldsParameter = 0.045) =>
        shieldsParameter * (PhysicalConstants.SedimentDensity - PhysicalConstants.WaterDensity)
        * PhysicalConstants.Gravity * grainDiameter;

    /// <summary>
    /// Critical Shields number of a grain from its size (Soulsby and Whitehouse 1997, Proc. Pacific Coasts and Ports 1, 149-154;
    /// Soulsby 1997, Dynamics of Marine Sands, eq. 77): theta_c = 0.30 / (1 + 1.2 D*) + 0.055 (1 - exp(-0.020 D*)), with the
    /// dimensionless grain size D* = d (g R / nu^2)^(1/3), R = rho_s / rho - 1. Fine grains need a higher Shields number than
    /// coarse ones (the viscous sublayer shelters them); for gravel it tends to 0.055, close to the constant 0.045 to 0.06 of
    /// the classic curve. Fitted for non-cohesive grains: for mud (cohesive) it is a lower bound.
    /// </summary>
    /// <param name="grainDiameter">d (m).</param>
    public static double ShieldsParameter(double grainDiameter)
    {
        double r = PhysicalConstants.SedimentDensity / PhysicalConstants.WaterDensity - 1;
        double nu = PhysicalConstants.WaterKinematicViscosity;
        double dStar = Math.Max(grainDiameter, 0) * Math.Pow(PhysicalConstants.Gravity * r / (nu * nu), 1.0 / 3.0);
        return 0.30 / (1 + 1.2 * dStar) + 0.055 * (1 - Math.Exp(-0.020 * dStar));
    }

    /// <summary>
    /// Mean speed at which a bed stress is reached, from tau = rho Cf u^2 (so u = sqrt(tau / (rho Cf))). Links the stress
    /// table (Pa) and the speed table (m / s) so there is one threshold system.
    /// </summary>
    /// <param name="stress">Bed stress tau (Pa).</param>
    /// <param name="dragCoefficient">Bed drag coefficient Cf (about 0.003 for a natural channel).</param>
    public static double SpeedForStress(double stress, double dragCoefficient) =>
        stress <= 0 ? 0 : Math.Sqrt(stress / (PhysicalConstants.WaterDensity * dragCoefficient));

    /// <summary>
    /// Erodibility of ground with a loose cover: rock erodibility rises to the loose value as the deposit thickens.
    /// </summary>
    /// <param name="rockErodibility">K of the rock beneath.</param>
    /// <param name="looseErodibility">K of the loose deposit (8 in the code).</param>
    /// <param name="depositThickness">Thickness of loose ground (m).</param>
    /// <param name="looseDepth">Thickness at which the deposit hides the rock fully (1 m in the code).</param>
    public static double LooseGroundErodibility(double rockErodibility, double looseErodibility, double depositThickness,
        double looseDepth) =>
        PrincipleMath.Lerp(rockErodibility, looseErodibility, Math.Min(1, depositThickness / Math.Max(looseDepth, 1e-6)));
}

/// <summary>
/// Water surface, backwater and avulsion (P9). The water surface rises upstream of a low slope or an obstacle by the friction
/// slope, so a river meeting the sea or a lake is dammed for a distance of depth / slope. A bed raised above the ground beside
/// it (superelevation) will break through and take a new course (avulsion; Jerolmack and Swenson 2007).
/// </summary>
internal static class Backwater
{
    /// <summary>
    /// Length of river held up by a downstream level: L_b = d / S0.
    /// </summary>
    /// <param name="depth">Normal flow depth d (m).</param>
    /// <param name="bedSlope">Bed slope S0 (m / m).</param>
    /// <param name="minSlope">Floor for the slope so flat reaches give a finite length.</param>
    public static double Length(double depth, double bedSlope, double minSlope) =>
        depth / Math.Max(bedSlope, minSlope);

    /// <summary>True while a cell is so close to base level (in flow depths) that it is held in the backwater.</summary>
    /// <param name="heightAboveBase">Height of the bed above base level (m).</param>
    /// <param name="depth">Flow depth d (m).</param>
    /// <param name="backwaterDepths">How many depths above base level still count as backwater (1 in the code).</param>
    public static bool IsBackwater(double heightAboveBase, double depth, double backwaterDepths) =>
        heightAboveBase < backwaterDepths * depth;

    /// <summary>
    /// Superelevation: how far the water surface stands above the lowest ground beside the channel, in flow depths:
    /// (bed + depth - lateral ground) / depth. One means the water surface is a full depth above the plain.
    /// </summary>
    /// <param name="bedHeight">Height of the channel bed (m).</param>
    /// <param name="depth">Flow depth d (m).</param>
    /// <param name="lowestLateralGround">Lowest ground within a few widths of the channel (m).</param>
    public static double Superelevation(double bedHeight, double depth, double lowestLateralGround) =>
        depth <= 0 ? 0 : (bedHeight + depth - lowestLateralGround) / depth;

    /// <summary>True when the superelevation reaches the critical value and the river is likely to avulse (about 1; 0.5 to 1 in Ganti).</summary>
    /// <param name="superelevation">Value from <see cref="Superelevation"/>.</param>
    /// <param name="criticalValue">Critical superelevation sigma_c.</param>
    public static bool Avulses(double superelevation, double criticalValue) => superelevation >= criticalValue;

    /// <summary>Single-precision twin of <see cref="Superelevation"/> for the terrain core, which compares heights (#262).</summary>
    public static float SuperelevationFloat(float bedHeight, float depth, float lowestLateralGround) =>
        depth <= 0f ? 0f : (bedHeight + depth - lowestLateralGround) / depth;

    /// <summary>
    /// Depth of the water that leaves over the bank (m): it stands at the river's level over the ground outside, so it is as deep as
    /// the river's surface stands above that ground, and never deeper than the river itself: d x min(1, superelevation).
    /// </summary>
    /// <param name="depth">Flow depth d of the river (m).</param>
    /// <param name="superelevation">Value from <see cref="Superelevation"/> or its single-precision twin.</param>
    public static float OverbankDepthFloat(float depth, float superelevation) =>
        superelevation <= 0f ? 0f : depth * Math.Min(1f, superelevation);

    /// <summary>
    /// Ground height at which backwater ends and water can divide: where the avulsion node sits, 0.5 to 1.5 backwater lengths
    /// from the shore.
    /// </summary>
    /// <param name="backwaterLength">L_b from <see cref="Length"/> (m).</param>
    /// <param name="nodeFraction">Fraction of the backwater length (0.5 to 1.5).</param>
    public static double AvulsionNodeDistance(double backwaterLength, double nodeFraction) =>
        backwaterLength * nodeFraction;
}

/// <summary>
/// River confluences (no P-number; CONFLUENCE-ZONES.md). Where two rivers meet, the tributary squeezes the main stream into a
/// narrower section that runs faster and scours a deep pool, and a slow separation zone forms behind the corner of the join
/// (Best and Reid 1984; Ashmore and Parker 1983). Both depend on the join angle and the ratio of the two discharges.
/// </summary>
internal static class ConfluenceHydraulics
{
    /// <summary>
    /// Water depth in the scour hole at a confluence of like rivers, in mean depths of the rivers flowing in: ds / d = baseRatio +
    /// ratioPerDegree x theta = 2.24 + 0.031 theta (theta in degrees). In float, as the junction code always computed it (#262).
    /// <see cref="ScourHoleDepthFloat"/> makes the hole shallower for a weaker side river.
    /// </summary>
    /// <param name="junctionAngleDegrees">Angle between the joining channels (degrees), clamped minDegrees to maxDegrees.</param>
    /// <param name="maxRatio">Cap on the ratio (positive infinity for none).</param>
    /// <param name="baseRatio">Ratio at a zero angle (2.24, Ashmore and Parker 1983).</param>
    /// <param name="ratioPerDegree">Growth of the ratio per degree of junction angle (0.031, Ashmore and Parker 1983).</param>
    /// <param name="minDegrees">Smallest angle used (15 by default; the caller passes the same range it gave the junction angle).</param>
    /// <param name="maxDegrees">Largest angle used (165 by default).</param>
    public static float ScourDepthRatioFloat(float junctionAngleDegrees, float maxRatio, float baseRatio = 2.24f, float ratioPerDegree = 0.031f,
        float minDegrees = 15f, float maxDegrees = 165f)
    {
        float theta = junctionAngleDegrees < minDegrees ? minDegrees : junctionAngleDegrees > maxDegrees ? maxDegrees : junctionAngleDegrees;
        float ratio = baseRatio + ratioPerDegree * theta;
        return Math.Min(ratio, maxRatio);   // Math.Min keeps a NaN ratio NaN, as the old inline sum did
    }

    /// <summary>
    /// Momentum flux ratio of a side river to the main river, Mr = (W d u^2)_side / (W d u^2)_main, all real sizes: how hard the
    /// side river pushes against the stream it joins. 0 where either carries nothing.
    /// </summary>
    /// <param name="sideWidth">Width of the side river (m).</param>
    /// <param name="sideDepth">Mean depth of the side river (m).</param>
    /// <param name="sideSpeed">Mean speed of the side river (m / s).</param>
    /// <param name="mainWidth">Width of the main river above the join (m).</param>
    /// <param name="mainDepth">Mean depth of the main river above the join (m).</param>
    /// <param name="mainSpeed">Mean speed of the main river above the join (m / s).</param>
    public static float MomentumRatioFloat(float sideWidth, float sideDepth, float sideSpeed, float mainWidth, float mainDepth, float mainSpeed)
    {
        float side = sideWidth * sideDepth * sideSpeed * sideSpeed, main = mainWidth * mainDepth * mainSpeed * mainSpeed;
        return side <= 0f || main <= 0f ? 0f : side / main;
    }

    /// <summary>
    /// Water depth in the scour hole where two rivers meet (m), from the surface to the bottom of the hole:
    /// D = (1 + (r - 1) min(1, Mr)) x mean depth of the two rivers flowing in, with r the scour ratio at the junction angle
    /// (<see cref="ScourDepthRatioFloat"/>). Two equal rivers dig the full ratio; a weak side river digs next to nothing.
    /// The angle law is Ashmore and Parker's (1983), measured on channels of like size. That the hole shrinks with a weaker side
    /// river is reported there and by Best (1988), but no equation for it was found: the straight scaling with Mr is an assumption
    /// (owner decision 2026-12-29, issue #447).
    /// </summary>
    /// <param name="scourRatio">r: water depth in the hole over the mean depth of the inflowing rivers, for rivers of like size.</param>
    /// <param name="momentumRatio">Mr from <see cref="MomentumRatioFloat"/>.</param>
    /// <param name="mainDepth">Mean depth of the main river above the join (m).</param>
    /// <param name="sideDepth">Mean depth of the side river (m).</param>
    public static float ScourHoleDepthFloat(float scourRatio, float momentumRatio, float mainDepth, float sideDepth) =>
        (1f + (scourRatio - 1f) * Math.Min(1f, momentumRatio)) * 0.5f * (mainDepth + sideDepth);

    /// <summary>
    /// Speed-up of the water squeezed past the separation zone (continuity): v_max / v = W / (W - ws). The effective width is
    /// kept at least minEffectiveWidth, so the speed-up never exceeds W / minEffectiveWidth; that limit is the caller's guard
    /// (the junction zones pass widths in metres with a floor of one cell; the grain model passes W = 1 and the slow share of
    /// the width as ws, with a floor of 0.05, so its speed-up stops at 20).
    /// </summary>
    /// <param name="downstreamWidth">Width of the channel below the join W3 (m), or 1 when widths are given as shares.</param>
    /// <param name="separationWidth">Width of the separation zone ws, in the same unit (m, or the slow share of the width).</param>
    /// <param name="minEffectiveWidth">Smallest effective width left for the flow, in the same unit (the caller's guard).</param>
    public static double SpeedUp(double downstreamWidth, double separationWidth, double minEffectiveWidth) =>
        downstreamWidth / Math.Max(minEffectiveWidth, downstreamWidth - separationWidth);

    /// <summary>Recovery of a confluence zone downstream: its effect fades as exp(-distance / zoneLength).</summary>
    /// <param name="distance">Distance downstream of the zone start (m).</param>
    /// <param name="zoneLength">Length of the separation zone Ls (m), about 4 channel widths at a right-angle join.</param>
    public static double Recovery(double distance, double zoneLength) =>
        zoneLength <= 0 ? 0 : Math.Exp(-distance / zoneLength);

    /// <summary>
    /// Angle between a tributary and the main stream from the sideways push of the tributary: sin(theta) = push / (share x Q).
    /// </summary>
    /// <param name="sidewaysPush">Magnitude of the tributary's momentum across the main stream (discharge-weighted).</param>
    /// <param name="tributaryMomentum">Tributary share of the discharge times the speed.</param>
    /// <param name="minDegrees">Smallest angle returned (15: near 0 the channels merge side by side).</param>
    /// <param name="maxDegrees">Largest angle returned (165: near 180 they meet head on).</param>
    /// <returns>The junction angle in degrees, minDegrees to maxDegrees (15 to 165 by default).</returns>
    public static double JunctionAngleDegrees(double sidewaysPush, double tributaryMomentum, double minDegrees = 15, double maxDegrees = 165)
    {
        if (tributaryMomentum <= 0) return 90;
        double s = Math.Max(-1, Math.Min(1, sidewaysPush / tributaryMomentum));
        return Math.Max(minDegrees, Math.Min(maxDegrees, Math.Asin(s) * 180.0 / Math.PI));
    }

    /// <summary>
    /// Float twin of <see cref="JunctionAngleDegrees"/> for the terrain core: the ratio, arcsine and conversion to degrees in
    /// float as the junction code always did (arcsine rounded to float, then times the float degrees-per-radian). The double
    /// law converts in double and can give a different last digit, which moves the scour hole and so map cells (#262).
    /// </summary>
    /// <param name="sidewaysPush">Magnitude of the tributary's momentum across the main stream (discharge-weighted).</param>
    /// <param name="tributaryMomentum">Tributary share of the discharge times the speed.</param>
    /// <param name="minDegrees">Smallest angle returned (15 by default).</param>
    /// <param name="maxDegrees">Largest angle returned (165 by default).</param>
    /// <returns>The junction angle in degrees, minDegrees to maxDegrees.</returns>
    public static float JunctionAngleDegreesFloat(float sidewaysPush, float tributaryMomentum, float minDegrees = 15f, float maxDegrees = 165f)
    {
        if (tributaryMomentum <= 0f) return 90f;
        float s = Math.Max(-1f, Math.Min(1f, sidewaysPush / tributaryMomentum));
        float degrees = (float)Math.Asin(s) * (float)(180.0 / Math.PI);
        return degrees < minDegrees ? minDegrees : degrees > maxDegrees ? maxDegrees : degrees;
    }

    /// <summary>
    /// Bed stress in the slow separation zone as a share of the reach's: stress follows the speed squared. The sand each side of a
    /// junction can carry follows a higher power of the speed (<see cref="MovingBed.SandAtSpeedRatio"/>, issue 458).
    /// </summary>
    /// <param name="speedFraction">Speed in the zone as a share of the mean reach speed (about 0.2).</param>
    public static double SlowZoneCapacity(double speedFraction) => speedFraction * speedFraction;

    /// <summary>Single-precision <see cref="SlowZoneCapacity"/> (issue #262).</summary>
    public static float SlowZoneCapacityFloat(float speedFraction) => MathF.Pow(speedFraction, 2f);
}

/// <summary>
/// River planform: sinuosity and meanders (R10 stands in for it; Leopold and Wolman 1957, Langbein and Leopold 1966, Schumm
/// 1963). Rivers lengthen their path to ease their slope, bending into meanders about 11 channel widths long with a bend radius
/// of 2 to 3 widths. Whether a river meanders, braids or runs straight depends on its slope, discharge and bank strength.
/// </summary>
internal static class ChannelPlanform
{
    /// <summary>Meander wavelength in channel widths (Leopold and Wolman: 10 to 14).</summary>
    public const double MeanderWavelengthWidths = 11.0;

    /// <summary>Sinuosity P: the length of the channel divided by the length of the valley.</summary>
    /// <param name="channelLength">Length along the channel (m).</param>
    /// <param name="valleyLength">Straight length along the valley (m).</param>
    public static double Sinuosity(double channelLength, double valleyLength) =>
        valleyLength <= 0 ? 1 : channelLength / valleyLength;

    /// <summary>Slope along a sinuous channel: the valley slope divided by the sinuosity (a longer path loses the same height).</summary>
    /// <param name="valleySlope">Slope of the valley S_valley (m / m).</param>
    /// <param name="sinuosity">Sinuosity P, at least 1.</param>
    public static double ChannelSlope(double valleySlope, double sinuosity) => valleySlope / Math.Max(1, sinuosity);

    /// <summary>Meander wavelength: a fixed number of channel widths.</summary>
    /// <param name="width">Channel width (m).</param>
    /// <param name="wavelengthWidths">Wavelength in widths (11).</param>
    public static double MeanderWavelength(double width, double wavelengthWidths = MeanderWavelengthWidths) =>
        width * wavelengthWidths;

    /// <summary>
    /// How the excess speed along the outer bank, e = u'/U, changes along a river (1 / m), from the momentum balance of shallow water
    /// in a bend (Ikeda, Parker and Sawai 1981, linear bend theory):
    /// de/ds = -e / L + (w / 2) (-dk/ds + k (F^2 + A) / (2 L)).
    /// The terms in order: friction makes the flow forget the bend over the length L; where the curvature k rises, at the entrance of a
    /// bend, the water's momentum carries it straight on and the fast water runs along the INNER bank; in the bend the tilted water
    /// surface (F^2) and the bed scoured deeper at the outer bank (A) move the fast water to the outer bank. The second term damps short
    /// bends, so bends grow at a length of their own (<see cref="AdaptationLength"/>).
    /// </summary>
    /// <param name="excess">e here, positive where the fast water is on the outer side of positive curvature.</param>
    /// <param name="curvature">Signed curvature k of the centre line (1 / m).</param>
    /// <param name="curvatureGradient">dk/ds, its change downstream (1 / m^2).</param>
    /// <param name="width">Channel width w (m).</param>
    /// <param name="adaptationLength">L (m), how far the flow remembers a bend.</param>
    /// <param name="froudeSquared">F^2 = U^2 / (g d).</param>
    /// <param name="scourFactor">A, how much deeper the bed is scoured along the outer bank (2.89 in natural bends, Suga 1963).</param>
    public static double BendExcessGradient(double excess, double curvature, double curvatureGradient, double width, double adaptationLength,
        double froudeSquared, double scourFactor) =>
        -excess / adaptationLength
        + 0.5 * width * (-curvatureGradient + curvature * (froudeSquared + scourFactor) / (2.0 * adaptationLength));

    /// <summary>
    /// The flow's adaptation length L (m) at which bends of a given wavelength grow fastest. In <see cref="BendExcessGradient"/> a bend of
    /// wave number K grows as K^2 (a / L^2 - K^2) / (K^2 + 1 / L^2) with a = (F^2 + A) / 2, which is largest at (K L)^2 = sqrt(1 + a) - 1.
    /// So L = wavelength / (2 pi) sqrt(sqrt(1 + a) - 1). Used with <see cref="MeanderWavelength"/>: at map scale, where widths and
    /// depths are compressed differently, the observed bend length fixes the memory that depth and friction would give in the field.
    /// </summary>
    /// <param name="wavelength">Meander wavelength (m).</param>
    /// <param name="froudeSquared">F^2.</param>
    /// <param name="scourFactor">A.</param>
    public static double AdaptationLength(double wavelength, double froudeSquared, double scourFactor) =>
        wavelength / (2.0 * Math.PI) * Math.Sqrt(Math.Sqrt(1.0 + 0.5 * (froudeSquared + scourFactor)) - 1.0);

    /// <summary>
    /// Speed at which a bank retreats, in m / s: the bank's erodibility E (a dimensionless share of the flow speed that becomes bank
    /// retreat) times the near-bank excess speed, E U (u'/U) (Ikeda, Parker and Sawai 1981; Hasegawa 1989). The outer bank erodes
    /// where it is positive; the point bar builds on the inner side at the same speed, so the channel moves with its width kept.
    /// </summary>
    /// <param name="erodibility">E, the bank's erodibility (strong rock near 0; loose soil near 1e-7 to 1e-6).</param>
    /// <param name="meanSpeed">Mean flow speed U (m / s), from <see cref="FlowResistance"/>.</param>
    /// <param name="relativeExcess">u'/U from <see cref="BendExcessGradient"/>.</param>
    public static double BankMigrationSpeed(double erodibility, double meanSpeed, double relativeExcess) =>
        erodibility * meanSpeed * relativeExcess;

    /// <summary>
    /// A river's age counted in the times it could have moved by its own width: E U T / W, from <see cref="BankMigrationSpeed"/> with the
    /// near-bank excess as large as the mean speed. Dimensionless, so a river drawn narrower than it is keeps its real age.
    /// </summary>
    /// <param name="erodibility">E of the bank. Measured values are migration over whole years, so the time between floods is already in E.</param>
    /// <param name="meanSpeed">U (m / s) at the flow that fills the channel.</param>
    /// <param name="years">T (years).</param>
    /// <param name="width">W (m), the real river's.</param>
    public static double AgeInWidths(double erodibility, double meanSpeed, double years, double width) =>
        width <= 0 ? 0 : erodibility * meanSpeed * years * 365.25 * 86400.0 / width;

    /// <summary>
    /// The age (<see cref="AgeInWidths"/>) by which a river's bends have settled: new bends grow as fast as old ones are cut off, and
    /// more time changes where the bends are but not how much the river winds. Camporeale, Perona, Porporato and Ridolfi (2005) find it
    /// after 25 to 30 times T0 = L^2 / (b U E), with L the adaptation length and b half the width; here 30, so 60 (L / W)^2.
    /// </summary>
    /// <param name="adaptationLength">L, in the same unit as the width.</param>
    /// <param name="width">W.</param>
    public static double SettledAgeInWidths(double adaptationLength, double width) =>
        width <= 0 ? 0 : 60.0 * (adaptationLength / width) * (adaptationLength / width);

    /// <summary>
    /// Weight of the bend upstream on the speed excess here: the flow keeps its distorted velocity profile for a while after a
    /// curve (the lag that makes bends migrate downstream and fixes their wavelength). w(s) = exp(-s / L) for a distance s
    /// upstream, with L the adaptation length of the flow: d / (2 Cf) at true scale
    /// (Johannesson and Parker 1989), <see cref="AdaptationLength"/> at map scale.
    /// </summary>
    /// <param name="distanceUpstream">Distance s upstream (m), not negative.</param>
    /// <param name="adaptationLength">L (m).</param>
    public static double UpstreamMemory(double distanceUpstream, double adaptationLength) =>
        adaptationLength <= 0 ? (distanceUpstream <= 0 ? 1 : 0) : Math.Exp(-Math.Max(0, distanceUpstream) / adaptationLength);

    /// <summary>
    /// Leopold and Wolman's slope threshold between meandering and braiding: S = 0.012 Q^-0.44 (Q in cubic feet per second).
    /// A river steeper than this for its discharge braids; flatter, it meanders.
    /// </summary>
    /// <param name="dischargeCubicFeetPerSecond">Bankfull discharge Q in cubic feet per second.</param>
    public static double BraidingSlopeThreshold(double dischargeCubicFeetPerSecond) =>
        0.012 * Math.Pow(Math.Max(dischargeCubicFeetPerSecond, 1e-6), -0.44);

    /// <summary>
    /// Confinement: the valley floor width as a multiple of the channel width. Below about 3 a single confined channel; above
    /// about 6 the river can braid or split.
    /// </summary>
    /// <param name="valleyFloorWidth">Width of the valley floor (m).</param>
    /// <param name="channelWidth">Channel width (m).</param>
    public static double Confinement(double valleyFloorWidth, double channelWidth) =>
        channelWidth <= 0 ? double.PositiveInfinity : valleyFloorWidth / channelWidth;

    /// <summary>
    /// Valley width in channel widths as it narrows with relief (an empirical stand-in): n = clamp(nRef (Gref / G)^beta, min, max)
    /// where G = relief / (lambda / 2) is the ratio of relief to half the hill wavelength.
    /// </summary>
    /// <param name="relief">Relief of the land (m).</param>
    /// <param name="hillWavelength">Wavelength of the hills (m).</param>
    /// <param name="referenceCount">nRef: valley width in channel widths at the reference gradient (12.5).</param>
    /// <param name="referenceGradient">Gref: the reference gradient.</param>
    /// <param name="exponent">beta (0.41).</param>
    /// <param name="minCount">Smallest valley width in channel widths (3).</param>
    /// <param name="maxCount">Largest valley width in channel widths (24).</param>
    public static double ValleyWidthInChannelWidths(double relief, double hillWavelength, double referenceCount,
        double referenceGradient, double exponent, double minCount, double maxCount) =>
        ValleyWidthInChannelWidthsAtGradient(HillslopeGradient(relief, hillWavelength), referenceCount, referenceGradient, exponent,
            minCount, maxCount);

    /// <summary>
    /// <see cref="ValleyWidthInChannelWidths"/> for a hillslope gradient G already known (where the land differs from the
    /// tile's, G comes from the steady-state law, not from relief and wavelength): n = clamp(nRef (Gref / G)^beta, min, max).
    /// </summary>
    public static double ValleyWidthInChannelWidthsAtGradient(double gradient, double referenceCount, double referenceGradient,
        double exponent, double minCount, double maxCount)
    {
        double g = Math.Max(gradient, 1e-6);
        return Math.Max(minCount, Math.Min(maxCount, referenceCount * Math.Pow(referenceGradient / g, exponent)));
    }

    /// <summary>A hillslope's gradient: its relief over half the hill wavelength, G = relief / (lambda / 2) (metres per metre).</summary>
    /// <param name="relief">Relief of the land (m).</param>
    /// <param name="hillWavelength">Wavelength of the hills (m).</param>
    public static double HillslopeGradient(double relief, double hillWavelength) => relief / Math.Max(hillWavelength / 2, 1e-6);
}

/// <summary>
/// The shape of a river's bed across its width (issue #447). The bed's sand and gravel is pushed sideways by the bend's spiral
/// flow and pulled down-slope by gravity: in a long bend the two balance and the bed leans, deep outside and shallow inside.
/// Sources: bend balance and spiral-flow factor, Crosato (2008, thesis, equations 5.10 and 5.11), read; pull of gravity, Talmon,
/// Struiksma and van Mierlo (1995), as quoted by Crosato and by Tritthart et al. (2024).
/// </summary>
internal static class RiverBedShape
{
    private const double Karman = 0.4;

    /// <summary>
    /// Shields stress of a uniform flow on a bed of one grain size: theta = d S / (R D), R = rho_s / rho - 1.
    /// </summary>
    /// <param name="depth">Water depth d (m).</param>
    /// <param name="slope">Slope S along the river (m / m).</param>
    /// <param name="grainDiameter">Grain size D (m).</param>
    public static double ShieldsStress(double depth, double slope, double grainDiameter) =>
        grainDiameter <= 0 ? 0 : Math.Max(0, depth) * Math.Max(0, slope)
            / ((PhysicalConstants.SedimentDensity - PhysicalConstants.WaterDensity) / PhysicalConstants.WaterDensity * grainDiameter);

    /// <summary>
    /// Strength of the spiral flow in a bend, A = (2 a / k^2) (1 - sqrt(g) / (k C)), with C = d^(1/6) / n the Chezy coefficient of
    /// Manning's law and k = 0.4: the flow at the bed turns inward by A d / r. Never below 0.
    /// </summary>
    /// <param name="depth">Mean depth d (m).</param>
    /// <param name="manningN">Manning's roughness n.</param>
    /// <param name="calibration">a: 0.4 to 1.2 in practice (Crosato 2008); 1 is the theory unadjusted.</param>
    public static double SpiralFlowFactor(double depth, double manningN, double calibration = 1.0)
    {
        if (depth <= 0 || manningN <= 0) return 0;
        double chezy = Math.Pow(depth, 1.0 / 6.0) / manningN;
        return Math.Max(0, 2 * calibration / (Karman * Karman) * (1 - Math.Sqrt(PhysicalConstants.Gravity) / (Karman * chezy)));
    }

    /// <summary>
    /// How steep a sideways slope the moving bed can hold against gravity: f = 9 (D / d)^0.3 sqrt(theta) (Talmon et al. 1995, the
    /// form for natural rivers). For 0.5 mm sand in the map's rivers, on 16 to 60 mm gravel, the Shields stress is about 1.5 to 6,
    /// beyond the measurements the law was fitted to: there it is an extrapolation.
    /// </summary>
    /// <param name="grainDiameter">Grain size D (m).</param>
    /// <param name="depth">Water depth d (m).</param>
    /// <param name="shieldsStress">theta from <see cref="ShieldsStress"/>.</param>
    public static double SideSlopeFactor(double grainDiameter, double depth, double shieldsStress) =>
        grainDiameter <= 0 || depth <= 0 ? 0 : 9 * Math.Pow(grainDiameter / depth, 0.3) * Math.Sqrt(Math.Max(0, shieldsStress));

    /// <summary>
    /// Sideways slope of the bed in a long bend, deeper toward the outer bank: dz / dn = A f d / r.
    /// </summary>
    /// <param name="spiralFlow">A from <see cref="SpiralFlowFactor"/>.</param>
    /// <param name="sideSlope">f from <see cref="SideSlopeFactor"/>.</param>
    /// <param name="depth">Water depth d (m).</param>
    /// <param name="bendRadius">Radius of the bend r (m).</param>
    public static double BendSideSlope(double spiralFlow, double sideSlope, double depth, double bendRadius) =>
        bendRadius <= 0 ? 0 : spiralFlow * sideSlope * depth / bendRadius;

    /// <summary>
    /// Length along the river over which its bed takes up a new sideways shape: (W / (pi m))^2 f / d (de Vriend and Struiksma 1984,
    /// as given by Crosato 2008). It grows with the square of the width, so a wide river never reaches the full lean of its bends.
    /// </summary>
    /// <param name="width">Width W (m).</param>
    /// <param name="depth">Mean depth d (m).</param>
    /// <param name="sideSlope">f from <see cref="SideSlopeFactor"/>.</param>
    /// <param name="mode">m: half waves across the river (1 for a bend's lean).</param>
    public static double BedAdaptationLength(double width, double depth, double sideSlope, double mode = 1)
    {
        if (depth <= 0 || mode <= 0) return 0;
        double across = width / (Math.PI * mode);
        return across * across * Math.Max(0, sideSlope) / depth;
    }

    /// <summary>
    /// Depth across a bend over the river's mean depth: the bend balance <see cref="BendSideSlope"/> integrated over the width,
    /// h ~ r^(A f), and divided by its mean, so the section keeps its area.
    /// </summary>
    /// <param name="across">Place across the river, -1 (the bank the curve is measured away from) to 1 (the bank inside a positive curve).</param>
    /// <param name="halfWidthOverRadius">Half the width over the bend's radius, W / 2r; negative for a bend the other way.</param>
    /// <param name="exponent">A f: spiral flow times side slope factor.</param>
    public static double BendDepthRatio(double across, double halfWidthOverRadius, double exponent)
    {
        double a = Math.Max(-1, Math.Min(1, halfWidthOverRadius)); // no radius under half the width: the inner bank would pass its own centre
        if (Math.Abs(a) < 1e-6 || exponent <= 0) return 1;
        double mean = (Math.Pow(1 + a, exponent + 1) - Math.Pow(1 - a, exponent + 1)) / (2 * a * (exponent + 1));
        return Math.Pow(Math.Max(0, 1 - a * across), exponent) / mean;
    }

    /// <summary>Float twin of <see cref="BendDepthRatio"/> for the terrain core (issue #262).</summary>
    public static float BendDepthRatioFloat(float across, float halfWidthOverRadius, float exponent)
    {
        float a = Math.Max(-1f, Math.Min(1f, halfWidthOverRadius));
        if (Math.Abs(a) < 1e-4f || exponent <= 0f) return 1f; // below this the float difference of the two powers is only rounding
        float mean = (MathF.Pow(1f + a, exponent + 1f) - MathF.Pow(1f - a, exponent + 1f)) / (2f * a * (exponent + 1f));
        return MathF.Pow(Math.Max(0f, 1f - a * across), exponent) / mean;
    }

    /// <summary>
    /// Depth near a bank of loose grains over the depth of the flat bed: h(x) / h = sin(mu x / h) up to x = pi h / (2 mu), flat
    /// beyond (the threshold bank, Glover and Florey 1951).
    /// </summary>
    /// <param name="fromBank">Distance from the water's edge x (m).</param>
    /// <param name="depth">Depth of the flat bed h (m).</param>
    /// <param name="friction">mu: tangent of the grains' angle of repose.</param>
    public static double BankDepthRatio(double fromBank, double depth, double friction) =>
        depth <= 0 || fromBank <= 0 ? 0 : Math.Sin(Math.Min(Math.PI / 2, friction * fromBank / depth));

    /// <summary>Float twin of <see cref="BankDepthRatio"/> for the terrain core (issue #262).</summary>
    public static float BankDepthRatioFloat(float fromBank, float depth, float friction) =>
        depth <= 0f || fromBank <= 0f ? 0f : MathF.Sin(Math.Min(MathF.PI / 2f, friction * fromBank / depth));
}

/// <summary>
/// Flow over a bed of loose sand, and the sand it moves (issue #446): the laws a river bed is worked out from cell by cell
/// (<c>Geology.RiverBedFlow</c>). Sandbars, deep outer banks and braided channels are what these laws leave, none is drawn. Written for several
/// cells at a time (<see cref="System.Numerics.Vector{T}"/>, single precision), with plain twins for tests and single values.
/// The laws and how far each source was checked: Engelund and Hansen 1967, Elder 1959 and Fischer 1979 from memory; Talmon et al. 1995 and the spiral flow as in
/// <see cref="RiverBedShape"/>; the length over which the spiral flow builds up from memory, its source not found.
/// </summary>
internal static class MovingBed
{
    private const float Karman = 0.4f;
    private const float Gravity = (float)PhysicalConstants.Gravity;
    /// <summary>Weight of a grain under water over the weight of the water: R = rho_s / rho - 1.</summary>
    private const float Submerged = (float)((PhysicalConstants.SedimentDensity - PhysicalConstants.WaterDensity) / PhysicalConstants.WaterDensity);

    /// <summary>Drag of the bed: <see cref="FlowResistance.DragCoefficient"/>, several depths at a time (stress = rho c_f U^2).</summary>
    /// <param name="depth">Water depth h (m), above 0.</param>
    /// <param name="manningN">Manning's roughness n of the sand itself.</param>
    public static Vector<float> Friction(Vector<float> depth, float manningN) =>
        new Vector<float>(Gravity * manningN * manningN) * Vector.Exp(Vector.Log(depth) * new Vector<float>(-1f / 3f));

    /// <summary>
    /// Sand a flow carries per metre of width, with the gaps between the grains (m^2 / s): 0.05 U^5 c_f^1.5 / (g^2 R^2 D) / (1 - porosity)
    /// (Engelund and Hansen 1967, bed and suspended sand together, for sand rivers).
    /// </summary>
    /// <param name="speed">Speed U (m / s).</param>
    /// <param name="friction">c_f from <see cref="Friction"/>.</param>
    /// <param name="grainDiameter">Grain size D (m).</param>
    /// <param name="porosity">Share of the bed that is gaps.</param>
    public static Vector<float> SandCarried(Vector<float> speed, Vector<float> friction, float grainDiameter, float porosity)
    {
        var square = speed * speed;
        return new Vector<float>(SandCoefficient(grainDiameter, porosity)) * square * square * speed * friction * Vector.SquareRoot(friction);
    }

    /// <summary>One value of <see cref="SandCarried(Vector{float}, Vector{float}, float, float)"/>.</summary>
    public static float SandCarried(float speed, float friction, float grainDiameter, float porosity) =>
        SandCoefficient(grainDiameter, porosity) * speed * speed * speed * speed * speed * friction * MathF.Sqrt(friction);

    /// <summary>Sand as a share of the water that carries it, by volume: <see cref="SandCarried(float, float, float, float)"/> without gaps over the water per metre of width, U h.</summary>
    /// <param name="speed">Speed U (m / s).</param>
    /// <param name="depth">Water depth h (m).</param>
    /// <param name="friction">c_f from <see cref="FlowResistance.DragCoefficient"/>.</param>
    /// <param name="grainDiameter">Grain size D (m).</param>
    /// <returns>m^3 of grains per m^3 of water; 0 in still water.</returns>
    public static float SandShareOfWater(float speed, float depth, float friction, float grainDiameter) =>
        speed <= 0f || depth <= 0f ? 0f : SandCarried(speed, friction, grainDiameter, 0f) / (speed * depth);

    /// <summary>
    /// Sand carried per metre of width by water at another speed and the same depth, as a share of what it carries now: the speed ratio to the
    /// fifth power (<see cref="SandCarried(float, float, float, float)"/>, whose drag depends on the depth alone).
    /// </summary>
    /// <param name="speedRatio">The other speed over this one.</param>
    public static float SandAtSpeedRatio(float speedRatio)
    {
        float r = Math.Max(0f, speedRatio), square = r * r;
        return square * square * r;
    }

    private static float SandCoefficient(float grainDiameter, float porosity) =>
        0.05f / (Gravity * Gravity * Submerged * Submerged * grainDiameter * (1f - porosity));

    /// <summary>
    /// How steep a sideways slope the moving bed holds: <see cref="RiverBedShape.SideSlopeFactor"/> with the Shields stress of this
    /// flow, theta = c_f U^2 / (g R D). Sand moved q goes down a side slope at q x slope / f.
    /// </summary>
    public static Vector<float> SideSlopeFactor(Vector<float> speed, Vector<float> depth, Vector<float> friction, float grainDiameter) =>
        new Vector<float>(9f * MathF.Pow(grainDiameter, 0.3f) / MathF.Sqrt(Gravity * Submerged * grainDiameter))
            * Vector.Exp(Vector.Log(depth) * new Vector<float>(-0.3f)) * Vector.SquareRoot(friction) * speed;

    /// <summary>
    /// How far the sand's path turns inward from the water's under a settled spiral flow: A h k, A = (2 / kappa^2)(1 - sqrt(c_f) / kappa)
    /// (<see cref="RiverBedShape.SpiralFlowFactor"/>), k the curvature of the water's own path, whatever turned it. For gentle
    /// curves; <see cref="SharpBendShare"/> gives the share of it left in sharp ones.
    /// </summary>
    /// <param name="curvature">k (1 / m), positive turning left, from <see cref="PathCurvature"/>.</param>
    public static Vector<float> SpiralTurn(Vector<float> depth, Vector<float> friction, Vector<float> curvature)
    {
        var strength = Vector.Max(Vector<float>.Zero,
            new Vector<float>(2f / (Karman * Karman)) * (Vector<float>.One - Vector.SquareRoot(friction) * new Vector<float>(1f / Karman)));
        return strength * depth * curvature;
    }

    /// <summary>
    /// Share of the gentle-curve turn (<see cref="SpiralTurn"/>) that is left in a sharp bend, where the spiral flow flattens the speed profile
    /// that drives it: f(B), B = c_f^-0.275 (h k)^0.5 (a_s + 1)^0.25 (Blanckaert and de Vriend 2010, eq. 16 and 18; read), a_s the change of
    /// speed across the bend over U k, so that k (a_s + 1) is the water's turning about itself over its speed, w / U. The paper gives f as a drawn
    /// curve (figure 2b, curve 2, B 0 to 2.5); f = (1 + 2.27 B^4)^-0.54 is fitted to 23 points read from it, within 0.003. Where w turns against
    /// the bend the paper gives nothing: f = 1 there.
    /// </summary>
    /// <param name="curvature">k (1 / m), positive turning left.</param>
    /// <param name="turning">w / U (1 / m), positive turning left.</param>
    public static Vector<float> SharpBendShare(Vector<float> depth, Vector<float> friction, Vector<float> curvature, Vector<float> turning)
    {
        var bend = Vector.Exp(Vector.Log(friction) * new Vector<float>(-1.1f)) * depth * depth * Vector.Max(Vector<float>.Zero, curvature * turning);
        return Vector.Exp(Vector.Log(Vector<float>.One + new Vector<float>(2.27f) * bend) * new Vector<float>(-0.54f));
    }

    /// <summary>
    /// Curvature of the water's path from its speed (u, v) and how that changes in x and y: (u^2 v_x - v^2 u_y + u v (v_y - u_x)) / U^3.
    /// </summary>
    public static Vector<float> PathCurvature(Vector<float> u, Vector<float> v, Vector<float> speed, Vector<float> ux, Vector<float> uy, Vector<float> vx, Vector<float> vy) =>
        (u * u * vx - v * v * uy + u * v * (vy - ux)) / (speed * speed * speed);

    /// <summary>
    /// How fast the spiral flow takes up its settled strength along the water's path (1 / m): 2 kappa^2 a / ((1 + 2 a) h), a = sqrt(c_f) / kappa.
    /// From memory (river models use this form); its source was looked for and not found (issue #446).
    /// </summary>
    public static Vector<float> SpiralGrowth(Vector<float> depth, Vector<float> friction)
    {
        var a = Vector.SquareRoot(friction) * new Vector<float>(1f / Karman);
        return new Vector<float>(2f * Karman * Karman) * a / ((Vector<float>.One + new Vector<float>(2f) * a) * depth);
    }

    /// <summary>
    /// Sideways mixing of the flow by its own turbulence (m^2 / s): e h u*, u* = sqrt(c_f) U (Elder 1959; Fischer et al. 1979 give
    /// about 0.15 for e across a straight channel).
    /// </summary>
    public static Vector<float> Mixing(Vector<float> depth, Vector<float> speed, Vector<float> friction, float coefficient) =>
        new Vector<float>(coefficient) * depth * speed * Vector.SquareRoot(friction);
}

/// <summary>
/// Drainage network (no P-number; Montgomery and Dietrich 1992, Strahler 1957). Water collects downhill: each cell passes its
/// water, plus all it received, to its lower neighbours. A channel starts where the collected water is enough to cut a bed
/// (channel-head threshold) and is classed by the number of tributary branches that join (Strahler order).
/// </summary>
internal static class DrainageNetwork
{
    /// <summary>
    /// Water collected by a cell: its own runoff plus everything its donors pass on (flow accumulation, A_i = r_i + sum A_j).
    /// </summary>
    /// <param name="ownRunoff">Runoff produced on the cell itself r_i.</param>
    /// <param name="donorAccumulations">Accumulated water of each cell draining into it A_j (already weighted by the share it sends here).</param>
    public static double Accumulate(double ownRunoff, params double[] donorAccumulations)
    {
        double a = ownRunoff;
        foreach (double d in donorAccumulations) a += d;
        return a;
    }

    /// <summary>Share of a cell's water sent to a lower neighbour for multiple-flow routing: weight = (drop / distance)^exponent.</summary>
    /// <param name="drop">Height drop to the neighbour (m), positive when downhill.</param>
    /// <param name="distance">Distance to the neighbour (1 or 1.414 cells).</param>
    /// <param name="exponent">Routing exponent p (1.1 in the code; 1 spreads wide, large values approach single-direction D8).</param>
    public static double FlowWeight(double drop, double distance, double exponent) =>
        drop <= 0 ? 0 : Math.Pow(drop / distance, exponent);

    /// <summary>Single-precision <see cref="FlowWeight"/> (issue #262: routing compares heights).</summary>
    public static float FlowWeightFloat(float drop, float distance, float exponent) =>
        drop <= 0f ? 0f : MathF.Pow(drop / distance, exponent);

    /// <summary>
    /// Montgomery and Dietrich's channel-initiation criterion: channels form where area x slope squared exceeds a threshold, so
    /// steeper ground starts channels with less area.
    /// </summary>
    /// <param name="drainageArea">Upslope area A (cells or m^2).</param>
    /// <param name="slope">Local slope S (m / m).</param>
    /// <param name="threshold">Threshold C in the same area units.</param>
    public static bool IsChannelHead(double drainageArea, double slope, double threshold) =>
        drainageArea * slope * slope >= threshold;

    /// <summary>
    /// A cell is a channel when its collected water reaches a threshold that falls with drainage density: Q >= T0 / d.
    /// </summary>
    /// <param name="discharge">Collected water Q at the cell.</param>
    /// <param name="baseThreshold">T0, the threshold at a drainage density of 1.</param>
    /// <param name="drainageDensity">Relative river density d (more rivers, lower threshold).</param>
    public static bool IsChannel(double discharge, double baseThreshold, double drainageDensity) =>
        discharge >= baseThreshold / Math.Max(drainageDensity, 1e-6);

    /// <summary>
    /// The drainage area behind a river's discharge (mass conservation at steady state, P2 routing: discharge = runoff per unit
    /// area x drainage area, so A = Q / r). A world river entering the map brings the catchment its own flow implies.
    /// </summary>
    /// <param name="flow">Discharge Q, in the unit the runoff is counted in per unit area (vanilla's world flow is rainfall summed over tiles).</param>
    /// <param name="runoffPerUnitArea">Runoff r produced per unit area, in the same unit (one tile's rainfall).</param>
    /// <returns>Drainage area in the unit area of <paramref name="runoffPerUnitArea"/> (tiles of that rainfall). The caller converts it to
    /// its own cells (a map-scale factor at the call) and guards a zero runoff.</returns>
    public static double DrainageAreaFromFlow(double flow, double runoffPerUnitArea) => flow / runoffPerUnitArea;

    /// <summary>
    /// Float twin of <see cref="DrainageAreaFromFlow"/> for the terrain core: divided in float, as the map code always did (#262).
    /// </summary>
    /// <param name="flow">Discharge Q, in the unit the runoff is counted in per unit area.</param>
    /// <param name="runoffPerUnitArea">Runoff r produced per unit area, in the same unit.</param>
    /// <returns>Drainage area in the unit area of <paramref name="runoffPerUnitArea"/>.</returns>
    public static float DrainageAreaFromFlowFloat(float flow, float runoffPerUnitArea) => flow / runoffPerUnitArea;

    /// <summary>
    /// Strahler stream order: a stream's order is the highest order among its tributaries, plus one when at least two of them
    /// share that order.
    /// </summary>
    /// <param name="tributaryOrders">Orders of the streams that join (empty for a headwater, which is order 1).</param>
    public static int StrahlerOrder(params int[] tributaryOrders)
    {
        int top = 0, count = 0;
        foreach (int o in tributaryOrders)
        {
            if (o > top) { top = o; count = 1; }
            else if (o == top) count++;
        }
        return StrahlerOrder(top, count);
    }

    /// <summary>
    /// Strahler stream order from the running top: the highest order among the tributaries seen so far and how many of them
    /// reach it. A headwater (no tributaries, top 0) is order 1; two tributaries of the top order raise it by one.
    /// </summary>
    /// <param name="topTributaryOrder">The highest order among the streams that join (0 for none).</param>
    /// <param name="countAtTop">How many tributaries have that order.</param>
    public static int StrahlerOrder(int topTributaryOrder, int countAtTop) =>
        topTributaryOrder == 0 ? 1 : countAtTop >= 2 ? topTributaryOrder + 1 : topTributaryOrder;
}

// =====================================================================================================================
//  B. EROSION, SEDIMENT AND LANDFORM
// =====================================================================================================================

/// <summary>
/// Stream power erosion and uplift balance (P2; Howard and Kerby 1983, Whipple and Tucker 1999). A river cuts its bed at a rate
/// that grows with the water it carries (drainage area A) and the slope it runs on: E = K A^m S^n. Where rock is pushed up at
/// rate U, the land rises until cutting balances uplift, so the steady slope is S = (U / (K A^m))^(1/n). Hard rock (small K)
/// holds steeper slopes; large rivers hold gentler ones.
/// </summary>
internal static class StreamPowerErosion
{
    /// <summary>
    /// Incision rate E = K A^m S^n of a river bed.
    /// </summary>
    /// <param name="erodibility">K: how easily the rock is cut (rises as rock strength falls; see <see cref="RockMechanics.Erodibility"/>).</param>
    /// <param name="drainageArea">A: area (or relative discharge) draining past the point.</param>
    /// <param name="slope">S: bed slope (m / m).</param>
    /// <param name="areaExponent">m, about 0.5.</param>
    /// <param name="slopeExponent">n, about 1.</param>
    public static double Incision(double erodibility, double drainageArea, double slope, double areaExponent, double slopeExponent) =>
        erodibility * Math.Pow(Math.Max(drainageArea, 0), areaExponent) * Math.Pow(Math.Max(slope, 0), slopeExponent);

    /// <summary>Rate of change of height: dh/dt = U - K A^m S^n (uplift minus incision).</summary>
    /// <param name="uplift">U: rock uplift rate (m per unit time).</param>
    /// <param name="incision">The incision rate from <see cref="Incision"/> (same units).</param>
    public static double HeightChangeRate(double uplift, double incision) => uplift - incision;

    /// <summary>
    /// Steady-state slope where incision balances uplift: S = (U / (K A^m))^(1/n).
    /// </summary>
    /// <param name="uplift">U: rock uplift rate.</param>
    /// <param name="erodibility">K: erodibility of the rock.</param>
    /// <param name="drainageArea">A: drainage area.</param>
    /// <param name="areaExponent">m.</param>
    /// <param name="slopeExponent">n.</param>
    public static double SteadyStateSlope(double uplift, double erodibility, double drainageArea, double areaExponent,
        double slopeExponent) =>
        Math.Pow(Math.Max(uplift, 0) / Math.Max(erodibility * Math.Pow(Math.Max(drainageArea, 1e-9), areaExponent), 1e-12),
            1.0 / slopeExponent);

    /// <summary>
    /// How much steeper the land stands at steady state in one place than in another at the same drainage area:
    /// S1 / S2 = ((U1 / K1) / (U2 / K2))^(1/n), from <see cref="SteadyStateSlope"/>. Hard or rising land stands steeper.
    /// 1 when either place has no uplift or no erodibility.
    /// </summary>
    /// <param name="uplift">U1, the place's uplift.</param>
    /// <param name="erodibility">K1, the place's erodibility.</param>
    /// <param name="referenceUplift">U2, the reference's uplift.</param>
    /// <param name="referenceErodibility">K2, the reference's erodibility.</param>
    /// <param name="slopeExponent">n.</param>
    public static double SteadyStateSlopeRatio(double uplift, double erodibility, double referenceUplift, double referenceErodibility,
        double slopeExponent)
    {
        if (uplift <= 0 || erodibility <= 0 || referenceUplift <= 0 || referenceErodibility <= 0)
            return 1;
        return SteadyStateSlope(uplift, erodibility, 1, 0, slopeExponent) / SteadyStateSlope(referenceUplift, referenceErodibility, 1, 0, slopeExponent);
    }

    /// <summary>
    /// Largest uplift a river can keep cutting through (the antecedent river): U_max = K A^m S_max^n. Where uplift exceeds
    /// this, the river cannot hold its course and ponds or diverts.
    /// </summary>
    /// <param name="erodibility">K of the rock.</param>
    /// <param name="drainageArea">A from the real discharge of the river.</param>
    /// <param name="maxSlope">S_max: the steepest slope the river's reach may have.</param>
    /// <param name="areaExponent">m.</param>
    /// <param name="slopeExponent">n.</param>
    public static double MaxUpliftUnderRiver(double erodibility, double drainageArea, double maxSlope, double areaExponent,
        double slopeExponent) =>
        Incision(erodibility, drainageArea, maxSlope, areaExponent, slopeExponent);

    /// <summary>
    /// One implicit (unconditionally stable) step of detachment-limited stream power with slope exponent 1 (Braun and
    /// Willett 2013): h_new = (h + f h_receiver) / (1 + f), where f = K A^m dt / distance. Never lowers a cell below its receiver.
    /// </summary>
    /// <param name="height">Height of the cell (m).</param>
    /// <param name="receiverHeight">Height of the cell it drains to (m), already updated.</param>
    /// <param name="stepFactor">f = K A^m dt / distance to the receiver.</param>
    public static double ImplicitStep(double height, double receiverHeight, double stepFactor) =>
        (height + stepFactor * receiverHeight) / (1 + stepFactor);

    /// <summary>Single-precision <see cref="ImplicitStep"/> (issue #262).</summary>
    public static float ImplicitStepFloat(float height, float receiverHeight, float stepFactor) =>
        (height + stepFactor * receiverHeight) / (1f + stepFactor);

    /// <summary>
    /// The step factor f = K A^m / distance of <see cref="ImplicitStep"/> per unit time step, single precision (issue #262: the
    /// erosion loop routes water by comparing heights).
    /// </summary>
    /// <param name="erodibility">K: how easily the rock is cut.</param>
    /// <param name="drainageArea">A: area draining past the cell.</param>
    /// <param name="areaExponent">m.</param>
    /// <param name="distanceToReceiver">Distance to the cell it drains to (cells).</param>
    public static float ImplicitStepFactorFloat(float erodibility, float drainageArea, float areaExponent, float distanceToReceiver) =>
        erodibility * MathF.Pow(drainageArea, areaExponent) / distanceToReceiver;

    /// <summary>
    /// Deposition from a transport-limited river (Davy and Lague 2009): the load Qs settles at a rate Qs / (L q), where L is a
    /// transport length and q the discharge per unit width. Detachment-limited stream power alone can only cut, never fill.
    /// </summary>
    /// <param name="sedimentFlux">Qs: sediment carried past the point.</param>
    /// <param name="transportLength">L: distance a grain travels before settling.</param>
    /// <param name="dischargePerWidth">q: discharge per unit width.</param>
    public static double Deposition(double sedimentFlux, double transportLength, double dischargePerWidth) =>
        sedimentFlux / Math.Max(transportLength * dischargePerWidth, 1e-12);
}

/// <summary>
/// Hillslope diffusion (soil creep; Culling 1960). Soil and loose rock creep downhill at a rate proportional to the slope, so
/// the height changes by dh/dt = U + D laplacian(h): peaks are rounded and hollows filled. The same law, with uplift as a source,
/// gives the broad shape of the world's altitude (D laplacian(h) + U = 0).
/// </summary>
internal static class HillslopeDiffusion
{
    /// <summary>
    /// Five-point Laplacian of a grid height: sum of the four neighbours minus four times the centre (cell size 1).
    /// </summary>
    /// <param name="centre">Height of the cell.</param>
    /// <param name="west">Height of the west neighbour.</param>
    /// <param name="east">Height of the east neighbour.</param>
    /// <param name="north">Height of the north neighbour.</param>
    /// <param name="south">Height of the south neighbour.</param>
    public static double Laplacian(double centre, double west, double east, double north, double south) =>
        west + east + north + south - 4 * centre;

    /// <summary>Single-precision <see cref="Laplacian"/> (issue #262).</summary>
    public static float LaplacianFloat(float centre, float west, float east, float north, float south) =>
        west + east + north + south - 4f * centre;

    /// <summary>
    /// One explicit step of creep: h + k x factor x laplacian + uplift.
    /// </summary>
    /// <param name="height">Height of the cell (m).</param>
    /// <param name="laplacian">Laplacian of the height, from <see cref="Laplacian"/>.</param>
    /// <param name="diffusivity">D (as a per-step coefficient k): how fast soil creeps.</param>
    /// <param name="erodibilityFactor">Per-cell factor: soft ground creeps faster, hard rock slower (0 to its stability limit).</param>
    /// <param name="uplift">Uplift added in the same step (0 when only creep is wanted).</param>
    public static double Step(double height, double laplacian, double diffusivity, double erodibilityFactor, double uplift = 0) =>
        height + diffusivity * erodibilityFactor * laplacian + uplift;

    /// <summary>Single-precision <see cref="Step"/> without uplift (issue #262).</summary>
    public static float StepFloat(float height, float laplacian, float diffusivity, float erodibilityFactor) =>
        height + diffusivity * erodibilityFactor * laplacian;

    /// <summary>
    /// Largest per-step diffusivity the explicit scheme can take before it oscillates: 0.25 for a five-point stencil (the code uses 0.24).
    /// </summary>
    /// <param name="safetyMargin">Share of the limit actually used, below 1.</param>
    public static double StabilityLimit(double safetyMargin = 0.96) => 0.25 * safetyMargin;
}

/// <summary>
/// Rock mechanics (P8, first part). Harder rock resists cutting: erodibility K varies inversely with strength. Rock is laid
/// in beds, tilted at a dip and cut by joints that weaken it, so strength varies in three dimensions. Hard beds make ridges
/// and ledges, soft beds valleys and coves (differential erosion).
/// </summary>
internal static class RockMechanics
{
    /// <summary>
    /// Erodibility from strength: K = (meanStrength / max(floor, strength))^contrast. Average rock gives 1, weak rock more, hard rock less.
    /// </summary>
    /// <param name="strength">Strength of the rock at the point (0..1).</param>
    /// <param name="meanStrength">Mean strength of the map's rocks, so an average rock has K = 1.</param>
    /// <param name="contrast">Exponent: how strongly strength differences show (higher exaggerates hard versus soft).</param>
    /// <param name="strengthFloor">Smallest strength used so very weak rock does not give an infinite K (0.05).</param>
    public static double Erodibility(double strength, double meanStrength, double contrast, double strengthFloor = 0.05) =>
        Math.Pow(meanStrength / Math.Max(strengthFloor, strength), contrast);

    /// <summary>Single-precision <see cref="Erodibility"/> (issue #262).</summary>
    public static float ErodibilityFloat(float strength, float meanStrength, float contrast, float strengthFloor = 0.05f) =>
        MathF.Pow(meanStrength / Math.Max(strengthFloor, strength), contrast);

    /// <summary>
    /// Strength of a bed weakened by joints: strength x (1 - jointWeakness x joint). Joints open the rock to frost and water.
    /// </summary>
    /// <param name="bedStrength">Strength of the intact bed (0..1).</param>
    /// <param name="jointWeakness">Strength lost on a joint plane (0..1).</param>
    /// <param name="jointIntensity">How close the point is to a joint, 0 (far) to 1 (on it); see <see cref="JointIntensity"/>.</param>
    public static double JointedStrength(double bedStrength, double jointWeakness, double jointIntensity) =>
        bedStrength * (1 - jointWeakness * jointIntensity);

    /// <summary>Single-precision <see cref="JointedStrength"/> (issue #262).</summary>
    public static float JointedStrengthFloat(float bedStrength, float jointWeakness, float jointIntensity) =>
        bedStrength * (1f - jointWeakness * jointIntensity);

    /// <summary>Joint intensity from the distance to the nearest joint plane: a Gaussian exp(-(d / width)^2).</summary>
    /// <param name="distanceToJoint">Distance to the joint (m).</param>
    /// <param name="jointWidth">Width of the weakened zone around a joint (m).</param>
    public static double JointIntensity(double distanceToJoint, double jointWidth) =>
        Math.Exp(-PrincipleMath.Sq(distanceToJoint / Math.Max(jointWidth, 1e-9)));

    /// <summary>Single-precision <see cref="JointIntensity"/> (issue #262).</summary>
    public static float JointIntensityFloat(float distanceToJoint, float jointWidth)
    {
        float w = distanceToJoint / Math.Max(jointWidth, 1e-9f);
        return MathF.Exp(-(w * w));
    }

    /// <summary>
    /// Position of a point across a dipping bed: beds are planes tilted by the dip angle, bed coordinate = across x sin(dip) +
    /// height x cos(dip). The bed that reaches the surface at a point is read from this coordinate (superposition: lower beds are older).
    /// </summary>
    /// <param name="distanceAcrossStrike">Horizontal distance measured across the strike (m).</param>
    /// <param name="height">Height of the point (m).</param>
    /// <param name="dip">Dip angle of the beds (radians from horizontal).</param>
    public static double BedCoordinate(double distanceAcrossStrike, double height, double dip) =>
        distanceAcrossStrike * Math.Sin(dip) + height * Math.Cos(dip);
}

/// <summary>
/// How often a river tops its banks and how high its floods build them (issue #447).
/// </summary>
internal static class Floods
{
    /// <summary>
    /// Discharge of the flood met once in 100 years over the flood that fills the channel. From the regional curves of 40 gauged
    /// rivers in Ohio (Sherwood and Huitger 2005, USGS SIR 2005-5153, table 11): Q2 = 3.58 A^1.072 and Q100 = 32.6 A^0.898 (ft3/s; A the
    /// bankfull section in ft2, 12 to 2,527 there), with the flood growing as the logarithm of its return time between them and down
    /// to the bankfull flood. Small streams flood many times their bankfull flow, great rivers less than twice. One humid region:
    /// dry climates flood more steeply.
    /// </summary>
    /// <param name="bankfullArea">Bankfull cross-section (m2).</param>
    /// <param name="bankfullYears">Return time of the flood that fills the channel (years, about 1.5).</param>
    public static double HundredYearGrowth(double bankfullArea, double bankfullYears)
    {
        double a = Math.Max(bankfullArea, 1e-3) * 10.7639;
        double q2 = 3.58 * Math.Pow(a, 1.072), q100 = 32.6 * Math.Pow(a, 0.898);
        double perLog = (q100 - q2) / Math.Log(100.0 / 2.0);
        double full = q2 - perLog * Math.Log(2.0 / bankfullYears);
        return full > 0 && perLog > 0 ? q100 / full : 1;
    }

    /// <summary>
    /// Metres the flood level rises for each e-fold a flood is rarer. A flood fills the channel to y = h / d above its bank and runs over
    /// the plain h deep (Manning, wide sections, one slope): Q / Qbf = (1 + y)^(5/3) + plain y^(5/3). Solved for the 100-year flood;
    /// the level is taken as growing evenly with the logarithm of the return time.
    /// </summary>
    /// <param name="depth">d: bankfull depth (m).</param>
    /// <param name="bankfullArea">Bankfull cross-section (m2).</param>
    /// <param name="plain">Width of the plain over the channel's, times the channel's roughness over the plain's (0: no plain).</param>
    /// <param name="bankfullYears">Return time of the flood that fills the channel (years).</param>
    public static double StageRise(double depth, double bankfullArea, double plain, double bankfullYears)
    {
        double growth = HundredYearGrowth(bankfullArea, bankfullYears);
        if (depth <= 0 || growth <= 1)
            return 0;
        double low = 0, high = Math.Pow(growth, 0.6) - 1;
        for (int i = 0; i < 40; i++)
        {
            double y = 0.5 * (low + high);
            if (Math.Pow(1 + y, 5.0 / 3.0) + Math.Max(plain, 0) * Math.Pow(y, 5.0 / 3.0) > growth) high = y;
            else low = y;
        }
        return depth * 0.5 * (low + high) / Math.Log(100.0 / bankfullYears);
    }

    /// <summary>
    /// Height floods have built a bank to above the river's full level: each flood that tops it lays about as much, and the higher it stands
    /// the fewer do (Moody and Troutman 2000, abstract read; Wolman and Leopold 1957). Floods a year above z are N0 e^(-z/s), so
    /// dz/dt = a N0 e^(-z/s) and z = s ln(1 + a N0 t / s). Derived; real plains stay lower where a river moves over them.
    /// </summary>
    /// <param name="perFlood">a: what one flood lays (m).</param>
    /// <param name="floodsPerYear">N0: floods a year that fill the channel.</param>
    /// <param name="years">t: age of the bank.</param>
    /// <param name="stageRise">s: from <see cref="StageRise"/> (m).</param>
    public static double BankHeight(double perFlood, double floodsPerYear, double years, double stageRise) =>
        stageRise <= 0 || perFlood <= 0 ? 0 : stageRise * Math.Log(1 + perFlood * floodsPerYear * years / stageRise);

    /// <summary>Float twin of <see cref="HundredYearGrowth"/> for the terrain core (issue #262).</summary>
    public static float HundredYearGrowthFloat(float bankfullArea, float bankfullYears)
    {
        float a = Math.Max(bankfullArea, 1e-3f) * 10.7639f;
        float q2 = 3.58f * MathF.Pow(a, 1.072f), q100 = 32.6f * MathF.Pow(a, 0.898f);
        float perLog = (q100 - q2) / MathF.Log(100f / 2f);
        float full = q2 - perLog * MathF.Log(2f / bankfullYears);
        return full > 0f && perLog > 0f ? q100 / full : 1f;
    }

    /// <summary>Float twin of <see cref="StageRise"/> for the terrain core (issue #262).</summary>
    public static float StageRiseFloat(float depth, float bankfullArea, float plain, float bankfullYears)
    {
        float growth = HundredYearGrowthFloat(bankfullArea, bankfullYears);
        if (depth <= 0f || growth <= 1f)
            return 0f;
        float low = 0f, high = MathF.Pow(growth, 0.6f) - 1f;
        for (int i = 0; i < 24; i++) // a float has no more digits than this
        {
            float y = 0.5f * (low + high);
            if (MathF.Pow(1f + y, 5f / 3f) + Math.Max(plain, 0f) * MathF.Pow(y, 5f / 3f) > growth) high = y;
            else low = y;
        }
        return depth * 0.5f * (low + high) / MathF.Log(100f / bankfullYears);
    }

    /// <summary>Float twin of <see cref="BankHeight"/> for the terrain core (issue #262).</summary>
    public static float BankHeightFloat(float perFlood, float floodsPerYear, float years, float stageRise) =>
        stageRise <= 0f || perFlood <= 0f ? 0f : stageRise * MathF.Log(1f + perFlood * floodsPerYear * years / stageRise);

    /// <summary>
    /// One point of a sheet of flood water, from the four beside it. A grain stirred out over the plain while it settles lies as
    /// L^2 lap(C) = C (Pizzuto 1987), which beside a straight bank thins as e^(-x/L); on a grid C = sum / (n + 1/L^2). What does not
    /// settle (L infinite), the level of slow shallow water included (a diffusion wave at rest), lies as lap(C) = 0: the mean of its neighbours.
    /// </summary>
    /// <param name="sumBeside">Sum of the values at the neighbours the water reaches, a grain's each by <see cref="ReachesFloat"/>.</param>
    /// <param name="beside">n: how many those are (ground above the flood is a wall and is left out), weighed the same way.</param>
    /// <param name="settlingDistance">L: from <see cref="SedimentTransport.SettlingLength"/> (cells).</param>
    public static float SheetPointFloat(float sumBeside, float beside, float settlingDistance) =>
        beside <= 0f || settlingDistance <= 0f ? 0f : sumBeside / (beside + 1f / (settlingDistance * settlingDistance));

    /// <summary>
    /// How freely grains stirred out over a flooded plain get from one point to the next: fully across the current and down it, and
    /// not at all straight against it (sediment moves with the water). Between those the part of the way against the current is lost.
    /// Simplified: eddies do mix a little upstream, over a distance the current keeps short.
    /// </summary>
    /// <param name="alongCurrent">Cosine of the angle between the way and the current (-1 straight against it, 1 with it).</param>
    public static float ReachesFloat(float alongCurrent) => Math.Max(0f, Math.Min(1f, 1f + alongCurrent));
}

/// <summary>
/// Slope stability and scarps (P26; Canny 1986 for the tracing). Loose material rests at its angle of repose (about 30 to 35
/// degrees for rubble) and slides when steeper. Stepped ground (a cliff or scarp) runs along a bed while it stays steep, and a
/// scarp stands only when its steep length is long enough; it ends where the ground eases, the natural way up.
/// </summary>
internal static class SlopeStability
{
    /// <summary>Angle of repose of loose rubble, in degrees (about 30 to 35).</summary>
    public const double ReposeAngleDegrees = 33.0;

    /// <summary>
    /// Grade (rise over run, dimensionless) from the stored slope, which is height change per cell. Using this everywhere
    /// removes the dependence on the cell being one metre wide.
    /// </summary>
    /// <param name="slopePerCell">Slope as height change per cell.</param>
    /// <param name="cellSize">Cell width (m).</param>
    public static double Grade(double slopePerCell, double cellSize) => slopePerCell / Math.Max(cellSize, 1e-9);

    /// <summary>Angle of a grade in degrees.</summary>
    /// <param name="grade">Rise over run.</param>
    public static double AngleDegrees(double grade) => Math.Atan(grade) * 180.0 / Math.PI;

    /// <summary>True when the slope is steeper than the angle of repose, so loose material does not stay.</summary>
    /// <param name="grade">Rise over run.</param>
    /// <param name="reposeAngleDegrees">Angle of repose of the material.</param>
    public static bool ExceedsRepose(double grade, double reposeAngleDegrees = ReposeAngleDegrees) =>
        AngleDegrees(grade) > reposeAngleDegrees;

    /// <summary>
    /// Steepest grade loose ground rests at with water seeping out along it: tan(repose) (1 - m gamma_w / gamma), m the share of the
    /// sliding layer under the water table (the infinite slope with seepage along it; WSDOT Geotechnical Design Manual, chapter 7, gives
    /// the saturated case, buoyant over saturated weight: about half as steep as dry ground). Float only: terrain core (issue #262).
    /// </summary>
    /// <param name="saturatedShare">m, 0 (dry) to 1 (saturated to the surface).</param>
    /// <param name="unitWeight">gamma: weight of the wet soil (kN / m3).</param>
    /// <param name="reposeAngleDegrees">Angle the dry ground rests at.</param>
    public static float SeepingReposeGradeFloat(float saturatedShare, float unitWeight, float reposeAngleDegrees) =>
        MathF.Tan(reposeAngleDegrees * MathF.PI / 180f)
        * Math.Max(0f, 1f - PrincipleMath.Clamp01Float(saturatedShare) * (float)(PhysicalConstants.WaterDensity * PhysicalConstants.Gravity / 1000.0) / unitWeight);

    /// <summary>
    /// Cohesion (kPa) of a soil bank by the plants whose roots hold it (issue 447, owner 2026-12-30): whole banks of gravel rivers in
    /// Britain (Hey and Thorne 1986), back-calculated by Eaton 2006: 1.0 to 1.5 under grass, 1.5 to 2.3 with 1 to 5% trees, 2.5 to 3.8
    /// with 5 to 50%, 3.0 to 4.5 with more. Here from the least at no trees to the most at full cover, through the middle of each class
    /// between, evenly from one to the next (this mod's own step).
    /// </summary>
    /// <param name="treeCover">Share of the bank under tree crowns, 0..1.</param>
    public static float CohesionUnderTreesFloat(float treeCover)
    {
        float[] cover = { 0f, 0.03f, 0.275f, 0.75f, 1f }, cohesion = { 1f, 1.9f, 3.15f, 3.75f, 4.5f };
        float t = PrincipleMath.Clamp01Float(treeCover);
        int k = 1;
        while (k < cover.Length - 1 && t > cover[k])
            k++;
        return cohesion[k - 1] + (cohesion[k] - cohesion[k - 1]) * (t - cover[k - 1]) / (cover[k] - cover[k - 1]);
    }

    /// <summary>
    /// How high (m) a river's vertical bank stands before it breaks off under its own weight: (2 c / gamma) tan(45 + phi / 2), the
    /// Culmann plane failure with tension cracks half the bank deep (Thorne 1982, as given by Lawler 1995, eq. 8).
    /// </summary>
    /// <param name="cohesion">c (kPa); 0: loose grains, which stand in no vertical face.</param>
    /// <param name="unitWeight">gamma (kN / m3).</param>
    /// <param name="frictionAngleDegrees">phi.</param>
    public static double StandingBankHeight(double cohesion, double unitWeight, double frictionAngleDegrees) =>
        2 * Math.Max(0, cohesion) / Math.Max(unitWeight, 1e-9) * Math.Tan((45 + frictionAngleDegrees / 2) * Math.PI / 180.0);

    /// <summary>Float twin of <see cref="StandingBankHeight"/> for the terrain core (issue #262).</summary>
    public static float StandingBankHeightFloat(float cohesion, float unitWeight, float frictionAngleDegrees) =>
        2f * Math.Max(0f, cohesion) / Math.Max(unitWeight, 1e-9f) * (float)Math.Tan((45f + frictionAngleDegrees / 2f) * Math.PI / 180.0);

    /// <summary>
    /// Steepness: how far ground is stepped into stages in proportion to its slope, smoothly from zero (gentle) to full (cliff).
    /// </summary>
    /// <param name="grade">Rise over run, smoothed.</param>
    /// <param name="gentleGrade">Grade below which ground is not stepped.</param>
    /// <param name="cliffGrade">Grade from which ground is fully stepped (0.5, about 27 degrees, in the XML).</param>
    public static double Steepness(double grade, double gentleGrade, double cliffGrade) =>
        PrincipleMath.Smoothstep(gentleGrade, cliffGrade, grade);

    /// <summary>
    /// Whether a traced scarp stands: the sum of the steepness along the connected line (steep-equivalent length) reaches a minimum.
    /// </summary>
    /// <param name="steepnessAlongLine">Steepness of each cell on the traced 8-connected line.</param>
    /// <param name="minEquivalentLength">E_min, minimum steep-equivalent length in cells (12).</param>
    public static bool ScarpStands(double[] steepnessAlongLine, double minEquivalentLength)
    {
        double e = 0;
        foreach (double s in steepnessAlongLine) e += s;
        return e >= minEquivalentLength;
    }

    /// <summary>
    /// A fragment shed from a face comes to rest where the slope eases below the rest grade (talus slope).
    /// </summary>
    /// <param name="grade">Grade at the cell the fragment has reached.</param>
    /// <param name="restGrade">Grade at which debris stops (0.25 in the code, about 14 degrees; talus proper rests near 0.65).</param>
    public static bool DebrisComesToRest(double grade, double restGrade) => grade < restGrade;

    /// <summary>
    /// Height of an equal structural stage: relief divided into stages, but never less than a drop a pawn notices at map scale.
    /// </summary>
    /// <param name="relief">Local relief to divide into stages (m).</param>
    /// <param name="stageCount">Number of equal stages wanted.</param>
    /// <param name="minStageHeight">Smallest drop a pawn notices at map scale (6 m).</param>
    public static double EqualStageHeight(double relief, int stageCount, double minStageHeight) =>
        Math.Max(minStageHeight, relief / Math.Max(1, stageCount));

    /// <summary>Single-precision <see cref="EqualStageHeight"/> for a stage count that is itself a map setting (issue #262).</summary>
    public static float EqualStageHeightFloat(float relief, float stageCount, float minStageHeight) =>
        Math.Max(minStageHeight, relief / Math.Max(1f, stageCount));
}

/// <summary>
/// Soil production and depth (no P-number; Heimsath et al. 1997, Dietrich et al. 1995). Bedrock weathers to soil fastest under
/// thin soil and more slowly as soil thickens: P = P0 exp(-h / h0). Soil thins on crests and steep slopes, where it creeps away, and
/// thickens in hollows, where it collects, so depth follows curvature and convergence more than slope alone. The code today
/// uses an empirical stand-in (<see cref="StandInDepth"/>).
/// </summary>
internal static class SoilProduction
{
    /// <summary>
    /// Rate at which bedrock turns to soil under soil of a given depth: P0 exp(-h / h0).
    /// </summary>
    /// <param name="soilDepth">Soil depth h (m).</param>
    /// <param name="bareRockRate">P0: production rate on bare rock.</param>
    /// <param name="depthScale">h0: depth at which production falls to 1/e of the bare-rock rate (about 0.4 m).</param>
    public static double Production(double soilDepth, double bareRockRate, double depthScale) =>
        bareRockRate * Math.Exp(-soilDepth / Math.Max(depthScale, 1e-9));

    /// <summary>
    /// Equilibrium soil depth where production balances removal by creep: h = h0 ln(P0 / removal). Removal at or above P0 leaves bare rock.
    /// </summary>
    /// <param name="bareRockRate">P0.</param>
    /// <param name="removalRate">Rate soil is carried off by creep and wash (same units as P0).</param>
    /// <param name="depthScale">h0.</param>
    public static double EquilibriumDepth(double bareRockRate, double removalRate, double depthScale) =>
        removalRate >= bareRockRate ? 0 : depthScale * Math.Log(bareRockRate / Math.Max(removalRate, 1e-12));

    /// <summary>
    /// Convergence of the ground from the area draining through it: log10(area) / decades, clamped 0..1 (0 on a crest, 1 in a hollow).
    /// </summary>
    /// <param name="drainageAreaCells">Drainage area in cells.</param>
    /// <param name="decadesForFull">Decades of area counted as fully convergent (3, so 1000 cells).</param>
    public static double Convergence(double drainageAreaCells, double decadesForFull) =>
        PrincipleMath.Clamp01(Math.Log10(Math.Max(drainageAreaCells, 1)) / decadesForFull);

    /// <summary>Single-precision <see cref="Convergence"/> (issue #262).</summary>
    public static float ConvergenceFloat(float drainageAreaCells, float decadesForFull) =>
        PrincipleMath.Clamp01Float(MathF.Log10(Math.Max(drainageAreaCells, 1f)) / decadesForFull);

    /// <summary>
    /// The empirical stand-in the code uses: depth = base x landform x steepness x rock, where landform = 1 + hollowBonus c - crestLoss (1 - c).
    /// </summary>
    /// <param name="baseDepth">Depth on level, average ground (m).</param>
    /// <param name="convergence">c, from <see cref="Convergence"/>.</param>
    /// <param name="hollowBonus">Extra depth fraction in hollows (1 doubles it).</param>
    /// <param name="crestLoss">Depth fraction lost on crests (0.5 halves it).</param>
    /// <param name="grade">Slope as rise over run.</param>
    /// <param name="bareRockGrade">Grade at which soil is gone and rock shows.</param>
    /// <param name="rockFactor">Factor for the rock type (weak rock weathers deeper).</param>
    public static double StandInDepth(double baseDepth, double convergence, double hollowBonus, double crestLoss, double grade,
        double bareRockGrade, double rockFactor)
    {
        double landform = 1 + hollowBonus * convergence - crestLoss * (1 - convergence);
        double steepness = PrincipleMath.Clamp01(1 - grade / Math.Max(bareRockGrade, 1e-9));
        return Math.Max(0, baseDepth * landform * steepness * rockFactor);
    }

    /// <summary>Single-precision <see cref="StandInDepth"/> (issue #262).</summary>
    public static float StandInDepthFloat(float baseDepth, float convergence, float hollowBonus, float crestLoss, float grade,
        float bareRockGrade, float rockFactor)
    {
        float landform = 1f + hollowBonus * convergence - crestLoss * (1f - convergence);
        float steepness = PrincipleMath.Clamp01Float(1f - grade / Math.Max(bareRockGrade, 1e-9f));
        return Math.Max(0f, baseDepth * landform * steepness * rockFactor);
    }
}

/// <summary>
/// Sediment transport capacity, supply and settling (P7, P8 and P27; Engelund and Hansen, Hjulstrom, Davy and Lague 2009).
/// Moving water can carry only so much sediment (its capacity). Above capacity the excess settles; below it, the water picks up
/// more from the bed. Coarse grains need faster water to move and settle first; fine grains travel furthest. A grain falls through
/// the water depth in a time that sets how far it travels before settling (the settling length).
/// </summary>
internal static class SedimentTransport
{
    /// <summary>
    /// Transport capacity from shear, C = k q u^2 (Engelund and Hansen like), the form the catalogue (P7) asks for.
    /// </summary>
    /// <param name="capacityCoefficient">k: calibration.</param>
    /// <param name="discharge">Q: discharge.</param>
    /// <param name="speed">u: mean speed (m / s).</param>
    public static double ShearCapacity(double capacityCoefficient, double discharge, double speed) =>
        capacityCoefficient * discharge * speed * speed;

    /// <summary>
    /// What a river can carry in the sediment budget's units: its water times the share of it that can be sand
    /// (<see cref="MovingBed.SandShareOfWater"/>), over the volume one unit stands for, e / (R k) per unit of discharge
    /// (<see cref="SedimentBudget.MetresPerBudgetUnit"/>). e and k only define the unit: they cancel in the metres laid. Issue 458, owner
    /// 2026-12-31: one sand formula in the river's bed and in the sediment budget, in place of unit stream power, C = k Q S.
    /// </summary>
    /// <param name="discharge">Q: discharge (model units).</param>
    /// <param name="sandShare">Sand per volume of water.</param>
    /// <param name="capacityPerPower">k of the unit.</param>
    /// <param name="efficiency">e of the unit.</param>
    public static float SandCapacityFloat(float discharge, float sandShare, float capacityPerPower, float efficiency) =>
        discharge * sandShare * (float)(PhysicalConstants.SedimentDensity / PhysicalConstants.WaterDensity - 1) * capacityPerPower / efficiency;

    /// <summary>
    /// The suspended sediment a river carries out of its whole catchment, as a mean over many years: Qs = w B Q^0.31 A^0.5 R T, with w = 0.02
    /// for kg / s (the BQART relation, Syvitski and Milliman 2007, Journal of Geology 115, 1-19, fitted to several hundred rivers). Below 2 C
    /// the temperature counts as 2 C. UNCHECKED against the paper: the form, w and B were read on the CSDMS HydroTrend help page. That page
    /// gives Q in m3 / s; Q in km3 a year is used here, because only that gives the Mississippi about 400 million tonnes a year (its
    /// load before the dams, from memory; m3 / s gives about 1,200). Issue 458, owner 2026-12-31.
    /// </summary>
    /// <param name="water">Q: water leaving the catchment (km3 a year).</param>
    /// <param name="area">A: the catchment's area (km2).</param>
    /// <param name="relief">R: its highest ground above its outlet (km).</param>
    /// <param name="temperature">T: its mean temperature (C).</param>
    /// <param name="landFactor">B: rock, lakes and people (0.5 on granite to 3 on loess, before people).</param>
    /// <returns>kg / s.</returns>
    public static double CatchmentSedimentLoad(double water, double area, double relief, double temperature, double landFactor) =>
        0.02 * landFactor * Math.Pow(Math.Max(water, 0), 0.31) * Math.Sqrt(Math.Max(area, 0)) * Math.Max(relief, 0) * Math.Max(temperature, 2);

    /// <summary>The sediment in a river's water, by volume: its load over the density of the grains, over its water.</summary>
    /// <param name="load">kg / s.</param>
    /// <param name="water">km3 a year.</param>
    public static double ShareOfWater(double load, double water) =>
        water <= 0 ? 0 : load / PhysicalConstants.SedimentDensity / (water * 1e9 / (365.25 * 86400));

    /// <summary>
    /// What clear water picks up from its bed and banks: a share of what it can carry, less from harder rock, none from the hardest.
    /// </summary>
    /// <param name="shareOfCapacity">Calibration: the share picked up per cell on the weakest rock.</param>
    /// <param name="rockStrength">Rock strength 0..1.</param>
    /// <param name="capacity">C: transport capacity (model units).</param>
    public static float PickupFloat(float shareOfCapacity, float rockStrength, float capacity) =>
        shareOfCapacity * (1f - rockStrength) * capacity;

    /// <summary>
    /// Share of the clear-water pickup a flow that already carries sediment still takes from its bed: 1 - L / C (Foster and Meyer
    /// 1972: pickup / pickup capacity + load / transport capacity = 1). Clear water picks up all it can, a flow loaded to its
    /// capacity nothing more. Single precision for the terrain core (issue #262). Owner 2026-12-28, issue 422. Cited from memory:
    /// the paper has not been read.
    /// </summary>
    /// <param name="load">L: sediment the water arrives with (model units).</param>
    /// <param name="capacity">C: transport capacity (model units); 0 or less: nothing is picked up.</param>
    /// <returns>0..1.</returns>
    public static float SparePickupShareFloat(float load, float capacity) =>
        capacity <= 0f ? 0f : Math.Clamp(1f - load / capacity, 0f, 1f);

    /// <summary>
    /// What a flow with no room for more sediment lifts of one grain size from its bed in exchange for what it drops there: the
    /// clear-water pickup of that size times the size's own spare room (<see cref="SparePickupShareFloat"/> against the size's share
    /// of the capacity), scaled so that all sizes together lift at most what settles. A river dropping gravel lifts sand from the
    /// same bed, and its load as a whole does not grow (exchange between the load and an active layer of the bed, Hirano 1971; each
    /// size with its own capacity, its share in the bed times the whole). It works both ways: on a steep bed a flow full of sand lifts
    /// gravel. The settling rule shares the capacity by what the load is made of, this one by what the bed is made of, on purpose:
    /// what settles comes out of the load, what is lifted comes out of the bed. Single precision for the terrain core (issue #262). Owner
    /// 2026-12-28, issue 422. Hirano is cited from memory, not read. Read: SRH-2D sediment manual v3.3 (US Bureau of Reclamation 2020),
    /// sections 4.4.6 and following: each size is exchanged on its own, by its own capacity minus its own load, the capacity taken from
    /// the size's share in the active layer, so one size can settle while another lifts, either way round. The manual does not hold the
    /// lift to what settles; that limit is the owner's choice (2026-12-28).
    /// </summary>
    /// <param name="wanted">What the flow would lift of this size if the bed gave it freely (model units).</param>
    /// <param name="wantedAll">The same, all sizes together.</param>
    /// <param name="settling">What the flow drops here, all sizes together.</param>
    /// <returns>Lifted of this size (model units).</returns>
    public static float BedExchangeFloat(float wanted, float wantedAll, float settling) =>
        wantedAll <= 0f || settling <= 0f ? 0f : wanted * Math.Min(1f, settling / wantedAll);

    /// <summary>
    /// Fall velocity of a grain in still water (Ferguson and Church 2004, doi 10.1306/051204740933):
    /// w = R g D^2 / (C1 v + sqrt(0.75 C2 R g D^3)), R = (rho_s - rho) / rho. Stokes' law for the finest grains, a constant
    /// drag coefficient for coarse ones. C1 = 18 and C2 = 1.0 are the values for natural grains.
    /// </summary>
    /// <param name="grainDiameter">D (m).</param>
    /// <returns>w_s (m / s); 0 for a diameter of 0 or less.</returns>
    public static double FallVelocity(double grainDiameter, double c1 = 18, double c2 = 1.0)
    {
        if (grainDiameter <= 0) return 0;
        double r = (PhysicalConstants.SedimentDensity - PhysicalConstants.WaterDensity) / PhysicalConstants.WaterDensity;
        double rg = r * PhysicalConstants.Gravity;
        return rg * grainDiameter * grainDiameter
            / (c1 * PhysicalConstants.WaterKinematicViscosity + Math.Sqrt(0.75 * c2 * rg * grainDiameter * grainDiameter * grainDiameter));
    }

    /// <summary>
    /// Settling length of a grain class: the distance the water travels while the grain falls through the depth,
    /// ell = u d / w_s (Davy and Lague 2009).
    /// </summary>
    /// <param name="speed">u: flow speed (m / s); in still water the jet speed.</param>
    /// <param name="depth">d: flow depth (m).</param>
    /// <param name="fallVelocity">w_s: fall velocity of the grain in still water (m / s); 0 for washload that never settles.</param>
    public static double SettlingLength(double speed, double depth, double fallVelocity) =>
        fallVelocity <= 0 ? double.PositiveInfinity : speed * depth / fallVelocity;

    /// <summary>
    /// Rouse number P = w_s / (0.41 u*): fall velocity against the turbulence that holds grains up. Large: rolls on the bed;
    /// small: stays suspended. Infinite where there is no shear.
    /// </summary>
    /// <param name="fallVelocity">w_s: fall velocity (m / s).</param>
    /// <param name="shearSpeed">u*: shear speed (m / s), see <see cref="FlowEnergy.ShearSpeed"/>.</param>
    public static double RouseNumber(double fallVelocity, double shearSpeed) =>
        shearSpeed <= 0 ? double.PositiveInfinity : fallVelocity / (0.41 * shearSpeed);

    /// <summary>Share of a grain class carried in suspension: 0 at Rouse 2.5 and above (bed load), 1 at 0.8 and below, linear between.</summary>
    public static double SuspendedShare(double rouse) => Math.Clamp((2.5 - rouse) / (2.5 - 0.8), 0, 1);

    /// <summary>
    /// How loaded a class arrives: bed load adjusts to the local water within metres (grade 1), suspended load keeps what the
    /// land upstream loaded it with: 1 + (grade - 1) s.
    /// </summary>
    /// <param name="grade">Upstream loading against balance (1 = in balance).</param>
    /// <param name="suspendedShare">s: from <see cref="SuspendedShare"/>.</param>
    public static double ClassEntryGrade(double grade, double suspendedShare) => 1 + (grade - 1) * suspendedShare;

    /// <summary>Share of a class that settles over an area: 1 - exp(-w A / Q), the settling law written for ground (A in m^2, Q in m^3/s).</summary>
    public static double OverbankSettledShare(double fallVelocity, double area, double discharge)
    {
        if (fallVelocity <= 0 || area <= 0) return 0;
        return discharge <= 0 ? 1 : 1 - Math.Exp(-fallVelocity * area / discharge);
    }

    /// <summary>
    /// Load deposited over a step: D = (L - C)+ x (1 - exp(-dx / ell)), the part of the load above capacity that settles
    /// within the step. In still water capacity is 0.
    /// </summary>
    /// <param name="load">L: load of this grain class carried in.</param>
    /// <param name="capacity">C: capacity for this class (0 in still water).</param>
    /// <param name="stepLength">dx: distance of the step (m).</param>
    /// <param name="settlingLength">ell from <see cref="SettlingLength"/>.</param>
    public static double Settled(double load, double capacity, double stepLength, double settlingLength)
    {
        double excess = Math.Max(0, load - capacity);
        if (double.IsInfinity(settlingLength)) return 0;
        return excess * (1 - Math.Exp(-stepLength / Math.Max(settlingLength, 1e-12)));
    }

    /// <summary>
    /// Competence: whether a grain class can be moved at all. A logistic of speed relative to the critical speed u_c of the grain:
    /// 1 / (1 + exp(-steepness (u - u_c) / u_c)). Gives the Hjulstrom curve's step without a sharp edge.
    /// </summary>
    /// <param name="speed">u: flow speed (m / s).</param>
    /// <param name="criticalSpeed">u_c: speed that starts to move the grain (gravel about 0.9, sand 0.4, fines 0.1 in the code).</param>
    /// <param name="steepness">How sharp the step is (6 in the code).</param>
    /// <param name="minCriticalSpeed">Floor on u_c in the divisor, so a class that starts moving at no speed cannot divide by
    /// zero (0.05 m / s; the game passes its setting uMin, 0.05 by default).</param>
    public static double Competence(double speed, double criticalSpeed, double steepness = 6, double minCriticalSpeed = 0.05) =>
        1 / (1 + Math.Exp(-steepness * (speed - criticalSpeed) / Math.Max(criticalSpeed, minCriticalSpeed)));

    /// <summary>
    /// Float twin of <see cref="Competence"/> for the terrain core: the exponent formed in float and the logistic taken in float
    /// around one double exp, the arithmetic of the per-class sediment budget (Mathf.Exp). The double law differs in the last
    /// digit for about a third of inputs, which would change how the capacity is shared among gravel, sand and fines (#262).
    /// </summary>
    /// <param name="speed">u: flow speed (m / s).</param>
    /// <param name="criticalSpeed">u_c: speed that starts to move the grain.</param>
    /// <param name="steepness">How sharp the step is (the game passes its setting, 6 by default).</param>
    /// <param name="minCriticalSpeed">Floor on u_c in the divisor (the game passes its setting uMin, 0.05 by default).</param>
    /// <remarks>The floor is taken as <c>u_c &gt; floor ? u_c : floor</c>, Unity's Mathf.Max comparison.</remarks>
    public static float CompetenceFloat(float speed, float criticalSpeed, float steepness = 6f, float minCriticalSpeed = 0.05f) =>
        1f / (1f + (float)Math.Exp(-steepness * (speed - criticalSpeed) / (criticalSpeed > minCriticalSpeed ? criticalSpeed : minCriticalSpeed)));

    /// <summary>Half width of a plane jet at a distance from its mouth: b = w / 2 + spread x.</summary>
    public static double JetHalfWidth(double mouthWidth, double spreadRate, double distance) =>
        mouthWidth / 2 + spreadRate * distance;

    /// <summary>
    /// Share of the carrying capacity one grain class gets: its competence-weighted part of the load (competence x load / sum) of
    /// the capacity the water can actually use, which is no more than its most competent class present can move (best x capacity)
    /// - a load of gravel alone in slow water is carried by none of it. Single precision, the exact arithmetic of
    /// <see cref="Geology.GrainLoads.Excess"/> (issue #262).
    /// </summary>
    /// <param name="capacity">C: the transport capacity shared among the classes (model units).</param>
    /// <param name="best">The competence of the most competent class present, 0..1.</param>
    /// <param name="competence">c: competence of this class, 0..1.</param>
    /// <param name="load">L: load of this class (model units).</param>
    /// <param name="sum">Sum of competence x load over the classes with load; must be &gt; 0 (guarded at the call).</param>
    public static float ClassShareFloat(float capacity, float best, float competence, float load, float sum) =>
        capacity * best * (competence * load / sum);

    /// <summary>
    /// Density of a mouth jet's deposit: exp(-x / L) along the jet and a Gaussian across it, width b = w / 2 + spread x. A jet
    /// leaving a mouth into still water loses speed and drops its load in a lobe (mouth bar).
    /// </summary>
    /// <param name="distanceAlong">x: distance along the jet axis from the mouth (m).</param>
    /// <param name="distanceAcross">y: distance sideways from the axis (m).</param>
    /// <param name="mouthWidth">w: width of the mouth (m).</param>
    /// <param name="settlingLength">L: distance over which the load settles (5 mouth widths in the code, from the grain's settling length).</param>
    /// <param name="spreadRate">Growth of the half-width with distance (0.12 for a plane jet).</param>
    public static double JetDeposit(double distanceAlong, double distanceAcross, double mouthWidth, double settlingLength,
        double spreadRate)
    {
        if (distanceAlong < 0) return 0;
        double b = JetHalfWidth(mouthWidth, spreadRate, distanceAlong);
        return Math.Exp(-distanceAlong / Math.Max(settlingLength, 1e-9)) * PrincipleMath.Gaussian(distanceAcross, b);
    }

    /// <summary>
    /// Selective deposition where the ground has not room for all that is due (owner decision 2026-12-22, "coarse first"): a
    /// coarser grain is harder to move and falls faster, so the bed takes at least as large a share of it as of any finer grain.
    /// A finer size is therefore laid at no larger share of what is due than the coarser sizes before it were; the rest stays in
    /// the water with the coarse load it would have settled among. Returns the largest share the next finer size may be laid
    /// at: the smaller of the share so far and laid / due of this size (unchanged where nothing of this size was due).
    /// Derived from the law the sediment checks test (the load left after the bed takes its share is never coarser than the
    /// load that arrived); not checked against a paper.
    /// </summary>
    public static float CoarseFirstShareFloat(float shareSoFar, float laid, float due) =>
        due > 0f ? Math.Min(shareSoFar, Math.Max(laid, 0f) / due) : shareSoFar;

    /// <summary>
    /// Mean grain index of the part that settles when the coarsest grains settle first: the kept part is enriched in coarse
    /// grains. g_keep = lerp(1, g, share).
    /// </summary>
    /// <param name="meanGrain">g: mean grain index of the load (1 coarse, 0 fine).</param>
    /// <param name="keptShare">Share of the load that settles (0..1).</param>
    public static double CoarsestFirstKeptGrain(double meanGrain, double keptShare) =>
        PrincipleMath.Lerp(1, meanGrain, keptShare);

    /// <summary>
    /// Float twin of <see cref="CoarsestFirstKeptGrain"/> for the terrain core: 1 + (g - 1) x share in float, the arithmetic of
    /// Unity's Mathf.Lerp that the sediment budget used. The double law differs in the last digit for about a fifth of inputs (#262).
    /// </summary>
    /// <param name="meanGrain">g: mean grain index of the load (1 coarse, 0 fine).</param>
    /// <param name="keptShare">Share of the load that settles (clamped to 0..1, as Mathf.Lerp did).</param>
    public static float CoarsestFirstKeptGrainFloat(float meanGrain, float keptShare) =>
        PrincipleMath.LerpClampedFloat(1f, meanGrain, keptShare);

    /// <summary>
    /// Mean grain of the load that moves on, given the load, the kept load and the kept grain (mass-weighted).
    /// </summary>
    /// <param name="meanGrain">g of the incoming load.</param>
    /// <param name="load">Incoming load.</param>
    /// <param name="keptGrain">g of the kept part, from <see cref="CoarsestFirstKeptGrain"/>.</param>
    /// <param name="kept">Load that settled.</param>
    /// <param name="negligible">Remaining load at or below which the grain is left as it was (nothing meaningful moves on);
    /// 1e-12 by default, the game passes 1e-6.</param>
    public static double RemainingGrain(double meanGrain, double load, double keptGrain, double kept, double negligible = 1e-12) =>
        load - kept <= negligible ? meanGrain : (meanGrain * load - keptGrain * kept) / (load - kept);

    /// <summary>
    /// Float twin of <see cref="RemainingGrain"/> for the terrain core: the mass-weighted mean formed in float, as the sediment
    /// budget always did. The double law differs in the last digit for about a third of inputs (#262).
    /// </summary>
    /// <param name="meanGrain">g of the incoming load.</param>
    /// <param name="load">Incoming load.</param>
    /// <param name="keptGrain">g of the kept part, from <see cref="CoarsestFirstKeptGrainFloat"/>.</param>
    /// <param name="kept">Load that settled.</param>
    /// <param name="negligible">Remaining load at or below which the grain is left as it was (the game passes 1e-6).</param>
    /// <remarks>The test is written <c>load - kept &gt; negligible</c> as the old code wrote it, so a NaN load keeps the grain.</remarks>
    public static float RemainingGrainFloat(float meanGrain, float load, float keptGrain, float kept, float negligible = 1e-12f) =>
        load - kept > negligible ? (meanGrain * load - keptGrain * kept) / (load - kept) : meanGrain;

    /// <summary>
    /// Downstream fining (Sternberg 1875): grain size falls exponentially with distance, d = d0 exp(-a x), from abrasion and selective deposition.
    /// </summary>
    /// <param name="sourceGrainSize">d0: grain size at the source.</param>
    /// <param name="distance">x: distance downstream (m).</param>
    /// <param name="finingCoefficient">a: fining per metre (calibration).</param>
    public static double DownstreamFining(double sourceGrainSize, double distance, double finingCoefficient) =>
        sourceGrainSize * Math.Exp(-finingCoefficient * distance);

    /// <summary>
    /// The size of the gravel in a river from all the land upstream: the mean size of what each piece of land supplied, worn on its way down
    /// (<see cref="DownstreamFining"/>) and weighed by the gravel left of it, whose volume wears as the cube of its size. Land close by counts most,
    /// so a river's bed mirrors the hillsides near it, and it fines only where the hills beside it give finer stone or none (Sklar and others 2006,
    /// Water Resources Research 42, W06D18: the abstract, conclusions and parts of the theory read). Wear to silt only; no selective deposition.
    /// </summary>
    /// <param name="land">Each piece of land: the size of the stone it supplies, how much it supplies (relative), and how far upstream it lies (m).</param>
    /// <param name="finingCoefficient">a: loss of size per metre.</param>
    public static double RiverGravel(System.Collections.Generic.IEnumerable<(double size, double supply, double distance)> land, double finingCoefficient)
    {
        double sum = 0, left = 0;
        foreach ((double size, double supply, double distance) in land)
        {
            double worn = DownstreamFining(1, distance, finingCoefficient), volume = supply * worn * worn * worn;
            sum += volume * size * worn;
            left += volume;
        }
        return left <= 0 ? 0 : sum / left;
    }

    /// <summary>
    /// Grain of the sediment a hillslope supplies: coarser on steep slopes and from hard rock. lerp(0.2, 1, slope / coarseSlope)
    /// x lerp(0.7, 1, rockStrength), clamped 0..1.
    /// </summary>
    /// <param name="slope">Local slope (m / m).</param>
    /// <param name="coarseSlope">Slope giving the coarsest supply (0.15).</param>
    /// <param name="rockStrength">Rock strength 0..1.</param>
    /// <param name="minCoarseSlope">Floor on <paramref name="coarseSlope"/> in the divisor (1e-9 by default; the game passes 1e-4).</param>
    public static double SupplyGrain(double slope, double coarseSlope, double rockStrength, double minCoarseSlope = 1e-9) =>
        PrincipleMath.Clamp01(PrincipleMath.Lerp(0.2, 1, PrincipleMath.Clamp01(slope / Math.Max(coarseSlope, minCoarseSlope)))
            * PrincipleMath.Lerp(0.7, 1, rockStrength));

    /// <summary>
    /// Float twin of <see cref="SupplyGrain"/> for the terrain core: the same law in float, with 0.2 and 0.7 rounded to float and
    /// each step rounded as the sediment budget always did. The double law rounds once at the end and differs in the last digit
    /// for about a quarter of inputs, which would change the grain carried down every river (#262).
    /// </summary>
    /// <param name="slope">Local slope (m / m).</param>
    /// <param name="coarseSlope">Slope giving the coarsest supply (0.15).</param>
    /// <param name="rockStrength">Rock strength 0..1 (clamped to 0..1, as Unity's Mathf.Lerp did).</param>
    /// <param name="minCoarseSlope">Floor on <paramref name="coarseSlope"/> in the divisor (the game passes 1e-4).</param>
    /// <remarks>The floor is taken as <c>coarseSlope &gt; floor ? coarseSlope : floor</c>, Unity's Mathf.Max comparison.</remarks>
    public static float SupplyGrainFloat(float slope, float coarseSlope, float rockStrength, float minCoarseSlope = 1e-9f) =>
        PrincipleMath.Clamp01Float(PrincipleMath.LerpClampedFloat(0.2f, 1f, slope / (coarseSlope > minCoarseSlope ? coarseSlope : minCoarseSlope))
            * PrincipleMath.LerpClampedFloat(0.7f, 1f, rockStrength));

    /// <summary>
    /// Mean bed shear stress of a steady uniform flow, the depth-slope product tau = rho g d S (Chow 1959, Open-Channel
    /// Hydraulics, section 8-1; the hydraulic radius taken as the depth, as for a wide channel).
    /// </summary>
    /// <param name="depth">d: flow depth (m).</param>
    /// <param name="slope">S: energy slope, taken as the reach slope (m / m); a negative slope counts as 0.</param>
    /// <returns>tau (Pa).</returns>
    public static double BedShearStress(double depth, double slope) =>
        PhysicalConstants.WaterDensity * PhysicalConstants.Gravity * Math.Max(depth, 0) * Math.Max(slope, 0);

    /// <summary>
    /// Threshold of motion as a factor on a transport or erosion rate, the excess-shear form: 1 - tau_c / tau above the threshold,
    /// 0 at or below it. A rate written k omega (stream power) times this factor is k omega (tau - tau_c) / tau, the excess
    /// stream power omega - omega_c with omega_c = omega tau_c / tau (Bagnold 1980; Meyer-Peter and Mueller 1948 for the
    /// excess-shear form). It is 0 for every stress up to tau_c and rises continuously from 0 above it, to 1 for a stress far
    /// above the threshold. A critical stress of 0 or less means no threshold: the factor is 1 (the rate as it was). A stress
    /// that is not a number (NaN depth or slope) moves nothing: the factor is 0.
    /// </summary>
    /// <param name="stress">tau: bed shear stress (Pa), <see cref="BedShearStress"/>.</param>
    /// <param name="criticalStress">tau_c: critical stress of the grain (Pa), <see cref="BankStress.ShieldsCriticalStress"/>.</param>
    public static double ExcessShearFactor(double stress, double criticalStress) =>
        criticalStress <= 0 ? 1 : stress > criticalStress ? 1 - criticalStress / stress : 0;

    /// <summary>
    /// Float twin of <see cref="ExcessShearFactor"/> for the terrain core: the same law with the division and subtraction in float, as
    /// the sediment walk computes in float (#262). Keep the two in step: a change to one is a change to both.
    /// </summary>
    /// <param name="stress">tau (Pa).</param>
    /// <param name="criticalStress">tau_c (Pa).</param>
    public static float ExcessShearFactorFloat(float stress, float criticalStress) =>
        criticalStress <= 0f ? 1f : stress > criticalStress ? 1f - criticalStress / stress : 0f;

    /// <summary>
    /// Bed shear stress of a flow running at a different mean speed over the same bed: tau = rho Cf u^2 (the quadratic drag law,
    /// Chow 1959, section 8-1), so with the same drag coefficient the stress scales with the speed squared, tau x r^2 for a
    /// speed ratio r. Used for the two sides of a channel below a junction, whose water runs slower and faster than the mean.
    /// </summary>
    /// <param name="stress">tau: bed shear stress at the reference speed (Pa).</param>
    /// <param name="speedRatio">r: the side's speed over the reference speed (a negative ratio counts as 0).</param>
    public static double StressAtSpeedRatio(double stress, double speedRatio)
    {
        double r = Math.Max(speedRatio, 0);
        return stress * r * r;
    }

    /// <summary>
    /// Flood stage of a channel: how high above its bankfull water surface a flood stands, as a multiple of the channel's own
    /// bankfull depth. Rosgen (1994, Catena 22, 169-199) defines the flood-prone area as the ground below twice the maximum bankfull
    /// depth measured from the thalweg, about the 50-year flood: one bankfull depth above the bankfull surface. A big river floods
    /// metres above its banks, a rivulet a hand's breadth.
    /// </summary>
    /// <param name="bankfullDepth">d: the channel's bankfull depth (m).</param>
    /// <param name="depthsAboveBankfull">Flood stage above the bankfull surface in bankfull depths (1 for Rosgen's flood-prone area).</param>
    /// <returns>Height of the flood surface above the bankfull water surface (m).</returns>
    public static double FloodStage(double bankfullDepth, double depthsAboveBankfull) =>
        depthsAboveBankfull * Math.Max(bankfullDepth, 0);
}

/// <summary>
/// Sediment budget and accommodation (P28; Exner 1925). Sediment is conserved: the bed rises where more arrives than leaves,
/// dz/dt = -(1 / (1 - porosity)) dQs/dx. Supply (bed, bank and impact erosion) equals deposits plus what leaves the map. A
/// deposit can only fill the room under the water level (accommodation), so standing water fills until its level is reached.
/// </summary>
internal static class SedimentBudget
{
    /// <summary>
    /// Exner's equation: rate of bed rise from the change of load along the flow, dz/dt = -(1 / (1 - p)) dQs/dx.
    /// </summary>
    /// <param name="loadChangeAlongFlow">dQs/dx: change of sediment flux per unit length along the flow; negative where the flux falls downstream, which raises the bed.</param>
    /// <param name="porosity">p: pore fraction of the deposit (about 0.4).</param>
    public static double ExnerBedRise(double loadChangeAlongFlow, double porosity) =>
        -loadChangeAlongFlow / (1 - porosity);

    /// <summary>
    /// Thickness of a deposit from its volume: volume x kappa, where kappa is one map-scale conversion held for the whole map.
    /// </summary>
    /// <param name="volume">Volume (model units) deposited on the cell.</param>
    /// <param name="kappa">Metres of deposit per unit of volume (set once per map).</param>
    public static double Thickness(double volume, double kappa) => volume * kappa;

    /// <summary>Seconds in a Julian year (365.25 days).</summary>
    public const double SecondsPerYear = 365.25 * 24 * 3600;

    /// <summary>
    /// Kappa in real units: the metres of deposit one unit of the sediment budget makes on one cell, the same on every map. The
    /// budget's units are capacity units, k x q x S, with q the model's discharge (about <paramref name="dischargePerCubicMetre"/>
    /// times the discharge in m^3/s). Bagnold's (1966, USGS Professional Paper 422-I) transport law gives the volume of solids a
    /// stream power carries: the immersed weight rate i = e omega, with omega = rho g Q S per metre of stream, so the volume rate is
    /// Q_s = e Q S / R (m^3/s), R = rho_s / rho - 1. One budget unit is k M Q S, so it is Q_s = e / (R k M) m^3/s. Over the time the
    /// rate runs, T x (share of the time it runs), and laid at porosity p on a cell of area A, its thickness is
    /// kappa = e x share x T / (R k M (1 - p) A).
    /// </summary>
    /// <param name="efficiency">e: Bagnold's transport efficiency (dimensionless).</param>
    /// <param name="activeShare">Share of the accumulation time the budget's rate is sustained (intermittency; calibration).</param>
    /// <param name="years">T: accumulation time (years).</param>
    /// <param name="capacityPerPower">k: the budget's units per unit of model stream power (q S).</param>
    /// <param name="dischargePerCubicMetre">M: model discharge units per m^3/s.</param>
    /// <param name="porosity">p: pore fraction of the deposit.</param>
    /// <param name="cellArea">A: area of one map cell (m^2).</param>
    /// <returns>Metres of deposit per budget unit on one cell.</returns>
    public static double MetresPerBudgetUnit(double efficiency, double activeShare, double years, double capacityPerPower,
        double dischargePerCubicMetre, double porosity, double cellArea)
    {
        double r = PhysicalConstants.SedimentDensity / PhysicalConstants.WaterDensity - 1;
        return efficiency * activeShare * years * SecondsPerYear / (r * capacityPerPower * dischargePerCubicMetre * (1 - porosity) * cellArea);
    }

    /// <summary>
    /// Room left to fill under a water level: max(0, level - bed - (depth + tolerance)). A deposit cannot rise above the water surface.
    /// </summary>
    /// <param name="level">L: water level (m).</param>
    /// <param name="bedHeight">Height of the bed (m).</param>
    /// <param name="minDepth">Water depth kept over the bed (m).</param>
    /// <param name="tolerance">Tolerance below which no room is counted (m).</param>
    public static double Room(double level, double bedHeight, double minDepth, double tolerance) =>
        Math.Max(0, level - bedHeight - (minDepth + tolerance));

    /// <summary>
    /// Float twin of <see cref="Room"/> for the terrain core: level - bed - (minDepth + tolerance) with each step rounded to float, as
    /// the standing-water room always was, and the floor taken as <c>0 &gt; d ? 0 : d</c>, Unity's Mathf.Max comparison. The double law
    /// rounds once instead of three times and differs in the last digit for some inputs (#262). Keep this twin and <see cref="Room"/>
    /// in step: a change to one is a change to both.
    /// </summary>
    /// <param name="level">L: water level (m).</param>
    /// <param name="bedHeight">Height of the bed (m).</param>
    /// <param name="minDepth">Water depth kept over the bed (m).</param>
    /// <param name="tolerance">Tolerance below which no room is counted (m).</param>
    public static float RoomFloat(float level, float bedHeight, float minDepth, float tolerance)
    {
        float d = level - bedHeight - (minDepth + tolerance);
        return 0f > d ? 0f : d;
    }

    /// <summary>
    /// A graded bed never rises downstream (Mackin 1948, the graded river): the most a channel cell's water surface may rise is up to
    /// the lowest raised surface among the cells whose water runs into it, so a deposit cannot stand higher than the bed upstream of
    /// it and dam it into a lake (#217). max(0, lowestDonorTop - surface), in single precision (heights are compared, #262).
    /// </summary>
    /// <param name="lowestDonorTop">The lowest water surface, after its own rise, of the cells running into this one (m).</param>
    /// <param name="surface">This cell's water surface before it rises (m).</param>
    public static float GradedRiseFloat(float lowestDonorTop, float surface)
    {
        float d = lowestDonorTop - surface;
        return 0f > d ? 0f : d;
    }

    /// <summary>Rise of the bed in a step: the smaller of the share of the alluvium that settles and the room available.</summary>
    /// <param name="alluvium">Thickness of deposit supplied (m).</param>
    /// <param name="aggradationShare">Share of the supplied deposit that raises the bed in one pass.</param>
    /// <param name="room">Room from <see cref="Room"/> (m).</param>
    public static double Aggradation(double alluvium, double aggradationShare, double room) =>
        Math.Min(aggradationShare * alluvium, room);

    /// <summary>
    /// Level of a lake or sea basin: the lower of the spill level (the lowest rim) and the balance level (where rain and runoff
    /// in equal evaporation and seepage out), L = min(spill, balance).
    /// </summary>
    /// <param name="spillLevel">Height of the lowest rim of the basin (m).</param>
    /// <param name="balanceLevel">Level at which inflow equals losses (m).</param>
    public static double StandingLevel(double spillLevel, double balanceLevel) => Math.Min(spillLevel, balanceLevel);

    /// <summary>
    /// Mass-balance residual: supplied - (kept + delivered + sink fill + lost). Zero when the budget closes.
    /// </summary>
    /// <param name="supplied">Eroded plus sediment yield from upstream.</param>
    /// <param name="kept">Deposited on land.</param>
    /// <param name="delivered">Left the map at an exit.</param>
    /// <param name="sinkFill">Deposited in lakes and the sea.</param>
    /// <param name="lost">Washload that never settles on the map.</param>
    public static double ClosureResidual(double supplied, double kept, double delivered, double sinkFill, double lost) =>
        supplied - (kept + delivered + sinkFill + lost);
}

/// <summary>
/// Base level and sea-level history (P1). Rivers cut down toward base level, the sea. Sea level was about 120 m lower at the last
/// glacial maximum and rose to today's level by about 7,000 years ago, so valleys cut to the lowstand were drowned into
/// estuaries, which deltas have filled since (a stillstand).
/// </summary>
internal static class BaseLevelHistory
{
    /// <summary>
    /// Sea level at a point in the run: at the lowstand until the rise starts, then linear to today's level.
    /// </summary>
    /// <param name="runProgress">Progress through the erosion run, 0 (start) to 1 (end, today).</param>
    /// <param name="lowstandDepth">How far below today's level the sea stood at the lowstand (m).</param>
    /// <param name="lowstandShare">Share of the run spent at the lowstand.</param>
    /// <param name="riseShare">Share of the run over which the sea rises (ends the run unless a stillstand follows).</param>
    /// <returns>Sea level relative to today's (0 now, negative when lower).</returns>
    public static double SeaLevel(double runProgress, double lowstandDepth, double lowstandShare, double riseShare)
    {
        if (runProgress <= lowstandShare) return -lowstandDepth;
        double t = PrincipleMath.InverseLerp(lowstandShare, lowstandShare + riseShare, runProgress);
        return -lowstandDepth * (1 - t);
    }

    /// <summary>
    /// Depth of the sea floor below the shore for a simple shelf profile: a gentle shelf out to its edge, then a steeper slope.
    /// </summary>
    /// <param name="distanceOffshore">Distance from the shore (cells).</param>
    /// <param name="shelfWidth">Width of the shelf (cells); wide on flat coasts, narrow on mountainous ones.</param>
    /// <param name="shelfDepth">Depth at the shelf edge (m).</param>
    /// <param name="slopeGradient">Grade of the continental slope beyond the edge.</param>
    /// <param name="maxDepth">Deepest water drawn (m).</param>
    public static double SeaFloorDepth(double distanceOffshore, double shelfWidth, double shelfDepth, double slopeGradient,
        double maxDepth)
    {
        double d = distanceOffshore <= shelfWidth
            ? shelfDepth * distanceOffshore / Math.Max(shelfWidth, 1e-9)
            : shelfDepth + slopeGradient * (distanceOffshore - shelfWidth);
        return Math.Min(maxDepth, d);
    }

    /// <summary>
    /// Float twin of <see cref="SeaFloorDepth"/> for the terrain core: the same profile with the old float arithmetic of the sea
    /// floor (shelfDepth x distance / shelfWidth on the shelf, shelfDepth + slopeGradient x (distance - shelfWidth) beyond it), each
    /// step rounded to float, and the cap taken as <c>maxDepth &lt; d ? maxDepth : d</c>, Unity's Mathf.Min comparison. The double
    /// law differs in the last digit for some inputs (#262). Keep this twin and <see cref="SeaFloorDepth"/> in step: a change to one
    /// is a change to both. Unlike the double law it has no shelf-width guard; the caller must pass a shelf width above 0.
    /// </summary>
    /// <param name="distanceOffshore">Distance from the shore (cells).</param>
    /// <param name="shelfWidth">Width of the shelf (cells); the caller floors it (the sea floor passes at least 1).</param>
    /// <param name="shelfDepth">Depth at the shelf edge (m).</param>
    /// <param name="slopeGradient">Grade of the continental slope beyond the edge.</param>
    /// <param name="maxDepth">Deepest water drawn (m).</param>
    public static float SeaFloorDepthFloat(float distanceOffshore, float shelfWidth, float shelfDepth, float slopeGradient,
        float maxDepth)
    {
        float d = distanceOffshore <= shelfWidth
            ? shelfDepth * distanceOffshore / shelfWidth
            : shelfDepth + slopeGradient * (distanceOffshore - shelfWidth);
        return maxDepth < d ? maxDepth : d;
    }
}

/// <summary>
/// River mouths, waves, tides and shores (P10; Nienhuis et al. 2020, Edmonds and Slingerland 2007, Pelnard-Considere 1956,
/// Bruun 1954; SHORE-RULE.md). A river brings sediment to its mouth; waves carry part away along the shore, tides flush the
/// channels, and the balance decides whether a delta, a wave-built coast or a tidal flat forms. Exposed shores are swept
/// coarse, sheltered shores collect mud.
/// </summary>
internal static class MouthAndShore
{
    /// <summary>
    /// Sediment kept at a mouth after waves remove a share: Q_r = Q_s (1 - exp(-Q_s / Q_w)).
    /// </summary>
    /// <param name="riverLoad">Q_s: sediment arriving at the mouth.</param>
    /// <param name="waveCapacity">Q_w: sediment waves can carry away from the mouth (see <see cref="WaveCapacity"/>).</param>
    public static double RetainedLoad(double riverLoad, double waveCapacity) =>
        waveCapacity <= 0 ? riverLoad : riverLoad * (1 - Math.Exp(-riverLoad / waveCapacity));

    /// <summary>Wave transport capacity at a mouth: k x wave energy x front width.</summary>
    /// <param name="capacityPerWidth">k: sediment waves move per unit width at full energy (calibration).</param>
    /// <param name="waveEnergy">E: wave energy 0..1 (exposure of the mouth).</param>
    /// <param name="frontWidth">W_f: width of the delta front (at least the mouth width).</param>
    public static double WaveCapacity(double capacityPerWidth, double waveEnergy, double frontWidth) =>
        capacityPerWidth * waveEnergy * frontWidth;

    /// <summary>River-to-wave flux ratio R = Q_s / Q_w: below 1 no delta, 1 to 3 wave influenced, above 3 river dominated.</summary>
    /// <param name="riverLoad">Q_s.</param>
    /// <param name="waveCapacity">Q_w.</param>
    public static double RegimeRatio(double riverLoad, double waveCapacity) =>
        waveCapacity <= 0 ? double.PositiveInfinity : riverLoad / waveCapacity;

    /// <summary>
    /// Whether a mouth bar forms: the jet slows over a few widths and drops its load where the basin is shallower than a multiple
    /// of the channel depth.
    /// </summary>
    /// <param name="basinDepth">Depth of the water beyond the mouth (m).</param>
    /// <param name="channelDepth">Depth of the channel (m).</param>
    /// <param name="barDepthRatio">rho: ratio of basin depth to channel depth below which a bar forms (1 to 1.5).</param>
    public static bool MouthBarForms(double basinDepth, double channelDepth, double barDepthRatio) =>
        basinDepth < barDepthRatio * channelDepth;

    /// <summary>
    /// Depth of water left over a river-mouth bar when the bar stops building basinward (stagnates): h = 0.4 h0, h0 the depth of the
    /// channel at its mouth. Below it the water pressure on the bar's upstream face forces the flow round the bar instead of over it;
    /// the flow over the crest slows, the bar aggrades in place (runaway aggradation, the start of an island) and the channel splits
    /// round it. Edmonds and Slingerland (2007), Mechanics of river mouth bar formation, J. Geophys. Res. 112, F02034, section 5.4 and
    /// paragraph 59: 75% of the modelled bars stagnate at h/h0 below 0.40.
    /// </summary>
    /// <param name="inletDepth">h0: depth of the channel at its mouth (m).</param>
    public static double BarStagnationDepth(double inletDepth) => BarStagnationDepthRatio * inletDepth;

    /// <summary><see cref="BarStagnationDepth"/> in single precision, for levels that heights are compared with (issue #262).</summary>
    public static float BarStagnationDepthFloat(float inletDepth) => (float)BarStagnationDepthRatio * inletDepth;

    /// <summary>h/h0 at which a river-mouth bar stagnates (Edmonds and Slingerland 2007, see <see cref="BarStagnationDepth"/>).</summary>
    public const double BarStagnationDepthRatio = 0.4;

    /// <summary>
    /// How far a delta front advances (progradation): sediment that finds no room on the delta's top (already at the bar's stall depth)
    /// is carried across it and laid down the front's slope (the clinoform) into the deeper water ahead. Conservation of sediment (the
    /// Exner equation integrated over the front) gives the advance dx = V / (W (h_ahead - h_top)): the volume V spread over the front's
    /// width W and the water it has to fill, from the depth ahead h_ahead up to the depth left over the top h_top. Deep water slows
    /// the front, shallow water lets it run. Swenson, Voller, Paola, Parker and Marr (2000), Fluvio-deltaic sedimentation: a generalized
    /// Stefan problem, Eur. J. Appl. Math. 11, 433-452 (the shoreline/front as a moving boundary fixed by mass balance).
    /// </summary>
    /// <param name="volume">V: sediment carried past the delta top (m^3, or metres of floor summed over cells with W in cells).</param>
    /// <param name="frontWidth">W: width of the front (same length unit as the advance).</param>
    /// <param name="depthAhead">h_ahead: water depth in front of the delta (m, positive).</param>
    /// <param name="depthOverTop">h_top: water depth left over the delta top (m, positive; the bar's stall depth).</param>
    /// <returns>The advance, in the unit of the front's width; 0 where the water ahead is no deeper than over the top (nothing to fill).</returns>
    public static double FrontAdvance(double volume, double frontWidth, double depthAhead, double depthOverTop)
    {
        double fill = frontWidth * (depthAhead - depthOverTop);
        return volume > 0.0 && fill > 0.0 ? volume / fill : 0.0;
    }

    /// <summary>
    /// Wave energy reaching a shore: exposure x exp(-shelfWidth / damping). A wide shelf takes the energy out of waves before they land.
    /// </summary>
    /// <param name="exposure">Share of directions that open to the sea out to the fetch (0..1).</param>
    /// <param name="shelfWidth">Width of the shelf (cells).</param>
    /// <param name="shelfDamping">Shelf width over which wave energy falls to 1/e.</param>
    public static double WaveEnergy(double exposure, double shelfWidth, double shelfDamping) =>
        exposure * Math.Exp(-shelfWidth / Math.Max(shelfDamping, 1e-9));

    /// <summary>
    /// Sediment volume alongshore after the waves spread it: each source spreads exponentially, V(s) = sum S(s') exp(-|s - s'| /
    /// lambda) / (2 lambda), the Pelnard-Considere diffusion kernel. This gives one source's share at one point.
    /// </summary>
    /// <param name="sourceAmount">S(s'): sediment supplied at the other point of the shore.</param>
    /// <param name="alongshoreDistance">|s - s'|: distance along the shore between the two points (cells).</param>
    /// <param name="spreadLength">lambda: reach of alongshore transport (longshore reach x wave energy).</param>
    public static double AlongshoreSpread(double sourceAmount, double alongshoreDistance, double spreadLength) =>
        sourceAmount * Math.Exp(-alongshoreDistance / Math.Max(spreadLength, 1e-9)) / (2 * Math.Max(spreadLength, 1e-9));

    /// <summary>
    /// Smallest grain the waves leave on a shore: grains finer than grainThreshold x E are winnowed away, so strong waves leave
    /// shingle and weak waves let mud settle.
    /// </summary>
    /// <param name="grainThreshold">Calibration: grain index left per unit wave energy.</param>
    /// <param name="waveEnergy">E: wave energy 0..1.</param>
    public static double MinRetainedGrain(double grainThreshold, double waveEnergy) => grainThreshold * waveEnergy;

    /// <summary>
    /// Width of a beach from the sand volume: V / (closureDepth + berm height), the Bruun profile, capped.
    /// </summary>
    /// <param name="volumePerLength">V(s): sand per unit of shore length.</param>
    /// <param name="closureDepth">Depth at which waves stop moving sand (m).</param>
    /// <param name="bermHeight">Height of the beach above sea level (m).</param>
    /// <param name="maxWidth">Widest beach drawn (cells).</param>
    public static double BeachWidth(double volumePerLength, double closureDepth, double bermHeight, double maxWidth) =>
        Math.Min(maxWidth, volumePerLength / Math.Max(closureDepth + bermHeight, 1e-9));

    /// <summary>Sediment from a cliff: cliffSupply x wave energy x (1 - rock strength) x relief above the berm.</summary>
    /// <param name="cliffSupply">Calibration: sediment per unit of eroded cliff.</param>
    /// <param name="waveEnergy">E at the cliff foot.</param>
    /// <param name="rockStrength">Rock strength 0..1.</param>
    /// <param name="reliefAboveBerm">Height of the cliff above the beach berm (m).</param>
    public static double CliffSupply(double cliffSupply, double waveEnergy, double rockStrength, double reliefAboveBerm) =>
        cliffSupply * waveEnergy * (1 - rockStrength) * reliefAboveBerm;

    /// <summary>
    /// Equilibrium tidal range: a base range scaled by cos^2(latitude) (the tide-raising force is largest at the equator) and
    /// by how the coast amplifies it (wide shelves and funnel-shaped bays raise it).
    /// </summary>
    /// <param name="baseRange">Tidal range at the equator on an open coast (m).</param>
    /// <param name="latitudeDegrees">Latitude of the coast (degrees).</param>
    /// <param name="amplification">Coastal amplification factor, clamped by the caller.</param>
    public static double TidalRange(double baseRange, double latitudeDegrees, double amplification)
    {
        double c = Math.Cos(latitudeDegrees * Math.PI / 180.0);
        return baseRange * c * c * amplification;
    }

    /// <summary>
    /// Whether ground is in the intertidal band: within half the tidal range of sea level (flooded at high tide, bare at low).
    /// </summary>
    /// <param name="heightAboveSea">Height of the ground above mean sea level (m, negative below).</param>
    /// <param name="tidalRange">Tidal range (m).</param>
    public static bool IsIntertidal(double heightAboveSea, double tidalRange) =>
        Math.Abs(heightAboveSea) <= tidalRange / 2;
}

/// <summary>
/// Waterfalls and knickpoint retreat (called "P24" in WATERFALLS.md, not yet in the catalogue; Crosby and Whipple 2006,
/// Veronese 1937). A step in a river bed retreats upstream at a rate that grows with the water it carries, C = K A^m, so a fall
/// lasts only where the retreat distance is less than the length of the rock tread above it. Water plunging over a fall
/// scours a pool whose depth grows with fall height and discharge, limited by the strength of the rock.
/// </summary>
internal static class KnickpointAndPlunge
{
    /// <summary>
    /// Retreat rate of a fall: C = K A^m (m about 0.5), K falling as rock strength rises.
    /// </summary>
    /// <param name="erodibility">K of the cap rock.</param>
    /// <param name="drainageArea">A: area or discharge draining over the fall.</param>
    /// <param name="areaExponent">m.</param>
    public static double RetreatRate(double erodibility, double drainageArea, double areaExponent) =>
        erodibility * Math.Pow(Math.Max(drainageArea, 0), areaExponent);

    /// <summary>Distance a fall retreats over a time: R = C x T.</summary>
    /// <param name="retreatRate">C from <see cref="RetreatRate"/>.</param>
    /// <param name="time">T: time (model units).</param>
    public static double RetreatDistance(double retreatRate, double time) => retreatRate * time;

    /// <summary>A fall survives while its retreat distance is less than the tread length that remains above it.</summary>
    /// <param name="retreatDistance">R from <see cref="RetreatDistance"/>.</param>
    /// <param name="treadLength">Length of the hard bed above the fall (m).</param>
    public static bool FallSurvives(double retreatDistance, double treadLength) => retreatDistance < treadLength;

    /// <summary>Speed of water at the foot of a free fall of height H: u = sqrt(2 g H).</summary>
    /// <param name="fallHeight">H: height of the fall (m).</param>
    public static double ImpactSpeed(double fallHeight) => Math.Sqrt(2 * PhysicalConstants.Gravity * Math.Max(fallHeight, 0));

    /// <summary>
    /// Depth of the plunge pool at a fall (Veronese 1937): ds = 1.9 H^0.225 q^0.54, with q the discharge per metre of width.
    /// </summary>
    /// <param name="fallHeight">H: height of the fall (m).</param>
    /// <param name="dischargePerWidth">q: discharge per unit width (m^2 / s).</param>
    public static double PlungePoolDepth(double fallHeight, double dischargePerWidth) =>
        1.9 * Math.Pow(Math.Max(fallHeight, 0), 0.225) * Math.Pow(Math.Max(dischargePerWidth, 0), 0.54);
}

// =====================================================================================================================
//  C. WATER BALANCE, CLIMATE AND LIGHT
// =====================================================================================================================

/// <summary>
/// What makes soil fertile (issue 447; owner 2026-12-30). Organic matter settles where decay takes what plants supply (Jenny 1941;
/// Olson 1963); warmth, water and air set the pace of decay (RothC, Coleman and Jenkinson 1996; CENTURY, Parton and others 1987); fine
/// grains protect it (Hassink 1997). No single published law joins them: the joining is this mod's own.
/// </summary>
internal static class SoilFertility
{
    /// <summary>Yearly plant growth (g dry matter / m2) from climate, the scarcer of warmth and rain (Miami model, Lieth 1975).</summary>
    /// <param name="temperature">T: mean yearly temperature (degrees C).</param>
    /// <param name="rainfall">P: yearly rain (mm).</param>
    public static double PlantGrowth(double temperature, double rainfall) =>
        Math.Min(3000 / (1 + Math.Exp(1.315 - 0.119 * temperature)), 3000 * (1 - Math.Exp(-0.000664 * rainfall)));

    /// <summary>Carbon the plants give the soil in a year (t / ha): 0.47 of their dry matter is carbon (IPCC 2006).</summary>
    public static double CarbonInput(double plantGrowth) => 0.47 * plantGrowth / 100;

    /// <summary>
    /// Pace of decay against a standard field: warmth x water x air x cover. Warmth 47.91 / (1 + e^(106.06 / (T + 18.27))) and 0.6 for
    /// ground under plants are RothC's; water 1 / (1 + 30 e^(-8.5 AI)) and the slowing to 0.3 without air are CENTURY's. That
    /// groundwater wets the soil and shuts out the air in proportion to its closeness is this mod's own step.
    /// </summary>
    /// <param name="temperature">T: mean yearly temperature (degrees C).</param>
    /// <param name="aridityIndex">AI: yearly rain over potential evaporation.</param>
    /// <param name="wetness">Closeness of the groundwater, 0..1.</param>
    public static double DecayFactor(double temperature, double aridityIndex, double wetness)
    {
        double w = PrincipleMath.Clamp01(wetness);
        double warmth = temperature <= -18.27 ? 0 : 47.91 / (1 + Math.Exp(106.06 / (temperature + 18.27)));
        double water = Math.Max(1 / (1 + 30 * Math.Exp(-8.5 * aridityIndex)), w);
        return 0.6 * warmth * water * (1 - 0.7 * w);
    }

    /// <summary>
    /// Organic carbon (% of the top 23 cm) where decay takes what comes in: RothC's stores, each its inflow over its own rate of decay
    /// (10, 0.3, 0.66 and 0.02 a year), summed, in soil of 1.3 t / m3. Clay keeps more of what decays.
    /// </summary>
    /// <param name="carbonInput">Carbon in (t / ha a year).</param>
    /// <param name="decayFactor">Pace of decay, from <see cref="DecayFactor"/>.</param>
    /// <param name="clayPercent">Clay (% of the grains).</param>
    /// <param name="easilyRottedShare">Share of the plant matter that rots easily (0.2 wood, 0.4 grass).</param>
    public static double SettledCarbon(double carbonInput, double decayFactor, double clayPercent, double easilyRottedShare)
    {
        double breathedPerKept = 1.67 * (1.85 + 1.60 * Math.Exp(-0.0786 * clayPercent));
        double years = easilyRottedShare / 10 + (1 - easilyRottedShare) / 0.3 + (0.46 / 0.66 + 0.54 / 0.02) / breathedPerKept;
        return carbonInput / Math.Max(decayFactor, 1e-9) * years / (23 * 1.3);
    }

    /// <summary>
    /// Most organic carbon (% of the soil) its fine grains hold: (4.09 + 0.37 F) g / kg on grains under 0.02 mm (Hassink 1997), which is
    /// 0.85 of the whole; F = 0.3171 S^1.1647 of silt and clay together (Wenzel and others 2022). 2% takes S = 57%.
    /// </summary>
    /// <param name="siltAndClayPercent">S: silt and clay (% of the grains).</param>
    public static double CarbonHeldByFines(double siltAndClayPercent) =>
        (4.09 + 0.37 * 0.3171 * Math.Pow(Math.Max(siltAndClayPercent, 0), 1.1647)) / 0.85 / 10;

    /// <summary>
    /// Share of the water plants could use that they get: rain meets B of the demand (<see cref="WaterBalance.DemandMetByRain"/>) and
    /// groundwater, by its closeness, that share of the rest: 1 - (1 - B)(1 - wetness).
    /// </summary>
    public static double WaterMet(double aridityIndex, double wetness) =>
        1 - (1 - WaterBalance.DemandMetByRain(aridityIndex)) * (1 - PrincipleMath.Clamp01(wetness));
}

/// <summary>
/// Site water balance (P25; Budyko 1974, UNEP 1997). Whether ground is wet or dry depends on the balance between the rain that
/// falls and the water the sun could evaporate (potential evapotranspiration, PET), the aridity index AI = P / PET. Rain that
/// does not soak in runs off and feeds rivers and lakes; a lake grows until its evaporation matches what flows in. The same
/// evaporation is used for lakes and soils.
/// </summary>
internal static class WaterBalance
{
    /// <summary>
    /// Share of the evaporative demand the rain can meet over the years (Fu's 1981 form of Budyko's curve): B = 1 + AI - (1 + AI^w)^(1/w).
    /// Nearly AI on dry land, where all rain evaporates; toward 1 on wet land, where the demand is the limit.
    /// </summary>
    /// <param name="aridityIndex">AI: yearly rain over potential evaporation.</param>
    /// <param name="w">Fu's parameter (2.6).</param>
    public static double DemandMetByRain(double aridityIndex, double w = 2.6) =>
        1 + aridityIndex - Math.Pow(1 + Math.Pow(Math.Max(aridityIndex, 0), w), 1 / w);

    /// <summary>
    /// Open-water evaporation: max(floor, base + perKelvin T) mm per year, a linear stand-in for Thornthwaite and Penman.
    /// </summary>
    /// <param name="meanTemperature">T: mean annual temperature (degrees C).</param>
    /// <param name="floorMm">Smallest yearly evaporation (150 mm).</param>
    /// <param name="baseMm">Evaporation at 0 degrees C (400 mm).</param>
    /// <param name="perKelvinMm">Extra evaporation per degree (60 mm).</param>
    public static double Evaporation(double meanTemperature, double floorMm = 150, double baseMm = 400, double perKelvinMm = 60) =>
        Math.Max(floorMm, baseMm + perKelvinMm * meanTemperature);

    /// <summary>Single-precision <see cref="Evaporation"/>, for the water-balance arithmetic that runs in float (issue #262).</summary>
    public static float EvaporationFloat(float meanTemperature, float floorMm = 150f, float baseMm = 400f, float perKelvinMm = 60f) =>
        Math.Max(floorMm, baseMm + perKelvinMm * meanTemperature);

    /// <summary>Aridity index AI = P / PET: above 1 rain exceeds the evaporative demand (humid), below 1 it falls short (dry).</summary>
    /// <param name="rainfall">P: yearly rainfall (mm).</param>
    /// <param name="evaporation">PET: yearly potential evaporation (mm).</param>
    public static double AridityIndex(double rainfall, double evaporation) => rainfall / Math.Max(evaporation, 1e-9);

    /// <summary>Single-precision <see cref="AridityIndex"/> (issue #262).</summary>
    public static float AridityIndexFloat(float rainfall, float evaporation) => rainfall / Math.Max(evaporation, 1e-9f);

    /// <summary>
    /// Moisture rain alone keeps in freely drained ground: m0 = mMax AI / (AI + AIhalf), a saturating curve of the aridity index.
    /// </summary>
    /// <param name="aridityIndex">AI from <see cref="AridityIndex"/>.</param>
    /// <param name="maxMoisture">mMax: moisture a very wet climate gives free-draining ground (0.5).</param>
    /// <param name="halfAridity">AI_half: aridity index at which moisture is half the maximum (0.5).</param>
    public static double ClimateMoisture(double aridityIndex, double maxMoisture, double halfAridity) =>
        maxMoisture * aridityIndex / (aridityIndex + halfAridity);

    /// <summary>Single-precision <see cref="ClimateMoisture"/> (issue #262).</summary>
    public static float ClimateMoistureFloat(float aridityIndex, float maxMoisture, float halfAridity) =>
        maxMoisture * aridityIndex / (aridityIndex + halfAridity);

    /// <summary>
    /// Combined moisture of independent sources: 1 - (1 - m0)(1 - wetness)(1 - proximity). Each source wets what the others
    /// leave dry (a probabilistic OR).
    /// </summary>
    /// <param name="sources">Each source's moisture, 0..1 (climate, ground wetness, closeness to open water).</param>
    public static double CombinedMoisture(params double[] sources)
    {
        double dry = 1;
        foreach (double s in sources) dry *= 1 - PrincipleMath.Clamp01(s);
        return 1 - dry;
    }

    /// <summary>Moisture from closeness to open water: exp(-distance / reach). Evaporation and capillary rise wet the ground near water.</summary>
    /// <param name="distanceToWater">Distance to the nearest water (cells).</param>
    /// <param name="reachCells">Distance over which the effect falls to 1/e (10).</param>
    public static double WaterProximity(double distanceToWater, double reachCells) =>
        Math.Exp(-distanceToWater / Math.Max(reachCells, 1e-9));

    /// <summary>
    /// Share of rain that runs off: rises from 0 when the climate is just wet enough to saturate the ground, to 1: (climate -
    /// absorption) / (1 - absorption).
    /// </summary>
    /// <param name="climate">Wetness of the climate, 0..1 (rain as a share of a very wet year).</param>
    /// <param name="absorption">Share of the climate range the ground soaks up before any runs off (0..1).</param>
    /// <param name="minDenominator">Floor for 1 - absorption (0.05).</param>
    public static double RunoffShare(double climate, double absorption, double minDenominator = 0.05) =>
        PrincipleMath.Clamp01((climate - absorption) / Math.Max(1 - absorption, minDenominator));

    /// <summary>Single-precision <see cref="RunoffShare"/> (issue #262).</summary>
    public static float RunoffShareFloat(float climate, float absorption, float minDenominator = 0.05f) =>
        PrincipleMath.Clamp01Float((climate - absorption) / Math.Max(1f - absorption, minDenominator));

    /// <summary>
    /// Recharge: the rain that soaks into the ground and reaches the water table, the share that does not run off of what
    /// evaporation leaves, (1 - runoff) x max(0, rain - evaporation). The groundwater a catchment holds comes from nothing else.
    /// </summary>
    /// <param name="runoffShare">Share of rain that runs off (from <see cref="RunoffShare"/>).</param>
    /// <param name="rainfall">P: yearly rain (mm).</param>
    /// <param name="evaporation">E: yearly evaporation (mm).</param>
    public static double Recharge(double runoffShare, double rainfall, double evaporation) =>
        (1 - runoffShare) * Math.Max(0, rainfall - evaporation);

    /// <summary>Single-precision <see cref="Recharge"/> (issue #262).</summary>
    public static float RechargeFloat(float runoffShare, float rainfall, float evaporation) =>
        (1f - runoffShare) * Math.Max(0f, rainfall - evaporation);

    /// <summary>
    /// Capacity of the ground to soak up water: hard rock and steep slopes absorb less. (1 - rockLoss x strength) / (1 + slope / half).
    /// </summary>
    /// <param name="rockStrength">Rock strength 0..1.</param>
    /// <param name="grade">Slope as rise over run.</param>
    /// <param name="rockAbsorptionLoss">Absorption lost on the hardest rock (0.6).</param>
    /// <param name="slopeAbsorptionHalf">Grade at which absorption is halved (0.6).</param>
    public static double Infiltration(double rockStrength, double grade, double rockAbsorptionLoss, double slopeAbsorptionHalf) =>
        (1 - rockAbsorptionLoss * rockStrength) / (1 + grade / Math.Max(slopeAbsorptionHalf, 1e-9));

    /// <summary>
    /// Water a channel loses into its bed per cell of its length (transmission loss) where the ground water lies below it: in a climate that
    /// evaporates more than it rains. Elsewhere the ground is full and takes none (owner 2026-12-31, issue 391). The loss follows the width of
    /// the bed: loss = factor x absorption x width.
    /// </summary>
    /// <param name="width">Width of the channel (cells).</param>
    /// <param name="absorption">Absorption of the bed ground (0..1).</param>
    /// <param name="lossFactor">Calibration: what a cell of bed that absorbs all it can takes (6 model units in the code).</param>
    /// <param name="dryClimate">Whether more water evaporates in a year than rains.</param>
    public static float TransmissionLossFloat(float width, float absorption, float lossFactor, bool dryClimate) =>
        dryClimate ? lossFactor * absorption * Math.Max(width, 0f) : 0f;

    /// <summary>
    /// Area of a closed-basin lake in balance: the lake grows until its net evaporation equals the inflow,
    /// A_lake = runoff x rain x catchment / (E - rain + seepage).
    /// </summary>
    /// <param name="runoffShare">Share of rain that runs off (from <see cref="RunoffShare"/>).</param>
    /// <param name="rainfall">P: yearly rain (mm).</param>
    /// <param name="catchmentArea">Area draining to the lake (cells).</param>
    /// <param name="evaporation">E: yearly open-water evaporation (mm).</param>
    /// <param name="seepage">S: yearly loss through the lake floor (mm).</param>
    /// <returns>Lake area in cells; infinity when the lake cannot lose as much as it gains (it spills instead).</returns>
    public static double ClosedBasinLakeArea(double runoffShare, double rainfall, double catchmentArea, double evaporation,
        double seepage)
    {
        double loss = evaporation - rainfall + seepage;
        return loss <= 0 ? double.PositiveInfinity : runoffShare * rainfall * catchmentArea / loss;
    }

    /// <summary>Single-precision <see cref="ClosedBasinLakeArea"/> (issue #262).</summary>
    public static float ClosedBasinLakeAreaFloat(float runoffShare, float rainfall, float catchmentArea, float evaporation,
        float seepage)
    {
        float loss = evaporation - rainfall + seepage;
        return loss <= 0f ? float.PositiveInfinity : runoffShare * rainfall * catchmentArea / loss;
    }

    /// <summary>
    /// Lake overflow: Q_out = max(0, Q_in + A_lake x runoff yield - loss). Water in beyond what the lake loses spills out downstream.
    /// </summary>
    /// <param name="inflow">Q_in: discharge arriving at the lake.</param>
    /// <param name="lakeAreaGain">Water the lake's own catchment adds.</param>
    /// <param name="lakeLoss">Evaporation and seepage losses of the lake in the same units.</param>
    public static double LakeOutflow(double inflow, double lakeAreaGain, double lakeLoss) =>
        Math.Max(0, inflow + lakeAreaGain - lakeLoss);

    /// <summary>Single-precision <see cref="LakeOutflow"/> (issue #262).</summary>
    public static float LakeOutflowFloat(float inflow, float lakeAreaGain, float lakeLoss) =>
        Math.Max(0f, inflow + lakeAreaGain - lakeLoss);

    /// <summary>
    /// Floor seepage of a lake bed by grain class and depth: the rate (mm per year) of the bed material (clay 0, silt 20, jointed
    /// rock 600, sand 1500, gravel 8000, karst 20000) rises with water depth to its full value over a few metres.
    /// </summary>
    /// <param name="materialRateMm">Seepage rate of the bed material (mm per year).</param>
    /// <param name="waterDepth">Depth of water over the bed (m).</param>
    /// <param name="fullDepth">Depth at which the full rate applies (3 m).</param>
    public static double FloorSeepage(double materialRateMm, double waterDepth, double fullDepth) =>
        materialRateMm * PrincipleMath.Clamp01(waterDepth / Math.Max(fullDepth, 1e-9));

    /// <summary>Single-precision <see cref="FloorSeepage"/> (issue #262).</summary>
    public static float FloorSeepageFloat(float materialRateMm, float waterDepth, float fullDepth) =>
        materialRateMm * PrincipleMath.Clamp01Float(waterDepth / Math.Max(fullDepth, 1e-9f));
}

/// <summary>
/// Topographic wetness and ground water movement (no P-number; Beven and Kirkby 1979, Nobre et al. 2011). Water collects where
/// the ground is flat or hollow and much water drains through: the wetness index ln(a / tan(slope)) ranks places by how likely they are to
/// be saturated. Ground close above the drainage line (height above nearest drainage, HAND) sits near the water table. Where
/// the water table meets the surface, springs and wet ground form; throughflow moves water down slope through the soil.
/// </summary>
internal static class TerrainWetness
{
    /// <summary>
    /// Topographic wetness index ln(a / tan(beta)): a is the area draining through the point and beta the local slope.
    /// </summary>
    /// <param name="drainageArea">a: upslope area per unit contour width (cells).</param>
    /// <param name="grade">tan(beta): slope as rise over run.</param>
    /// <param name="minGrade">Floor for the slope so flat ground gives a finite index (0.01).</param>
    public static double WetnessIndex(double drainageArea, double grade, double minGrade = 0.01) =>
        Math.Log(Math.Max(drainageArea, 1) / Math.Max(grade, minGrade));

    /// <summary>
    /// Water table closeness from the height above the nearest drainage line: exp(-HAND / scale). Near the line the ground is
    /// saturated; far above it the water table lies deep.
    /// </summary>
    /// <param name="heightAboveDrainage">HAND: height above the nearest drainage line (m).</param>
    /// <param name="floodScale">Height over which the effect falls to 1/e (m); larger along bigger rivers.</param>
    public static double GroundwaterCloseness(double heightAboveDrainage, double floodScale) =>
        Math.Exp(-Math.Max(heightAboveDrainage, 0) / Math.Max(floodScale, 1e-9));

    /// <summary>Float twin of <see cref="GroundwaterCloseness"/> for the terrain core (issue #262).</summary>
    public static float GroundwaterClosenessFloat(float heightAboveDrainage, float floodScale) =>
        MathF.Exp(-Math.Max(heightAboveDrainage, 0f) / Math.Max(floodScale, 1e-9f));

    /// <summary>
    /// Depth of the water table under a seep (#315; Darcy 1856). A seep is water moving through saturated ground: at a given
    /// slope and conductivity the flow is proportional to the saturated thickness, so the share of its capacity a seep
    /// carries is the share of the soil that is saturated, from the bottom up. The water table lies
    /// (1 - share) x soil depth below the surface: at the surface where the seep is full (it is about to run), at the base
    /// of the soil where it carries nothing.
    /// </summary>
    /// <param name="capacityShare">Water the seep carries as a share of what it can hold, 0..1.</param>
    /// <param name="soilDepth">Depth of the soil that conducts the water (m).</param>
    public static double SeepTableDepth(double capacityShare, double soilDepth) =>
        (1 - PrincipleMath.Clamp01(capacityShare)) * Math.Max(soilDepth, 0);

    /// <summary>
    /// Flood scale growing with the size of the stream: scale x (1 + growth x decades of area above the channel threshold).
    /// </summary>
    /// <param name="baseScale">Scale beside a stream at the channel threshold (m).</param>
    /// <param name="growthPerDecade">Fractional growth of the scale per tenfold increase of the area.</param>
    /// <param name="lineArea">Drainage area of the stream (cells).</param>
    /// <param name="channelArea">Drainage area at which a channel starts (cells).</param>
    public static double FloodScale(double baseScale, double growthPerDecade, double lineArea, double channelArea) =>
        baseScale * (1 + growthPerDecade * Math.Max(0, Math.Log10(Math.Max(lineArea, 1)) - Math.Log10(Math.Max(channelArea, 1))));

    /// <summary>Float twin of <see cref="FloodScale"/> for the terrain core (issue #262).</summary>
    public static float FloodScaleFloat(float baseScale, float growthPerDecade, float lineArea, float channelArea) =>
        baseScale * (1f + growthPerDecade * Math.Max(0f, MathF.Log10(Math.Max(lineArea, 1f)) - MathF.Log10(Math.Max(channelArea, 1f))));

    /// <summary>
    /// Wetness sharpened by climate: topographic wetness raised to a power that is 1 in wet climates (wetness spreads widely)
    /// and larger in dry ones (only the lowest, most convergent ground stays wet).
    /// </summary>
    /// <param name="topographicWetness">Topographic wetness 0..1.</param>
    /// <param name="climate">Wetness of the climate, 0..1.</param>
    /// <param name="aridSharpening">Power applied in a fully dry climate (3).</param>
    public static double ClimateSharpened(double topographicWetness, double climate, double aridSharpening) =>
        Math.Pow(PrincipleMath.Clamp01(topographicWetness), PrincipleMath.Lerp(aridSharpening, 1, PrincipleMath.Clamp01(climate)));

    /// <summary>Float twin of <see cref="ClimateSharpened"/> for the terrain core (issue #262).</summary>
    public static float ClimateSharpenedFloat(float topographicWetness, float climate, float aridSharpening) =>
        MathF.Pow(PrincipleMath.Clamp01Float(topographicWetness), aridSharpening + (1f - aridSharpening) * PrincipleMath.Clamp01Float(climate));

    /// <summary>
    /// Throughflow: water moving through the soil as convergence x movement x exp(-HAND (1 - convergence) / reach), a stand-in for
    /// Darcy flow q = K i d.
    /// </summary>
    /// <param name="convergence">Convergence of the ground 0..1 (see <see cref="SoilProduction.Convergence"/>).</param>
    /// <param name="moving">Share of the water that moves rather than stagnates, from the slope, 0..1.</param>
    /// <param name="heightAboveDrainage">HAND (m).</param>
    /// <param name="reachHeight">Height over which the effect fades (m).</param>
    public static double Throughflow(double convergence, double moving, double heightAboveDrainage, double reachHeight) =>
        convergence * moving * Math.Exp(-Math.Max(heightAboveDrainage, 0) * (1 - convergence) / Math.Max(reachHeight, 1e-9));

    /// <summary>Stagnation: wet ground that does not drain, wetness x (1 - moving). Bog and marsh form where it is high.</summary>
    /// <param name="wetness">Wetness 0..1.</param>
    /// <param name="moving">Share of the water that moves, 0..1.</param>
    public static double Stagnation(double wetness, double moving) => wetness * (1 - moving);
}

/// <summary>
/// Solar geometry (no P-number; the Lambert cosine law). The energy a surface receives depends on the angle between the sun's rays
/// and the surface: the cosine of the incidence angle. Slopes facing the sun receive more, slopes facing away less, and the
/// effect grows with the sun's lowness (high latitude). Tall objects cast shadows of length height / tan(sun elevation), toward
/// the pole (in the northern hemisphere, north).
/// </summary>
internal static class SolarGeometry
{
    /// <summary>
    /// Sun elevation at noon: 90 degrees minus the distance in latitude between the place and the latitude of the overhead sun.
    /// </summary>
    /// <param name="latitudeDegrees">Latitude of the place (degrees, north positive).</param>
    /// <param name="declinationDegrees">Latitude where the sun is overhead (0 at an equinox, 23.4 at a northern solstice).</param>
    public static double NoonElevationDegrees(double latitudeDegrees, double declinationDegrees) =>
        90 - Math.Abs(latitudeDegrees - declinationDegrees);

    /// <summary>
    /// Cosine of the angle between the sun's rays and a tilted surface: cos i = cos(beta) cos(Z) + sin(beta) sin(Z) cos(aspect - sunAzimuth).
    /// </summary>
    /// <param name="slopeAngle">beta: tilt of the surface from level (radians).</param>
    /// <param name="zenithAngle">Z: angle of the sun from straight up (radians).</param>
    /// <param name="aspect">Direction the surface faces downhill (radians, compass from any fixed axis).</param>
    /// <param name="sunAzimuth">Direction of the sun (radians, same axis as the aspect).</param>
    public static double CosIncidence(double slopeAngle, double zenithAngle, double aspect, double sunAzimuth) =>
        Math.Cos(slopeAngle) * Math.Cos(zenithAngle) + Math.Sin(slopeAngle) * Math.Sin(zenithAngle) * Math.Cos(aspect - sunAzimuth);

    /// <summary>
    /// Energy received by a slope relative to level ground: max(0, cos i) / cos Z. Above 1 on sun-facing slopes, 0 in the lee.
    /// </summary>
    /// <param name="slopeAngle">beta (radians).</param>
    /// <param name="zenithAngle">Z (radians), kept below 90 degrees by the caller (the code caps latitude at 80).</param>
    /// <param name="aspect">Direction the slope faces (radians).</param>
    /// <param name="sunAzimuth">Direction of the sun (radians).</param>
    public static double SlopeInsolationRatio(double slopeAngle, double zenithAngle, double aspect, double sunAzimuth) =>
        Math.Max(0, CosIncidence(slopeAngle, zenithAngle, aspect, sunAzimuth)) / Math.Max(Math.Cos(zenithAngle), 1e-3);

    /// <summary>
    /// Latitude where the sun is overhead through the year: -tilt x cos(2 pi day / year length). Day 0 is the winter solstice of
    /// the northern hemisphere (the sign vanilla's own sun offset uses).
    /// </summary>
    /// <param name="dayOfYear">Day of the year (0 to year length).</param>
    /// <param name="daysPerYear">Length of the year in days (60 in RimWorld).</param>
    /// <param name="axialTiltDegrees">Tilt of the planet's axis (23.44 for Earth), the largest declination.</param>
    public static double DeclinationDegrees(double dayOfYear, double daysPerYear, double axialTiltDegrees) =>
        -axialTiltDegrees * Math.Cos(2.0 * Math.PI * dayOfYear / daysPerYear);

    /// <summary>
    /// Sine of the sun's elevation: sin h = sin(lat) sin(decl) + cos(lat) cos(decl) cos(H). Zero at the horizon, 1 overhead,
    /// negative at night.
    /// </summary>
    /// <param name="latitudeDegrees">Latitude of the place (degrees, north positive).</param>
    /// <param name="declinationDegrees">Latitude where the sun is overhead (degrees).</param>
    /// <param name="hourAngle">H: sun's angle from the meridian (radians, 0 at solar noon, negative in the morning).</param>
    public static double SinElevation(double latitudeDegrees, double declinationDegrees, double hourAngle)
    {
        double lat = latitudeDegrees * Math.PI / 180.0, decl = declinationDegrees * Math.PI / 180.0;
        return Math.Sin(lat) * Math.Sin(decl) + Math.Cos(lat) * Math.Cos(decl) * Math.Cos(hourAngle);
    }

    /// <summary>
    /// Compass direction of the sun on the ground as (east, north), unit length (zero when the sun is overhead):
    /// east is proportional to -cos(decl) sin(H), north to sin(decl) cos(lat) - cos(decl) sin(lat) cos(H). A shadow falls the
    /// opposite way.
    /// </summary>
    /// <param name="latitudeDegrees">Latitude of the place (degrees).</param>
    /// <param name="declinationDegrees">Declination of the sun (degrees).</param>
    /// <param name="hourAngle">H (radians, negative in the morning).</param>
    public static (double east, double north) SunGroundDirection(double latitudeDegrees, double declinationDegrees, double hourAngle)
    {
        double lat = latitudeDegrees * Math.PI / 180.0, decl = declinationDegrees * Math.PI / 180.0;
        double east = -Math.Cos(decl) * Math.Sin(hourAngle);
        double north = Math.Sin(decl) * Math.Cos(lat) - Math.Cos(decl) * Math.Sin(lat) * Math.Cos(hourAngle);
        double length = Math.Sqrt(east * east + north * north);
        return length < 1e-9 ? (0.0, 0.0) : (east / length, north / length);
    }

    /// <summary>Length of the shadow of an object: height / tan(sun elevation).</summary>
    /// <param name="objectHeight">Height of the object (m).</param>
    /// <param name="sunElevationDegrees">Elevation of the sun above the horizon (degrees).</param>
    public static double ShadowLength(double objectHeight, double sunElevationDegrees)
    {
        double tan = Math.Tan(sunElevationDegrees * Math.PI / 180.0);
        return tan <= 1e-6 ? double.PositiveInfinity : objectHeight / tan;
    }
}

/// <summary>
/// Local climate (P23; Geiger 1950). Air cools as it rises (the lapse rate, 6.5 K per km), slopes facing the sun are warmer by
/// day, and on calm clear nights cold air drains into hollows and pools there. A plant's growth follows its cardinal temperatures:
/// none below a minimum, best between an optimum range, none above a maximum.
/// </summary>
internal static class LocalClimate
{
    /// <summary>
    /// Cooling with height: -lapseRate x scale x (height - mean height). The scale compresses a real landscape into a map:
    /// the map's relief stands for several times as many real metres.
    /// </summary>
    /// <param name="height">Height of the cell (m).</param>
    /// <param name="meanHeight">Mean height of the map (m).</param>
    /// <param name="lapseRate">Air temperature fall per metre (0.0065 K per m).</param>
    /// <param name="lapseScale">How many real metres a map metre stands for (10 in the code).</param>
    public static double LapseOffset(double height, double meanHeight, double lapseRate, double lapseScale) =>
        -lapseRate * lapseScale * (height - meanHeight);

    /// <summary>Warming of sun-facing ground by day: dayShare x warming x (sun - mean sun).</summary>
    /// <param name="daylight">Sky brightness 0..1 (1 at noon, 0 at night).</param>
    /// <param name="sunWarming">Warming of full sun over mean ground (K, about 5).</param>
    /// <param name="sun">Insolation of the cell, 0..1 (see <see cref="SolarGeometry"/>).</param>
    /// <param name="meanSun">Mean insolation of the map.</param>
    public static double SunOffset(double daylight, double sunWarming, double sun, double meanSun) =>
        daylight * sunWarming * (sun - meanSun);

    /// <summary>
    /// Cooling of hollows at night: -night x calm x clear x poolCooling x min(1, hollow depth / full depth). The deeper the hollow,
    /// the more cold air it holds.
    /// </summary>
    /// <param name="night">Darkness 0..1.</param>
    /// <param name="calm">Calm of the air 0..1 (wind mixes the cold air away).</param>
    /// <param name="clearSky">Clearness of the sky 0..1 (cloud and rain hold heat).</param>
    /// <param name="poolCooling">Cooling of a full cold-air pool (K, about 4).</param>
    /// <param name="hollowDepth">Depth of the hollow below the level it would spill at (m).</param>
    /// <param name="depthForFullPool">Depth at which the pool is fully cold (m).</param>
    public static double PoolOffset(double night, double calm, double clearSky, double poolCooling, double hollowDepth,
        double depthForFullPool) =>
        -night * calm * clearSky * poolCooling * Math.Min(1, Math.Max(hollowDepth, 0) / Math.Max(depthForFullPool, 1e-9));

    /// <summary>
    /// Growth factor of a plant at a temperature from its cardinal temperatures: 0 below the minimum or above the maximum, rising
    /// linearly to 1 across the optimum range. (Vanilla's growth factor curve is the real one; this is the principle.)
    /// </summary>
    /// <param name="temperature">T: air temperature (degrees C).</param>
    /// <param name="minimum">Lowest temperature at which the plant grows.</param>
    /// <param name="optimumLow">Lower end of the best range.</param>
    /// <param name="optimumHigh">Upper end of the best range.</param>
    /// <param name="maximum">Highest temperature at which the plant grows.</param>
    public static double CardinalGrowth(double temperature, double minimum, double optimumLow, double optimumHigh, double maximum)
    {
        if (temperature <= minimum || temperature >= maximum) return 0;
        if (temperature < optimumLow) return (temperature - minimum) / Math.Max(optimumLow - minimum, 1e-9);
        if (temperature > optimumHigh) return (maximum - temperature) / Math.Max(maximum - optimumHigh, 1e-9);
        return 1;
    }

    /// <summary>
    /// Thermal fitness of a species in a place: the yearly mean growth factor at the place divided by the yearly mean at the map's
    /// mean temperature. Above 1 the place is better than average for the species.
    /// </summary>
    /// <param name="meanGrowthAtCell">g(cell): mean over the year's twelfths of the growth factor at the cell's temperatures.</param>
    /// <param name="meanGrowthAtMap">g(map): the same at the map's mean temperatures.</param>
    public static double ThermalFitness(double meanGrowthAtCell, double meanGrowthAtMap) =>
        meanGrowthAtMap <= 1e-9 ? 0 : meanGrowthAtCell / meanGrowthAtMap;
}

/// <summary>
/// Cold death of plants that cannot overwinter (P23; Woodward 1987: chilling and frost set where tender species range). The
/// game's own rule is used: a plant drops its leaves when the air is colder than its minimum growth temperature plus an offset
/// drawn per plant between <c>lowOffset</c> and <c>highOffset</c> (RimWorld: -18 to -10 K), and a plant that dies when leafless
/// then dies. So the share of such plants that live through a winter is the share whose threshold lies below the coldest month.
/// </summary>
internal static class ColdDeath
{
    /// <summary>
    /// Share 0..1 of plants of a species that survive the coldest month: 1 at or above minimum growth + highOffset, 0 at or below
    /// minimum growth + lowOffset, linear between (thresholds are uniform in the offset range).
    /// </summary>
    /// <param name="coldestMonth">Mean temperature of the coldest month (C).</param>
    /// <param name="minGrowthTemperature">The species' minimum growth temperature (C).</param>
    /// <param name="lowOffset">Lowest leaf-drop offset from the minimum growth temperature (K, negative).</param>
    /// <param name="highOffset">Highest leaf-drop offset (K, negative, above lowOffset).</param>
    public static double Survival(double coldestMonth, double minGrowthTemperature, double lowOffset, double highOffset) =>
        PrincipleMath.InverseLerp(minGrowthTemperature + lowOffset, minGrowthTemperature + highOffset, coldestMonth);
}

/// <summary>
/// Growing season and site productivity (P21; thermal time with Liebig's minimum). Plants grow only in months warm enough, so the
/// length of the growing season limits how much they produce. Production is the product of three limits: season G, water W and
/// nutrients N, so the scarcest sets the yield.
/// </summary>
internal static class GrowingSeason
{
    /// <summary>
    /// Season factor G = clamp((g - gMin) / (gFull - gMin)): g is the share of the year warm enough for growth.
    /// </summary>
    /// <param name="growingShare">g: share of the year with average temperature in the growing range (twelfths / 12).</param>
    /// <param name="minShare">Share below which nothing grows (0.4 on RimWorld's climate).</param>
    /// <param name="fullShare">Share from which the season is full (0.7).</param>
    public static double SeasonFactor(double growingShare, double minShare, double fullShare) =>
        PrincipleMath.InverseLerp(minShare, fullShare, growingShare);

    /// <summary>Understory potential U = G x W x N: growing season times water times nutrients.</summary>
    /// <param name="season">G: season factor 0..1.</param>
    /// <param name="water">W: available water 0..1 (see <see cref="WaterBalance"/>).</param>
    /// <param name="nutrients">N: nutrients 0..1 (fertility times root room).</param>
    public static double Potential(double season, double water, double nutrients) => season * water * nutrients;
}

/// <summary>
/// Light through a canopy (P12; Beer-Lambert law, Monsi and Saeki 1953). Each layer of leaves absorbs a fixed share of the light
/// that reaches it, so light falls exponentially with the leaf area above: I = I0 exp(-k L). Transmittance multiplies from layer
/// to layer, so log-transmittances add; light at a place is the sun's strength there times the canopy's transmittance.
/// </summary>
internal static class LightTransmission
{
    /// <summary>Share of the ground under crowns where trees stand at random: 1 - e^(-N pi r^2).</summary>
    /// <param name="treesPerCell">N: trees per cell.</param>
    /// <param name="crownRadius">r: radius of a crown (cells).</param>
    public static double CrownCover(double treesPerCell, double crownRadius) =>
        1 - Math.Exp(-Math.Max(0, treesPerCell) * Math.PI * crownRadius * crownRadius);

    /// <summary>Light at depth: I = I0 exp(-k L).</summary>
    /// <param name="lightAbove">I0: light above the canopy (0..1 of full sun).</param>
    /// <param name="extinctionCoefficient">k: how strongly leaves absorb light (about 0.5 for broad leaves).</param>
    /// <param name="leafAreaIndex">L: leaf area above the point per unit ground (m^2 / m^2).</param>
    public static double Light(double lightAbove, double extinctionCoefficient, double leafAreaIndex) =>
        lightAbove * Math.Exp(-extinctionCoefficient * leafAreaIndex);

    /// <summary>
    /// Light a crown removes (in log transmittance) at a given distance from its centre: -ln(1 - min(cap, cast x exp(-d^2 / 2 r^2))).
    /// The cap keeps a crown from blocking all the light.
    /// </summary>
    /// <param name="shadeCast">Share of light the crown blocks at its centre (0..1).</param>
    /// <param name="distance">d: distance from the crown centre (cells).</param>
    /// <param name="crownRadius">r: radius of the crown (cells).</param>
    /// <param name="cap">Largest share a single crown blocks (0.95).</param>
    public static double CrownLogAttenuation(double shadeCast, double distance, double crownRadius, double cap = 0.95) =>
        -Math.Log(1 - Math.Min(cap, shadeCast * PrincipleMath.Gaussian(distance, crownRadius)));

    /// <summary>Transmittance from summed log attenuation of all crowns above: exp(-sum). Crowns multiply, so their logs add.</summary>
    /// <param name="summedLogAttenuation">Sum of <see cref="CrownLogAttenuation"/> over the overlapping crowns.</param>
    public static double Transmittance(double summedLogAttenuation) => Math.Exp(-summedLogAttenuation);

    /// <summary>
    /// Light at the ground from direct sun (shaded by crowns where the sun comes from) and diffuse sky (shaded by a blurred
    /// canopy overhead): d x exp(-direct) + (1 - d) x exp(-sky).
    /// </summary>
    /// <param name="directShare">d: share of the light that is direct sun (0.75).</param>
    /// <param name="directLogAttenuation">Log attenuation of the direct beam.</param>
    /// <param name="skyLogAttenuation">Log attenuation of the diffuse sky light.</param>
    public static double GroundLight(double directShare, double directLogAttenuation, double skyLogAttenuation) =>
        directShare * Math.Exp(-directLogAttenuation) + (1 - directShare) * Math.Exp(-skyLogAttenuation);

    /// <summary>
    /// Direct share of the daylight reaching level ground under an open sky (clear-sky air-mass law, Meinel and Meinel 1976;
    /// diffuse part from Liu and Jordan 1960). The beam is weakened by the air it crosses, tau_b = 0.7^(1 / sin h) (air mass 1 / sin h);
    /// the diffuse sky light on level ground is tau_d = 0.271 - 0.294 tau_b of the same top-of-air light; cloud removes the beam in
    /// proportion to its cover. Direct share = tau_b (1 - cloud) / (tau_b (1 - cloud) + tau_d).
    /// </summary>
    /// <param name="sinElevation">sin h of the sun, kept above a numerical floor by the caller.</param>
    /// <param name="cloudCover">Share of the sky covered by cloud, 0..1.</param>
    /// <param name="clearSkyTransmittance">Beam transmittance of a clear sky with the sun overhead (0.7).</param>
    public static double OpenSkyDirectShare(double sinElevation, double cloudCover, double clearSkyTransmittance = 0.7)
    {
        double beam = Math.Pow(clearSkyTransmittance, 1.0 / Math.Max(sinElevation, 1e-3));
        double diffuse = 0.271 - 0.294 * beam;
        double direct = beam * (1.0 - Math.Min(Math.Max(cloudCover, 0.0), 1.0));
        return direct / Math.Max(direct + diffuse, 1e-9);
    }

    /// <summary>
    /// Direct share under canopy at a given sun height and cloud, calibrated so the noon of a clear day keeps its authored share:
    /// noonShare x OpenSkyDirectShare(now) / OpenSkyDirectShare(sun overhead, clear). The share falls as the sun gets low or cloud
    /// covers it, so light under trees turns soft and even.
    /// </summary>
    /// <param name="noonShare">d at a clear noon (0.75, PlantEcologyDef.directShare).</param>
    /// <param name="sinElevation">sin h of the sun now.</param>
    /// <param name="cloudCover">Share of the sky under cloud, 0..1.</param>
    public static double DirectShareNow(double noonShare, double sinElevation, double cloudCover) =>
        noonShare * OpenSkyDirectShare(sinElevation, cloudCover) / OpenSkyDirectShare(1.0, 0.0);

    /// <summary>
    /// How much longer the beam's path through a crown is than at solar noon: sin(h noon) / sin(h now) (a slanted path through a
    /// layer of leaves is 1 / sin h times its thickness, Beer-Lambert). 1 at noon, above 1 in the morning and evening.
    /// </summary>
    /// <param name="sinElevationNoon">sin h at solar noon of this day.</param>
    /// <param name="sinElevationNow">sin h now (above a numerical floor).</param>
    public static double PathLengthRatio(double sinElevationNoon, double sinElevationNow) =>
        Math.Max(sinElevationNoon, 1e-3) / Math.Max(sinElevationNow, 1e-3);

    /// <summary>
    /// Light at a cell: the sun's strength there (slope, aspect, latitude) times the canopy's transmittance.
    /// </summary>
    /// <param name="sun">Insolation 0..1 (see <see cref="SolarGeometry"/>).</param>
    /// <param name="transmittance">Canopy transmittance 0..1.</param>
    public static double AtCell(double sun, double transmittance) => sun * transmittance;
}

/// <summary>
/// A plant's light response read from vanilla's own limits (P12). Vanilla grows a plant by (glow - min) / (optimal - min):
/// none at <c>growMinGlow</c>, full at <c>growOptimalGlow</c>. Our niche is a saturating Gaussian (full above its optimum, and
/// down to 14% at two standard deviations below it), so a plant that sets those limits gets the optimum at vanilla's optimal glow
/// and a tolerance that puts its minimum glow two standard deviations below it.
/// </summary>
internal static class PlantLightResponse
{
    /// <summary>One standard deviation of the light niche: (optimal - min) / 2. The 2 is the convention that vanilla's zero lies two sigma out (exp(-2) = 0.14).</summary>
    /// <param name="growMinGlow">Glow below which vanilla stops growth (0.51 by default).</param>
    /// <param name="growOptimalGlow">Glow at which vanilla's light factor reaches 1 (1 by default).</param>
    /// <param name="sigmasToMinimum">How many standard deviations below the optimum vanilla's minimum lies (2).</param>
    public static double Tolerance(double growMinGlow, double growOptimalGlow, double sigmasToMinimum = 2) =>
        Math.Max(growOptimalGlow - growMinGlow, 0.0) / sigmasToMinimum;
}

// =====================================================================================================================
//  D. ECOLOGY
// =====================================================================================================================

/// <summary>
/// Niche response (P11; Shelford's law of tolerance, Hutchinson 1957). Every species has a range along each environmental axis
/// (wetness, soil depth, light, warmth) where it thrives, fading to nothing at its limits. Overall fitness is the product of its
/// fitness on every axis, so a failure on any axis is a failure overall, and fitness sets both whether a species grows and how well.
/// </summary>
internal static class NicheResponse
{
    /// <summary>
    /// Fitness along one axis: a Gaussian exp(-(x - optimum)^2 / 2 tolerance^2). With <paramref name="saturating"/> it stays 1
    /// above the optimum (more water or light than needed does no harm).
    /// </summary>
    /// <param name="value">x: the condition at the place (wetness, light, soil depth ...).</param>
    /// <param name="optimum">The condition the species does best at.</param>
    /// <param name="tolerance">sigma: how far from the optimum fitness falls to 0.61.</param>
    /// <param name="saturating">True when conditions above the optimum are equally good (a saturating response).</param>
    public static double AxisFitness(double value, double optimum, double tolerance, bool saturating = false)
    {
        if (saturating && value >= optimum) return 1;
        return PrincipleMath.Gaussian(value - optimum, tolerance);
    }

    /// <summary>Overall fitness: the product of the fitness on each axis.</summary>
    /// <param name="axisFitnesses">Fitness on each axis, 0..1.</param>
    public static double Fitness(params double[] axisFitnesses)
    {
        double f = 1;
        foreach (double a in axisFitnesses) f *= a;
        return f;
    }

    /// <summary>
    /// Room for roots: min(1, soilDepth / rootingDepth)^exponent. Soil shallower than the species roots are deep limits growth.
    /// </summary>
    /// <param name="soilDepth">Depth of soil (m).</param>
    /// <param name="rootingDepth">Depth where the species' roots mainly live (m).</param>
    /// <param name="exponent">How hard shallow soil bites (0.3).</param>
    public static double RootRoom(double soilDepth, double rootingDepth, double exponent) =>
        Math.Pow(Math.Min(1, soilDepth / Math.Max(rootingDepth, 1e-9)), exponent);

    /// <summary>
    /// Selection weight when choosing among candidates: fitness^k, so better-suited species are chosen more often but poorer ones still occur.
    /// </summary>
    /// <param name="fitness">Fitness 0..1.</param>
    /// <param name="exponent">k (1.5): how strongly good fitness is favoured.</param>
    public static double ChoiceWeight(double fitness, double exponent) => Math.Pow(Math.Max(fitness, 0), exponent);

    /// <summary>
    /// Growth vigour from fitness: lerp(min, max, fitness), so marginal sites give small, slow plants.
    /// </summary>
    /// <param name="fitness">Fitness 0..1.</param>
    /// <param name="minVitality">Vitality of a plant at the edge of its niche (0.5).</param>
    /// <param name="maxVitality">Vitality at perfect fitness (1.2).</param>
    public static double Vitality(double fitness, double minVitality, double maxVitality) =>
        PrincipleMath.Lerp(minVitality, maxVitality, PrincipleMath.Clamp01(fitness));
}

/// <summary>
/// Seed dispersal and clustering (P13; Thomas and Neyman-Scott cluster processes). Seeds fall near their parent, so plants
/// occur in clumps: the density of offspring around a parent falls off as a Gaussian of the distance. Clumps start at random places
/// at a low rate, and the density at a place is the density of parents' offspring there times the place's fitness.
/// </summary>
internal static class DispersalKernel
{
    /// <summary>Offspring density at a distance from one parent: exp(-d^2 / 2 sigma^2) (peak 1 at the parent).</summary>
    /// <param name="distance">d: distance from the parent (cells).</param>
    /// <param name="sigma">sigma: dispersal spread of the species (cells; from the cluster radius).</param>
    public static double Density(double distance, double sigma) => PrincipleMath.Gaussian(distance, sigma);

    /// <summary>
    /// Density with an upwind stretch for water-dispersed seed: the kernel stretches along the downhill direction and narrows across it.
    /// </summary>
    /// <param name="distanceAlongSlope">Distance downhill from the centre of the kernel (cells), negative uphill.</param>
    /// <param name="distanceAcrossSlope">Distance across the slope (cells).</param>
    /// <param name="sigma">sigma of the unstretched kernel.</param>
    /// <param name="downhillStretch">Stretch along the downhill direction (1.5).</param>
    /// <param name="acrossNarrowing">Narrowing across the slope (0.7).</param>
    public static double HydrochoryDensity(double distanceAlongSlope, double distanceAcrossSlope, double sigma, double downhillStretch,
        double acrossNarrowing) =>
        PrincipleMath.Gaussian(distanceAlongSlope, sigma * downhillStretch) * PrincipleMath.Gaussian(distanceAcrossSlope, sigma * acrossNarrowing);

    /// <summary>
    /// Density where a place sits among clusters: outside + (inside - outside) x (1 - exp(-neighbourDensity x gain)), so places
    /// next to parents are raised toward the inside value and isolated places keep the low outside rate.
    /// </summary>
    /// <param name="outsideRate">Low rate at which new clumps start away from any parent.</param>
    /// <param name="insideRate">Rate inside a clump, capped at a multiple of the outside rate.</param>
    /// <param name="neighbourDensity">Summed dispersal density of the parents near the place (from <see cref="Density"/>).</param>
    /// <param name="gain">How quickly density rises with neighbours (7.4).</param>
    public static double ClusterRate(double outsideRate, double insideRate, double neighbourDensity, double gain) =>
        outsideRate + (insideRate - outsideRate) * (1 - Math.Exp(-neighbourDensity * gain));

    /// <summary>
    /// Plants in a clump: pi x 4 sigma^2 (the area within two sigma) x fill share, so wider dispersal makes bigger clumps.
    /// </summary>
    /// <param name="sigma">sigma of the dispersal kernel (cells).</param>
    /// <param name="fillShare">Share of the clump's area that is occupied (0.15).</param>
    public static double ClumpSize(double sigma, double fillShare) => Math.PI * 4 * sigma * sigma * fillShare;
}

/// <summary>
/// The climate across a map from the tiles around it (#315). Temperature is a continuous field: where two tiles' climates
/// differ, it changes between their centres, and over a map the change is well described by a plane through this tile's
/// own value, the least-squares fit to its neighbours' differences (Taylor's first term). A map is one tile wide, so its
/// neighbours' centres stand one map width away in the directions the world grid gives, and a cell p map widths from the
/// centre differs from the tile's temperature by gradient . p.
/// </summary>
internal static class ClimateField
{
    /// <summary>
    /// Gradient (value change per map width, along x and z) of the plane through the origin that best fits the
    /// neighbours' differences from this tile (least squares: A g = b, A = sum u u^T, b = sum u dv).
    /// </summary>
    /// <param name="neighbours">Each neighbour's direction as a unit step (x, z) from this tile, and its value minus this tile's.</param>
    public static (double x, double z) Gradient(System.Collections.Generic.IReadOnlyList<(double x, double z, double difference)> neighbours)
    {
        double axx = 0, axz = 0, azz = 0, bx = 0, bz = 0;
        foreach ((double x, double z, double d) in neighbours)
        {
            axx += x * x;
            axz += x * z;
            azz += z * z;
            bx += x * d;
            bz += z * d;
        }
        // A tiny ridge keeps one or two neighbours (a line of tiles) solvable: the fit then runs along them.
        const double ridge = 1e-6;
        axx += ridge;
        azz += ridge;
        double det = axx * azz - axz * axz;
        return ((azz * bx - axz * bz) / det, (axx * bz - axz * bx) / det);
    }

    /// <summary>Change from the tile's value at a position p (map widths from the centre): gradient . p.</summary>
    public static double Change((double x, double z) gradient, double px, double pz) => gradient.x * px + gradient.z * pz;
}

/// <summary>
/// Competition and self-thinning (P14, P18; Yoda et al. 1963, Nepf 1999). Plants in a stand compete; as individuals grow, the
/// stand thins: the mean plant weight w of a crowded stand grows as density N^(-3/2) (the -3/2 power law). A newcomer's chance
/// falls with the crowding of larger neighbours, and stems resist the passage of water and of pawns in proportion to the area they
/// present.
/// </summary>
internal static class Competition
{
    /// <summary>
    /// Crowding at a cell: the sum over same-layer neighbours of dominance x size x Gaussian of distance.
    /// </summary>
    /// <param name="dominance">Dominance of the neighbour (how strongly it crowds others).</param>
    /// <param name="size">Size of the neighbour as a fraction of full growth (0..1).</param>
    /// <param name="distance">Distance to the neighbour (cells).</param>
    /// <param name="sigma">Reach of the crowding (cells; about 1.6 for trees, 1.1 for shrubs).</param>
    public static double Crowding(double dominance, double size, double distance, double sigma) =>
        dominance * size * PrincipleMath.Gaussian(distance, sigma);

    /// <summary>
    /// Weight of a newcomer among crowding neighbours: exp(-s C / dominance). Strong competitors tolerate crowding better.
    /// </summary>
    /// <param name="crowding">C: crowding at the cell.</param>
    /// <param name="sensitivity">s: how strongly crowding discourages a newcomer (0.7 for trees, 0.5 for shrubs).</param>
    /// <param name="newcomerDominance">The newcomer's dominance.</param>
    public static double NewcomerWeight(double crowding, double sensitivity, double newcomerDominance) =>
        Math.Exp(-sensitivity * crowding / Math.Max(newcomerDominance, 0.05));

    /// <summary>
    /// Chance an individual dies in a growth step from crowding by others: strength x (1 - exp(-s C_others / own weight)) x share.
    /// </summary>
    /// <param name="mortality">m: the stand's thinning mortality, the share of the maximum (0.5 in the code).</param>
    /// <param name="sensitivity">s: crowding sensitivity.</param>
    /// <param name="crowdingByOthers">C_others: crowding from neighbours other than itself.</param>
    /// <param name="ownWeight">The individual's own dominance times its size.</param>
    public static double ThinningMortality(double mortality, double sensitivity, double crowdingByOthers, double ownWeight) =>
        mortality * (1 - Math.Exp(-sensitivity * crowdingByOthers / Math.Max(ownWeight, 0.05)));

    /// <summary>The -3/2 self-thinning law: mean plant weight w = k N^(-3/2) at density N in a stand at the limit of crowding.</summary>
    /// <param name="density">N: plants per unit area.</param>
    /// <param name="coefficient">k: species coefficient of the thinning line.</param>
    public static double SelfThinningWeight(double density, double coefficient) =>
        coefficient * Math.Pow(Math.Max(density, 1e-12), -1.5);

    /// <summary>
    /// Drag of a stand of stems on a flow (Nepf 1999): F = 1/2 rho C_D a u^2, with a the frontal area of stems per unit volume.
    /// Used for water through reeds and, as a linear stand-in, for the cost of walking through a thicket.
    /// </summary>
    /// <param name="fluidDensity">rho: density of the fluid (1000 for water).</param>
    /// <param name="dragCoefficient">C_D: drag coefficient of a stem (about 1).</param>
    /// <param name="frontalArea">a: frontal area of stems per unit volume (1 / m).</param>
    /// <param name="speed">u: flow speed (m / s).</param>
    public static double VegetationDrag(double fluidDensity, double dragCoefficient, double frontalArea, double speed) =>
        0.5 * fluidDensity * dragCoefficient * frontalArea * speed * speed;

    /// <summary>
    /// Path cost through a thicket: the greater of the open-ground cost and a maximum times the stem density of the surrounding cells.
    /// </summary>
    /// <param name="openCost">Cost of the cell without stems.</param>
    /// <param name="stemDensity">Stems in the cell and its neighbours as a share of the neighbourhood (0..1).</param>
    /// <param name="maxThicketCost">Cost of a closed thicket (250, about 20 times open ground).</param>
    public static double ThicketCost(double openCost, double stemDensity, double maxThicketCost) =>
        Math.Max(openCost, maxThicketCost * stemDensity);
}

/// <summary>
/// Limiting resources, carrying capacity and facilitation (P15 and P19; Liebig 1840, Bertness and Callaway 1994). Growth and the
/// number of plants a place can hold follow the scarcest resource. In dry lands cover follows the water available (rain plus run-on
/// plus ground water in reach of the roots). Where conditions are harsh, established plants shelter seedlings and help them; where
/// they are benign, neighbours only compete.
/// </summary>
internal static class ResourceLimitation
{
    /// <summary>Liebig's law of the minimum: growth is set by the scarcest resource.</summary>
    /// <param name="resourceSupplies">Each resource's supply relative to demand, 0..1.</param>
    public static double Minimum(params double[] resourceSupplies)
    {
        double m = 1;
        foreach (double r in resourceSupplies) if (r < m) m = r;
        return m;
    }

    /// <summary>
    /// Water available to a plant in dry land: rain + run-on from upslope + ground water within reach of the roots.
    /// </summary>
    /// <param name="rain">Rain that falls on the cell.</param>
    /// <param name="runOn">Water arriving from upslope.</param>
    /// <param name="groundWater">Ground water within the rooting depth.</param>
    public static double AvailableWater(double rain, double runOn, double groundWater) => rain + runOn + groundWater;

    /// <summary>
    /// Carrying capacity share from the best fitness: lerp(floor, 1, (capacity / reference)^k), so a poor place holds a floor
    /// share and the best place holds the full share.
    /// </summary>
    /// <param name="capacity">The place's carrying fitness, 0..1.</param>
    /// <param name="referenceCapacity">Capacity of the best ground on the map (an 80th percentile).</param>
    /// <param name="floorShare">Share held on the poorest ground (0.2).</param>
    /// <param name="exponent">k (2): how sharply capacity falls on poor ground.</param>
    public static double CarryingShare(double capacity, double referenceCapacity, double floorShare, double exponent) =>
        PrincipleMath.Lerp(floorShare, 1, Math.Min(1, Math.Pow(capacity / Math.Max(referenceCapacity, 1e-9), exponent)));

    /// <summary>
    /// What a place can carry, from the plants that take it (P15, #310): the mean carrying fitness of the candidate species,
    /// each counted by its chance to win the place (its selection weight, see <see cref="NicheResponse.ChoiceWeight"/> and
    /// how common it is). A species that cannot compete there does not lower what the place carries; where no species
    /// has any weight the place carries nothing.
    /// </summary>
    /// <param name="candidates">Each species' selection weight at the place and the fitness it would carry there.</param>
    public static double WinnersCapacity(System.Collections.Generic.IReadOnlyList<(double weight, double carrying)> candidates)
    {
        double weights = 0, sum = 0;
        for (int i = 0; i < candidates.Count; i++)
        {
            (double weight, double carrying) = candidates[i];
            if (weight <= 0)
                continue;
            weights += weight;
            sum += weight * carrying;
        }
        return weights > 0 ? sum / weights : 0;
    }

    /// <summary>
    /// Occupancy of ground in equilibrium: births equal deaths, O = aL / (1 + aL), where a is the attempts per day to establish
    /// and L the lifespan in days.
    /// </summary>
    /// <param name="attemptsPerDay">a: seedling attempts per cell per day.</param>
    /// <param name="lifespanDays">L: lifespan of the plants (days).</param>
    public static double Occupancy(double attemptsPerDay, double lifespanDays)
    {
        double x = attemptsPerDay * lifespanDays;
        return x / (1 + x);
    }

    /// <summary>
    /// Establishment attempts needed to hold a target occupancy T: from a (1 - T) = T D, a = T D / (1 - T), where D is the death rate (1 / lifespan).
    /// </summary>
    /// <param name="targetOccupancy">T: occupancy to hold, 0..1 (exclusive of 1).</param>
    /// <param name="deathRatePerDay">D: share of plants that die each day (1 / mean lifespan in days).</param>
    public static double AttemptsForOccupancy(double targetOccupancy, double deathRatePerDay) =>
        targetOccupancy / Math.Max(1 - targetOccupancy, 1e-6) * deathRatePerDay;

    /// <summary>
    /// Net effect of a neighbour on a seedling: facilitation - competition, with facilitation growing with stress (stress = 1 -
    /// fitness). Positive in harsh places (a nurse plant helps), negative in benign ones.
    /// </summary>
    /// <param name="fitness">Fitness of the place for the seedling, 0..1.</param>
    /// <param name="facilitationStrength">Strength of the nurse effect at maximum stress.</param>
    /// <param name="competitionStrength">Strength of competition for light, water and space.</param>
    public static double NeighbourEffect(double fitness, double facilitationStrength, double competitionStrength) =>
        facilitationStrength * (1 - PrincipleMath.Clamp01(fitness)) - competitionStrength;
}

/// <summary>
/// Succession and disturbance (P17 and P22; Watt 1947, Pickett and White 1985, Van Wagner 1978, Malamud et al. 1998). Fast-growing
/// light-loving pioneers take open ground first and shade-tolerant species replace them as the canopy closes. Disturbances
/// (fire, wind) strike at random and reset patches, so a landscape is a mosaic of stands of different ages, with ages distributed
/// as P(age > a) = exp(-a / R), where R is the rotation (mean time between disturbances) and patch sizes follow a power law.
/// </summary>
internal static class Succession
{
    /// <summary>Maturity of a stand of a given age: m = 1 - exp(-age / tau), 0 for newly cleared ground and near 1 for old stands.</summary>
    /// <param name="age">Stand age (years).</param>
    /// <param name="timeConstant">tau: years for a stand to reach 63% maturity (about 30 for a canopy).</param>
    public static double Maturity(double age, double timeConstant) => 1 - Math.Exp(-age / Math.Max(timeConstant, 1e-9));

    /// <summary>
    /// Age of the plants on a river's bed: no older than the last flood that filled the river (owner 2027-01-01). Floods of about 1 to 2.5 years cause the
    /// significant loss of plants on the bed of the Tagliamento (Surian et al. 2015, abstract read). A simplification: there half of the plants last less
    /// than 5 to 6 years and a tenth more than 18 to 19, so some outlive several such floods.
    /// </summary>
    /// <param name="age">Age by the other disturbances (years).</param>
    /// <param name="floodsPerYear">Floods a year that fill the channel.</param>
    public static float AgeOnRiverBedFloat(float age, float floodsPerYear) => floodsPerYear > 0f ? Math.Min(age, 1f / floodsPerYear) : age;

    /// <summary>Share of ground older than a given age: exp(-a / R), when disturbance strikes at random with rotation R.</summary>
    /// <param name="age">a: age (years).</param>
    /// <param name="rotation">R: mean years between disturbances at a point.</param>
    public static double ShareOlderThan(double age, double rotation) => Math.Exp(-age / Math.Max(rotation, 1e-9));

    /// <summary>
    /// Age drawn from the exponential distribution of stand ages by inverse transform: age = -R ln(1 - u).
    /// </summary>
    /// <param name="uniformRandom">u: a uniform random number in [0, 1).</param>
    /// <param name="rotation">R: rotation in years.</param>
    public static double AgeFromUniform(double uniformRandom, double rotation) => -rotation * Math.Log(1 - Math.Min(uniformRandom, 1 - 1e-12));

    /// <summary>
    /// Patch size drawn from a truncated power law P(size > s) ~ s^(-beta) by inverse transform. Disturbance patches are
    /// heavy-tailed: many small, a few very large.
    /// </summary>
    /// <param name="uniformRandom">u: a uniform random number in [0, 1).</param>
    /// <param name="exponent">beta: exponent (0.4 for fire, 1.0 for wind).</param>
    /// <param name="minSize">Smallest patch (cells).</param>
    /// <param name="maxSize">Largest patch (cells).</param>
    public static double PatchSizeFromUniform(double uniformRandom, double exponent, double minSize, double maxSize)
    {
        double lo = Math.Pow(minSize, -exponent), hi = Math.Pow(maxSize, -exponent);
        return Math.Pow(lo - uniformRandom * (lo - hi), -1.0 / exponent);
    }

    /// <summary>
    /// Rotation from climate: the disturbance rate 1 / R rises with fuel (rain grows it) and falls with wetness (too wet will not burn),
    /// so it peaks at intermediate rainfall: 1/R = r0 x (1 - exp(-P / P0)) x exp(-P / P1) x warmth.
    /// </summary>
    /// <param name="baseRate">r0: rate at the reference climate.</param>
    /// <param name="rainfall">P: rainfall.</param>
    /// <param name="fuelRainfall">P0: rainfall at which fuel growth saturates (400 mm).</param>
    /// <param name="drynessRainfall">P1: rainfall at which the wet climate stops burning (1500 mm).</param>
    /// <param name="warmth">Warmth factor, 0..1.</param>
    /// <returns>The rotation R in the same time units as 1 / r0.</returns>
    public static double Rotation(double baseRate, double rainfall, double fuelRainfall, double drynessRainfall, double warmth)
    {
        double rate = baseRate * (1 - Math.Exp(-rainfall / Math.Max(fuelRainfall, 1e-9))) * Math.Exp(-rainfall / Math.Max(drynessRainfall, 1e-9)) * warmth;
        return rate <= 1e-12 ? double.PositiveInfinity : 1 / rate;
    }

    /// <summary>Rate of disturbance events on a map: area / (R x mean patch area), a Poisson arrival rate.</summary>
    /// <param name="mapArea">Area of the map (cells).</param>
    /// <param name="rotation">R: rotation in years.</param>
    /// <param name="meanPatchArea">Mean size of a disturbance patch (cells).</param>
    public static double EventRate(double mapArea, double rotation, double meanPatchArea) =>
        mapArea / Math.Max(rotation * meanPatchArea, 1e-9);

    /// <summary>
    /// Weight of a species in establishing on ground of a given maturity: shade-tolerant species grow with maturity, pioneers with
    /// openness: pioneer = 1 + boost (1 - m) x pace, climax = m.
    /// </summary>
    /// <param name="maturity">m: stand maturity 0..1 (see <see cref="Maturity"/>).</param>
    /// <param name="isPioneer">True for a fast, light-demanding species, false for a shade-tolerant one.</param>
    /// <param name="pace">How fast the species lives (0 slow to 1 fast).</param>
    /// <param name="pioneerBoost">Extra weight of pioneers on open ground (3).</param>
    public static double EstablishmentWeight(double maturity, bool isPioneer, double pace, double pioneerBoost) =>
        isPioneer ? 1 + pioneerBoost * (1 - maturity) * pace : maturity;
}

/// <summary>
/// Life strategy trade-offs (P20; Grime 1977 CSR, Westoby 1998 leaf-height-seed). No species is good at everything. Competitors
/// are tall and fast but need rich ground; stress tolerators are slow and frugal; ruderals are short-lived and make many seeds
/// that recolonise disturbed ground fast. A species is a weighting of the three.
/// </summary>
internal static class LifeStrategy
{
    /// <summary>Normalises three raw scores into competitor, stress-tolerator and ruderal weights that sum to 1.</summary>
    /// <param name="competitor">Raw competitor score (height, growth speed).</param>
    /// <param name="stressTolerator">Raw stress-tolerator score (slow growth, long life).</param>
    /// <param name="ruderal">Raw ruderal score (short life, many seeds).</param>
    /// <returns>The three weights (c, s, r).</returns>
    public static (double c, double s, double r) Weights(double competitor, double stressTolerator, double ruderal)
    {
        double sum = Math.Max(competitor + stressTolerator + ruderal, 1e-9);
        return (competitor / sum, stressTolerator / sum, ruderal / sum);
    }

    /// <summary>
    /// Pace of life from lifespan: a short-lived species lives fast. 1 for lifespans at or below the short value, 0 at or above
    /// the long value.
    /// </summary>
    /// <param name="lifespanDays">Lifespan of the plant (days).</param>
    /// <param name="shortLifespan">Lifespan counted as fully fast (about 20 days for grass).</param>
    /// <param name="longLifespan">Lifespan counted as fully slow (about 240 days for a tree).</param>
    public static double Pace(double lifespanDays, double shortLifespan, double longLifespan) =>
        1 - PrincipleMath.InverseLerp(shortLifespan, longLifespan, lifespanDays);
}

/// <summary>
/// Fire spread through fuel (P16; Rothermel 1972). A fire spreads faster the more fuel there is and the more continuous it is, and
/// slower the wetter the fuel; it stops when fuel moisture reaches the moisture of extinction. Fine, dry, continuous fuel (grass)
/// carries fire fastest. Vanilla fire is unchanged in play; this is the generation-time stand-in.
/// </summary>
internal static class FireSpread
{
    /// <summary>
    /// Relative spread rate: fuel load x continuity x (1 - moisture / moisture of extinction), never below 0.
    /// </summary>
    /// <param name="fuelLoad">Fuel per unit area (relative, 0..1).</param>
    /// <param name="continuity">How unbroken the fuel is, 0..1.</param>
    /// <param name="fuelMoisture">Moisture of the fuel, 0..1.</param>
    /// <param name="moistureOfExtinction">Moisture above which fire will not spread (about 0.3 for grass, higher for litter).</param>
    public static double SpreadRate(double fuelLoad, double continuity, double fuelMoisture, double moistureOfExtinction) =>
        fuelLoad * continuity * Math.Max(0, 1 - fuelMoisture / Math.Max(moistureOfExtinction, 1e-9));

    /// <summary>
    /// Stand-in (rule tracked in #363): moisture of the dead fuel on the ground (mass of water per dry mass) from how wet the
    /// ground is, a straight line between two published end values: fuelMoisture = dry + (saturated - dry) x groundMoisture.
    /// Dead fuel really follows the air's humidity and the dry season, and a canopy shelters it; until those are modelled
    /// the yearly ground moisture stands for them.
    /// </summary>
    /// <param name="groundMoisture">Water in the ground, 0 (dry) to 1 (saturated).</param>
    /// <param name="dryFuelMoisture">Fuel moisture on bone-dry ground (about 0.03, air-dry fine fuel).</param>
    /// <param name="saturatedFuelMoisture">Fuel moisture on saturated ground (about 0.35, fibre saturation).</param>
    public static double FuelMoisture(double groundMoisture, double dryFuelMoisture, double saturatedFuelMoisture) =>
        dryFuelMoisture + (saturatedFuelMoisture - dryFuelMoisture) * PrincipleMath.Clamp01(groundMoisture);
}

// =====================================================================================================================
//  E. MOVEMENT
// =====================================================================================================================

/// <summary>
/// Walking cost on a slope (no P-number; Tobler 1993, Minetti et al. 2002). People walk fastest on a slight downhill (about -5
/// percent) and slow down on steeper ground in both directions: W = 6 exp(-3.5 |S + 0.05|) km per hour, with S the grade.
/// The cost of a step is the flat speed divided by the speed on the slope. The game uses a hand-drawn curve of 12 points today.
/// </summary>
internal static class TerrainMovement
{
    /// <summary>
    /// Walking speed on a grade (Tobler's hiking function): 6 exp(-3.5 |S + 0.05|) km per hour.
    /// </summary>
    /// <param name="grade">S: slope in the direction of travel, rise over run (positive uphill).</param>
    /// <param name="peakSpeed">Speed on a gentle downhill, km per hour (6).</param>
    /// <param name="steepnessFactor">How quickly speed falls with grade (3.5).</param>
    /// <param name="bestGrade">Grade at which speed is greatest (-0.05).</param>
    public static double Speed(double grade, double peakSpeed = 6, double steepnessFactor = 3.5, double bestGrade = -0.05) =>
        peakSpeed * Math.Exp(-steepnessFactor * Math.Abs(grade - bestGrade));

    /// <summary>Cost multiplier of a grade: speed on flat ground divided by speed on the grade (1 on flat ground, larger when slower).</summary>
    /// <param name="grade">S: grade of the step.</param>
    public static double CostMultiplier(double grade) => Speed(0) / Math.Max(Speed(grade), 1e-6);
}

/// <summary>
/// Wading: when water is too much for a person on foot (P32; GitHub issue 389). Moving water pushes a wader with a force
/// that grows with depth times speed (the water passing per metre of width), and still water stops them by depth alone. The
/// published limit for adults has both tests: low hazard while depth times speed is under 0.6 m^2 / s and depth is under 1.2 m
/// (Australian Rainfall and Runoff 2019, Book 6 Chapter 7, Table 6.7.1, after Cox, Shand and Blacka 2010; the same two values
/// end hazard class H3 in Australian Disaster Resilience Guideline 7-3, Flood Hazard, 2017, Table 2). 0.8 m^2 / s is the
/// working limit for trained people in the same table. Both sources also limit speed alone (3.0 and 2.0 m / s, at depths under
/// 0.3 m); that test is not used here.
/// </summary>
internal static class Wading
{
    /// <summary>Depth (m) above which still or moving water is unsafe for an adult to wade (published, see the class).</summary>
    public const double AdultDepthLimit = 1.2;

    /// <summary>Depth times speed (m^2 / s) above which moving water is unsafe for an adult to wade (published, see the class).</summary>
    public const double AdultFlowLimit = 0.6;

    /// <summary>
    /// How close water is to the limit of safe wading: the larger of depth / depth limit and depth x speed / flow limit. Below 1
    /// it can be waded; at 1 or more it is too deep or too strong. Still water (speed 0) is judged by its depth alone.
    /// A limit of 0 or less switches that test off (no water is then deep by it), it does not make all water deep.
    /// </summary>
    /// <param name="depth">Water depth d (m).</param>
    /// <param name="speed">Water speed u (m / s); 0 in still water.</param>
    /// <param name="depthLimit">Depth limit (m), <see cref="AdultDepthLimit"/>.</param>
    /// <param name="flowLimit">Depth times speed limit (m^2 / s), <see cref="AdultFlowLimit"/>.</param>
    /// <returns>0 on dry ground; 1 at either limit.</returns>
    public static double Hazard(double depth, double speed, double depthLimit = AdultDepthLimit, double flowLimit = AdultFlowLimit)
    {
        if (depth <= 0) return 0;
        double byDepth = depthLimit > 0 ? depth / depthLimit : 0;
        double byFlow = flowLimit > 0 ? depth * Math.Max(speed, 0) / flowLimit : 0;
        return Math.Max(byDepth, byFlow);
    }
}

// =====================================================================================================================
//  F. OTHER PROCESSES NAMED IN THE DESIGN DOCS (small, for completeness)
// =====================================================================================================================

/// <summary>
/// Other natural laws the design documents name for features not yet built (FEATURE-REGIONS.md section 11).
/// </summary>
internal static class FeatureProcesses
{
    /// <summary>
    /// Share of an iceberg's height above the water (Archimedes): 1 - rho_ice / rho_water, about one tenth.
    /// </summary>
    public static double IceFreeboardShare() => 1 - PhysicalConstants.IceDensity / PhysicalConstants.WaterDensity;

    /// <summary>Depth of a simple impact crater: about one fifth of its width (a rim raised, floor shattered).</summary>
    /// <param name="craterWidth">Width of the crater (m).</param>
    /// <param name="depthToWidth">Depth to width ratio (0.2).</param>
    public static double SimpleCraterDepth(double craterWidth, double depthToWidth = 0.2) => craterWidth * depthToWidth;

    /// <summary>
    /// Whether a fall of dunes lies at rest: dune faces stay below the angle of repose of sand (about 34 degrees).
    /// </summary>
    /// <param name="grade">Rise over run of the dune face.</param>
    /// <param name="reposeAngleDegrees">Angle of repose of dry sand.</param>
    public static bool DuneFaceStable(double grade, double reposeAngleDegrees = 34) =>
        SlopeStability.AngleDegrees(grade) <= reposeAngleDegrees;
}

// =====================================================================================================================
//  G. MAP SCALE
// =====================================================================================================================

/// <summary>
/// Landscape scale (issue 388, owner decisions 2026-12-23): how long a real feature is drawn on the map. Not a natural law
/// but the map's one law of generalisation, as on a printed map: small things keep their real size and large things are
/// shortened, more the larger they are, so one map holds several distinct areas. It shortens lengths only: it rescales no
/// physical magnitude and scales no slope itself, and a feature's heights follow its own shortened lengths. A river keeps
/// its real depth, speed and bed slope and only its width is shortened (owner, 2026-12-24): a channel's depth and bed slope
/// are those of the real river whose width it is drawn from (<see cref="RealLength"/>), the same at every scale.
/// <para>
/// One curve for every feature that is given a real size: a length up to the true-scale length L0 is drawn as it is, and a
/// longer one as L0 (L / L0)^p. The exponent p follows from the scale the player chose, 1 : R, by asking that a whole world
/// tile (the spacing T between tile centres) is drawn T / R long: p = ln((T / R) / L0) / ln(T / L0). At 1 : 1 p is 1 and
/// nothing is shortened. The curve depends on no map size, so a larger map holds more, not larger, features.
/// </para>
/// </summary>
internal static class LandscapeScale
{
    /// <summary>R of the scale 1 : R at which nothing is shortened: true scale.</summary>
    public const double TrueScaleRatio = 1;

    /// <summary>
    /// The exponent p of the curve: 1 at true scale (<see cref="TrueScaleRatio"/> or less), falling toward 0 as the ratio grows; 0 when the
    /// ratio would draw a whole tile no longer than the true-scale length.
    /// </summary>
    /// <param name="tileMetres">T, the real distance between neighbouring world tile centres (m).</param>
    /// <param name="ratio">R of the landscape scale 1 : R the player chose (1 = true scale).</param>
    /// <param name="trueScaleMetres">L0, the longest real length drawn at its real size (m).</param>
    public static double Exponent(double tileMetres, double ratio, double trueScaleMetres)
    {
        if (ratio <= TrueScaleRatio || trueScaleMetres <= 0 || tileMetres <= trueScaleMetres)
            return 1;
        return PrincipleMath.Clamp01(Math.Log(tileMetres / ratio / trueScaleMetres) / Math.Log(tileMetres / trueScaleMetres));
    }

    /// <summary>
    /// The length on the map (metres of map; divide by the metres per cell for cells) of a feature whose real length is
    /// <paramref name="realMetres"/>: the real length up to <paramref name="trueScaleMetres"/>, L0 (L / L0)^p beyond it.
    /// Never longer than the real length, and never shorter than a shorter feature's.
    /// </summary>
    /// <param name="realMetres">L, the feature's real length (m).</param>
    /// <param name="tileMetres">T, the real distance between neighbouring world tile centres (m).</param>
    /// <param name="ratio">R of the landscape scale 1 : R the player chose (1 = true scale).</param>
    /// <param name="trueScaleMetres">L0, the longest real length drawn at its real size (m).</param>
    public static double MapLength(double realMetres, double tileMetres, double ratio, double trueScaleMetres)
    {
        if (realMetres <= trueScaleMetres || trueScaleMetres <= 0)
            return realMetres;
        return trueScaleMetres * Math.Pow(realMetres / trueScaleMetres, Exponent(tileMetres, ratio, trueScaleMetres));
    }

    /// <summary>
    /// R of the scale 1 : R that applies: the player's choice, or the default while none has been made, kept between true
    /// scale and the strongest scale on offer.
    /// </summary>
    /// <param name="chosen">R the player chose, or <paramref name="notChosen"/>.</param>
    /// <param name="notChosen">The value that stands for "no choice made".</param>
    /// <param name="defaultRatio">R that applies while no choice has been made.</param>
    /// <param name="strongestRatio">The largest R on offer.</param>
    public static double ChosenRatio(double chosen, double notChosen, double defaultRatio, double strongestRatio)
    {
        double ratio = chosen == notChosen ? defaultRatio : chosen;
        return ratio < TrueScaleRatio ? TrueScaleRatio : (ratio > strongestRatio ? strongestRatio : ratio);
    }

    /// <summary>
    /// The real length (metres) of a feature drawn <paramref name="mapMetres"/> long: the inverse of <see cref="MapLength"/>.
    /// Where the scale is so strong that every long feature is drawn at the true-scale length (exponent 0) there is no
    /// inverse, and the drawn length is returned.
    /// </summary>
    /// <param name="mapMetres">The feature's length on the map (m of map).</param>
    /// <param name="tileMetres">T, the real distance between neighbouring world tile centres (m).</param>
    /// <param name="ratio">R of the landscape scale 1 : R the player chose (1 = true scale).</param>
    /// <param name="trueScaleMetres">L0, the longest real length drawn at its real size (m).</param>
    public static double RealLength(double mapMetres, double tileMetres, double ratio, double trueScaleMetres)
    {
        if (mapMetres <= trueScaleMetres || trueScaleMetres <= 0)
            return mapMetres;
        double p = Exponent(tileMetres, ratio, trueScaleMetres);
        return p <= 0 ? mapMetres : trueScaleMetres * Math.Pow(mapMetres / trueScaleMetres, 1.0 / p);
    }

    /// <summary>
    /// The water a river carries through its drawn width. The model's discharge is relative: it is the water of a river whose
    /// real width is its drawn width. A river keeps its real depth and speed and only its width is shortened, so each metre of
    /// its drawn width carries what a metre of the real river carries, and the whole drawn river carries the relative water
    /// times real width over drawn width. For a channel drawn at its real size that is the relative water itself. (All of the
    /// real river's water would be that factor squared; it does not pass through the drawn width.)
    /// </summary>
    /// <param name="relativeWater">The model's relative discharge of the channel.</param>
    /// <param name="realWidth">The real width (m) of the river the channel stands for.</param>
    /// <param name="drawnWidth">The width (m of map) the channel is drawn.</param>
    public static float WaterThroughDrawnWidthFloat(float relativeWater, float realWidth, float drawnWidth) =>
        drawnWidth <= 0f || realWidth <= drawnWidth ? relativeWater : relativeWater * (realWidth / drawnWidth);

    /// <summary>Float result of <see cref="RealLength"/> for the terrain core (rounded once, then used in single precision; #262).</summary>
    public static float RealLengthFloat(double mapMetres, double tileMetres, double ratio, double trueScaleMetres) =>
        (float)RealLength(mapMetres, tileMetres, ratio, trueScaleMetres);

    /// <summary>Float twin of <see cref="MapLength"/> for the terrain core, which works in single precision (#262).</summary>
    public static float MapLengthFloat(float realMetres, float tileMetres, float ratio, float trueScaleMetres) =>
        (float)MapLength(realMetres, tileMetres, ratio, trueScaleMetres);
}
