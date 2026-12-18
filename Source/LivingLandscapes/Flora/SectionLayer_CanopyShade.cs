using RimWorld;
using UnityEngine;
using Verse;

namespace LivingLandscapes.Flora;

/// <summary>
/// One light map, drawn (P12, issue 88): the ground under tree crowns is dimmed by a dark layer drawn just below the lowest tree
/// sprites, so the crowns, which stand in the sun, are not darkened by their own shade, while the ground, low plants, items and
/// pawns beneath them are. The strength is the same share the ground glow loses (1 - transmittance, see
/// <see cref="MapComponent_Ecology.TransmittanceAt"/>) times <see cref="PlantEcologyDef.visualShadeScale"/>. Night and day
/// stay vanilla's: the lighting overlay above the trees still darkens everything at night and dims it with the sky.
/// A tree mod that lifts trees above pawns (Better Trees, "render trees over pawns") lifts the shade layer with them.
/// </summary>
public class SectionLayer_CanopyShade : SectionLayer
{
    private static Material material;
    private static float altitude;
    private static int altitudeFrame = -1;

    public SectionLayer_CanopyShade(Section section) : base(section)
    {
        relevantChangeTypes = (ulong)MapMeshFlagDefOf.GroundGlow | (ulong)MapMeshFlagDefOf.Roofs;
    }

    private static Material Material => material ??= MaterialPool.MatFrom(BaseContent.BlackTex, ShaderDatabase.Transparent, Color.white);

    /// <summary>Just below the lowest layer any shade-casting plant is drawn on (half a layer step under it).</summary>
    private static float ShadeAltitude()
    {
        if (altitudeFrame == Time.frameCount)
            return altitude;
        altitudeFrame = Time.frameCount;
        AltitudeLayer lowest = AltitudeLayer.LightingOverlay;
        foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
        {
            if (def.plant != null && def.altitudeLayer < lowest && PlantHabitat.For(def).shadeCast > 0f)
                lowest = def.altitudeLayer;
        }
        altitude = lowest.AltitudeFor() - Altitudes.AltInc * 0.5f;
        return altitude;
    }

    public override void Regenerate()
    {
        LayerSubMesh mesh = GetSubMesh(Material);
        mesh.Clear(MeshParts.All);
        CellRect rect = section.CellRect;
        rect.ClipInsideMap(Map);
        float scale = PlantEcologyDef.Current.visualShadeScale;
        float y = ShadeAltitude();
        RoofGrid roofs = Map.roofGrid;
        // Cell shade at the four corners of each cell: the mean of the cells that meet there, so the dimming is smooth.
        float Shade(int x, int z)
        {
            var c = new IntVec3(x, 0, z);
            if (!c.InBounds(Map) || roofs.Roofed(c))
                return 0f;
            return (1f - MapComponent_Ecology.TransmittanceAt(Map, c)) * scale;
        }
        int width = rect.Width + 1;
        var corner = new float[width * (rect.Height + 1)];
        for (int z = rect.minZ; z <= rect.maxZ + 1; z++)
        {
            for (int x = rect.minX; x <= rect.maxX + 1; x++)
                corner[(z - rect.minZ) * width + x - rect.minX] = (Shade(x - 1, z - 1) + Shade(x, z - 1) + Shade(x - 1, z) + Shade(x, z)) * 0.25f;
        }
        for (int z = rect.minZ; z <= rect.maxZ; z++)
        {
            for (int x = rect.minX; x <= rect.maxX; x++)
            {
                int i = (z - rect.minZ) * width + x - rect.minX;
                float bl = corner[i], br = corner[i + 1], tl = corner[i + width], tr = corner[i + width + 1];
                if (bl <= 0.004f && br <= 0.004f && tl <= 0.004f && tr <= 0.004f)
                    continue;
                int first = mesh.verts.Count;
                mesh.verts.Add(new Vector3(x, y, z));
                mesh.verts.Add(new Vector3(x, y, z + 1));
                mesh.verts.Add(new Vector3(x + 1, y, z + 1));
                mesh.verts.Add(new Vector3(x + 1, y, z));
                foreach (float s in new[] { bl, tl, tr, br })
                {
                    mesh.colors.Add(new Color32(0, 0, 0, (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(s))));
                    mesh.uvs.Add(new Vector3(0.5f, 0.5f, 0f));
                }
                mesh.tris.Add(first);
                mesh.tris.Add(first + 1);
                mesh.tris.Add(first + 2);
                mesh.tris.Add(first);
                mesh.tris.Add(first + 2);
                mesh.tris.Add(first + 3);
            }
        }
        if (mesh.verts.Count > 0)
            mesh.FinalizeMesh(MeshParts.Verts | MeshParts.Tris | MeshParts.Colors | MeshParts.UVs1);
    }
}
