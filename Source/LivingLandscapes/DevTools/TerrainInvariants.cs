using System.Text;
using LivingLandscapes.Geology;
using RimWorld;
using Verse;

namespace LivingLandscapes.DevTools;

/// <summary>
/// Terrain measurements reported in the export summary. The bounds live in tools/test-expectations.json (checked by
/// check-battery.py), not here: this only measures, except the dry-hollows check by water balance (L17), whose verdict is the
/// water balance itself and needs no bound. Until check-battery.py reads that verdict, it still bounds the share line below
/// (hollowShareMax), the bound the owner retired on 2026-12-12: that change belongs to the tools side.
/// Hollows: closed hollows that hold no water. Depression filling runs on a copy of the natural landform (LL_Landform,
/// not the terraced height), with the map edge and every cell with water as outlets and epsilon 0. A hollow cell is a land
/// cell the fill raises by more than <see cref="HollowDepth"/>. Water cells, and mineable rock (natural rock walls do not
/// drain in game terms), are not land. Reports the share of land, the number of separate hollows (one deep hollow is a
/// different defect from many dimples) and the deepest fill.
/// </summary>
public static class TerrainInvariants
{
    /// <summary>Fill depth (metres) above which a land cell counts as lying in a hollow.</summary>
    private const float HollowDepth = 0.05f;

    public static void Report(Map map, float[] landform, float[] surfaceWater, StringBuilder summary)
    {
        int sizeX = map.Size.x, sizeZ = map.Size.z, n = landform.Length;
        var wet = new bool[n];
        var rock = new bool[n];
        for (int i = 0; i < n; i++)
        {
            TerrainDef terrain = map.terrainGrid.TerrainAt(i);
            wet[i] = (surfaceWater != null && surfaceWater[i] > 0f) || (terrain != null && (terrain.IsWater || terrain.IsRiver));
            Building edifice = map.cellIndices.IndexToCell(i).GetEdifice(map);
            rock[i] = edifice != null && edifice.def.building != null && edifice.def.building.isNaturalRock;
        }

        float[] filled = (float[])landform.Clone();
        GridMath.FillDepressions(filled, sizeX, sizeZ, i => wet[i], 0f);

        var hollow = new bool[n];
        int land = 0, hollowCells = 0;
        float deepest = 0f;
        for (int i = 0; i < n; i++)
        {
            if (wet[i] || rock[i])
                continue;
            land++;
            float depth = filled[i] - landform[i];
            if (depth > HollowDepth)
            {
                hollow[i] = true;
                hollowCells++;
                if (depth > deepest)
                    deepest = depth;
            }
        }
        int regions = GridMath.LabelRegions(i => hollow[i], sizeX, sizeZ, out int[] labels);
        summary.AppendLine($"terrain hollows: {(land > 0 ? hollowCells * 100f / land : 0f):F2}% of {land} land cells in {regions} closed hollows " +
                           $"(fill > {HollowDepth} m, no water, not rock), deepest {deepest:F2} m");
        BalanceVerdict(map, labels, regions, landform, land, sizeX, summary);
        DryHollowHistory(map, labels, regions, filled, landform, sizeX, sizeZ, summary);
        ClosedHollowBalance(map, summary);
    }

    /// <summary>
    /// The dry-hollows check (owner decision 2026-12-12, L17; #152, #234): each dry hollow measured above is judged against the
    /// closed-basin water balance (<see cref="DryHollowBalance"/>). It fails only where the balance holds a lake and the map leaves
    /// the hollow dry; hollows the balance leaves dry (no runoff reaches them in this climate) are playas, reported and not failed.
    /// The share of land on the line above is a measurement only since L17; its fixed bound (1.5%) is retired.
    /// </summary>
    private static void BalanceVerdict(Map map, int[] labels, int regions, float[] landform, int land, int sizeX, StringBuilder summary)
    {
        Drainage drainage = map.GetComponent<Environment.MapComponent_Environment>()?.PlannedDrainage;
        if (drainage?.HollowLevel == null || drainage.Spill == null || drainage.Ground == null || drainage.Ground.Length != landform.Length)
        {
            summary.AppendLine("terrain dry hollows by water balance: not measured | the drainage's hollow balance is not on this map");
            return;
        }
        // Where the balance stands lake water: the lake layer's own law (SurfaceWaterModel.Lakes), each still-water body a flowing
        // river leaves of a hollow judged by the one lake rule on its own.
        var lake = Environment.EnvironmentLayerDefOf.LL_SurfaceWater.GetModExtension<Layers.SurfaceWaterExtension>() ?? new Layers.SurfaceWaterExtension();
        RiverSystem rivers = map.GetComponent<Environment.MapComponent_Environment>()?.PlannedRivers;
        float[] river = rivers?.WaterLevel;
        bool InRiver(int i) => river != null && !float.IsNaN(river[i]);
        // As in the lake layer: a river's dry bars hold no lake (RiverSystem.DryBed).
        bool[] lakeWater = DryHollowBalance.LakeWater(drainage.Ground, drainage.Spill, drainage.HollowLevel, i => InRiver(i) || rivers != null && rivers.DryBed(i),
            i => InRiver(i) && !(rivers.Still != null && rivers.Still[i]), lake.HoldsLake, sizeX, landform.Length / sizeX, WaterDefinition.MinDepth);
        DryHollowBalance.Verdict v = DryHollowBalance.Judge(labels, regions, drainage.Ground, drainage.HollowLevel, lakeWater);
        float Share(int cells) => land > 0 ? cells * 100f / land : 0f;
        summary.AppendLine($"terrain dry hollows by water balance: {(v.Fails ? "FAIL" : "ok")} | {v.Wet} of {regions} dry hollows ({Share(v.WetCells):F2}% of land) " +
                           $"lie where the closed-basin water balance holds a lake" +
                           (v.FirstWetAt >= 0 ? $" (first at {v.FirstWetAt % sizeX},{v.FirstWetAt / sizeX})" : "") +
                           $"; playas (dry by the water balance and the lake rule): {v.Playas} hollows, {Share(v.PlayaCells):F2}% of land; " +
                           $"outside the balanced hollows: {v.Unbalanced} hollows, {Share(v.UnbalancedCells):F2}% of land");
    }

