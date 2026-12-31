namespace LivingLandscapes.Geology;

/// <summary>
/// What the banks of a river withstand before the water moves them, by the ground they are made of (issue 390, owner 2026-12-31: "Adopt, by local
/// ground"). A river widens until its water just presses them to that limit (<see cref="Principles.BankLimitedRiver"/>): strong banks make it narrow and
/// deep, weak ones wide and shallow. Hard rock and tree roots have measured laws of their own (<see cref="Principles.HydraulicGeometry"/>).
/// Set in XML on the LL_Landform layer.
/// </summary>
public class BankStrengthSettings
{
    /// <summary>
    /// Critical stress (Pa) of soil: the mod's value for cohesive ground (<see cref="Principles.BankStress.SoilResistance"/>). Rivers are planned on
    /// it, before the ground beside them is known; soft rock counts as soil, since studies found no narrowing in it. 0 turns the law off: width
    /// and depth then follow from the flow alone, and every river falls at one slope.
    /// </summary>
    public float soil = (float)Principles.BankStress.SoilResistance;

    /// <summary>
    /// Critical stress (Pa) of the sand and mud a river lays: 8, the value Dunne and Jerolmack (2020) use for every river with a fine bed. Loose
    /// sand alone would withstand 0.3, but real sandy banks are held by the mud and damp in them.
    /// </summary>
    public float sandAndMud = 8f;

    /// <summary>
    /// Median size (mm) of the gravel rivers carry: it sets their slope (Parker and others 2007) and what gravel banks withstand (the Shields
    /// criterion). A stand-in for the grain the land upstream would give (issue 399); the law was measured on 27 to 168 mm.
    /// </summary>
    public float gravelMillimetres = 30f;

    /// <summary>Critical stress (Pa) of a river's own deposits by their mean grain index, from sand and mud (<paramref name="sandIndex"/> and below) to gravel.</summary>
    public float OfDeposit(float grain, float sandIndex, float gravelIndex)
    {
        double d = gravelMillimetres / 1000.0, gravel = Principles.BankStress.ShieldsCriticalStress(d, Principles.BankStress.ShieldsParameter(d));
        return Principles.PrincipleMath.LerpClampedFloat(sandAndMud, (float)gravel, gravelIndex <= sandIndex ? 0f : (grain - sandIndex) / (gravelIndex - sandIndex));
    }
}
