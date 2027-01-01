using System;
using HarmonyLib;
using RPG.Control;
using RPG.Core;
using RPG.Database.Models;
using RPG.UI;
using RPG.Util;

namespace CKFHardMode
{
    internal static class TurnBonuses
    {
        // [measured] Official/data.db, JobNodeModel 215 applies EffectModel 261
        // to TalentModel 117. The base and upgrade share effect group 260.
        private const long RewindUpgrade = 261;

        private sealed class Application
        {
            internal IntPtr Player, Points;
            internal long Ap, Mp, Initiative, PreviousBonus, Score, Turn;
        }

        private readonly record struct Scope(Application Previous, bool Entered);
        [ThreadStatic] private static Application current;
        private static bool warned;

        internal static void Init(Harmony harmony)
        {
            HarmonyMethod Hook(string name) => new(typeof(TurnBonuses), name);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ActionPoints),
                nameof(ActionPoints.AddActionPoints), new[] { typeof(float) }), prefix: Hook(nameof(DeferAp)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ActionPoints),
                nameof(ActionPoints.AddMovePoints), new[] { typeof(float) }), prefix: Hook(nameof(DeferMp)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PlayerController),
                nameof(PlayerController.PopulateStatusEffectVFX), Type.EmptyTypes), prefix: Hook(nameof(ApplyRewind)));
            var begin = Hook(nameof(Begin));
            begin.priority = Priority.Last; // Observe the duration after Mobile Support.
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PlayerController), nameof(PlayerController.AddEffect),
                new[] { typeof(EffectModel), typeof(long), typeof(bool), typeof(bool) }),
                prefix: begin, finalizer: Hook(nameof(End)));
        }

        // [measured] GameAssembly.dll build 27790130. EndUnitTurn resets points
        // and rolls RoomTurn + 1 (0x18110098A–A21). AddEffect extends the active
        // duration on a turn mismatch (0x1810F3117) but only checks for that
        // mismatch before immediate grants when duration > 1 (0x1810F4ECF).
        private static void Begin(PlayerController __instance, EffectModel __0, long __1, bool __3,
            out Scope __state)
        {
            __state = new Scope(current, true);
            current = null;
            try
            {
                if (__3 || __0 == null || __1 <= 0 || __0.Instant != 0) return;
                var ap = __1 == 1 ? __0.ActionPoints : 0;
                var mp = __1 == 1 ? __0.MovePoints : 0;
                var initiative = __1 > 1 && __0.EffectId == RewindUpgrade && __0.EffectGroupId == 260
                    ? __0.InitBonus : 0;
                if (ap <= 0 && mp <= 0 && initiative <= 0) return;
                var room = GameManager.In?.CurrentRoomState;
                var points = __instance.UnitActionPoints;
                if (room == null || points == null || points.TurnInitiativeGameTurn != room.RoomTurn + 1)
                    return;
                current = new Application
                {
                    Player = __instance.Pointer, Points = points.Pointer, Ap = ap, Mp = mp,
                    Initiative = initiative, Turn = points.TurnInitiativeGameTurn,
                    PreviousBonus = initiative > 0 ? __instance.ActiveEffect.InitBonus : 0,
                    Score = initiative > 0 ? points.TurnInitiative : 0
                };
            }
            catch (Exception error) { Warn(error); }
        }

        private static void End(Scope __state)
        {
            // A preceding prefix can cancel AddEffect before Begin runs.
            if (__state.Entered) current = __state.Previous;
        }

        // Leave the ordinary grant from the active effect at new turn intact
        // (0x18101894B, 0x18101897C). Consume only the matching immediate calls.
        private static bool DeferAp(ActionPoints __instance, float __0)
        {
            var call = current;
            if (call == null || call.Ap <= 0 || __0 != call.Ap || __instance.Pointer != call.Points) return true;
            call.Ap = 0;
            return false;
        }

        private static bool DeferMp(ActionPoints __instance, float __0)
        {
            var call = current;
            if (call == null || call.Mp <= 0 || __0 != call.Mp || __instance.Pointer != call.Points) return true;
            call.Mp = 0;
            return false;
        }

        // [measured] AddEffect refreshes status visuals after applying effects
        // and before UpdateGameCharacter (0x1810F4FF7–5038). Match the native
        // initiative refresh at 0x1810F4F86–4FBA. A refresh of the same effect
        // has no net new bonus. Never roll again or issue a separate save.
        private static void ApplyRewind(PlayerController __instance)
        {
            var call = current;
            if (call == null || call.Player != __instance.Pointer) return;
            current = null;
            if (call.Initiative <= 0 || call.Score <= 0) return;
            try
            {
                var points = __instance.UnitActionPoints;
                var model = __instance.CharacterModel;
                if (points == null || points.Pointer != call.Points || points.TurnInitiative != call.Score
                    || points.TurnInitiativeGameTurn != call.Turn || model == null
                    || __instance.ActiveEffect.InitBonus - call.PreviousBonus != call.Initiative) return;
                points.AddInitiativeBonus(call.Initiative);
                if (points.TurnInitiative == call.Score) return;
                model.InitiativeScore = points.TurnInitiative;
                Signals.Get<SignalHudRefreshCharacterList>()?.Dispatch();
            }
            catch (Exception error) { Warn(error); }
        }

        private static void Warn(Exception error)
        {
            if (warned) return;
            warned = true;
            Plugin.Log.LogWarning($"TurnBonuses: could not process the turn bonus. {error}");
        }
    }
}
