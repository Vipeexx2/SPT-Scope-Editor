using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.CameraControl;
using EFT.InventoryLogic;
using UnityEngine;

namespace ScopeEditor;

/// <summary>One aiming mode of a scope: a magnified optic or a red dot.</summary>
internal sealed class Sight
{
    public int Number;
    /// <summary>The first sight of the same kind (magnified or red dot) on this scope.</summary>
    public int First;
    /// <summary>The scope modes that use this sight. The player switches through the modes.</summary>
    public readonly List<int> Modes = new();
    public OpticSight Optic;
    public CollimatorSight Collimator;

    public bool IsRedDot => Collimator != null;

    public Renderer Renderer => IsRedDot ? Collimator.GetComponent<MeshRenderer>() : Optic.LensRenderer;

    /// <summary>True for scopes with a zoom the player can turn.</summary>
#if SPT4
    // The game fills these in when the sight wakes up, but not on prefabs and modes that are switched off.
    public bool HasZoom => Optic != null
        && (Optic.CameraData ?? Optic.GetComponentInChildren<IScopeCameraData>(true)) is { IsAdjustableOptic: true };

    private ScopeReticle OwnMark
    {
        get
        {
            if (Optic == null) return null;
            var data = Optic.ScopeData != null ? Optic.ScopeData : Optic.GetComponentInChildren<ScopeData>(true);
            return data == null || data.Reticle == null ? null : data.Reticle;
        }
    }
#else
    public bool HasZoom => Optic != null && Optic._opticSettings?._camera is { _isAdjustableOptic: true };
#endif

    /// <summary>Whether the reticle of this scope grows with the zoom. A reticle put on it does the same.</summary>
    public bool GrowsByItself => Mesh != null;

    /// <summary>First focal plane scopes draw their reticle from a mesh and leave the lens texture empty.</summary>
    public Mesh Mesh
    {
        get
        {
            var attached = AttachedMesh;
            return attached != null ? attached : DetachedMesh;
        }
    }

    /// <summary>The scope's own mesh reticle, while it is taken off because another reticle is shown.</summary>
    public Mesh DetachedMesh;

    /// <summary>
    /// The mesh the game sees. A zoom scope that has one shows only this mesh and ignores the lens texture,
    /// so it has to be taken off for any other reticle. The game then treats the scope like a Razor HD.
    /// </summary>
    public Mesh AttachedMesh
    {
#if SPT4
        get => OwnMark?.Mesh;
        set
        {
            var mark = OwnMark;
            if (mark != null) mark.Mesh = value;
        }
#else
        get => Optic == null ? null : Optic._opticSettings?._aimModule?._mesh;
        set
        {
            var module = Optic == null ? null : Optic._opticSettings?._aimModule;
            if (module != null) module._mesh = value;
        }
#endif
    }

    /// <summary>
    /// Where the settings of this sight are kept. A scope with two magnifications has a lens for each,
    /// but the user sees one scope: unless they split them, both use the settings of the first.
    /// </summary>
    public string SettingsKey(string templateId) =>
        EditorData.SightKey(templateId, Plugin.Data.IsSeparate(templateId) ? Number : First);

