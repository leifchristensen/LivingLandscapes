using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using LivingLandscapes.Geology;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace LivingLandscapes.DevTools;

/// <summary>
/// Reuses the world map of a test run: "-ll-world-store=&lt;folder&gt;" saves each world quicktest makes and loads it the next
/// time the same world is asked for. Making the world takes about a third of a test run, and most runs ask for a world that was
/// made before. Inactive without the switch and outside quicktest.
///
/// The map made on a loaded world must equal the map made on a fresh one, bit for bit. The game's own save rounds the tiles
/// (height to a metre, rain to a millimetre) and mods save only part of their climate, so the exact values are stored beside
/// it. What a stored world depends on is in its name (<see cref="SavedTestWorldKey"/>): when any of that changes, the world is
/// made again. The world is stored just before <see cref="World.FinalizeInit"/>, the last step of
/// <see cref="WorldGenerator.GenerateWorld"/>, with the random state; a loaded world then goes through the same last steps.
/// </summary>
public static class SavedTestWorld
{
    /// <summary>The launch argument that names the folder with the stored worlds.</summary>
    public const string Argument = "ll-world-store";

    private const int BufferSize = 1 << 20;
    private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    // What a tile remembers once asked. It can be older than the finished world (a mod's world step may ask for the yearly
    // temperatures before the climate is complete), and the plants a map can hold follow the remembered value.
    private static readonly AccessTools.FieldRef<Tile, float?> WarmestOf = AccessTools.FieldRefAccess<Tile, float?>("cachedMaxTemp");
    private static readonly AccessTools.FieldRef<Tile, float?> ColdestOf = AccessTools.FieldRefAccess<Tile, float?>("cachedMinTemp");
    private static readonly AccessTools.FieldRef<Tile, bool?> SecondBiomeKnown = AccessTools.FieldRefAccess<Tile, bool?>("tmpHasSecondaryBiome");
    private static readonly AccessTools.FieldRef<Tile, BiomeDef> SecondBiomeOf = AccessTools.FieldRefAccess<Tile, BiomeDef>("tmpSecondaryBiome");

    // The kinds of site the game may place, per planet layer. The game adds all of them again each time a world is constructed
    // and never clears the list; a loaded world is constructed once more than a new one, and would draw other sites.
    private static readonly Dictionary<PlanetLayerDef, List<GeneratedLocationDef>> SiteKinds =
        AccessTools.StaticFieldRefAccess<Dictionary<PlanetLayerDef, List<GeneratedLocationDef>>>(typeof(WorldComponent_LocationGenerator), "LayerList");

    private static readonly PropertyInfo RandomState = AccessTools.Property(typeof(Rand), "StateCompressed");

    /// <summary>The file (without extension) the world now being made is stored under, and what it depends on; null when it is not to be stored.</summary>
    private static string storeAs, storeKey;

    private static string Folder => GenCommandLine.TryGetCommandLineArg(Argument, out string folder) && !folder.NullOrEmpty() ? folder : null;

    /// <summary>The stored world for these settings, ready for use, or null: then the game makes it, and it is stored.</summary>
    internal static World TryLoad(string settings)
    {
        storeAs = null;
        if (Folder == null)
            return null;
        var watch = Stopwatch.StartNew();
        string key = SavedTestWorldKey.Text(settings);
        string file = Path.Combine(Folder, CodeFingerprint.HashOf(key));
        Log.Message($"[LivingLandscapes] Test world {file}: key made in {watch.ElapsedMilliseconds} ms.");
        if (!File.Exists(file + ".xml") || !File.Exists(file + ".bin"))
        {
            storeAs = file;
            storeKey = key;
            return null;
        }
        watch.Restart();
        Rand.PushState();
        try
        {
            World world = Load(file);
            world.FinalizeInit(fromLoad: false);
            // The rest of WorldGenerator.GenerateWorld: the player's faction.
            Find.Scenario.PostWorldGenerate();
            if (!ModsConfig.IdeologyActive)
                Find.Scenario.PostIdeoChosen();
            // The date says when the world was last used: the test scripts delete worlds nobody uses any more.
            File.SetLastWriteTimeUtc(file + ".bin", DateTime.UtcNow);
            Log.Message($"[LivingLandscapes] Test world loaded from {file} in {watch.ElapsedMilliseconds} ms.");
            return world;
        }
        catch (Exception e)
        {
            // This run fails; without the files the next one makes the world again.
            Log.Error($"[LivingLandscapes] Test world {file} could not be loaded and will be deleted; run the test again: {e}");
            Scribe.ForceStop();
            foreach (string extension in new[] { ".bin", ".xml", ".txt" })
            {
                try
                {
                    File.Delete(file + extension);
                }
                catch (Exception kept) when (kept is IOException or UnauthorizedAccessException)
                {
                    Log.Warning($"[LivingLandscapes] {file}{extension} could not be deleted: {kept.Message}");
                }
            }
            throw;
        }
        finally
        {
            Rand.PopState();
            Current.CreatingWorld = null;
        }
    }

