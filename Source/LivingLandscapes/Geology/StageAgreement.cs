using System;
using System.Collections.Generic;
using System.Globalization;

namespace LivingLandscapes.Geology;

/// <summary>
/// What the landscape model (the erosion model on its coarse grid) decided about water, read on the map's cells: the lines
/// of the channels it handed to the map's river step, and the hollows it kept closed. Kept only so a test run can compare it
/// with what the map's river step decided (issue 400, stage 0); nothing in generation reads it.
/// </summary>
public sealed class ModelWaterOnMap
{
    /// <summary>Map cells on a channel the model handed over that carries no world river.</summary>
    public bool[] Stream;

    /// <summary>Map cells on a channel the model handed over that carries a world river.</summary>
    public bool[] WorldRiver;

    /// <summary>Map cells whose model cell lies in a hollow the model kept closed (its water stays there).</summary>
    public bool[] Closed;

    /// <summary>Map cells along one model cell, rounded up: the model cannot place a line more exactly than this.</summary>
    public int Reach;

    public int SizeX, SizeZ;
}

/// <summary>
/// Measures how far the landscape model and the map's river step agree about water (issue 400, stage 0). It only counts and
/// reports: no pass or fail, no threshold. Distances are the model's own cell size, the finest the model can place anything.
/// Game-free so it can be unit tested.
/// </summary>
public static class StageAgreement
{
    /// <summary>Marks the map cells a straight line between two points (map coordinates) passes, half a cell apart; points off the map are skipped.</summary>
    public static void MarkLine(bool[] mask, float ax, float az, float bx, float bz, int sizeX, int sizeZ)
    {
        float length = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
        int steps = Math.Max(1, (int)Math.Ceiling(length * 2f));
        for (int s = 0; s <= steps; s++)
        {
            float t = (float)s / steps;
            int x = (int)Math.Floor(ax + (bx - ax) * t), z = (int)Math.Floor(az + (bz - az) * t);
            if (x >= 0 && z >= 0 && x < sizeX && z < sizeZ)
                mask[z * sizeX + x] = true;
        }
    }

    /// <summary>
    /// How many cells of <paramref name="line"/> have a cell of <paramref name="water"/> within <paramref name="reach"/> cells
    /// (a square neighbourhood). <paramref name="cells"/> is the number of line cells.
    /// </summary>
    public static int Covered(bool[] line, bool[] water, int sizeX, int sizeZ, int reach, out int cells)
    {
        cells = 0;
        int covered = 0;
        for (int i = 0; i < line.Length; i++)
        {
            if (!line[i])
                continue;
            cells++;
            if (Near(water, i, sizeX, sizeZ, reach))
                covered++;
        }
        return covered;
    }

    /// <summary>Groups of touching cells (diagonals count) in <paramref name="mask"/>.</summary>
    public static int Groups(bool[] mask, int sizeX, int sizeZ) => GroupsNear(mask, null, sizeX, sizeZ, 0);

    /// <summary>
    /// Groups of touching cells in <paramref name="mask"/> that have a cell within <paramref name="reach"/> cells of
    /// <paramref name="other"/>; every group when <paramref name="other"/> is null.
    /// </summary>
    public static int GroupsNear(bool[] mask, bool[] other, int sizeX, int sizeZ, int reach)
    {
        var seen = new bool[mask.Length];
        var stack = new Stack<int>();
        int groups = 0;
        for (int start = 0; start < mask.Length; start++)
        {
            if (!mask[start] || seen[start])
                continue;
            bool near = other == null;
            seen[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int c = stack.Pop();
                near = near || Near(other, c, sizeX, sizeZ, reach);
                int cx = c % sizeX, cz = c / sizeX;
                for (int dz = -1; dz <= 1; dz++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = cx + dx, z = cz + dz;
                        if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ)
                            continue;
                        int q = z * sizeX + x;
                        if (mask[q] && !seen[q])
                        {
                            seen[q] = true;
                            stack.Push(q);
                        }
                    }
                }
            }
            if (near)
                groups++;
        }
        return groups;
    }

    /// <summary>
    /// The report lines: the model's stream lines against the map's water, and the hollows each stage kept closed, both counted
    /// inside the map only. <paramref name="mapClosed"/> may be null (the map's river step closed none).
    /// </summary>
    public static List<string> Lines(ModelWaterOnMap model, bool[] running, bool[] anyWater, bool[] mapClosed)
    {
        int sizeX = model.SizeX, sizeZ = model.SizeZ, reach = model.Reach;
        var lines = new List<string>();
        foreach ((string name, bool[] line) in new[] { ("the landscape model's own streams", model.Stream), ("world rivers in the landscape model", model.WorldRiver) })
        {
            int covered = Covered(line, running, sizeX, sizeZ, reach, out int cells);
            int wet = Covered(line, anyWater, sizeX, sizeZ, reach, out _);
            lines.Add(cells == 0
                ? $"stage agreement (report, issue 400): {name}: none on this map"
                : string.Format(CultureInfo.InvariantCulture,
                    "stage agreement (report, issue 400): {0}: {1} of {2} map cells on their lines have running water within {3} cells ({4:0}%), {5} have any water ({6:0}%)",
                    name, covered, cells, reach, 100f * covered / cells, wet, 100f * wet / cells));
        }
        bool[] closed = mapClosed ?? new bool[model.Closed.Length];
        int modelGroups = Groups(model.Closed, sizeX, sizeZ), mapGroups = Groups(closed, sizeX, sizeZ);
        lines.Add(string.Format(CultureInfo.InvariantCulture,
            "stage agreement (report, issue 400): closed hollows inside the map: landscape model {0} ({1} cells), map river step {2} ({3} cells); " +
            "{4} of the model's lie within {5} cells of one the map step closed, {6} of the map step's within {5} cells of one of the model's",
            modelGroups, Count(model.Closed), mapGroups, Count(closed), GroupsNear(model.Closed, closed, sizeX, sizeZ, reach), reach,
            GroupsNear(closed, model.Closed, sizeX, sizeZ, reach)));
        return lines;
    }

    private static int Count(bool[] mask)
    {
        int count = 0;
        foreach (bool b in mask)
        {
            if (b)
                count++;
        }
        return count;
    }

    private static bool Near(bool[] mask, int cell, int sizeX, int sizeZ, int reach)
    {
        if (mask == null)
            return false;
        int cx = cell % sizeX, cz = cell / sizeX;
        for (int z = Math.Max(0, cz - reach); z <= Math.Min(sizeZ - 1, cz + reach); z++)
        {
            for (int x = Math.Max(0, cx - reach); x <= Math.Min(sizeX - 1, cx + reach); x++)
            {
                if (mask[z * sizeX + x])
                    return true;
            }
        }
        return false;
    }
}
