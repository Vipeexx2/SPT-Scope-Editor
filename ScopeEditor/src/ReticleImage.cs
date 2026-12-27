using System;
using System.Threading.Tasks;

namespace ScopeEditor;

/// <summary>
/// A reticle as plain RGBA bytes, bottom row first (the order Unity uses). Alpha is the shape.
/// Nothing here touches Unity, so it is covered by the test project.
/// </summary>
public sealed class ReticleImage
{
    public readonly int Width;
    public readonly int Height;
    public readonly byte[] Pixels;

    /// <summary>Lines that touch the border continue outwards when the reticle is shrunk.</summary>
    public readonly bool ExtendEdges;

    /// <summary>The moving version, if there is one. It is read in the background, so it can appear later.</summary>
    public volatile ReticleAnimation Animation;

    public ReticleImage(int width, int height, byte[] pixels, bool extendEdges)
    {
        if (width <= 0 || height <= 0 || pixels == null || pixels.Length != (long)width * height * 4)
            throw new ArgumentException("Pixel data does not match the image size.");
        Width = width;
        Height = height;
        Pixels = pixels;
        ExtendEdges = extendEdges;
    }

    /// <summary>
    /// True for etched (mostly black) reticles. A red dot adds light, so black would be invisible on it.
    /// </summary>
    public bool IsDark
    {
        get
        {
            long solid = 0, bright = 0;
            for (var i = 0; i < Pixels.Length; i += 4)
            {
                if (Pixels[i + 3] < 128) continue;
                solid++;
                if (Math.Max(Pixels[i], Math.Max(Pixels[i + 1], Pixels[i + 2])) > 60) bright++;
            }
            return bright * 4 < solid;
        }
    }

    private ReticleImage _withoutGlow;

    /// <summary>
    /// The same reticle without the soft halo that is painted around many red dots. A pixel belongs to a halo if it is
    /// much fainter than something nearby. Lines that are faint all along stay.
    /// </summary>
    public ReticleImage WithoutGlow => _withoutGlow ??= RemoveGlow();

    private ReticleImage RemoveGlow()
    {
        // How strong a halo could be at most: falls off evenly around everything, to nothing at a quarter of the width.
        var near = new float[Width * Height];
        for (var i = 0; i < near.Length; i++) near[i] = Pixels[i * 4 + 3];
        var step = 255f / (Math.Max(Width, Height) * 0.25f);
        var diagonal = step * 1.4142f;
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
        {
            var i = y * Width + x;
            var best = near[i];
            if (x > 0) best = Math.Max(best, near[i - 1] - step);
            if (y > 0)
            {
                best = Math.Max(best, near[i - Width] - step);
                if (x > 0) best = Math.Max(best, near[i - Width - 1] - diagonal);
                if (x < Width - 1) best = Math.Max(best, near[i - Width + 1] - diagonal);
            }
            near[i] = best;
        }
        for (var y = Height - 1; y >= 0; y--)
        for (var x = Width - 1; x >= 0; x--)
        {
            var i = y * Width + x;
            var best = near[i];
            if (x < Width - 1) best = Math.Max(best, near[i + 1] - step);
            if (y < Height - 1)
            {
                best = Math.Max(best, near[i + Width] - step);
                if (x < Width - 1) best = Math.Max(best, near[i + Width + 1] - diagonal);
                if (x > 0) best = Math.Max(best, near[i + Width - 1] - diagonal);
            }
            near[i] = best;
        }

        var result = (byte[])Pixels.Clone();
        for (var i = 0; i < near.Length; i++)
        {
            var alpha = Pixels[i * 4 + 3];
            if (alpha == 0) continue;
            var keep = Math.Clamp((alpha / near[i] - 0.15f) / 0.35f, 0f, 1f);
            if (alpha < 12) keep = 0f;
            result[i * 4 + 3] = ToByte(alpha * keep * keep * (3f - 2f * keep));
        }
        return new ReticleImage(Width, Height, result, ExtendEdges);
    }

    /// <summary>
    /// Prepares a user's PNG: pads it to a square around its centre, and if it has no transparency,
    /// removes the background colour (taken from the corners).
    /// </summary>
    public static ReticleImage FromUserPng(int width, int height, byte[] rgba, bool? removeBackground = null)
    {
        var source = new ReticleImage(width, height, rgba, false);
        var pixels = removeBackground ?? IsOpaque(rgba) ? RemoveBackground(source) : (byte[])rgba.Clone();
        if (width == height)
            return new ReticleImage(width, height, pixels, false);

        var side = Math.Max(width, height);
        var square = new byte[side * side * 4];
        var offsetX = (side - width) / 2;
        var offsetY = (side - height) / 2;
        for (var y = 0; y < height; y++)
            Buffer.BlockCopy(pixels, y * width * 4, square, ((y + offsetY) * side + offsetX) * 4, width * 4);
        return new ReticleImage(side, side, square, false);
    }

    public static bool IsOpaque(byte[] rgba)
    {
        for (var i = 3; i < rgba.Length; i += 4)
            if (rgba[i] < 250) return false;
        return true;
    }

