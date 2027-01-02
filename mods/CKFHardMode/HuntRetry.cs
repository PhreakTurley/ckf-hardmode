extern alias GameUnity;

using System;
using GameUnity::UnityEngine;
using GameUnity::UnityEngine.AI;
using HarmonyLib;
using RPG.Control;
using RPG.Core;
using RPG.Core.Actions;
using RPG.Database.Models;

namespace CKFHardMode;

internal static class HuntRetry
{
    // AIController.Update reads event 16 before PrePlanMovement.
    // AIEventsResponseDispatcher.CreateHuntMoveEvent reads event 10 as its anchor.
    private const long HuntMove = 16, HuntTarget = 10;
    private const float PositionTolerance = 0.02f;
    private const float WallClearance = 1f, FloorTolerance = .25f;
    private const float HeadOn = .8660254f; // cos(30 degrees)
    private static IntPtr pending;
    private static Vector3 start;
    private static bool enabled;
    private static bool wallCheck;
    private static bool reportedMissingSight, reportedFirstRay, reportedCoverage, reportedMissingPath;
    private static readonly float[] Depths = { .15f, .4f, .7f, .98f };

    internal static void Init(Harmony harmony)
    {
        try
        {
            var begin = AccessTools.DeclaredMethod(typeof(AIController), "StartUnitTurn", Type.EmptyTypes);
            var plan = AccessTools.DeclaredMethod(typeof(AIController), "PrePlanMovement",
                new[] { typeof(Vector3), typeof(MoverBase.MovementRule) });
            if (begin == null || begin.IsStatic || begin.ReturnType != typeof(void)
                || plan == null || plan.IsStatic || plan.ReturnType != typeof(bool))
                throw new MissingMethodException("Unexpected AI turn or movement signature.");

            harmony.Patch(begin, prefix: new HarmonyMethod(typeof(HuntRetry), nameof(BeforeTurn)));
            harmony.Patch(plan, prefix: new HarmonyMethod(typeof(HuntRetry), nameof(BeforePlan)));
            enabled = true;
            Plugin.Log.LogInfo("HuntRetry installed for stationary hunt starts.");
        }
        catch (Exception e) { Disable(e); }
        if (!enabled) return;
        try
        {
            var select = AccessTools.DeclaredMethod(typeof(AIRepositionPlanner),
                "GetTacticRepositionPlannerPossiblePosition", new[] { typeof(int) });
            if (select == null || select.IsStatic || select.ReturnType != typeof(RepositionOption))
                throw new MissingMethodException("Unexpected hunt option signature.");
            harmony.Patch(select, prefix: new HarmonyMethod(typeof(HuntRetry), nameof(BeforeSelection)));
            wallCheck = true;
            Plugin.Log.LogInfo("HuntRetry installed visible wall and search coverage checks for new hunt moves.");
        }
        catch (Exception e) { DisableWallCheck(e); }
    }

    private static void BeforeTurn(AIController __instance)
    {
        pending = IntPtr.Zero;
        if (!enabled) return;
        try
        {
            start = __instance.transform.position;
            pending = __instance.Pointer;
        }
        catch (Exception e) { Disable(e); }
    }

    private static bool SamePoint(Vector3 a, Vector3 b)
        => (a - b).sqrMagnitude <= PositionTolerance * PositionTolerance;

    private static bool Matches(GameMonsterEventModel row, long type, long owner)
        => row != null && row.EventType == type && row.GameMonsterId == owner && row.EventResolved == 0;

    private static Vector3 Position(GameMonsterEventModel row) => new(row.X, row.Y, row.Z);

    private static bool Ordinary(AIController ai)
        => !ai.IsBehaviorAlly() && !ai.IsHeadHunter() && !ai.IsVIPHunter()
            && !ai.IsBehaviorVIP() && !ai.IsBehaviorProtectVIP() && !ai.IsBehaviorRunOnceAlerted();

    // A count of sampled walkable points, not a distance score. "New" compares
    // with this guard's view when the game creates the move, without history.
    private readonly record struct Coverage(int Visible, int New)
    {
        public override string ToString() => $"{Visible}/36 visible, {New} new";
    }

