using System.IO;
using RimWorld;
using UnityEngine;
using Verse;

namespace LivingLandscapes.DevTools;

/// <summary>
/// "-ll-export-render" (or "-ll-export-render=16", pixels per cell): one picture of the whole map drawn by the game's own
/// renderer (ground, plants, buildings, shadows, this mod's canopy shade), written as Render.png beside the layer images,
/// for comparing two builds by eye. A second camera, copied from the game's, looks at the whole map and renders into a
/// texture, the way vanilla captures the ground under a gravship (<see cref="GravshipCapturer"/>); the game's own
/// camera cannot zoom out that far. The map is shown at a clear noon with the fog lifted, so two runs of one map match.
/// Checked once against a real screenshot of the same paused clear noon (a rainforest map with sea, lakes, river
/// channels and haze): ground, plants, sea, lakes and the haze match. Differences: the deepest parts of river channels
/// are near black on screen and lighter here (the game shades water with a second camera pass this capture does not
/// get; pointing that pass at the whole map was tried and changed nothing), the picture is slightly brighter overall,
/// and it carries no pawn name labels.
/// The capture pauses the game and changes its clock, weather and fog and does not put them back, so a test run takes
/// it as its last act (<see cref="TestRun"/>). Inactive without its launch argument.
/// </summary>
public static class MapRenderExporter
{
    private const int DefaultPixelsPerCell = 8;

    /// <summary>Frames to wait before the picture is taken: the sky and the light overlay settle on the new time.</summary>
    private const int SettleFrames = 4;

    /// <summary>Height of the capture camera above the ground: the game's own camera at its closest, as vanilla's gravship capture uses.</summary>
    private const float CameraHeight = 15f;

    private static Camera camera;
    private static RenderTexture texture;
    private static int framesLeft;
    private static string path;

    public static bool Requested => GenCommandLine.CommandLineArgPassed("ll-export-render") || GenCommandLine.TryGetCommandLineArg("ll-export-render", out _);

    /// <summary>True from <see cref="Begin"/> until the picture is written or the capture has failed.</summary>
    public static bool Pending { get; private set; }

    public static void Begin(Map map)
    {
        try
        {
            int pixelsPerCell = DefaultPixelsPerCell;
            if (GenCommandLine.TryGetCommandLineArg("ll-export-render", out string text) && int.TryParse(text, out int parsed) && parsed > 0)
                pixelsPerCell = parsed;
            // One texture: no larger than the graphics device takes.
            int longest = Mathf.Max(map.Size.x, map.Size.z);
            pixelsPerCell = Mathf.Max(1, Mathf.Min(pixelsPerCell, SystemInfo.maxTextureSize / longest));
            Directory.CreateDirectory(LayerImageExporter.Folder);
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
            camera.Fit(whole, CameraHeight);
            texture = RenderTexture.GetTemporary(map.Size.x * pixelsPerCell, map.Size.z * pixelsPerCell, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default, 1);
            camera.targetTexture = texture;
            // The game draws only what its own camera sees; vanilla's gravship capture widens that, here to the whole map.
            GravshipCapturer.GravshipCaptureBounds = whole;
            GravshipCapturer.IsGravshipRenderInProgress = true;
            // Rendered by hand from the map's per-frame update (Tick): a test window is minimised, and an enabled camera is
            // not rendered then.
            camera.enabled = false;
            framesLeft = SettleFrames;
            Pending = true;
            Log.Message($"[LivingLandscapes] Map render: capturing {map} at {pixelsPerCell} px per cell ({texture.width} x {texture.height}), clear noon.");
        }
        catch (System.Exception e)
        {
            Log.Error($"[LivingLandscapes] Map render could not start: {e}");
            End();
        }
    }

    /// <summary>
    /// Called every frame from the map's update while a capture is pending: waits for the sky to settle, then renders the
    /// frame once and writes the picture.
    /// </summary>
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
        }
        catch (System.Exception e)
        {
            Log.Error($"[LivingLandscapes] Map render failed: {e}");
        }
        End();
        if (GenCommandLine.CommandLineArgPassed("ll-export"))
            LayerImageExporter.WriteLog();
    }

    /// <summary>Ends a capture, written or failed: nothing here may keep a run from closing.</summary>
    private static void End()
    {
        Pending = false;
        GravshipCapturer.IsGravshipRenderInProgress = false;
        try
        {
            if (Find.ScreenshotModeHandler != null)
                Find.ScreenshotModeHandler.Active = false;
            RenderTexture.active = null;
            if (texture != null)
                RenderTexture.ReleaseTemporary(texture);
            // A camera whose scene was unloaded under it (a reload) is already gone.
            if (camera != null)
                Object.Destroy(camera.gameObject);
        }
        catch (System.Exception e)
        {
            Log.Warning($"[LivingLandscapes] Map render: cleanup failed: {e.Message}");
        }
        camera = null;
        texture = null;
    }
}
