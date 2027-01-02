using System;
using System.Reflection;
using EFT.CameraControl;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.WeaponModding;
using HarmonyLib;
#if !SPT4
using RenderStackStructure.CrosshairFeatureStructure;
#endif
using UnityEngine;
using UnityEngine.Rendering;

namespace ScopeEditor;

internal static partial class Patches
{
    private static readonly Harmony Harmony = new(Plugin.Guid);

    /// <summary>What the user set for the optic the player looks through right now, or null.</summary>
    private static SightSettings _active;
    private static OpticSight _activeOptic;
#if !SPT4
    private static CrosshairOpticController _controller;
    /// <summary>Size of a growing reticle at the current zoom, 1 at full zoom.</summary>
    private static float _zoomSize = 1f;
    private static bool _fixedFailed;
    private static Material _tintMaterial;
    private static bool _tintFailed;
#endif

    public static void Apply()
    {
        // Each on its own: if a game update breaks one, the rest of the mod keeps working.
        Patch(typeof(ContainerCollectionView.SlotView), nameof(ContainerCollectionView.SlotView.InsertItem), null, nameof(AfterInsertItem));
#if SPT4
        ApplySpt4();
#else
        Patch(typeof(CrosshairOpticController), nameof(CrosshairOpticController.SetCrosshair), nameof(BeforeSetOptic), null);
        Patch(typeof(CrosshairFeature), nameof(CrosshairFeature.UpdateTransform), nameof(BeforeUpdateTransform), null);
        Patch(typeof(ScopeZoomHandler), nameof(ScopeZoomHandler.UpdateCrosshair), nameof(BeforeUpdateCrosshair), nameof(AfterUpdateCrosshair));
        Patch(typeof(CrosshairFeatureRenderer), nameof(CrosshairFeatureRenderer.Render), null, nameof(AfterRenderMesh));
        Patch(typeof(OpticCameraUpdaterRs), nameof(OpticCameraUpdaterRs.LateUpdate), null, nameof(AfterUpdateOptic));
#endif
        Patch(typeof(CameraViewporter), nameof(CameraViewporter.WorldToLocalScreenPosition), nameof(BeforePlaceMarker), null);
        Patch(typeof(IconsHash), nameof(IconsHash.GetItemHash), null, nameof(AfterGetItemHash));
        Patch(typeof(WeaponPreview), nameof(WeaponPreview.Rotate), nameof(BeforeRotate), null);
        Patch(typeof(EditBuildScreen), nameof(EditBuildScreen.Show), null, nameof(AfterShowEditBuild), typeof(EditBuildScreen.EditBuildScreenController));
        Patch(typeof(WeaponModdingScreen), nameof(WeaponModdingScreen.Show), null, nameof(AfterShowModding), typeof(WeaponModdingScreen.WeaponModdingScreenController));
    }

    private static void Patch(Type type, string method, string prefix, string postfix, params Type[] arguments)
    {
        try
        {
            MethodBase target = AccessTools.DeclaredMethod(type, method, arguments.Length == 0 ? null : arguments);
            if (target == null) throw new MissingMethodException(type.FullName, method);
            Harmony.Patch(target,
                prefix == null ? null : new HarmonyMethod(typeof(Patches), prefix),
                postfix == null ? null : new HarmonyMethod(typeof(Patches), postfix));
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError($"Could not hook {type.Name}.{method}, part of the mod will not work: {e.Message}");
        }
    }

    private static void AfterInsertItem(Item item, GameObject itemView)
    {
        try { MountedItem.Attached(item, itemView); }
        catch (Exception e) { Plugin.Logger.LogError(e); }
    }

    /// <summary>Re-reads settings for the optic currently being looked through, e.g. after resizing in raid.</summary>
    internal static void RefreshActiveOptic()
    {
        if (_activeOptic == null) return;
        try { _active = SightLook.SettingsFor(_activeOptic); }
        catch (Exception e) { _active = null; Plugin.Logger.LogError(e); }
    }

#if !SPT4
    private static void BeforeSetOptic(CrosshairOpticController __instance, OpticSight opticSight)
    {
        _controller = __instance;
        _activeOptic = opticSight;
        _zoomSize = 1f;
        try { _active = SightLook.SettingsFor(opticSight); }
        catch (Exception e) { _active = null; Plugin.Logger.LogError(e); }
    }

