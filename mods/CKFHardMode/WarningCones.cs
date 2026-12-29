extern alias GameUnity;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using GameUnity::UnityEngine;
using HarmonyLib;
using RPG.Control;
using RPG.Core;
using RPG.Core.Actions;
using RPG.Map.NavMeshTools;
using RPG.UI.VFX.Projectors;
using UnityEngine.AI;
using EnemyList = Il2CppSystem.Collections.Generic.List<RPG.Control.AIController>;
using static CKFHardMode.ConeGrid;
using UObject = GameUnity::UnityEngine.Object;

namespace CKFHardMode;

internal static class WarningCones
{
    private static readonly Dictionary<IntPtr, Preview> previews = new();
    private static readonly List<IntPtr> expired = new();
    private static readonly List<Preview> visible = new();
    private static Material ink;
    private static int cursor;
    private static bool failed, reportedSight, reportedWatch;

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
        Plugin.Log.LogInfo("WarningCones surface replacement installed. Waiting for visible enemy cones during movement planning.");
    }

    // FloorConeBase.Show uploads arcCount again when the native cone refreshes.
    // Leave its geometry intact and suppress only that instance's material.
    private static void AfterShow(FloorConeBase __instance)
    {
        if (failed) return;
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
        visible.Clear();
        if (ink) UObject.Destroy(ink);
    }

    private static void AfterUpdate(GameManager __instance)
    {
        if (failed) return;
        try
        {
            visible.Clear();
            var camera = Collect(__instance);
            expired.Clear();
            foreach (var pair in previews)
                if (!pair.Value.Active) expired.Add(pair.Key);
            foreach (var key in expired)
            {
                previews[key].Release();
                previews.Remove(key);
            }
            if (visible.Count == 0) return;

            // One shared budget, including when "view all" is on. DrawMesh
            // submits for just this frame, so hidden cones cannot linger.
            long end = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 600;
            int idle = 0;
            for (int i = 0; i < 1500 && idle < visible.Count; ++i)
            {
                if (cursor >= visible.Count) cursor = 0;
                idle = visible[cursor++].Step() ? 0 : idle + 1;
                if (Stopwatch.GetTimestamp() >= end) break;
            }
            foreach (var preview in visible)
            {
                preview.Active = false;
                preview.Draw(camera);
            }
        }
        catch (Exception ex) { Stop(ex); }
    }

    private static Camera Collect(GameManager game)
    {
        if (!game.IsPlayerTurn() || game.PhotoMode || !game.IsPlayerReady()) return null;
        var player = game.CurrentCharacter;
        var enemies = game.EnemyList;
        var camera = game.MainCamera;
        if (!player || !camera || enemies == null || player.UnitMover == null) return null;
        var order = player.UnitMover.UnitMoverOrder;
        var entity = order?.Entity;
        if (entity == null || entity.Pointer != player.Pointer) return null;
        var filter = order.NavMeshFindPathFilter;
        if (filter == null || filter.areaMask == 0) return null;
        var move = new Move(player.Pointer, order.MoveMode, order.MovementIsVisible,
            order.MovementIgnoresOverwatch, filter.agentTypeID, filter.areaMask);
        int count = enemies.Count;
        for (int i = 0; i < count; i++)
        {
            var enemy = enemies[i];
            if (!enemy || !enemy.gameObject.activeInHierarchy) continue;
            Include(enemy, enemy.UnitSightCone, false, entity, move);
            var monitor = enemy.unitOverwatchMonitor;
            if (monitor != null && monitor.IsActive && monitor.gameTalentToken)
                Include(enemy, monitor.gameTalentToken.monitorAreaVisual, true, entity, move);
        }
        return camera;
    }

    private readonly record struct Move(IntPtr Player, Constants.MovementMode Mode,
        bool Visible, bool IgnoreWatch, int Agent, int Mask);

    private readonly record struct View(Move Move, IntPtr Enemy, bool Watch,
        Point Origin, float Yaw, float Angle, float Range);

    private static void Include(AIController enemy, FloorConeLowCoverCheck cone, bool watch,
                                ICombatEntity player, Move move)
    {
        if (!cone || !(cone.IsActive || cone.IsHover) || !cone.isActiveAndEnabled) return;
        var floor = cone.floorCone;
        if (!floor || !floor.gameObject.activeInHierarchy || !floor.projectionArcsMaterial) return;

        // Use the same frame as AIDetectorCheck.PrepareEnemyList. An empty
        // stock arc array is still eligible for a replacement.
        var transform = enemy.transform;
        var pos = transform.position;
        var forward = transform.forward;
        var view = new View(move, enemy.Pointer, watch, new Point(pos.x, pos.y, pos.z),
            MathF.Atan2(forward.x, forward.z),
            watch ? enemy.GetOverwatchAngle() : enemy.FieldOfView,
            watch ? enemy.GetOverwatchMaxRange() : enemy.SightDistance);
        if (!previews.TryGetValue(floor.Pointer, out var preview))
            previews.Add(floor.Pointer, preview = new Preview(floor, cone));
        if (preview.Active) return;
        preview.Active = true;
        preview.Select(view, player, enemy);
        visible.Add(preview);
    }

    private sealed class Preview
    {
        internal bool Active;
        private readonly FloorConeBase floor;
        private readonly FloorConeLowCoverCheck cone;
        private View view;
        private long refreshAt;
        private IEnumerator<int> sweep;
        private AIDetectorCheck check;
        private AIDetectorCheck.EnemyDetectorState state;
        private Mesh mesh;
        private bool ready, filled, suppressed, crouched;
        private int tested;
        private static bool reportedMissing;

        internal Preview(FloorConeBase floor, FloorConeLowCoverCheck cone)
        {
            this.floor = floor;
            this.cone = cone;
        }

        internal void Suppress()
        {
            if (!ready) return;
            floor.projectionArcsMaterial.SetInt(floor.arcsCount, 0);
            suppressed = true;
        }

        private void Restore()
        {
            ready = false;
            if (suppressed && floor && floor.projectionArcsMaterial)
                floor.projectionArcsMaterial.SetInt(floor.arcsCount, floor.arcCount);
            suppressed = false;
        }

        internal void Release()
        {
            Restore();
            sweep?.Dispose();
            if (mesh) UObject.Destroy(mesh);
        }

        internal void Select(View next, ICombatEntity player, AIController enemy)
        {
            // Tiny transform jitter should not restart a multi-frame sweep.
            // Compare with the sweep's original pose so movement cannot accumulate.
            if (next.Move == view.Move && next.Enemy == view.Enemy && next.Watch == view.Watch &&
                next.Angle == view.Angle && next.Range == view.Range &&
                MathF.Abs(next.Origin.X - view.Origin.X) < .005f &&
                MathF.Abs(next.Origin.Y - view.Origin.Y) < .005f &&
                MathF.Abs(next.Origin.Z - view.Origin.Z) < .005f &&
                MathF.Abs(MathF.IEEERemainder(next.Yaw - view.Yaw, 2 * MathF.PI)) < .0005f)
                next = view;
            if (next == view && (sweep != null || Environment.TickCount64 < refreshAt)) return;
            // Keep a completed surface during a rescan only if its inputs match.
            if (next != view) Restore();
            view = next;
            sweep?.Dispose();
            sweep = null;
            tested = 0;
            refreshAt = Environment.TickCount64 + 900;

            // CheckEnemiesForPoint appends to the order and caches detections.
            // Give it a private order, warning list and detector state.
            var order = new MoverOrder
            {
                Entity = player, MoveMode = view.Move.Mode,
                MovementIsVisible = view.Move.Visible, MovementIsAudible = false,
                MovementIgnoresOverwatch = view.Move.IgnoreWatch
            };
            check = new AIDetectorCheck(order, order.ProcessedPath);
            var one = new EnemyList();
            one.Add(enemy);
            check.PrepareEnemyList(player, one);
            if (check.enemyList.Count == 0 || view.Range == 0)
            {
                // The game explicitly filtered this enemy or gave it zero range.
                CompleteEmpty();
                return;
            }
            state = check.enemyStates[enemy.GetEntityId()];
            if (view.Watch ? !state.AllowOverwatch || check.ignoreOverwatchMode : !check.visibleMoveMode)
            {
                CompleteEmpty();
                return;
            }
            crouched = check.crouchMoveMode;
            if (view.Watch) check.visibleMoveMode = false;
            else check.ignoreOverwatchMode = true;
            sweep = Build().GetEnumerator();
        }

        private void CompleteEmpty()
        {
            filled = false;
            ready = true;
        }

        private bool Warns(Vector3 point)
        {
            check.cachedDeltaPath.Clear();
            check.unitMover.EnemyWarnings.Clear();
            state.VisualDetected = state.OverwatchDetected = false;
            check.CheckEnemiesForPoint(point);
            return view.Watch ? state.OverwatchDetected : state.VisualDetected;
        }

        private Sample Classify(Point p)
        {
            tested++;
            var pos = new Vector3(p.X, p.Y, p.Z);
            if (!Warns(pos)) return new Sample(p, Zone.Clear);
            // Only classify a positive warning. The extra posture test chooses
            // between the cone's two native colors without adding danger.
            if (view.Watch || crouched) return new Sample(p, Zone.Full);
            check.crouchMoveMode = true;
            bool both = Warns(pos);
            check.crouchMoveMode = false;
            return new Sample(p, both ? Zone.Full : Zone.Half);
        }

        private Point? Snap(Point p, float radius)
        {
            if (!NavMesh.SamplePositionFilter(new Vector3(p.X, p.Y, p.Z), out var hit,
                radius, view.Move.Agent, view.Move.Mask)) return null;
            var q = hit.position;
            return new Point(q.x, q.y, q.z);
        }

        private Sample? Refine(Point p)
        {
            if (Snap(p, .23f) is not Point q) return null;
            float dx = q.X - p.X, dz = q.Z - p.Z;
            if (dx * dx + dz * dz > .0025f) return null;
            return Classify(q);
        }

        private IEnumerable<int> Build()
        {
            var grid = new ConeGrid(view.Origin, view.Yaw, view.Angle, view.Range);
            for (int i = 0; i < grid.Sites.Count; ++i)
            {
                var site = grid.Sites[i];
                float dx = site.X - view.Origin.X, dz = site.Z - view.Origin.Z;
                // Include a clear neighbor beyond the 3D range boundary so an
                // elevated floor can be clipped there instead of ending a ring early.
                float inner = MathF.Max(0, MathF.Sqrt(dx * dx + dz * dz) - grid.Pitch);
                float height = MathF.Sqrt(MathF.Max(0, view.Range * view.Range - inner * inner));
                foreach (float level in Levels(height))
                {
                    var source = site with { Y = site.Y + level };
                    if (Snap(source, SearchRadius) is Point p)
                    {
                        // On a slope the closest surface may lie off the vertical
                        // line. Reproject from its height before accepting a hit.
                        if (MathF.Abs(p.X - site.X) + MathF.Abs(p.Z - site.Z) > .04f)
                            p = Snap(site with { Y = p.Y }, SearchRadius) ?? p;
                        if (grid.Accept(i, p)) grid.Add(i, Classify(p));
                    }
                    yield return 0;
                }
            }
            Func<Point, Sample?> refine = Refine;
            foreach (var face in grid.Faces)
            {
                grid.Join(face, refine);
                yield return 0;
            }

            // No readable surface is different from a readable, clear floor.
            if (grid.Surfaces == 0)
            {
                Restore();
                if (!reportedMissing)
                    Plugin.Log.LogWarning($"WarningCones retained the original cone. No connected floor among {tested} points.");
                reportedMissing = true;
                yield break;
            }
            if (grid.Triangles.Count == 0) CompleteEmpty();
            else
            {
                grid.Outline();
                Upload(grid);
                filled = ready = true;
            }
            if (view.Watch ? !reportedWatch : !reportedSight)
            {
                Plugin.Log.LogInfo($"WarningCones {(view.Watch ? "overwatch" : "sight")} replacement ready. " +
                    $"Tested {tested} positions, built {grid.Triangles.Count / 3} triangles.");
                if (view.Watch) reportedWatch = true;
                else reportedSight = true;
            }
        }

        internal bool Step()
        {
            if (sweep == null) return false;
            if (sweep.MoveNext()) return true;
            sweep.Dispose();
            sweep = null;
            refreshAt = Environment.TickCount64 + 900;
            return false;
        }

        internal void Draw(Camera camera)
        {
            if (!ready) return;
            if (!suppressed) Suppress();
            if (filled) Graphics.DrawMesh(mesh, Matrix4x4.identity, ink, 0, camera, 0, null, false, false);
        }

        private void Upload(ConeGrid grid)
        {
            if (!ink)
            {
                var shader = Shader.Find("Sprites/Default");
                if (!shader || !shader.isSupported) throw new InvalidOperationException("No supported sprite shader.");
                ink = new Material(shader);
            }
            if (!mesh) mesh = new Mesh();
            var vertices = new Vector3[grid.Vertices.Count];
            var colors = new Color[vertices.Length];
            var full = cone.GetArcColor(true);
            var half = cone.GetArcColor(false);
            var edge = cone.GetEdgeColor();
            for (int i = 0; i < vertices.Length; i++)
            {
                var (p, zone) = grid.Vertices[i];
                vertices[i] = new Vector3(p.X, p.Y + (zone == Zone.Edge ? .065f : .06f), p.Z);
                colors[i] = zone == Zone.Edge ? edge : zone == Zone.Half ? half : full;
            }
            mesh.Clear();
            if (vertices.Length > ushort.MaxValue)
                mesh.indexFormat = GameUnity::UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = vertices;
            mesh.colors = colors;
            mesh.triangles = grid.Triangles.ToArray();
        }
    }
}