    /// <summary>Game and modded scopes list their sights here, in the order the player switches through them.</summary>
    public static List<Sight> FindAll(GameObject scope)
    {
        var result = new List<Sight>();
        var seen = new Dictionary<IntPtr, Sight>();
        var cache = scope.GetComponent<ScopePrefabCache>();
        var modes = cache == null ? null : cache._scopeModeInfos;
        if (modes != null)
            for (var i = 0; i < modes.Length; i++)
            {
                var mode = modes[i];
                if (mode == null) continue;
                Add(mode.OpticSight, null, i);
                Add(null, mode.CollimatorSight, i);
            }
        if (result.Count > 0) return result;

        // Some simple red dots (Romeo7, Steiner R1X) come without that list.
        foreach (var optic in scope.GetComponentsInChildren<OpticSight>(true))
            if (IsOwnPart(optic.transform, scope.transform)) Add(optic, null, result.Count);
        foreach (var collimator in scope.GetComponentsInChildren<CollimatorSight>(true))
            if (IsOwnPart(collimator.transform, scope.transform)) Add(null, collimator, result.Count);
        return result;

        // Several modes can use the same sight (Holosun HS401G5).
        void Add(OpticSight optic, CollimatorSight collimator, int mode)
        {
            if (optic == null && collimator == null) return;
            var pointer = optic != null ? optic.Pointer : collimator.Pointer;
            if (seen.TryGetValue(pointer, out var known))
            {
                known.Modes.Add(mode);
                return;
            }
            var sight = new Sight { Number = result.Count, Optic = optic, Collimator = collimator };
            sight.First = result.FirstOrDefault(s => s.IsRedDot == sight.IsRedDot)?.Number ?? sight.Number;
            sight.Modes.Add(mode);
            seen.Add(pointer, sight);
            result.Add(sight);
        }
    }

    // Another sight attached on top of this one sits below a scope slot, and is an item of its own.
    private static bool IsOwnPart(Transform part, Transform scope)
    {
        for (var t = part; t != null && t.Pointer != scope.Pointer; t = t.parent)
            if (t.name.StartsWith("mod_scope", StringComparison.Ordinal)) return false;
        return true;
    }

    public ReticleImage ReadOwnReticle(Material original)
    {
        var mesh = Mesh;
#if SPT4
        if (mesh != null) return ReticleLibrary.FromMesh(mesh, OwnMark.Rotation);
#else
        if (mesh != null) return ReticleLibrary.FromMesh(mesh, Optic._opticSettings._aimModule._rotation);
#endif
        return original == null || !original.HasProperty(SightLook.MarkTex)
            ? null
            : ReticleLibrary.FromTexture(original.GetTexture(SightLook.MarkTex));
    }
}

/// <summary>
/// The look of one sight of one scope type. All copies of the scope share it, so a change shows on all at once.
/// </summary>
internal sealed class SightLook
{
    public static readonly int MarkTex = Shader.PropertyToID("_MarkTex");
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int MarkShift = Shader.PropertyToID("_MarkShift");
    private static readonly int Brightness = Shader.PropertyToID("_HDR");
    private const string Tag = "ScopeEditor|";

    private static readonly Dictionary<string, SightLook> All = new();
    // Which optic belongs to which look. The game hands us only the optic when the player aims.
    private static readonly Dictionary<IntPtr, string> KeyByOptic = new();

    private readonly string _key;
    private string _settingsKey;
    private Material _original;
    private Material _material;
    private IntPtr _copiedFrom;
    private Texture2D _texture;
    private ReticleImage _own;
    private Mesh _mesh;
    private string _rendered;
    private bool _loading;

    // For reticles that grow with the zoom: the full picture, and what the lens shows at the current zoom.
    private Texture2D _zoomSource;
    private bool _hasEdge;
    private RenderTexture _zoomTarget;
    private float _zoomBase;
    private float _zoom = 1f;
    private bool _zooms;

    // For moving reticles.
    private FrameTextures _frames;
    private int _frame;
    private float _onScreenUntil;
    private static float _nextSearch;
    private static bool _zoomFailed;
    private static Material _copyMaterial;
    private static readonly int MainTex = Shader.PropertyToID("_MainTex");

    private SightLook(string key) => _key = key;

    public static SightSettings SettingsFor(OpticSight optic) =>
        optic != null && KeyByOptic.TryGetValue(optic.Pointer, out var key) && All.TryGetValue(key, out var look)
            ? Plugin.Data.Find(look._settingsKey)
            : null;

    public static ReticleImage OwnReticle(string key, Sight sight)
    {
        if (!All.TryGetValue(key, out var look)) return null;
        return look._own ??= sight.ReadOwnReticle(look._original);
    }

