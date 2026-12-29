using System.Collections.Generic;
using LivingLandscapes.Principles;

namespace LivingLandscapes.Geology;

/// <summary>
/// The limits of safe wading (issue 389; the law is <see cref="Principles.Wading"/>), part of
/// <see cref="GeologyGenerationExtension"/> and set in XML on the LL_Landform layer, so both show on the in-game Generation
/// tuning page. One depth limit serves all water: rivers, lakes, ponds and the sea (owner, 2026-12-24).
/// </summary>
public class WadingSettings
{
    /// <summary>
    /// Water deeper than this (metres) is deep water, still or moving, fresh or sea. Published adult limit, 1.2 m
    /// (<see cref="Principles.Wading.AdultDepthLimit"/>).
    /// </summary>
    public float depthLimit = (float)Principles.Wading.AdultDepthLimit;

    /// <summary>
    /// Moving water whose depth times speed (square metres per second) passes this is deep moving water, whatever its depth.
    /// Published adult limit, 0.6 (<see cref="Principles.Wading.AdultFlowLimit"/>); 0.8 is the published working limit for
    /// trained people, to be tried against it (owner, 2026-12-23).
    /// </summary>
    public float flowLimit = (float)Principles.Wading.AdultFlowLimit;
}

/// <summary>
/// What the ground rules need to tell wadeable water from deep water (issue 389): the speed of every cell of running water and
/// how close each water cell is to the limit of safe wading. Game-free, so unit tests can run it.
/// <para>
/// A river cell's speed is its river's own speed, by depth (owner, 2026-12-25): the speed the sediment walk ran with along the
/// river (<see cref="GrainLoads.Speed"/>, with the depth it belongs to, <see cref="GrainLoads.Depth"/>) is carried across the
/// river's width to the nearest walked cell's neighbours through running water, and scaled to each cell's own depth by
/// Manning's depth power (<see cref="FlowResistance.SpeedAtDepth"/>): slow in the shallow margins, fast in the deep middle.
/// The sediment and wading share one source of speed, not one value per cell: the walk's depth is the channel's depth before
/// junction scour and bars, the cell's depth is the finished bed's, so where the bed was scoured the wading speed on the
/// river's own cells is higher than the speed the sediment ran with. The water passing a cross-section is not made to add
/// up to the river's water (rules register R78; replaced when beds are fitted to their water, issue 400).
/// </para>
/// </summary>
public static class WadingField
{
    private static readonly (int dx, int dz)[] Neighbours = { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1) };

    /// <summary>
    /// The speed (m / s) of every cell of running water; 0 in still water and on land.
    /// </summary>
    /// <param name="depth">Water depth per cell (m); 0 on dry ground.</param>
    /// <param name="moving">Over 0 where the water runs (the water flow layer); 0 in still water and on land.</param>
    /// <param name="walkSpeed">The speed (m / s) the river walk ran with, on the cells it walked; 0 elsewhere. Null: no river.</param>
    /// <param name="walkDepth">The depth (m) that speed belongs to, on the same cells.</param>
    /// <param name="unreached">Cells of running water no walked cell reaches through running water: they keep speed 0, so only
    /// the depth limit judges them.</param>
    public static float[] Speeds(float[] depth, float[] moving, float[] walkSpeed, float[] walkDepth, int sizeX, int sizeZ, out int unreached)
    {
        int n = depth.Length;
        var speed = new float[n];
        unreached = 0;
        bool Runs(int i) => moving[i] > 0f && depth[i] > 0f;
        if (walkSpeed == null || walkDepth == null)
        {
            for (int i = 0; i < n; i++)
            {
                if (Runs(i))
                    unreached++;
            }
            return speed;
        }

        // Each cell of running water takes the nearest walked cell it can reach through running water (steps to the eight
        // neighbours, walked cells first in map order), so a river never borrows the speed of another across dry ground.
        var source = new int[n];
        var queue = new Queue<int>();
        for (int i = 0; i < n; i++)
        {
            source[i] = -1;
            if (walkSpeed[i] > 0f && walkDepth[i] > 0f)
            {
                source[i] = i;
                queue.Enqueue(i);
            }
        }
        while (queue.Count > 0)
        {
            int c = queue.Dequeue();
            int cx = c % sizeX, cz = c / sizeX;
            foreach ((int dx, int dz) in Neighbours)
            {
                int x = cx + dx, z = cz + dz;
                if (x < 0 || z < 0 || x >= sizeX || z >= sizeZ)
                    continue;
                int i = z * sizeX + x;
                if (source[i] >= 0 || !Runs(i))
                    continue;
                source[i] = source[c];
                queue.Enqueue(i);
            }
        }
        for (int i = 0; i < n; i++)
        {
            if (!Runs(i))
                continue;
            int s = source[i];
            if (s < 0)
            {
                unreached++;
                continue;
            }
            speed[i] = (float)FlowResistance.SpeedAtDepth(walkSpeed[s], walkDepth[s], depth[i]);
        }
        return speed;
    }

    /// <summary>
    /// How close each water cell is to the limit of safe wading (<see cref="Principles.Wading.Hazard"/>): 0 on dry ground, 1 or
    /// more where the water is too deep or too strong to wade. The ground rules test this field as "Wading".
    /// </summary>
    /// <param name="depth">Water depth per cell (m).</param>
    /// <param name="speed">Water speed per cell (m / s), from <see cref="Speeds"/>.</param>
    public static float[] Hazard(float[] depth, float[] speed, WadingSettings p)
    {
        var hazard = new float[depth.Length];
        for (int i = 0; i < hazard.Length; i++)
            hazard[i] = (float)Principles.Wading.Hazard(depth[i], speed[i], p.depthLimit, p.flowLimit);
        return hazard;
    }
}
