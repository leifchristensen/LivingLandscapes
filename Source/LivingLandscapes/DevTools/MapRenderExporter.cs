using System.IO;
using RimWorld;
using UnityEngine;
using Verse;

namespace LivingLandscapes.DevTools;

/// <summary>
/// "-ll-export-render" (or "-ll-export-render=16", pixels per cell): one picture of the whole map as the game draws it
/// (ground, plants, buildings, shadows, this mod's canopy shade), written as Render.png beside the layer images, for
/// comparing two builds by eye. A second camera, copied from the game's, looks at the whole map and renders into a
/// texture, the way vanilla captures the ground under a gravship (<see cref="GravshipCapturer"/>); the game's own
/// camera cannot zoom out that far. The map is shown at a clear noon with the fog lifted, so two runs of one map match.
/// Inactive without its launch argument.
/// </summary>
public static class MapRenderExporter
{
    private const int DefaultPixelsPerCell = 8;

    /// <summary>Frames to wait before the picture is taken: the sky and the light overlay settle on the new time.</summary>
    private const int SettleFrames = 4;

    private static Camera camera;
    private static RenderTexture texture;
    private static int framesLeft;
    private static string path;

    public static bool Requested => GenCommandLine.CommandLineArgPassed("ll-export-render") || GenCommandLine.TryGetCommandLineArg("ll-export-render", out _);

    /// <summary>True from <see cref="Begin"/> until the picture is written.</summary>
    public static bool Pending { get; private set; }

    public static void Begin(Map map)
    {
        int pixelsPerCell = DefaultPixelsPerCell;
        if (GenCommandLine.TryGetCommandLineArg("ll-export-render", out string text) && int.TryParse(text, out int parsed) && parsed > 0)
            pixelsPerCell = parsed;
        // One texture: no larger than the graphics device takes.
        int longest = Mathf.Max(map.Size.x, map.Size.z);
        pixelsPerCell = Mathf.Max(1, Mathf.Min(pixelsPerCell, SystemInfo.maxTextureSize / longest));
        path = Path.Combine(LayerImageExporter.Folder, "Render.png");

        // The same view on every run: paused, clear sky, local noon, nothing fogged, no overlays.
        Find.TickManager.Pause();
        map.weatherManager.curWeather = map.weatherManager.lastWeather = WeatherDefOf.Clear;
        float hour = GenLocalDate.HourFloat(map);
        Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + Mathf.RoundToInt(Mathf.Repeat(12f - hour, 24f) * GenDate.TicksPerHour));
        map.fogGrid.ClearAllFog();
        Find.ScreenshotModeHandler.Active = true;
        map.mapDrawer.RegenerateEverythingNow();

        var whole = new CellRect(0, 0, map.Size.x, map.Size.z);
        var holder = new GameObject("LL_MapRenderCamera");
        camera = holder.AddComponent<Camera>();
        camera.CopyFrom(Find.Camera);
        camera.Fit(whole, 15f);
        texture = RenderTexture.GetTemporary(map.Size.x * pixelsPerCell, map.Size.z * pixelsPerCell, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default, 1);
        camera.targetTexture = texture;
        // The game draws only what its own camera sees; vanilla's gravship capture widens that, here to the whole map.
        GravshipCapturer.GravshipCaptureBounds = whole;
        GravshipCapturer.IsGravshipRenderInProgress = true;
        // Rendered by hand in Tick, in the frame's own draw calls: a test window is minimised, and an enabled camera is not
        // rendered then.
        camera.enabled = false;
        framesLeft = SettleFrames;
        Pending = true;
        Log.Message($"[LivingLandscapes] Map render: capturing {map} at {pixelsPerCell} px per cell ({texture.width} x {texture.height}), clear noon.");
    }

    /// <summary>Called every frame while a capture is pending; writes the picture once the camera has rendered a few frames.</summary>
    public static void Tick()
    {
        if (!Pending || --framesLeft > 0)
            return;
        try
        {
            // This runs after the map queued this frame's meshes (Map.MapUpdate draws, then updates its components).
            camera.Render();
            camera.targetTexture = null;
            texture.SaveAsPNG(path);
            Log.Message($"[LivingLandscapes] Map render: wrote {path}.");
            if (GenCommandLine.CommandLineArgPassed("ll-export"))
                LayerImageExporter.WriteLog();
        }
        catch (System.Exception e)
        {
            Log.Error($"[LivingLandscapes] Map render failed: {e}");
        }
        finally
        {
            GravshipCapturer.IsGravshipRenderInProgress = false;
            Find.ScreenshotModeHandler.Active = false;
            RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(texture);
            Object.Destroy(camera.gameObject);
            camera = null;
            texture = null;
            Pending = false;
        }
    }
}
