using System;
using System.Collections.Generic;

namespace LivingLandscapes.Geology;

/// <summary>
/// The grade of a world river's valley (issue 352). A river region is laid before the ground exists, so the ground has to be made
/// with the fall the river needs: a graded river's valley climbs from where the river leaves at the river's own slope
/// (<see cref="Principles.FlowResistance.GradedSlopeForWidth"/>, Manning's flow law read from flow to slope). The erosion model's
/// heights are relative (spread over the tile's relief afterwards), so the grade is added where they become metres, in place of the
/// world's regional tilt (<see cref="LandRise"/>). Game-free.
/// </summary>
public static class GradedPlain
{
    /// <summary>
    /// Metres each course point lies above its river's outlet. <paramref name="courses"/> run from each river's entry to the exit
    /// and share their points below a meeting; <paramref name="widths"/> is each course's river width (cells). The outlet is the
    /// first point in the sea (<paramref name="isSea"/>), or the course's last point; from there the rise grows upstream by the
    /// slope of the river at each point times the step's length. Where courses share a point the rivers have joined: their widths
    /// add in quadrature (<see cref="Principles.HydraulicGeometry.JoinedWidth"/>), so the joined river is wider and its slope gentler.
    /// </summary>
    public static List<float[]> CourseRise(IReadOnlyList<IReadOnlyList<(float x, float z)>> courses, IReadOnlyList<float> widths,
        Func<float, float> slopeForWidth, Func<float, float, bool> isSea)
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
                float width = (float)Principles.HydraulicGeometry.JoinedWidth(widthsAt[Key(course[k])].ToArray());
                rise[k] = Principles.FlowResistance.GradedPlainHeightFloat(rise[k + 1], slopeForWidth(width), (float)Math.Sqrt(dx * dx + dz * dz));
            }
            result.Add(rise);
        }
        return result;
    }

    /// <summary>
    /// Metres the land rises at a cell because water drains across the map, counted once (issue 388). Where a world river crosses,
    /// the land climbs with the river (<paramref name="riverRise"/>, times <paramref name="riverScale"/>). The regional tilt is the
    /// same river's fall read from the world tiles (<see cref="WorldContext.RegionalGradient"/>), so adding it as well would make
    /// the land fall more steeply than the river that levelled it. Beside a sea the tilt is also the coastal plain's own slope
    /// (<see cref="CoastlineExtension.plainGradient"/>); that too gives way to the river's, over the whole map (owner, 2026-12-29).
    /// Without a river's grade the land keeps the regional tilt.
    /// </summary>
    public static float LandRise(float[] riverRise, int cell, float riverScale, float regionalTilt) =>
        riverRise != null ? riverRise[cell] * riverScale : regionalTilt;

    /// <summary>
    /// A river that rises on the map gives no fall to the land above its spring, so there the land keeps the fall between the world
    /// tiles: the course and its rise, continued from the spring straight uphill (<paramref name="uphillX"/>, <paramref name="uphillZ"/>,
    /// a unit direction) to the map's edge, climbing <paramref name="climbPerCell"/> metres per cell from the spring's own height.
    /// For <see cref="RiseField"/> only: the added points are land, not river. Unchanged without a direction.
    /// </summary>
    public static (List<(float x, float z)> course, float[] rise) AboveSpring(IReadOnlyList<(float x, float z)> course, float[] rise,
        float uphillX, float uphillZ, float climbPerCell, int sizeX, int sizeZ)
    {
        var points = new List<(float x, float z)>(course);
        var heights = new List<float>(rise);
        if (course.Count == 0 || uphillX == 0f && uphillZ == 0f)
            return (points, rise);
        (float x, float z) spring = course[0];
        for (int step = 1; ; step++)
        {
            float x = spring.x + uphillX * step, z = spring.z + uphillZ * step;
            if (!(x >= 0f && z >= 0f && x < sizeX && z < sizeZ))
                break;
            points.Insert(0, (x, z));
            heights.Insert(0, rise[0] + climbPerCell * step);
        }
        return (points, heights.ToArray());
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
