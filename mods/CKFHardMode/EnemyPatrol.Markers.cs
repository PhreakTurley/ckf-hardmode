using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using HarmonyLib;

namespace CKFHardMode
{
    internal static partial class EnemyPatrol
    {
        private static class PreviewMarkers
        {
            private const float DistanceTolerance = 0.001f;
            private static readonly Dictionary<IntPtr, PreviewPips> previews = new();
            private static bool ready;
            private static PropertyInfo apPoints, apDots, pointCount, pointAt, dotCount, dotAt,
                distance, position, isDotCenter, pathLength, baseColor, unitPoints, pointUnit;
            private static MethodInfo drawDisc, flat, lookRotation, addDot, getMP, roundDown;
            private static FieldInfo x, z, alpha;
            private static ConstructorInfo vectorConstructor, colorConstructor, dotListConstructor;
            private static object up;

            private sealed class PreviewPips
            {
                internal object Red;
                internal readonly List<object[]> Colored = new();
            }

            private sealed class DrawState
            {
                internal object Original;
                internal PreviewPips Pips;
            }

            internal static void Init(Harmony harmony, Type ai, Type vector)
            {
                try
                {
                    var shape = RequireType("RPG.UI.VFX.SmartShapes.SmartShape_MovementPath");
                    var overlay = RequireType("RPG.UI.MapOverlay.OnMapTalentRangeDisplay");
                    apPoints = Property(shape, "apPoints");
                    apDots = Property(shape, "apDots");
                    pathLength = Property(shape, "maxGlobalDistance");
                    baseColor = Property(shape, "baseColor");
                    pointCount = Property(apPoints.PropertyType, "Count");
                    pointAt = Property(apPoints.PropertyType, "Item");
                    distance = Property(pointAt.PropertyType, "Distance");
                    position = Property(pointAt.PropertyType, "Position");
                    isDotCenter = Property(pointAt.PropertyType, "IsDotCenter");
                    dotCount = Property(apDots.PropertyType, "Count");
                    dotAt = Property(apDots.PropertyType, "Item");
                    addDot = Method(apDots.PropertyType, "Add", vector);
                    dotListConstructor = apDots.PropertyType.GetConstructor(Type.EmptyTypes)
                        ?? throw new MissingMethodException(apDots.PropertyType.FullName, ".ctor()");

                    unitPoints = Property(ai, "UnitActionPoints");
                    pointUnit = Property(unitPoints.PropertyType, "MinumumUnitOfSpend");
                    getMP = Method(unitPoints.PropertyType, "GetMovePoints");
                    roundDown = Method(RequireType("RPG.Util.MathUtil"), "RoundDown", typeof(float), typeof(double));

                    var color = baseColor.PropertyType;
                    var quaternion = waypointRotation.PropertyType;
                    var discColors = RequireType("Shapes.DiscColors");
                    x = AccessTools.Field(vector, "x") ?? throw new MissingFieldException(vector.FullName, "x");
                    z = AccessTools.Field(vector, "z") ?? throw new MissingFieldException(vector.FullName, "z");
                    alpha = AccessTools.Field(color, "a") ?? throw new MissingFieldException(color.FullName, "a");
                    vectorConstructor = vector.GetConstructor(new[] { typeof(float), typeof(float), typeof(float) })
                        ?? throw new MissingMethodException(vector.FullName, ".ctor(float, float, float)");
                    colorConstructor = color.GetConstructor(new[] { typeof(float), typeof(float), typeof(float), typeof(float) })
                        ?? throw new MissingMethodException(color.FullName, ".ctor(float, float, float, float)");
                    up = NativeVector(Vector3.UnitY);
                    lookRotation = Method(quaternion, "LookRotation", vector, vector);
                    flat = Method(discColors, "Flat", color);
                    drawDisc = Method(RequireType("Shapes.Draw"), "Disc", vector, quaternion, discColors);

                    var setPath = Method(shape, "SetPath", typeof(bool), moverOrder.PropertyType, apDots.PropertyType,
                        quaternion, typeof(float), typeof(bool), typeof(float), typeof(bool));
                    var clearPath = Method(shape, "ClearPath");
                    var drawRun = Method(shape, "DrawRunMode");
                    var destroy = Method(overlay, "OnDestroy");

                    harmony.Patch(setPath, postfix: MarkerHook(nameof(AfterSetPath)));
                    harmony.Patch(clearPath, postfix: MarkerHook(nameof(AfterClearPath)));
                    harmony.Patch(drawRun, prefix: MarkerHook(nameof(BeforeDrawRun)), finalizer: MarkerHook(nameof(AfterDrawRun)));
                    harmony.Patch(destroy, postfix: MarkerHook(nameof(AfterOverlayDestroyed)));
                    ready = true;
                    Plugin.Log.LogInfo("EnemyPatrol: movement preview pip colors installed.");
                }
                catch (Exception e) { Stop(e); }
            }