    private static void BeforeUpdateTransform(ref float scale)
    {
        if (_active == null) return;
        scale *= _active.Size;
        // The view gets narrower with the zoom, which makes the reticle grow. This takes it back.
        if (_active.FixedSize) scale /= _zoomSize;
    }

    private static void BeforeUpdateCrosshair(ScopeZoomHandler __instance)
    {
        _zoomSize = 1f;
        if (_fixedFailed || _active is not { FixedSize: true }) return;
        try { _zoomSize = RailMath.ZoomSize(__instance.FiledOfView, Mathf.Min(__instance.MinFov, __instance.MaxFov)); }
        catch (Exception e) { FixedFailed(e); }
    }

    // The game draws thicker lines at low zoom, to make up for the smaller reticle. At a fixed size that is not needed.
    private static void AfterUpdateCrosshair()
    {
        if (_fixedFailed || _active is not { FixedSize: true, HasReticle: false } || _controller == null) return;
        try
        {
            var renderer = _controller.Renderer;
            var mesh = renderer == null ? null : renderer.sharedMesh;
            if (mesh != null && mesh.blendShapeCount > 0) renderer.SetBlendShapeWeight(0, 0f);
        }
        catch (Exception e) { FixedFailed(e); }
    }

    private static void FixedFailed(Exception e)
    {
        _fixedFailed = true;
        Plugin.Logger.LogError("The growing of reticles cannot be turned off: " + e);
    }

    private static void AfterUpdateOptic(OpticCameraUpdaterRs __instance)
    {
        try
        {
            var handler = __instance._scopeZoomHandler;
            var camera = __instance._opticCamera;
            var size = 1f;
            if (handler != null && handler._adjustableOpticData != null && camera != null)
                size = RailMath.ZoomSize(camera.fieldOfView, Mathf.Min(handler.MinFov, handler.MaxFov));
            SightLook.SetZoom(__instance._opticSight, size);
        }
        catch (Exception e)
        {
            if (_zoomFailed) return;
            _zoomFailed = true;
            Plugin.Logger.LogError("Reticles cannot follow the zoom: " + e);
        }
    }
#endif

    private static bool _zoomFailed;

    private static void BeforePlaceMarker(ref Vector3 worldPosition)
    {
        try { worldPosition = MountedItem.MoveMarker(worldPosition); }
        catch (Exception e) { Plugin.Logger.LogError(e); }
    }

    private static void AfterGetItemHash(Item item, ref int __result)
    {
        try { __result ^= MountedItem.PositionHash(item); }
        catch (Exception e) { Plugin.Logger.LogError(e); }
    }

#if !SPT4
    // The game has just drawn the mesh into its own texture. Paint over it, multiplied by what is there (alpha):
    // that changes the colour and keeps the shape, and works for meshes that cannot be read.
    private static void AfterRenderMesh(CrosshairFeatureRenderer __instance)
    {
        if (_tintFailed || _active?.Tint is not { } tint) return;
        try
        {
            var commands = __instance._commandBuffer;
            var texture = __instance._crosshairTexture;
            var feature = __instance._feature;
            // The same conditions under which the game draws nothing.
            if (commands == null || texture == null || feature == null || !feature.IsEnabled || feature.Renderer == null) return;

            if (_tintMaterial == null) _tintMaterial = ReticleLibrary.CreateColorMaterial(BlendMode.DstAlpha, BlendMode.Zero);
            if (_tintMaterial == null) { _tintFailed = true; return; }
            _tintMaterial.SetColor("_Color", new Color(tint.R / 255f, tint.G / 255f, tint.B / 255f, 1f));

            // Covers the whole texture whatever projection the game used. What is in it stays.
            commands.Blit(Texture2D.whiteTexture, new RenderTargetIdentifier(texture), _tintMaterial, 0);
            commands.GenerateMips(texture);
        }
        catch (Exception e)
        {
            _tintFailed = true;
            Plugin.Logger.LogError("Mesh reticles cannot be recoloured: " + e);
        }
    }
#endif

    private static bool BeforeRotate() => !Editor.HoldsMouse;

    private static void AfterShowEditBuild(EditBuildScreen __instance) =>
        Editor.ScreenShown(__instance.gameObject, __instance._weaponPreview, () => __instance.UpdatePositions());

    private static void AfterShowModding(WeaponModdingScreen __instance) =>
        Editor.ScreenShown(__instance.gameObject, __instance._weaponPreview, () => __instance.UpdatePositions());
}