    /// <summary>Stores the world being made, at the moment its generation steps are done.</summary>
    internal static void StoreIfAsked(World world)
    {
        if (storeAs == null || world != Current.CreatingWorld)
            return;
        string file = storeAs;
        storeAs = null;
        var watch = Stopwatch.StartNew();
        object random = RandomState.GetValue(null);
        string part = file + "." + Process.GetCurrentProcess().Id;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file + ".txt", storeKey + "\nNot copied by this mod (the world has them only if the game or their own mod saves them): "
                                             + string.Join(", ", world.components.SelectMany(OtherFields)) + "\n");
            using (var writer = new BinaryWriter(new BufferedStream(new ZLibStream(File.Create(part + ".bin"), CompressionLevel.Fastest), BufferSize)))
            {
                writer.Write((ulong)random);
                // The two world settings the game's own save leaves out.
                writer.Write((int)world.info.overallPopulation);
                writer.Write((int)world.info.landmarkDensity);
                WriteTiles(writer, world);
                WriteComponents(writer, world);
                WriteSiteKinds(writer);
                // What this mod works out once per world and remembers. It can be older than the finished world, and loading
                // can ask for it while the tiles are half read.
                WriteArray(writer, WorldAltitude.Remembered);
                (int layer, float[] flow, int[] downstream) = WorldFlow.Remembered;
                writer.Write(layer);
                WriteArray(writer, flow);
                WriteArray(writer, downstream);
            }
            Scribe.saver.InitSaving(part + ".xml", "testworld");
            Scribe_Deep.Look(ref Current.Game.uniqueIDsManager, "uniqueIDsManager");
            Scribe_Deep.Look(ref world, "world");
            Scribe.saver.FinalizeSaving();
            // Another test game may have stored the same world meanwhile: the first one stays.
            foreach (string extension in new[] { ".bin", ".xml" })
            {
                if (File.Exists(file + extension))
                    File.Delete(part + extension);
                else
                    File.Move(part + extension, file + extension);
            }
            Log.Message($"[LivingLandscapes] Test world stored as {file} in {watch.ElapsedMilliseconds} ms.");
        }
        catch (Exception e)
        {
            Scribe.ForceStop();
            Log.Warning($"[LivingLandscapes] Test world not stored: {e}");
        }
        finally
        {
            RandomState.SetValue(null, random);
        }
    }

    private static World Load(string file)
    {
        World world = Current.CreatingWorld = new World();
        Scribe.loader.InitLoading(file + ".xml");
        Scribe_Deep.Look(ref Current.Game.uniqueIDsManager, "uniqueIDsManager");
        if (Scribe.EnterNode("world"))
        {
            try
            {
                world.ExposeData();
                Scribe.loader.crossRefs.RegisterForCrossRefResolve(world);
            }
            finally
            {
                Scribe.ExitNode();
            }
        }
        Scribe.loader.FinalizeLoading();
        using var reader = new BinaryReader(new BufferedStream(new ZLibStream(File.OpenRead(file + ".bin"), CompressionMode.Decompress), BufferSize));
        ulong random = reader.ReadUInt64();
        world.info.overallPopulation = (OverallPopulation)reader.ReadInt32();
        world.info.landmarkDensity = (LandmarkDensity)reader.ReadInt32();
        ReadTiles(reader, world);
        ReadComponents(reader, world);
        ReadSiteKinds(reader);
        WorldAltitude.Remembered = ReadArray<float>(reader);
        WorldFlow.Remembered = (reader.ReadInt32(), ReadArray<float>(reader), ReadArray<int>(reader));
        RandomState.SetValue(null, random);
        return world;
    }

    private static IEnumerable<PlanetLayer> Layers(World world) => world.grid.PlanetLayers.OrderBy(x => x.Key).Select(x => x.Value);

    private static void WriteTiles(BinaryWriter writer, World world)
    {
        foreach (PlanetLayer layer in Layers(world))
        {
            writer.Write(layer.TilesCount);
            for (int i = 0; i < layer.TilesCount; i++)
            {
                Tile tile = layer[i];
                writer.Write(tile.PrimaryBiome.shortHash);
                writer.Write(tile.elevation);
                writer.Write(tile.temperature);
                writer.Write(tile.rainfall);
                writer.Write(tile.swampiness);
                writer.Write(tile.pollution);
                writer.Write((byte)tile.hilliness);
                WriteList(writer, tile.mutatorsNullable, m => writer.Write(m.shortHash));
                writer.Write(WarmestOf(tile) ?? float.NaN);
                writer.Write(ColdestOf(tile) ?? float.NaN);
                writer.Write((sbyte)(SecondBiomeKnown(tile) is bool known ? (known ? 1 : 0) : -1));
                writer.Write(SecondBiomeOf(tile)?.shortHash ?? (ushort)0);
                if (tile is not SurfaceTile surface)
                    continue;
                writer.Write(surface.riverDist);
                WriteList(writer, surface.potentialRivers, link => { writer.Write(link.neighbor.tileId); writer.Write(link.river.shortHash); });
                WriteList(writer, surface.potentialRoads, link => { writer.Write(link.neighbor.tileId); writer.Write(link.road.shortHash); });
            }
        }
    }

    private static void ReadTiles(BinaryReader reader, World world)
    {
        foreach (PlanetLayer layer in Layers(world))
        {
            int count = reader.ReadInt32();
            if (count != layer.TilesCount)
                throw new InvalidDataException($"Stored world: {count} tiles for a layer of {layer.TilesCount}.");
            for (int i = 0; i < count; i++)
            {
                Tile tile = layer[i];
                tile.PrimaryBiome = DefDatabase<BiomeDef>.GetByShortHash(reader.ReadUInt16());
                tile.elevation = reader.ReadSingle();
                tile.temperature = reader.ReadSingle();
                tile.rainfall = reader.ReadSingle();
                tile.swampiness = reader.ReadSingle();
                tile.pollution = reader.ReadSingle();
                tile.hilliness = (Hilliness)reader.ReadByte();
                tile.mutatorsNullable = ReadList(reader, () => DefDatabase<TileMutatorDef>.GetByShortHash(reader.ReadUInt16()));
                float warmest = reader.ReadSingle(), coldest = reader.ReadSingle();
                WarmestOf(tile) = float.IsNaN(warmest) ? null : warmest;
                ColdestOf(tile) = float.IsNaN(coldest) ? null : coldest;
                sbyte second = reader.ReadSByte();
                SecondBiomeKnown(tile) = second < 0 ? null : second == 1;
                ushort secondBiome = reader.ReadUInt16();
                SecondBiomeOf(tile) = secondBiome == 0 ? null : DefDatabase<BiomeDef>.GetByShortHash(secondBiome);
                if (tile is not SurfaceTile surface)
                    continue;
                surface.riverDist = reader.ReadInt32();
                surface.potentialRivers = ReadList(reader, () => new SurfaceTile.RiverLink
                    { neighbor = new PlanetTile(reader.ReadInt32(), layer), river = DefDatabase<RiverDef>.GetByShortHash(reader.ReadUInt16()) });
                surface.potentialRoads = ReadList(reader, () => new SurfaceTile.RoadLink
                    { neighbor = new PlanetTile(reader.ReadInt32(), layer), road = DefDatabase<RoadDef>.GetByShortHash(reader.ReadUInt16()) });
            }
        }
    }

    /// <summary>A list with its order, and null apart from empty: both can decide what a later step does.</summary>
    private static void WriteList<T>(BinaryWriter writer, List<T> list, Action<T> write)
    {
        writer.Write(list == null ? -1 : list.Count);
        list?.ForEach(write);
    }

    private static List<T> ReadList<T>(BinaryReader reader, Func<T> read)
    {
        int count = reader.ReadInt32();
        if (count < 0)
            return null;
        var list = new List<T>(count);
        for (int k = 0; k < count; k++)
            list.Add(read());
        return list;
    }

    /// <summary>Every number and array of numbers a world component holds (Realistic Planets 2 keeps its climate there).</summary>
    private static void WriteComponents(BinaryWriter writer, World world)
    {
        foreach (WorldComponent component in world.components)
        {
            foreach (FieldInfo field in NumberFields(component.GetType()))
            {
                writer.Write(component.GetType().FullName);
                writer.Write(field.DeclaringType.FullName + "." + field.Name);
                Type number = field.FieldType.IsArray ? field.FieldType.GetElementType() : field.FieldType;
                object value = field.GetValue(component);
                Array values = field.FieldType.IsArray ? (Array)value : Array.CreateInstance(number, 1);
                if (!field.FieldType.IsArray)
                    values.SetValue(value, 0);
                writer.Write(values == null ? -1 : values.Length);
                if (values != null)
                    AccessTools.Method(typeof(SavedTestWorld), nameof(WriteNumbers)).MakeGenericMethod(number).Invoke(null, new object[] { writer, values });
            }
        }
        writer.Write("");
    }

    private static void ReadComponents(BinaryReader reader, World world)
    {
        for (string type = reader.ReadString(); type != ""; type = reader.ReadString())
        {
            string name = reader.ReadString();
            int length = reader.ReadInt32();
            WorldComponent component = world.components.First(c => c.GetType().FullName == type);
            FieldInfo field = NumberFields(component.GetType()).First(f => f.DeclaringType.FullName + "." + f.Name == name);
            Type number = field.FieldType.IsArray ? field.FieldType.GetElementType() : field.FieldType;
            object values = length < 0 ? null : AccessTools.Method(typeof(SavedTestWorld), nameof(ReadNumbers)).MakeGenericMethod(number).Invoke(null, new object[] { reader, length });
            field.SetValue(component, field.FieldType.IsArray ? values : ((Array)values).GetValue(0));
        }
    }

    private static void WriteSiteKinds(BinaryWriter writer)
    {
        writer.Write(SiteKinds.Count);
        foreach (KeyValuePair<PlanetLayerDef, List<GeneratedLocationDef>> layer in SiteKinds)
        {
            writer.Write(layer.Key.defName);
            WriteList(writer, layer.Value, kind => writer.Write(kind.defName));
        }
    }

    private static void ReadSiteKinds(BinaryReader reader)
    {
        SiteKinds.Clear();
        for (int layers = reader.ReadInt32(); layers > 0; layers--)
            SiteKinds[DefDatabase<PlanetLayerDef>.GetNamed(reader.ReadString())] = ReadList(reader, () => DefDatabase<GeneratedLocationDef>.GetNamed(reader.ReadString()));
    }

    private static IEnumerable<FieldInfo> NumberFields(Type type)
    {
        for (; type != null && type != typeof(WorldComponent); type = type.BaseType)
        {
            foreach (FieldInfo field in type.GetFields(InstanceFields))
            {
                if (IsNumber(field.FieldType) || (field.FieldType.IsArray && field.FieldType.GetArrayRank() == 1 && IsNumber(field.FieldType.GetElementType())))
                    yield return field;
            }
        }
    }

    /// <summary>The changeable fields of a world component that <see cref="NumberFields"/> leaves out, for a reader who looks for a difference.</summary>
    private static IEnumerable<string> OtherFields(WorldComponent component)
    {
        var copied = new HashSet<FieldInfo>(NumberFields(component.GetType()));
        for (Type type = component.GetType(); type != null && type != typeof(WorldComponent); type = type.BaseType)
        {
            foreach (FieldInfo field in type.GetFields(InstanceFields).Where(f => !copied.Contains(f)))
                yield return $"{type.Name}.{field.Name}";
        }
    }

    /// <summary>A number, a truth value, an enum, or a structure of these (a vector).</summary>
    private static bool IsNumber(Type type) =>
        type.IsEnum || (type.IsPrimitive && type != typeof(IntPtr) && type != typeof(UIntPtr))
        || (type.IsValueType && !type.IsPrimitive && !type.IsGenericType && type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) is { Length: > 0 } fields
            && fields.All(f => f.FieldType != type && IsNumber(f.FieldType)));

    private static void WriteArray<T>(BinaryWriter writer, T[] values) where T : unmanaged
    {
        writer.Write(values?.Length ?? -1);
        if (values != null)
            WriteNumbers(writer, values);
    }

    private static T[] ReadArray<T>(BinaryReader reader) where T : unmanaged
    {
        int length = reader.ReadInt32();
        return length < 0 ? null : ReadNumbers<T>(reader, length);
    }

    private static void WriteNumbers<T>(BinaryWriter writer, T[] values) where T : unmanaged => writer.Write(MemoryMarshal.AsBytes(new ReadOnlySpan<T>(values)));

    private static T[] ReadNumbers<T>(BinaryReader reader, int length) where T : unmanaged
    {
        var values = new T[length];
        reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(values.AsSpan()));
        return values;
    }
}