    public static void Apply(string templateId, Sight sight)
    {
        var key = EditorData.SightKey(templateId, sight.Number);
        if (sight.Optic != null) KeyByOptic[sight.Optic.Pointer] = key;
        var renderer = sight.Renderer;
        if (renderer == null) return;
        if (!All.TryGetValue(key, out var look)) All[key] = look = new SightLook(key);
        look._settingsKey = sight.SettingsKey(templateId);
        look.Apply(sight, renderer);
    }

    private void Apply(Sight sight, Renderer renderer)
    {
        var current = renderer.sharedMaterial;
        if (current == null) return;
        // The game reuses scope objects, so this one may still carry our material from last time.
        var isOurs = current.name.StartsWith(Tag, StringComparison.Ordinal);
        if (!isOurs) _original = current;
        else if (_original == null && All.TryGetValue(current.name[Tag.Length..], out var other)) _original = other._original;
        if (_original == null) return;

        // A reused scope object can still be without its mesh from last time.
        var attached = sight.AttachedMesh;
        if (attached != null) _mesh = attached;
        sight.DetachedMesh = _mesh;

        var settings = Plugin.Data.Find(_settingsKey);
        // Size and colour of a mesh reticle are applied when it is drawn, see Patches.
        var usesTexture = settings is { IsDefault: false } && (settings.HasReticle || sight.Mesh == null)
                          && _original.HasProperty(MarkTex);
        var image = usesTexture ? settings.HasReticle ? ReticleLibrary.Get(settings.Reticle) : OwnReticle(_key, sight) : null;
        if (image == null)
        {
            _frames = null;
            FrameTextures.Keep(All.Values.Select(l => l._frames));
            if (usesTexture && settings.HasReticle) LoadMissing(settings.Reticle);
            ShowMesh(sight, true);
            if (isOurs) Assign(sight, renderer, _original);
            return;
        }

        if (_material == null)
        {
            _material = new Material(_original) { name = Tag + _key, hideFlags = HideFlags.HideAndDontSave };
            _copiedFrom = _original.Pointer;
        }
        else if (_copiedFrom != _original.Pointer)
        {
            // The scope's bundle was loaded again: the old textures are gone, take the new ones.
            _material.CopyPropertiesFromMaterial(_original);
            _copiedFrom = _original.Pointer;
        }

        var tint = settings.Tint;
        if (sight.IsRedDot && _original.HasProperty(ColorId))
        {
            var glow = _original.GetColor(ColorId);
            var strength = Mathf.Max(glow.r, Mathf.Max(glow.g, glow.b));
            if (strength <= 0f) strength = 1f;
            if (tint is { } t)
                _material.SetColor(ColorId, new Color(t.R / 255f * strength, t.G / 255f * strength, t.B / 255f * strength, glow.a));
            else if (settings.HasReticle && !image.IsDark)
                _material.SetColor(ColorId, new Color(strength, strength, strength, glow.a));
            else
                _material.SetColor(ColorId, glow);
            // The sight multiplies the texture by its colour, so a coloured result needs a white shape.
            if (tint != null || (settings.HasReticle && image.IsDark)) tint = (255, 255, 255);

            if (_original.HasProperty(Brightness))
            {
                var brightness = _original.GetFloat(Brightness);
                var shown = _material.GetColor(ColorId);
                _material.SetFloat(Brightness, settings.NoGlow
                    ? RailMath.BrightnessWithoutGlow(brightness, Mathf.Max(shown.r, Mathf.Max(shown.g, shown.b)))
                    : brightness);
            }
        }

        // How much of the size goes into the picture. A large red dot would be cut off at the border of its picture,
        // so there the sight enlarges the picture as a whole.
        var pictureSize = settings.Size;
        if (sight.IsRedDot && _original.HasProperty(MarkShift))
        {
            var shift = _original.GetVector(MarkShift);
            if (RailMath.TryEnlargeRedDot(shift.y, settings.Size, out var enlarged))
            {
                shift.y = enlarged;
                pictureSize = 1f;
            }
            _material.SetVector(MarkShift, shift);
        }

        ShowMesh(sight, !settings.HasReticle);
        _zooms = sight.HasZoom && sight.GrowsByItself && !settings.FixedSize;
        var animation = settings.HasReticle ? image.Animation : null;
        if (settings.NoGlow && animation == null) image = image.WithoutGlow;
        Texture zoomed = null;
        _frames = null;
        if ((_zooms || animation != null) && !_zoomFailed)
        {
            try { zoomed = animation != null ? PrepareFrames(pictureSize, animation, tint, settings.NoGlow) : PrepareZoom(settings, image, tint); }
            catch (Exception e)
            {
                _zoomFailed = true;
                _frames = null;
                Plugin.Logger.LogError("Reticles cannot move or grow with the zoom: " + e);
            }
        }
        _zooms &= zoomed != null;
        FrameTextures.Keep(All.Values.Select(l => l._frames));
        if (zoomed != null) _material.SetTexture(MarkTex, zoomed);
        else _material.SetTexture(MarkTex, Render(settings, image, tint, sight.IsRedDot && settings.Size <= 1.25f ? 512 : 1024, pictureSize, sight.IsRedDot));
        Assign(sight, renderer, _material);
    }

