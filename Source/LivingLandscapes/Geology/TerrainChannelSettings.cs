using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Noise;

namespace LivingLandscapes.Geology;

/// <summary>How much of the rain a biome's ground absorbs before water runs off (0..1 of the climate wetness).</summary>
public class BiomeAbsorption
{
    public string biome;
    public float absorption;
}

/// <summary>Channel settings (part of <see cref="GeologyGenerationExtension"/>). Discharge in map cells of runoff.</summary>
public class TerrainChannelSettings
{
    /// <summary>
    /// The ground absorbs water first: runoff per cell is the climate wetness (from rainfall) above what the ground
    /// absorbs, as a share of what is left: (climate - absorption) / (1 - absorption). Absorption by biome (defName);
    /// <see cref="absorption"/> for biomes not listed. Only runoff gathers into channels.
    /// </summary>
    public float absorption = 0.3f;
    public List<BiomeAbsorption> biomeAbsorption = new List<BiomeAbsorption>();

    /// <summary>
    /// Channel heads (Montgomery and Dietrich 1988; Dietrich and Dunne 1993): above them water moves through saturated
    /// ground without banks (seeps, valley-head marsh); a channel begins where the water exceeds what that ground can
    /// carry. The seep's capacity, as the width of channel its discharge would fill, at the map's median channel slope.
    /// Moving water carries only the excess, so it starts one cell wide below a seep and widens as water gathers.
    /// </summary>
    public float seepCapacityWidth = 2f;

    /// <summary>
    /// Where the rain runs off (<see cref="GroundRunoff"/>, #216): the share of its infiltration capacity the hardest rock loses
    /// (soil takes water in, hard rock sheds it), and the slope (height per cell) at which infiltration halves (water on steep
    /// ground has little time to soak in). The climate still decides how much runs off; these only decide where.
    /// </summary>
    public float rockAbsorptionLoss = 0.6f;
    public float slopeAbsorptionHalf = 0.6f;

    /// <summary>
    /// How the seep's capacity changes with slope: capacity x (median slope / slope)^exponent, within the range. Gentle
    /// valley floors hold wide marshes and need much more water before a channel forms; steep hollows channel sooner
    /// (source area falls with gradient, about A ~ S^-2 in the field data).
    /// </summary>
    public float seepSlopeExponent = 2f;
    public FloatRange seepSlopeFactor = new FloatRange(0.25f, 4f);

    public float AbsorptionOf(string biome)
    {
        float absorbed = absorption;
        foreach (BiomeAbsorption b in biomeAbsorption)
        {
            if (b.biome == biome)
                absorbed = b.absorption;
        }
        return absorbed;
    }

    public float RunoffOf(float climate, string biome)
    {
        float absorbed = AbsorptionOf(biome);
        return Principles.WaterBalance.RunoffShareFloat(climate, absorbed);
    }

    /// <summary>A channel starts where the discharge (drainage area times climate, plus inflow) reaches this.</summary>
    public float channelDischarge = 1500f;

    /// <summary>
    /// Hydraulic geometry: a channel at true scale is this × √discharge cells wide. Width as drawn and depth come from
    /// <see cref="Geometry"/>: every channel has the real depth of the real river that carries its water, and a river wider
    /// than the true-scale length is drawn narrower (issue 388). A world river's inflow is the discharge that gives vanilla's width for its class (drawn at the landscape
    /// scale by <see cref="RiverNetworkSettings.WorldRiverWidth"/>), so vanilla's class scales the river, nothing else.
    /// </summary>
    public float widthPerSqrtDischarge = 0.04f;
    public float minWidth = 1f;

    /// <summary>
    /// On a tile without a world river the map's own channels carry the tile's world flow (<see cref="WorldFlow"/>): the
    /// largest gets the share of a creek that flow is (vanilla ends a creek below its degrade threshold), the others keep
    /// their share of it, and none is wider than this (set when a world creek was drawn 3 cells wide; the
    /// landscape scale now draws a creek at its real width, and this cap has not been revisited: issue 391).
    /// </summary>
    public float maxWidthWithoutWorldRiver = 2.5f;

    /// <summary>
    /// Transmission loss: a channel loses water into its bed, this much discharge per cell of length and cell of width,
    /// times the biome's absorption. Small streams shrink and sink into seeps; rivers lose a negligible share. World
    /// rivers keep the width the world gives them.
    /// </summary>
    public float transmissionLoss = 6f;
    public float minDepth = 0.15f;

