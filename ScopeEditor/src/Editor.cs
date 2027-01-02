using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;
using EFT.UI.WeaponModding;
using UnityEngine;
using UnityEngine.UI;

namespace ScopeEditor;

/// <summary>The editor window and dragging scopes on the edit build and weapon modding screens.</summary>
internal static class Editor
{
    private const int WindowId = 0x5C09E;
    private const float Width = 400f;
    private const float Pad = 12f;
    private const float Inner = Width - Pad * 2;
    private const float Row = 26f;

    private static readonly (byte R, byte G, byte B)[] Swatches =
    {
        (0, 0, 0), (255, 255, 255), (255, 0, 0), (255, 110, 0), (255, 220, 0), (0, 255, 0), (0, 220, 255), (40, 90, 255), (255, 0, 220)
    };

    // The screen we are on
    private static GameObject _screen;
    private static WeaponPreview _preview;
    private static Action _updateSlotIcons;

    private static bool _open;
    private static Rect _window = new(-1f, 140f, Width, 600f);
    private static float _scale = 1f;
    private static GUI.WindowFunction _drawWindow;
    private static RectTransform _blocker;

    // What is being edited
    private static List<MountedItem> _scopes = new();
    private static float _nextScan;
    private static MountedItem _scope;
    private static string _scopeTemplate;
    private static int _sightIndex;
    private static float _saveAt;

    // Choosing a reticle
    private static bool _picking;
    private static bool _pickPngs;
    private static string _search = "";
    private static Vector2 _scroll;
    private static List<(string TemplateId, string Name)> _allSights;
    private static readonly Dictionary<string, string> Names = new();
    private static List<string> _pngs = new();
    private static string _message = "";

    // Picture in the window
    private static Texture2D _previewTexture;
    private static string _previewStamp;

    // Dragging
    private static MountedItem _dragged;
    private static float _dragStartOffset;
    private static float _dragStartT;
    private static Vector3 _dragStartMouse;
    private static bool _dragMoved;

    private static bool OnScreen => _screen != null && _screen.activeInHierarchy && _preview != null;

    /// <summary>True while the mouse belongs to the editor, so the weapon must not turn with it.</summary>
    public static bool HoldsMouse => _dragged != null || (OnScreen && _open && MouseOverWindow());

    /// <summary>True while the build-screen editor window is open.</summary>
    public static bool IsOpen => OnScreen && _open;

    public static void ScreenShown(GameObject screen, WeaponPreview preview, Action updateSlotIcons)
    {
        _screen = screen;
        _preview = preview;
        _updateSlotIcons = updateSlotIcons;
        _nextScan = 0f;
    }

    public static void Update()
    {
        if (_saveAt > 0f && Time.unscaledTime >= _saveAt) SaveNow();

        if (!OnScreen)
        {
            if (_open || _dragged != null) Close();
            return;
        }

        if (Plugin.ToggleKey.Value.IsDown())
        {
            if (_open) Close();
            else Open();
        }
        if (!_open) return;

        if (Time.unscaledTime >= _nextScan)
        {
            _nextScan = Time.unscaledTime + 0.25f;
            FindScopes();
        }
        UpdateBlocker();
        UpdateDrag();
    }

    private static void Open()
    {
        _open = true;
        _picking = false;
        _message = "";
        FindScopes();
    }

    private static void Close()
    {
        _open = false;
        _dragged = null;
        if (_blocker != null) _blocker.gameObject.SetActive(false);
        SaveNow();
        RefreshInventoryPictures();
    }

    private static void Changed() => _saveAt = Time.unscaledTime + 0.5f;

    internal static void MarkDirty() => Changed();

    public static void SaveNow()
    {
        if (_saveAt <= 0f) return;
        _saveAt = 0f;
        Plugin.Data.Save();
    }

    private static void FindScopes()
    {
        var root = _preview.transform;
        var found = MountedItem.ScopesUnder(root);
        if (_preview.Rotator != null) found.AddRange(MountedItem.ScopesUnder(_preview.Rotator));
        if (_preview._originalObject != null) found.AddRange(MountedItem.ScopesUnder(_preview._originalObject.transform));
        _scopes = found.Distinct().Where(s => s.View.gameObject.activeInHierarchy).ToList();

        // The game builds the weapon anew after every change, so look the scope up again by its type.
        if (_scope != null && _scopes.Contains(_scope)) return;
        Select(_scopes.FirstOrDefault(s => s.TemplateId == _scopeTemplate) ?? _scopes.FirstOrDefault());
    }