            private static void AfterSetPath(object __instance, bool __0, object __1, object __2, float __4, float __6)
            {
                if (!ready || !enabled) return;
                var scope = current;
                if (previews.Count == 0 && scope?.Preview != true) return;
                try
                {
                    var shape = Address(__instance);
                    previews.Remove(shape);
                    if (scope?.Preview != true || __0 || __1 == null || __2 == null || (int)dotCount.GetValue(__2) < 2) return;
                    var order = moverOrder.GetValue(scope.Mover);
                    if (order == null || Address(__1) != Address(order) || !float.IsFinite(__6) || __6 < 0) return;

                    var length = (float)pathLength.GetValue(__instance);
                    if (!float.IsFinite(length) || length <= DistanceTolerance) return;
                    var stop = Math.Min(__6, length);
                    var mp = MovePointDistance(scope.AI, __4);
                    var styles = apPoints.GetValue(__instance);
                    var stock = apDots.GetValue(__instance);
                    var pips = new PreviewPips { Red = dotListConstructor.Invoke(null) };
                    var opacity = (float)alpha.GetValue(baseColor.GetValue(__instance));
                    var blue = DiscColor(0.24f, 0.64f, 1f, opacity);
                    var yellow = DiscColor(1f, 0.83f, 0.20f, opacity);
                    // Use the same horizontal disc orientation as DrawRunMode.
                    var rotation = lookRotation.Invoke(null, new[] { up, up });
                    var stockCount = (int)dotCount.GetValue(stock);
                    var styleCount = (int)pointCount.GetValue(styles);
                    int nextDot = 0;
                    bool hasStop = false;
                    object stopPosition = null;
                    var previousPosition = Vector3.Zero;
                    float previousDistance = 0;
                    for (int i = 0; i < styleCount; i++)
                    {
                        var style = pointAt.GetValue(styles, new object[] { i });
                        var at = (float)distance.GetValue(style);
                        var point = position.GetValue(style);
                        var coordinates = Coordinates(point);
                        if (stopPosition == null && at >= stop - DistanceTolerance)
                        {
                            stopPosition = i == 0 || at <= previousDistance + DistanceTolerance
                                ? point
                                : NativeVector(Vector3.Lerp(previousPosition, coordinates, Math.Clamp((stop - previousDistance) / (at - previousDistance), 0, 1)));
                        }
                        previousDistance = at;
                        previousPosition = coordinates;

                        if (nextDot >= stockCount || !(bool)isDotCenter.GetValue(style)) continue;
                        var dot = dotAt.GetValue(stock, new object[] { nextDot });
                        if (Vector3.DistanceSquared(coordinates, Coordinates(dot)) > DistanceTolerance * DistanceTolerance) continue;
                        nextDot++;

                        if (at > stop + DistanceTolerance)
                        {
                            addDot.Invoke(pips.Red, new[] { dot });
                            continue;
                        }

                        bool isStop = Math.Abs(at - stop) <= DistanceTolerance;
                        pips.Colored.Add(new[] { dot, rotation, !isStop && at <= mp + DistanceTolerance ? blue : yellow });
                        hasStop |= isStop;
                    }
                    // Leave the stock render intact if the style and rendered dot lists disagree.
                    if (nextDot != stockCount) return;
                    if (!hasStop && stopPosition != null)
                        pips.Colored.Add(new[] { stopPosition, rotation, yellow });
                    if (pips.Colored.Count > 0) previews[shape] = pips;
                }
                catch (Exception e) { Stop(e); }
            }

            private static float MovePointDistance(object ai, float distancePerPoint)
            {
                var points = unitPoints.GetValue(ai);
                var unit = (float)pointUnit.GetValue(null);
                if (points == null || unit <= 0 || !float.IsFinite(unit) || !float.IsFinite(distancePerPoint)) return 0;
                var mp = (float)getMP.Invoke(points, null);
                if (!(mp > 0) || !float.IsFinite(mp)) return 0;
                var spendable = (long)roundDown.Invoke(null, new object[] { mp, (double)unit });
                return spendable / unit * distancePerPoint;
            }

            private static object DiscColor(float red, float green, float blue, float opacity)
                => flat.Invoke(null, new[] { colorConstructor.Invoke(new object[] { red, green, blue, opacity }) });

            private static Vector3 Coordinates(object value)
                => new((float)x.GetValue(value), (float)vectorY.GetValue(value), (float)z.GetValue(value));

            private static object NativeVector(Vector3 value)
                => vectorConstructor.Invoke(new object[] { value.X, value.Y, value.Z });

            private static void AfterClearPath(object __instance)
            {
                if (previews.Count == 0) return;
                try { previews.Remove(Address(__instance)); }
                catch (Exception e) { Stop(e); }
            }

            private static void BeforeDrawRun(object __instance, out DrawState __state)
            {
                __state = null;
                if (previews.Count == 0 || !enabled) return;
                try
                {
                    if (!previews.TryGetValue(Address(__instance), out var pips)) return;
                    __state = new DrawState { Original = apDots.GetValue(__instance), Pips = pips };
                    apDots.SetValue(__instance, pips.Red);
                }
                catch (Exception e) { Stop(e); }
            }

            private static void AfterDrawRun(object __instance, DrawState __state, Exception __exception)
            {
                if (__state == null) return;
                try
                {
                    apDots.SetValue(__instance, __state.Original);
                    if (__exception != null || !ready) return;
                    foreach (var args in __state.Pips.Colored) drawDisc.Invoke(null, args);
                }
                catch (Exception e) { Stop(e); }
            }

            private static void AfterOverlayDestroyed() => previews.Clear();

            private static HarmonyMethod MarkerHook(string name) => new HarmonyMethod(typeof(PreviewMarkers), name);

            private static void Stop(Exception error)
            {
                ready = false;
                previews.Clear();
                Plugin.Log.LogWarning("EnemyPatrol: movement preview pip colors disabled after an error. " + error);
            }
        }
    }
}
