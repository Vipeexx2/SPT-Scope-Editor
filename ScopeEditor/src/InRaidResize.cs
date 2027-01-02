using System;
using System.Linq;
using BepInEx.Configuration;
#if !SPT4
using BepInEx.Unity.IL2CPP.Configuration;
#endif
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace ScopeEditor;

/// <summary>
/// Resizes the active sight's reticle live in raid (and the hideout shooting range) via two keybinds
/// and the F12 Configuration Manager slider, saving changes to settings.json automatically.
/// </summary>
internal static class InRaidResize
{
    private const float SyncInterval = 0.15f;
    private const float HudDuration = 1.5f;
    private const float HudFadeDuration = 0.4f;

    private static bool _initialized;
    private static bool _syncingSlider;
    private static float _nextSync;
    private static string _lastKey;
    private static float _lastSize = -1f;

    private static string _hudText = "";
    private static float _hudUntil;
    private static GUIStyle _hudStyle;

    public static void Init()
    {
        if (_initialized) return;
        _initialized = true;
        Plugin.InRaidSize.SettingChanged += OnSliderChanged;
    }

    public static void Update()
    {
        var player = GamePlayerOwner.MyPlayer;
        if (player == null || Editor.IsOpen)
        {
            _lastKey = null;
            _lastSize = -1f;
            return;
        }

        var now = Time.unscaledTime;
        if (now >= _nextSync)
        {
            _nextSync = now + SyncInterval;
            SyncSliderFromActive(player);
        }

        // Ignore keybinds while a menu/inventory/F12 cursor is visible (also prevents triggering while rebinding).
        if (Cursor.visible) return;

        var dec = ShortcutMatch(Plugin.DecreaseSizeKey.Value);
        var inc = ShortcutMatch(Plugin.IncreaseSizeKey.Value);
        if (dec < 0 && inc < 0) return;

        // If both shortcuts share a MainKey with different modifiers, only fire the more specific one.
        var step = Mathf.Clamp(Plugin.InRaidStep.Value, 0.01f, 0.5f);
        var delta = inc > dec ? step : dec > inc ? -step : 0f;
        if (delta == 0f) return;

        var (scope, sight) = FindActive(player);
        if (scope == null || sight == null) return;

        var key = sight.SettingsKey(scope.TemplateId);
        var current = Plugin.Data.Find(key)?.Size ?? 1f;
        var next = RoundSize(current + delta);
        ApplySize(scope, sight, next, showHud: true, syncSlider: true);
    }

    public static void DrawHud()
    {
        if (!Plugin.ShowInRaidHud.Value || string.IsNullOrEmpty(_hudText)) return;
        var remaining = _hudUntil - Time.unscaledTime;
        if (remaining <= 0f) return;

        var alpha = remaining < HudFadeDuration ? Mathf.Clamp01(remaining / HudFadeDuration) : 1f;
        _hudStyle ??= new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 15,
            fontStyle = FontStyle.Bold,
            wordWrap = false
        };

        var content = new GUIContent(_hudText);
        var textSize = _hudStyle.CalcSize(content);
        var width = Mathf.Max(180f, textSize.x + 28f);
        var height = Mathf.Max(28f, textSize.y + 10f);
        var rect = new Rect((Screen.width - width) * 0.5f, Screen.height - 96f, width, height);

        var prevColor = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.65f * alpha);
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = new Color(1f, 1f, 1f, alpha);
        GUI.Label(rect, content, _hudStyle);
        GUI.color = prevColor;
    }

    private static void OnSliderChanged(object sender, EventArgs args)
    {
        if (_syncingSlider || Editor.IsOpen) return;
        var player = GamePlayerOwner.MyPlayer;
        if (player == null) return;

        var (scope, sight) = FindActive(player);
        if (scope == null || sight == null) return;

        var target = RoundSize(Plugin.InRaidSize.Value);
        ApplySize(scope, sight, target, showHud: false, syncSlider: false);
    }

    private static void SyncSliderFromActive(Player player)
    {
        var (scope, sight) = FindActive(player);
        if (scope == null || sight == null) return;

        var key = sight.SettingsKey(scope.TemplateId);
        var size = RoundSize(Plugin.Data.Find(key)?.Size ?? 1f);
        if (key == _lastKey && Mathf.Abs(size - _lastSize) <= 0.001f) return;

        _lastKey = key;
        _lastSize = size;
        WriteSlider(size);
    }

    private static void ApplySize(MountedItem scope, Sight sight, float size, bool showHud, bool syncSlider)
    {
        var key = sight.SettingsKey(scope.TemplateId);
        var settings = Plugin.Data.GetOrAdd(key);
        var changed = Mathf.Abs(settings.Size - size) > 0.001f;
        if (changed)
        {
            settings.Size = size;
            MountedItem.Refresh(key);
            Editor.MarkDirty();
        }

        _lastKey = key;
        _lastSize = size;
        if (syncSlider) WriteSlider(size);

        if (showHud && Plugin.ShowInRaidHud.Value)
        {
            _hudText = $"{LabelFor(scope, sight)}: {size * 100f:F0}%";
            _hudUntil = Time.unscaledTime + HudDuration;
        }
    }

    private static void WriteSlider(float size)
    {
        if (Mathf.Abs(Plugin.InRaidSize.Value - size) <= 0.001f) return;
        _syncingSlider = true;
        try { Plugin.InRaidSize.Value = size; }
        finally { _syncingSlider = false; }
    }

    private static (MountedItem Scope, Sight Sight) FindActive(Player player)
    {
        var pwa = player.ProceduralWeaponAnimation;
        if (pwa == null) return (null, null);

        var currentScope = pwa.CurrentScope;
        var cache = currentScope?.ScopePrefabCache;
        var aimingMod = currentScope?.Mod ?? pwa.CurrentAimingMod;
        return MountedItem.FindActive(cache, aimingMod);
    }

    private static string LabelFor(MountedItem scope, Sight sight)
    {
        var name = scope.TemplateId;
        try
        {
            var localized = LocalizationExtensions.LocalizedShortName(scope.Item);
            if (!string.IsNullOrWhiteSpace(localized)) name = localized;
        }
        catch
        {
            try
            {
                var localized = LocalizationExtensions.LocalizedName(scope.Item);
                if (!string.IsNullOrWhiteSpace(localized)) name = localized;
            }
            catch { }
        }

        if (Plugin.Data.IsSeparate(scope.TemplateId) && scope.Sights.Count > 1)
        {
            var idx = scope.Sights.IndexOf(sight);
            if (idx >= 0 && idx < scope.SightNames.Length)
                name = $"{name} ({scope.SightNames[idx]})";
        }

        return name;
    }

    internal static float RoundSize(float value) =>
        Mathf.Clamp(Mathf.Round(value * 100f) / 100f, SightSettings.MinSize, SightSettings.MaxSize);

    /// <summary>
    /// Returns the number of held modifiers if the shortcut's main key was pressed this frame, or -1.
    /// Unlike KeyboardShortcut.IsDown(), this still triggers while holding RMB (aim), WASD, or Shift.
    /// </summary>
    private static int ShortcutMatch(KeyboardShortcut shortcut)
    {
        if (shortcut.MainKey == KeyCode.None || !Input.GetKeyDown(shortcut.MainKey)) return -1;
        var count = 0;
        foreach (var modifier in shortcut.Modifiers)
        {
            if (!Input.GetKey(modifier)) return -1;
            count++;
        }
        return count;
    }
}
