using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ScopeEditor;

/// <summary>Names the sights of a scope by their magnification, such as "1x" and "6x".</summary>
public static class SightNames
{
    /// <param name="sights">For each sight: whether it is a red dot, and the scope modes that use it.</param>
    /// <param name="modeCount">How many modes the scope model has.</param>
    /// <param name="zooms">The magnifications from the item: a list for each scope on it, with one entry per mode.</param>
    public static string[] Get(IReadOnlyList<(bool IsRedDot, IReadOnlyList<int> Modes)> sights, int modeCount, float[][] zooms)
    {
        // An item can hold several scopes. The game also finds the one of a model by the number of modes.
        var own = zooms?.FirstOrDefault(z => z != null && z.Length == modeCount);
        var names = sights.Select(s => Name(s.IsRedDot, s.Modes, own)).ToArray();
        // Two sights can have the same magnification (PSO-1) and only differ in the reticle.
        return names.Select((name, i) => names.Count(n => n == name) < 2
            ? name
            : $"{name} no. {names.Take(i + 1).Count(n => n == name)}").ToArray();
    }

    private static string Name(bool isRedDot, IReadOnlyList<int> modes, float[] zooms)
    {
        var own = zooms == null
            ? new List<float>()
            : modes.Where(m => m < zooms.Length && zooms[m] > 0f).Select(m => zooms[m]).Distinct().OrderBy(z => z).ToList();
        var zoom = string.Join("/", own.Select(z => z.ToString("0.##", CultureInfo.InvariantCulture) + "x"));
        if (isRedDot) return zoom is "" or "1x" ? "Red dot" : $"{zoom} red dot";
        return zoom == "" ? "Magnified" : zoom;
    }
}
