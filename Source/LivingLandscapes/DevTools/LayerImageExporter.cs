using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LivingLandscapes.Environment;
using RimWorld;
using LivingLandscapes.Geology;
using LivingLandscapes.Overlay;
using UnityEngine;
using Verse;

namespace LivingLandscapes.DevTools;

/// <summary>
/// Writes every layer of a map to a PNG (its overlay style, or a grey ramp for layers without one; water tinted
/// blue; north up), a plain map of rock and terrain, and a text summary, so the fields can be inspected without
/// plants, fog or UI in the way.
/// </summary>
public static class LayerImageExporter
{
    private const int PixelsPerCell = 4;
    private static readonly Color WaterTint = new Color(0.2f, 0.45f, 0.95f);
    private static readonly Color CliffMark = new Color(0.55f, 0.05f, 0.05f);
    private static readonly Color StepsMark = Color.white;

    public static string Folder => Path.Combine(GenFilePaths.SaveDataFolderPath, "LivingLandscapes", "Exports");

    public static void ExportAll(Map map)
    {
        var environment = map.GetComponent<MapComponent_Environment>();
        if (environment == null)
            return;
        Directory.CreateDirectory(Folder);
        var summary = new StringBuilder();
        summary.AppendLine(BuildStamp.Text);
        // The test switches this map was generated with, so a report never depends on what a default happens to be.
        // binding and region are fixed until the curved-river orders add their switches (phase 2 design, section 0).
        // The landscape scale the map was made at (1 : scale; the player's setting or -ll-scale), so every summary records it.
        float scale = EnvironmentLayerDefOf.LL_Landform?.GetModExtension<Geology.GeologyGenerationExtension>()?.scale.Ratio ?? float.NaN;
        summary.AppendLine($"flags: corridor=on binding=on region=wide features={(FeatureSwitches.On ? "on" : "off")} scale={scale.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} banks={(Geology.GeologyGenerationExtension.BankLawOff ? "off" : "on")}");
        summary.AppendLine($"map {map} | biome {map.Biome?.defName} | size {map.Size.x}x{map.Size.z} | tile {map.Tile} | hilliness {map.TileInfo?.hilliness} | rainfall {map.TileInfo?.rainfall:F0} mm");
        foreach (EnvironmentLayerDef layer in EnvironmentLayerOrder.Sorted)
        {
            if (layer.onDemand)
                environment.ComputeOnDemand(layer);
            if (!environment.TryGetGrid(layer, out EnvironmentGrid grid))
                continue;
            string path = Path.Combine(Folder, $"{layer.defName}.png");
            bool markCliffs = layer == EnvironmentLayerDefOf.LL_Height || layer == EnvironmentLayerDefOf.LL_Landform;
            OverlayProperties style = layer.overlay?.ResolveFor(grid.ToArray(), grid.Min, grid.Max) ?? GreyRamp(grid.Min, grid.Max);
            float[] opacity = style.opacityLayer != null && environment.TryGetGrid(style.opacityLayer, out EnvironmentGrid opacityGrid)
                ? opacityGrid.ToArray()
                : null;
            List<(float[] weights, Color color)> outlines = style.regionOutlines && environment.PlannedRegions is { } regions
                ? regions.Outlined.Select(row => (regions.RelativeWeights(row), FeatureTypeColours.OutlineOf(row.region.type))).ToList()
                : null;
            Export(map, grid, style, path, markCliffs, opacity, outlines);
            if (GenCommandLine.CommandLineArgPassed("ll-export-raw"))
                ExportRaw(grid.ToArray(), Path.Combine(Folder, $"{layer.defName}.f32"));
            summary.AppendLine($"{layer.defName}: min {grid.Min:F3} max {grid.Max:F3} {layer.unit} -> {path}");
        }
        // The land's relief without the water's depth: channel beds, scour holes and lake floors are left out (the test
        // battery's relief check reads this line), also where a river bed stands dry on an ordinary day (owner 2027-01-02): that has its own line.
        if (environment.TryGetGrid(EnvironmentLayerDefOf.LL_Landform, out EnvironmentGrid landform)
            && environment.TryGetGrid(EnvironmentLayerDefOf.LL_SurfaceWater, out EnvironmentGrid water))
        {
            float lo = float.MaxValue, hi = float.MinValue, bedLo = float.MaxValue, bedHi = float.MinValue;
            for (int i = 0; i < landform.Count; i++)
            {
                if (water[i] > 0f)
                    continue;
                if (environment.PlannedRivers?.DryBed(i) == true)
                {
                    bedLo = System.Math.Min(bedLo, landform[i]);
                    bedHi = System.Math.Max(bedHi, landform[i]);
                    continue;
                }
                lo = System.Math.Min(lo, landform[i]);
                hi = System.Math.Max(hi, landform[i]);
            }
            if (lo <= hi)
                summary.AppendLine($"LL_Landform dry ground: min {lo:F3} max {hi:F3} m");
            if (bedLo <= bedHi)
                summary.AppendLine($"LL_Landform dry river bed: min {bedLo:F3} max {bedHi:F3} m");
        }
        summary.AppendLine($"layers hash: {LayersHash(map, environment)}");
        ExportTerrainMap(map, Path.Combine(Folder, "Map.png"));
        Invariants.Report(map, summary);
        // Water-energy baseline (#275): measured while the channels were built, printed on every map.
        RiverSystem rivers = environment.PlannedRivers;
        if (rivers == null || rivers.WaterEnergyReport.Count == 0)
            summary.AppendLine("water energy: not measured (no channel network)");
        else
            foreach (string line in rivers.WaterEnergyReport)
                summary.AppendLine(line);
        TerrainReport(map, summary);
        CliffReport.Append(map, summary);
        FeatureRegionReport.Append(map, summary);
        if (rivers?.RiverTable != null)
            File.WriteAllText(Path.Combine(Folder, "rivers.csv"), rivers.RiverTable);
        RiverMetrics.Write(map, environment, Path.Combine(Folder, "metrics.txt"));
        File.WriteAllText(Path.Combine(Folder, "summary.txt"), summary.ToString());
        WriteLog();
        Log.Message($"[LivingLandscapes] Exported environment layers to {Folder}");
    }

