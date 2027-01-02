extern alias GameUnity;

using System;
using System.Collections.Generic;
using GameUnity::UnityEngine;
using GameUnity::UnityEngine.Rendering;
using HarmonyLib;
using RPG.UI.MapOverlay;
using RPG.VFX;

namespace CKFHardMode;

internal static class WallMarker
{
    private const string Name = "CKF Wall";
    private static Material ink;
    private static Mesh bricks;
    private static bool warned;

    internal static void Init(Harmony harmony)
    {
        var hover = AccessTools.DeclaredMethod(typeof(OnMapMovementWaypoint), "ShowHoverAtDirection",
            new[] { typeof(int).MakeByRefType(), typeof(Vector3), typeof(Vector3) });
        if (hover?.ReturnType != typeof(bool)) throw new MissingMethodException("ShowHoverAtDirection");
        harmony.Patch(hover, postfix: new HarmonyMethod(typeof(WallMarker), nameof(AfterHover)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(VFXCover), nameof(VFXCover.SetHover)),
            prefix: new HarmonyMethod(typeof(WallMarker), nameof(BeforeReuse)));
    }

    // The game pools the shields. Also undo our marker for a hidden or recycled slot.
    private static void BeforeReuse(VFXCover __instance)
    {
        try
        {
            var marker = __instance.transform.Find(Name);
            if (marker && marker.gameObject.activeSelf)
            {
                marker.gameObject.SetActive(false);
                __instance.fullCover.SetActive(true);
            }
        }
        catch (Exception error) { Warn(error); }
    }

    // [measured] Build 27790130, ShowHoverAtDirection (0x18092BCE7,
    // 0x18092BE41–BE99) chooses the nearest hit and uses one shield for
    // three layers. Repeat its short ray since the hit count is local.
    private static void AfterHover(OnMapMovementWaypoint __instance, bool __result,
        ref int __0, Vector3 __1, Vector3 __2)
    {
        if (!__result || __0 <= 0) return;
        try
        {
            var view = __instance;
            var slot = view.coverVFX[__0 - 1];
            if (!slot || !slot.fullCover || !slot.fullCover.activeSelf) return;
            if (!Physics.Raycast(__1 + Vector3.up * view.coverBottomHalfOffset, __2, out var hit,
                    view.coverCheckDistance, view.coverLayerMask)
                || !hit.collider || hit.collider.gameObject.layer != view.wallsLayerMask) return;
            var existing = slot.transform.Find(Name);
            var marker = existing ? existing.gameObject : Create(slot);
            marker.SetActive(true);
            slot.fullCover.SetActive(false);
        }
        catch (Exception error) { Warn(error); }
    }

    private static void Warn(Exception error)
    {
        if (!warned) Plugin.Log.LogWarning($"WallMarker: could not display the wall marker. {error}");
        warned = true;
    }

    private static GameObject Create(VFXCover slot)
    {
        if (!ink)
        {
            var shader = Shader.Find("Hidden/Internal-Colored");
            if (!shader || !shader.isSupported) throw new InvalidOperationException("Unsupported marker shader");
            ink = new Material(shader) { renderQueue = 3110 };
            ink.SetInt("_Cull", (int)CullMode.Off);
            ink.SetInt("_ZWrite", 0);
            ink.SetInt("_ZTest", (int)CompareFunction.Always);
            if (ink.HasProperty("_Color")) ink.SetColor("_Color", Color.white);
        }
        if (!bricks) bricks = BuildWall();
        var marker = new GameObject(Name) { layer = slot.fullCover.layer };
        try
        {
            marker.transform.SetParent(slot.transform, false);
            marker.AddComponent<MeshFilter>().sharedMesh = bricks;
            var renderer = marker.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = ink;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return marker;
        }
        catch
        {
            GameUnity::UnityEngine.Object.Destroy(marker);
            throw;
        }
    }

    private static Mesh BuildWall()
    {
        var vertices = new List<Vector3>();
        var colors = new List<Color>();
        var indices = new List<int>();
        void Rect(float left, float bottom, float right, float top, Color color)
        {
            int i = vertices.Count;
            // [measured] resources.assets CoverFull (15837, 17001) uses
            // 0.7 * 6 units. Defence_Full (915) spans 190/256 texels at
            // mid intensity. Match that width with the outer brick edges.
            const float scale = .7f * 6f * (190f / 256f) / .62f;
            vertices.Add(new Vector3(left * scale, bottom * scale, 0));
            vertices.Add(new Vector3(left * scale, top * scale, 0));
            vertices.Add(new Vector3(right * scale, top * scale, 0));
            vertices.Add(new Vector3(right * scale, bottom * scale, 0));
            for (int j = 0; j < 4; ++j) colors.Add(color);
            indices.AddRange(new[] { i, i+1, i+2, i, i+2, i+3 });
        }
        Rect(-.34f, -.24f, .34f, .24f, new Color(.06f, .09f, .12f));
        // [measured] resources.assets symbol_shield_full and
        // symbol_shield_half materials (360, 361), _TintColor.
        var tint = new Color(150f / 255f, 227f / 255f, 1f);
        for (int row = -1; row <= 1; ++row)
        {
            float y = row * .15f;
            if (row == 0)
            {
                Rect(-.31f, y-.06f, -.17f, y+.06f, tint);
                Rect(-.14f, y-.06f, .14f, y+.06f, tint);
                Rect(.17f, y-.06f, .31f, y+.06f, tint);
            }
            else
            {
                Rect(-.31f, y-.06f, -.015f, y+.06f, tint);
                Rect(.015f, y-.06f, .31f, y+.06f, tint);
            }
        }
        var mesh = new Mesh { vertices = vertices.ToArray(), colors = colors.ToArray(), triangles = indices.ToArray() };
        mesh.RecalculateBounds();
        return mesh;
    }
}
