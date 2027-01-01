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
            if (!player || !player.IsFlying() || order.TalentSpecialMove || order.JumpPoints?.Count > 0
                || __0 == null || __0.Count < 2) return;
            var stock = mover.smoothFlyPath;
            if (stock == null || stock.Count < 3) return;
            var start = mover.transform.position;
            for (int i = 0; i < __0.Count; ++i)
                if (!(MathF.Abs(__0[i].y - start.y) <= FlatTolerance)) return;
            var route = new Vector3[stock.Count];
            for (int i = 0; i < route.Length; ++i) route[i] = stock[i];
            if ((route[0] - start).sqrMagnitude > FlatTolerance * FlatTolerance || !Level(route)) return;
            var game = GameManager.In;
            if (!game || mover.environmentMask.value == 0) return;
            int mask = mover.environmentMask.value | game.RayCastLayerMaskCover.value;
            if (!Clear(route, order.AgentRadius, mask)) return;

            // Prepare a new list before swapping it in. Never edit the nav path
            // or its AP costs, or partially flatten a route with a blocked leg.
            var level = new Path(route.Length);
            foreach (var point in route) level.Add(point);
            float length = PathUtils.CalculatePathDistance(level);
            if (!float.IsFinite(length) || length <= 0) return;
            mover.smoothFlyPath = level;
            try { mover.flyPathTotalLength = length; }
            catch { mover.smoothFlyPath = stock; throw; }
        }
        catch (Exception error)
        {
            if (!warned) Plugin.Log.LogWarning($"DroneFlight: could not level this route. {error}");
            warned = true;
        }
    }

    internal static bool Level(Vector3[] route)
    {
        if (route.Length < 3) return false;
        var first = route[0];
        var last = route[^1];
        if (!(MathF.Abs(last.y - first.y) <= FlatTolerance)) return false;
        bool raised = false;
        float distance = 0;
        for (int i = 1; i < route.Length; ++i)
        {
            if (route[i].y < first.y - FlatTolerance) return false;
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
            route[i].y = first.y + (last.y - first.y) * (travelled / distance);
        }
        return true;
    }

    private static bool Clear(Vector3[] route, float radius, int mask)
    {
        if (!(radius > 0) || !float.IsFinite(radius)) return false;
        var low = Vector3.up * (radius + .1f);
        var high = Vector3.up * (radius + 1.1f);
        if (Physics.CheckCapsule(route[0] + low, route[0] + high, radius, mask, QueryTriggerInteraction.Ignore))
            return false;
        for (int i = 1; i < route.Length; ++i)
        {
            var from = route[i - 1];
            var step = route[i] - from;
            float length = step.magnitude;
            if (length > 0 && Physics.CapsuleCast(from + low, from + high, radius, step / length,
                    length, mask, QueryTriggerInteraction.Ignore)) return false;
        }
        return true;
    }
}