    /// <summary>
    /// A short hash of what the map is made of: the natural and the terraced height, the surface water and every cell's
    /// terrain. Two runs with the same hash made the same ground (the battery's compare reads this line).
    /// </summary>
    private static string LayersHash(Map map, MapComponent_Environment environment)
    {
        var stream = new MemoryStream();
        var writer = new BinaryWriter(stream);
        foreach (EnvironmentLayerDef layer in new[] { EnvironmentLayerDefOf.LL_Landform, EnvironmentLayerDefOf.LL_Height, EnvironmentLayerDefOf.LL_SurfaceWater })
        {
            writer.Write(layer.defName);
            if (!environment.TryGetGrid(layer, out EnvironmentGrid grid))
                continue;
            foreach (float v in grid.ToArray())
                writer.Write(v);
        }
        for (int i = 0; i < map.cellIndices.NumGridCells; i++)
            writer.Write(map.terrainGrid.TerrainAt(i)?.defName ?? "");
        writer.Flush();
        using var sha = System.Security.Cryptography.SHA256.Create();
        byte[] hash = sha.ComputeHash(stream.ToArray());
        return System.BitConverter.ToString(hash, 0, 8).Replace("-", "").ToLowerInvariant();
    }

    /// <summary>
    /// Writes one layer. With <paramref name="markCliffs"/>, terrace cliffs (dark red) and steps (white) are drawn
    /// over it, so their placement can be checked against the contours. <paramref name="outlines"/> are feature
    /// regions' relative weights and colours, whose half-strength lines are drawn over this layer.
    /// </summary>
    private static void Export(Map map, EnvironmentGrid grid, OverlayProperties style, string path, bool markCliffs, float[] opacity = null,
        List<(float[] weights, Color color)> outlines = null)
    {
        int sizeX = map.Size.x;
        int sizeZ = map.Size.z;
        int width = sizeX * PixelsPerCell;
        int height = sizeZ * PixelsPerCell;
        float[] values = grid.ToArray();

        // Sample the field per pixel (bilinear between cell centres) so contours come out smooth. Classes are not blended:
        // a pixel takes its own cell's class, or a border would show classes the map does not have there.
        var sampled = new float[width * height];
        for (int py = 0; py < height; py++)
        {
            for (int px = 0; px < width; px++)
                sampled[py * width + px] = style.discrete
                    ? values[CellIndicesUtility.CellToIndex(px / PixelsPerCell, py / PixelsPerCell, sizeX)]
                    : Sample(values, sizeX, sizeZ, (px + 0.5f) / PixelsPerCell - 0.5f, (py + 0.5f) / PixelsPerCell - 0.5f);
        }
        var pixels = new Color[width * height];
        bool contours = style.contourInterval > 0f;
        for (int py = 0; py < height; py++)
        {
            for (int px = 0; px < width; px++)
            {
                int i = py * width + px;
                float v = sampled[i];
                Color color = style.FillColor(v);
                // A faded cell shows the white page, as a transparent overlay shows the ground in game.
                if (opacity != null)
                    color = Color.Lerp(Color.white, color, style.OpacityAt(opacity[CellIndicesUtility.CellToIndex(px / PixelsPerCell, py / PixelsPerCell, sizeX)]));
                if (map.terrainGrid.TerrainAt(CellIndicesUtility.CellToIndex(px / PixelsPerCell, py / PixelsPerCell, sizeX)) is { } terrain
                    && (terrain.IsWater || terrain.IsRiver))
                    color = Color.Lerp(color, WaterTint, 0.6f);
                if (contours && v <= style.contourMax)
                {
                    int level = ContourLevelCrossed(sampled, width, height, px, py, style.contourInterval);
                    if (level != int.MinValue)
                        color = Color.Lerp(color, style.contourColor, style.IsIndexLevel(level) ? 1f : 0.7f);
                }
                if (markCliffs && map.edificeGrid[CellIndicesUtility.CellToIndex(px / PixelsPerCell, py / PixelsPerCell, sizeX)] is { } cliff
                    && CliffDefs.IsCliff(cliff.def))
                    color = cliff.def.passability == Traversability.Standable ? StepsMark : CliffMark;
                color.a = 1f;
                pixels[i] = color;
            }
        }

        if (outlines != null)
            DrawOutlines(pixels, width, height, sizeX, sizeZ, outlines, style.contourColor);
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        texture.SetPixels(pixels);
        texture.Apply();
        texture.SaveAsPNG(path);
        Object.Destroy(texture);
    }

