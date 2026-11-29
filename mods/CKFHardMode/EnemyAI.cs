using System;
using System.Reflection;
using HarmonyLib;

namespace CKFHardMode
{
    internal static class EnemyAI
    {
        private static bool replanEnabled, pursuitEnabled;
        private static PropertyInfo activity, turnState, alarm, actionPoints, initiative,
            enemyOfDispatcher, enemyOfPlanner, dispatcher, game, players, playerCount, playerAt,
            targetCount, targetAt, plannedReposition, pointer;
        private static MethodInfo spotted, canMove, canSpend, canSee, validateAttack,
            isHunter, isVipHunter, isVip, isBodyguard,
            runsWhenAlerted, turnLog;
        private static object planning;
        private static int patrol, chasing, hunting, spottedLevel;

        // The game has one active unit turn. Keep at most one sighting for it,
        // including after the extra pass, so repeated sight checks cannot extend the turn.
        private static IntPtr sighting;
        private static bool passGranted, passUsed;

        internal static void Init(Harmony harmony)
        {
            if (!Slices.On("EnemyAI"))
            {
                Plugin.Log.LogInfo(Slices.OffBecause("EnemyAI", "enemy planning uses the stock rules."));
                return;
            }

            var ai = RequireType("RPG.Control.AIController");
            canMove = RequireMethod(ai, "CanMove");
            turnLog = RequireMethod(ai, "AddTurnLog", typeof(string));
            InitReplan(harmony, ai);
            InitPursuit(harmony, ai);
        }

        private static void InitReplan(Harmony harmony, Type ai)
        {
            try
            {
                var events = RequireType("RPG.Control.AIEventsResponseDispatcher");
                var merc = RequireType("RPG.Control.PlayerController");
                var manager = RequireType("RPG.Core.GameManager");
                var points = RequireType("RPG.Core.ActionPoints");
                var proxy = RequireType("Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase");
                pointer = RequireProperty(proxy, "Pointer");
                activity = RequireProperty(ai, "CurrentUnitAIState");
                if (activity.GetSetMethod(true) == null)
                    throw new MissingMethodException(ai.FullName, "set_CurrentUnitAIState");
                planning = Enum.Parse(activity.PropertyType, "Planning");
                patrol = ActivityCode("Patrol");
                chasing = ActivityCode("Chasing");
                hunting = ActivityCode("Hunting");
                turnState = RequireProperty(ai, "UnitTurnState");
                alarm = RequireProperty(ai, "UnitAlarmLevel");
                spottedLevel = Convert.ToInt32(Enum.Parse(alarm.PropertyType, "Spotted"));
                actionPoints = RequireProperty(ai, "UnitActionPoints");
                initiative = RequireProperty(points, "TurnInitiative");
                canSpend = RequireMethod(points, "CheckActionOrMovePoints");
                canSee = RequireMethod(ai, "IsTargetVisible", merc, typeof(bool));
                enemyOfDispatcher = RequireProperty(events, "ai");
                dispatcher = RequireProperty(ai, "eventsResponseDispatcher");
                game = RequireProperty(manager, "In");
                players = RequireProperty(manager, "PlayerList");
                playerCount = RequireProperty(players.PropertyType, "Count");
                playerAt = RequireProperty(players.PropertyType, "Item", typeof(int));
                spotted = RequireMethod(events, "CreateSpottedEvent", merc);
                var startTurn = RequireMethod(ai, "StartUnitTurn");
                var readyToEnd = RequireMethod(ai, "ReadyToEndTurn");
                var enterPlanning = RequireMethod(ai, "PlannerExecuteTalentInvestigateAction");

                harmony.Patch(startTurn, prefix: Hook(nameof(BeforeStartTurn)));
                harmony.Patch(spotted, postfix: Hook(nameof(AfterSpot)));
                harmony.Patch(readyToEnd, postfix: Hook(nameof(AfterReadyToEnd)));
                harmony.Patch(enterPlanning, prefix: Hook(nameof(BeforeInvestigateTalent)));
                replanEnabled = true;
                Plugin.Log.LogInfo("EnemyAI: mid-turn sighting hooks installed.");
            }
            catch (Exception e) { ReplanFailed(e); }
        }

