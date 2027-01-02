extern alias GameUnity;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using GameUnity::UnityEngine;
using GameUnity::UnityEngine.AI;
using GameUnity::UnityEngine.Rendering;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using RPG.Combat;
using RPG.Control;
using RPG.Core;
using RPG.Core.Actions;
using RPG.Map.NavMeshTools;
using RPG.Map.Security;
using RPG.UI.VFX.Projectors;
using DeviceList = Il2CppSystem.Collections.Generic.List<RPG.Map.Security.ISecurityComponent>;
using RangeHighlight = Assets.Scripts.Map.Security.Highlight.BaseSecurityDeviceRangeHighlight;
using EnemyList = Il2CppSystem.Collections.Generic.List<RPG.Control.AIController>;
using static CKFHardMode.ConeGrid;
using UObject = GameUnity::UnityEngine.Object;

namespace CKFHardMode;

internal static partial class WarningCones
{
    private static readonly Dictionary<IntPtr, Preview> previews = new();
    private static readonly HashSet<IntPtr> sources = new();
    private static int inspectIndex;
    private static GameSmokeColliders smoke;
    private static readonly List<IntPtr> expired = new();
    private static readonly List<Preview> visible = new();
    private static readonly List<Preview> pending = new();
    private static readonly HashSet<(IntPtr Source, Kind Type)> attempted = new();
    private static IntPtr warmRoom;
    private static WarmRequest? candidate;
    private static Preview warming;
    private static readonly HashSet<IntPtr> deviceErrors = new();
    private static Material ink;
    private static bool failed;
    private static bool baseline, inputFailed, comparisonChanged;
    private static bool directPosture = true;
    // Repeated hovers can recreate previews. Keep those duplicates from
    // using the entire diagnostic budget before other enemies are shown.
    private static readonly HashSet<(IntPtr Source, Kind Type, float Heading, float Width, string Result)> reports = new();

    internal static void Init(Harmony harmony)
    {
        var update = AccessTools.DeclaredMethod(typeof(GameManager), "Update", Type.EmptyTypes);
        var show = AccessTools.DeclaredMethod(typeof(FloorConeBase), "Show", Type.EmptyTypes);
        if (show == null || show.ReturnType != typeof(void) || show.IsStatic ||
            update == null || update.ReturnType != typeof(void) || update.IsStatic ||
            AccessTools.DeclaredMethod(typeof(AIDetectorCheck), "CheckEnemiesForPoint", new[] { typeof(Vector3) }) == null ||
            AccessTools.DeclaredMethod(typeof(AIDetectorCheck), "PrepareEnemyList", new[] { typeof(ICombatEntity), typeof(EnemyList) }) == null)
        {
            Plugin.Log.LogWarning("WarningCones disabled. The installed game lacks the expected preview methods.");
            return;
        }
        harmony.Patch(show, postfix: new HarmonyMethod(typeof(WarningCones), nameof(AfterShow)));
        harmony.Patch(update, postfix: new HarmonyMethod(typeof(WarningCones), nameof(AfterUpdate)));
        TraceButtons(harmony);
        PatchCameraPath(harmony);
        Plugin.Log.LogInfo("WarningCones surface replacement installed. Waiting for visible enemy cones during movement planning.");
    }

    // FloorConeBase.Show uploads arcCount again when the native cone refreshes.
    // Leave its geometry intact and suppress only that instance's material.
    private static void AfterShow(FloorConeBase __instance)
    {
        if (failed || baseline) return;
        try
        {
            if (previews.TryGetValue(__instance.Pointer, out var preview)) preview.Suppress();
        }
        catch (Exception ex) { Stop(ex); }
    }

    private static void Stop(Exception ex)
    {
        failed = true;
        Plugin.Log.LogWarning($"WarningCones stopped. Restoring the original display. {ex}");
        foreach (var preview in previews.Values)
        {
            try { preview.Release(); }
            catch (Exception cleanup) { Plugin.Log.LogWarning($"WarningCones cleanup failed. {cleanup}"); }
        }
        previews.Clear();
        ReleaseFlightProbe();
        warming?.Release();
        warming = null;
        visible.Clear();
        pending.Clear();
        if (ink) UObject.Destroy(ink);
    }

    // Session-only comparison. Let the ordinary park/return path restore
    // native materials and revalidate completed meshes on the way back.
    private static void CompareCones()
    {
        if (inputFailed) return;
        try
        {
            if (!Input.GetKeyDown(KeyCode.F7) || !Application.isFocused) return;
            baseline = !baseline;
            comparisonChanged = true;
        }
        catch (Exception ex)
        {
            inputFailed = true;
            baseline = false;
            Plugin.Log.LogWarning($"WarningCones comparison shortcut unavailable. {ex.Message}");
        }
    }

    private static void AfterUpdate(GameManager __instance)
    {
        if (failed) return;
        ++updateNumber;
        try
        {
            CompareCones();
            bool wasShowing = visible.Count != 0;
            visible.Clear();
            pending.Clear();
            sources.Clear();
            Surroundings.BeginFrame(__instance);
            var room = __instance.CurrentRoomState?.Pointer ?? IntPtr.Zero;
            if (room != warmRoom)
            {
                CacheLog($"event=room next={room:X}");
                ReleaseFlightProbe();
                warming?.Release("room changed");
                warming = null;
                attempted.Clear();
                warmRoom = room;
            }
            IntPtr owner = IntPtr.Zero;
            var camera = baseline ? null : Collect(__instance, room, out owner);
            // Continue an existing highlight across gaps in control. Follow
            // normal visibility and pose checks without sampling a new order.
            bool planning = camera;
            if (!baseline && !planning && wasShowing && room != IntPtr.Zero && !__instance.PhotoMode)
            {
                camera = __instance.MainCamera;
                var enemies = __instance.EnemyList;
                if (camera && enemies != null)
                    CollectSources(__instance, enemies, null, new Move { Room = room }, null);
            }
            // Rotate geometry checks across visible cones. Completed hidden
            // cones check their surroundings only on the first frame back.
            if (++inspectIndex >= Math.Max(6, visible.Count)) inspectIndex = 0;
            expired.Clear();
            foreach (var pair in previews)
                if (!pair.Value.Active && !pair.Value.Park(owner, room, planning)) expired.Add(pair.Key);
            foreach (var key in expired)
            {
                previews[key].Release();
                previews.Remove(key);
            }
            if (warming != null && (candidate == null || !warming.For(candidate.Value.Floor)))
            {
                warming.Release(candidate == null ? "no background candidate" : "background candidate changed");
                warming = null;
            }
            // Never compete with a requested scan, even on its last frame.
            if (pending.Count == 0 && candidate is WarmRequest request) Warm(request);
            if (visible.Count == 0) return;

            // Finish new cones one by one instead of making every enemy wait
            // for the whole group. Refreshes share the remaining frame time.
            pending.Sort(static (a, b) => a.Priority.CompareTo(b.Priority));
            long end = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 600;
            int steps = 0;
            foreach (var preview in pending)
            {
                preview.Advance(end, ref steps);
                if (steps >= 4500 || Stopwatch.GetTimestamp() >= end) break;
            }
            var lens = camera.transform;
            Vector3 eye = lens.position, forward = lens.forward;
            bool orthographic = camera.orthographic;
            foreach (var preview in visible)
            {
                preview.Draw(camera, eye, forward, orthographic);
                preview.Active = false;
            }
        }
        catch (Exception ex) { Stop(ex); }
        finally
        {
            if (comparisonChanged)
            {
                comparisonChanged = false;
                int replacements = 0;
                foreach (var preview in visible)
                    if (preview.Showing) ++replacements;
                CacheLog($"event=F7 requested={(baseline ? "original" : "modded")} " +
                    $"replacements={replacements} requestedCones={visible.Count}");
            }
            smoke = null;
            candidate = null;
            Surroundings.BeginFrame(null);
        }
    }

    private static Camera Collect(GameManager game, IntPtr room, out IntPtr owner)
    {
        owner = IntPtr.Zero;
        if (!game.IsPlayerTurn()) { Planning("between-turns"); return null; }
        if (game.PhotoMode) { Planning("photo"); return null; }
        var player = game.CurrentCharacter;
        if (!player) { Planning("no-player"); return null; }
        if (!game.IsPlayerReady())
        {
            Planning("not-ready", player);
            owner = player.Pointer;
            return null;
        }
        var enemies = game.EnemyList;
        var camera = game.MainCamera;
        if (!camera || enemies == null || player.UnitMover == null)
        {
            Planning(!camera ? "no-camera" : enemies == null ? "no-enemies-list" : "no-mover", player);
            return null;
        }
        var order = player.UnitMover.UnitMoverOrder;
        var entity = order?.Entity;
        if (entity == null || entity.Pointer != player.Pointer)
        {
            Planning(entity == null ? "no-order-entity" : "order-owner-mismatch", player);
            return null;
        }
        Planning("ready", player);
        owner = player.Pointer;
        smoke = game.SmokeColliders;
        int obstacles = game.RayCastSightAttackMask.value | game.RayCastLayerMaskCover.value |
            game.RayCastMovementFloorAndWalls.value | game.RayCastSecurityCameraPlayerAndImpassibleMask.value |
            game.RayCastCharactersMask.value | game.RayCastBodiesMask.value;
        // The detector reads the mover's effects as well as the order flags.
        // Keep those inputs in the cache key independently of merc identity.
        var effect = entity.ActiveEffect;
        var move = new Move(room, order.MovementIsVisible,
            order.MovementIgnoresOverwatch, game.RayCastMovementFloorOnly.value,
            game.RayCastSightStealthMask.value, directPosture, obstacles, entity.IsUnitInvisible(),
            (effect?.Invisible ?? 0) != 0, effect?.HasSpecialCode(Constants.EffectSpecialCode.BioMimic) == true,
            effect?.HasSpecialCode(Constants.EffectSpecialCode.BioTheft) == true);
        var filter = order.NavMeshFindPathFilter;
        if (filter != null)
            move = move with { Agent = filter.agentTypeID, Areas = filter.areaMask };
        CollectSources(game, enemies, entity, move, order);
        return camera;
    }

