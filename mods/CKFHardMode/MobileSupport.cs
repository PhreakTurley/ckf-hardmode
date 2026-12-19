using System;
using System.Collections.Generic;
using HarmonyLib;
using RPG.Control;
using RPG.Core;
using RPG.Database;
using RPG.Database.Models;
using RPG.Map.Token;

namespace CKFHardMode
{
    internal static class MobileSupport
    {
        private const long TalentId = 8007;
        private const long EffectGroupId = 8321;

        private readonly record struct Application(IntPtr Target, long RemainingTurns);

        [ThreadStatic] private static Application? application;
        private static bool warned;

        internal static void Init(Harmony harmony)
        {
            HarmonyMethod Hook(string name) => new(typeof(MobileSupport), name);

            harmony.Patch(AccessTools.Method(typeof(TalenTokenBuffZoneBase),
                    nameof(TalenTokenBuffZoneBase.TriggerEffect), new[] { typeof(ICombatEntity) }),
                prefix: Hook(nameof(BeginApplication)), finalizer: Hook(nameof(EndApplication)));
            harmony.Patch(AccessTools.Method(typeof(PlayerController), nameof(PlayerController.AddEffect),
                    new[] { typeof(EffectModel), typeof(long), typeof(bool), typeof(bool) }),
                prefix: Hook(nameof(LimitDuration)));
            harmony.Patch(AccessTools.Method(typeof(GameManager), nameof(GameManager.DestroyGameTalentToken)),
                prefix: Hook(nameof(BeforeDespawn)));
            harmony.Patch(AccessTools.Method(typeof(GameDb), nameof(GameDb.DeleteGameCharacterTalentToken),
                    new[] { typeof(long) }),
                prefix: Hook(nameof(BeforeTokenDelete)));
        }

        private static void BeginApplication(TalenTokenBuffZoneBase __instance, ICombatEntity __0,
            out Application? __state)
        {
            __state = application;
            application = null;
            try
            {
                var token = __instance.TalentToken;
                if (token?.TalentTypeId == TalentId && __0 != null)
                    application = new Application(__0.Pointer, token.ActiveTurns);
            }
            catch (Exception error) { WarnOnce(error); }
        }

        private static void EndApplication(Application? __state) => application = __state;

        private static bool LimitDuration(PlayerController __instance, EffectModel __0, ref long __1,
            ref bool __result)
        {
            if (application is not { } pending || __instance.Pointer != pending.Target)
                return true;

            try
            {
                if (!IsSupportEffect(__0)) return true;
                if (pending.RemainingTurns > 0)
                {
                    __1 = Math.Min(__1, pending.RemainingTurns);
                    return true;
                }

                __result = false;
                return false;
            }
            catch (Exception error)
            {
                WarnOnce(error);
                return true;
            }
        }

        private static void BeforeDespawn(GameManager __instance, ITalentToken __0)
        {
            try
            {
                if (__0?.TalentToken?.TalentTypeId == TalentId)
                    RemoveSupportEffects(__instance);
            }
            catch (Exception error) { WarnOnce(error); }
        }

        private static void BeforeTokenDelete(GameDb __instance, long __0)
        {
            try
            {
                // The turn loop can expire the saved token without a scene object.
                var game = GameManager.In;
                if (game != null && game.Dac?.GameDBI?.Pointer == __instance.Pointer
                    && __instance.ReadGameCharacterTalentToken(__0)?.TalentTypeId == TalentId)
                    RemoveSupportEffects(game);
            }
            catch (Exception error) { WarnOnce(error); }
        }

        private static bool IsSupportEffect(EffectModel effect) =>
            effect != null && (effect.EffectId == EffectGroupId || effect.EffectGroupId == EffectGroupId);

        private static void RemoveSupportEffects(GameManager game)
        {
            // A single Drone Pilot can produce one field. Native effect lists also
            // include effects restored by the game when a tactical save is loaded.
            var players = game.PlayerList;
            if (players == null) return;

            var remove = new List<EffectModel>();
            for (int i = 0; i < players.Count; i++)
            {
                var player = players[i];
                var effects = player == null ? null : player.EffectList;
                if (effects == null) continue;

                for (int j = 0; j < effects.Count; j++)
                {
                    var effect = effects[j];
                    if (IsSupportEffect(effect)) remove.Add(effect);
                }

                // RemoveEffect updates the same list that was just scanned.
                foreach (var effect in remove)
                    player.RemoveEffect(effect);
                remove.Clear();
            }
        }

        private static void WarnOnce(Exception error)
        {
            if (warned) return;
            warned = true;
            Plugin.Log.LogWarning($"Mobile Support hook failed. {error}");
        }
    }
}