    /// <summary>
    /// Feature regions' half-strength lines in their own colours over a dark edging, all edgings first so no region's
    /// edging covers another's colour.
    /// </summary>
    private static void DrawOutlines(Color[] pixels, int width, int height, int sizeX, int sizeZ,
        List<(float[] weights, Color color)> outlines, Color casing)
    {
        var crossings = new List<(List<int> pixels, Color color)>();
        var sampled = new float[width * height];
        foreach ((float[] weights, Color color) in outlines)
        {
            for (int py = 0; py < height; py++)
            {
                for (int px = 0; px < width; px++)
                    sampled[py * width + px] = Sample(weights, sizeX, sizeZ, (px + 0.5f) / PixelsPerCell - 0.5f, (py + 0.5f) / PixelsPerCell - 0.5f);
            }
            var line = new List<int>();
            for (int py = 0; py < height; py++)
            {
                for (int px = 0; px < width; px++)
                {
                    if (CrossesAt(sampled, width, height, px, py, FeatureShapeMath.HalfStrength))
                        line.Add(py * width + px);
                }
            }
            crossings.Add((line, color));
        }

        void Stamp(int at, int from, int to, Color color)
        {
            for (int dy = from; dy <= to; dy++)
            {
                for (int dx = from; dx <= to; dx++)
                {
                    int x = at % width + dx, y = at / width + dy;
                    if (x >= 0 && y >= 0 && x < width && y < height)
                        pixels[y * width + x] = new Color(color.r, color.g, color.b, 1f);
                }
            }
        }
        foreach ((List<int> line, _) in crossings)
            line.ForEach(at => Stamp(at, -1, 2, casing));
        foreach ((List<int> line, Color color) in crossings)
            line.ForEach(at => Stamp(at, 0, 1, color));
    }

    /// <summary>
    /// Writes a layer's values as little-endian 32-bit floats, one per cell, x fastest then z (row 0 is the south edge),
    /// so tools can measure a field instead of reading colours. The map size is in summary.txt.
    /// </summary>
    internal static void ExportRaw(float[] values, string path)
    {
        var bytes = new byte[values.Length * sizeof(float)];
        System.Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        File.WriteAllBytes(path, bytes);
    }

