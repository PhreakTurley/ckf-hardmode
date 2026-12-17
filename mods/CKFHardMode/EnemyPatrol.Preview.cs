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
            private static readonly Dictionary<int, ShownPath> shown = new();
            private static object display;
            private static bool ready, pending, redrawing;
            private static PropertyInfo pathsUsed, paths, shapeAt, gameObject, activeEffect, pathRevealed, unitPoints;
            private static MethodInfo showPath, clearShape, setActive, isAlive, isSleeping, speedBonus, movePoints, actionPoints;

            private readonly record struct Inputs(int Alarm, long Reveal, long SpeedBonus, float MP, float AP, bool Sleeping);

            private sealed class ShownPath
            {
                internal object Guard;
                internal IntPtr Owner;
                internal Inputs LastInputs;
                internal bool Dirty;
            }

            internal static void Init(Harmony harmony, Type ai, MethodInfo show)
            {
                try
                {
                    var overlay = RequireType("RPG.UI.MapOverlay.OnMapTalentRangeDisplay");
                    var manager = RequireType("RPG.Core.GameManager");
                    var hoverInfo = RequireType("RPG.UI.MapOverlay.OnMapCharacterInfoHoverManager");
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
                    var clear = Method(overlay, "ClearTalentMovementPath");
                    var processHovers = Method(manager, "ProcessHovers");
                    var alarmChanged = Method(ai, "IncreaseAlarmLevel", typeof(long), typeof(bool));
                    var speedCalculated = Method(ai, "CalculateMoveSpeed");
                    var pointsChanged = Method(hoverInfo, "OnSignal_UpdateActionPoints");

                    harmony.Patch(draw, postfix: RefreshHook(nameof(AfterDraw)));
                    harmony.Patch(clear, postfix: RefreshHook(nameof(AfterClear)));
                    harmony.Patch(processHovers, postfix: RefreshHook(nameof(AfterHovers)));
                    harmony.Patch(alarmChanged, postfix: RefreshHook(nameof(AfterGuardChanged)));
                    // Adding, removing and expiring effects rebuilds the active effect before this call.
                    harmony.Patch(speedCalculated, postfix: RefreshHook(nameof(AfterGuardChanged)));
                    harmony.Patch(pointsChanged, postfix: RefreshHook(nameof(AfterPointsChanged)));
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
                        pending = false;
                    }

                    // The native renderer takes the next pooled slot and advances the cursor.
                    var slot = (int)pathsUsed.GetValue(display) - 1;
                    if (slot >= 0)
                        shown[slot] = new ShownPath
                        {
                            Guard = scope.AI, Owner = scope.Owner, LastInputs = ReadInputs(scope.AI),
                        };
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
                    pending = false;
                }
                catch (Exception e) { Stop(e); }
            }

            private static void AfterGuardChanged(object __instance)
            {
                if (!ready || redrawing || current?.Preview == true || shown.Count == 0) return;
                try
                {
                    var owner = Address(__instance);
                    foreach (var path in shown.Values)
                    {
                        if (path.Owner != owner) continue;
                        path.Dirty = true;
                        pending = true;
                    }
                }
                catch (Exception e) { Stop(e); }
            }

            private static void AfterPointsChanged()
            {
                if (!ready || redrawing || current?.Preview == true || shown.Count == 0) return;
                // The stock HUD signal has no unit argument. Compare only the visible previews.
                foreach (var path in shown.Values) path.Dirty = true;
                pending = true;
            }

            private static void AfterHovers()
            {
                // Let the engine finish applying the change before plotting on its next hover pass.
                if (!ready || !enabled || !pending) return;
                pending = false;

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
                        if (!path.Dirty || slot >= used) continue;
                        path.Dirty = false;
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
                pending = false;
                shown.Clear();
                display = null;
                Plugin.Log.LogWarning("EnemyPatrol: movement preview refresh disabled after an error. " + error);
            }
        }
    }
}