    private static byte[] RemoveBackground(ReticleImage image)
    {
        var p = image.Pixels;
        int w = image.Width, h = image.Height;
        int[] corners = { 0, (w - 1) * 4, (h - 1) * w * 4, (h * w - 1) * 4 };
        // Median of the corners, so one corner touched by a line does not spoil the result.
        var bg = new int[3];
        for (var c = 0; c < 3; c++)
        {
            var v = new[] { (int)p[corners[0] + c], p[corners[1] + c], p[corners[2] + c], p[corners[3] + c] };
            Array.Sort(v);
            bg[c] = (v[1] + v[2]) / 2;
        }

        var result = new byte[p.Length];
        for (var i = 0; i < p.Length; i += 4)
        {
            var alpha = 0f;
            for (var c = 0; c < 3; c++)
            {
                var d = p[i + c] - bg[c];
                var room = d > 0 ? 255 - bg[c] : bg[c];
                if (room > 0) alpha = Math.Max(alpha, Math.Abs(d) / (float)room);
            }
            if (alpha < 0.02f) continue;
            for (var c = 0; c < 3; c++)
                result[i + c] = ToByte((p[i + c] - bg[c]) / alpha + bg[c]);
            result[i + 3] = ToByte(alpha * 255f);
        }
        return result;
    }

    /// <summary>
    /// Draws the reticle into a new square image, scaled about its centre.
    /// A tint replaces every colour and keeps the shape.
    /// </summary>
    public byte[] Render(int size, float scale, (byte R, byte G, byte B)? tint)
    {
        if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size));
        if (!(scale > 0f) || float.IsInfinity(scale)) throw new ArgumentOutOfRangeException(nameof(scale));

        var output = new byte[size * size * 4];
        // Source pixels covered by one output pixel. Above 1 several samples are averaged,
        // otherwise thin lines would break up when the reticle is made smaller.
        var stepX = Width / (size * scale);
        var stepY = Height / (size * scale);
        var samples = Math.Clamp((int)Math.Ceiling(Math.Max(stepX, stepY)), 1, 16);

        Parallel.For(0, size, y =>
        {
            for (var x = 0; x < size; x++)
            {
                float r = 0, g = 0, b = 0, a = 0;
                for (var sy = 0; sy < samples; sy++)
                for (var sx = 0; sx < samples; sx++)
                {
                    var u = (x + (sx + 0.5f) / samples - size * 0.5f) * stepX + Width * 0.5f;
                    var v = (y + (sy + 0.5f) / samples - size * 0.5f) * stepY + Height * 0.5f;
                    Sample(u, v, ref r, ref g, ref b, ref a);
                }

                var o = (y * size + x) * 4;
                if (tint is { } t)
                {
                    output[o] = t.R;
                    output[o + 1] = t.G;
                    output[o + 2] = t.B;
                }
                else if (a > 0f)
                {
                    output[o] = ToByte(r / a);
                    output[o + 1] = ToByte(g / a);
                    output[o + 2] = ToByte(b / a);
                }
                output[o + 3] = ToByte(a / (samples * samples));
            }
        });
        return output;
    }

    /// <summary>
    /// Empties the outermost pixels. The graphics card repeats those outside of the picture,
    /// which would drag everything that touches the border outwards as a stripe.
    /// </summary>
    public static void ClearBorder(byte[] pixels, int size)
    {
        for (var i = 0; i < size; i++)
        {
            pixels[i * 4 + 3] = 0;
            pixels[((size - 1) * size + i) * 4 + 3] = 0;
            pixels[i * size * 4 + 3] = 0;
            pixels[(i * size + size - 1) * 4 + 3] = 0;
        }
    }

    /// <summary>
    /// Gives fully transparent pixels the average color of the reticle. When the graphics card shrinks
    /// the image, it blends neighbours, and black ones would put a dark edge around bright lines.
    /// </summary>
    public static void FillTransparent(byte[] pixels)
    {
        double r = 0, g = 0, b = 0, a = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var alpha = pixels[i + 3];
            if (alpha == 0) continue;
            r += pixels[i] * alpha;
            g += pixels[i + 1] * alpha;
            b += pixels[i + 2] * alpha;
            a += alpha;
        }
        if (a <= 0) return;
        var (red, green, blue) = (ToByte((float)(r / a)), ToByte((float)(g / a)), ToByte((float)(b / a)));
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] != 0) continue;
            pixels[i] = red;
            pixels[i + 1] = green;
            pixels[i + 2] = blue;
        }
    }

    // Bilinear, colours weighted by alpha so transparent pixels do not bleed into the edges.
    private void Sample(float u, float v, ref float r, ref float g, ref float b, ref float a)
    {
        u -= 0.5f;
        v -= 0.5f;
        var x0 = (int)Math.Floor(u);
        var y0 = (int)Math.Floor(v);
        var fx = u - x0;
        var fy = v - y0;
        Add(x0, y0, (1 - fx) * (1 - fy), ref r, ref g, ref b, ref a);
        Add(x0 + 1, y0, fx * (1 - fy), ref r, ref g, ref b, ref a);
        Add(x0, y0 + 1, (1 - fx) * fy, ref r, ref g, ref b, ref a);
        Add(x0 + 1, y0 + 1, fx * fy, ref r, ref g, ref b, ref a);
    }

    private void Add(int x, int y, float weight, ref float r, ref float g, ref float b, ref float a)
    {
        if (weight <= 0f) return;
        if (x < 0 || y < 0 || x >= Width || y >= Height)
        {
            if (!ExtendEdges) return;
            x = Math.Clamp(x, 0, Width - 1);
            y = Math.Clamp(y, 0, Height - 1);
        }
        var i = (y * Width + x) * 4;
        var alpha = Pixels[i + 3] * weight;
        if (alpha <= 0f) return;
        r += Pixels[i] * alpha;
        g += Pixels[i + 1] * alpha;
        b += Pixels[i + 2] * alpha;
        a += alpha;
    }

    private static byte ToByte(float value) => (byte)Math.Clamp((int)(value + 0.5f), 0, 255);
}