    // [measured] GameAssembly.dll, AIEventsResponseDispatcher.CreateHuntMoveEvent
    // (0x1810D880E-882D) reads option zero before replacing its event. Change
    // only that read. Never reorder the shared list or roll more candidates.
    private static void BeforeSelection(AIRepositionPlanner __instance, ref int __0)
    {
        if (!wallCheck || __0 != 0) return;
        try
        {
            var options = __instance.tacticRepositionPlanner?.PossiblePositions;
            if (options == null || options.Count == 0) return;
            var first = options[0];
            // CalculateHuntWeightsForPosition assigns this label at 0x181159EA4.
            if (first == null || first.DisplayName != "Hunting.") return;
            var ai = __instance.ai;
            if (!ai || ai.IsFlying() || !Ordinary(ai) || !ai.CanMove() || ai.IsUnitInSmokeArea()) return;
            var dispatcher = ai.eventsResponseDispatcher;
            var unit = ai.MonsterModel;
            if (unit == null || dispatcher?.repositionPlanner?.Pointer != __instance.Pointer) return;
            var target = dispatcher.ReadGameMonsterEvent(HuntTarget);
            if (!Matches(target, HuntTarget, unit.Id)) return;

            var cone = ai.UnitSightCone;
            if (!cone)
            {
                ReportMissingSight("no sight cone");
                return;
            }
            int walls = LayerMask.NameToLayer("Walls"), mask = cone.RayCastSightStealthMask.value;
            if (walls < 0 || (mask & (1 << walls)) == 0)
            {
                ReportMissingSight($"Walls layer {walls} outside sight mask {mask}");
                return;
            }
            float range = MathF.Min(ai.SightDistance, cone.FieldOfViewDistance);
            float angle = cone.FieldOfView;
            var filter = ai.NavMeshFindPathFilter;
            if (!(range > 0 && angle > 0 && angle <= 360) || filter == null)
            {
                ReportMissingSight($"range {range}, angle {angle}, navigation filter present {filter != null}");
                return;
            }
            var origin = ai.transform.position;
            var offset = CharacterTransforms.GetAttackOriginOffeset();
            var eye = origin + offset;
            var facing = cone.transform.forward;
            facing.y = 0;
            facing = facing.normalized;
            float limit = MathF.Cos(angle * MathF.PI / 360f);
            int agent = filter.agentTypeID, areas = filter.areaMask;
            NavMeshPath route = null;

            bool HeadsIntoVisibleWall(Vector3 point)
            {
                var travel = point - origin;
                float distance = travel.magnitude;
                if (!(distance >= 1 && distance <= range && MathF.Abs(travel.y) <= FloorTolerance))
                    return false;
                var flat = travel;
                flat.y = 0;
                if (Vector3.Dot(facing, flat.normalized) < limit ||
                    NavMesh.RaycastFilter(origin, point, out _, agent, areas))
                    return false;

                var direction = travel.normalized;
                bool blocked = Physics.Raycast(eye, direction, out var hit, distance + WallClearance, mask);
                if (!reportedFirstRay)
                {
                    reportedFirstRay = true;
                    Plugin.Log.LogInfo($"HuntRetry first wall check from {eye} toward {point}, hit {blocked}.");
                }
                if (!blocked || !hit.collider) return false;
                return hit.collider.gameObject.layer == walls
                    && hit.distance <= range && hit.distance >= distance - PositionTolerance
                    && Vector3.Dot(direction, hit.normal) <= -HeadOn;
            }

            Coverage? Estimate(Vector3 point)
            {
                if (facing.sqrMagnitude < .99f || SamePoint(point, origin) ||
                    !NavMesh.SamplePositionFilter(point, out var end, FloorTolerance, agent, areas)) return null;

                // [measured] MoverOrder.GetEndingRotation (0x18108C503-670)
                // projects the last leg onto XZ when rotation is not forced.
                // Estimate it without changing the unit's mover or live path.
                var leg = end.m_Position - origin;
                if (NavMesh.RaycastFilter(origin, end.m_Position, out _, agent, areas))
                {
                    route ??= new NavMeshPath();
                    if (!NavMesh.CalculatePath(origin, end.m_Position, filter, route)
                        || route.status != NavMeshPathStatus.PathComplete) return null;
                    var corners = route.corners;
                    if (corners == null || corners.Length < 2) return null;
                    leg = corners[corners.Length - 1] - corners[corners.Length - 2];
                }
                leg.y = 0;
                if (leg.sqrMagnitude <= .01f) return null;

                float heading = MathF.Atan2(leg.z, leg.x);
                var after = end.m_Position + offset;
                int visible = 0, fresh = 0;
                for (int i = -4; i <= 4; i++)
                {
                    float bearing = heading + i * angle * MathF.PI / (180f * 9);
                    var direction = new Vector3(MathF.Cos(bearing), 0, MathF.Sin(bearing));
                    foreach (float depth in Depths)
                    {
                        var probe = end.m_Position + direction * (range * depth);
                        if (!NavMesh.SamplePositionFilter(probe, out var floor, FloorTolerance, agent, areas)) continue;
                        var sample = floor.m_Position + offset;
                        var ray = sample - after;
                        if (ray.magnitude > range || Physics.Raycast(after, ray.normalized, out _, ray.magnitude, mask))
                            continue;
                        visible++;
                        var prior = sample - eye;
                        var flat = prior;
                        flat.y = 0;
                        if (prior.magnitude > range || Vector3.Dot(facing, flat.normalized) < limit
                            || Physics.Raycast(eye, prior.normalized, out _, prior.magnitude, mask)) fresh++;
                    }
                }
                return new Coverage(visible, fresh);
            }

            var original = first.position;
            bool wall = HeadsIntoVisibleWall(original);
            var before = Estimate(original);
            if (!before.HasValue && !reportedMissingPath && !SamePoint(origin, original))
            {
                reportedMissingPath = true;
                Plugin.Log.LogWarning("HuntRetry could not sample an arrival path. Using only the visible wall check.");
            }
            if (before.HasValue && !reportedCoverage)
            {
                reportedCoverage = true;
                Plugin.Log.LogInfo($"HuntRetry first coverage estimate at {original}, {before}.");
            }
            if (!wall && (!before.HasValue || (before.Value.Visible > 1 && before.Value.New > 0))) return;
            string reason = wall ? "Visible wall" : before.Value.Visible <= 1 ? "Almost no walkable view" : "No new view";
            var anchor = Position(target);
            // The native shortlist defines the hunt area. A move around a corner
            // or outside the current cone is still a valid search destination.
            for (int i = 1; i < options.Count; i++)
            {
                var candidate = options[i];
                if (candidate == null || candidate.DisplayName != "Hunting." || candidate.FinalWeight < 0) continue;
                var point = candidate.position;
                if (SamePoint(point, origin) || SamePoint(point, original) || HeadsIntoVisibleWall(point)) continue;
                var next = Estimate(point);
                if (!next.HasValue || next.Value.Visible < 4 || next.Value.New < 2) continue;
                // Avoid trading a broad but familiar view for a narrow sliver.
                if (!wall && 4 * next.Value.Visible < 3 * before.Value.Visible) continue;
                __0 = i;
                ai.AddTurnLog($"HuntRetry) {reason} at {original} ({before?.ToString() ?? "unknown"}), " +
                    $"using option {i} at {point} ({next}), target {anchor}.");
                return;
            }
            ai.AddTurnLog($"HuntRetry) {reason} at {original} ({before?.ToString() ?? "unknown"}), " +
                $"no clear alternative, target {anchor}.");
        }
        catch (Exception e) { DisableWallCheck(e); }
    }

