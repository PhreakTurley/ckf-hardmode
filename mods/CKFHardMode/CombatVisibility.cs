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
        private static PropertyInfo ownerPets, petId, saveInstance, dataLayer, gameDb, playerCharacter, characterAlarm;
        private static MethodInfo readSavedCharacter, updateSavedCharacter, readCachedPlayer, isPetCharacter;
        private static ListShape petLinks;
        private static long hiddenAlarm;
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
            var model = RequireType("RPG.Control.PlayerModel");
            var character = RequireType("RPG.Database.Models.GameCharacterModel");
            var link = RequireType("RPG.Database.Models.GamePetModel");
            var save = RequireType("RPG.Core.SaveManager");
            var dac = RequireType("RPG.Saving.DataLayer");
            var db = RequireType("RPG.Database.GameDb");
            var preamble = RequireType("Screen_MissionPreamble");
            var topUpPets = RequireMethod(preamble, "TopUpLinkedPetHitPoints", typeof(void), model);

            var links = RequireType("Il2CppSystem.Collections.Generic.List`1").MakeGenericType(link);
            ownerPets = RequireProperty(model, "Pets", links);
            petLinks = ListShape.For(links);
            if (!petLinks.Usable) throw new MissingMemberException(links.FullName, "Count/Item");
            petId = RequireProperty(link, "PetCharacterId", typeof(long));
            saveInstance = RequireProperty(save, "In", save);
            dataLayer = RequireProperty(save, "Dac", dac);
            gameDb = RequireProperty(dac, "GameDBI", db);
            playerCharacter = RequireProperty(model, "CharacterModel", character);
            characterAlarm = RequireProperty(character, "CharacterAlarmLevel", typeof(long), writable: true);
            var alarm = player.GetNestedType("CharacterAlarmLevel", AccessTools.all)
                ?? throw new MissingMemberException(player.FullName, "CharacterAlarmLevel");
            hiddenAlarm = Convert.ToInt64(Enum.Parse(alarm, "NeverSeen"));
            readCachedPlayer = RequireMethod(save, "ReadCharacterById", model, typeof(long));
            readSavedCharacter = RequireMethod(db, "ReadGameCharacter", character, typeof(long));
            updateSavedCharacter = RequireMethod(db, "UpdateGameCharacter", typeof(bool), character);
            isPetCharacter = RequireMethod(character, "IsPet", typeof(bool));

            harmony.Patch(topUpPets, postfix: Hook(nameof(ResetLinkedPetDetection)));
            harmony.Patch(commit, postfix: Hook(nameof(RearmPetRecovery)));
            Plugin.Log.LogInfo("CombatVisibility: pet mission-start reset and visibility recovery hooks installed.");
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

        private static void ResetLinkedPetDetection(object __0)
        {
            // ReadyMission resets the starting roster's alarm and calls the health
            // top-up for its owners. Packed pets are linked here even when off-roster.
            // Clear their saved alarm in this same setup pass before SpawnPet reads it.
            try
            {
                if (__0 == null || ownerPets.GetValue(__0) is not object links) return;
                if (!petLinks.TryCount(links, out var count))
                    throw new InvalidOperationException("Could not count the linked pets.");
                if (count == 0) return;

                var save = saveInstance.GetValue(null) ?? throw new InvalidOperationException("No active save manager.");
                var dac = dataLayer.GetValue(save) ?? throw new InvalidOperationException("No active data layer.");
                var db = gameDb.GetValue(dac) ?? throw new InvalidOperationException("No active GameDb.");
                for (int i = 0; i < count; i++)
                {
                    long id = 0;
                    try
                    {
                        var link = petLinks.At(links, i) ?? throw new InvalidOperationException("Could not read a pet link.");
                        id = (long)petId.GetValue(link);
                        if (id > 0) ResetPetAlarm(save, db, id);
                    }
                    catch (Exception error) { WarnOnce($"resetting mission-start detection for pet {id} (link {i})", error); }
                }
            }
            catch (Exception error) { WarnOnce("resetting mission-start detection for linked pets", error); }
        }

        private static void ResetPetAlarm(object save, object db, long id)
        {
            var args = new object[] { id };
            var row = readSavedCharacter.Invoke(db, args) ?? throw new InvalidOperationException("No saved character row.");
            if (!(bool)isPetCharacter.Invoke(row, null)) return;
            var cachedPlayer = readCachedPlayer.Invoke(save, args) ?? throw new InvalidOperationException("No cached player.");
            var cachedRow = playerCharacter.GetValue(cachedPlayer) ?? throw new InvalidOperationException("No cached character row.");
            var before = (long)characterAlarm.GetValue(row);
            if (before != hiddenAlarm)
            {
                // UpdateGameCharacter writes the whole row. Use the fresh row for
                // that write and mirror only the alarm in the already loaded model.
                characterAlarm.SetValue(row, hiddenAlarm);
                if (!(bool)updateSavedCharacter.Invoke(db, new[] { row }))
                    throw new InvalidOperationException("GameDb rejected the character update.");
                Plugin.Log.LogInfo($"CombatVisibility: reset pet {id} detection at mission start ({before} -> {hiddenAlarm}).");
            }
            if ((long)characterAlarm.GetValue(cachedRow) != hiddenAlarm)
                characterAlarm.SetValue(cachedRow, hiddenAlarm);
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
