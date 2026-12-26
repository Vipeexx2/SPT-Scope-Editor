using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.IL2CPP.Configuration;
using UnityEngine;

namespace ScopeEditor;

[BepInPlugin(Guid, "Scope Editor", "1.0.0")]
public sealed class Plugin : BasePlugin
{
    public const string Guid = "com.scopeeditor.client";

    internal static ManualLogSource Logger;
    internal static EditorData Data;
    internal static ConfigEntry<KeyboardShortcut> ToggleKey;
    internal static ConfigEntry<float> UiScale;
    internal static ConfigEntry<bool> SnapToRail;
    internal static ConfigEntry<bool> MoveMount;

    /// <summary>Folder for the user's own PNGs.</summary>
    internal static string PngFolder;
    /// <summary>Reticles copied out of the game's scopes, so a raid never has to load another scope's bundle.</summary>
    internal static string CacheFolder;

    public override void Load()
    {
        Logger = Log;
        var root = Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? Path.Combine(BepInEx.Paths.PluginPath, "ScopeEditor");
        PngFolder = Directory.CreateDirectory(Path.Combine(root, "reticles")).FullName;
        CacheFolder = Directory.CreateDirectory(Path.Combine(root, "cache")).FullName;
        Data = new EditorData(Path.Combine(root, "settings.json"), Log.LogWarning);

        ToggleKey = Config.Bind("Editor", "Open or close", new KeyboardShortcut(KeyCode.F7),
            "Opens the scope editor on the edit build and weapon modding screens. There is also a button.");
        UiScale = Config.Bind("Editor", "Window size", 1f,
            new ConfigDescription("Size of the editor window.", new AcceptableValueRange<float>(0.7f, 2f)));
        SnapToRail = Config.Bind("Position", "Snap to rail slots", false,
            "Moves the scope one Picatinny slot at a time.");
        MoveMount = Config.Bind("Position", "Move the mount too", true,
            "If the scope sits in a mount, the mount slides along the rail with it.");

        Patches.Apply();
        AddComponent<EditorBehaviour>();
        Log.LogInfo("Scope Editor loaded. Put your own reticles in " + PngFolder);
    }
}

public sealed class EditorBehaviour : MonoBehaviour
{
    private float _nextError;

    public EditorBehaviour(IntPtr pointer) : base(pointer) { }

    private void Update()
    {
        try
        {
            ReticleLibrary.Update();
            SightLook.Animate();
            Editor.Update();
        }
        catch (Exception e) { Report(e); }
    }

    private void OnGUI()
    {
        try { Editor.Draw(); }
        catch (Exception e) { Report(e); }
    }

    private void OnApplicationQuit() => Editor.SaveNow();

    // The same error can come back every frame; one line every few seconds is enough.
    private void Report(Exception e)
    {
        if (Time.unscaledTime < _nextError) return;
        _nextError = Time.unscaledTime + 5f;
        Plugin.Logger.LogError(e);
    }
}
