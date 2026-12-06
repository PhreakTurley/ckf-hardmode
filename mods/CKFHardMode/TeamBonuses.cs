using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace CKFHardMode
{
    internal static class TeamBonuses
    {
        // The game's ReadKnightSpecialEffect and ReadFaceSpecialEffect use these
        // two character slots and read the owner's already scaled ActiveEffect.
        private const long KnightId = 1, FaceId = 2;
        private static MethodInfo readManagedCharacter, readSavedCharacter, specialValue;
        private static PropertyInfo dialogManager, saveInstance, providerCharacter, providerEffect, playerEffect,
            legwork, pointer;
        private static object legworkGlobal, stressGlobal, handlingStress;
        private static bool enabled;
        private static readonly HashSet<string> warnings = new();

        [ThreadStatic] private static LegworkScope currentLegwork;

        internal sealed class LegworkScope
        {
            internal readonly long Bonus;
            internal readonly Dictionary<IntPtr, (object Effect, long Before)> Effects = new();
            internal LegworkScope(long bonus) => Bonus = bonus;
        }

        internal static void Init(Harmony harmony)
        {
            try
            {
                var save = RequireType("RPG.Core.SaveManager");
                var dialog = RequireType("RPG.UI.Storyteller.DialogPlayer");
                var playerData = RequireType("RPG.Database.PlayerDataManager");
                var manager = RequireType("RPG.Core.IManager");
                var player = RequireType("RPG.Control.PlayerModel");
                var provider = RequireType("RPG.Control.IPlayerDataProvider");
                var effect = RequireType("RPG.Database.Models.EffectModel");
                var proxy = RequireType("Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase");

                var rollStress = RequireMethod(playerData, "RollStress", typeof(bool), manager, provider, typeof(long));
                var openPicker = RequireUniqueMethod(dialog, "OfferLegworkChoices", typeof(void));
                var resolveStory = RequireUniqueMethod(save, "ProcessStoryNodes", typeof(bool));
                var playerById = RequireMethod(save, "ReadCharacterById", player, typeof(long));
                var playerByActor = RequireMethod(save, "ReadCharacterByActorId", provider, typeof(string));
                readManagedCharacter = RequireMethod(manager, "ReadCharacterDataById", provider, typeof(long));
                readSavedCharacter = RequireMethod(save, "ReadCharacterDataById", provider, typeof(long));
                specialValue = RequireUniqueMethod(effect, "GetSpecialCode", typeof(long));
                var specialCode = specialValue.GetParameters().Single().ParameterType;
                legworkGlobal = Enum.Parse(specialCode, "LegworkGlobal");
                stressGlobal = Enum.Parse(specialCode, "StressResGlobal");
                handlingStress = Enum.Parse(specialCode, "FaceHandlingTeamStress");
                dialogManager = RequireProperty(dialog, "mgr", manager);
                saveInstance = RequireProperty(save, "In", save);
                providerCharacter = RequireProperty(provider, "CharacterModel",
                    RequireType("RPG.Database.Models.GameCharacterModel"));
                providerEffect = RequireProperty(provider, "ActiveEffect", effect);
                playerEffect = RequireProperty(player, "ActiveEffect", effect);
                legwork = RequireProperty(effect, "Legwork", typeof(long), writable: true);
                pointer = RequireProperty(proxy, "Pointer", typeof(IntPtr));

                CheckDistinctPointers(rollStress, openPicker, resolveStory, playerById, playerByActor);
                harmony.Patch(rollStress, prefix: Hook(nameof(BeforeStressRoll)));
                harmony.Patch(openPicker, prefix: Hook(nameof(BeforeLegworkPicker)),
                    finalizer: Hook(nameof(EndLegworkScope)));
                harmony.Patch(resolveStory, prefix: Hook(nameof(BeforeStoryResolution)),
                    finalizer: Hook(nameof(EndLegworkScope)));
                harmony.Patch(playerById, postfix: Hook(nameof(AfterPlayerById)));
                harmony.Patch(playerByActor, postfix: Hook(nameof(AfterPlayerByActor)));
                enabled = true;
                Plugin.Log.LogInfo("TeamBonuses: team stress resistance and Legwork hooks installed.");
            }
            catch (Exception e)
            {
                enabled = false;
                WarnOnce("patch initialization", e);
            }
        }

        private static void BeforeStressRoll(object __0, ref long __2)
        {
            if (!enabled || __0 == null) return;
            long knight = ReadTeamBonus(readManagedCharacter, __0, KnightId, stressGlobal, includeReserve: true);
            long face = ReadTeamBonus(readManagedCharacter, __0, FaceId, handlingStress, includeReserve: true);
            __2 += knight + face;
        }

        private static void BeforeLegworkPicker(object __instance, out LegworkScope __state)
        {
            __state = null;
            if (!enabled || currentLegwork != null) return;
            try { __state = BeginLegworkScope(readManagedCharacter, dialogManager.GetValue(__instance)); }
            catch (Exception e) { WarnOnce("Legwork picker manager", e); }
        }

        private static void BeforeStoryResolution(object __instance, out LegworkScope __state)
        {
            __state = enabled && currentLegwork == null
                ? BeginLegworkScope(readSavedCharacter, __instance) : null;
        }

        private static LegworkScope BeginLegworkScope(MethodInfo reader, object manager)
        {
            var bonus = ReadTeamBonus(reader, manager, KnightId, legworkGlobal);
            if (bonus == 0) return null;
            currentLegwork = new LegworkScope(bonus);
            return currentLegwork;
        }

        private static long ReadTeamBonus(MethodInfo reader, object manager, long ownerId, object code,
            bool includeReserve = false)
        {
            if (manager == null) return 0;
            try
            {
                var args = new object[] { ownerId };
                var owner = reader.Invoke(manager, args);
                // The mission manager only searches deployed units. The
                // safehouse manager supplies an undeployed perk owner.
                if (owner == null && includeReserve && saveInstance.GetValue(null) is object safehouse)
                    owner = readSavedCharacter.Invoke(safehouse, args);
                if (owner == null || providerCharacter.GetValue(owner) == null) return 0;
                var effect = providerEffect.GetValue(owner);
                return effect == null ? 0 : (long)specialValue.Invoke(effect, new[] { code });
            }
            catch (Exception e)
            {
                WarnOnce($"owner {ownerId} {code}", e);
                return 0;
            }
        }

        private static void AfterPlayerById(object __result) => ApplyLegworkBonus(__result, playerEffect);
        private static void AfterPlayerByActor(object __result) => ApplyLegworkBonus(__result, providerEffect);

        private static void ApplyLegworkBonus(object player, PropertyInfo effectiveProperty)
        {
            var scope = currentLegwork;
            if (scope == null || player == null) return;
            try
            {
                var effect = effectiveProperty.GetValue(player);
                if (effect == null) throw new InvalidOperationException("The player had no active effect.");
                var identity = (IntPtr)pointer.GetValue(effect);
                if (identity == IntPtr.Zero) throw new InvalidOperationException("The active effect had no native address.");
                if (scope.Effects.ContainsKey(identity)) return;
                var before = (long)legwork.GetValue(effect);
                scope.Effects.Add(identity, (effect, before));
                var adjusted = before + scope.Bonus;
                legwork.SetValue(effect, adjusted);
                if ((long)legwork.GetValue(effect) != adjusted)
                    throw new InvalidOperationException("The Legwork modifier write did not land.");
            }
            catch (Exception e) { WarnOnce("temporary Legwork modifier", e); }
        }

        private static Exception EndLegworkScope(Exception __exception, LegworkScope __state)
        {
            if (__state == null) return __exception;
            currentLegwork = null;
            // Keep assignment/base chances untouched. Both native calculations
            // read the same personal Legwork field, even on previously saved jobs.
            foreach (var (_, entry) in __state.Effects)
            {
                try
                {
                    var current = (long)legwork.GetValue(entry.Effect);
                    if (current == entry.Before) continue;
                    if (current != entry.Before + __state.Bonus)
                    {
                        WarnOnce("Legwork modifier restoration",
                            new InvalidOperationException("The active effect changed during Legwork; kept its current value."));
                        continue;
                    }
                    legwork.SetValue(entry.Effect, entry.Before);
                    if ((long)legwork.GetValue(entry.Effect) != entry.Before)
                        throw new InvalidOperationException("The Legwork modifier was not restored.");
                }
                catch (Exception e) { WarnOnce("Legwork modifier restoration", e); }
            }
            return __exception;
        }

        private static Type RequireType(string name) => AccessTools.TypeByName(name)
            ?? throw new MissingMemberException(name);

        private static MethodInfo RequireMethod(Type type, string name, Type result, params Type[] args)
        {
            var method = AccessTools.Method(type, name, args);
            return method != null && method.ReturnType == result ? method
                : throw new MissingMethodException(type.FullName, name);
        }

        private static MethodInfo RequireUniqueMethod(Type type, string name, Type result) =>
            type.GetMethods(AccessTools.all).Single(m => m.Name == name && m.ReturnType == result);

        private static PropertyInfo RequireProperty(Type type, string name, Type valueType, bool writable = false)
        {
            var property = type.GetProperty(name, AccessTools.all);
            return property != null && property.PropertyType == valueType && property.CanRead
                && (!writable || property.CanWrite) ? property : throw new MissingMemberException(type.FullName, name);
        }

        private static void CheckDistinctPointers(params MethodInfo[] methods)
        {
            var seen = new HashSet<IntPtr>();
            foreach (var method in methods)
            {
                var field = method.DeclaringType.GetFields(AccessTools.all).SingleOrDefault(f =>
                    f.FieldType == typeof(IntPtr) && f.Name.StartsWith(
                        "NativeMethodInfoPtr_" + method.Name + "_", StringComparison.Ordinal));
                if (field?.GetValue(null) is IntPtr native && native != IntPtr.Zero && !seen.Add(native))
                    throw new InvalidOperationException("A TeamBonuses target shares a native MethodInfo: " + method.Name);
            }
        }

        private static HarmonyMethod Hook(string name) => new(typeof(TeamBonuses), name);

        private static void WarnOnce(string operation, Exception error)
        {
            lock (warnings)
                if (warnings.Add(operation))
                    Plugin.Log.LogWarning($"TeamBonuses: {operation} incomplete. {error.GetBaseException().Message}");
        }
    }
}
