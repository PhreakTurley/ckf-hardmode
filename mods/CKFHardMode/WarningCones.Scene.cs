extern alias GameUnity;

using System;
using System.Collections.Generic;
using GameUnity::UnityEngine;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using RPG.Control;
using RPG.Core;
using static CKFHardMode.ConeGrid;

namespace CKFHardMode;

internal static partial class WarningCones
{
    // A change here requests a detector pass. The overlap itself never
    // determines a warning, its color, or where the mesh should end.
    private sealed class Surroundings
    {
        private readonly record struct Shape(Point Center, Point Extents, int Layer, bool Trigger,
            float X, float Y, float Z, float W, long? SmokeOwner, bool Screen, bool OwnScreen)
        {
            // Compare with the original scan, so small movements accumulate.
            // Equivalent rotations can have opposite quaternion signs.
            private static bool Near(Point a, Point b) => MathF.Abs(a.X - b.X) < .001f &&
                MathF.Abs(a.Y - b.Y) < .001f && MathF.Abs(a.Z - b.Z) < .001f;

            internal bool Matches(Shape next)
            {
                if (Layer != next.Layer || Trigger != next.Trigger || SmokeOwner != next.SmokeOwner ||
                    Screen != next.Screen || OwnScreen != next.OwnScreen ||
                    !Near(Center, next.Center) || !Near(Extents, next.Extents)) return false;
                float sign = X * next.X + Y * next.Y + Z * next.Z + W * next.W < 0 ? -1 : 1;
                return MathF.Abs(X - sign * next.X) < .0001f && MathF.Abs(Y - sign * next.Y) < .0001f &&
                    MathF.Abs(Z - sign * next.Z) < .0001f && MathF.Abs(W - sign * next.W) < .0001f;
            }
        }

        // Unity queries run serially on the game thread. Save values only,
        // without keeping references to colliders in previously loaded rooms.
        private static Il2CppReferenceArray<Collider> buffer;
        private static readonly Dictionary<IntPtr, Shape> current = new();
        private static readonly List<(IntPtr Id, Vector3 Position)> units = new();
        private static int characterMask;
        private static GameManager frame;

        internal static void BeginFrame(GameManager game)
        {
            frame = game;
            units.Clear();
            characterMask = 0;
        }

        // Selection can change hit colliders without moving a unit. Compare
        // roots instead, once per update and only when a scene is inspected.
        private static void ReadUnits()
        {
            var game = frame;
            if (game == null) return;
            var players = game.PlayerList;
            var enemies = game.EnemyList;
            if (players == null || players.Count == 0 || enemies == null) return;
            int n = players.Count;
            for (int i = 0; i < n; ++i)
            {
                var unit = players[i];
                if (unit) units.Add((unit.Pointer, unit.RootPosition));
            }
            n = enemies.Count;
            for (int i = 0; i < n; ++i)
            {
                var unit = enemies[i];
                if (unit && unit.gameObject.activeInHierarchy) units.Add((unit.Pointer, unit.RootPosition));
            }
            characterMask = game.RayCastLayerMaskOnlyCharacters.value;
            frame = null;
        }
        private static bool warned;
        private readonly Dictionary<IntPtr, Shape> saved = new();
        private bool blocked;
        internal bool Known { get; private set; }
        internal bool Empty { get; private set; }
        internal string Unknown { get; private set; }

        internal void Capture(View view, AIController source, ICombatEntity player)
        {
            saved.Clear();
            Known = Read(view, source, player, saved, out blocked, out bool empty, out var failure);
            Unknown = failure;
            Empty = Known && empty;
        }

        internal bool Matches(View view, AIController source, ICombatEntity player, out string reason)
        {
            current.Clear();
            if (!Read(view, source, player, current, out var nowBlocked, out bool empty, out reason)) return false;
            if (blocked != nowBlocked) reason = $"sightBlocked={blocked}->{nowBlocked}";
            if (Empty != empty) reason += $" empty={Empty}->{empty}";
            foreach (var pair in current)
            {
                bool found = saved.TryGetValue(pair.Key, out var old);
                if (found && old.Matches(pair.Value)) continue;
                reason += $" {ObjectKind(pair.Value)}={pair.Key:X} " +
                    (found ? $"changed from {old} to {pair.Value}" : $"entered {pair.Value}");
                return false;
            }
            if (current.Count != saved.Count)
                foreach (var pair in saved)
                    if (!current.ContainsKey(pair.Key))
                    {
                        reason += $" {ObjectKind(pair.Value)}={pair.Key:X} left {pair.Value}";
                        return false;
                    }
            return reason == null;
        }

        private static string ObjectKind(Shape shape) =>
            shape.Layer == -1 ? "unit" : shape.SmokeOwner.HasValue ? "smoke" : "collider";

