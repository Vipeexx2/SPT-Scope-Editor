#if SPT4
using System;
using EFT.CameraControl;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace ScopeEditor;

/// <summary>
/// Mesh reticles on SPT 4. The game draws them straight into the picture of the scope, just before that is rendered.
/// </summary>
internal static partial class Patches
{
    private static readonly int MainTex = Shader.PropertyToID("_MainTex");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    /// <summary>The zoom handler of the scope the player looks through, or null.</summary>
    private static ScopeZoomHandler _handler;
    private static Material _flatMaterial;
    private static Texture2D _flatTexture;
    private static (byte R, byte G, byte B)? _flatColor;
    private static bool _drawFailed;

    private static void ApplySpt4()
    {
        Patch(typeof(OpticRetrice), nameof(OpticRetrice.SetOpticSight), nameof(BeforeSetOptic), null);
        Patch(typeof(OpticRetrice), nameof(OpticRetrice.OnPreCull), nameof(BeforeDrawMesh), nameof(AfterDrawMesh));
        Patch(typeof(OpticComponentUpdater), nameof(OpticComponentUpdater.LateUpdate), null, nameof(AfterUpdateOptic));
    }

    private static void BeforeSetOptic(OpticSight opticSight)
    {
        _activeOptic = opticSight;
        try { _active = SightLook.SettingsFor(opticSight); }
        catch (Exception e) { _active = null; Plugin.Logger.LogError(e); }
    }

    // Last, as other mods change the zoom here too.
    [HarmonyPriority(Priority.Last)]
    private static void AfterUpdateOptic(OpticComponentUpdater __instance)
    {
        try
        {
            _handler = __instance._scopeZoomHandler;
            SightLook.SetZoom(__instance._opticSight, ZoomSize(__instance.opticCamera));
        }
        catch (Exception e)
        {
            if (_zoomFailed) return;
            _zoomFailed = true;
            Plugin.Logger.LogError("Reticles cannot follow the zoom: " + e);
        }
    }

    /// <summary>Size of a growing reticle at the current zoom, 1 at full zoom.</summary>
    private static float ZoomSize(Camera camera) =>
        _handler == null || _handler._adjustableOpticData == null || camera == null
            ? 1f
            : RailMath.ZoomSize(camera.fieldOfView, Mathf.Min(_handler.MinFov, _handler.MaxFov));

    // The size is put back afterwards, because not every scope sets it anew each frame.
    private static void BeforeDrawMesh(OpticRetrice __instance, out float __state)
    {
        __state = __instance._scale;
        if (_drawFailed || _active == null || !__instance._canUpdate) return;
        try
        {
            __instance._scale *= _active.Size;
            if (!_active.FixedSize || _handler == null || _handler._adjustableOpticData == null) return;
            // The view gets narrower with the zoom, which makes the reticle grow. This takes it back.
            __instance._scale /= ZoomSize(__instance._camera);
            // The game draws thicker lines at low zoom, to make up for the smaller reticle. Not needed at a fixed size.
            var renderer = __instance._renderer;
            var mesh = renderer == null ? null : renderer.sharedMesh;
            if (mesh != null && mesh.blendShapeCount > 0) renderer.SetBlendShapeWeight(0, 0f);
        }
        catch (Exception e) { DrawFailed(e); }
    }

    private static void AfterDrawMesh(OpticRetrice __instance, float __state)
    {
        try
        {
            if (!_drawFailed && __instance._canUpdate && _active?.Tint is { } tint) DrawFlat(__instance, tint);
        }
        catch (Exception e) { DrawFailed(e); }
        finally { __instance._scale = __state; }
    }

    // The game's shader multiplies the colours of the mesh, so a black reticle would stay black, and the mesh cannot
    // be changed. Unity's copy shader ignores those colours: with a texture of one colour it draws the plain shape.
    private static void DrawFlat(OpticRetrice retrice, (byte R, byte G, byte B) tint)
    {
        var commands = retrice._commandBuffer;
        var camera = retrice._camera;
        var renderer = retrice._renderer;
        if (commands == null || camera == null || renderer == null || renderer.sharedMesh == null) return;

        if (_flatMaterial == null)
        {
            var shader = Shader.Find("Hidden/BlitCopy");
            if (shader == null) throw new InvalidOperationException("the shader Hidden/BlitCopy is missing");
            _flatMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            if (_flatMaterial.HasProperty(ColorId)) _flatMaterial.SetColor(ColorId, Color.white);
        }
        if (_flatTexture == null)
        {
            _flatTexture = new Texture2D(1, 1, TextureFormat.RGBA32, false, false) { hideFlags = HideFlags.HideAndDontSave };
            _flatColor = null;
        }
        if (_flatColor != tint)
        {
            _flatTexture.SetPixel(0, 0, new Color32(tint.R, tint.G, tint.B, 255));
            _flatTexture.Apply(false);
            _flatMaterial.SetTexture(MainTex, _flatTexture);
            _flatColor = tint;
        }

        // The game's shader scales the finished picture around its centre. The same, as part of the projection.
        var projection = Matrix4x4.Scale(new Vector3(retrice._scale, retrice._scale, 1f)) * camera.nonJitteredProjectionMatrix;
        commands.Clear();
        commands.SetViewProjectionMatrices(camera.worldToCameraMatrix, projection);
        commands.DrawRenderer(renderer, _flatMaterial, 0, 0);
        commands.SetViewProjectionMatrices(camera.worldToCameraMatrix, camera.projectionMatrix);
    }

    private static void DrawFailed(Exception e)
    {
        if (_drawFailed) return;
        _drawFailed = true;
        Plugin.Logger.LogError("Mesh reticles cannot be resized or recoloured: " + e);
    }
}
#endif
