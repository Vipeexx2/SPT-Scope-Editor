using System;
using System.Linq;

namespace ScopeEditor;

/// <summary>The frames of a moving reticle. It repeats forever.</summary>
public sealed class ReticleAnimation
{
    public readonly ReticleImage[] Frames;
    private readonly double[] _ends;

    public ReticleAnimation(ReticleImage[] frames, int[] milliseconds)
    {
        if (frames.Length == 0 || frames.Length != milliseconds.Length) throw new ArgumentException("Every frame needs a time.");
        Frames = frames;
        var sum = 0d;
        _ends = milliseconds.Select(m => sum += Math.Max(m, 10) / 1000d).ToArray();
    }

    public double Duration => _ends[^1];

    public int FrameAt(double seconds)
    {
        var time = seconds % Duration;
        if (time < 0) time += Duration;
        var index = Array.BinarySearch(_ends, time);
        // A frame ends where the next one starts.
        return Math.Min(index >= 0 ? index + 1 : ~index, Frames.Length - 1);
    }
}