    private static void Select(MountedItem scope)
    {
        if (scope?.TemplateId != _scopeTemplate)
        {
            _sightIndex = 0;
            _picking = false;
            _message = "";
        }
        _scope = scope;
        _scopeTemplate = scope?.TemplateId ?? _scopeTemplate;
        if (scope != null) _sightIndex = Mathf.Clamp(_sightIndex, 0, scope.Sights.Count - 1);
    }

    /// <summary>What slides on the rail: the scope, or the mount that holds it.</summary>
    private static MountedItem Slider(MountedItem scope) => Plugin.MoveMount.Value ? scope.FindMount() ?? scope : scope;

    private static void Move(MountedItem item, float metres)
    {
        // Up to 1.1.0 the upper one of two stacked mounts was moved and left the lower one behind. Put it back on.
        if (item != _scope)
            foreach (var mount in _scope.FindMounts())
                if (mount != item && mount.Offset != 0f && mount.View.IsChildOf(item.View)) mount.Move(0f);
        item.Move(Plugin.SnapToRail.Value ? RailMath.Snap(metres) : metres);
        MovedOn.Add(item.PositionKey.Split('/')[0]);
        Changed();
        _updateSlotIcons?.Invoke();
    }

    // Weapon types whose inventory pictures are out of date.
    private static readonly HashSet<string> MovedOn = new();

    private static void RefreshInventoryPictures()
    {
        if (MovedOn.Count == 0) return;
        foreach (var view in UnityEngine.Object.FindObjectsOfType<ItemView>(true))
        {
            try
            {
                if (view.Item?.TryCast<Weapon>() is { } weapon && MovedOn.Contains(weapon.StringTemplateId)) view.RefreshIcon();
            }
            catch (Exception e) { Plugin.Logger.LogWarning("Could not refresh an inventory picture: " + e.Message); }
        }
        MovedOn.Clear();
    }

    // ---- Dragging on the weapon ----

    private static void UpdateDrag()
    {
        if (_dragged != null && !_dragged.Alive) _dragged = null;

        if (_dragged == null)
        {
            if (!Input.GetMouseButtonDown(0) || MouseOverWindow()) return;
            var camera = _preview.WeaponPreviewCamera;
            if (camera == null) return;
            var ray = camera.ScreenPointToRay(Input.mousePosition);
            var hit = _scopes.Where(s => s.Alive)
                .Select(s => (Scope: s, Distance: HitDistance(Slider(s).View, ray)))
                .Where(h => h.Distance < float.MaxValue)
                .OrderBy(h => h.Distance)
                .Select(h => h.Scope).FirstOrDefault();
            if (hit == null) return;
            Select(hit);
            if (Plugin.MovedByOtherMod) return;
            var item = Slider(hit);
            if (!RailPosition(item, ray, out _dragStartT)) return;
            _dragged = item;
            _dragStartOffset = item.Offset;
            _dragStartMouse = Input.mousePosition;
            _dragMoved = false;
            return;
        }

        if (!Input.GetMouseButton(0))
        {
            _dragged = null;
            return;
        }
        // A plain click on a slot icon in front of the scope must not move it.
        if (!_dragMoved && (Input.mousePosition - _dragStartMouse).magnitude < 5f) return;
        _dragMoved = true;
        var view = _preview.WeaponPreviewCamera;
        if (view != null && RailPosition(_dragged, view.ScreenPointToRay(Input.mousePosition), out var t))
            Move(_dragged, _dragStartOffset + t - _dragStartT);
    }

    private static bool RailPosition(MountedItem item, Ray ray, out float t)
    {
        t = 0f;
        var parent = item.View.parent;
        var origin = parent == null ? item.Home : parent.TransformPoint(item.Home);
        var axis = parent == null ? item.LocalAxis : parent.TransformVector(item.LocalAxis);
        var length = axis.magnitude;
        if (length < 1e-6f) return false;
        axis /= length;
        var from = ray.origin;
        var to = ray.direction;
        if (!RailMath.ClosestOnAxis(origin.x, origin.y, origin.z, axis.x, axis.y, axis.z,
                from.x, from.y, from.z, to.x, to.y, to.z, out t)) return false;
        t /= length;
        return true;
    }

