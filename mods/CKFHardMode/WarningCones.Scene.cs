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
            float X, float Y, float Z, float W, long? SmokeOwner, bool Screen, bool OwnScreen, bool Unseen = false)
        {
            // Compare with the original scan, so small movements accumulate.
            // Equivalent rotations can have opposite quaternion signs.
            private static bool Near(Point a, Point b) => MathF.Abs(a.X - b.X) < .001f &&
                MathF.Abs(a.Y - b.Y) < .001f && MathF.Abs(a.Z - b.Z) < .001f;

            internal bool Matches(Shape next)
            {
                if (Layer != next.Layer || Trigger != next.Trigger || SmokeOwner != next.SmokeOwner ||
                    Screen != next.Screen || OwnScreen != next.OwnScreen || Unseen != next.Unseen ||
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
        private static readonly List<(IntPtr Id, Transform Root)> hiddenRoots = new();
        private static int characterMask, enemyMask;
        private static GameManager frame;

        internal static void BeginFrame(GameManager game)
        {
            frame = game;
            units.Clear();
            hiddenRoots.Clear();
            characterMask = enemyMask = 0;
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
                if (!unit || !unit.gameObject.activeInHierarchy) continue;
                units.Add((unit.Pointer, unit.RootPosition));
                if (unit.IsSleeping() || unit.IsUnitInvisible()) hiddenRoots.Add((unit.Pointer, unit.transform));
            }
            characterMask = game.RayCastLayerMaskOnlyCharacters.value;
            enemyMask = game.RayCastLayerMaskOnlyEnemies.value;
            frame = null;
        }
        private static bool warned;
        private readonly Dictionary<IntPtr, Shape> saved = new();
        private readonly List<(Vector3 Center, float RadiusSquared)> unseen = new();
        internal int UnseenMask { get; private set; }
        internal bool NearUnseen(Vector3 from, Vector3 to)
        {
            float x = to.x - from.x, z = to.z - from.z;
            float length = x*x + z*z;
            foreach (var (p, radiusSquared) in unseen)
            {
                float dx = p.x - from.x, dz = p.z - from.z;
                float t = length == 0 ? 0 : Math.Clamp((dx*x + dz*z) / length, 0, 1);
                dx -= t*x;
                dz -= t*z;
                if (dx*dx + dz*dz <= radiusSquared) return true;
            }
            return false;
        }
        internal bool IsUnseen(Collider collider) =>
            collider && saved.TryGetValue(collider.Pointer, out var shape) && shape.Unseen;
        private bool blocked;
        internal bool Known { get; private set; }
        internal bool Empty { get; private set; }
        internal string Unknown { get; private set; }

        internal void Capture(View view, AIController source, ICombatEntity player)
        {
            saved.Clear();
            unseen.Clear();
            UnseenMask = 0;
            Known = Read(view, source, player, saved, out blocked, out bool empty, out var failure);
            if (unseen.Count > 0) UnseenMask = enemyMask & view.Move.SightMask;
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

        private bool Read(View view, AIController source, ICombatEntity player,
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
                float leftX = MathF.Cos(view.YawRadians - half), leftZ = -MathF.Sin(view.YawRadians - half);
                float rightX = -MathF.Cos(view.YawRadians + half), rightZ = MathF.Sin(view.YawRadians + half);
                // Test the collider itself against the horizontal range, including
                // the apex. A long rotated preview can miss the entire circle
                // even when its world bounds overlap it. Span every floor in
                // the sweep so the rim doesn't shrink on other elevations.
                float height = view.Range + 2;
                var bottom = new Vector3(origin.X, origin.Y - height, origin.Z);
                var top = new Vector3(origin.X, origin.Y + height, origin.Z);
                int mask = ((view.Move.Obstacles | view.Move.SightMask) & ~characterMask) | view.Move.FloorMask;
                buffer ??= new Il2CppReferenceArray<Collider>(128);
                int count;
                while (true)
                {
                    count = Physics.OverlapCapsuleNonAlloc(bottom, top, view.Range, buffer, mask, QueryTriggerInteraction.Collide);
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
                    // Both values are already in the returned struct. Avoid two
                    // more interop calls per candidate, including those behind us.
                    var p = bounds.m_Center;
                    var e = bounds.m_Extents;
                    if (MathF.Abs(p.y - origin.Y) > height + e.y) return;
                    float x = p.x - origin.X, z = p.z - origin.Z;
                    // Smoke can arrive outside the physics mask. Check the
                    // closest point of its bounds, including off-center overlaps.
                    float dx = MathF.Max(0, MathF.Abs(x) - e.x);
                    float dz = MathF.Max(0, MathF.Abs(z) - e.z);
                    if (dx * dx + dz * dz > view.Range * view.Range) return;
                    if (view.AngleDegrees < 360)
                    {
                        // Project the bounds onto the two inward side normals.
                        // Sectors wider than a half turn are the union of the two half planes.
                        bool left = x * leftX + z * leftZ + e.x * MathF.Abs(leftX) + e.z * MathF.Abs(leftZ) >= 0;
                        bool right = x * rightX + z * rightZ + e.x * MathF.Abs(rightX) + e.z * MathF.Abs(rightZ) >= 0;
                        bool overlaps = view.AngleDegrees <= 180 ? left && right : left || right;
                        if (!overlaps) return;
                    }
                    var node = collider.transform;
                    var q = node.rotation;
                    int layer = collider.gameObject.layer;
                    // A sleeping unit can straddle a cone edge with its root
                    // outside. Track the actual intersecting hitbox, including
                    // a change of visibility without any change in position.
                    bool hidden = false;
                    if (view.Type != Kind.Motion && (enemyMask & (1 << layer)) != 0)
                        foreach (var (id, root) in hiddenRoots)
                        {
                            if (id == view.Source || !root || !node.IsChildOf(root)) continue;
                            hidden = true;
                            if (result == saved) unseen.Add((p, e.x*e.x + e.z*e.z));
                            break;
                        }
                    result[collider.Pointer] = new Shape(new Point(p.x, p.y, p.z), new Point(e.x, e.y, e.z),
                        layer, collider.isTrigger, q.x, q.y, q.z, q.w, owner, screen, ownScreen, hidden);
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