    private static void CollectSources(GameManager game, EnemyList enemies, ICombatEntity entity,
        Move move, MoverOrder order)
    {
        int count = enemies.Count;
        for (int i = 0; i < count; i++)
        {
            var enemy = enemies[i];
            if (!enemy) continue;
            sources.Add(enemy.Pointer);
            if (!enemy.gameObject.activeInHierarchy) continue;
            Include(enemy, enemy.UnitSightCone, false, entity, move);
            var monitor = enemy.unitOverwatchMonitor;
            if (monitor != null && monitor.IsActive && monitor.gameTalentToken)
                Include(enemy, monitor.gameTalentToken.monitorAreaVisual, true, entity, move);
        }
        var devices = game.securityDevices;
        if (devices != null)
        {
            int total = devices.Count;
            for (int i = 0; i < total; ++i)
            {
                var device = devices[i];
                if (device == null) continue;
                sources.Add(device.Pointer);
                try { IncludeDevice(device, entity, move, order); }
                catch (Exception ex) { DeviceError(device.Pointer, ex); }
            }
        }
    }

    private readonly record struct Move(IntPtr Room, bool Visible, bool IgnoreWatch,
        int FloorMask, int SightMask, bool DirectPosture, int Obstacles, bool Invisible,
        bool InvisibleEffect, bool Disguise, bool BioTheft, int Agent = 0, int Areas = 0);

    private enum Kind { Sight, Overwatch, Camera, Motion }
    private readonly record struct View(Move Move, IntPtr Source, Kind Type,
        Point Origin, float YawRadians, float AngleDegrees, float Range, float Inner,
        float ObserverHeight = 0, float SightDistance = 0, float ObserverAngle = 0, float DetectDistance = 0,
        float RingWidth = 0, float EdgeWidth = 0, float SideAngle = 0)
    {
        internal bool Watch => Type == Kind.Overwatch;
    }

    private static void Include(AIController enemy, FloorConeLowCoverCheck cone, bool watch,
                                ICombatEntity player, Move move)
    {
        if (!cone) return;
        var type = watch ? Kind.Overwatch : Kind.Sight;
        bool show = (cone.IsActive || cone.IsHover) && cone.isActiveAndEnabled;
        if (!show && (player == null || !CanWarm(enemy.Pointer, type))) return;
        var floor = cone.floorCone;
        if (!floor) return;
        show = show && floor.gameObject.activeInHierarchy && floor.projectionArcsMaterial;
        if (!show && (!CanWarm(enemy.Pointer, type) || previews.ContainsKey(floor.Pointer))) return;

        // Start from the actual displayed sector, including the token's pose.
        // Never reduce its footprint to the character's available destinations.
        var transform = cone.transform;
        var pos = transform.position;
        var forward = transform.forward;
        var view = new View(move with { IgnoreWatch = watch && move.IgnoreWatch }, enemy.Pointer, type,
            new Point(pos.x, pos.y, pos.z), MathF.Atan2(forward.x, forward.z),
            cone.FieldOfView, cone.FieldOfViewDistance, MathF.Max(0, cone.shortRadius),
            EdgeWidth: cone.farEdgeThickness, SideAngle: cone.edgeThicknessAngle);
        IncludeFloor(floor, view, player, enemy, cone, null, default, show);
    }

    private readonly record struct Palette(Color Inner, Color Outer, Color Edge);

    private static void DeviceError(IntPtr source, Exception error)
    {
        if (deviceErrors.Count < 20 && deviceErrors.Add(source))
            Plugin.Log.LogWarning($"WarningCones could not read a security device. Keeping its original display. {error}");
    }

    private static void IncludeDevice(ISecurityComponent device, ICombatEntity player, Move move, MoverOrder order)
    {
        var type = device.DeviceType;
        if (type != SecurityDeviceType.Camera && type != SecurityDeviceType.MotionDetector) return;
        bool camera = type == SecurityDeviceType.Camera;
        var radar = camera ? device.TryCast<SecurityCamera>()?.RadarRangeHighlight : null;
        var scanner = camera ? null : device.TryCast<MotionScanner>()?.ScanerRangeHighlight;
        RangeHighlight highlight = camera ? radar : scanner;
        if (!highlight) return;
        var kind = camera ? Kind.Camera : Kind.Motion;
        bool show = highlight.gameObject.activeInHierarchy &&
            highlight.lastState == RangeHighlight.SecurityDeviceRangeState.ActiveRange;
        if (!show && (player == null || !CanWarm(device.Pointer, kind))) return;
        if (!device.IsActive || device.IsJammed || device.IsPlayerFriendly) return;

        FloorConeBase floor;
        Palette palette;
        Vector3 pos;
        float heading = 0, angle = 360, inner = 0, ringWidth = 0;
        float edgeWidth = 0, sideAngle = 0;
        if (camera)
        {
            var sector = radar.floorConeCameraCheck;
            var eye = device.GetEyeCameraTransform();
            if (!sector || !eye || !radar.settings) return;
            floor = sector.floorBase;
            pos = eye.position;
            var forward = eye.forward;
            heading = MathF.Atan2(forward.x, forward.z);
            angle = device.GetFieldOfView();
            inner = MathF.Max(0, sector.shortRadius);
            edgeWidth = sector.farEdgeThickness;
            sideAngle = sector.edgeThicknessAngle;
            var colors = radar.settings;
            palette = new Palette(colors.ActiveGradientInnerColor, colors.ActiveGradientOuterColor,
                colors.ActiveBoundaryColor);
        }
        else
        {
            if (!scanner.circleProjection || !scanner.settings) return;
            floor = scanner.circleProjection.floorBase;
            pos = device.GetDevicePosition();
            var colors = scanner.settings;
            if (order != null && move.Areas == 0) return;
            ringWidth = scanner.circleProjection.thickness;
            // Zero selects the filled mesh path. Leave an invalid ring to the projector.
            if (!float.IsFinite(ringWidth) || ringWidth <= 0) return;
            palette = new Palette(colors.ActiveGradientInnerColor, colors.ActiveGradientOuterColor, default);
        }
        if (!floor) return;
        show = show && floor.gameObject.activeInHierarchy && floor.projectionArcsMaterial;
        if (!show && (!CanWarm(device.Pointer, kind) || previews.ContainsKey(floor.Pointer))) return;
        var view = new View(move with { IgnoreWatch = false }, device.Pointer,
            kind, new Point(pos.x, pos.y, pos.z),
            heading, angle, device.GetSightDistance(), inner, RingWidth: ringWidth,
            EdgeWidth: edgeWidth, SideAngle: sideAngle);
        IncludeFloor(floor, view, player, null, null, device, palette, show);
    }

    private readonly record struct WarmRequest(FloorConeBase Floor, View View, ICombatEntity Player,
        AIController Enemy, FloorConeLowCoverCheck Cone, ISecurityComponent Device, Palette Colors);

    private static bool CanWarm(IntPtr source, Kind type) =>
        warmRoom != IntPtr.Zero && candidate == null && !attempted.Contains((source, type));

    private static void IncludeFloor(FloorConeBase floor, View view, ICombatEntity player,
        AIController enemy, FloorConeLowCoverCheck cone, ISecurityComponent device, Palette palette, bool show)
    {
        if (player == null)
        {
            if (show && previews.TryGetValue(floor.Pointer, out var cached) && !cached.Active &&
                cached.Hold(view, enemy))
            {
                cached.Active = true;
                visible.Add(cached);
            }
            return;
        }
        if (!show)
        {
            if (view.Range > view.Inner && view.AngleDegrees > 0 && view.Move.FloorMask != 0)
                candidate = new WarmRequest(floor, view, player, enemy, cone, device, palette);
            return;
        }
        if (candidate is WarmRequest request && request.Floor.Pointer == floor.Pointer) candidate = null;
        if (!previews.TryGetValue(floor.Pointer, out var preview))
        {
            // Promote an unfinished scan immediately. Select checks the actual
            // displayed pose and movement inputs before continuing its iterator.
            if (warming != null && warming.For(floor))
            {
                preview = warming;
                warming = null;
                preview.Background = false;
            }
            else
            {
                // A different projector can still show the same source.
                // Hand off only a completed mesh. Select validates it below.
                IntPtr old = IntPtr.Zero;
                foreach (var pair in previews)
                    if (pair.Value.Rebind(floor, view))
                    {
                        preview = pair.Value;
                        old = pair.Key;
                        break;
                    }
                if (preview != null) previews.Remove(old);
                else preview = new Preview(floor);
            }
            previews.Add(floor.Pointer, preview);
        }
        if (preview.Active) return;
        var profile = preview.ForNavigation(floor, view);
        if (profile != preview) previews[floor.Pointer] = preview = profile;
        preview.Select(view, player, enemy, cone, device, palette);
        preview.Active = true;
        visible.Add(preview);
        if (preview.Pending) pending.Add(preview);
    }

