extern alias GameUnity;

using System;
using GameUnity::UnityEngine;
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
    private static IntPtr pending;
    private static Vector3 start;
    private static bool enabled;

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
                || !ai.CanMove() || ai.IsBehaviorAlly() || ai.IsHeadHunter() || ai.IsVIPHunter()
                || ai.IsBehaviorVIP() || ai.IsBehaviorProtectVIP() || ai.IsBehaviorRunOnceAlerted()) return;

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