    /// <summary>Test runs with "-ll-export-raw": the rock type under each cell (Rock.f32), as places in the list of names in Rock.txt.</summary>
    internal static void ExportRock(ThingDef[] rock)
    {
        if (rock == null || !GenCommandLine.CommandLineArgPassed("ll-export-raw"))
            return;
        List<ThingDef> types = rock.Distinct().ToList();
        Directory.CreateDirectory(Folder);
        ExportRaw(rock.Select(r => (float)types.IndexOf(r)).ToArray(), Path.Combine(Folder, "Rock.f32"));
        File.WriteAllLines(Path.Combine(Folder, "Rock.txt"), types.Select(r => r?.defName ?? "none"));
    }

    private static OverlayProperties GreyRamp(float min, float max) => new OverlayProperties
    {
        colors = new System.Collections.Generic.List<ColorStop>
        {
            new ColorStop { value = min, color = new Color(0.1f, 0.1f, 0.1f) },
            new ColorStop { value = max, color = new Color(0.95f, 0.95f, 0.95f) },
        },
    };

    /// <summary>
    /// A plain top-down map, one pixel block per cell: natural rock in its own colour (so rock beds show), rough stone
    /// floors as a lighter shade of their rock, water blue (deep darker), cliffs dark red, other ground by type.
    /// </summary>
    private static void ExportTerrainMap(Map map, string path)
    {
        int sizeX = map.Size.x, sizeZ = map.Size.z;
        var floorRock = new System.Collections.Generic.Dictionary<TerrainDef, Color>();
        foreach (ThingDef rock in DefDatabase<ThingDef>.AllDefs)
        {
            if (rock.building?.isNaturalRock == true && rock.building.naturalTerrain != null && rock.graphicData != null)
                floorRock[rock.building.naturalTerrain] = rock.graphicData.color;
        }
        var pixels = new Color[sizeX * PixelsPerCell * sizeZ * PixelsPerCell];
        for (int z = 0; z < sizeZ; z++)
        {
            for (int x = 0; x < sizeX; x++)
            {
                int i = z * sizeX + x;
                Building edifice = map.edificeGrid[i];
                TerrainDef terrain = map.terrainGrid.TerrainAt(i);
                Color color;
                if (edifice != null && CliffDefs.IsCliff(edifice.def))
                    color = CliffMark;
                else if (edifice != null && edifice.def.building?.isNaturalRock == true && edifice.def.graphicData != null)
                    color = edifice.def.graphicData.color * 0.75f;
                else if (terrain == null)
                    color = Color.black;
                else if (terrain != TerrainDefOf.Marsh && (terrain.IsWater || terrain.IsRiver))
                    color = terrain.passability == Traversability.Impassable || terrain.defName.Contains("Deep")
                        ? new Color(0.12f, 0.25f, 0.55f) : new Color(0.3f, 0.5f, 0.8f);
                else if (floorRock.TryGetValue(terrain, out Color rockColor))
                    color = Color.Lerp(rockColor, Color.white, 0.35f);
                else
                    color = GroundColor(terrain);
                color.a = 1f;
                for (int py = 0; py < PixelsPerCell; py++)
                {
                    for (int px = 0; px < PixelsPerCell; px++)
                        pixels[(z * PixelsPerCell + py) * sizeX * PixelsPerCell + x * PixelsPerCell + px] = color;
                }
            }
        }
        var texture = new Texture2D(sizeX * PixelsPerCell, sizeZ * PixelsPerCell, TextureFormat.RGBA32, false);
        texture.SetPixels(pixels);
        texture.Apply();
        texture.SaveAsPNG(path);
        Object.Destroy(texture);
    }

    /// <summary>
    /// This run's errors and warnings and the mod's own lines, next to the summary: the game's log file is shared by every
    /// instance, so parallel test runs read this one (the message queue keeps the last 1000 messages).
    /// </summary>
    public static void WriteLog()
    {
        var text = new StringBuilder();
        foreach (LogMessage message in Log.Messages)
        {
            if (message.type != LogMessageType.Message || message.text.Contains("[LivingLandscapes]"))
                text.AppendLine($"{message.type}: {message.text}");
        }
        File.WriteAllText(Path.Combine(Folder, "log.txt"), text.ToString());
    }