    private void ShowMesh(Sight sight, bool show)
    {
        if (_mesh != null) sight.AttachedMesh = show ? _mesh : null;
    }

    private Texture Render(SightSettings settings, ReticleImage image, (byte, byte, byte)? tint, int size, float scale, bool isRedDot)
    {
        var stamp = $"{settings.Reticle}|{scale:F4}|{tint}|{size}|{image.GetHashCode()}";
        if (_rendered != stamp || _texture == null)
        {
            var pixels = image.Render(size, scale, tint);
            // Lines that end at the border may go on when the reticle is small, but a large one is cut there.
            if (!image.ExtendEdges || (isRedDot && scale > 1f)) ReticleImage.ClearBorder(pixels, size);
            ReticleLibrary.Upload(ref _texture, pixels, size);
            _rendered = stamp;
        }
        return _texture;
    }

    // The zoom changes every frame while the player turns it, so the graphics card does the scaling.
    private Texture PrepareZoom(SightSettings settings, ReticleImage image, (byte, byte, byte)? tint)
    {
        // The card repeats the outermost pixels when it shrinks a picture. That is right for the game's reticles,
        // whose lines run to the edge. A PNG gets an empty border instead.
        var (size, scale) = image.ExtendEdges ? (1024, 1f) : (2048, 0.5f);
        var stamp = $"zoom|{settings.Reticle}|{tint}|{image.GetHashCode()}";
        if (_rendered != stamp || _zoomSource == null)
        {
            var pixels = image.Render(size, scale, tint);
            ReticleImage.FillTransparent(pixels);
            ReticleLibrary.Upload(ref _zoomSource, pixels, size, true);
            _rendered = stamp;
        }
        CreateTarget();
        _zoomBase = settings.Size / scale;
        _hasEdge = !image.ExtendEdges;
        DrawZoom();
        return _zoomTarget;
    }

    private Texture PrepareFrames(float size, ReticleAnimation animation, (byte, byte, byte)? tint, bool noGlow)
    {
        _frames = FrameTextures.Get(animation, tint, noGlow);
        _frame = animation.FrameAt(Time.unscaledTime);
        CreateTarget();
        _zoomBase = size;
        DrawZoom();
        return _zoomTarget;
    }

    /// <summary>Called every frame: shows the next picture of moving reticles that are on screen.</summary>
    public static void Animate()
    {
        var now = Time.unscaledTime;
        if (now >= _nextSearch)
        {
            _nextSearch = now + 0.5f;
            if (All.Values.All(l => l._frames == null)) return;
            foreach (var key in MountedItem.VisibleSights())
                if (All.TryGetValue(key, out var look)) look._onScreenUntil = now + 1f;
        }
        foreach (var look in All.Values)
        {
            if (look._frames == null || look._zoomTarget == null || now > look._onScreenUntil) continue;
            var frame = look._frames.Animation.FrameAt(now);
            if (frame == look._frame && look._zoomTarget.IsCreated()) continue;
            look._frame = frame;
            try { look.DrawZoom(); }
            catch (Exception e)
            {
                look._frames = null;
                Plugin.Logger.LogError("This reticle stopped moving: " + e);
            }
        }
    }