        private static void InitPursuit(Harmony harmony, Type ai)
        {
            try
            {
                var planner = RequireType("RPG.Control.AIRepositionPlanner");
                var entity = RequireType("RPG.Core.ICombatEntity");
                var reposition = AccessTools.Method(planner, "PlannerExecuteReposition")
                    ?? throw new MissingMethodException(planner.FullName, "PlannerExecuteReposition");
                var parameters = reposition.GetParameters();
                if (parameters.Length != 5 || parameters[1].ParameterType != typeof(bool)
                    || parameters[2].ParameterType != typeof(bool)
                    || parameters[3].ParameterType != typeof(float)
                    || parameters[4].ParameterType != typeof(bool))
                    throw new InvalidOperationException("Unexpected PlannerExecuteReposition signature.");
                var targets = parameters[0].ParameterType;
                targetCount = RequireProperty(targets, "Count");
                targetAt = RequireProperty(targets, "Item", typeof(int));
                if (targetAt.PropertyType != entity)
                    throw new InvalidOperationException("Unexpected reposition target type.");
                enemyOfPlanner = RequireProperty(planner, "ai");
                plannedReposition = RequireProperty(planner, "PlannedRepositionedThisTurn");
                validateAttack = RequireMethod(ai, "ValidateAttack", entity);
                isHunter = RequireMethod(ai, "IsHeadHunter");
                isVipHunter = RequireMethod(ai, "IsVIPHunter");
                isVip = RequireMethod(ai, "IsBehaviorVIP");
                isBodyguard = RequireMethod(ai, "IsBehaviorProtectVIP");
                runsWhenAlerted = RequireMethod(ai, "IsBehaviorRunOnceAlerted");

                harmony.Patch(reposition, prefix: Hook(nameof(BeforeReposition)));
                pursuitEnabled = true;
                Plugin.Log.LogInfo("EnemyAI: pursuit hook installed.");
            }
            catch (Exception e) { PursuitFailed(e); }
        }

        private static void BeforeStartTurn()
        {
            sighting = IntPtr.Zero;
            passGranted = false;
            passUsed = false;
        }

        private static void AfterSpot(object __instance, object __0)
        {
            if (!replanEnabled || __0 == null) return;
            try
            {
                var ai = enemyOfDispatcher.GetValue(__instance);
                RememberSight(ai);
            }
            catch (Exception e) { ReplanFailed(e); }
        }

        private static void AfterReadyToEnd(object __instance, ref bool __result)
        {
            if (!replanEnabled || !__result || passUsed) return;
            try
            {
                var ai = __instance;
                if (!IsActiveTurn(ai)) return;
                var state = activity.GetValue(ai);
                bool travelling = IsTravelState(ai);
                if ((!travelling && !Equals(state, planning)) || !HasSpendableMovement(ai)) return;

                var owner = (IntPtr)pointer.GetValue(ai);
                if (owner == IntPtr.Zero) return;
                // ReadyToEndTurn precedes the normal visibility check. Give a
                // stopped patrol its merc sight check while move points remain.
                if (sighting != owner && travelling) CheckForMerc(ai);
                if (!replanEnabled || sighting != owner || !HasSpendableMovement(ai)) return;

                if (travelling) activity.SetValue(ai, planning);
                passGranted = true;
                __result = false;
            }
            catch (Exception e) { ReplanFailed(e); }
        }

        private static void CheckForMerc(object ai)
        {
            var manager = game.GetValue(null);
            var list = manager == null ? null : players.GetValue(manager);
            var response = dispatcher.GetValue(ai);
            if (list == null || response == null) return;
            int count = (int)playerCount.GetValue(list);
            for (int i = 0; i < count; i++)
            {
                var merc = playerAt.GetValue(list, new object[] { i });
                if (merc == null || !(bool)canSee.Invoke(ai, new[] { merc, (object)false })) continue;
                spotted.Invoke(response, new[] { merc });
                RememberSight(ai);
                return;
            }
        }