    /// <summary>
    /// A real river's mean depth: depth (m) = this x Q^<see cref="realDepthExponent"/>, Q the river's real discharge in m^3 / s
    /// (the law and the default: <see cref="Principles.HydraulicGeometry.RealDepthForWidth(double, double, double)"/>). The depth
    /// of every channel on the map and a world river's graded slope use it.
    /// </summary>
    public float realDepthCoefficient = (float)Principles.HydraulicGeometry.RealDepthCoefficient;

    /// <summary>
    /// How fast a real river's depth grows with its discharge (default <see cref="Principles.HydraulicGeometry.RealDepthExponent"/>,
    /// owner 2026-12-25, issue 398). Above 0.3 a wider river also falls more gently; at 0.3 every river falls at the same rate
    /// (issue 399).
    /// </summary>
    public float realDepthExponent = (float)Principles.HydraulicGeometry.RealDepthExponent;

    /// <summary>
    /// The channel geometry of the map being generated: this tuning's hydraulic geometry at the landscape scale the player
    /// chose, bound by <see cref="GeologyGenerationExtension.BindChannelGeometry"/> before a map's channels are made. Not
    /// set (a unit test, a tool): true scale, the plain hydraulic geometry.
    /// </summary>
    internal ChannelGeometry Geometry
    {
        get => geometry ??= ChannelGeometry.TrueScale(widthPerSqrtDischarge, 1f, realDepthCoefficient, realDepthExponent);
        set => geometry = value;
    }

    private ChannelGeometry geometry;

    /// <summary>
    /// Stream power scour: depth is multiplied by (slope / the map's median channel slope)^this, within the range, so
    /// steep reaches scour deep threads and flat reaches shoal.
    /// </summary>
    public float scourExponent = 0.25f;
    public FloatRange scourRange = new FloatRange(0.7f, 1.4f);

    /// <summary>
    /// Noise, as vanilla's river: width varies along the channel, depth in patches (vanilla's "shallowizer"), and the
    /// bank line cell by cell. Amplitudes are shares; wavelengths in cells.
    /// </summary>
    public float widthNoise = 0.15f;
    public float widthNoiseWavelength = 40f;
    public float depthNoise = 0.35f;

    /// <summary>
    /// Shoals (vanilla's "shallowizer"): where a second, slower noise passes the threshold the bed rises toward the
    /// surface, leaving this share of the depth, so wide deep rivers break into deep pools and shallow fords. Only in
    /// channels at least <see cref="minShoalWidth"/> cells wide; wavelength in cells.
    /// </summary>
    public float shoalShare = 0.2f;
    public float shoalThreshold = 0.05f;
    public float shoalWavelength = 26f;
    public float minShoalWidth = 5f;
    public float depthNoiseWavelength = 18f;
    public float bankNoise = 0.2f;
    public float bankNoiseWavelength = 6f;

    /// <summary>Steps up and down a channel over which its flow direction is averaged (D8 steps are 45 degrees apart).</summary>
    public int flowSmoothingSteps = 3;

    /// <summary>
    /// A world river rising on the map (headwater) is fed by springs over this share of the water regime's centre
    /// hollow (<see cref="WaterRegimeDef.centreRadiusShare"/>), so its source is a lake rather than a point.
    /// </summary>
    public float sourceRadiusShare = 0.5f;

    /// <summary>
    /// Relief (metres) of the low swells and swales on a headwater hollow's floor, which the water divides around.
    /// Wavelength in cells.
    /// </summary>
    public float hollowSwellRelief = 1.5f;
    public float hollowSwellWavelength = 24f;

    /// <summary>
    /// Bars (deposition): where a channel's stream power per unit width falls below its average over the reach
    /// upstream (the channel widens or flattens), sediment settles. Share of the drop, times the regimes' deposition
    /// nudge and <see cref="deposition"/>, from <see cref="barThreshold"/> up builds a bar in mid-channel: elongated
    /// along the flow (<see cref="barLengthWidths"/> and <see cref="barWidthShare"/> of the channel), outline warped
    /// by noise, crest from the bed (at the threshold) to <see cref="barRise"/> above the water (at the full drop):
    /// high bars are islands, low ones fords. Only in channels at least <see cref="minBarChannelWidth"/> wide, with
    /// bars at least one bar length apart.
    /// </summary>
    public float deposition = 1f;
    public float barThreshold = 0.35f;

    /// <summary>The in-channel deposit per width at this quantile of the map's channel cells counts as a typical bar-forming deposit.</summary>
    public float barReferenceShare = 0.75f;
    public float barLengthWidths = 2f;
    public float barWidthShare = 0.5f;
    public float barRise = 1.2f;
    public float minBarChannelWidth = 6f;

    /// <summary>A headwater's springs pool where the filled surface lies more than this (metres) above the ground.</summary>
    public float springLakeDepth = 0.1f;