    private static float HitDistance(Transform root, Ray ray)
    {
        var best = float.MaxValue;
        foreach (var filter in root.GetComponentsInChildren<MeshFilter>(false))
        {
            // Test in the part's own space: a box around a turned scope would also cover the air next to it.
            var mesh = filter.sharedMesh;
            if (mesh == null) continue;
            var part = filter.transform;
            var from = part.InverseTransformPoint(ray.origin);
            var direction = part.InverseTransformVector(ray.direction);
            if (!mesh.bounds.IntersectRay(new Ray(from, direction), out var distance)) continue;
            var point = part.TransformPoint(from + direction.normalized * distance);
            best = Mathf.Min(best, (point - ray.origin).magnitude);
        }
        return best;
    }

    // ---- Window ----

    private static bool MouseOverWindow()
    {
        var mouse = Input.mousePosition;
        return _window.Contains(new Vector2(mouse.x / _scale, (Screen.height - mouse.y) / _scale));
    }

    // The game's own buttons do not know about this window. An invisible panel behind it catches their clicks.
    private static void UpdateBlocker()
    {
        if (_blocker == null)
        {
            var root = new GameObject("ScopeEditor blocker") { hideFlags = HideFlags.HideAndDontSave };
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            root.AddComponent<GraphicRaycaster>();
            var panel = new GameObject("Panel");
            panel.transform.SetParent(root.transform, false);
            var image = panel.AddComponent<Image>();
            image.color = Color.clear;
            image.raycastTarget = true;
            _blocker = panel.GetComponent<RectTransform>();
            _blocker.anchorMin = _blocker.anchorMax = _blocker.pivot = new Vector2(0f, 1f);
        }
        if (!_blocker.gameObject.activeSelf) _blocker.gameObject.SetActive(true);
        _blocker.anchoredPosition = new Vector2(_window.x * _scale, -_window.y * _scale);
        _blocker.sizeDelta = new Vector2(_window.width * _scale, _window.height * _scale);
    }