        private static void RememberSight(object ai)
        {
            if (IsActiveTurn(ai) && IsTravelState(ai)
                && Convert.ToInt32(alarm.GetValue(ai)) >= spottedLevel)
                sighting = (IntPtr)pointer.GetValue(ai);
        }

        // AIController.Update calls this after entering Planning and checking
        // the scheduler. Leave the allowance pending while a delay or queue blocks entry.
        private static void BeforeInvestigateTalent(object __instance)
        {
            if (!replanEnabled || !passGranted || passUsed) return;
            try
            {
                if (!IsActiveTurn(__instance) || !Equals(activity.GetValue(__instance), planning)
                    || sighting != (IntPtr)pointer.GetValue(__instance)) return;
                passUsed = true;
                WriteTurnLog(__instance, "Mid-turn merc sighting kept one planning pass for remaining movement points.");
            }
            catch (Exception e) { ReplanFailed(e); }
        }

        private static void BeforeReposition(object __instance, object __0, ref bool __1, ref bool __4)
        {
            if (!pursuitEnabled || __0 == null || __4) return;
            try
            {
                if ((bool)plannedReposition.GetValue(__instance)) return;
                int count = (int)targetCount.GetValue(__0);
                if (count == 0) return;
                var ai = enemyOfPlanner.GetValue(__instance);
                if (ai == null || !Call(canMove, ai) || Call(isHunter, ai) || Call(isVipHunter, ai)
                    || Call(isVip, ai) || Call(isBodyguard, ai) || Call(runsWhenAlerted, ai)) return;
                for (int i = 0; i < count; i++)
                {
                    var target = targetAt.GetValue(__0, new object[] { i });
                    if (i == 0 && target == null) return;
                    if (target != null && (bool)validateAttack.Invoke(ai, new[] { target })) return;
                }

                WriteTurnLog(ai, "No valid shot. Trying to advance along the navigation path.");
                __1 = true; // fullMove
                __4 = true; // advanceAlongPath
            }
            catch (Exception e) { PursuitFailed(e); }
        }

        // AIController.Update uses UnitTurnState == 1 for the active enemy
        // turn. The sighting dispatcher also runs off-turn, so check the owner.
        private static bool IsActiveTurn(object ai)
            => ai != null && Convert.ToInt32(turnState.GetValue(ai)) == 1;

        private static bool IsTravelState(object ai)
        {
            int state = Convert.ToInt32(activity.GetValue(ai));
            return state == patrol || state == chasing || state == hunting;
        }

        private static bool HasSpendableMovement(object ai)
        {
            var points = actionPoints.GetValue(ai);
            return points != null && (long)initiative.GetValue(points) > 0
                && Call(canSpend, points) && Call(canMove, ai);
        }

        private static void ReplanFailed(Exception e)
        {
            replanEnabled = false;
            Plugin.Log.LogError("EnemyAI: mid-turn replanning disabled after an error. " + e);
        }

        private static void PursuitFailed(Exception e)
        {
            pursuitEnabled = false;
            Plugin.Log.LogError("EnemyAI: path pursuit disabled after an error. " + e);
        }

        private static MethodInfo RequireMethod(Type type, string name, params Type[] parameters)
            => AccessTools.Method(type, name, parameters) ?? throw new MissingMethodException(type.FullName, name);

        private static Type RequireType(string name)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(name, throwOnError: false);
                if (type != null) return type;
            }
            throw new TypeLoadException(name);
        }

        private static PropertyInfo RequireProperty(Type type, string name, params Type[] index)
            => type.GetProperty(name, AccessTools.all, null, null, index, null)
                ?? throw new MissingMemberException(type.FullName, name);

        private static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(EnemyAI), name);
        private static int ActivityCode(string name) => Convert.ToInt32(Enum.Parse(activity.PropertyType, name));
        private static bool Call(MethodInfo method, object instance) => (bool)method.Invoke(instance, null);
        private static void WriteTurnLog(object ai, string message)
            => turnLog.Invoke(ai, new object[] { "Hard Mode) " + message });
    }
}