    /// <summary>One summary line: how much of the map is rock and natural roof.</summary>
    private static void TerrainReport(Map map, StringBuilder summary)
    {
        int rock = 0, roofed = 0;
        foreach (IntVec3 c in map.AllCells)
        {
            if (c.GetEdifice(map)?.def.building?.isNaturalRock == true)
                rock++;
            if (c.GetRoof(map)?.isNatural == true)
                roofed++;
        }
        summary.AppendLine($"terrain: rock {rock * 100f / map.Area:0.0}% of cells, natural roof {roofed * 100f / map.Area:0.0}%, hilliness {map.TileInfo.hilliness}");
        int land = 0, rich = 0, marshy = 0, marsh = 0, mud = 0;
        foreach (IntVec3 c in map.AllCells)
        {
            TerrainDef terrain = map.terrainGrid.TerrainAt(c);
            bool isMarsh = terrain == TerrainDefOf.Marsh;
            if (terrain == null || (!isMarsh && (terrain.IsWater || terrain.IsRiver)))
                continue;
            land++;
            if (isMarsh)
                marsh++;
            else if (terrain.defName == "MarshyTerrain")
                marshy++;
            else if (terrain.defName == "Mud")
                mud++;
            else if (terrain.fertility > 1f)
                rich++;
        }
        float Share(int cells) => cells * 100f / Mathf.Max(1, land);
        summary.AppendLine($"terrain: soils as shares of land: rich {Share(rich):0.0}%, marshy {Share(marshy):0.0}%, marsh {Share(marsh):0.0}%, mud {Share(mud):0.0}%");
    }

    private static Color GroundColor(TerrainDef terrain)
    {
        string name = terrain.defName;
        if (name.Contains("Marshy"))
            return new Color(0.55f, 0.72f, 0.32f);
        if (name.Contains("Marsh"))
            return new Color(0.05f, 0.42f, 0.36f);
        if (name.Contains("Mud"))
            return new Color(0.42f, 0.2f, 0.36f);
        if (name.Contains("Sand"))
            return new Color(0.85f, 0.77f, 0.52f);
        if (name.Contains("Gravel"))
            return new Color(0.6f, 0.58f, 0.55f);
        if (name.Contains("Ice") || name.Contains("Snow"))
            return new Color(0.9f, 0.93f, 0.97f);
        // Soil: richer is darker and greener.
        return Color.Lerp(new Color(0.62f, 0.5f, 0.34f), new Color(0.3f, 0.36f, 0.18f), Mathf.Clamp01(terrain.fertility - 0.5f));
    }

    /// <summary>The contour level between this pixel and its east or north neighbour, or int.MinValue if none.</summary>
    private static int ContourLevelCrossed(float[] sampled, int width, int height, int px, int py, float interval)
    {
        int band = Mathf.FloorToInt(sampled[py * width + px] / interval);
        if (px + 1 < width)
        {
            int east = Mathf.FloorToInt(sampled[py * width + px + 1] / interval);
            if (east != band)
                return Mathf.Max(east, band);
        }
        if (py + 1 < height)
        {
            int north = Mathf.FloorToInt(sampled[(py + 1) * width + px] / interval);
            if (north != band)
                return Mathf.Max(north, band);
        }
        return int.MinValue;
    }

    /// <summary>Whether the line at <paramref name="level"/> passes between this pixel and its east or north neighbour.</summary>
    private static bool CrossesAt(float[] sampled, int width, int height, int px, int py, float level)
    {
        bool above = sampled[py * width + px] >= level;
        return (px + 1 < width && sampled[py * width + px + 1] >= level != above)
            || (py + 1 < height && sampled[(py + 1) * width + px] >= level != above);
    }

    private static float Sample(float[] values, int sizeX, int sizeZ, float x, float z)
    {
        x = Mathf.Clamp(x, 0f, sizeX - 1);
        z = Mathf.Clamp(z, 0f, sizeZ - 1);
        int x0 = (int)x, z0 = (int)z;
        int x1 = Mathf.Min(x0 + 1, sizeX - 1), z1 = Mathf.Min(z0 + 1, sizeZ - 1);
        float fx = x - x0, fz = z - z0;
        float bottom = Mathf.Lerp(values[z0 * sizeX + x0], values[z0 * sizeX + x1], fx);
        float top = Mathf.Lerp(values[z1 * sizeX + x0], values[z1 * sizeX + x1], fx);
        return Mathf.Lerp(bottom, top, fz);
    }
}