    public static void Draw()
    {
        if (!OnScreen) return;
        _scale = Mathf.Max(0.5f, Screen.height / 1080f) * Plugin.UiScale.Value;
        var before = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(_scale, _scale, 1f));
        try
        {
            if (!_open)
            {
                if (GUI.Button(new Rect(Screen.width / _scale - 170f, 100f, 130f, 30f), "Scope editor")) Open();
                return;
            }
            if (_window.x < 0f) _window.x = Screen.width / _scale - Width - 40f;
            _window.x = Mathf.Clamp(_window.x, 0f, Mathf.Max(0f, Screen.width / _scale - _window.width));
            _window.y = Mathf.Clamp(_window.y, 0f, Mathf.Max(0f, Screen.height / _scale - 60f));
            // Twice, because the default window background lets the weapon show through.
            GUI.Box(_window, "");
            GUI.Box(_window, "");
#if SPT4
            _drawWindow ??= DrawWindow;
#else
            _drawWindow ??= (GUI.WindowFunction)(Action<int>)DrawWindow;
#endif
            _window = GUI.Window(WindowId, _window, _drawWindow, new GUIContent("Scope editor"));
        }
        finally { GUI.matrix = before; }
    }

    private static void DrawWindow(int id)
    {
        try
        {
            if (GUI.Button(new Rect(Width - 30f, 2f, 26f, 18f), "x"))
            {
                Close();
                return;
            }
            var y = 28f;
            if (_scope is not { Alive: true })
            {
                Text(ref y, "This weapon has no scope or red dot.");
                Text(ref y, "Attach one to edit it.");
            }
            else if (_picking) DrawPicker(ref y);
            else DrawSight(ref y);
            _window.height = y + Pad;
            GUI.DragWindow(new Rect(0f, 0f, Width - 34f, 22f));
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError(e);
            Close();
        }
    }

    private static void Text(ref float y, string text)
    {
        GUI.Label(new Rect(Pad, y, Inner, 22f), text);
        y += 24f;
    }

    // A line of text with a button that puts the value below it back.
    private static bool Header(ref float y, string text)
    {
        var clicked = GUI.Button(new Rect(Width - Pad - 96f, y - 1f, 96f, 22f), "Use original");
        GUI.Label(new Rect(Pad, y, Inner - 104f, 22f), text);
        y += 26f;
        return clicked;
    }

    private static string Name(MountedItem item)
    {
        if (Names.TryGetValue(item.TemplateId, out var name)) return name;
        return Names[item.TemplateId] = ItemName(item.Item);
    }

    private static string ItemName(Item item)
    {
        try
        {
            var name = LocalizationExtensions.LocalizedName(item);
            if (!string.IsNullOrWhiteSpace(name)) return name;
        }
        catch (Exception e) { Plugin.Logger.LogDebug(e.Message); }
        return item.StringTemplateId;
    }

    private static void DrawSight(ref float y)
    {
        var index = _scopes.IndexOf(_scope);
        if (_scopes.Count > 1)
        {
            if (GUI.Button(new Rect(Pad, y, 30f, 22f), "<")) Select(_scopes[(index + _scopes.Count - 1) % _scopes.Count]);
            if (GUI.Button(new Rect(Width - Pad - 30f, y, 30f, 22f), ">")) Select(_scopes[(index + 1) % _scopes.Count]);
            GUI.Label(new Rect(Pad + 38f, y, Inner - 76f, 22f), Name(_scope));
            y += 28f;
        }
        else Text(ref y, Name(_scope));

        var sights = _scope.Sights;
        if (sights.Count > 1)
        {
            var names = _scope.SightNames;
            if (GUI.Button(new Rect(Pad, y, Inner, 22f),
                    $"{names[_sightIndex]} - click for {names[(_sightIndex + 1) % sights.Count]}"))
                _sightIndex = (_sightIndex + 1) % sights.Count;
            y += 28f;
        }

        var sight = sights[_sightIndex];

        var group = sights.Where(s => s.First == sight.First).Select(s => s.Number).ToList();
        if (group.Count > 1)
        {
            var separate = Plugin.Data.IsSeparate(_scope.TemplateId);
            var what = sight.IsRedDot ? "reticles" : "magnifications";
            if (GUI.Button(new Rect(Pad, y, Inner, 22f), $"Change all {group.Count} {what} together: {(separate ? "off" : "on")}"))
            {
                Plugin.Data.SetSeparate(_scope.TemplateId, !separate, sight.First, sight.Number, group);
                Changed();
                foreach (var each in sights) MountedItem.Refresh(each.SettingsKey(_scope.TemplateId));
            }
            y += 28f;
        }
        var key = sight.SettingsKey(_scope.TemplateId);
        var settings = Plugin.Data.GetOrAdd(key);
        var changed = false;

        DrawPreview(ref y, key, sight, settings);

        Text(ref y, "Reticle: " + ReticleName(settings.Reticle));
        if (GUI.Button(new Rect(Pad, y, Inner * 0.5f - 4f, Row), "Choose reticle...")) OpenPicker();
        if (GUI.Button(new Rect(Pad + Inner * 0.5f + 4f, y, Inner * 0.5f - 4f, Row), "Use original"))
        {
            settings.Reticle = "";
            changed = true;
        }
        y += Row + 6f;
        if (ReticleLibrary.TryParseItem(settings.Reticle, out var source, out var number))
        {
            var count = CountOf(source);
            if (count > 1)
            {
                if (GUI.Button(new Rect(Pad, y, Inner, 22f), $"Reticle {number + 1} of {count} from that scope - click for the next"))
                {
                    settings.Reticle = ReticleLibrary.ItemId(source, (number + 1) % count);
                    changed = true;
                }
                y += 28f;
            }
        }

        // Size
        var canGrow = sight.HasZoom && sight.GrowsByItself;
        var grows = canGrow && !settings.FixedSize;
        var originalSize = Header(ref y, $"Size{(grows ? " at full zoom" : "")}: {settings.Size * 100f:F0}%");
        var size = GUI.HorizontalSlider(new Rect(Pad, y + 5f, Inner - 100f, 18f), settings.Size, SightSettings.MinSize, SightSettings.MaxSize);
        if (GUI.Button(new Rect(Width - Pad - 88f, y, 42f, 22f), "-1")) size = settings.Size - 0.01f;
        if (GUI.Button(new Rect(Width - Pad - 42f, y, 42f, 22f), "+1")) size = settings.Size + 0.01f;
        if (originalSize) size = 1f;
        size = Mathf.Clamp(Mathf.Round(size * 100f) / 100f, SightSettings.MinSize, SightSettings.MaxSize);
        if (Mathf.Abs(size - settings.Size) > 0.001f)
        {
            settings.Size = size;
            changed = true;
        }
        y += 30f;
        if (canGrow)
        {
            if (GUI.Button(new Rect(Pad, y, Inner, 22f), $"Grows when you zoom in: {(grows ? "on" : "off")}"))
            {
                settings.FixedSize = !settings.FixedSize;
                changed = true;
            }
            y += 28f;
        }

        changed |= DrawColor(ref y, settings);
        if (GUI.Button(new Rect(Pad, y, Inner, 22f), $"Reticle glow: {(settings.NoGlow ? "off" : "on")}"))
        {
            settings.NoGlow = !settings.NoGlow;
            changed = true;
        }
        y += 28f;
        if (changed)
        {
            Changed();
            MountedItem.Refresh(key);
        }

        DrawPosition(ref y);

        if (GUI.Button(new Rect(Pad, y, Inner, Row), "Reset everything on this sight"))
        {
            settings.Reticle = "";
            settings.Size = 1f;
            settings.FixedSize = false;
            settings.NoGlow = false;
            settings.Tint = null;
            Changed();
            MountedItem.Refresh(key);
            if (!Plugin.MovedByOtherMod) MoveBack();
        }
        y += Row;
    }

    private static void DrawPreview(ref float y, string key, Sight sight, SightSettings settings)
    {
        var image = settings.HasReticle ? ReticleLibrary.Get(settings.Reticle) : SightLook.OwnReticle(EditorData.SightKey(_scope.TemplateId, sight.Number), sight);
        var area = new Rect(Pad + (Inner - 200f) * 0.5f, y, 200f, 200f);
        y += 206f;

        var color = GUI.color;
        // Black and bright reticles must both show up.
        GUI.color = new Color(0.45f, 0.5f, 0.45f, 1f);
        GUI.DrawTexture(area, Texture2D.whiteTexture);
        GUI.color = color;
        if (image == null)
        {
            GUI.Label(new Rect(area.x + 8f, area.y + 80f, area.width - 16f, 44f),
                settings.HasReticle ? ReticleLibrary.IsBusy ? "Loading..." : "This reticle is missing. The original is shown." : "This sight has no reticle.");
            return;
        }

        if (settings.HasReticle && image.Animation is { } animation) image = animation.Frames[animation.FrameAt(Time.unscaledTime)];
        if (settings.NoGlow) image = image.WithoutGlow;
        var stamp = $"{key}|{sight.Number}|{settings.Reticle}|{settings.Size:F3}|{settings.Color}|{image.GetHashCode()}";
        if (_previewStamp != stamp || _previewTexture == null)
        {
            ReticleLibrary.Upload(ref _previewTexture, image.Render(400, settings.Size, settings.Tint), 400);
            _previewStamp = stamp;
        }
        GUI.DrawTexture(area, _previewTexture);
    }

    private static bool DrawColor(ref float y, SightSettings settings)
    {
        var changed = false;
        var originalColor = Header(ref y, settings.Tint == null ? "Color: original" : "Color: " + settings.Color);
        const float cell = 30f;
        for (var i = 0; i < Swatches.Length; i++)
        {
            var (r, g, b) = Swatches[i];
            var rect = new Rect(Pad + i * (cell + 4f), y, cell, 22f);
            if (GUI.Button(rect, ""))
            {
                settings.Tint = Swatches[i];
                changed = true;
            }
            var before = GUI.color;
            GUI.color = new Color(r / 255f, g / 255f, b / 255f, 1f);
            GUI.DrawTexture(new Rect(rect.x + 3f, rect.y + 3f, rect.width - 6f, rect.height - 6f), Texture2D.whiteTexture);
            GUI.color = before;
        }
        if (originalColor)
        {
            settings.Tint = null;
            changed = true;
        }
        y += 28f;

        if (settings.Tint is { } tint)
        {
            var r = Channel(ref y, "R", tint.R);
            var g = Channel(ref y, "G", tint.G);
            var b = Channel(ref y, "B", tint.B);
            if (r != tint.R || g != tint.G || b != tint.B)
            {
                settings.Tint = (r, g, b);
                changed = true;
            }
            y += 4f;
        }
        return changed;
    }

    private static byte Channel(ref float y, string name, byte value)
    {
        GUI.Label(new Rect(Pad, y, 20f, 22f), name);
        var result = GUI.HorizontalSlider(new Rect(Pad + 24f, y + 5f, Inner - 70f, 18f), value, 0f, 255f);
        GUI.Label(new Rect(Width - Pad - 36f, y, 36f, 22f), value.ToString());
        y += 22f;
        return (byte)Mathf.Clamp(Mathf.RoundToInt(result), 0, 255);
    }

    // The scope too: it may have been moved on its mount before.
    private static void MoveBack()
    {
        var slider = Slider(_scope);
        Move(slider, 0f);
        if (slider != _scope && _scope.Offset != 0f) Move(_scope, 0f);
    }

    private static void DrawPosition(ref float y)
    {
        if (Plugin.MovedByOtherMod)
        {
            Text(ref y, "Position: set with Weapon Customizer.");
            Text(ref y, "Drag the slot icon of the scope to move it.");
            return;
        }
        var item = Slider(_scope);
        var offset = item.Offset;
        var originalPosition = Header(ref y, $"Position: {offset * 1000f:+0.0;-0.0;0} mm");
        var moved = GUI.HorizontalSlider(new Rect(Pad, y + 5f, Inner - 100f, 18f), offset, -EditorData.MaxOffset, EditorData.MaxOffset);
        if (GUI.Button(new Rect(Width - Pad - 88f, y, 42f, 22f), "<")) moved = offset - RailMath.SlotSpacing;
        if (GUI.Button(new Rect(Width - Pad - 42f, y, 42f, 22f), ">")) moved = offset + RailMath.SlotSpacing;
        if (originalPosition) MoveBack();
        else if (Mathf.Abs(moved - offset) > 0.0001f) Move(item, moved);
        y += 28f;

        var half = Inner * 0.5f - 4f;
        if (GUI.Button(new Rect(Pad, y, half, 22f), "Snap to rail slots: " + (Plugin.SnapToRail.Value ? "on" : "off")))
            Plugin.SnapToRail.Value = !Plugin.SnapToRail.Value;
        if (_scope.FindMount() != null
            && GUI.Button(new Rect(Pad + half + 8f, y, half, 22f), "Move mount too: " + (Plugin.MoveMount.Value ? "on" : "off")))
            Plugin.MoveMount.Value = !Plugin.MoveMount.Value;
        y += 32f;
    }

    // ---- Choosing a reticle ----

    private static string ReticleName(string id)
    {
        if (string.IsNullOrEmpty(id)) return "original";
        if (ReticleLibrary.TryParsePng(id, out var file)) return file;
        if (!ReticleLibrary.TryParseItem(id, out var templateId, out _)) return id;
        if (Names.TryGetValue(templateId, out var name)) return name;
        ListSights();
        return Names.TryGetValue(templateId, out name) ? name : templateId;
    }

    private static readonly Dictionary<string, int> Counts = new();

    private static int CountOf(string templateId)
    {
        if (!Counts.TryGetValue(templateId, out var count) || count == 0)
            Counts[templateId] = count = ReticleLibrary.CachedCount(templateId);
        return count;
    }

    // Asks the game for every attachment it knows, so modded scopes are in the list too.
    private static void ListSights()
    {
        if (_allSights != null || !Singleton<ItemFactory>.Instantiated) return;
        var sights = new Dictionary<string, string>();
        foreach (var item in Singleton<ItemFactory>.Instance.CreateAllModsEver())
        {
            if (item == null || item.TryCast<SightMod>() == null || item.TryCast<IronSight>() != null) continue;
            var id = item.StringTemplateId;
            if (!sights.ContainsKey(id)) sights[id] = Names[id] = ItemName(item);
        }
        _allSights = sights.Select(s => (s.Key, s.Value)).OrderBy(s => s.Value, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void ListPngs()
    {
        ReticleLibrary.ForgetPngs();
        _pngs = Directory.EnumerateFiles(Plugin.PngFolder)
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".blk")
            .Select(Path.GetFileName).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void OpenPicker()
    {
        _picking = true;
        _message = "";
        _scroll = Vector2.zero;
        ListSights();
        ListPngs();
    }

    private static void Choose(string reticle)
    {
        var key = _scope.Sights[_sightIndex].SettingsKey(_scope.TemplateId);
        Plugin.Data.GetOrAdd(key).Reticle = reticle;
        Changed();
        MountedItem.Refresh(key);
        _picking = false;
        _message = "";
    }

    private static void ChooseSight(string templateId)
    {
        var target = _scope;
        var sight = _sightIndex;
        _message = "Loading...";
        ReticleLibrary.Load(templateId, error =>
        {
            // The user may have moved on to another scope while this was loading.
            if (!_picking || _scope != target || _sightIndex != sight) return;
            if (error != null) _message = error;
            else Choose(ReticleLibrary.ItemId(templateId, 0));
        });
    }

    private static void DrawPicker(ref float y)
    {
        var half = Inner * 0.5f - 4f;
        if (GUI.Button(new Rect(Pad, y, half, Row), _pickPngs ? "Tarkov and modded" : "[ Tarkov and modded ]")) SwitchList(false);
        if (GUI.Button(new Rect(Pad + half + 8f, y, half, Row), _pickPngs ? "[ My files ]" : "My files")) SwitchList(true);
        y += Row + 6f;

        GUI.Label(new Rect(Pad, y, 56f, 22f), "Search:");
        _search = GUI.TextField(new Rect(Pad + 58f, y, Inner - 58f, 22f), _search, 40, GUI.skin.textField);
        y += 28f;

        var entries = _pickPngs
            ? _pngs.Select(p => (Id: p, Name: p)).ToList()
            : (_allSights ?? new()).Select(s => (Id: s.TemplateId, s.Name)).ToList();
        if (!string.IsNullOrWhiteSpace(_search))
            entries = entries.Where(e => _search.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .All(word => e.Name.Contains(word, StringComparison.OrdinalIgnoreCase))).ToList();

        const float height = 420f;
        var view = new Rect(Pad, y, Inner, height);
        _scroll = GUI.BeginScrollView(view, _scroll, new Rect(0f, 0f, Inner - 20f, entries.Count * Row),
            GUI.skin.horizontalScrollbar, GUI.skin.verticalScrollbar);
        var first = Mathf.Max(0, (int)(_scroll.y / Row));
        var last = Mathf.Min(entries.Count, first + (int)(height / Row) + 2);
        string chosen = null;
        for (var i = first; i < last; i++)
            if (GUI.Button(new Rect(0f, i * Row, Inner - 20f, Row - 2f), entries[i].Name)) chosen = entries[i].Id;
        GUI.EndScrollView();
        if (entries.Count == 0)
            GUI.Label(new Rect(Pad + 8f, y + 8f, Inner - 16f, 44f), _pickPngs ? "No images found. Put PNG, JPG, WebP, GIF or War Thunder .blk files in the folder below." : "Nothing found.");
        y += height + 6f;

        if (_message.Length > 0) Text(ref y, _message);
        if (_pickPngs)
        {
            if (GUI.Button(new Rect(Pad, y, half, Row), "Open folder")) Application.OpenURL(new Uri(Plugin.PngFolder).AbsoluteUri);
            if (GUI.Button(new Rect(Pad + half + 8f, y, half, Row), "Refresh")) ListPngs();
            y += Row + 6f;
        }
        if (GUI.Button(new Rect(Pad, y, Inner, Row), "Back")) _picking = false;
        y += Row;

        if (chosen == null) return;
        if (_pickPngs) Choose(ReticleLibrary.PngId(chosen));
        else ChooseSight(chosen);
    }

    private static void SwitchList(bool pngs)
    {
        _pickPngs = pngs;
        _scroll = Vector2.zero;
        _message = "";
    }
}