    private void CreateTarget()
    {
        if (_zoomTarget != null) return;
        _zoomTarget = new RenderTexture(1024, 1024, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
        {
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            name = "ScopeEditor zoom reticle"
        };
    }

    private void DrawZoom()
    {
        if (_copyMaterial == null)
        {
            var shader = Shader.Find("Hidden/BlitCopy");
            if (shader == null) throw new InvalidOperationException("the shader Hidden/BlitCopy is missing");
            _copyMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }
        var scale = _zoomBase * (_zooms ? _zoom : 1f);
        // The reticles of the game go on beyond their edge. All others end there: the area is made smaller,
        // and what is around it stays empty, also the outermost pixels, as those would be repeated.
        var outer = _frames == null && !_hasEdge ? 1f : Mathf.Min(scale, 1f) * (1f - 4f / 1024f);
        float low = 0.5f - outer * 0.5f, high = 0.5f + outer * 0.5f;
        var half = 0.5f * outer / scale;
        float from = 0.5f - half, to = 0.5f + half;
        var source = _frames == null ? _zoomSource : _frames[_frame];
        // Drawn by hand: the Graphics.Blit that can scale is not part of the game.
        var previous = RenderTexture.active;
        RenderTexture.active = _zoomTarget;
        GL.PushMatrix();
        try
        {
            if (outer < 1f) GL.Clear(false, true, new Color(0f, 0f, 0f, 0f));
            GL.LoadOrtho();
            _copyMaterial.SetTexture(MainTex, source);
            _copyMaterial.SetPass(0);
            GL.Begin(7 /* GL.QUADS */);
            GL.TexCoord2(from, from); GL.Vertex3(low, low, 0f);
            GL.TexCoord2(from, to); GL.Vertex3(low, high, 0f);
            GL.TexCoord2(to, to); GL.Vertex3(high, high, 0f);
            GL.TexCoord2(to, from); GL.Vertex3(high, low, 0f);
            GL.End();
        }
        finally
        {
            GL.PopMatrix();
            RenderTexture.active = previous;
        }
    }

    /// <summary>Called every frame with the zoom of the scope the player looks through.</summary>
    public static void SetZoom(OpticSight optic, float zoom)
    {
        if (optic == null || !KeyByOptic.TryGetValue(optic.Pointer, out var key) || !All.TryGetValue(key, out var look)) return;
        if (!look._zooms || (look._zoomSource == null && look._frames == null) || look._zoomTarget == null) return;
        // The card can lose the picture, for example when the resolution changes.
        if (Mathf.Abs(look._zoom - zoom) < 0.0005f && look._zoomTarget.IsCreated()) return;
        look._zoom = zoom;
        look.DrawZoom();
    }

    // The sight remembers its lens material when it wakes up and draws the reticle from that.
    private static void Assign(Sight sight, Renderer renderer, Material material)
    {
        renderer.sharedMaterial = material;
#if SPT4
        if (sight.IsRedDot) sight.Collimator.CollimatorMaterial = material;
#else
        if (sight.IsRedDot) sight.Collimator._Material_k__BackingField = material;
        else sight.Optic._Material_k__BackingField = material;
#endif
    }

    private void LoadMissing(string reticle)
    {
        if (_loading || !ReticleLibrary.TryParseItem(reticle, out var templateId, out _)) return;
        _loading = true;
        ReticleLibrary.Load(templateId, error =>
        {
            // On an error it stays marked as loading, so it is not tried again for every scope that appears.
            if (error != null) return;
            _loading = false;
            MountedItem.Refresh(_settingsKey);
        });
    }
}

/// <summary>A scope, or a mount in a scope slot, that is attached to some weapon.</summary>
internal sealed class MountedItem
{
    private static readonly List<MountedItem> Items = new();

