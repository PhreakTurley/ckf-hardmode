using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RPG.Control;
using RPG.Core;
using RPG.Database.Models;
using RPG.Util;

namespace CKFHardMode
{
    internal static class MatrixConversations
    {
        // Both Matrix methods run All(IsPureDialogBlock) over BlocksWaiting.
        // Keep the broader rule local to that check, including nested calls.
        private sealed class Scan
        {
            internal Scan Previous;
            internal GameManager Manager;
            internal bool SawFirst;
            internal GameRoomStateModel Room;
            internal SignalMapRefreshObjectives Refresh;
        }

        [ThreadStatic] private static Scan current;

        internal static void Init(Harmony harmony)
        {
            var predicate = RequireMethod("IsPureDialogBlock", true, typeof(BlockModel));
            var check = RequireMethod("AreOnlyDialogBlocksWaiting", false);
            var play = RequireMethod("TryPlayNextDialogOverMatrix", false);
            var pointers = new[] { predicate, check, play }.Select(method =>
                (IntPtr)typeof(GameManager).GetFields(AccessTools.all).Single(field =>
                    field.FieldType == typeof(IntPtr) && field.Name.StartsWith(
                        "NativeMethodInfoPtr_" + method.Name + "_", StringComparison.Ordinal)).GetValue(null))
                .Where(p => p != IntPtr.Zero).ToArray();
            if (pointers.Distinct().Count() != pointers.Length)
                throw new InvalidOperationException("Matrix dialogue methods share a native proxy target.");

            harmony.Patch(predicate, postfix: Hook(nameof(AllowRefresh)));
            harmony.Patch(play, prefix: Hook(nameof(Begin)), finalizer: Hook(nameof(EndPlayback)));
            harmony.Patch(check, prefix: Hook(nameof(Begin)), finalizer: Hook(nameof(EndCheck)));
            Plugin.Log.LogInfo("Matrix Conversations: objective refresh dialogue hooks installed.");
        }

        private static void Begin(GameManager __instance, out Scan __state)
        {
            current = __state = new Scan { Manager = __instance, Previous = current };
        }

        private static void AllowRefresh(BlockModel __0, ref bool __result)
        {
            var scan = current;
            if (scan == null) return;
            var first = !scan.SawFirst;
            scan.SawFirst = true;
            if (__result || __0 == null) return;
            try
            {
                if (__0.EventType != "RefreshObjectives" || string.IsNullOrEmpty(__0.Dialog)) return;
                var room = scan.Manager.CurrentRoomState;
                if (room == null) return;
                var refresh = Signals.Get<SignalMapRefreshObjectives>();
                if (refresh == null) return;
                if (first)
                {
                    scan.Room = room;
                    scan.Refresh = refresh;
                }
                __result = true;
            }
            catch (Exception error)
            {
                Plugin.Log.LogWarning("Matrix Conversations: leaving dialogue to the map. " + error);
            }
        }

        private static void EndCheck(Scan __state) => current = __state.Previous;

        private static void EndPlayback(Scan __state, bool __result, Exception __exception)
        {
            EndCheck(__state);
            // TryPlay removes just the first block. Match the map command's
            // signal once on successful playback, never on a queue inspection.
            if (__exception != null || !__result || __state.Refresh == null) return;
            try { __state.Refresh.Dispatch(__state.Room); }
            catch (Exception error)
            {
                Plugin.Log.LogError("Matrix Conversations: objective refresh failed. " + error);
            }
        }

        private static MethodInfo RequireMethod(string name, bool isStatic, params Type[] parameters)
        {
            var method = AccessTools.Method(typeof(GameManager), name, parameters);
            return method != null && method.IsStatic == isStatic && method.ReturnType == typeof(bool)
                ? method : throw new MissingMethodException(typeof(GameManager).FullName, name);
        }

        private static HarmonyMethod Hook(string name) => new(typeof(MatrixConversations), name);
    }
}