    // Unity physics and the game's private movement checks run on the game
    // thread. Prepare one hidden projector at a time, with a smaller budget
    // than a requested preview. Never invoke Show, Draw or Suppress here.
    private static void Warm(WarmRequest request)
    {
        long end = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 1500;
        var view = request.View;
        try
        {
            warming ??= new Preview(request.Floor) { Background = true };
            warming.Select(view, request.Player, request.Enemy, request.Cone, request.Device, request.Colors);
            int steps = 0;
            if (warming.Pending) warming.Advance(end, ref steps);
            if (warming.Pending) return;
            if (warming.Park(request.Player.Pointer, view.Move.Room, true))
            {
                warming.Background = false;
                previews.Add(request.Floor.Pointer, warming);
                warming = null;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"WarningCones skipped background {view.Type} preparation. {ex.Message}");
        }
        // A failed hidden scan must not monopolize the queue or delay an
        // explicit hover. Foreground requests never consult this set.
        attempted.Add((view.Source, view.Type));
        warming?.Release("background preparation ended");
        warming = null;
    }

    private sealed partial class Preview
    {
        internal bool Active, Background;
        private FloorConeBase floor;
        private FloorConeLowCoverCheck cone;
        private Palette palette;
        private ISecurityComponent device;
        private long playerId;
        private Action clearPath, clearWarnings;
        private View view;
        private IntPtr selectedPlayer;
        private long retryAt;
        private readonly Surroundings scene = new();
        private bool parked, precomputed, held;
        private Snapshot snapshot;
        private Palette uploadedColors;
        private List<Sample> painted;
        private int meshTriangles;
        private ICombatEntity observer, target;
        private Vector3 observerPosition;
        private bool verifiedFull, verifiedHalf;
        private int detectorCalls, postureCalls, floorCalls;
        private long workTicks, elapsedTicks;
        private IEnumerator<int> sweep;
        private AIDetectorCheck check;
        private AIDetectorCheck lowCamera;
        private MoverOrder lowOrder;
        private Action clearLowWarnings;
        private Vector3? cameraEye;
        private AIDetectorCheck.EnemyDetectorState state;
        private Mesh mesh;
        private int[] triangleIndices;
        private MeshFilter filter;
        private Material boundInk;
        private bool ready, suppressed, reused;
        internal bool Showing => suppressed;
        private long queuedAt;
        internal bool Pending => sweep != null;
        internal (bool Refresh, long QueuedAt) Priority => (ready, queuedAt);
        private int tested, positives, columns;
        private AIController source;
        private const int FloorCapacity = 32;
        private readonly Il2CppStructArray<RaycastHit> hits = new(FloorCapacity);
        private readonly float[] heights = new float[FloorCapacity];
        private enum FloorKind : byte { Ordinary, Stair, Drone, Damaged, Bridge, BrokenEnd, Pit }
        private readonly Dictionary<int, FloorKind> floorKinds = new();
        private readonly List<Bounds> deckBounds = new();
        private readonly List<Bounds> brokenEnds = new();
        private readonly List<(Vector3 Point, bool Reachable)> pitChecks = new();
        private Vector3? walkStart;
        private bool skipPitCheck;
        private NavMeshPath pitPath;
        private NavMeshQueryFilter pitFilter;
        private int disconnected;
        private bool navigation;
        private int unsupported, steep, hiddenRays;
        private int stairColumns, underStairs;

        internal Preview(FloorConeBase floor) => this.floor = floor;
        internal bool For(FloorConeBase projector) => floor.Pointer == projector.Pointer;

        // One dormant navigation profile per projector. Never run a parked
        // detector or let both renderers own the same native material.
        private Preview alternate;
        private bool SameSector(View next) => view.Source == next.Source &&
            view.Type == next.Type && view.Move.Room == next.Move.Room;
        private bool SameFilter(Move next) => view.Move.Agent == next.Agent && view.Move.Areas == next.Areas;

        internal Preview ForNavigation(FloorConeBase projector, View next)
        {
            if (!SameSector(next))
            {
                alternate?.Release();
                alternate = null;
                return this;
            }
            if (SameFilter(next.Move)) return this;
            bool reuse = alternate != null && alternate.SameFilter(next.Move);
            Trace("navigation", $"agent={view.Move.Agent}->{next.Move.Agent} areas={view.Move.Areas}->{next.Move.Areas} cached={reuse}");
            var other = alternate;
            alternate = null;
            if (!reuse) other?.Release();
            var selected = reuse ? other : new Preview(projector);
            selected.floor = projector;
            // Select treats a parked return as a mandatory pose, input and
            // surroundings check before allowing the first draw.
            if (ready && !Pending && scene.Known && snapshot != null)
            {
                Restore(keepMesh: true);
                parked = true;
                held = false;
                display = null;
                selected.alternate = this;
            }
            else Release("navigation profile changed");
            return selected;
        }

        internal bool Rebind(FloorConeBase projector, View next)
        {
            if (Active || !ready || !scene.Known || sweep != null || view.Move.Room != next.Move.Room ||
                view.Source != next.Source || view.Type != next.Type) return false;
            Trace("rebind", $"nextFloor={projector.Pointer:X}");
            Restore(keepMesh: true);
            parked = true;
            floor = projector;
            return true;
        }

        private GameObject surface;
        private float appliedScale;
        private Vector3 appliedOffset;
        private MeshRenderer renderer;
        private bool reportedVisible, reportedFallback;
        private int waiting;
        private string display;

        private void DisplayState(string next)
        {
            if (next == display) return;
            display = next;
            Trace("display", $"mode={next} waitingUpdates={waiting}");
        }

        internal void Suppress()
        {
            if (!ready || !(Active || suppressed) || !renderer || !renderer.enabled ||
                !renderer.isVisible || renderer.forceRenderingOff || !ink || !mesh) return;
            floor.projectionArcsMaterial.SetInt(floor.arcsCount, 0);
            suppressed = true;
        }

        private void Restore(bool keepMesh = false)
        {
            if (!keepMesh) ready = false;
            if (renderer && renderer.enabled) renderer.enabled = false;
            boundInk = null;
            RestoreOriginal();
        }

        private void RestoreOriginal()
        {
            if (suppressed && floor && floor.projectionArcsMaterial)
                floor.projectionArcsMaterial.SetInt(floor.arcsCount, floor.arcCount);
            suppressed = false;
        }

        // Only continue an already displayed mesh in this room. Never
        // start a detector with the previous merc's order during a handoff.
        internal bool Hold(View next, AIController enemy)
        {
            if (parked || !ready || !scene.Known || Pending ||
                next.Move.Room != view.Move.Room || next.Source != view.Source || next.Type != view.Type) return false;
            if (enemy && Misaligned(ref next, enemy)) return false;
            string change = Changes(next, view.Move);
            if (change != null)
            {
                Trace("end-hold", $"reason={change}");
                return false;
            }
            if (!held) Trace("hold", "scanStarted=false");
            held = true;
            return true;
        }

        internal bool Park(IntPtr owner, IntPtr room, bool planning)
        {
            string drop = snapshot == null && alternate == null ? "no completed snapshot" :
                !floor && !scene.Known ? "missing projector and unknown scene" :
                room != view.Move.Room ? $"room changed {view.Move.Room:X}->{room:X}" :
                planning && !sources.Contains(view.Source) ? "source absent from room lists" : null;
            // An incomplete physics query cannot establish continuity across
            // turns. A verified mesh can stay with its projector in this room.
            if (drop == null && (!scene.Known || room == IntPtr.Zero) &&
                (owner == IntPtr.Zero || owner != selectedPlayer))
            {
                if (alternate == null || room == IntPtr.Zero)
                    drop = $"owner changed or missing, room={room:X} scene={scene.Unknown}";
                else
                {
                    // Keep the other verified profile without trusting this one.
                    ready = false;
                    snapshot = null;
                    retryAt = 0;
                }
            }
            if (drop != null)
            {
                Trace("evict", $"reason={drop} pending={Pending} nextOwner={owner:X}");
                return false;
            }
            if (!parked)
            {
                if (!baseline)
                {
                    Trace("park", $"planning={planning} sceneKnown={scene.Known} pending={Pending}");
                    display = null;
                }
                Restore(keepMesh: true);
            }
            parked = true;
            held = false;
            if (sweep != null)
            {
                CancelSweep();
                if (snapshot == null) retryAt = 0;
            }
            if ((!planning || Background) && !scene.Known)
            {
                ready = false;
                retryAt = 0;
            }
            return true;
        }

        private void CancelSweep()
        {
            sweep?.Dispose();
            sweep = null;
            check = null;
            if (lowOrder != null) lowOrder.MoveMode = Constants.MovementMode.Run;
            lowOrder = null;
            lowCamera = null;
            clearLowWarnings = null;
            state = null;
            clearPath = clearWarnings = null;
            observer = target = null;
        }

        internal void Release(string reason = null)
        {
            alternate?.Release();
            alternate = null;
            if (reason != null) Trace("release", $"reason={reason} pending={Pending}");
            Restore();
            CancelSweep();
            if (surface) UObject.Destroy(surface);
            if (mesh) UObject.Destroy(mesh);
        }

