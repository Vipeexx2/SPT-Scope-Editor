using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace ScopeEditor;

/// <summary>Reads WebP and GIF with the decoders that are part of Windows. The game itself only reads PNG and JPG.</summary>
public static unsafe class WindowsImage
{
    private const int NoDecoder = unchecked((int)0x88982F50);

    public static bool IsWebP(ReadOnlySpan<byte> file) => file.Length >= 12 && file[..4].SequenceEqual("RIFF"u8) && file[8..12].SequenceEqual("WEBP"u8);
    public static bool IsGif(ReadOnlySpan<byte> file) => file.Length >= 13 && file[..4].SequenceEqual("GIF8"u8);

    /// <summary>The first frame as RGBA, bottom row first.</summary>
    public static (int Width, int Height, byte[] Pixels) Read(string path, byte[] file, int maxSide)
    {
        var gif = IsGif(file) ? GifLayout.Read(file) : null;
        (int, int, byte[]) result = default;
        Decode(path, file, 1, (_, _, w, h, pixels) =>
        {
            // A frame of a GIF can be smaller than the picture. The aiming point is the centre of the whole picture.
            var canvas = new Canvas(gif, w, h, maxSide);
            canvas.Draw(0, w, h, pixels);
            result = (canvas.Width, canvas.Height, canvas.Pixels);
        });
        return result;
    }

    /// <summary>
    /// All frames of a GIF, or null if it has only one. Long animations are kept smaller, and very long ones
    /// lose frames, so that no animation takes more than about 64 MB.
    /// </summary>
    public static ReticleAnimation ReadAnimation(string path, byte[] file, int maxSide)
    {
        const int maxFrames = 300, maxFrameSide = 512;
        const double budget = 64 * 1024 * 1024;
        if (!IsGif(file)) return null;
        var gif = GifLayout.Read(file);
        if (gif == null || gif.Frames.Count < 2) return null;

        Canvas canvas = null;
        var kept = new List<ReticleImage>();
        var times = new List<int>();
        var opaque = true;
        var side = 0;
        Decode(path, file, int.MaxValue, (index, count, w, h, pixels) =>
        {
            if (index >= gif.Frames.Count) return;
            if (canvas == null)
            {
                canvas = new Canvas(gif, w, h, maxSide);
                var number = Math.Min(Math.Min(count, gif.Frames.Count), maxFrames);
                side = Math.Min(Math.Max(canvas.Width, canvas.Height), Math.Min(maxFrameSide, (int)Math.Sqrt(budget / 4 / number)));
            }
            canvas.Draw(index, w, h, pixels);
            var total = Math.Min(count, gif.Frames.Count);
            var isKept = index == 0 || total <= maxFrames
                         || (long)index * maxFrames / total != (long)(index - 1) * maxFrames / total;
            if (isKept)
            {
                // Decided by the first frame, as switching in the middle would flicker.
                if (index == 0) opaque = ReticleImage.IsOpaque(canvas.Pixels);
                var frame = ReticleImage.FromUserPng(canvas.Width, canvas.Height, canvas.Pixels, opaque);
                kept.Add(frame.Width <= side ? frame : new ReticleImage(side, side, frame.Render(side, 1f, null), false));
                times.Add(0);
            }
            times[^1] += gif.Frames[index].Milliseconds;
        });
        return kept.Count < 2 ? null : new ReticleAnimation(kept.ToArray(), times.ToArray());
    }

    /// <summary>The picture that the frames of a GIF are drawn onto, one after the other. Bottom row first.</summary>
    private sealed class Canvas
    {
        public readonly int Width, Height;
        public readonly byte[] Pixels;
        private readonly GifLayout _gif;
        private byte[] _before;

        public Canvas(GifLayout gif, int w, int h, int maxSide)
        {
            _gif = gif != null && gif.Frames.Count > 0 && gif.Width > 0 && gif.Height > 0 ? gif : null;
            (Width, Height) = _gif == null ? (w, h) : (_gif.Width, _gif.Height);
            if (Width <= 0 || Height <= 0 || Width > maxSide || Height > maxSide)
                throw new InvalidDataException($"larger than {maxSide} x {maxSide} pixels");
            Pixels = new byte[Width * Height * 4];
        }

        public void Draw(int index, int w, int h, byte[] frame)
        {
            if (index > 0) Dispose(_gif.Frames[index - 1]);
            var place = _gif == null ? default : _gif.Frames[index];
            if (place.Disposal == 3) _before = (byte[])Pixels.Clone();
            for (var y = 0; y < h && place.Top + y < Height; y++)
            for (var x = 0; x < w && place.Left + x < Width; x++)
            {
                var from = (y * w + x) * 4;
                // Transparent pixels of a later GIF frame leave what is there.
                if (_gif != null && frame[from + 3] == 0) continue;
                Buffer.BlockCopy(frame, from, Pixels, ((Height - 1 - place.Top - y) * Width + place.Left + x) * 4, 4);
            }
        }

        // What happens to a frame before the next one is drawn.
        private void Dispose(GifLayout.Frame frame)
        {
            if (frame.Disposal == 3 && _before != null) Buffer.BlockCopy(_before, 0, Pixels, 0, Pixels.Length);
            if (frame.Disposal != 2) return;
            var width = Math.Min(frame.Width, Width - frame.Left);
            for (var y = frame.Top; y < Math.Min(frame.Top + frame.Height, Height) && width > 0; y++)
                Array.Clear(Pixels, ((Height - 1 - y) * Width + frame.Left) * 4, width * 4);
        }
    }

