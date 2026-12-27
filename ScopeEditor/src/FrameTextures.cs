using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ScopeEditor;

/// <summary>
/// The frames of a moving reticle on the graphics card. Each is sent there once, when it is first shown.
/// Sights with the same reticle and color share them.
/// </summary>
internal sealed class FrameTextures
{
    private static readonly List<FrameTextures> All = new();

    public readonly ReticleAnimation Animation;
    private readonly (byte R, byte G, byte B)? _tint;
    private readonly bool _noGlow;
    private readonly Texture2D[] _textures;

    private FrameTextures(ReticleAnimation animation, (byte, byte, byte)? tint, bool noGlow)
    {
        _noGlow = noGlow;
        Animation = animation;
        _tint = tint;
        _textures = new Texture2D[animation.Frames.Length];
    }

    public static FrameTextures Get(ReticleAnimation animation, (byte, byte, byte)? tint, bool noGlow)
    {
        var found = All.FirstOrDefault(f => f.Animation == animation && f._tint == tint && f._noGlow == noGlow);
        if (found == null) All.Add(found = new FrameTextures(animation, tint, noGlow));
        return found;
    }

    /// <summary>Frees everything that is not among the ones in use.</summary>
    public static void Keep(IEnumerable<FrameTextures> used)
    {
        if (All.Count == 0) return;
        var keep = used.Where(f => f != null).ToHashSet();
        foreach (var frames in All.Where(f => !keep.Contains(f)).ToList())
        {
            foreach (var texture in frames._textures)
                if (texture != null) Object.Destroy(texture);
            All.Remove(frames);
        }
    }

    public Texture2D this[int index]
    {
        get
        {
            if (_textures[index] != null) return _textures[index];
            var image = Animation.Frames[index];
            if (_noGlow) image = image.WithoutGlow;
            var pixels = (byte[])image.Pixels.Clone();
            if (_tint is { } t)
                for (var i = 0; i < pixels.Length; i += 4)
                    (pixels[i], pixels[i + 1], pixels[i + 2]) = (t.R, t.G, t.B);
            else ReticleImage.FillTransparent(pixels);
            ReticleLibrary.Upload(ref _textures[index], pixels, image.Width, true, true);
            return _textures[index];
        }
    }
}