    public Transform View;
    public Item Item;
    public string TemplateId;
    public string PositionKey;
    public Vector3 Home;
    public List<Sight> Sights;
    /// <summary>A mount outside the scope slots. It only slides if it is a sight mount, see <see cref="IsSightMount"/>.</summary>
    public bool InOtherSlot;

    private string[] _sightNames;

    /// <summary>A name for each sight, such as "1x" and "6x".</summary>
    public string[] SightNames => _sightNames ??= ReadSightNames();

    private string[] ReadSightNames()
    {
        float[][] zooms = null;
        var cache = View.GetComponent<ScopePrefabCache>();
        var modeCount = cache?._scopeModeInfos?.Length ?? Sights.Count;
        try
        {
            if (Item.Template?.TryCast<SightModTemplate>()?.Zooms is { } all)
            {
                zooms = new float[all.Length][];
                for (var i = 0; i < zooms.Length; i++)
                {
                    if (all[i] is not { } own) continue;
                    zooms[i] = new float[own.Length];
                    for (var m = 0; m < own.Length; m++) zooms[i][m] = own[m];
                }
            }
        }
        catch (Exception e) { Plugin.Logger.LogWarning($"No magnifications for {TemplateId}: {e.Message}"); }
        return ScopeEditor.SightNames.Get(Sights.Select(s => (s.IsRedDot, (IReadOnlyList<int>)s.Modes)).ToList(), modeCount, zooms);
    }

    public bool Alive => View != null;
    public float Offset => OffsetOf(PositionKey);

    // Saved positions are kept, but not used while another mod moves the parts.
    private static float OffsetOf(string positionKey) => Plugin.MovedByOtherMod ? 0f : Plugin.Data.GetOffset(positionKey);
    /// <summary>Forward along the rail. Every scope in the game is built with the muzzle on +z.</summary>
    public Vector3 LocalAxis => View.localRotation * Vector3.forward;

    /// <summary>Called right after the game attached an item to a weapon and put it in its default place.</summary>
    public static void Attached(Item item, GameObject view)
    {
        if (item == null || view == null) return;
        var sights = Sight.FindAll(view);
        var container = item.CurrentAddress?.Container;
        var slot = container?.ID;
        var inOtherSlot = sights.Count == 0 && !IsScopeSlot(slot);
        if (inOtherSlot && !CanHoldSight(item, container)) return;

        var transform = view.transform;
        Items.RemoveAll(i => !i.Alive || i.View.Pointer == transform.Pointer);
        var mounted = new MountedItem
        {
            View = transform,
            Item = item,
            TemplateId = item.StringTemplateId,
            Home = transform.localPosition,
            Sights = sights,
            InOtherSlot = inOtherSlot
        };
        mounted.PositionKey = GetPositionKey(container, slot, mounted.TemplateId);
        Items.Add(mounted);
        mounted.ApplyPosition();
        foreach (var sight in sights) SightLook.Apply(mounted.TemplateId, sight);
    }

    private static bool IsScopeSlot(string slot) => slot != null && slot.StartsWith("mod_scope", StringComparison.Ordinal);

    // Mounts like the MPR45 also go in the mount and tactical slots of handguards. What sits directly on the weapon
    // in such a slot is a side rail or a scope base, which has a fixed place.
    private static bool CanHoldSight(Item item, IContainer container)
    {
        if (item.TryCast<Mount>() == null) return false;
        var parent = container?.ParentItem;
        if (parent == null || parent.TryCast<Weapon>() != null) return false;
        return ScopeSlots(item).Any();
    }

    private static IEnumerable<Slot> ScopeSlots(Item item)
    {
        var slots = item.TryCast<CompoundItem>()?.Slots;
        if (slots == null) yield break;
        foreach (var slot in slots)
            if (slot != null && IsScopeSlot(slot.ID)) yield return slot;
    }

    // An ordinary sight for picatinny rails (HAMR). A slot that takes it is a rail.
    private const string RailSight = "544a3a774bdc2d3a388b4567";
    private static readonly Dictionary<string, bool> SightMounts = new();
    private static readonly Dictionary<string, bool> RailMounts = new();
    private static List<ItemFilter> _scopeSlotFilters;
    private static List<ItemFilter> _railFilters;