        private bool Misaligned(ref View next, AIController enemy)
        {
            // If the detector is aimed elsewhere, using only the overlap
            // would trim a side or reduce the entire sector to a sliver.
            var basis = enemy.transform;
            var position = basis.position;
            observerPosition = position;
            var forward = basis.forward;
            float heading = MathF.Atan2(forward.x, forward.z);
            float delta = MathF.Abs(MathF.IEEERemainder(next.YawRadians - heading, 2 * MathF.PI));
            float angle = next.Watch ? enemy.GetOverwatchAngle() : enemy.FieldOfView;
            next = next with { ObserverHeight = position.y, ObserverAngle = angle,
                SightDistance = next.Watch ? enemy.GetOverwatchMaxRange() : enemy.SightDistance,
                DetectDistance = next.Watch ? 0 : enemy.DetectDistance };
            return MathF.Abs(position.x - next.Origin.X) > .05f ||
                MathF.Abs(position.z - next.Origin.Z) > .05f ||
                (angle < 360 && delta + (next.AngleDegrees - angle) * (MathF.PI / 360) > .001f);
        }

        internal void Select(View next, ICombatEntity player, AIController enemy,
            FloorConeLowCoverCheck sector, ISecurityComponent security, Palette colors)
        {
            source = enemy;
            cone = sector;
            device = security;
            palette = colors;
            var previous = selectedPlayer;
            bool switched = previous != player.Pointer;
            selectedPlayer = player.Pointer;
            bool returning = parked || held || switched;
            parked = held = false;
            if (enemy && Misaligned(ref next, enemy))
            {
                if (ready || Pending)
                    Trace("invalidate", $"reason=misaligned observer={observerPosition} next={next}");
                CancelSweep();
                retryAt = 0;
                view = next;
                ResetCounts();
                Retain("detector and display misaligned");
                return;
            }
            // Per-merc visibility and immunity flags do not change an empty
            // sector. Keep the real inputs for the first scan after entry.
            var inputs = next.Move;
            if (ready && scene.Empty)
                inputs = inputs with { Visible = view.Move.Visible, IgnoreWatch = view.Move.IgnoreWatch,
                    Invisible = view.Move.Invisible, InvisibleEffect = view.Move.InvisibleEffect,
                    Disguise = view.Move.Disguise, BioTheft = view.Move.BioTheft };
            // Compare jitter with the original pose so movement cannot accumulate.
            string reason = view.Source == IntPtr.Zero ? "cold" : Changes(next, inputs);
            // Completed meshes can cross a delay. An unfinished detector
            // still holds its original entity and must never change owners.
            if (reason == null && (!switched || (ready && scene.Known && sweep == null)))
            {
                if (sweep != null)
                {
                    if (ready && scene.Known && visible.Count == inspectIndex &&
                        !scene.Matches(view, enemy, player, out _)) Restore();
                    return;
                }
                if (ready && scene.Known)
                {
                    if (!returning && visible.Count != inspectIndex) return;
                    if (scene.Matches(view, enemy, player, out reason))
                    {
                        bool repaint = Colors() != uploadedColors;
                        if (repaint && mesh) Paint();
                        if ((returning && !comparisonChanged) || repaint)
                            Trace("hit", $"previousOwner={previous:X} empty={scene.Empty} repaint={repaint} scanStarted=false");
                        if (precomputed)
                        {
                            Report("precomputed mesh reused", meshTriangles);
                            precomputed = false;
                        }
                        return;
                    }
                    reason = reason.TrimStart();
                    Restore();
                }
                else if (Environment.TickCount64 < retryAt) return;
                else reason = retryReason ?? $"unknown scene: {scene.Unknown}";
            }
            else
            {
                reason ??= $"owner changed with pending={Pending} ready={ready} sceneKnown={scene.Known} {scene.Unknown}";
                // A continuously rotating emitter would otherwise restart on
                // every frame, starving every hidden cone later in the list.
                if (Background && sweep != null && !switched)
                {
                    Trace("cancel", $"reason={reason}");
                    CancelSweep();
                    return;
                }
                // Invisibility changes can require a fresh check in an occupied
                // sector. Keep a verified mesh until the comparison disagrees.
                bool retain = ready && !Pending && scene.Known && snapshot != null &&
                    Changes(next, inputs with { Invisible = view.Move.Invisible,
                        InvisibleEffect = view.Move.InvisibleEffect, Visible = view.Move.Visible }) == null &&
                    (inputs.Visible || inputs.Invisible || inputs.InvisibleEffect) &&
                    scene.Matches(view, enemy, player, out _);
                if (!retain)
                {
                    Restore();
                    snapshot = null;
                }
                else Trace("retain", $"reason={reason}");
            }
            if (Pending) Trace("cancel", $"reason={reason} completedCalls={detectorCalls}");
            if (next.Source != view.Source) label = null;
            view = next;
            CancelSweep();
            ResetCounts();
            retryReason = null;
            retryAt = 0;
            if (view.Move.FloorMask == 0 || view.Range <= 0 || view.AngleDegrees <= 0)
            {
                retryAt = Environment.TickCount64 + 900;
                Retain("missing floor mask or sector");
                return;
            }

            queuedAt = Stopwatch.GetTimestamp();
            long priorScan = scan;
            scan = ++nextScan;
            display = null;
            Trace("queue", $"previousScan={priorScan} previousOwner={previous:X} " +
                $"mode={(snapshot == null ? "build" : "recheck")} reason={reason}");
            sweep = Build(player).GetEnumerator();
        }

        private void ResetCounts()
        {
            precomputed = false;
            floorKinds.Clear();
            deckBounds.Clear();
            brokenEnds.Clear();
            pitChecks.Clear();
            walkStart = null;
            skipPitCheck = false;
            disconnected = 0;
            unsupported = steep = hiddenRays = 0;
            stairColumns = underStairs = 0;
            tested = positives = columns = detectorCalls = postureCalls = floorCalls = 0;
            verifiedFull = verifiedHalf = false;
            workTicks = 0;
        }

        private MoverOrder ScratchOrder(ICombatEntity player) => new()
        {
            // Both sight colors use the standing preview. For devices
            // preserve the running envelope regardless of selected stance.
            Entity = player, MoveMode = device == null ? Constants.MovementMode.Walk : Constants.MovementMode.Run,
            MovementIsVisible = view.Move.Visible || view.Move.Invisible || view.Move.InvisibleEffect,
            MovementIsAudible = false,
            MovementIgnoresOverwatch = view.Move.IgnoreWatch
        };

        // AIDetectorCheck derives visibleMoveMode from the order AND the
        // mover's effect. Only normalize our private map probes. Path warnings
        // must still respect the real mover's invisibility.
        private AIDetectorCheck MapDetector(MoverOrder order)
        {
            var detector = new AIDetectorCheck(order, order.ProcessedPath);
            if (view.Move.Invisible || view.Move.InvisibleEffect) detector.visibleMoveMode = true;
            return detector;
        }

        // Prepare the private order only when the queue reaches this cone.
        // A highlight-all request shouldn't allocate every detector in one frame.
        private bool Prepare(ICombatEntity player)
        {
            var order = ScratchOrder(player);
            check = MapDetector(order);
            if (device != null) return PrepareDevice(player, order);
            // Resolve the interop list wrappers once per sweep.
            clearPath = check.cachedDeltaPath.Clear;
            clearWarnings = order.EnemyWarnings.Clear;
            var one = new EnemyList();
            one.Add(source);
            check.PrepareEnemyList(player, one);
            var id = source.GetEntityId();
            if (check.enemyList.Count != 1 || !check.enemyStates.ContainsKey(id))
            {
                Retain($"enemy setup count={check.enemyList.Count} hasState={check.enemyStates.ContainsKey(id)}");
                return false;
            }
            state = check.enemyStates[id];
            state.VisualDetected = state.OverwatchDetected = false;
            if (view.Watch ? !state.AllowOverwatch || check.ignoreOverwatchMode : !check.visibleMoveMode)
            {
                Retain($"movement check unavailable allowWatch={state.AllowOverwatch} ignoreWatch={check.ignoreOverwatchMode}");
                return false;
            }
            check.crouchMoveMode = false;
            if (view.Watch) check.visibleMoveMode = false;
            else check.ignoreOverwatchMode = true;
            if (view.Type == Kind.Sight && view.Move.DirectPosture)
            {
                observer = source.TryCast<ICombatEntity>();
                target = player;
            }
            return true;
        }

        private bool PrepareDevice(ICombatEntity player, MoverOrder order)
        {
            var one = new DeviceList();
            one.Add(device);
            playerId = player.GetEntityId();
            bool camera = view.Type == Kind.Camera;
            if (camera) check.PrepareCameraList(one, playerId);
            else check.PrepareDetectorList(one, playerId);
            var devices = camera ? check.cameraDevices : check.detectorDevices;
            var states = camera ? check.cameraStates : check.detectorStates;
            long id = device.GetSecurityDeviceId();
            if (!check.visibleMoveMode || devices.Count != 1 || !states.ContainsKey(id))
            {
                Retain($"device check unavailable count={devices.Count} hasState={states.ContainsKey(id)}");
                return false;
            }
            state = states[id];
            state.VisualDetected = false;
            if (camera)
            {
                // Keep both detectors in their original running configuration.
                // Only the low ray reads a different target offset from MoveMode.
                lowOrder = ScratchOrder(player);
                lowCamera = MapDetector(lowOrder);
                lowOrder.MoveMode = Constants.MovementMode.Crouch;
                clearLowWarnings = lowOrder.SecurityDeviceWarnings.Clear;
            }
            clearWarnings = order.SecurityDeviceWarnings.Clear;
            return true;
        }

