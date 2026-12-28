using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace CKFHardMode
{
    internal static class CombatVisibility
    {
        private const string PlayerController = "RPG.Control.PlayerController";
        private static PropertyInfo pointer, iteratorState, iteratorManager, turnState, isPet, firstTurn;
        private static MethodInfo commitAlarm;
        private static object turnEnd;
        private static readonly HashSet<string> warnings = new();

        // The command queue runs one new-turn coroutine at a time. Its first
        // MoveNext saves sightings and yields. Its second ticks effects.
        [ThreadStatic] private static Round pending;
        [ThreadStatic] private static Round active;

        private sealed class Round
        {
            internal readonly IntPtr Iterator;
            internal readonly List<object> Players = new();
            internal bool Collecting = true;

            internal Round(IntPtr iterator) => Iterator = iterator;
        }

        internal static void InitWitnessReports(Harmony harmony)
        {
            var game = RequireType("RPG.Core.GameManager");
            var iterator = game.GetNestedTypes(AccessTools.all).Single(type =>
                type.Name.StartsWith("_OnEvent_NewTurnCommand_d__", StringComparison.Ordinal));
            var db = RequireType("RPG.Database.GameDb");
            var player = RequireType(PlayerController);
            var moveNext = RequireMethod(iterator, "MoveNext", typeof(bool));
            var purgeEffects = RequireMethod(db, "PurgeGameMonsterEffect", typeof(int));
            commitAlarm = RequireMethod(player, "UpdateCurrentTurnAlarmLevel", typeof(void));
            pointer = RequireProperty(RequireType("Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase"),
                "Pointer", typeof(IntPtr));
            iteratorState = RequireProperty(iterator, "__1__state", typeof(int));
            iteratorManager = RequireProperty(iterator, "__4__this", game);
            var gameTurnState = game.GetNestedType("GameTurnState", AccessTools.all)
                ?? throw new MissingMemberException(game.FullName, "GameTurnState");
            turnState = RequireProperty(game, "TurnState", gameTurnState);
            turnEnd = Enum.Parse(gameTurnState, "TurnEnd");

            harmony.Patch(moveNext, prefix: Hook(nameof(BeginStep)), finalizer: Hook(nameof(EndStep)));
            harmony.Patch(purgeEffects, prefix: Hook(nameof(AfterEffectTicks)));
            harmony.Patch(commitAlarm, prefix: Hook(nameof(DeferAlarmCommit)));
            Plugin.Log.LogInfo("CombatVisibility: post-damage witness report hooks installed.");
        }

        internal static void InitPetRecovery(Harmony harmony)
        {
            var player = RequireType(PlayerController);
            isPet = RequireProperty(player, "IsPet", typeof(bool));
            firstTurn = RequireProperty(player, "TurnFlagFirstTurn", typeof(bool), writable: true);
            var commit = RequireMethod(player, "UpdateCurrentTurnAlarmLevel", typeof(void));
            harmony.Patch(commit, postfix: Hook(nameof(RearmPetRecovery)));
            Plugin.Log.LogInfo("CombatVisibility: pet visibility recovery hook installed.");
        }

        private static void BeginStep(object __instance, out Round __state)
        {
            __state = active;
            active = null;
            try
            {
                var address = (IntPtr)pointer.GetValue(__instance);
                if ((int)iteratorState.GetValue(__instance) == 0)
                {
                    var manager = iteratorManager.GetValue(__instance);
                    // Opening a room uses this coroutine too, without ticking effects.
                    pending = Equals(turnState.GetValue(manager), turnEnd) ? new Round(address) : null;
                }
                if (pending?.Iterator == address) active = pending;
            }
            catch (Exception error) { WarnOnce("reading the new-turn coroutine", error); }
        }

        private static bool DeferAlarmCommit(object __instance)
        {
            if (active is not { Collecting: true } round) return true;
            round.Players.Add(__instance);
            return false;
        }

        private static void AfterEffectTicks()
        {
            // The coroutine purges expired monster effects after both damage
            // loops and before it processes security reports or starts turns.
            if (active is { Collecting: true } round) CommitReports(round);
        }

        private static Exception EndStep(Round __state, bool __result, Exception __exception)
        {
            var round = active;
            active = __state;
            if (round == null || (__result && __exception == null)) return __exception;

            if (ReferenceEquals(round, pending)) pending = null;
            if (round.Collecting && round.Players.Count > 0)
            {
                WarnOnce("finishing the turn without the expected effect purge", __exception);
                CommitReports(round);
            }
            return __exception;
        }

        private static void CommitReports(Round round)
        {
            // Re-enter the stock method with its pending per-enemy reports
            // intact. The native code checks which of those witnesses are alive.
            round.Collecting = false;
            foreach (var player in round.Players)
            {
                try { commitAlarm.Invoke(player, null); }
                catch (Exception error) { WarnOnce("saving a deferred witness report", error); }
            }
            round.Players.Clear();
        }

        private static void RearmPetRecovery(object __instance)
        {
            // Pets spend this flag in StartUnitTurn just like mercs, but their
            // separate EndPetUnitTurn does not re-arm it. The round commit runs
            // for the whole player list, including deployed pets.
            try
            {
                if ((bool)isPet.GetValue(__instance) && !(bool)firstTurn.GetValue(__instance))
                    firstTurn.SetValue(__instance, true);
            }
            catch (Exception error) { WarnOnce("re-arming a pet's visibility check", error); }
        }

        private static Type RequireType(string name) => AccessTools.TypeByName(name)
            ?? throw new TypeLoadException(name);

        private static MethodInfo RequireMethod(Type type, string name, Type result, params Type[] parameters)
        {
            var method = AccessTools.Method(type, name, parameters);
            return method?.ReturnType == result && !method.IsStatic ? method
                : throw new MissingMethodException(type.FullName, name);
        }

        private static PropertyInfo RequireProperty(Type type, string name, Type valueType, bool writable = false)
        {
            var property = type.GetProperty(name, AccessTools.all);
            return property != null && property.PropertyType == valueType && property.CanRead
                && (!writable || property.CanWrite) ? property : throw new MissingMemberException(type.FullName, name);
        }

        private static HarmonyMethod Hook(string name) => new(typeof(CombatVisibility), name);

        private static void WarnOnce(string operation, Exception error)
        {
            lock (warnings)
                if (warnings.Add(operation))
                    Plugin.Log.LogWarning($"CombatVisibility: {operation}. {error?.GetBaseException().Message}");
        }
    }
}