    /// <summary>
    /// True for mounts that some part of the game takes in a scope slot. The others are rails made for one place.
    /// </summary>
    private static bool IsSightMount(Item item) => FitsScopeSlot(item, false);

    /// <summary>
    /// True for mounts that clamp on a rail like a sight does. Others, such as the side mounts of AKs, have a fixed place
    /// and are a rail themselves.
    /// </summary>
    private static bool IsRailMount(Item item) => FitsScopeSlot(item, true);

    private static bool FitsScopeSlot(Item item, bool onRail)
    {
        var id = item.StringTemplateId;
        var results = onRail ? RailMounts : SightMounts;
        if (results.TryGetValue(id, out var known)) return known;
        if (!Singleton<ItemFactory>.Instantiated) return false;
        try
        {
            if (_scopeSlotFilters == null)
            {
                var filters = new List<ItemFilter>();
                Item railSight = null;
                foreach (var mod in Singleton<ItemFactory>.Instance.CreateAllModsEver())
                {
                    if (mod == null) continue;
                    if (mod.StringTemplateId == RailSight) railSight = mod;
                    foreach (var slot in ScopeSlots(mod))
                    {
                        if (slot.Filters is not { } own) continue;
                        foreach (var filter in own)
                            if (filter != null) filters.Add(filter);
                    }
                }
                _railFilters = railSight == null ? new() : filters.Where(f => f.CheckItemFilter(railSight)).ToList();
                _scopeSlotFilters = filters;
            }
            return results[id] = (onRail ? _railFilters : _scopeSlotFilters).Any(f => f.CheckItemFilter(item));
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning($"Could not tell whether {id} is a sight mount: {e.Message}");
            return results[id] = false;
        }
    }

    // By item type and not by item id: assembling a build creates new ids, and the position should survive that.
    private static string GetPositionKey(IContainer container, string slot, string templateId)
    {
        var parent = container?.ParentItem;
        var parentId = parent?.StringTemplateId ?? "-";
        var weapon = parent;
        for (var depth = 0; weapon != null && depth < 16; depth++)
        {
            if (weapon.TryCast<Weapon>() != null) break;
            var next = weapon.CurrentAddress?.Container?.ParentItem;
            if (next == null) break;
            weapon = next;
        }
        return $"{weapon?.StringTemplateId ?? "-"}/{parentId}/{slot ?? "-"}/{templateId}";
    }

    /// <summary>
    /// A number that changes when a sight on this weapon is moved, and 0 if none was.
    /// The game keeps finished inventory pictures by such a number.
    /// </summary>
    public static int PositionHash(Item item)
    {
        var weapon = item?.TryCast<Weapon>();
        if (weapon == null || !Plugin.Data.HasPositionsOn(weapon.StringTemplateId)) return 0;
        var hash = 0;
        AddPositions(weapon, ref hash, 0);
        return hash;
    }

    private static void AddPositions(CompoundItem parent, ref int hash, int depth)
    {
        var slots = parent.Slots;
        if (slots == null || depth > 16) return;
        foreach (var slot in slots)
        {
            var child = slot?.ContainedItem;
            if (child == null) continue;
            var key = GetPositionKey(child.CurrentAddress?.Container, slot.ID, child.StringTemplateId);
            var tenths = Mathf.RoundToInt(OffsetOf(key) * 10000f);
            if (tenths != 0)
            {
                // Not string.GetHashCode: that differs on every start, and the pictures are kept on disk.
                var h = 2166136261u;
                foreach (var c in key) h = (h ^ c) * 16777619u;
                hash ^= (int)((h ^ (uint)tenths) * 16777619u);
            }
            if (child.TryCast<CompoundItem>() is { } compound) AddPositions(compound, ref hash, depth + 1);
        }
    }

    private void ApplyPosition() => View.localPosition = Home + LocalAxis * Offset;