        private void Retain(string reason)
        {
            if (Pending || ready || retryReason != reason)
                Trace("fallback", $"visible={view.Move.Visible} invisible={view.Move.Invisible} " +
                    $"effect={view.Move.InvisibleEffect} detectorVisible={check?.visibleMoveMode} reason={reason}");
            retryReason = reason;
            snapshot = null;
            Restore();
            Report("retained original: " + reason, 0);
        }

        private void Report(string result, int triangles)
        {
            if (Background) return;
            float heading = view.YawRadians * (180 / MathF.PI);
            if (reports.Count >= 80 ||
                !reports.Add((view.Source, view.Type, MathF.Round(heading), view.AngleDegrees, result))) return;
            string name;
            try { name = device == null ? source.UnitDisplayName() : device.GetDeviceName(); }
            catch (Exception) { name = "(name unavailable)"; }
            string timing = triangles == 0 ? "" :
                $", scan work {1000.0 * workTicks / Stopwatch.Frequency:F2} ms, " +
                $"elapsed {1000.0 * elapsedTicks / Stopwatch.Frequency:F2} ms";
            Plugin.Log.LogInfo($"WarningCones {view.Type} {result}. " +
                $"Source {name}, origin {view.Origin}, heading {heading:F2} degrees, " +
                $"angle {view.AngleDegrees}, range {view.Range}, arcs {floor.arcCount}, " +
                $"floor columns {columns}, tested {tested}, positive {positives}, triangles {triangles}, " +
                $"floor casts {floorCalls}, detector calls {detectorCalls}, direct posture checks {postureCalls}{timing}.");
        }

        private Vector3 highOffset, lowOffset;

        // Only reconsider negative samples, and only if every hit in the
        // requested mask belongs to an unseen enemy. Never change a collider,
        // a shared layer mask, or the player's real movement detector.
        private bool OnlyUnseen(Vector3 origin, Vector3 point, bool low, int mask)
        {
            if (scene.UnseenMask == 0 || !scene.NearUnseen(origin, point)) return false;
            var offset = low ? lowOffset : highOffset;
            float x = point.x + offset.x - origin.x, y = point.y + offset.y - origin.y,
                z = point.z + offset.z - origin.z;
            float length = MathF.Sqrt(x*x + y*y + z*z);
            if (length < .001f) return false;
            var direction = new Vector3(x / length, y / length, z / length);
            int n = Physics.RaycastNonAlloc(origin, direction, hits, length, mask);
            if (n == 0 || n == hits.Length) return false;
            for (int i = 0; i < n; ++i)
                if (!scene.IsUnseen(hits[i].collider)) return false;
            ++hiddenRays;
            return true;
        }

        private bool BehindSleeper(Vector3 point, bool low)
        {
            if (scene.UnseenMask == 0) return false;
            var eye = new Vector3(observerPosition.x + highOffset.x, observerPosition.y + highOffset.y,
                observerPosition.z + highOffset.z);
            if (!OnlyUnseen(eye, point, low, scene.UnseenMask)) return false;
            // Preserve CheckEnemiesForPoint's smoke gate, then let the native
            // processor decide range, angle, cover and the requested posture.
            var actor = source.TryCast<ICombatEntity>();
            if (RulesUtil.IsSmokeBlockSight(actor, target, source.RootPosition, point) &&
                (state.InSmokeArea || target.TryCast<PlayerController>().IsUnitInSmokeArea(point))) return false;
            var mask = RulesUtil.ApplySmokeRulesToMask(actor, target, (LayerMask)view.Move.SightMask,
                observerPosition, point);
            mask = (LayerMask)(mask.value & ~scene.UnseenMask);
            clearWarnings();
            ++detectorCalls;
            if (view.Watch) check.ProcessEnemyOverwatchDetect(point, observerPosition, source, state, mask);
            else check.ProcessEnemyVisualDetect(point, observerPosition, source, state, mask);
            bool detected = view.Watch ? state.OverwatchDetected : state.VisualDetected;
            if (detected) state.VisualDetected = state.OverwatchDetected = false;
            return detected;
        }

        private bool BehindCameraSleeper(Vector3 point, bool low)
        {
            if (scene.UnseenMask == 0) return false;
            var eye = cameraEye ??= device.GetEyeCameraTransform().position;
            // ProcessCameraVisualDetect uses the full stealth mask. Require
            // a clear ray through all other layers, including terrain.
            if (!OnlyUnseen(eye, point, low, view.Move.SightMask)) return false;
            if (low) return true; // Standing already passed the camera gates.
            if (check.disguiseMoveMode || smoke == null || smoke.PointInSmokeArea(point, -1L, false) ||
                Distance(eye, point) >= device.GetSightDistance()) return false;
            var p = new Vector2(point.x, point.z);
            return RPG.Util.GeometryUtil.IsPointOnHalfPlane(state.CachedPosition2d, state.CachedLeftFieldOfView2d, p) &&
                RPG.Util.GeometryUtil.IsPointOnHalfPlane(state.CachedPosition2d, state.CachedRightFieldOfView2d, p);
        }

        private bool Warns(Vector3 point)
        {
            ++detectorCalls;
            clearWarnings();
            if (view.Type == Kind.Motion) check.CheckDeviceDetectorsForPoint(point);
            else
            {
                clearPath();
                check.CheckEnemiesForPoint(point);
            }
            if (view.Watch)
            {
                if (!state.OverwatchDetected) return BehindSleeper(point, false);
                state.OverwatchDetected = false;
            }
            else
            {
                if (!state.VisualDetected) return view.Type == Kind.Sight && scene.UnseenMask != 0 &&
                    BehindSleeper(point, check.crouchMoveMode);
                state.VisualDetected = false;
            }
            return true;
        }

        private Zone CameraWarning(Vector3 point)
        {
            ++detectorCalls;
            check.CheckCamerasForPoint(playerId, point);
            if (!state.VisualDetected && !BehindCameraSleeper(point, false)) return Zone.Clear;
            ++positives;
            state.VisualDetected = false;
            clearWarnings();

            // The same point just passed the smoke, device and player gates.
            // Reuse that camera and state for the native low test immediately,
            // without repeating the list walk or toggling posture per point.
            cameraEye ??= device.GetEyeCameraTransform().position;
            ++detectorCalls;
            lowCamera.ProcessCameraVisualDetect(point, cameraEye.Value, device, state);
            if (!state.VisualDetected && !BehindCameraSleeper(point, true)) return Zone.Half;
            state.VisualDetected = false;
            clearLowWarnings();
            return Zone.Full;
        }

        private Sample Classify(Point p)
        {
            // Blocked floor is never evidence of a warning.
            if (p.ProjectionOnly) return new Sample(p, Zone.Clear);
            tested++;
            var pos = new Vector3(p.X, p.Y, p.Z);
            if (view.Type == Kind.Camera) return new Sample(p, CameraWarning(pos));
            if (!Warns(pos)) return new Sample(p, Zone.Clear);
            ++positives;
            // Posture can only recolor a point inside the warning envelope.
            if (view.Type == Kind.Sight)
                return new Sample(p, CrouchVisible(pos) ? Zone.Full : Zone.Half);
            return new Sample(p, Zone.Full);
        }

        private bool FullCrouchCheck(Vector3 point)
        {
            check.crouchMoveMode = true;
            try { return Warns(point); }
            finally { check.crouchMoveMode = false; }
        }

        private sealed class RetryPosture : Exception
        {
            internal RetryPosture(string reason) : base(reason) { }
        }

        private bool CrouchVisible(Vector3 point)
        {
            if (observer == null) return FullCrouchCheck(point);
            // In build 27737424, after a standing hit the only posture input
            // in ProcessEnemyVisualDetect is the low-cover ray. Preserve the
            // point-specific smoke mask from CheckEnemiesForPoint.
            bool low;
            try
            {
                var mask = RulesUtil.ApplySmokeRulesToMask(observer, target,
                    (LayerMask)view.Move.SightMask, observerPosition, point);
                ++postureCalls;
                low = RulesUtil.RaycastSightLineForLowCoverSimulation(observerPosition, point,
                    true, view.SightDistance, mask, false, -1L);
                if (!low && scene.UnseenMask != 0 && scene.NearUnseen(observerPosition, point))
                {
                    check.crouchMoveMode = true;
                    try { low = BehindSleeper(point, true); }
                    finally { check.crouchMoveMode = false; }
                }
            }
            catch (Exception ex) { throw new RetryPosture(ex.Message); }
            // Verify the first of each color and periodic samples on every
            // sweep. A mismatch discards the entire candidate before upload.
            if (!(low ? verifiedFull : verifiedHalf) || (postureCalls & 127) == 0)
            {
                if (low != FullCrouchCheck(point)) throw new RetryPosture("posture checks disagreed");
                if (low) verifiedFull = true;
                else verifiedHalf = true;
            }
            return low;
        }

