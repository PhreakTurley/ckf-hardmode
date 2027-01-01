extern alias GameUnity;

using System;
using GameUnity::UnityEngine;
using HarmonyLib;
using RPG.Control;
using RPG.Map.NavMeshTools;

namespace CKFHardMode;

internal static class DroneHearing
{
    private static bool warned;

    internal static void Init(Harmony harmony)
    {
        var sound = AccessTools.DeclaredMethod(typeof(AIDetectorCheck), "ProcessEnemySoundDetect");
        if (sound?.ReturnType != typeof(void) || sound.GetParameters().Length != 4)
            throw new MissingMethodException("AIDetectorCheck.ProcessEnemySoundDetect");
        harmony.Patch(sound, prefix: new HarmonyMethod(typeof(DroneHearing), nameof(CheckRange)));
    }

    // [measured] Build 27790130. AttemptMovementDestination (0x1810F9FB6)
    // passes crouching only for mode 2. AIController.Update (0x1810D3462,
    // 0x1810D364C–372E) scales by .95, halves for every non-runner, then
    // subtracts DetectRangeReduction. Both sides compare 3D positions.
    internal static bool InRange(float squared, float detect, bool running, long reduction)
    {
        var outer = detect * .95f;
        var radius = (running ? outer : outer * .5f) - reduction;
        return radius > 0 && squared < outer * outer && squared < radius * radius;
    }

    private static bool CheckRange(AIDetectorCheck __instance, Vector3 __0, Vector3 __1, AIController __2)
    {
        try
        {
            var player = __instance.unitMover?.Entity?.TryCast<PlayerController>();
            if (!player || !player.IsFlying() || !__2) return true;
            var effect = player.ActiveEffect;
            if (effect == null) return true;
            return InRange((__0 - __1).sqrMagnitude, __2.DetectDistance,
                           player.PlayerIsRunning(), effect.DetectRangeReduction);
        }
        catch (Exception error)
        {
            if (!warned) Plugin.Log.LogWarning($"DroneHearing: retaining the stock warning. {error}");
            warned = true;
            return true;
        }
    }
}
