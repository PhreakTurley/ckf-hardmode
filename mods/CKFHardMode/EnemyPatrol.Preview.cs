using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace CKFHardMode
{
    internal static partial class EnemyPatrol
    {
        private static class PreviewRefresh
        {
            private const long PollIntervalMs = 100;

            private static readonly Dictionary<int, ShownPath> shown = new();
            private static object display;
            private static long nextPoll;
            private static bool ready, redrawing;
            private static PropertyInfo pathsUsed, paths, shapeAt, gameObject, activeEffect, pathRevealed, unitPoints;
            private static MethodInfo showPath, clearShape, setActive, isAlive, isSleeping, speedBonus, movePoints, actionPoints;

            private readonly record struct Inputs(int Alarm, long Reveal, long SpeedBonus, float MP, float AP, bool Sleeping);

            private sealed class ShownPath
            {
                internal object Guard;
                internal Inputs LastInputs;
            }

            internal static void Init(Harmony harmony, Type ai, MethodInfo show)
            {
                try
                {
                    var overlay = RequireType("RPG.UI.MapOverlay.OnMapTalentRangeDisplay");
                    var manager = RequireType("RPG.Core.GameManager");
                    pathsUsed = Property(overlay, "talentMovementPathUsed");
                    paths = Property(overlay, "talentMovementPathsPersistent");
                    shapeAt = Property(paths.PropertyType, "Item");
                    var shape = shapeAt.PropertyType;
                    gameObject = Property(shape, "gameObject");
                    clearShape = Method(shape, "ClearPath");
                    setActive = Method(gameObject.PropertyType, "SetActive", typeof(bool));
                    var unityObject = RequireType("UnityEngine.Object");
                    isAlive = Method(unityObject, "op_Implicit", unityObject);

                    showPath = show;
                    activeEffect = Property(ai, "ActiveEffect");
                    pathRevealed = Property(activeEffect.PropertyType, "PathRevealed");
                    speedBonus = Method(activeEffect.PropertyType, "GetMoveSpeedBonus");
                    isSleeping = Method(ai, "IsSleeping");
                    unitPoints = Property(ai, "UnitActionPoints");
                    movePoints = Method(unitPoints.PropertyType, "GetMovePoints");
                    actionPoints = Method(unitPoints.PropertyType, "GetActionPoints");

                    var quaternion = waypointRotation.PropertyType;
                    var draw = Method(overlay, "ShowTalentMovementPath", quaternion, mover.PropertyType,
                        typeof(bool), typeof(bool), typeof(bool));
                    harmony.Patch(draw, postfix: RefreshHook(nameof(AfterDraw)));
                    harmony.Patch(Method(overlay, "ClearTalentMovementPath"), postfix: RefreshHook(nameof(AfterClear)));
                    harmony.Patch(Method(manager, "ProcessHovers"), postfix: RefreshHook(nameof(AfterHovers)));
                    ready = true;
                    Plugin.Log.LogInfo("EnemyPatrol: movement preview refresh hooks installed.");
                }
                catch (Exception e) { Stop(e); }
            }

            private static void AfterDraw(object __instance, object __1)
            {
                var scope = current;
                if (!ready || redrawing || scope?.Preview != true) return;
                try
                {
                    if (__1 == null || Address(__1) != scope.MoverPointer) return;
                    if (display == null || Address(display) != Address(__instance))
                    {
                        shown.Clear();
                        display = __instance;
                    }

                    // The native renderer takes the next pooled slot and advances the cursor.
                    var slot = (int)pathsUsed.GetValue(display) - 1;
                    if (slot >= 0)
                        shown[slot] = new ShownPath { Guard = scope.AI, LastInputs = ReadInputs(scope.AI) };
                }
                catch (Exception e) { Stop(e); }
            }

            private static void AfterClear(object __instance)
            {
                if (display == null) return;
                try
                {
                    if (Address(display) != Address(__instance)) return;
                    shown.Clear();
                    display = null;
                }
                catch (Exception e) { Stop(e); }
            }

            private static void AfterHovers()
            {
                if (!ready || !enabled || shown.Count == 0) return;
                var now = Environment.TickCount64;
                if (now < nextPoll) return;
                nextPoll = now + PollIntervalMs;

                try
                {
                    if (!(bool)isAlive.Invoke(null, new[] { display }))
                    {
                        shown.Clear();
                        display = null;
                        return;
                    }

                    var overlay = display;
                    var used = (int)pathsUsed.GetValue(overlay);
                    foreach (var (slot, path) in shown)
                    {
                        if (slot >= used) continue;
                        if (!(bool)isAlive.Invoke(null, new[] { path.Guard }))
                        {
                            Redraw(overlay, slot, used, null);
                            shown.Remove(slot);
                            continue;
                        }

                        var inputs = ReadInputs(path.Guard);
                        if (inputs == path.LastInputs) continue;
                        Redraw(overlay, slot, used, inputs.Sleeping ? null : path.Guard);
                        path.LastInputs = inputs;
                    }
                }
                catch (Exception e) { Stop(e); }
            }

            private static Inputs ReadInputs(object guard)
            {
                var effect = activeEffect.GetValue(guard);
                var points = unitPoints.GetValue(guard);
                return new Inputs(Convert.ToInt32(alarm.GetValue(guard)),
                    effect == null ? 0 : (long)pathRevealed.GetValue(effect),
                    effect == null ? 0 : (long)speedBonus.Invoke(effect, null),
                    points == null ? 0 : (float)movePoints.Invoke(points, null),
                    points == null ? 0 : (float)actionPoints.Invoke(points, null),
                    (bool)isSleeping.Invoke(guard, null));
            }

            private static void Redraw(object overlay, int slot, int used, object guard)
            {
                var shape = shapeAt.GetValue(paths.GetValue(overlay), new object[] { slot });
                // Clear the geometry cache even if the new path has identical endpoints.
                clearShape.Invoke(shape, null);
                setActive.Invoke(gameObject.GetValue(shape), new object[] { false });
                if (guard == null) return;

                // Reuse exactly this guard's shape so other paths keep their slots.
                redrawing = true;
                try
                {
                    pathsUsed.SetValue(overlay, slot);
                    showPath.Invoke(guard, null);
                }
                finally
                {
                    redrawing = false;
                    if (ReferenceEquals(display, overlay)) pathsUsed.SetValue(overlay, used);
                }
            }

            private static HarmonyMethod RefreshHook(string name) => new HarmonyMethod(typeof(PreviewRefresh), name);

            private static void Stop(Exception error)
            {
                ready = false;
                shown.Clear();
                display = null;
                Plugin.Log.LogWarning("EnemyPatrol: movement preview refresh disabled after an error. " + error);
            }
        }
    }
}
