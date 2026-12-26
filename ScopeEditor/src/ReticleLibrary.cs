using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Comfort.Common;
using Diz.DependencyManager;
using Diz.Resources;
using EFT;
using EFT.InventoryLogic;
#if !SPT4
using Il2CppInterop.Runtime.InteropTypes.Arrays;
#endif
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace ScopeEditor;

/// <summary>
/// Turns every kind of reticle into a <see cref="ReticleImage"/>: PNG files, the texture on a lens,
/// and the meshes that first focal plane scopes use.
/// </summary>
internal static class ReticleLibrary
{
    private const string PngPrefix = "png:";
    private const string ItemPrefix = "item:";
    private const int MaxSide = 2048;
    private const float LoadTimeout = 30f;

    private static readonly Dictionary<string, ReticleImage> Loaded = new();
    private static readonly Queue<Request> Waiting = new();
    private static readonly HashSet<string> Failed = new();
    // Reticles whose animation has just been read.
    private static readonly ConcurrentQueue<ReticleImage> Animated = new();
    private static Request _current;
#if SPT4
    private static Color32[] _uploadBuffer;
#else
    private static Il2CppStructArray<Color32> _uploadBuffer;
#endif
    private static Material _meshMaterial;

    private sealed class Request
    {
        public string TemplateId;
        public Action<string> Done;
        public ResourceKey Prefab;
        public DependencyGraph<IEasyBundle>.Token Token;
#if SPT4
        public Task Task;
#else
        public Il2CppSystem.Threading.Tasks.Task Task;
#endif
        public float Deadline;
    }

    public static string PngId(string fileName) => PngPrefix + fileName;
    public static string ItemId(string templateId, int number) => $"{ItemPrefix}{templateId}:{number}";
    public static bool IsBusy => _current != null || Waiting.Count > 0;

    public static bool TryParseItem(string id, out string templateId, out int number)
    {
        templateId = null;
        number = 0;
        if (id == null || !id.StartsWith(ItemPrefix, StringComparison.Ordinal)) return false;
        var parts = id.Split(':');
        // The id becomes part of a file name, so nothing but letters and digits is accepted.
        if (parts.Length != 3 || parts[1].Length == 0 || !parts[1].All(c => c is >= '0' and <= '9' or >= 'a' and <= 'z' or >= 'A' and <= 'Z')
            || !int.TryParse(parts[2], out number) || number < 0) return false;
        templateId = parts[1];
        return true;
    }

    public static bool TryParsePng(string id, out string fileName)
    {
        fileName = id != null && id.StartsWith(PngPrefix, StringComparison.Ordinal) ? Path.GetFileName(id[PngPrefix.Length..]) : null;
        return !string.IsNullOrEmpty(fileName);
    }

    private static string CachePath(string templateId, int number) => Path.Combine(Plugin.CacheFolder, $"{templateId}_{number}.png");

    public static int CachedCount(string templateId)
    {
        var count = 0;
        while (File.Exists(CachePath(templateId, count))) count++;
        return count;
    }

    /// <summary>The reticle if it is in memory or on disk, otherwise null.</summary>
    public static ReticleImage Get(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (Loaded.TryGetValue(id, out var image)) return image;

        string path;
        var isPng = false;
        if (TryParsePng(id, out var file))
        {
            path = Path.Combine(Plugin.PngFolder, file);
            isPng = true;
        }
        else if (TryParseItem(id, out var templateId, out var number)) path = CachePath(templateId, number);
        else return null;

        if (!File.Exists(path)) return null;
        try
        {
            image = IsSight(path) ? WarThunderSight.Read(path) : ReadPng(path, isPng);
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning($"Could not read the reticle {path}: {e.Message}");
        }
        // A file that cannot be read is remembered as null, so it is not opened again every time.
        Loaded[id] = image;
        return image;
    }

    /// <summary>Forgets PNGs, so changed files are read again.</summary>
    public static void ForgetPngs()
    {
        foreach (var id in Loaded.Keys.Where(k => k.StartsWith(PngPrefix, StringComparison.Ordinal)).ToList())
            Loaded.Remove(id);
    }

    private static bool IsSight(string path) => path.EndsWith(".blk", StringComparison.OrdinalIgnoreCase);

    private static ReticleImage ReadPng(string path, bool fromUser)
    {
        var file = File.ReadAllBytes(path);
        // By content, as pictures from the web often carry the wrong extension.
        if (fromUser && (WindowsImage.IsWebP(file) || WindowsImage.IsGif(file)))
        {
            var (width, height, rgba) = WindowsImage.Read(path, file, MaxSide);
            var image = ReticleImage.FromUserPng(width, height, rgba);
            if (WindowsImage.IsGif(file)) ReadAnimation(path, file, image);
            return image;
        }
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
        try
        {
#if SPT4
            if (!ImageConversion.LoadImage(texture, file, false))
#else
            if (!ImageConversion.LoadImage(texture, (Il2CppStructArray<byte>)file, false))
#endif
                throw new InvalidDataException("not a PNG, JPG, WebP or GIF image");
            if (texture.width > MaxSide || texture.height > MaxSide)
                throw new InvalidDataException($"larger than {MaxSide} x {MaxSide} pixels");
            var pixels = GetPixels(texture);
            return fromUser
                ? ReticleImage.FromUserPng(texture.width, texture.height, pixels)
                : new ReticleImage(texture.width, texture.height, pixels, true);
        }
        finally { Object.Destroy(texture); }
    }