    /// <summary>Size, places and times of the frames of a GIF. Windows hands out the frames without them.</summary>
    private sealed class GifLayout
    {
        public readonly record struct Frame(int Left, int Top, int Width, int Height, int Disposal, int Milliseconds);

        public int Width, Height;
        public readonly List<Frame> Frames = new();

        public static GifLayout Read(byte[] file)
        {
            var gif = new GifLayout { Width = U16(6), Height = U16(8) };
            var i = 13 + ColorTable(file[10]);
            int disposal = 0, time = 100;
            while (i + 9 < file.Length)
            {
                if (file[i] == 0x2C)
                {
                    gif.Frames.Add(new Frame(U16(i + 1), U16(i + 3), U16(i + 5), U16(i + 7), disposal, time));
                    (disposal, time) = (0, 100);
                    i += 11 + ColorTable(file[i + 9]);
                }
                else if (file[i] == 0x21)
                {
                    if (file[i + 1] == 0xF9)
                    {
                        disposal = file[i + 3] >> 2 & 7;
                        // Browsers play such "as fast as possible" frames at 10 per second, and files count on it.
                        time = U16(i + 4) is var t && t > 1 ? t * 10 : 100;
                    }
                    i += 2;
                }
                else break;
                while (i < file.Length && file[i] != 0) i += file[i] + 1;
                i++;
            }
            return gif;

            int U16(int at) => file[at] | file[at + 1] << 8;
            static int ColorTable(byte flags) => (flags & 0x80) != 0 ? 3 << ((flags & 7) + 1) : 0;
        }
    }

    private delegate void FrameHandler(int index, int count, int width, int height, byte[] pixels);

    private static void Decode(string path, byte[] file, int maxFrames, FrameHandler handler)
    {
        Exception error = null;
        // On a thread of its own (.NET prepares those for COM), as the COM setup of the game's threads is not ours to change.
        var thread = new Thread(() =>
        {
#if SPT4
            var started = CoInitializeEx(null, 0) >= 0;
#endif
            try { DecodeHere(path, file, maxFrames, handler); }
            catch (Exception e) { error = e; }
#if SPT4
            finally { if (started) CoUninitialize(); }
#endif
        }) { IsBackground = true };
        thread.Start();
        thread.Join();
        if (error != null) throw new InvalidDataException(error.Message, error);
    }

    private static void DecodeHere(string path, byte[] file, int maxFrames, FrameHandler handler)
    {
        void* factory = null, decoder = null, frame = null, converter = null;
        try
        {
            var classId = new Guid("cacaf262-9370-4615-a13b-9f5539da4c0a");
            var interfaceId = new Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
            Check(CoCreateInstance(&classId, null, 1, &interfaceId, &factory));

            int found;
            fixed (char* name = path)
                found = ((delegate* unmanaged[Stdcall]<void*, char*, Guid*, uint, int, void**, int>)Method(factory, 3))(factory, name, null, 0x80000000, 0, &decoder);
            if (found == NoDecoder && IsWebP(file))
                throw new InvalidDataException("Windows has no WebP decoder. Install \"WebP Image Extensions\" from the Microsoft Store or use a PNG");
            Check(found);

            uint count = 1;
            if (maxFrames > 1) Check(((delegate* unmanaged[Stdcall]<void*, uint*, int>)Method(decoder, 12))(decoder, &count));
            for (uint i = 0; i < count && i < maxFrames; i++)
            {
                Check(((delegate* unmanaged[Stdcall]<void*, uint, void**, int>)Method(decoder, 13))(decoder, i, &frame));
                uint w, h;
                Check(((delegate* unmanaged[Stdcall]<void*, uint*, uint*, int>)Method(frame, 3))(frame, &w, &h));
                if (w is 0 or > 16384 || h is 0 or > 16384) throw new InvalidDataException("the image is too large");

                Check(((delegate* unmanaged[Stdcall]<void*, void**, int>)Method(factory, 10))(factory, &converter));
                var rgba = new Guid("f5c7ad2d-6a8d-43dd-a7a8-a29935261ae9");
                Check(((delegate* unmanaged[Stdcall]<void*, void*, Guid*, int, void*, double, int, int>)Method(converter, 8))(converter, frame, &rgba, 0, null, 0d, 0));
                var pixels = new byte[(long)w * h * 4];
                fixed (byte* target = pixels)
                    Check(((delegate* unmanaged[Stdcall]<void*, void*, uint, uint, byte*, int>)Method(converter, 7))(converter, null, w * 4, (uint)pixels.Length, target));
                handler((int)i, (int)count, (int)w, (int)h, pixels);

                Release(converter);
                converter = null;
                Release(frame);
                frame = null;
            }
        }
        finally
        {
            Release(converter);
            Release(frame);
            Release(decoder);
            Release(factory);
        }
    }

    private static void* Method(void* instance, int index) => (*(void***)instance)[index];

    private static void Release(void* instance)
    {
        if (instance != null) ((delegate* unmanaged[Stdcall]<void*, uint>)Method(instance, 2))(instance);
    }

    private static void Check(int result)
    {
        if (result < 0) throw new InvalidDataException($"the image is damaged or not supported (0x{result:X8})");
    }

#if SPT4
    // The .NET of this game does not promise to prepare new threads for COM.
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(void* reserved, uint model);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();
#endif

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(Guid* classId, void* outer, uint context, Guid* interfaceId, void** instance);
}