    /// <summary>
    /// Standing water (<see cref="Standing"/>) needs the level to lie more than the channel's depth plus this (metres) above the
    /// bed: below it the water is the channel's own, above it a still body.
    /// </summary>
    public float standingTolerance = 0.05f;

    /// <summary>
    /// Flow spreading (step 3): how readily water divides where the ground falls away two ways. Higher is more
    /// single-thread; regimes divide it by their spread nudge (braided reaches, deltas and wetlands spread more).
    /// </summary>
    public float spreadExponent = 6f;

    /// <summary>
    /// Tolerant routing (P3, P4, P5): a river is water with a surface, not a line. Besides the steepest way, a neighbour can take
    /// water if its ground lies within depthTolerance of the river's depth above the steepest way's (the river's own depth is how
    /// far it can stray from the ideal path), and if it turns no sharper than the flow allows: bends are at least
    /// bendRadiusWidths channel widths in radius, read over momentumCells cells, so the cone of reachable ways is 45 degrees (the
    /// grid's step) plus momentumCells / (bendRadiusWidths x width) radians. The ways share the water by Manning conveyance,
    /// K = h^(5/3) x sqrt(slope), h the depth the river keeps over each.
    /// Only within the backwater of base level (Chatanantavet et al. 2012; Ganti et al. 2016): where the water surface is held up
    /// by the sea or a lake, the flow slows and spreads; upstream it runs at normal depth in its channel. The backwater reaches
    /// about depth / slope from the mouth, i.e. to where the river stands backwaterDepths of its own depth above the level of
    /// the water it drains to.
    /// </summary>
    public bool tolerantRouting = true;


    public float backwaterDepths = 1f;

    /// <summary>
    /// How far a river's water must stand above the lowest ground, or standing water, just outside its bank, in the river's own depths, before it leaves
    /// its bed there (<see cref="Principles.Backwater.Superelevation"/>, <see cref="Principles.Backwater.Avulses"/>): about 1 flow
    /// depth, 0.5 to 1 after Ganti (as cited in the equations file). Lower: rivers break out more readily (owner 2026-12-28, issue #403).
    /// </summary>
    public float avulsionSuperelevation = 1f;
    public float depthTolerance = 1f;
    public float bendRadiusWidths = 2.5f;
    public float momentumCells = 4f;


    /// <summary>
    /// Confinement field for the channel regimes: the valley floor is ground no higher than this (metres) above the
    /// water, measured across the channel up to this many channel widths each side.
    /// </summary>
    public float valleyFloorHeight = 1.5f;
    public float maxConfinementWidths = 8f;

    /// <summary>
    /// A world river takes the course the erosion model gave it: routing sees a trench this deep (metres) and wide (cells, each side)
    /// along it. On steep ground the valley is already there and this changes nothing; on flat ground, where micro-relief would
    /// steer the river along the map edge or into a hollow, it keeps the river on the way the model drained it.
    /// </summary>
    public float worldCourseTrench = 0.5f;
    public float worldCourseTrenchWidth = 3f;

    /// <summary>
    /// A world river's entry on the map must lie within this cosine of the direction the world says it comes from
    /// (seen from where the rivers meet); otherwise the river enters at the edge facing that neighbour instead.
    /// </summary>
    public float entryAgreement = 0.5f;

    /// <summary>
    /// Micro-relief (metres, wavelength in cells) added to the ground before routing water: the same on every call, so
    /// the drainage a map is planned with is the drainage it is built with.
    /// </summary>
    public float flatNoise = 0.08f;
    public float flatNoiseWavelength = 9f;
    public int flatNoiseSeed = 4711;

    /// <summary>Sediment budget and floodplain deposits (<see cref="Sediment"/>).</summary>
    public SedimentSettings sediment = new SedimentSettings();

    /// <summary>Junctions of moving water: slow zones, bars on the tributary's side and scour holes (<see cref="Confluences"/>, #20).</summary>
    public ConfluenceSettings confluences = new ConfluenceSettings();

    /// <summary>Deposits raising the ground between routing passes (P7 feedback, <see cref="FeedbackSettings"/>).</summary>
    public FeedbackSettings feedback = new FeedbackSettings();

    /// <summary>Impact of turned water on the ground ahead: deflect or erode (P6, <see cref="ImpactSettings"/>).</summary>
    public ImpactSettings impact = new ImpactSettings();

    /// <summary>Meander planform and oxbows (<see cref="Meanders"/>).</summary>
    public MeanderSettings meander = new MeanderSettings();

    /// <summary>Gradient (metres per cell) across filled hollows, so water crosses them toward the spill point.</summary>
    public float fillGradient = 1e-3f;
}
