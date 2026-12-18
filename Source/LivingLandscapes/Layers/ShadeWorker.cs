using LivingLandscapes.Environment;
using LivingLandscapes.Flora;
using UnityEngine;
using Verse;

namespace LivingLandscapes.Layers;

/// <summary>
/// Dev view (on demand): canopy shade 0..1 cast by the plants standing now, as the plant ecology keeps it live
/// (<see cref="MapComponent_Ecology.ShadeAt"/>). Not computed where the ecology is off.
/// </summary>
public class ShadeWorker : EnvironmentLayerWorker
{
    public override float[] Compute(EnvironmentContext context)
    {
        var ecology = context.Map.GetComponent<MapComponent_Ecology>();
        if (ecology == null || !ecology.Ready)
            return null;
        var shade = new float[context.CellCount];
        for (int i = 0; i < shade.Length; i++)
            shade[i] = ecology.ShadeAt(i);
        return shade;
    }

    /// <summary>Radius (cells) over which a plant's shade spreads: its habitat's, or its stratum's typical crown (never its drawn size, #166).</summary>
    public static float ShadeRadius(PlantHabitat habitat) => ShadeRadiusRules.Radius(habitat.shadeRadius, habitat.stratum == PlantStratum.Canopy);
}
