using System;

namespace ScopeEditor;

public static class RailMath
{
    /// <summary>Distance between two Picatinny (MIL-STD-1913) slots, in metres.</summary>
    public const float SlotSpacing = 0.01001f;

    public static float Snap(float metres) => MathF.Round(metres / SlotSpacing) * SlotSpacing;

    /// <summary>
    /// Red dots work out the place on the reticle picture as "shift * shift / distance", with a shift of 150 m
    /// or more. A smaller shift enlarges the whole picture around the aiming point. False if the sight has no such shift.
    /// </summary>
    public static bool TryEnlargeRedDot(float shift, float size, out float result)
    {
        result = shift;
        if (!(MathF.Abs(shift) >= 50f) || !(size > 1f)) return false;
        result = shift / size;
        return true;
    }

    /// <summary>
    /// Red dots multiply their colour by a brightness, 3 on most. What gets brighter than white glows.
    /// Gives the brightness at which the strongest colour channel stays just below that.
    /// </summary>
    public static float BrightnessWithoutGlow(float brightness, float strongestChannel) =>
        MathF.Min(brightness, 1f / MathF.Max(strongestChannel, 0.01f));

    /// <summary>
    /// How large a reticle that grows with the zoom is, compared to its size at full zoom (1).
    /// Angles are the scope's fields of view in degrees.
    /// </summary>
    public static float ZoomSize(float currentFov, float fullZoomFov)
    {
        if (!(currentFov > 0f) || !(fullZoomFov > 0f) || currentFov >= 179f || fullZoomFov >= 179f) return 1f;
        const float half = MathF.PI / 360f;
        return Math.Clamp(MathF.Tan(fullZoomFov * half) / MathF.Tan(currentFov * half), 0.01f, 1f);
    }

    /// <summary>
    /// Where along a line (origin + t * axis) the line comes closest to a ray. Both directions must be unit length.
    /// False when they are almost parallel: the mouse then says nothing about the position on the rail.
    /// </summary>
    public static bool ClosestOnAxis(
        float ox, float oy, float oz, float ax, float ay, float az,
        float rx, float ry, float rz, float dx, float dy, float dz, out float t)
    {
        t = 0f;
        var dot = ax * dx + ay * dy + az * dz;
        var denominator = 1f - dot * dot;
        if (denominator < 0.01f) return false;
        float wx = ox - rx, wy = oy - ry, wz = oz - rz;
        var axisDotW = ax * wx + ay * wy + az * wz;
        var rayDotW = dx * wx + dy * wy + dz * wz;
        t = (dot * rayDotW - axisDotW) / denominator;
        return true;
    }
}
