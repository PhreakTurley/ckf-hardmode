using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RPG.Core;
using RPG.Database.Models;
using RPG.UI.Matrix;

namespace CKFHardMode
{
    // [measured] GameAssembly.dll, Steam 27790130. All five reads of
    // GameCyberdeckModel.DeckArmor in these three methods add the hacker's
    // ActiveMatrixEffect.DeckArmor again. UnloadProgramSynchronizeModel
    // replaces the hacker's aggregate and leaves the deck's reference behind.
    // Keep the live hacker contribution, including changes mid-damage loop.
    internal static class MatrixDeckArmor
    {
        private sealed record Scope(GameCyberdeckModel Deck, MatrixEffectModel Original,
                                    MatrixEffectModel Temporary);
        private static bool warned;

        internal static void Init(Harmony harmony)
        {
            var targets = new[]
            {
                Target(typeof(HackerControls), "OnSignal_UpdateHacker", typeof(void), 1),
                Target(typeof(View_MatrixPlayer), "ProcessIcActions", typeof(void), 2),
                Target(typeof(View_MatrixPlayer), "RunPostActionCheckAndSync", typeof(bool), 0)
            };
            if (targets.Select(t => t.Pointer).Distinct().Count() != targets.Length)
                throw new InvalidOperationException("Matrix armor hooks share an interop target.");
            foreach (var target in targets)
                harmony.Patch(target.Method,
                    prefix: new HarmonyMethod(typeof(MatrixDeckArmor), nameof(Enter)),
                    finalizer: new HarmonyMethod(typeof(MatrixDeckArmor), nameof(Leave)));
            Plugin.Log.LogInfo("Matrix Deck Armor: HUD, IC and escalation hooks installed.");
        }

        private static (MethodInfo Method, IntPtr Pointer) Target(Type type, string name, Type result, int arity)
        {
            var method = AccessTools.DeclaredMethod(type, name);
            if (method == null || method.IsStatic || method.ReturnType != result ||
                method.GetParameters().Length != arity)
                throw new MissingMethodException(type.FullName, name);
            var field = type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .Single(f => f.FieldType == typeof(IntPtr) &&
                    f.Name.StartsWith("NativeMethodInfoPtr_" + name + "_", StringComparison.Ordinal));
            var pointer = (IntPtr)field.GetValue(null);
            if (pointer == IntPtr.Zero) throw new MissingMethodException(type.FullName, name);
            return (method, pointer);
        }

        private static void Enter(object __instance, out Scope __state)
        {
            __state = null;
            try
            {
                var player = __instance is View_MatrixPlayer view
                    ? view.HackerPlayerController : GameManager.In?.currentPlayerController;
                var deck = player?.Cyberdeck;
                var original = deck?.ActiveMatrixEffect;
                if (original == null || original.DeckArmor == 0) return;

                // Clone the native object, never the managed proxy. The original
                // may also be the hacker's aggregate. Preserve IO and all other
                // fields exactly, even if the two aggregates already differ.
                var copy = ((Il2CppSystem.Object)original).MemberwiseClone().Cast<MatrixEffectModel>();
                if (copy.Pointer == original.Pointer)
                    throw new InvalidOperationException("Matrix effect clone aliases the original.");
                copy.DeckArmor = 0;
                __state = new Scope(deck, original, copy);
                deck.ActiveMatrixEffect = copy;
            }
            catch (Exception error) { Warn(error); }
        }

        private static Exception Leave(Scope __state, Exception __exception)
        {
            try
            {
                // Nested calls see zero and skip Enter. An effect applied during
                // the call can install a newer aggregate which must survive.
                if (__state != null && __state.Deck.ActiveMatrixEffect?.Pointer == __state.Temporary.Pointer)
                    __state.Deck.ActiveMatrixEffect = __state.Original;
            }
            catch (Exception error) { Warn(error); }
            return __exception;
        }

        private static void Warn(Exception error)
        {
            if (warned) return;
            warned = true;
            Plugin.Log.LogWarning("Matrix Deck Armor: " + error.GetBaseException().Message);
        }
    }
}