    public void Move(float offset)
    {
        Plugin.Data.SetOffset(PositionKey, offset);
        foreach (var item in Items)
            if (item.Alive && item.PositionKey == PositionKey) item.ApplyPosition();
    }

    /// <summary>
    /// The build screen places the marker of a slot where the slot is. If this is the slot of something that was moved,
    /// gives the place where that is now.
    /// </summary>
    public static Vector3 MoveMarker(Vector3 slotPosition)
    {
        foreach (var item in Items)
        {
            if (!item.Alive) continue;
            var offset = item.Offset;
            var slot = offset == 0f ? null : item.View.parent;
            if (slot != null && (slot.position - slotPosition).sqrMagnitude < 1e-9f)
                return slotPosition + slot.TransformVector(item.LocalAxis * offset);
        }
        return slotPosition;
    }

    public static IEnumerable<string> VisibleSights() =>
        from item in Items
        where item.Alive && item.View.gameObject.activeInHierarchy
        from sight in item.Sights
        select EditorData.SightKey(item.TemplateId, sight.Number);

    /// <summary>Shows changed settings on every copy of a sight.</summary>
    public static void Refresh(string settingsKey)
    {
        foreach (var item in Items.ToList())
        {
            if (!item.Alive) continue;
            foreach (var sight in item.Sights)
                if (sight.SettingsKey(item.TemplateId) == settingsKey) SightLook.Apply(item.TemplateId, sight);
        }
        Patches.RefreshActiveOptic();
    }

    /// <summary>Finds the mounted scope and active sight currently selected on the local player's weapon.</summary>
    public static (MountedItem Scope, Sight Sight) FindActive(ScopePrefabCache cache, SightComponent aimingMod)
    {
        Items.RemoveAll(i => !i.Alive);

        MountedItem scope = null;
        if (cache != null)
        {
            var cacheTransform = cache.transform;
            if (cacheTransform != null)
                scope = Items.FirstOrDefault(i => i.Sights.Count > 0
                    && (i.View.Pointer == cacheTransform.Pointer || cacheTransform.IsChildOf(i.View)));
        }

        if (scope == null && aimingMod?.Item is { } modItem)
        {
            scope = Items.FirstOrDefault(i => i.Sights.Count > 0 && i.Item != null && i.Item.Id == modItem.Id)
                ?? Items.FirstOrDefault(i => i.Sights.Count > 0 && i.TemplateId == modItem.StringTemplateId
                    && i.View.gameObject.activeInHierarchy);
        }

        if (scope == null || scope.Sights.Count == 0) return (null, null);

        var mode = cache != null ? cache._currentModeId : aimingMod?.SelectedScopeMode ?? 0;
        var sight = scope.Sights.FirstOrDefault(s => s.Modes.Contains(mode)) ?? scope.Sights[0];
        return (scope, sight);
    }

    public static List<MountedItem> ScopesUnder(Transform root) =>
        Items.Where(i => i.Alive && i.Sights.Count > 0 && i.View.IsChildOf(root)).ToList();

    /// <summary>
    /// The mount that holds this scope on the rail, or null. Mounts can be stacked, like an RM33 on an MPR45:
    /// then it is the lowest one that is clamped on a rail, and everything on it moves along.
    /// </summary>
    public MountedItem FindMount()
    {
        var mounts = FindMounts();
        return mounts.FindLast(m => IsRailMount(m.Item)) ?? mounts.FirstOrDefault();
    }

    /// <summary>All mounts below this scope, from the scope down to the weapon.</summary>
    public List<MountedItem> FindMounts()
    {
        var result = new List<MountedItem>();
        foreach (var item in Items)
        {
            if (!item.Alive || item.Sights.Count > 0 || !View.IsChildOf(item.View)) continue;
            if (item.InOtherSlot && !IsSightMount(item.Item)) continue;
            var above = result.FindIndex(m => item.View.IsChildOf(m.View));
            result.Insert(above < 0 ? result.Count : above, item);
        }
        return result;
    }
}
