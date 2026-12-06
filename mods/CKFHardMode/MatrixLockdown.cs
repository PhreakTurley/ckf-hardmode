using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace CKFHardMode
{
    internal static class MatrixLockdown
    {
        // SecurityDeckCard.CardEventId for "Matrix high-alert!" in DataDb.
        private const long MatrixLockdownEvent = 6;

        private static bool enabled;
        private static PropertyInfo cardEvent, hostId, missionId, missionRoomId, tally, count, item,
            viewHost, connected, connectedNode, pointer;
        private static MethodInfo readHost, updateHost, refreshTallyHud;
        private static object matrixView;

        [ThreadStatic] private static CardScope capture;

        private sealed class CardScope
        {
            public readonly CardScope Previous;
            public readonly bool IsLockdown;
            public readonly List<(object Row, long OriginalTally)> Hosts = new();
            public object Db;
            public bool CaptureFailed;
            public (object View, object Host, long Tally) Active;

            public CardScope(CardScope previous, bool isLockdown)
            {
                Previous = previous;
                IsLockdown = isLockdown;
            }
        }

        internal static void Init(Harmony harmony)
        {
            try
            {
                var game = RequireType("RPG.Core.GameManager");
                var db = RequireType("RPG.Database.GameDb");
                var card = RequireType("RPG.Database.Models.SecurityDeckCardModel");
                var host = RequireType("RPG.Database.Models.GameMatrixHostModel");
                var view = RequireType("RPG.UI.Matrix.View_MatrixPlayer");
                var node = RequireType("RPG.Database.Models.GameMatrixNodeModel");
                var proxy = RequireType("Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase");

                cardEvent = RequireProperty(card, "CardEventId", typeof(long));
                hostId = RequireProperty(host, "Id", typeof(long));
                missionId = RequireProperty(host, "MissionId", typeof(long));
                missionRoomId = RequireProperty(host, "MissionRoomId", typeof(long));
                tally = RequireProperty(host, "SecurityTally", typeof(long));
                if (!tally.CanWrite) throw new InvalidOperationException("SecurityTally has no setter.");
                viewHost = RequireProperty(view, "MatrixHost", host);
                connected = RequireProperty(view, "IsConnected", typeof(bool));
                connectedNode = RequireProperty(view, "ConnectedNode", node);
                pointer = RequireProperty(proxy, "Pointer", typeof(IntPtr));

                var process = RequireMethod(game, "ProcessSecurityDeckCard", typeof(void), card, typeof(bool), typeof(long));
                // Only the one-argument overload supplies the room's full host list to this card.
                var readRoomHosts = AccessTools.Method(db, "ReadGameMatrixHostsByMissionRoom", new[] { typeof(long) })
                    ?? throw new MissingMethodException(db.FullName, "ReadGameMatrixHostsByMissionRoom(long)");
                count = RequireProperty(readRoomHosts.ReturnType, "Count", typeof(int));
                item = RequireProperty(readRoomHosts.ReturnType, "Item", host, typeof(int));
                readHost = RequireMethod(db, "ReadGameMatrixHost", host, typeof(long));
                updateHost = RequireMethod(db, "UpdateGameMatrixHost", typeof(bool), host);
                refreshTallyHud = RequireMethod(view, "UpdateSecurityTallyHUD", typeof(void));
                var enableView = RequireMethod(view, "OnEnable", typeof(void));
                var destroyGame = RequireMethod(game, "OnDestroy", typeof(void));
                CheckNativePointers(process, readRoomHosts, enableView, destroyGame);

                harmony.Patch(enableView, postfix: Hook(nameof(RememberMatrixView)));
                harmony.Patch(destroyGame, postfix: Hook(nameof(ClearMatrixView)));
                harmony.Patch(readRoomHosts, postfix: Hook(nameof(CaptureHostRows)));
                harmony.Patch(process, prefix: Hook(nameof(BeginCard)), postfix: Hook(nameof(FinishCard)),
                    finalizer: Hook(nameof(CardThrew)));
                enabled = true;
                Plugin.Log.LogInfo("Matrix Lockdown: host tally persistence and live Matrix sync hooks installed.");
            }
            catch (Exception e)
            {
                enabled = false;
                Plugin.Log.LogWarning("Matrix Lockdown: hooks are inactive. " + e.GetBaseException().Message);
            }
        }

        // OnEnable reuses the same loaded host when returning from the physical view.
        // Keep this reference across that switch, but drop it when the mission is destroyed.
        private static void RememberMatrixView(object __instance)
        {
            if (enabled) matrixView = __instance;
        }

        private static void ClearMatrixView() => matrixView = null;

        private static void BeginCard(object __0, out CardScope __state)
        {
            __state = null;
            if (!enabled) return;
            try
            {
                var lockdown = __0 != null && (long)cardEvent.GetValue(__0) == MatrixLockdownEvent;
                if (!lockdown && capture == null) return;
                __state = new CardScope(capture, lockdown);
                capture = lockdown ? __state : null;
            }
            catch (Exception e) { Warn("could not identify the security card", e); }
        }

        private static void CaptureHostRows(object __instance, object __result)
        {
            var scope = capture;
            if (scope == null || scope.Db != null || __result == null) return;
            scope.Db = __instance;
            try
            {
                var length = (int)count.GetValue(__result);
                for (var i = 0; i < length; i++)
                {
                    var row = item.GetValue(__result, new object[] { i });
                    if (row != null) scope.Hosts.Add((row, (long)tally.GetValue(row)));
                }
            }
            catch (Exception e)
            {
                scope.CaptureFailed = true;
                Warn("could not inspect the room's host rows", e);
                return;
            }
            try
            {
                var view = matrixView;
                if (view != null && (bool)connected.GetValue(view))
                {
                    var host = viewHost.GetValue(view);
                    if (host != null) scope.Active = (view, host, (long)tally.GetValue(host));
                }
            }
            catch (Exception e) { Warn("could not inspect the connected Matrix view", e); }
        }

        private static void FinishCard(CardScope __state)
        {
            if (__state == null) return;
            capture = __state.Previous;
            if (!__state.IsLockdown || __state.CaptureFailed) return;
            if (__state.Db == null)
            {
                Plugin.Log.LogWarning("Matrix Lockdown: stock card returned no inspectable room-host list.");
                return;
            }
            var seen = new HashSet<long>();
            foreach (var (row, before) in __state.Hosts)
            {
                try
                {
                    var after = (long)tally.GetValue(row);
                    var id = (long)hostId.GetValue(row);
                    // Reuse the stock selection, host cap, and power-level calculation.
                    if (after != before && seen.Add(id)) PersistHost(__state, row, id, before, after);
                }
                catch (Exception e) { Warn("could not persist a host's tally", e); }
            }
        }

        private static Exception CardThrew(CardScope __state, Exception __exception)
        {
            if (__exception != null && __state != null) capture = __state.Previous;
            return __exception;
        }

        private static void PersistHost(CardScope scope, object changed, long id, long before, long after)
        {
            var args = new object[] { id };
            // The native writer updates a complete row. Read it back by Id first so
            // the old list snapshot cannot overwrite any other column.
            var stored = readHost.Invoke(scope.Db, args);
            if (!SameHost(changed, stored))
                throw new InvalidOperationException($"Host {id} disappeared or changed identity.");
            var storedTally = (long)tally.GetValue(stored);
            if (storedTally != before && storedTally != after)
            {
                Plugin.Log.LogWarning($"Matrix Lockdown: host {id} saved tally changed independently; skipped.");
                return;
            }

            var increase = checked(after - before);
            var active = CurrentConnectedHost(scope, changed);
            var total = after;
            if (active != null)
            {
                total = checked(scope.Active.Tally + increase);
                var current = (long)tally.GetValue(active);
                if (current != scope.Active.Tally && current != total)
                {
                    Plugin.Log.LogWarning($"Matrix Lockdown: host {id} connected tally changed independently; skipped.");
                    return;
                }
            }

            if (storedTally == after)
            {
                // Another handler already persisted this exact increment. Give
                // the connected host the same increment without writing twice.
                Plugin.Log.LogInfo($"Matrix Lockdown: host {id} already persisted {before} -> {after}.");
            }
            else
            {
                tally.SetValue(stored, total);
                if (!(bool)updateHost.Invoke(scope.Db, new[] { stored }))
                    throw new InvalidOperationException($"GameDb refused host {id}'s tally update.");
                var confirmed = readHost.Invoke(scope.Db, args);
                if (!SameHost(changed, confirmed) || (long)tally.GetValue(confirmed) != total)
                    throw new InvalidOperationException($"Host {id}'s tally failed readback.");
                Plugin.Log.LogInfo($"Matrix Lockdown: host {id} applied {increase} tally, saved {before} -> {total}.");
            }

            if (active != null) SyncConnectedHost(scope.Active.View, active, id, total);
        }

        private static object CurrentConnectedHost(CardScope scope, object changed)
        {
            var (view, host, _) = scope.Active;
            if (!SameHost(changed, host) || !ReferenceEquals(view, matrixView) || !(bool)connected.GetValue(view))
                return null;
            var current = viewHost.GetValue(view);
            return SameHost(changed, current) && (IntPtr)pointer.GetValue(current) == (IntPtr)pointer.GetValue(host)
                ? current : null;
        }

        private static void SyncConnectedHost(object view, object host, long id, long total)
        {
            try
            {
                if ((long)tally.GetValue(host) != total) tally.SetValue(host, total);
                Plugin.Log.LogInfo($"Matrix Lockdown: synced host {id}'s connected tally to {total}.");
            }
            catch (Exception e)
            {
                Warn($"host {id}'s saved tally is confirmed, but its connected tally could not be set", e);
                return;
            }
            // Q-Sec still evaluates and draws on the next ordinary Matrix action.
            try
            {
                if (connectedNode.GetValue(view) != null) refreshTallyHud.Invoke(view, null);
            }
            catch (Exception e) { Warn($"host {id}'s tally is synced, but its HUD could not be refreshed", e); }
        }

        private static bool SameHost(object left, object right) =>
            right != null && (long)hostId.GetValue(left) == (long)hostId.GetValue(right)
            && (long)missionId.GetValue(left) == (long)missionId.GetValue(right)
            && (long)missionRoomId.GetValue(left) == (long)missionRoomId.GetValue(right);

        private static Type RequireType(string name) =>
            AccessTools.TypeByName(name) ?? throw new TypeLoadException(name);

        private static MethodInfo RequireMethod(Type type, string name, Type result, params Type[] parameters)
        {
            var method = AccessTools.Method(type, name, parameters);
            return method != null && method.ReturnType == result
                ? method : throw new MissingMethodException(type.FullName, name);
        }

        private static PropertyInfo RequireProperty(Type type, string name, Type result, params Type[] index) =>
            type.GetProperty(name, AccessTools.all, null, result, index, null)
            ?? throw new MissingMemberException(type.FullName, name);

        private static void CheckNativePointers(params MethodInfo[] methods)
        {
            var seen = new HashSet<IntPtr>();
            foreach (var method in methods)
            {
                foreach (var field in method.DeclaringType.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (field.FieldType != typeof(IntPtr)
                        || !field.Name.StartsWith("NativeMethodInfoPtr_" + method.Name + "_", StringComparison.Ordinal))
                        continue;
                    var native = (IntPtr)field.GetValue(null);
                    if (native != IntPtr.Zero && !seen.Add(native))
                        throw new InvalidOperationException("Duplicate native proxy target: " + method.Name);
                }
            }
        }

        private static HarmonyMethod Hook(string name) => new(typeof(MatrixLockdown), name);

        private static void Warn(string context, Exception exception) =>
            Plugin.Log.LogWarning("Matrix Lockdown: " + context + ". " + exception.GetBaseException().Message);
    }
}