        private static bool Read(View view, AIController source, ICombatEntity player,
            Dictionary<IntPtr, Shape> result, out bool blocked, out bool empty, out string failure)
        {
            blocked = false;
            empty = false;
            failure = null;
            try
            {
                ReadUnits();
                if (source) blocked = source.IsStatusBlockingSight(player);
                var origin = view.Origin;
                float half = view.AngleDegrees * (MathF.PI / 360);
                float sin = MathF.Sin(view.YawRadians), cos = MathF.Cos(view.YawRadians);
                float width = half >= MathF.PI / 2 ? view.Range : view.Range * MathF.Sin(half);
                float back = MathF.Min(0, view.Range * MathF.Cos(half));
                float mid = (view.Range + back) / 2;
                // Include the apex even for cones with a blank inner arc.
                // A blocker there can still obscure everything beyond it.
                var center = new Vector3(origin.X + mid * sin, origin.Y, origin.Z + mid * cos);
                var size = new Vector3(width + .1f, view.Range + 2, view.Range - mid + .1f);
                var rotation = new Quaternion(0, MathF.Sin(view.YawRadians / 2), 0, MathF.Cos(view.YawRadians / 2));
                int mask = ((view.Move.Obstacles | view.Move.SightMask) & ~characterMask) | view.Move.FloorMask;
                buffer ??= new Il2CppReferenceArray<Collider>(128);
                int count;
                while (true)
                {
                    count = Physics.OverlapBoxNonAlloc(center, size, buffer, rotation, mask, QueryTriggerInteraction.Collide);
                    if (count < buffer.Length) break;
                    if (buffer.Length >= 4096) { failure = $"overlap buffer full count={count}"; return false; }
                    buffer = new Il2CppReferenceArray<Collider>(buffer.Length * 2);
                }
                for (int i = 0; i < count; ++i)
                {
                    var collider = buffer[i];
                    if (!collider) { failure = $"unreadable collider index={i}/{count}"; return false; }
                    Record(collider, null, false);
                }
                // The mesh needs a floor. An empty query cannot certify it.
                if (result.Count == 0) { failure = $"no sector geometry overlaps={count} mask={mask:X}"; return false; }
                empty = characterMask != 0;
                foreach (var (id, p) in units)
                {
                    if (id == view.Source) continue;
                    float x = p.x - origin.X, z = p.z - origin.Z;
                    if (x * x + z * z > view.Range * view.Range ||
                        MathF.Abs(p.y - origin.Y) > view.Range + 2) continue;
                    if (view.AngleDegrees < 360 &&
                        MathF.Abs(MathF.Atan2(x * cos - z * sin, x * sin + z * cos)) > half) continue;
                    empty = false;
                    result[id] = new Shape(new Point(p.x, p.y, p.z), default, -1, false,
                        0, 0, 0, 1, null, false, false);
                }
                // Smoke can be on a separate layer selected per sight line.
                var clouds = smoke?.SmokeGrenadeCollidersList;
                int n = clouds?.Count ?? 0;
                for (int i = 0; i < n; ++i)
                {
                    var cloud = clouds[i];
                    var collider = cloud?.Collider;
                    if (!collider) { failure = $"unreadable smoke index={i}/{n}"; return false; }
                    // PointInSmokeArea considers ownership of smoke screens.
                    // Only an overlapping screen can distinguish two movers.
                    long owner = cloud.EntityOwnerId;
                    bool screen = cloud.SmokeScreenGrenade;
                    Record(collider, owner, screen, screen && cloud.IsPlayer && owner == player.GetEntityId());
                }
                return true;

                void Record(Collider collider, long? owner, bool screen, bool ownScreen = false)
                {
                    var bounds = collider.bounds;
                    var p = bounds.center;
                    var e = bounds.extents;
                    if (MathF.Abs(p.y - origin.Y) > view.Range + 2 + e.y) return;
                    float x = p.x - origin.X, z = p.z - origin.Z;
                    float radius = MathF.Sqrt(e.x * e.x + e.z * e.z) + .1f;
                    float distance = MathF.Sqrt(x * x + z * z);
                    if (distance > view.Range + radius) return;
                    // Use a conservative disk for the horizontal bounds so a
                    // wall crossing an edge counts even if its center is outside.
                    if (distance > radius && view.AngleDegrees < 360 &&
                        MathF.Abs(MathF.Atan2(x * cos - z * sin, x * sin + z * cos)) >
                        half + MathF.Asin(radius / distance)) return;
                    var q = collider.transform.rotation;
                    result[collider.Pointer] = new Shape(new Point(p.x, p.y, p.z), new Point(e.x, e.y, e.z),
                        collider.gameObject.layer, collider.isTrigger, q.x, q.y, q.z, q.w, owner, screen, ownScreen);
                }
            }
            catch (Exception ex)
            {
                failure = $"scene read failed {ex.GetType().Name} {ex.Message}";
                if (!warned) Plugin.Log.LogWarning($"WarningCones cannot track nearby geometry. Using full rechecks. {ex.Message}");
                warned = true;
                return false;
            }
        }
    }
}
