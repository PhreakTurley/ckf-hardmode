using System;
using System.Reflection;
using HarmonyLib;

namespace CKFHardMode
{
    internal static partial class EnemyAI
    {
        private static bool replanEnabled, pursuitEnabled;
        private static PropertyInfo activity, turnState, alarm, actionPoints, initiative,
            enemyOfDispatcher, enemyOfPlanner,
            targetCount, targetAt, plannedReposition, pointer, sightBuilding, sightCone,
            sightRange, sightProgress, sightSpeed, gameTime, unitMover, moverActive;
        private static MethodInfo canMove, canSpend, validateAttack, advanceSightSlider,
            isHunter, isVipHunter, isVip, isBodyguard,
            runsWhenAlerted, turnLog;
        private static object planning;
        private static int patrol, chasing, hunting, spottedLevel;

        // The game has one active unit turn. Protect a queued return to
        // Planning only until the scheduler lets that planning pass begin.
        private static IntPtr pendingPlanning;
        private static bool planningForBody;
        private static IntPtr buildingSighting;
        private static double? confirmationDeadline;
        private static bool endDeferred, sightPlanningStarted;
        // CalculateSlider smooths the displayed range toward the internal
        // range. Allow it to settle after reaching the maximum travel time.
        private const double SightSliderSettlingSeconds = 1;

        internal static void Init(Harmony harmony)
        {
            var ai = RequireType("RPG.Control.AIController");
            canMove = RequireMethod(ai, "CanMove");
            turnLog = RequireMethod(ai, "AddTurnLog", typeof(string));
            InitReplan(harmony, ai);
            InitPursuit(harmony, ai);
            try { InitAttackAlerts(harmony, ai); }
            catch (Exception e) { Plugin.Log.LogError("EnemyAI: NPC attack alerts could not be installed. " + e); }
            try { EnemyAlertPresentation.Init(harmony, ai); }
            catch (Exception e) { Plugin.Log.LogError("EnemyAI: On Guard label hook could not be installed. " + e); }
        }

