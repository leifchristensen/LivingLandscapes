using System.Collections.Generic;
using System.Text;
using LivingLandscapes.Geology;
using UnityEngine;

namespace LivingLandscapes.DevTools;

/// <summary>
/// #186 grain order 4 (measurement only): what the feedback (aggradation) passes did to one patch of cells, from the copies the
/// generator keeps with the grain classes on (<see cref="RiverSystem.Aggradation"/>). Used for every still-water body that fails
/// invariant 2 (water not in a closed hollow) and for the largest dry hollows. Reads copies only; changes nothing.
/// </summary>
public static class AggradationDiagnosis
{
    /// <summary>
    /// One line: per snapshot (before the first pass, after each) the patch's mean bed and mean water surface and the highest water
    /// surface of the moving-water cells beside it; per pass the mean and largest rise, the share of the patch the pass treated as
    /// standing water (bed fills under the water, the water surface is not raised with it), how far the patch's water surface moved,
    /// and the grain classes of the deposit the pass's sediment walk dropped in the patch; then the lowest ground on the patch's rim
    /// against its lowest bed (how deep a bowl it was) at each snapshot.
    /// How to read it (measurement caveats, review of grain order 4):
    /// - "water" and "moving water beside" are the depression-filled routing surface (<see cref="AggradationTrace.Water"/>), not
    ///   the water level: on a flowing cell that surface is about one flow depth below the water level, so a lake level with its
    ///   river reads as standing above it by about that depth.
    /// - "moving water beside" pairs each snapshot with a pass's moving mask: snapshot s (after pass s) with pass s's mask, and the
    ///   before-the-passes snapshot with pass 1's mask, so the before value is not an independent measurement.
    /// - "water moved" is snapshot to snapshot and includes the pass's Impact cuts and refill as well as its aggradation; "rise"
    ///   is aggradation only.
    /// - The gravel/sand/fines split is the walk's raw drop (<see cref="AggradationTrace.ClassDeposit"/>): on cells the pass
    ///   treated as standing none of it was laid, and alluvium spread in from moving neighbours is not counted.
    /// </summary>
    public static string History(System.Func<int, bool> member, AggradationTrace t, int sizeX, int sizeZ, IList<GrainClass> classes)
    {
        if (t == null || t.Bed.Count == 0)
            return "no aggradation passes recorded";
        int n = t.Bed[0].Length;
        var cells = new List<int>();
        var rim = new HashSet<int>();
        for (int i = 0; i < n; i++)
        {
            if (!member(i))
                continue;
            cells.Add(i);
            GridMath.ForEachNeighbour(i, sizeX, sizeZ, nb =>
            {
                if (!member(nb))
                    rim.Add(nb);
            });
        }
        if (cells.Count == 0)
            return "no cells";
        var line = new StringBuilder();
        for (int s = 0; s < t.Bed.Count; s++)
        {
            float[] bed = t.Bed[s], water = t.Water[s];
            bool[] moving = t.Moving.Count > 0 ? t.Moving[Mathf.Clamp(s - 1, 0, t.Moving.Count - 1)] : null;
            float bedSum = 0f, waterSum = 0f, bedMin = float.MaxValue;
            foreach (int c in cells)
            {
                bedSum += bed[c];
                waterSum += water[c];
                bedMin = Mathf.Min(bedMin, bed[c]);
            }
            float beside = float.MinValue, rimMin = float.MaxValue;
            foreach (int c in rim)
            {
                rimMin = Mathf.Min(rimMin, bed[c]);
                if (moving != null && moving[c])
                    beside = Mathf.Max(beside, water[c]);
            }
            line.Append(s == 0 ? "before the passes: " : $"; after pass {s}: ");
            line.Append($"bed {bedSum / cells.Count:F2}, water {waterSum / cells.Count:F2}, moving water beside " +
                        (beside > float.MinValue ? $"{beside:F2}" : "none") +
                        $", rim lowest {rimMin:F2} vs lowest bed {bedMin:F2} (bowl {rimMin - bedMin:F2} m)");
            if (s == 0)
                continue;
            int p = s - 1;
            float[] rise = t.Rise[p];
            bool[] standing = t.Standing[p];
            float riseSum = 0f, riseMax = 0f, waterMove = 0f;
            int still = 0;
            foreach (int c in cells)
            {
                riseSum += rise[c];
                riseMax = Mathf.Max(riseMax, rise[c]);
                waterMove += t.Water[s][c] - t.Water[s - 1][c];
                if (standing[c])
                    still++;
            }
            line.Append($"; pass {s} rise mean {riseSum / cells.Count:F2} max {riseMax:F2}, {100 * still / cells.Count}% treated as standing, " +
                        $"water moved {waterMove / cells.Count:F2}");
            float[][] deposit = t.ClassDeposit[p];
            if (deposit != null)
            {
                var sums = new float[deposit.Length];
                float total = 0f;
                foreach (int c in cells)
                    for (int j = 0; j < deposit.Length; j++)
                    {
                        sums[j] += deposit[j][c];
                        total += deposit[j][c];
                    }
                line.Append(", deposit ");
                for (int j = 0; j < deposit.Length; j++)
                    line.Append(j > 0 ? "/" : "").Append(classes != null && j < classes.Count ? classes[j].name : $"class{j}");
                line.Append(total > 0f ? " " : " none");
                if (total > 0f)
                    for (int j = 0; j < deposit.Length; j++)
                        line.Append(j > 0 ? "/" : "").Append($"{100f * sums[j] / total:F0}%");
            }
        }
        return line.ToString();
    }
}
