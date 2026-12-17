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
            private const float PositionTolerance = 0.001f;
            private const float HeightAbovePath = 0.006f;

            private static readonly Dictionary<IntPtr, List<object[]>> lines = new();
            private static bool ready;
            private static PropertyInfo polyline, positions, count, pointAt, lineThickness, pipRadius,
                destinationRadius, baseColor, unitPoints, pointUnit;
            private static MethodInfo drawLine, getMP, roundDown;
            private static FieldInfo x, z;
            private static ConstructorInfo vectorConstructor;
            private static object roundCap, meters;

            internal static void Init(Harmony harmony, Type ai, Type vector)
            {
                try
                {
                    var shape = RequireType("RPG.UI.VFX.SmartShapes.SmartShape_MovementPath");
                    var overlay = RequireType("RPG.UI.MapOverlay.OnMapTalentRangeDisplay");
                    polyline = Property(shape, "wayPolyLine");
                    positions = Property(polyline.PropertyType, "WayPointsPosition");
                    count = Property(positions.PropertyType, "Count");
                    pointAt = Property(positions.PropertyType, "Item");
                    lineThickness = Property(shape, "lineThickness");
                    pipRadius = Property(shape, "apOuterRadius");
                    destinationRadius = Property(shape, "endOuterRadius");
                    baseColor = Property(shape, "baseColor");

                    unitPoints = Property(ai, "UnitActionPoints");
                    pointUnit = Property(unitPoints.PropertyType, "MinumumUnitOfSpend");
                    getMP = Method(unitPoints.PropertyType, "GetMovePoints");
                    roundDown = Method(RequireType("RPG.Util.MathUtil"), "RoundDown", typeof(float), typeof(double));

                    x = AccessTools.Field(vector, "x") ?? throw new MissingFieldException(vector.FullName, "x");
                    z = AccessTools.Field(vector, "z") ?? throw new MissingFieldException(vector.FullName, "z");
                    vectorConstructor = AccessTools.Constructor(vector, new[] { typeof(float), typeof(float), typeof(float) })
                        ?? throw new MissingMethodException(vector.FullName, ".ctor(float, float, float)");
                    var cap = RequireType("Shapes.LineEndCap");
                    var space = RequireType("Shapes.ThicknessSpace");
                    var color = baseColor.PropertyType;
                    roundCap = Enum.Parse(cap, "Round");
                    meters = Enum.Parse(space, "Meters");
                    drawLine = Method(RequireType("Shapes.Draw"), "Line_Internal", cap, space, vector, vector, color, color, typeof(float));

                    var setPath = Method(shape, "SetPath", typeof(bool), moverOrder.PropertyType, positions.PropertyType,
                        waypointRotation.PropertyType, typeof(float), typeof(bool), typeof(float), typeof(bool));
                    var clearPath = Method(shape, "ClearPath");
                    var drawRun = Method(shape, "DrawRunMode");
                    var destroy = Method(overlay, "OnDestroy");

                    harmony.Patch(setPath, postfix: MarkerHook(nameof(AfterSetPath)));
                    harmony.Patch(clearPath, postfix: MarkerHook(nameof(AfterClearPath)));
                    harmony.Patch(drawRun, postfix: MarkerHook(nameof(AfterDrawRun)));
                    harmony.Patch(destroy, postfix: MarkerHook(nameof(AfterOverlayDestroyed)));
                    ready = true;
                    Plugin.Log.LogInfo("EnemyPatrol: movement preview markers installed.");
                }
                catch (Exception e) { Stop(e); }
            }

            private static void AfterSetPath(object __instance, bool __0, object __1, object __2, float __4, float __6)
            {
                if (!ready || !enabled) return;
                var scope = current;
                // SetPath also serves regular movement and other talent overlays. Forget any prior use of the shape.
                if (lines.Count == 0 && scope?.Preview != true) return;
                try
                {
                    var shape = Address(__instance);
                    lines.Remove(shape);
                    if (scope?.Preview != true || __0 || __1 == null || __2 == null || (int)count.GetValue(__2) < 2) return;
                    var order = moverOrder.GetValue(scope.Mover);
                    if (order == null || Address(__1) != Address(order) || !float.IsFinite(__6) || __6 < 0) return;

                    var path = positions.GetValue(polyline.GetValue(__instance));
                    var points = new Vector3[(int)count.GetValue(path)];
                    for (var i = 0; i < points.Length; i++)
                    {
                        var point = pointAt.GetValue(path, new object[] { i });
                        points[i] = new Vector3((float)x.GetValue(point), (float)vectorY.GetValue(point), (float)z.GetValue(point));
                    }

                    var length = 0f;
                    for (var i = 1; i < points.Length; i++) length += Vector3.Distance(points[i - 1], points[i]);
                    if (length <= PositionTolerance || !float.IsFinite(length)) return;

                    var stop = Math.Min(__6, length);
                    var mp = MovePointDistance(scope.AI, __4);
                    var thickness = (float)lineThickness.GetValue(__instance);
                    if (thickness <= 0 || !float.IsFinite(thickness)) return;
                    var radius = Math.Max(thickness, (float)pipRadius.GetValue(__instance));
                    var color = baseColor.GetValue(__instance);
                    var bars = new List<object[]>(4);
                    if (mp > PositionTolerance && mp < stop - PositionTolerance)
                        AddBar(bars, points, mp, thickness, radius * 0.5f, radius * 1.4f, color);

                    // Leave the center open for the stock pip or destination marker.
                    var stopGap = stop >= length - PositionTolerance
                        ? Math.Max(radius, (float)destinationRadius.GetValue(__instance)) : radius * 0.65f;
                    AddBar(bars, points, stop, thickness * 1.3f, stopGap, stopGap + radius * 1.7f, color);
                    if (bars.Count != 0) lines[shape] = bars;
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

            private static void AddBar(List<object[]> bars, Vector3[] points, float distance, float thickness,
                float gapRadius, float outerRadius, object color)
            {
                for (var i = 1; i < points.Length; i++)
                {
                    var segment = points[i] - points[i - 1];
                    var length = segment.Length();
                    if (length <= PositionTolerance) continue;
                    if (distance > length + PositionTolerance)
                    {
                        distance -= length;
                        continue;
                    }

                    var across = new Vector3(-segment.Z, 0, segment.X);
                    if (across.LengthSquared() <= PositionTolerance * PositionTolerance) return;
                    across = Vector3.Normalize(across);
                    var center = points[i - 1] + segment * Math.Clamp(distance / length, 0, 1);
                    center.Y += HeightAbovePath;
                    bars.Add(Line(center - across * outerRadius, center - across * gapRadius, color, thickness));
                    bars.Add(Line(center + across * gapRadius, center + across * outerRadius, color, thickness));
                    return;
                }
            }

            private static object[] Line(Vector3 start, Vector3 end, object color, float thickness)
                => new[] { roundCap, meters, NativeVector(start), NativeVector(end), color, color, thickness };

            private static object NativeVector(Vector3 value)
                => vectorConstructor.Invoke(new object[] { value.X, value.Y, value.Z });

            private static void AfterClearPath(object __instance)
            {
                if (lines.Count == 0) return;
                try { lines.Remove(Address(__instance)); }
                catch (Exception e) { Stop(e); }
            }

            private static void AfterDrawRun(object __instance)
            {
                if (lines.Count == 0 || !enabled) return;
                try
                {
                    // DrawRunMode returns inside the stock Shapes command, with the preview's render style still set.
                    if (!lines.TryGetValue(Address(__instance), out var bars)) return;
                    foreach (var line in bars) drawLine.Invoke(null, line);
                }
                catch (Exception e) { Stop(e); }
            }

            private static void AfterOverlayDestroyed() => lines.Clear();

            private static HarmonyMethod MarkerHook(string name) => new HarmonyMethod(typeof(PreviewMarkers), name);

            private static void Stop(Exception error)
            {
                ready = false;
                lines.Clear();
                Plugin.Log.LogWarning("EnemyPatrol: movement preview markers disabled after an error. " + error);
            }
        }
    }
}