        // The tread boxes can be named simply "Colliders". Identify the
        // staircase in their parent chain, once per collider per sweep.
        private FloorKind Identify(RaycastHit hit)
        {
            // Use the ID already in the hit. Resolving collider goes through
            // Unity's object lookup, even for the same tread on adjacent rays.
            int id = hit.m_Collider.m_Data;
            if (floorKinds.TryGetValue(id, out var known)) return known;
            var collider = hit.collider;
            if (!collider) return FloorKind.Ordinary;
            var node = collider.transform;
            var kind = FloorKind.Ordinary;
            bool brokenEnd = false;
            for (int i = 0; i < 4 && node; ++i, node = node.parent)
            {
                string name = node.name;
                if (name == null) continue;
                if (name.StartsWith("Stairs", StringComparison.OrdinalIgnoreCase))
                    return floorKinds[id] = FloorKind.Stair;
                if (name.StartsWith("Cavern Drone Floor", StringComparison.OrdinalIgnoreCase))
                    return floorKinds[id] = FloorKind.Drone;
                if (name.StartsWith("Floor Gray ", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("Sunken Crate ", StringComparison.OrdinalIgnoreCase))
                    kind = FloorKind.Pit;
                if (name.Contains("Floor Destroyed A", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Floor Destroyed C", StringComparison.OrdinalIgnoreCase))
                    brokenEnd = true;
                // The adjacent grates have generic names. Their shared
                // platform parent distinguishes them from isolated debris.
                if (name.Contains("Platform Destroyed", StringComparison.OrdinalIgnoreCase) &&
                    name.Contains("w Bridge", StringComparison.OrdinalIgnoreCase))
                    kind = brokenEnd ? FloorKind.BrokenEnd : FloorKind.Bridge;
                else if (kind == FloorKind.Ordinary && (
                    name.Contains("Floor Plate", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Floor Hole", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Floor Destroyed", StringComparison.OrdinalIgnoreCase)))
                    kind = FloorKind.Damaged;
            }
            if (navigation && kind == FloorKind.Bridge) deckBounds.Add(collider.bounds);
            if (navigation && kind == FloorKind.BrokenEnd) brokenEnds.Add(collider.bounds);
            return floorKinds[id] = kind;
        }

        // Sunken debris can have its own navigation polygons. A nearby
        // polygon by itself doesn't establish a route from the playable deck.
        // Reuse a route result only along an unobstructed navigation segment.
        private bool ReachableBelow(Vector3 point)
        {
            // Check only deep returns, allowing for a wall camera's mount.
            // Choose a local reference once, independent of the active merc.
            float radius = view.Type == Kind.Camera ? 2 * StairHeight : StairHeight;
            if (skipPitCheck || view.Origin.Y - point.y <= radius) return true;
            try
            {
                if (!walkStart.HasValue)
                {
                    var origin = new Vector3(view.Origin.X, view.Origin.Y, view.Origin.Z);
                    if (!NavMesh.SamplePositionFilter(origin, out var start, radius, view.Move.Agent, view.Move.Areas))
                    {
                        skipPitCheck = true;
                        Trace("pit-check", "unavailable=no-local-path");
                        return true;
                    }
                    walkStart = start.m_Position;
                }
                if (walkStart.Value.y - point.y <= StairHeight) return true;
                foreach (var (other, reachable) in pitChecks)
                {
                    if (MathF.Abs(other.y - point.y) > .8f) continue;
                    if (!NavMesh.RaycastFilter(other, point, out _, view.Move.Agent, view.Move.Areas))
                        return reachable;
                }
                pitPath ??= new NavMeshPath();
                pitFilter ??= new NavMeshQueryFilter();
                pitFilter.agentTypeID = view.Move.Agent;
                pitFilter.areaMask = view.Move.Areas;
                bool complete = NavMesh.CalculatePath(walkStart.Value, point, pitFilter, pitPath) &&
                    pitPath.status == NavMeshPathStatus.PathComplete;
                pitChecks.Add((point, complete));
                return complete;
            }
            catch (Exception ex)
            {
                skipPitCheck = true;
                Trace("pit-check", $"unavailable={ex.Message}");
                return true;
            }
        }

        // The floor layer also contains full square drone helpers under
        // half-grates, the sides of tilted plates and inaccessible pit beds.
        // A nearby path can support an edge. Keep the original horizontal
        // coordinates and never borrow a warning from the snapped point.
        private bool Supported(Point p, float up, FloorKind kind, out float height)
        {
            height = p.Y;
            if (kind == FloorKind.Stair) return true;
            if (up > 0 && up < .68f) { ++steep; return false; }
            if (view.Type == Kind.Motion || !navigation) return true;
            if (kind == FloorKind.Drone) return PathSurface(p, .22f) != null;
            // Anchor the test to the projector. Cached geometry must not
            // depend on which merc first hovered over the cone.
            if (up <= 0 || (up > .999f && kind is FloorKind.Ordinary or FloorKind.Pit &&
                MathF.Abs(p.Y - view.Origin.Y) <= (device == null ? .45f : StairHeight))) return true;
            // On damaged walkways a raised plate can carry the path above
            // the tilted grate beside it. Allow that rise even where the path
            // is inset from the lip. The search radius includes both offsets.
            bool deck = kind is FloorKind.Bridge or FloorKind.BrokenEnd;
            if (!NavMesh.SamplePositionFilter(new Vector3(p.X, p.Y, p.Z), out var hit,
                deck ? .76f : .6f, view.Move.Agent, view.Move.Areas)) return false;
            var q = hit.m_Position;
            float dx = q.x - p.X, dz = q.z - p.Z, rise = q.y - p.Y;
            // The rectangular boxes at a torn end overhang the curved path.
            // Keep only a narrow margin there. Straight bridge sides still
            // need the full inset allowance to reach their railings.
            float margin = kind == FloorKind.BrokenEnd ? .06f : .55f;
            if (dx*dx + dz*dz > margin*margin || rise < -.32f || rise > (deck ? .52f : .32f)) return false;
            if (kind == FloorKind.Pit && !ReachableBelow(q)) { ++disconnected; return false; }
            // A bent deck can consist of several collision boxes whose tops
            // alternate above and below the continuous walking surface.
            // Use its height only on that deck, never across a floor hole.
            if (deck || kind == FloorKind.Damaged) height = q.y;
            return true;
        }

        // A hairline joint between tilted grates can stop a binary edge
        // search several tenths of a metre early. Only retry empty rays by
        // a known deck. Require two different, level-matched pieces flanking
        // the query, then check support and detection at the original X/Z.
        private bool DeckSeam(Point p, float above, float distance)
        {
            const float offset = .015f;
            bool Side(float x, float z, out RaycastHit hit)
            {
                ++floorCalls;
                int count = Physics.RaycastNonAlloc(new Vector3(p.X + x, p.Y + above, p.Z + z),
                    Vector3.down, hits, distance, view.Move.FloorMask);
                hit = default;
                if (count != 1) return false;
                hit = hits[0];
                return hit.m_Normal.y > .96f && Identify(hit) == FloorKind.Bridge;
            }
            bool Across(float x, float z)
            {
                if (!Side(x, z, out var a) || !Side(-x, -z, out var b) ||
                    a.m_Collider.m_Data == b.m_Collider.m_Data ||
                    MathF.Abs(a.m_Point.y - b.m_Point.y) > .06f) return false;
                var mid = p with { Y = (a.m_Point.y + b.m_Point.y) * .5f };
                return Supported(mid, 1, FloorKind.Bridge, out heights[0]);
            }
            foreach (var bounds in deckBounds)
            {
                var c = bounds.m_Center;
                var e = bounds.m_Extents;
                if (MathF.Abs(c.x - p.X) <= e.x + offset && MathF.Abs(c.z - p.Z) <= e.z + offset)
                    return Across(offset, 0) || Across(0, offset);
            }
            return false;
        }

        private const float StairHeight = 2.6f;
        private int Floors(Point p, float extent, out bool stair, bool refine = false)
        {
            ++floorCalls;
            stair = false;
            // A short boundary probe must still see the overhead tread,
            // otherwise refinement grows a fringe back under the stairs.
            float above = refine && stairColumns > 0 ? extent + StairHeight : extent;
            int count = Physics.RaycastNonAlloc(new Vector3(p.X, p.Y + above, p.Z),
                Vector3.down, hits, extent + above, view.Move.FloorMask);
            if (count == hits.Length) return count;
            if (count == 0) return deckBounds.Count > 0 && DeckSeam(p, above, extent + above) ? 1 : 0;
            // The hit structs already contain world positions. Their property
            // getters would invoke IL2CPP again for every floor and nav sample.
            Span<FloorKind> kinds = stackalloc FloorKind[count];
            int valid = 0;
            for (int i = 0; i < count; ++i)
            {
                var hit = hits[i];
                var kind = Identify(hit);
                if (!Supported(p with { Y = hit.m_Point.y }, hit.m_Normal.y, kind, out float y))
                {
                    ++unsupported;
                    continue;
                }
                kinds[valid] = kind;
                heights[valid++] = y;
            }
            count = valid;
            if (count < 2 || view.Type == Kind.Motion || view.Move.Areas == 0) return count;

            // Preserve the hit/height pairing until every overlap has
            // been checked. Physics can return any order of slabs and treads.
            Span<bool> remove = stackalloc bool[count];
            for (int i = 0; i < count; ++i)
            {
                float y = heights[i];
                bool covered = false;
                for (int j = 0; j < count; ++j)
                {
                    float rise = heights[j] - y;
                    if (rise < .15f || rise > StairHeight || kinds[j] != FloorKind.Stair) continue;
                    stair = covered = true;
                    break;
                }
                // A sideways snap or a match on the tread above isn't a
                // walkable lower floor. Use less than one riser of tolerance.
                remove[i] = covered && kinds[i] != FloorKind.Stair && PathSurface(p with { Y = y }, .22f) == null;
            }
            if (!stair) return count;
            int kept = 0;
            for (int i = 0; i < count; ++i)
                if (!remove[i]) heights[kept++] = heights[i];
            underStairs += count - kept;
            return kept;
        }

        private Point? PathSurface(Point p, float tolerance)
        {
            if (!NavMesh.SamplePositionFilter(new Vector3(p.X, p.Y, p.Z), out var hit,
                tolerance, view.Move.Agent, view.Move.Areas)) return null;
            var q = hit.m_Position;
            float dx = q.x - p.X, dz = q.z - p.Z;
            if (dx * dx + dz * dz > .002f * .002f || MathF.Abs(q.y - p.Y) > tolerance) return null;
            return new Point(p.X, q.y, p.Z);
        }

        private sealed class FloorOverflow : Exception { }

        // Keep the physical floor as a possible gap when navigation
        // snaps sideways. Never borrow the warning at the snapped point.
        private Point Surface(Point p)
        {
            if (view.Type != Kind.Motion) return p;
            return PathSurface(p, .5f) ?? p with { ProjectionOnly = true };
        }

        private Point? FindFloor(Point p)
        {
            int count = Floors(p, .65f, out _, refine: true);
            if (count == hits.Length) throw new FloorOverflow();
            float closest = float.PositiveInfinity;
            Point? best = null;
            for (int i = 0; i < count; ++i)
            {
                var floor = Surface(p with { Y = heights[i] });
                if (floor.ProjectionOnly && !p.ProjectionOnly) continue;
                float distance = MathF.Abs(floor.Y - p.Y);
                if (distance > closest || (distance == closest && (device == null || floor.Y <= best.Value.Y))) continue;
                closest = distance;
                best = floor;
            }
            if (closest <= .65f) return best;
            // At the corners the walking path can also extend past the box.
            // Require direct support on this level, with no sideways snap.
            foreach (var bounds in brokenEnds)
            {
                var c = bounds.m_Center;
                var e = bounds.m_Extents;
                if (MathF.Abs(c.x - p.X) <= e.x + .45f && MathF.Abs(c.z - p.Z) <= e.z + .45f &&
                    MathF.Abs(c.y + e.y - p.Y) <= .22f)
                    return PathSurface(p, .22f);
            }
            return null;
        }

        private IEnumerable<int> Build(ICombatEntity player)
        {
            Trace("start", $"queuedMs={1000.0 * (Stopwatch.GetTimestamp() - queuedAt) / Stopwatch.Frequency:F2}");
            if (!Prepare(player)) yield break;
            if (ready && scene.Known && !scene.Matches(view, source, player, out _)) Restore();
            navigation = view.Type != Kind.Motion && view.Move.Areas != 0 &&
                NavMesh.SamplePositionFilter(player.RootPosition, out _, .6f, view.Move.Agent, view.Move.Areas);
            scene.Capture(view, source, player);
            if (scene.UnseenMask != 0)
            {
                target = player;
                highOffset = CharacterTransforms.GetAttackOriginOffeset();
                lowOffset = CharacterTransforms.GetAttackTargetLowOffset();
            }
            if (!scene.Known) Trace("scene-unreadable", $"reason={scene.Unknown}");
            var grid = new ConeGrid(view.Origin, view.YawRadians, view.AngleDegrees, view.Range, view.Inner,
                view.Type == Kind.Motion);
            var column = device == null ? null : new List<Point>(4);
            Func<Point, Sample> classify = Classify;
            int warningColumns = 0;
            for (int i = 0; i < grid.Sites.Count; ++i)
            {
                var site = grid.Sites[i];
                int count = Floors(site, view.Range + 1, out bool stair);
                if (count == hits.Length)
                {
                    Retain("floor buffer full");
                    yield break;
                }
                if (count > 0) ++columns;
                int before = positives;
                column?.Clear();
                // Near-coincident grates and bent plates can swap order on
                // adjacent casts. Prefer the top of each layer consistently.
                if (column == null && count > 1) Array.Sort(heights, 0, count);
                for (int j = count - 1; j >= 0; --j)
                {
                    var p = Surface(site with { Y = heights[j] });
                    if (column != null) column.Add(p);
                    else if (grid.Accept(i, p)) grid.Add(i, Classify(p));
                }
                if (column != null) grid.AddDeviceColumn(i, column, classify);
                if (stair)
                {
                    ++stairColumns;
                    grid.MarkStair(i);
                }
                if (positives > before) ++warningColumns;
                yield return 0;
            }
            if (stairColumns > 0) Trace("under-stairs", $"columns={stairColumns} removed={underStairs}");
            Trace("surface", $"navigation={navigation} rejected={unsupported} steep={steep} hiddenRays={hiddenRays} pitPaths={pitChecks.Count} disconnected={disconnected}");
            // A lone hit at the apex can triangulate into a tiny speck. Count
            // distinct floor columns before boundary refinement adds more hits.
            if (warningColumns < 2)
            {
                Retain(warningColumns == 0 ? "no warning samples" : "isolated warning sample");
                yield break;
            }
            if (view.Type == Kind.Motion)
            {
                int bridges = grid.BridgeScannerGaps();
                Trace("scanner-gaps", $"bridged={bridges}");
                yield return 0;
            }
            string mismatch = null;
            if (snapshot != null && mesh && snapshot.Matches(grid, out mismatch) && Colors() == uploadedColors)
            {
                foreach (var (query, expected) in snapshot.Terrain)
                {
                    var actual = FindFloor(query);
                    if (actual != expected) { mismatch = $"terrain at {query} old={expected} new={actual}"; break; }
                    yield return 0;
                }
                if (mismatch == null)
                    foreach (var end in snapshot.Ends)
                    {
                        var actual = Classify(end.Position);
                        if (actual != end) { mismatch = $"endpoint old={end} new={actual}"; break; }
                        yield return 0;
                    }
                if (mismatch == null)
                    foreach (var (query, expected) in snapshot.Boundaries)
                    {
                        Sample? hit = FindFloor(query) is Point p ? Classify(p) : null;
                        if (hit != expected) { mismatch = $"boundary at {query} old={expected} new={hit}"; break; }
                        yield return 0;
                    }
                if (mismatch == null)
                {
                    if (!Stable(player)) yield break;
                    ready = true;
                    reused = true;
                    yield break;
                }
            }
            // Rebuild with this sweep's fresh columns. Stop showing a known
            // out-of-date preview while resolving changed boundaries.
            if (snapshot != null)
            {
                Trace("rebuild", $"reason={mismatch ?? (!mesh ? "mesh missing" : "palette changed")}");
                snapshot = null;
                Restore();
            }
            var refine = new Probe(FindFloor, Classify);
            foreach (var face in grid.Faces)
            {
                grid.Join(face, refine);
                yield return 0;
            }

            // A transient empty sweep must not erase a displayed warning.
            if (grid.Surfaces == 0 || grid.Triangles.Count == 0)
            {
                Retain(grid.Surfaces == 0 ? "no connected floor" : "no replacement fill");
                yield break;
            }
            bool fillStairs = view.Type is Kind.Camera or Kind.Motion;
            int gaps = grid.PreparePerimeter(fillStairs, view.Type != Kind.Motion, out string details);
            if (fillStairs) Trace("stair-gaps", $"filled={gaps} {details}");
            yield return 0;
            foreach (var step in grid.Outline(view.RingWidth, FindFloor, view.EdgeWidth, view.SideAngle))
                yield return step;
            if (grid.Triangles.Count == 0)
            {
                Retain("no boundary");
                yield break;
            }
            if (!Stable(player)) yield break;
            grid.Checks.Capture(grid);
            painted = grid.Vertices;
            triangleIndices = grid.Triangles.ToArray();
            if (!Upload())
            {
                Retain("incomplete mesh upload");
                yield break;
            }
            snapshot = grid.Checks;
            meshTriangles = grid.Triangles.Count / 3;
            ready = true;
        }

        private bool Stable(ICombatEntity player)
        {
            if (!scene.Known || scene.Matches(view, source, player, out var reason)) return true;
            Trace("unstable", $"reason={reason}");
            Retain("scene changed during scan");
            return false;
        }

        internal void Advance(long deadline, ref int steps)
        {
            long start = Stopwatch.GetTimestamp();
            if (start >= deadline || steps >= 4500 || view.Move.DirectPosture != directPosture) return;
            reused = false;
            try
            {
                // A sweep can span frames. Only share the eye position within
                // this uninterrupted batch of samples.
                cameraEye = null;
                while (sweep.MoveNext())
                {
                    if (++steps >= 4500 || Stopwatch.GetTimestamp() >= deadline) return;
                }
            }
            catch (RetryPosture ex)
            {
                directPosture = false;
                Plugin.Log.LogWarning($"WarningCones reverting to full posture checks for this session. {ex.Message}");
                Retain("retry with full checks");
            }
            catch (FloorOverflow) { Retain("refinement floor buffer full"); }
            catch (Exception ex) when (device != null)
            {
                DeviceError(view.Source, ex);
                Retain("device error");
            }
            finally { workTicks += Stopwatch.GetTimestamp() - start; }
            CancelSweep();
            retryAt = ready && scene.Known ? 0 : Environment.TickCount64 + 900;
            if (ready)
            {
                elapsedTicks = Stopwatch.GetTimestamp() - queuedAt;
                precomputed = Background && scene.Known;
                attempted.Add((view.Source, view.Type));
                Trace("complete", $"result={(reused ? "revalidated" : "rebuilt")} sceneKnown={scene.Known} " +
                    $"empty={scene.Empty} floorCasts={floorCalls} detectorCalls={detectorCalls} triangles={meshTriangles} " +
                    $"workMs={1000.0 * workTicks / Stopwatch.Frequency:F2} elapsedMs={1000.0 * elapsedTicks / Stopwatch.Frequency:F2}");
                Report(reused ? "mesh revalidated" : "replacement ready", meshTriangles);
            }
        }

        // Bias depth along the viewing ray. A vertical lift alone shifts
        // boundaries across the screen as the camera tilts. Scaling about
        // the eye preserves the projected footprint of every vertex.
        private void BiasDepth(Vector3 eye, Vector3 forward, bool orthographic)
        {
            const float clearance = .14f;
            float scale = 1;
            Vector3 offset;
            if (orthographic)
            {
                offset = new Vector3(-clearance * forward.x, -clearance * forward.y, -clearance * forward.z);
            }
            else
            {
                var origin = new Vector3(view.Origin.X, view.Origin.Y, view.Origin.Z);
                float fraction = clearance / MathF.Max(7, Distance(eye, origin) + view.Range * .5f);
                scale -= fraction;
                offset = new Vector3(fraction * eye.x, fraction * eye.y, fraction * eye.z);
            }
            if (scale == appliedScale && offset.x == appliedOffset.x &&
                offset.y == appliedOffset.y && offset.z == appliedOffset.z) return;
            var t = surface.transform;
            t.localScale = new Vector3(scale, scale, scale);
            t.position = offset;
            appliedScale = scale;
            appliedOffset = offset;
        }

        internal void Draw(Camera camera, Vector3 eye, Vector3 forward, bool orthographic)
        {
            if (!ready) return;
            try
            {
                int mask = camera.cullingMask;
                int layer = floor.gameObject.layer;
                if ((mask & (1 << layer)) == 0) layer = 0;
                if (!camera.isActiveAndEnabled || (mask & (1 << layer)) == 0)
                {
                    Restore(keepMesh: true);
                    DisplayState(camera.isActiveAndEnabled ? "native-excluded-layer" : "native-inactive-camera");
                    return;
                }
                // A completed scan can outlive its Unity resources, especially
                // when prepared before the first hover. Restore the upload
                // from the validated geometry without running detection again.
                if (!mesh)
                {
                    if (!Upload()) throw new InvalidOperationException("Incomplete replacement mesh upload.");
                    Trace("repair", "resource=mesh scanStarted=false");
                }
                if (!ink)
                {
                    ink = CreateInk();
                    Trace("repair", "resource=material scanStarted=false");
                }
                if (!ink.shader || !ink.shader.isSupported || ink.passCount == 0)
                {
                    Restore(keepMesh: true);
                    DisplayState(!ink.shader ? "native-missing-shader" :
                        !ink.shader.isSupported ? "native-unsupported-shader" : "native-no-shader-passes");
                    return;
                }
                if (!surface || !renderer || !filter)
                {
                    if (surface) UObject.Destroy(surface);
                    surface = new GameObject("CKF Warning " + view.Type);
                    appliedScale = 0;
                    filter = surface.AddComponent<MeshFilter>();
                    renderer = surface.AddComponent<MeshRenderer>();
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                    renderer.allowOcclusionWhenDynamic = false;
                    boundInk = null;
                }
                if (!ReferenceEquals(boundInk, ink))
                {
                    filter.sharedMesh = mesh;
                    renderer.sharedMaterial = ink;
                    boundInk = ink;
                }
                if (surface.layer != layer) surface.layer = layer;
                BiasDepth(eye, forward, orthographic);
                renderer.enabled = true;
                // A successful upload doesn't tell us whether Unity culled
                // the object. Keep the original available until visibility
                // is confirmed, and restore it if the renderer drops out.
                if (!renderer.isVisible || renderer.forceRenderingOff)
                {
                    RestoreOriginal();
                    DisplayState(renderer.forceRenderingOff ? "native-renderer-disabled" : "native-not-visible");
                    if (++waiting == 30) Fallback("renderer not visible after 30 updates");
                    return;
                }
                DisplayState("replacement-visible");
                waiting = 0;
                if (!reportedVisible)
                {
                    reportedVisible = true;
                    Plugin.Log.LogInfo($"WarningCones {view.Type} renderer visible, layer {layer}, " +
                        $"shader {ink.shader.name}, vertices {mesh.vertexCount}, triangles {mesh.GetIndexCount(0) / 3}.");
                }
                // FloorCircleProjection uploads its arc count directly.
                if (!suppressed || held || view.Type == Kind.Motion) Suppress();
            }
            catch (Exception ex)
            {
                Trace("invalidate", $"reason=renderer error {ex.Message}");
                retryReason = "renderer error";
                Restore();
                if (surface) UObject.Destroy(surface);
                surface = null;
                renderer = null;
                Fallback(ex.Message);
                retryAt = Environment.TickCount64 + 900;
            }
        }

        private void Fallback(string reason)
        {
            if (reportedFallback) return;
            reportedFallback = true;
            Plugin.Log.LogWarning($"WarningCones {view.Type} keeping original display. {reason}");
        }

        private Palette Colors() => cone
            ? new Palette(cone.GetArcColor(true), cone.GetArcColor(false), cone.GetEdgeColor())
            : palette;

        private static Material CreateInk()
        {
            // Use unlit vertex colors, with depth testing and no depth writes.
            // Explicitly initialize the sprite fallback's texture and tint.
            var shader = Shader.Find("Hidden/Internal-Colored");
            bool colored = shader && shader.isSupported;
            if (!colored) shader = Shader.Find("Sprites/Default");
            if (!shader || !shader.isSupported) throw new InvalidOperationException("No supported warning shader.");
            var material = new Material(shader) { renderQueue = 3100 };
            if (colored)
            {
                material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                material.SetInt("_Cull", (int)CullMode.Off);
                material.SetInt("_ZWrite", 0);
                if (material.HasProperty("_ZTest")) material.SetInt("_ZTest", (int)CompareFunction.LessEqual);
            }
            else
            {
                material.mainTexture = Texture2D.whiteTexture;
                if (material.HasProperty("_RendererColor")) material.SetColor("_RendererColor", Color.white);
            }
            if (material.HasProperty("_Color")) material.SetColor("_Color", Color.white);
            return material;
        }

        private static Color Readable(Color color, Color fallback) =>
            color.a > 0 && float.IsFinite(color.r + color.g + color.b + color.a) ? color : fallback;

        // Cameras have no native crouch tint. Use Monster.prefab's
        // halfSightColor RGB with the camera's own distance fade.
        private static Color CrouchYellow(float alpha) => new(1f, 186f / 255f, 71f / 255f, alpha);

        private void Paint()
        {
            var colors = new Color[painted.Count];
            uploadedColors = Colors();
            var (full, half, edge) = uploadedColors;
            if (view.Type == Kind.Motion)
            {
                // The extra terrain sample on a slope lies on the same linear fade.
                edge = half;
                half = Color.Lerp(edge, full, RimFraction);
            }
            else
            {
                full = Readable(full, new Color(1f, .08f, .10f, .24f));
                half = Readable(half, view.Type == Kind.Sight ? CrouchYellow(.08f) : full);
                edge = Readable(edge, new Color(1f, .17f, .09f, .90f));
            }
            for (int i = 0; i < colors.Length; i++)
            {
                var (p, zone) = painted[i];
                if (zone == Zone.Edge) colors[i] = edge;
                else if (zone == Zone.Rim) colors[i] = half;
                else if (zone == Zone.InnerEdge) colors[i] = full;
                else if (device == null) colors[i] = zone == Zone.Half ? half : full;
                else
                {
                    float dx = p.X - view.Origin.X, dz = p.Z - view.Origin.Z;
                    var gradient = Color.Lerp(full, half, MathF.Sqrt(dx * dx + dz * dz) / view.Range);
                    colors[i] = zone == Zone.Half ? CrouchYellow(gradient.a) : gradient;
                }
            }
            mesh.colors = colors;
        }

        private bool Upload()
        {
            if (!ink) ink = CreateInk();
            // No MeshFilter references a precomputed mesh until first use.
            // Release explicitly destroys it when its cache entry expires.
            if (!mesh) mesh = new Mesh { hideFlags = HideFlags.DontUnloadUnusedAsset };
            boundInk = null;
            var vertices = new Vector3[painted.Count];
            for (int i = 0; i < vertices.Length; i++)
            {
                var (p, zone) = painted[i];
                float lift = view.Type == Kind.Motion ? .085f : zone == Zone.Edge ? .065f : .06f;
                vertices[i] = new Vector3(p.X, p.Y + lift, p.Z);
            }
            mesh.Clear();
            if (vertices.Length > ushort.MaxValue)
                mesh.indexFormat = GameUnity::UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = vertices;
            Paint();
            mesh.triangles = triangleIndices;
            mesh.RecalculateBounds();
            return mesh.vertexCount == vertices.Length && mesh.GetIndexCount(0) == triangleIndices.Length &&
                mesh.HasVertexAttribute(VertexAttribute.Color);
        }
    }
}
