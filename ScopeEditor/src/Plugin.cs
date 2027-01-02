using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
#if !SPT4
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.IL2CPP.Configuration;
#endif
using UnityEngine;

namespace ScopeEditor;

[BepInPlugin(Guid, "Scope Editor", "1.2.0")]
#if SPT4
public sealed class Plugin : BaseUnityPlugin
#else
public sealed class Plugin : BasePlugin
#endif
{
    public const string Guid = "com.scopeeditor.client";

#if SPT4
    internal new static ManualLogSource Logger;
#else
    internal static ManualLogSource Logger;
#endif
    internal static EditorData Data;
    internal static ConfigEntry<KeyboardShortcut> ToggleKey;
    internal static ConfigEntry<float> UiScale;
    internal static ConfigEntry<bool> SnapToRail;
    internal static ConfigEntry<bool> MoveMount;
    internal static ConfigEntry<float> InRaidSize;
    internal static ConfigEntry<KeyboardShortcut> DecreaseSizeKey;
    internal static ConfigEntry<KeyboardShortcut> IncreaseSizeKey;
    internal static ConfigEntry<float> InRaidStep;
    internal static ConfigEntry<bool> ShowInRaidHud;

    /// <summary>Weapon Customizer is installed. It moves the slots themselves, so both together would add up.</summary>
    internal static bool MovedByOtherMod { get; private set; }

    /// <summary>Folder for the user's own PNGs.</summary>
    internal static string PngFolder;
    /// <summary>Reticles copied out of the game's scopes, so a raid never has to load another scope's bundle.</summary>
    internal static string CacheFolder;

#if SPT4
    // Runs when all mods are loaded.
    private void Start()
    {
        MovedByOtherMod = BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("com.tyfon.weaponcustomizer");
        if (MovedByOtherMod) Logger.LogInfo("Weapon Customizer is installed, so it moves the scopes. Moving them in Scope Editor is off.");
        foreach (var plugin in BepInEx.Bootstrap.Chainloader.PluginInfos.Values)
            if (plugin.Metadata.Name == "Scope Reticle Rescaler")
                Logger.LogWarning("Scope Reticle Rescaler is installed too. Sizes set there hide or multiply what you set in Scope Editor. Use only one of them.");
    }

    private void Awake()
    {
        Logger = base.Logger;
#else
    public override void Load()
    {
        Logger = Log;
#endif
        var root = Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? Path.Combine(BepInEx.Paths.PluginPath, "ScopeEditor");
        PngFolder = Directory.CreateDirectory(Path.Combine(root, "reticles")).FullName;
        CacheFolder = Directory.CreateDirectory(Path.Combine(root, "cache")).FullName;
        Data = new EditorData(Path.Combine(root, "settings.json"), Logger.LogWarning);

        ToggleKey = Config.Bind("Editor", "Open or close", new KeyboardShortcut(KeyCode.F7),
            "Opens the scope editor on the edit build and weapon modding screens. There is also a button.");
        UiScale = Config.Bind("Editor", "Window size", 1f,
            new ConfigDescription("Size of the editor window.", new AcceptableValueRange<float>(0.7f, 2f)));
        SnapToRail = Config.Bind("Position", "Snap to rail slots", false,
            "Moves the scope one Picatinny slot at a time.");
        MoveMount = Config.Bind("Position", "Move the mount too", true,
            "If the scope sits in a mount, the mount slides along the rail with it.");

        InRaidSize = Config.Bind("In-Raid Reticle Size", "Reticle size", 1f,
            new ConfigDescription(
                "Size of the currently active sight's reticle in raid (0.1 = 10%, 1.0 = 100%, 4.0 = 400%). Updates automatically for your current sight and saves to it.",
                new AcceptableValueRange<float>(SightSettings.MinSize, SightSettings.MaxSize)));
        DecreaseSizeKey = Config.Bind("In-Raid Reticle Size", "Decrease reticle size",
            new KeyboardShortcut(KeyCode.Minus, KeyCode.LeftAlt),
            "Keybind to shrink the active sight's reticle while in raid.");
        IncreaseSizeKey = Config.Bind("In-Raid Reticle Size", "Increase reticle size",
            new KeyboardShortcut(KeyCode.Equals, KeyCode.LeftAlt),
            "Keybind to enlarge the active sight's reticle while in raid.");
        InRaidStep = Config.Bind("In-Raid Reticle Size", "Keybind step", 0.05f,
            new ConfigDescription(
                "How much each key press changes the reticle size (0.05 = 5%).",
                new AcceptableValueRange<float>(0.01f, 0.5f)));
        ShowInRaidHud = Config.Bind("In-Raid Reticle Size", "Show size indicator", true,
            "Briefly shows the reticle size on screen when resized with keybinds in raid.");

        InRaidResize.Init();
        Patches.Apply();
#if SPT4
        gameObject.AddComponent<EditorBehaviour>();
#else
        AddComponent<EditorBehaviour>();
#endif
        Logger.LogInfo("Scope Editor loaded. Put your own reticles in " + PngFolder);
    }
}

public sealed class EditorBehaviour : MonoBehaviour
{
    private float _nextError;

#if !SPT4
    public EditorBehaviour(IntPtr pointer) : base(pointer) { }
#endif

    private void Update()
    {
        try
        {
            ReticleLibrary.Update();
            SightLook.Animate();
            Editor.Update();
            InRaidResize.Update();
        }
        catch (Exception e) { Report(e); }
    }

    private void OnGUI()
    {
        try
        {
            Editor.Draw();
            InRaidResize.DrawHud();
        }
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