    /// <summary>
    /// #186 grain order 4 (measurement only, grain classes on): for the three largest dry hollows, what each aggradation pass did to
    /// the hollow's floor and its rim (<see cref="AggradationDiagnosis.History"/>): whether the passes built the bowl (the rim rose
    /// more than the floor) or it was there before them. Own lines, printed only when the generator kept the pass copies.
    /// </summary>
    private static void DryHollowHistory(Map map, int[] labels, int regions, float[] filled, float[] landform, int sizeX, int sizeZ, StringBuilder summary)
    {
        RiverSystem rivers = map.GetComponent<Environment.MapComponent_Environment>()?.PlannedRivers;
        if (rivers?.Aggradation == null || regions == 0)
            return;
        var size = new int[regions];
        var depth = new float[regions];
        var at = new int[regions];
        for (int i = 0; i < labels.Length; i++)
        {
            int l = labels[i];
            if (l < 0)
                continue;
            size[l]++;
            float d = filled[i] - landform[i];
            if (d > depth[l])
            {
                depth[l] = d;
                at[l] = i;
            }
        }
        var order = new System.Collections.Generic.List<int>();
        for (int l = 0; l < regions; l++)
            order.Add(l);
        order.Sort((a, b) => size[b] != size[a] ? size[b].CompareTo(size[a]) : a.CompareTo(b));
        for (int r = 0; r < order.Count && r < 3; r++)
        {
            int l = order[r];
            summary.AppendLine($"terrain hollows pass history (#186 grain order 4) {size[l]} cells, deepest {depth[l]:F2} m at {at[l] % sizeX},{at[l] / sizeX}: " +
                               AggradationDiagnosis.History(i => labels[i] == l, rivers.Aggradation, sizeX, sizeZ, rivers.FinalGrains?.P.grains));
        }
    }

    /// <summary>
    /// The water balance of the map's closed hollows (P23 extended, #149): how many stand full to their spill level, part
    /// full or dry, by floor class, and how many lie below the water table (fed from below). From the drainage's hollow
    /// balance (<see cref="Drainage.Hollows"/>): hollows deep and large enough to hold a lake.
    /// </summary>
    private static void ClosedHollowBalance(Map map, StringBuilder summary)
    {
        Drainage drainage = map.GetComponent<Environment.MapComponent_Environment>()?.PlannedDrainage;
        if (drainage?.Hollows == null)
            return;
        var lake = Environment.EnvironmentLayerDefOf.LL_SurfaceWater.GetModExtension<Layers.SurfaceWaterExtension>() ?? new Layers.SurfaceWaterExtension();
        FloorSeepageRules rules = FloorSeepageDef.Current.Rules;
        int classes = rules.ClassNames.Length;
        var full = new int[classes];
        var part = new int[classes];
        var dry = new int[classes];
        int fed = 0;
        foreach (Drainage.HollowRecord h in drainage.Hollows)
        {
            if (h.WaterTableDepth < 0f)
                fed++;
            if (h.Level >= h.Spill - 1e-3f)
                full[h.FloorClass]++;
            else if (!lake.HoldsLake(h.Floor, h.Level))
                dry[h.FloorClass]++;
            else
                part[h.FloorClass]++;
        }
        var byFloor = new StringBuilder();
        for (int k = 0; k < classes; k++)
        {
            if (full[k] + part[k] + dry[k] > 0)
                byFloor.Append($" {rules.ClassNames[k]} {full[k] + part[k] + dry[k]} ({full[k]}/{part[k]}/{dry[k]});");
        }
        int sum(int[] v) { int t = 0; foreach (int x in v) t += x; return t; }
        summary.AppendLine($"closed hollows (P23 seepage): {drainage.Hollows.Count} closed; {sum(full)} full, {sum(part)} part-full, {sum(dry)} dry; " +
                           $"{fed} below the water table; by floor (full/part/dry):" + (byFloor.Length > 0 ? byFloor.ToString() : " none"));
    }
}
