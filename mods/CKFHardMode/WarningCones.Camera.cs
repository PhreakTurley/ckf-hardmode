extern alias GameUnity;

using System;
using System.Collections.Generic;
using GameUnity::UnityEngine;
using HarmonyLib;
using RPG.Control;
using RPG.Core;
using RPG.Core.Actions;
using RPG.Map.NavMeshTools;
using RPG.Map.Security;
using RPG.UI.VFX.SmartShapes;
using DeviceList = Il2CppSystem.Collections.Generic.List<RPG.Map.Security.ISecurityComponent>;
using PathPoints = Il2CppSystem.Collections.Generic.List<GameUnity::UnityEngine.Vector3>;
using UObject = GameUnity::UnityEngine.Object;

namespace CKFHardMode;

internal static partial class WarningCones
{
    private static void PatchCameraPath(Harmony harmony)
    {
        try
        {
            var type = typeof(SmartShape_MovementPath);
            var set = AccessTools.DeclaredMethod(type, "SetPath", new[] { typeof(bool), typeof(MoverOrder),
                typeof(PathPoints), typeof(Quaternion), typeof(float), typeof(bool), typeof(float), typeof(bool) });
            var clear = AccessTools.DeclaredMethod(type, "ClearPath", Type.EmptyTypes);
            if (set == null || clear == null) throw new MissingMethodException("Movement path display");
            harmony.Patch(clear, postfix: new HarmonyMethod(typeof(WarningCones), nameof(AfterClearPath)));
            harmony.Patch(set, postfix: new HarmonyMethod(typeof(WarningCones), nameof(AfterPath)));
            Plugin.Log.LogInfo("WarningCones camera path markers installed.");
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"Keeping original camera path markers. {ex}"); }
    }

    private static SmartShape_MovementPath pathOwner;
    private static readonly List<SmartShape_Warning> extraMarkers = new();
    private static readonly List<Vector3> route = new();
    private static readonly List<(long Id, Vector3 Point, int Offset)> sightings = new();
    private static string lastPathReport;
    private static bool pathError;
    private static MoverFlying flightProbe;
    private static GameObject flightObject;
    private static bool flightError;

    private static void ReleaseFlightProbe()
    {
        if (flightObject) UObject.Destroy(flightObject);
        flightObject = null;
        flightProbe = null;
    }

    // GenerateFlightPath clears its receiver's four work buffers. Run it on
    // an inactive component with private buffers, never on the real mover.
    // The DroneFlight postfix can then apply the same level-route check.
    private static bool FlightRoute(PlayerController player, MoverOrder order, PathPoints points)
    {
        try
        {
            var mover = player.UnitMover?.TryCast<MoverFlying>();
            if (!mover || !(mover.sampleStep > 0) || !float.IsFinite(mover.sampleStep)) return false;
            if (!flightProbe)
            {
                ReleaseFlightProbe();
                flightObject = new GameObject("CKF Camera Flight Preview");
                flightObject.SetActive(false);
                flightProbe = flightObject.AddComponent<MoverFlying>();
                flightProbe.samplePath = new PathPoints();
                flightProbe.flyPath = new PathPoints();
                flightProbe.smoothFlyPath = new PathPoints();
                flightProbe.heights = new Il2CppSystem.Collections.Generic.List<float>();
            }
            var probe = flightProbe;
            probe.transform.position = mover.transform.position;
            probe.smoothFactor = mover.smoothFactor;
            probe.environmentMask = mover.environmentMask;
            probe.heightUnderGround = mover.heightUnderGround;
            probe.heightUnderGroundWithSideObstacle = mover.heightUnderGroundWithSideObstacle;
            probe.maxRayCastHeight = mover.maxRayCastHeight;
            probe.forwardCheckDistance = mover.forwardCheckDistance;
            probe.sampleStep = mover.sampleStep;
            probe.heightLocalSmoothness = mover.heightLocalSmoothness;
            probe.lookAheadSteps = mover.lookAheadSteps;
            probe.UnitMoverOrder = new MoverOrder { Entity = order.Entity, MoveMode = order.MoveMode,
                AgentNavMeshSettings = order.AgentNavMeshSettings };
            try { probe.GenerateFlightPath(points); }
            finally { probe.UnitMoverOrder = null; }
            var path = probe.smoothFlyPath;
            if (path == null || path.Count < 2) return false;
            int count = path.Count;
            for (int i = 0; i < count; i++)
            {
                var point = path[i];
                if (!float.IsFinite(point.x + point.y + point.z)) return false;
                route.Add(point);
            }
            return true;
        }
        catch (Exception ex)
        {
            if (!flightError) Plugin.Log.LogWarning($"WarningCones flight estimate unavailable. {ex.Message}");
            flightError = true;
            ReleaseFlightProbe();
            return false;
        }
    }

    private static void ClearExtraMarkers()
    {
        foreach (var marker in extraMarkers)
            if (marker)
            {
                marker.Hide();
                UObject.Destroy(marker.gameObject);
            }
        extraMarkers.Clear();
        pathOwner = null;
    }

    private static void AfterClearPath(SmartShape_MovementPath __instance)
    {
        try
        {
            if (pathOwner?.Pointer == __instance.Pointer) ClearExtraMarkers();
        }
        catch (Exception ex) { ReportPathError(ex); }
    }

    private static void ReportPathError(Exception ex)
    {
        if (pathError) return;
        pathError = true;
        Plugin.Log.LogWarning($"WarningCones could not update camera path markers. {ex}");
    }

    private static void ReportPath(string report)
    {
        if (lastPathReport == report) return;
        lastPathReport = report;
        CacheLog($"event=camera-path {report}");
    }

    // SetPath has a single camera slot and can return early for cached paths.
    // Change only its icons. Leave the order, warning events and offsets intact.
    private static void AfterPath(SmartShape_MovementPath __instance, MoverOrder __1, PathPoints __2)
    {
        try
        {
            if (pathOwner?.Pointer != __instance.Pointer) ClearExtraMarkers();
            if (failed || !__instance.showPath || __2 == null || __2.Count < 2 || __1 == null)
            {
                ClearExtraMarkers();
                return;
            }
            if (__1.TalentSpecialMove || __1.JumpPoints?.Count > 0 || !__1.MovementIsVisible)
            {
                ClearExtraMarkers();
                ReportPath($"original special={__1.TalentSpecialMove} jumps={__1.JumpPoints?.Count} visible={__1.MovementIsVisible}");
                return;
            }
            var game = GameManager.In;
            var player = game?.CurrentCharacter;
            if (!player || game.PhotoMode || !game.IsPlayerTurn() || __1.Entity?.Pointer != player.Pointer ||
                !__instance.warningCameraVisual || game.securityDevices == null || game.SmokeColliders == null)
            {
                ClearExtraMarkers();
                ReportPath("original reason=preview-unavailable");
                return;
            }

            route.Clear();
            sightings.Clear();
            bool eligible = !player.IsUnitInvisible() && (player.ActiveEffect?.Invisible ?? 0) == 0 &&
                player.ActiveEffect?.HasSpecialCode(Constants.EffectSpecialCode.BioMimic) != true;
            bool estimated = eligible && FindCameras(game, player, __1, __2);

            var native = __1.SecurityDeviceWarnings;
            Vector3? originalSlot = null;
            bool checkList = eligible && sightings.Count == 0;
            var report = $"player={player.GetEntityId()} mode={__1.MoveMode} native=";
            if (native == null) report += "unknown";
            else
            {
                for (int i = 0; i < native.Count; ++i)
                {
                    var item = native[i];
                    if (item.Type != MoveEventEnemyType.CameraVisual) continue;
                    originalSlot ??= item.Position;
                    report += $"[{item.SecurityDevice?.GetSecurityDeviceId()}]";
                    if (!checkList || item.SecurityDevice == null) continue;
                    var id = item.SecurityDevice.GetSecurityDeviceId();
                    if (sightings.Exists(s => s.Id == id)) continue;
                    if (route.Count == 0) estimated = ReadRoute(player, __1, __2);
                    bool confirmed = ConfirmCameraEvent(game, player, __1, item.SecurityDevice, item.Position);
                    report += $" coneCheck={confirmed}";
                    if (confirmed) sightings.Add((id, item.Position, 0));
                }
            }
            report += " preview=";
            foreach (var entry in sightings) report += $"[{entry.Id}]";
            report += estimated ? " route=flight" : route.Count == 0 ? " route=unused" : " route=display";
            ShowCameras(__instance, originalSlot);
            ReportPath(report);
        }
        catch (Exception ex)
        {
            ReportPathError(ex);
            AfterClearPath(__instance);
        }
    }

    // Check the current route's segments, including their elevation, so a
    // stale warning or a crossing on a different floor cannot add an icon.
    private static bool OnRoute(Vector3 point)
    {
        for (int i = 1; i < route.Count; ++i)
        {
            var a = route[i - 1];
            var b = route[i];
            float x = b.x - a.x, y = b.y - a.y, z = b.z - a.z;
            float length2 = x*x + y*y + z*z;
            float dot = (point.x - a.x)*x + (point.y - a.y)*y + (point.z - a.z)*z;
            float t = length2 == 0 ? 0 : Math.Clamp(dot / length2, 0, 1);
            if (Distance(point, new Vector3(a.x + t*x, a.y + t*y, a.z + t*z)) < .35f) return true;
        }
        return false;
    }

    // The list can contain an exact warning point that the sampled route
    // missed. Recheck it with the cone detector only when the moving-ray
    // pass found no camera. A confirmed crossing takes precedence over the
    // old single-slot prediction, even if it was for a different camera.
    private static bool ConfirmCameraEvent(GameManager game, PlayerController player, MoverOrder order,
        ISecurityComponent device, Vector3 point)
    {
        if (!OnRoute(point) || device.DeviceType != SecurityDeviceType.Camera || !device.IsActive || device.IsJammed ||
            device.IsPlayerFriendly || player.IsUnitInSmokeArea(point)) return false;
        var camera = device.TryCast<SecurityCamera>();
        long playerId = player.GetEntityId();
        if (!camera || !camera.CanBeTriggeredPlayer(playerId)) return false;
        var eye = camera.GetEyeCameraTransform();
        if (!eye || game.SmokeColliders.PointInSmokeArea(eye.position, -1L, false)) return false;
        var scratch = new MoverOrder
        {
            Entity = order.Entity, MoveMode = Constants.MovementMode.Run,
            MovementIsVisible = true, MovementIsAudible = false
        };
        var detector = new AIDetectorCheck(scratch, scratch.ProcessedPath);
        var one = new DeviceList();
        one.Add(device);
        detector.PrepareCameraList(one, playerId);
        long id = device.GetSecurityDeviceId();
        if (!detector.visibleMoveMode || detector.cameraDevices.Count != 1 ||
            !detector.cameraStates.ContainsKey(id)) return false;
        scratch.MoveMode = order.MoveMode;
        detector.CheckCamerasForPoint(playerId, point);
        return detector.cameraStates[id].VisualDetected;
    }

    private static bool ReadRoute(PlayerController player, MoverOrder order, PathPoints points)
    {
        if (player.IsFlying() && FlightRoute(player, order, points)) return true;
        route.Clear();
        int count = points.Count;
        for (int i = 0; i < count; ++i) route.Add(points[i]);
        return false;
    }

    private static bool FindCameras(GameManager game, PlayerController player, MoverOrder order, PathPoints points)
    {
        bool estimated = false;
        var devices = game.securityDevices;
        long playerId = player.GetEntityId();
        int targetId = player.GetGameObjectInstanceID();
        var mask = game.RayCastSecurityCameraPlayerMask;
        // The moving camera check uses the low offset for non-runners
        // (GameAssembly 0x180A2AA34). Flight elevation is in the route itself.
        var offset = order.MoveMode == Constants.MovementMode.Run
            ? CharacterTransforms.GetAttackOriginOffeset() : CharacterTransforms.GetAttackTargetLowOffset();
        int count = devices.Count;
        for (int i = 0; i < count; ++i)
        {
            var device = devices[i];
            if (device == null || device.DeviceType != SecurityDeviceType.Camera ||
                !device.IsActive || device.IsJammed || device.IsPlayerFriendly) continue;
            var camera = device.TryCast<SecurityCamera>();
            if (!camera) throw new InvalidOperationException("Unreadable camera");
            if (!camera.CanBeTriggeredPlayer(playerId)) continue;
            var eye = camera.GetEyeCameraTransform();
            if (!eye) throw new InvalidOperationException("Missing camera eye");
            var origin = eye.position;
            if (game.SmokeColliders.PointInSmokeArea(origin, -1L, false)) continue;
            // Only generate a route once, and only if a camera needs it.
            if (route.Count == 0) estimated = ReadRoute(player, order, points);
            float range = camera.sightDistance, angle = camera.fieldOfView;

            // Mirror the moving branch of IsTargetPlayerVisibleInCamera.
            // The live method reads the real transform and can change crouch.
            bool Visible(Vector3 p)
            {
                float x = p.x - origin.x, z = p.z - origin.z;
                if (x*x + z*z > range*range ||
                    !RPG.Util.TransformExtensions.IsPointWithinFieldOfView(eye, p, angle) ||
                    player.IsUnitInSmokeArea(p)) return false;
                var target = new Vector3(p.x + offset.x, p.y + offset.y, p.z + offset.z);
                return camera.TargetIsVisibleByRaycast(origin, target, Distance(origin, target), targetId, mask);
            }

            if (FirstSighting(Visible) is Vector3 hit)
                sightings.Add((device.GetSecurityDeviceId(), hit, 0));
        }
        return estimated;
    }

    private static float Distance(Vector3 a, Vector3 b)
    {
        float x = a.x - b.x, y = a.y - b.y, z = a.z - b.z;
        return MathF.Sqrt(x*x + y*y + z*z);
    }

    private static Vector3? FirstSighting(Func<Vector3, bool> visibleAt)
    {
        var previous = route[0];
        if (visibleAt(previous)) return previous;
        for (int i = 1; i < route.Count; ++i)
        {
            var a = route[i-1];
            var b = route[i];
            int n = Math.Clamp((int)MathF.Ceiling(Distance(a,b) / .15f), 1, 2048);
            for (int j = 1; j <= n; ++j)
            {
                float t = (float)j / n;
                var p = j == n ? b : new Vector3(a.x + t*(b.x-a.x), a.y + t*(b.y-a.y), a.z + t*(b.z-a.z));
                if (visibleAt(p))
                {
                    for (int k = 0; k < 4; ++k)
                    {
                        var mid = new Vector3((previous.x+p.x)/2, (previous.y+p.y)/2, (previous.z+p.z)/2);
                        if (visibleAt(mid)) p = mid;
                        else previous = mid;
                    }
                    return p;
                }
                previous = p;
            }
        }
        return null;
    }

    private static void ShowCameras(SmartShape_MovementPath path, Vector3? originalSlot)
    {
        pathOwner = path;
        var first = path.warningCameraVisual;
        while (extraMarkers.Count + 1 < sightings.Count)
        {
            var copy = UObject.Instantiate<SmartShape_Warning>(first, first.transform.parent);
            extraMarkers.Add(copy);
            if (copy.cachedPosition.Pointer == first.cachedPosition.Pointer ||
                copy.iconCachedPosition.Pointer == first.iconCachedPosition.Pointer)
                throw new InvalidOperationException("Camera marker references the original icon");
        }
        for (int i = Math.Max(0, sightings.Count - 1); i < extraMarkers.Count; ++i) extraMarkers[i].Hide();
        var offsets = path.warningOffsets;
        for (int i = 0; i < sightings.Count; ++i)
        {
            var (id, p, _) = sightings[i];
            int slot = 0;
            if (offsets != null)
                for (int j = 0; j < offsets.Count; ++j)
                {
                    var other = offsets[j];
                    if (Distance(p, other.Position) >= .35f) continue;
                    // The original camera already reserved one spot here.
                    bool reserved = other.Offset == 0 && originalSlot is Vector3 old && Distance(old, other.Position) < .001f;
                    slot = Math.Max(slot, other.Offset + (reserved ? 0 : 1));
                }
            for (int j = 0; j < i; ++j)
                if (Distance(p, sightings[j].Point) < .35f) slot = Math.Max(slot, sightings[j].Offset + 1);
            sightings[i] = (id, p, slot);
            (i == 0 ? first : extraMarkers[i-1]).Show(p, slot);
        }
        if (sightings.Count == 0) first.Hide();
    }
}
