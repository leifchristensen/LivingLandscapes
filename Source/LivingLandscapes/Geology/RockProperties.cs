using Verse;

namespace LivingLandscapes.Geology;

/// <summary>
/// How a natural rock type behaves in the geology, set on its ThingDef in XML (vanilla rocks are patched in
/// <c>1.7/Patches/RockProperties.xml</c>). Rocks from other mods without it get middle values.
/// </summary>
public class RockProperties : DefModExtension
{
    /// <summary>Resistance to erosion, 0..1: hard beds stand as ridges, narrows and spires; soft beds wear into valleys.</summary>
    public float strength = 0.6f;

    /// <summary>How easily water dissolves it, 0..1; reserved for cave routing.</summary>
    public float solubility;

    /// <summary>
    /// Silt and clay in the soil that forms on it, as a share of the grains (owner 2026-12-30; judged from the USDA's soil series, a
    /// middle of a wide range). Unknown rocks: 0.5, too coarse for rich soil (<see cref="RichSoil"/>).
    /// </summary>
    public float siltAndClay = 0.5f;

    /// <summary>
    /// Igneous or metamorphic rock (granite, marble, slate): banks of it narrow a river. Soft sedimentary rock showed no difference from
    /// loose ground (owner 2026-12-30, issue 447). Unknown rocks: no.
    /// </summary>
    public bool narrowsRivers;

    private static readonly RockProperties Default = new RockProperties();

    public static RockProperties Of(ThingDef rock) => rock?.GetModExtension<RockProperties>() ?? Default;
}
