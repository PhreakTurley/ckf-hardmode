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
        if (update == null || update.ReturnType != typeof(void) || update.IsStatic ||
            AccessTools.DeclaredMethod(typeof(AIDetectorCheck), "CheckEnemiesForPoint", new[] { typeof(Vector3) }) == null ||
            AccessTools.DeclaredMethod(typeof(AIDetectorCheck), "PrepareEnemyList", new[] { typeof(ICombatEntity), typeof(EnemyList) }) == null)
        {
            Plugin.Log.LogWarning("WarningCones disabled. The installed game lacks the expected preview methods.");
            return;
        }
        harmony.Patch(update, postfix: new HarmonyMethod(typeof(WarningCones), nameof(AfterUpdate)));
        Plugin.Log.LogInfo("WarningCones installed. Waiting for visible enemy cones during movement planning.");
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
            for (int i = 0; i < 400 && idle < visible.Count; ++i)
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
        catch (Exception ex)
        {
            failed = true;
            Plugin.Log.LogWarning($"WarningCones stopped. Keeping the original display. {ex}");
            foreach (var preview in previews.Values) preview.Release();
            previews.Clear();
            if (ink) UObject.Destroy(ink);
        }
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
        float X, float Y, float Z, float Yaw, float Angle, float Range);

    private static void Include(AIController enemy, FloorConeLowCoverCheck cone, bool watch,
                                ICombatEntity player, Move move)
    {
        if (!cone || !(cone.IsActive || cone.IsHover) || !cone.isActiveAndEnabled) return;
        var floor = cone.floorCone;
        if (!floor || !floor.gameObject.activeInHierarchy || floor.arcCount <= 0) return;
        var transform = cone.transform;
        var origin = transform.position;
        var view = new View(move, enemy.Pointer, watch, origin.x, origin.y, origin.z,
            transform.eulerAngles.y, cone.FieldOfView, cone.FieldOfViewDistance);
        if (!previews.TryGetValue(cone.Pointer, out var preview))
            previews.Add(cone.Pointer, preview = new Preview());
        if (preview.Active) return;
        preview.Active = true;
        preview.Select(view, player, enemy);
        visible.Add(preview);
    }

    private sealed class Preview
    {
        internal bool Active;
        private View view;
        private long refreshAt;
        private IEnumerator<Vector3?> samples;
        private AIDetectorCheck check;
        private AIDetectorCheck.EnemyDetectorState state;
        private readonly List<Vector3> marks = new();
        private Mesh mesh;
        private int submitted;
        private bool refreshing;
        private int tested, queries;

        internal void Release()
        {
            samples?.Dispose();
            if (mesh) UObject.Destroy(mesh);
        }

        internal void Select(View next, ICombatEntity player, AIController enemy)
        {
            if (next == view && (samples != null || Environment.TickCount64 < refreshAt)) return;
            // Hold the completed mesh during a periodic rescan. A changed
            // stance, player or cone always invalidates it immediately.
            refreshing = next == view && submitted > 0;
            if (!refreshing) submitted = 0;
            view = next;
            samples?.Dispose();
            samples = null;
            tested = queries = 0;
            marks.Clear();
            refreshAt = Environment.TickCount64 + 1000;

            // CheckEnemiesForPoint appends to the order and caches detections.
            // Never pass it the player's order, path, or warning collections.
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
            if (check.enemyList.Count != 1)
            {
                submitted = 0;
                return;
            }
            state = check.enemyStates[enemy.GetEntityId()];
            if (view.Watch && !state.AllowOverwatch)
            {
                submitted = 0;
                return;
            }
            samples = Sample(view).GetEnumerator();
        }

        // Yield after every NavMesh call, including a miss, to bound work on
        // sparse maps. A miss contributes no evidence of safety.
        private static IEnumerable<Vector3?> Sample(View v)
        {
            var seen = new List<float>();
            foreach (var column in ConeGrid.Columns(v.Yaw, v.Angle, v.Range))
            {
                seen.Clear();
                float x = v.X + column.X, z = v.Z + column.Z;
                float height = MathF.Sqrt(MathF.Max(0, v.Range * v.Range -
                    column.X * column.X - column.Z * column.Z));
                foreach (float level in ConeGrid.Levels(height))
                {
                    Vector3? point = null;
                    if (NavMesh.SamplePositionFilter(new Vector3(x, v.Y + level, z), out var hit,
                        ConeGrid.SearchRadius, v.Move.Agent, v.Move.Mask))
                    {
                        var p = hit.position;
                        if (ConeGrid.Accept(p.x - x, p.z - z, p.y, seen)) point = p;
                    }
                    yield return point;
                }
            }
        }

        internal bool Step()
        {
            if (samples == null) return false;
            if (!samples.MoveNext())
            {
                samples.Dispose();
                samples = null;
                if (refreshing) submitted = 0;
                refreshing = false;
                refreshAt = Environment.TickCount64 + 1500;
                if (view.Watch ? !reportedWatch : !reportedSight)
                {
                    Plugin.Log.LogInfo($"WarningCones {(view.Watch ? "overwatch" : "sight")} sweep complete. " +
                        $"NavMesh queries {queries}, walkable points tested {tested}, marked {marks.Count}.");
                    if (view.Watch) reportedWatch = true;
                    else reportedSight = true;
                }
                return false;
            }
            ++queries;
            if (samples.Current is not Vector3 point) return true;
            check.cachedDeltaPath.Clear();
            check.unitMover.EnemyWarnings.Clear();
            state.VisualDetected = state.OverwatchDetected = false;
            check.CheckEnemiesForPoint(point);
            ++tested;
            if (view.Watch ? state.OverwatchDetected : state.VisualDetected) marks.Add(point);
            return true;
        }

        internal void Draw(Camera camera)
        {
            if (samples != null && refreshing)
            {
                Graphics.DrawMesh(mesh, Matrix4x4.identity, ink, 0, camera, 0, null, false, false);
                return;
            }
            if (marks.Count == 0) return;
            if (!ink)
            {
                var shader = Shader.Find("Sprites/Default");
                if (!shader || !shader.isSupported) throw new InvalidOperationException("No supported sprite shader.");
                ink = new Material(shader);
            }
            if (!mesh) mesh = new Mesh();
            if (submitted != marks.Count && (submitted == 0 || samples == null || marks.Count - submitted >= 40))
            {
                Upload(mesh, marks, view.Watch);
                submitted = marks.Count;
            }
            Graphics.DrawMesh(mesh, Matrix4x4.identity, ink, 0, camera, 0, null, false, false);
        }
    }

    private static void Upload(Mesh mesh, List<Vector3> marks, bool watch)
    {
        int quads = marks.Count * (watch ? 2 : 1);
        var vertices = new Vector3[quads * 4];
        var colors = new Color[vertices.Length];
        var indices = new int[quads * 6];
        Array.Fill(colors, watch ? new Color(1, .15f, .18f, .95f) : new Color(1, .72f, .09f, .9f));
        int n = 0;
        foreach (var p in marks)
        {
            if (watch)
            {
                Quad(p, .13f, .031f);
                Quad(p, .031f, .13f);
            }
            else Quad(p, .07f, .07f);
        }
        mesh.Clear();
        if (vertices.Length > ushort.MaxValue)
            mesh.indexFormat = GameUnity::UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.vertices = vertices;
        mesh.colors = colors;
        mesh.triangles = indices;

        void Quad(Vector3 p, float a, float b)
        {
            int i = n * 4, j = n * 6;
            float y = p.y + (watch ? .092f : .08f);
            vertices[i] = new Vector3(p.x - a + b, y, p.z - a - b);
            vertices[i+1] = new Vector3(p.x - a - b, y, p.z - a + b);
            vertices[i+2] = new Vector3(p.x + a - b, y, p.z + a + b);
            vertices[i+3] = new Vector3(p.x + a + b, y, p.z + a - b);
            indices[j] = indices[j+3] = i;
            indices[j+1] = i + 1;
            indices[j+2] = indices[j+4] = i + 2;
            indices[j+5] = i + 3;
            ++n;
        }
    }
}
