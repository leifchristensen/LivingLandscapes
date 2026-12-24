using System;
using System.Collections.Generic;
using System.Linq;

namespace LivingLandscapes.Geology;

/// <summary>
/// The grade of a world river's valley (issue 352). A river region is laid before the ground exists, so the ground has to be made
/// with the fall the river needs: a graded river's valley climbs from where the river leaves at the river's own slope
/// (<see cref="Principles.FlowResistance.GradedSlopeForWidth"/>, Manning's flow law read from flow to slope). The erosion model's
/// heights are relative (spread over the tile's relief afterwards), so the grade is added where they become metres, beside the
/// world's regional tilt. Game-free.
/// </summary>
public static class GradedPlain
{
    /// <summary>
    /// Metres each course point lies above its river's outlet. <paramref name="courses"/> run from each river's entry to the exit
    /// and share their points below a meeting; <paramref name="widths"/> is each course's river width (cells). The outlet is the
    /// first point in the sea (<paramref name="isSea"/>), or the course's last point; from there the rise grows upstream by the
    /// slope of the river at each point times the step's length. Where courses share a point the rivers have joined: their water
    /// adds and the joined river is wider and its slope gentler. <paramref name="joinedWidth"/> gives the joined river's width
    /// from the widths that meet (the map's channel geometry at the landscape scale); without one the widths add in quadrature
    /// (<see cref="Principles.HydraulicGeometry.JoinedWidth"/>, true scale).
    /// </summary>
    public static List<float[]> CourseRise(IReadOnlyList<IReadOnlyList<(float x, float z)>> courses, IReadOnlyList<float> widths,
        Func<float, float> slopeForWidth, Func<float, float, bool> isSea, Func<IEnumerable<float>, float> joinedWidth = null)
    {
        var widthsAt = new Dictionary<(int, int), List<double>>();
        (int, int) Key((float x, float z) p) => ((int)Math.Round(p.x * 100f), (int)Math.Round(p.z * 100f));
        for (int c = 0; c < courses.Count; c++)
        {
            var seen = new HashSet<(int, int)>();
            foreach (var p in courses[c])
            {
                if (!seen.Add(Key(p)))
                    continue;
                if (!widthsAt.TryGetValue(Key(p), out List<double> list))
                    widthsAt[Key(p)] = list = new List<double>();
                list.Add(widths[c]);
            }
        }
        var result = new List<float[]>();
        foreach (IReadOnlyList<(float x, float z)> course in courses)
        {
            var rise = new float[course.Count];
            int outlet = course.Count - 1;
            for (int k = 0; k < course.Count; k++)
            {
                if (isSea(course[k].x, course[k].z))
                {
                    outlet = k;
                    break;
                }
            }
            for (int k = outlet - 1; k >= 0; k--)
            {
                float dx = course[k].x - course[k + 1].x, dz = course[k].z - course[k + 1].z;
                List<double> meeting = widthsAt[Key(course[k])];
                float width = joinedWidth != null ? joinedWidth(meeting.Select(w => (float)w)) : (float)Principles.HydraulicGeometry.JoinedWidth(meeting.ToArray());
                rise[k] = Principles.FlowResistance.GradedPlainHeightFloat(rise[k + 1], slopeForWidth(width), (float)Math.Sqrt(dx * dx + dz * dz));
            }
            result.Add(rise);
        }
        return result;
    }

    /// <summary>
    /// The rise of every map cell: that of the course point nearest to it (the valley climbs with its river, across its whole
    /// width, so the grade tilts the land along the river and leaves the shape across the valley as it is). Null without a course.
    /// </summary>
    public static float[] RiseField(IReadOnlyList<IReadOnlyList<(float x, float z)>> courses, IReadOnlyList<float[]> rises, int sizeX, int sizeZ)
    {
        if (courses.Count == 0)
            return null;
        var field = new float[sizeX * sizeZ];
        for (int z = 0; z < sizeZ; z++)
        {
            for (int x = 0; x < sizeX; x++)
            {
                float best = float.MaxValue, rise = 0f;
                for (int c = 0; c < courses.Count; c++)
                {
                    IReadOnlyList<(float x, float z)> course = courses[c];
                    for (int k = 0; k < course.Count; k++)
                    {
                        float dx = course[k].x - x, dz = course[k].z - z;
                        float d = dx * dx + dz * dz;
                        if (d < best)
                        {
                            best = d;
                            rise = rises[c][k];
                        }
                    }
                }
                field[z * sizeX + x] = rise;
            }
        }
        return field;
    }
}