    // Can take a moment, so the first frame is shown until it is done.
    private static void ReadAnimation(string path, byte[] file, ReticleImage image) => Task.Run(() =>
    {
        try
        {
            var animation = WindowsImage.ReadAnimation(path, file, MaxSide);
            if (animation == null) return;
            image.Animation = animation;
            Animated.Enqueue(image);
        }
        catch (Exception e) { Plugin.Logger.LogWarning($"{path} does not move, only its first frame can be read: {e.Message}"); }
    });

    private static byte[] GetPixels(Texture2D texture) =>
        MemoryMarshal.AsBytes(texture.GetPixels32().AsSpan()).ToArray();

    /// <summary>Reads any texture through the graphics card: the game's own are not readable from code.</summary>
    public static ReticleImage FromTexture(Texture texture)
    {
        if (texture == null) return null;
        var size = Mathf.Clamp(Mathf.Max(texture.width, texture.height), 16, MaxSide);
        return Draw(size, 1, target => Graphics.Blit(texture, target));
    }

    /// <summary>Draws a mesh reticle flat, as large as fits around its aiming point.</summary>
    public static ReticleImage FromMesh(Mesh mesh, Vector3 rotation)
    {
        if (mesh == null) return null;
        var bounds = mesh.bounds;
        var min = bounds.min;
        var max = bounds.max;
        var extent = Mathf.Max(Mathf.Max(Mathf.Abs(min.x), Mathf.Abs(max.x)), Mathf.Max(Mathf.Abs(min.y), Mathf.Abs(max.y)));
        if (!(extent > 0f)) return null;

        if (_meshMaterial == null) _meshMaterial = CreateColorMaterial(BlendMode.One, BlendMode.Zero);
        if (_meshMaterial == null) return null;

        // Flattened on z: only the outline matters, and it can then never be cut off by the clip planes.
        var scale = 0.98f / extent;
        var matrix = Matrix4x4.Scale(new Vector3(scale, scale, 0f)) * Matrix4x4.Rotate(Quaternion.Euler(rotation));
        return Draw(1024, 4, target =>
        {
            var commands = new CommandBuffer();
            commands.SetRenderTarget(new RenderTargetIdentifier(target));
            commands.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.Ortho(-1f, 1f, -1f, 1f, -1f, 1f));
            for (var i = 0; i < mesh.subMeshCount; i++)
                commands.DrawMesh(mesh, matrix, _meshMaterial, i, 0);
            Graphics.ExecuteCommandBuffer(commands);
            commands.Release();
        });
    }

    /// <summary>Unity's built-in vertex colour shader with the given blending.</summary>
    public static Material CreateColorMaterial(BlendMode source, BlendMode destination)
    {
        var shader = Shader.Find("Hidden/Internal-Colored");
        if (shader == null)
        {
            Plugin.Logger.LogWarning("The shader Hidden/Internal-Colored is missing: mesh reticles cannot be converted or recoloured.");
            return null;
        }
        var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        material.SetFloat("_SrcBlend", (float)source);
        material.SetFloat("_DstBlend", (float)destination);
        material.SetFloat("_Cull", (float)CullMode.Off);
        material.SetFloat("_ZWrite", 0f);
        material.SetFloat("_ZTest", (float)CompareFunction.Always);
        material.SetColor("_Color", Color.white);
        return material;
    }

    private static ReticleImage Draw(int size, int antiAliasing, Action<RenderTexture> draw)
    {
        var previous = RenderTexture.active;
        var target = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, antiAliasing);
        var copy = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
        try
        {
            RenderTexture.active = target;
            GL.Clear(true, true, Color.clear);
            draw(target);
            RenderTexture.active = target;
            copy.ReadPixels(new Rect(0f, 0f, size, size), 0, 0, false);
            return new ReticleImage(size, size, GetPixels(copy), true);
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            Object.Destroy(copy);
        }
    }

    /// <summary>Copies pixels into a texture, which is created or replaced when it does not fit.</summary>
    public static void Upload(ref Texture2D texture, byte[] pixels, int size, bool mipmaps = false, bool final = false)
    {
        if (texture == null || texture.width != size)
        {
            if (texture != null) Object.Destroy(texture);
            texture = new Texture2D(size, size, TextureFormat.RGBA32, mipmaps, false)
            {
                // Without this the game throws it away when it changes scenes.
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = mipmaps ? FilterMode.Trilinear : FilterMode.Bilinear,
                name = "ScopeEditor reticle"
            };
        }
        if (_uploadBuffer == null || _uploadBuffer.Length != pixels.Length / 4)
#if SPT4
            _uploadBuffer = new Color32[pixels.Length / 4];
#else
            _uploadBuffer = new Il2CppStructArray<Color32>(pixels.Length / 4);
#endif
        pixels.CopyTo(MemoryMarshal.AsBytes(_uploadBuffer.AsSpan()));
        texture.SetPixels32(_uploadBuffer);
        texture.Apply(mipmaps, final);
    }

    /// <summary>
    /// Makes the reticles of a game or modded scope available, loading its bundle if needed.
    /// The callback gets null, or a reason to show the user.
    /// </summary>
    public static void Load(string templateId, Action<string> done)
    {
        if (CachedCount(templateId) > 0) { done(null); return; }
        if (Failed.Contains(templateId)) { done("This sight has no reticle that can be used."); return; }
        Waiting.Enqueue(new Request { TemplateId = templateId, Done = done });
    }

    public static void Update()
    {
        while (Animated.TryDequeue(out var image))
            foreach (var id in Loaded.Where(l => l.Value == image).Select(l => l.Key).ToList())
            foreach (var key in Plugin.Data.KeysWith(id))
                MountedItem.Refresh(key);

        if (_current == null)
        {
            if (Waiting.Count == 0 || !Singleton<IEasyAssets>.Instantiated || !Singleton<ItemFactory>.Instantiated) return;
            _current = Waiting.Dequeue();
            try { Start(_current); }
            catch (Exception e) { Finish(e.Message); }
            return;
        }

        if (_current.Task != null && !_current.Task.IsCompleted)
        {
            if (Time.realtimeSinceStartup > _current.Deadline) Finish("Loading this sight took too long.");
            return;
        }

        try
        {
            if (_current.Task is { IsFaulted: true }) throw new InvalidOperationException("the game could not load its files");
            var prefab = EasyAssetsExtensions.GetAsset<GameObject>(Singleton<IEasyAssets>.Instance, _current.Prefab);
            var saved = prefab == null ? 0 : Extract(prefab, _current.TemplateId);
            if (saved == 0) Failed.Add(_current.TemplateId);
            Finish(saved == 0 ? "This sight has no reticle that can be used." : null);
        }
        catch (Exception e) { Finish(e.Message); }
    }

    private static void Start(Request request)
    {
        // Another request may have done the work already.
        if (CachedCount(request.TemplateId) > 0) { Finish(null); return; }
        var item = Singleton<ItemFactory>.Instance.CreateItem(MongoID.Generate(false).ToString(), request.TemplateId, null);
        request.Prefab = item?.Template?.Prefab;
        if (request.Prefab == null || string.IsNullOrEmpty(request.Prefab.path))
            throw new InvalidOperationException("this sight is not in the game");

        request.Deadline = Time.realtimeSinceStartup + LoadTimeout;
#if SPT4
        request.Token = EasyAssetsExtensions.Retain(Singleton<IEasyAssets>.Instance, new[] { request.Prefab.path }, null, default);
#else
        var keys = new Il2CppSystem.Collections.Generic.List<string>();
        keys.Add(request.Prefab.path);
        request.Token = EasyAssetsExtensions.Retain(Singleton<IEasyAssets>.Instance,
            keys.Cast<Il2CppSystem.Collections.Generic.IEnumerable<string>>(), null, default);
#endif
        request.Task = EasyAssetsExtensions.LoadBundles(request.Token);
    }

    private static void Finish(string error)
    {
        var request = _current;
        _current = null;
        try { request.Token?.Release(); }
        catch (Exception e) { Plugin.Logger.LogWarning("Could not release a scope bundle: " + e.Message); }
        if (error != null) Plugin.Logger.LogWarning($"No reticle from {request.TemplateId}: {error}");
        request.Done(error);
    }

    private static int Extract(GameObject prefab, string templateId)
    {
        var images = new List<ReticleImage>();
        foreach (var sight in Sight.FindAll(prefab))
        {
            var image = sight.ReadOwnReticle(sight.Renderer == null ? null : sight.Renderer.sharedMaterial);
            // Numbers must match the sights of the scope, but a gap would end the count: skip empty ones.
            if (image != null) images.Add(image);
        }

        for (var i = 0; i < images.Count; i++)
        {
            Texture2D texture = null;
            try
            {
                Upload(ref texture, images[i].Pixels, images[i].Width);
                File.WriteAllBytes(CachePath(templateId, i), (byte[])ImageConversion.EncodeToPNG(texture));
            }
            finally { if (texture != null) Object.Destroy(texture); }
        }
        return images.Count;
    }
}