        private static void InitReplan(Harmony harmony, Type ai)
        {
            try
            {
                var events = RequireType("RPG.Control.AIEventsResponseDispatcher");
                var merc = RequireType("RPG.Control.PlayerController");
                var points = RequireType("RPG.Core.ActionPoints");
                var proxy = RequireType("Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase");
                var time = RequireType("UnityEngine.Time");
                pointer = RequireProperty(proxy, "Pointer");
                activity = RequireProperty(ai, "CurrentUnitAIState");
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
                enemyOfDispatcher = RequireProperty(events, "ai");
                sightBuilding = RequireProperty(ai, "sightSliderIncreaseThisFrame");
                sightCone = RequireProperty(ai, "UnitSightCone");
                sightRange = RequireProperty(sightCone.PropertyType, "FieldOfViewDistance");
                sightProgress = RequireProperty(sightCone.PropertyType, "SliderViewDistanceInternal");
                sightSpeed = RequireProperty(sightCone.PropertyType, "SliderViewSpeed");
                advanceSightSlider = RequireMethod(ai, "IncreaseSightSliderDistance");
                gameTime = RequireProperty(time, "timeAsDouble");
                unitMover = RequireProperty(ai, "UnitMover");
                moverActive = RequireProperty(unitMover.PropertyType, "IsActive");
                var spotted = RequireMethod(events, "CreateSpottedEvent", merc);
                var startTurn = RequireMethod(ai, "StartUnitTurn");
                var readyToEnd = RequireMethod(ai, "ReadyToEndTurn");
                var enterPlanning = RequireMethod(ai, "PlannerExecuteTalentInvestigateAction");
                var playersVisible = RequireMethod(ai, "CheckPlayersVisible");
                var deadBodiesVisible = RequireMethod(ai, "CheckDeadBodiesVisible");

                harmony.Patch(startTurn, prefix: Hook(nameof(BeforeStartTurn)));
                harmony.Patch(spotted, postfix: Hook(nameof(AfterSpot)));
                harmony.Patch(readyToEnd, postfix: Hook(nameof(AfterReadyToEnd)));
                harmony.Patch(enterPlanning, prefix: Hook(nameof(BeforeInvestigateTalent)));
                harmony.Patch(playersVisible, postfix: Hook(nameof(AfterPlayersVisible)));
                harmony.Patch(deadBodiesVisible, prefix: Hook(nameof(BeforeBodyCheck)),
                    postfix: Hook(nameof(BeforeTravelCompletion)));
                replanEnabled = true;
                Plugin.Log.LogInfo("EnemyAI: merc sighting and body discovery replan hooks installed.");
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
            pendingPlanning = IntPtr.Zero;
            ClearBuildingSight();
            endDeferred = false;
            sightPlanningStarted = false;
        }

        private static void AfterSpot(object __instance, object __0)
        {
            if (!replanEnabled || sightPlanningStarted || __0 == null) return;
            try
            {
                var ai = enemyOfDispatcher.GetValue(__instance);
                if (IsActiveTurn(ai) && IsTravelState(ai)
                    && Convert.ToInt32(alarm.GetValue(ai)) >= spottedLevel)
                    ProtectPlanning(ai, body: false);
            }
            catch (Exception e) { ReplanFailed(e); }
        }

        private static void AfterReadyToEnd(object __instance, ref bool __result)
        {
            if (!replanEnabled || !__result
                || (pendingPlanning == IntPtr.Zero && buildingSighting == IntPtr.Zero)) return;
            try
            {
                if (!HasSpendableMovement(__instance)) return;
                if (!HasPendingPlanning(__instance)
                    && (!HasBuildingSight(__instance) || !CanWaitForConfirmation(__instance))) return;

                // Update checks turn completion before it dispatches either the
                // next visibility sample or the queued planning pass.
                endDeferred = true;
                __result = false;
            }
            catch (Exception e) { ReplanFailed(e); }
        }

        private static void AfterPlayersVisible(object __instance, bool __result)
        {
            if (!replanEnabled || sightPlanningStarted) return;
            try
            {
                if (!IsActiveTurn(__instance) || !IsTravelState(__instance)) return;
                var owner = (IntPtr)pointer.GetValue(__instance);
                // IsTargetVisible sets this flag after a merc passes the real
                // sightline checks, even if the slider has yet to reach them.
                if (!__result && (bool)sightBuilding.GetValue(__instance))
                {
                    if (buildingSighting != owner)
                    {
                        ClearBuildingSight();
                        buildingSighting = owner;
                    }
                }
                else if (buildingSighting == owner)
                    ClearBuildingSight();
            }
            catch (Exception e) { ReplanFailed(e); }
        }

        // An accepted discovery can stop the mover and switch to Planning
        // inside the check. Remember whether this guard was moving on entry.
        private static void BeforeBodyCheck(object __instance, out bool __state)
        {
            __state = false;
            if (!replanEnabled) return;
            try
            {
                if (!IsActiveTurn(__instance) || !IsTravelState(__instance)) return;
                var mover = unitMover.GetValue(__instance);
                __state = mover != null && (bool)moverActive.GetValue(mover);
            }
            catch (Exception e) { ReplanFailed(e); }
        }

        private static void BeforeTravelCompletion(object __instance, bool __state, ref bool __result)
        {
            if (!replanEnabled) return;
            try
            {
                // Only a native positive result can protect a body interruption.
                // The sight-slider fallback below can also set the result to true.
                if (__result)
                {
                    if (__state && Equals(activity.GetValue(__instance), planning))
                        ProtectPlanning(__instance, body: true);
                    return;
                }
                if (buildingSighting == IntPtr.Zero) return;
                if (!HasBuildingSight(__instance) || !(bool)sightBuilding.GetValue(__instance)) return;
                var mover = unitMover.GetValue(__instance);
                if (mover == null || (bool)moverActive.GetValue(mover)
                    || !HasSpendableMovement(__instance) || !CanWaitForConfirmation(__instance)) return;

                // In the travel branches of Update, a true CheckDeadBodiesVisible
                // result exits before the stopped mover can clear the point budget.
                // Run the native slider step from the continuation we are skipping.
                advanceSightSlider.Invoke(__instance, null);
                endDeferred = true;
                __result = true;
            }
            catch (Exception e) { ReplanFailed(e); }
        }

        private static bool HasBuildingSight(object ai)
            => buildingSighting != IntPtr.Zero && IsActiveTurn(ai)
                && buildingSighting == (IntPtr)pointer.GetValue(ai) && IsTravelState(ai);

        private static bool CanWaitForConfirmation(object ai)
        {
            double now = (double)gameTime.GetValue(null);
            if (confirmationDeadline is double deadline) return now < deadline;

            var cone = sightCone.GetValue(ai);
            if (cone == null) return false;
            var speed = (float)sightSpeed.GetValue(cone);
            var range = (float)sightRange.GetValue(cone);
            var progress = (float)sightProgress.GetValue(cone);
            if (!float.IsFinite(speed) || speed <= 0 || !float.IsFinite(range) || range <= 0
                || !float.IsFinite(progress) || !double.IsFinite(now)) return false;

            // Budget the trip to the cone's outer edge using Unity's scaled
            // clock, the same time base used by the slider's deltaTime.
            confirmationDeadline = now + Math.Max(0, (double)range - progress) / speed
                + SightSliderSettlingSeconds;
            WriteTurnLog(ai, "Holding turn while a merc sighting is building.");
            return true;
        }

        private static void ClearBuildingSight()
        {
            buildingSighting = IntPtr.Zero;
            confirmationDeadline = null;
        }

        private static void ProtectPlanning(object ai, bool body)
        {
            pendingPlanning = (IntPtr)pointer.GetValue(ai);
            planningForBody = body;
            ClearBuildingSight();
        }

        // Update also calls this in Chasing. Consume the request only in
        // Planning, even if the game got there without a deferral.
        private static void BeforeInvestigateTalent(object __instance)
        {
            try
            {
                if (!HasPendingPlanning(__instance)) return;
                pendingPlanning = IntPtr.Zero;
                if (!planningForBody) sightPlanningStarted = true;
                if (endDeferred)
                    WriteTurnLog(__instance, planningForBody
                        ? "Deferred turn end until planning began after a mid-turn body discovery."
                        : "Deferred turn end until planning began after a mid-turn merc sighting.");
                endDeferred = false;
            }
            catch (Exception e) { ReplanFailed(e); }
        }

        private static bool HasPendingPlanning(object ai)
            => replanEnabled && pendingPlanning != IntPtr.Zero && IsActiveTurn(ai)
                && pendingPlanning == (IntPtr)pointer.GetValue(ai)
                && Equals(activity.GetValue(ai), planning);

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