    private static void DisableWallCheck(Exception e)
    {
        wallCheck = false;
        Plugin.Log.LogError("HuntRetry visible wall check disabled after an error. " + e);
    }

    private static void ReportMissingSight(string reason)
    {
        if (reportedMissingSight) return;
        reportedMissingSight = true;
        Plugin.Log.LogWarning($"HuntRetry skipped a wall check ({reason}). Keeping the original destination.");
    }

    private static void BeforePlan(AIController __instance, ref Vector3 __0)
    {
        if (!enabled || pending == IntPtr.Zero) return;
        try
        {
            var ai = __instance;
            if (ai.Pointer != pending || ai.UnitTurnState != CombatTurnState.Active
                || ai.CurrentUnitAIState != AIController.AiCurrentState.Hunting) return;

            // Only the first hunt plan for this turn can retry, even if the planner
            // fails, picks the same point again or re-enters during event dispatch.
            pending = IntPtr.Zero;
            if (ai.TurnFlagHasMoved || ai.HasHuntedThisTurn || !SamePoint(start, __0)
                || !SamePoint(start, ai.transform.position) || ai.UnitMover == null || ai.UnitMover.IsActive
                || !ai.CanMove() || !Ordinary(ai)) return;

            var points = ai.UnitActionPoints;
            var unit = ai.MonsterModel;
            var events = ai.eventsResponseDispatcher;
            if (points == null || points.TurnInitiative <= 0 || !points.CheckActionOrMovePoints()
                || unit == null || unit.HuntTurns <= 0 || events == null) return;
            var move = events.ReadGameMonsterEvent(HuntMove);
            if (!Matches(move, HuntMove, unit.Id) || !SamePoint(__0, Position(move))
                || !Matches(events.ReadGameMonsterEvent(HuntTarget), HuntTarget, unit.Id)) return;

            // The native helper returns false before replacing any event. On success
            // it cancels the matching move and registers its replacement. Passing
            // the remaining turns avoids requesting a fresh hunt duration.
            long remaining = unit.HuntTurns;
            if (!events.CreateHuntMoveEvent(remaining))
            {
                ai.AddTurnLog("HuntRetry) No native hunt option. Keeping the original destination.");
                return;
            }
            var replacement = events.ReadGameMonsterEvent(HuntMove);
            if (!Matches(replacement, HuntMove, unit.Id) || replacement.Pointer == move.Pointer)
                throw new InvalidOperationException("Could not confirm the replacement hunt move.");

            // Update continues through its normal path calculation, interruption
            // prediction, movement and end-of-hunt bookkeeping.
            __0 = Position(replacement);
            ai.AddTurnLog($"HuntRetry) One retry from {start} to {__0}, hunt turns {remaining}.");
        }
        catch (Exception e) { Disable(e); }
    }

    private static void Disable(Exception e)
    {
        enabled = false;
        pending = IntPtr.Zero;
        Plugin.Log.LogError("HuntRetry disabled after an error. " + e);
    }
}
