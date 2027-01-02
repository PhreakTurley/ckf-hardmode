extern alias GameUnity;

using System;
using GameUnity::UnityEngine;
using HarmonyLib;
using RPG.Control;
using RPG.Core;
using RPG.Core.Actions;
using RPG.Util;
using Path = Il2CppSystem.Collections.Generic.List<GameUnity::UnityEngine.Vector3>;

namespace CKFHardMode;

internal static class DroneFlight
{
    // Allow navigation-mesh jitter, but keep genuine changes of floor height.
    private const float FlatTolerance = .08f;
    private static bool warned;

    internal static void Init(Harmony harmony)
    {
        var generate = AccessTools.DeclaredMethod(typeof(MoverFlying), "GenerateFlightPath", new[] { typeof(Path) });
        if (generate?.ReturnType != typeof(void)) throw new MissingMethodException("GenerateFlightPath");
        harmony.Patch(generate, postfix: new HarmonyMethod(typeof(DroneFlight), nameof(AfterGenerate)));
        Plugin.Log.LogInfo("DroneFlight: checking allied flight paths. Inactive preview probes are silent.");
    }

    // [measured] GameAssembly.dll build 27790130. GenerateFlightPath samples
    // clearance between endpoints, then smooths and measures the path
    // (0x181089F80, 0x18108A387, 0x18108A60B). ProcessMoveStateMoving uses
    // smoothFlyPath and flyPathTotalLength (0x18108B7E7–B976).
    private static void AfterGenerate(MoverFlying __instance, Path __0)
    {
        try
        {
            var mover = __instance;
            var order = mover.UnitMoverOrder;
            var player = order?.Entity?.TryCast<PlayerController>();
            if (!player) return;
            // WarningCones uses an inactive MoverFlying for camera previews.
            bool report = mover.gameObject.activeInHierarchy;
            void Keep(string reason)
            {
                if (report) Plugin.Log.LogInfo($"DroneFlight: mover={mover.Pointer:X} stock reason={reason}");
            }
            if (!player.IsFlying()) { Keep("not-flying"); return; }
            if (order.TalentSpecialMove || order.JumpPoints?.Count > 0) { Keep("special-or-jump"); return; }
            // GenerateFlightPath starts at the transform and accepts a list
            // containing just the destination (0x181089C36, 0x181089CB0).
            if (__0 == null || __0.Count == 0) { Keep("empty-input"); return; }
            var stock = mover.smoothFlyPath;
            if (stock == null || stock.Count < 2) { Keep("too-few-samples"); return; }
            var start = mover.transform.position;
            var destination = __0[__0.Count - 1];
            for (int i = 0; i < __0.Count; ++i)
            {
                float y = __0[i].y;
                if (MathF.Abs(y - start.y) <= FlatTolerance) continue;
                if (report) Keep($"elevation waypoint={i} startY={start.y:F3} waypointY={y:F3}");
                return;
            }
            var route = new Vector3[stock.Count];
            float peak = start.y;
            for (int i = 0; i < route.Length; ++i)
            {
                route[i] = stock[i];
                peak = MathF.Max(peak, route[i].y);
            }
            string context = report
                ? $"waypoints={__0.Count} samples={route.Length} startY={start.y:F3} targetY={destination.y:F3} " +
                  $"stockEndY={route[^1].y:F3} peakY={peak:F3} highFlying={order.HighFlying}"
                : null;
            if (!((route[0] - start).sqrMagnitude <= FlatTolerance * FlatTolerance) || !Level(route, destination))
            {
                if (report) Keep($"unchanged-or-mismatched {context}");
                return;
            }
            var game = GameManager.In;
            if (!game || mover.environmentMask.value == 0) { Keep("missing-clearance-mask"); return; }
            int mask = mover.environmentMask.value | game.RayCastLayerMaskCover.value;
            float radius = order.AgentRadius;
            if (!Clear(route, radius, mask, out int blocked))
            {
                if (report) Keep($"clearance sample={blocked} radius={radius:F3} mask={mask:X} {context}");
                return;
            }

            // Prepare a new list before swapping it in. Never edit the nav path
            // or its AP costs, or partially flatten a route with a blocked leg.
            var level = new Path(route.Length);
            foreach (var point in route) level.Add(point);
            float length = PathUtils.CalculatePathDistance(level);
            if (!float.IsFinite(length) || length <= 0) { Keep("invalid-length"); return; }
            mover.smoothFlyPath = level;
            try { mover.flyPathTotalLength = length; }
            catch { mover.smoothFlyPath = stock; throw; }
            if (report) Plugin.Log.LogInfo($"DroneFlight: mover={mover.Pointer:X} leveled length={length:F2} {context}");
        }
        catch (Exception error)
        {
            if (!warned) Plugin.Log.LogWarning($"DroneFlight: could not level this route. {error}");
            warned = true;
        }
    }

    // [measured] GenerateFlightPath can raise samples through the last
    // look-ahead hit (0x18108A1C0, 0x18108A387–404). SmoothFlightPathWeighted
    // skips both ends (0x1806D72ED–FA). Check the requested floor height,
    // even when the generated path ends above the requested destination.
    internal static bool Level(Vector3[] route, Vector3 destination)
    {
        if (route.Length < 2) return false;
        var first = route[0];
        var last = route[^1];
        if (!(MathF.Abs(destination.y - first.y) <= FlatTolerance)
            || !(MathF.Abs(destination.x - last.x) <= .001f)
            || !(MathF.Abs(destination.z - last.z) <= .001f)) return false;
        bool raised = false;
        float distance = 0;
        for (int i = 1; i < route.Length; ++i)
        {
            if (!float.IsFinite(route[i].y) || route[i].y < first.y - FlatTolerance) return false;
            raised |= route[i].y > first.y + FlatTolerance;
            var delta = route[i] - route[i-1];
            distance += MathF.Sqrt(delta.x * delta.x + delta.z * delta.z);
        }
        if (!raised || !float.IsFinite(distance) || distance <= FlatTolerance) return false;
        float travelled = 0;
        for (int i = 1; i < route.Length - 1; ++i)
        {
            var delta = route[i] - route[i-1];
            travelled += MathF.Sqrt(delta.x * delta.x + delta.z * delta.z);
            route[i].y = first.y + (destination.y - first.y) * (travelled / distance);
        }
        route[^1].y = destination.y;
        return true;
    }

    private static bool Clear(Vector3[] route, float radius, int mask, out int blocked)
    {
        blocked = -1;
        if (!(radius > 0) || !float.IsFinite(radius)) return false;
        var low = Vector3.up * (radius + .1f);
        var high = Vector3.up * (radius + 1.1f);
        blocked = 0;
        if (Physics.CheckCapsule(route[0] + low, route[0] + high, radius, mask, QueryTriggerInteraction.Ignore))
            return false;
        for (int i = 1; i < route.Length; ++i)
        {
            blocked = i;
            var from = route[i - 1];
            var step = route[i] - from;
            float length = step.magnitude;
            if (length > 0 && Physics.CapsuleCast(from + low, from + high, radius, step / length,
                    length, mask, QueryTriggerInteraction.Ignore)) return false;
        }
        return !Physics.CheckCapsule(route[^1] + low, route[^1] + high, radius, mask, QueryTriggerInteraction.Ignore);
    }
}
