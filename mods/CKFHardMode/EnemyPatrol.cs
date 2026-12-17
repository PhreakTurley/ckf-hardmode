using System;
using System.Reflection;
using HarmonyLib;

namespace CKFHardMode
{
    internal static partial class EnemyPatrol
    {
        // The native patrol calls use movement rule 1 and treat this squared
        // distance from Vector3.zero as the unset waypoint sentinel.
        private const int PatrolMovementRule = 1;
        private const float UnsetWaypointSquared = 1e-10f;
        private const float WaypointNavRadius = 5f;

        private static bool enabled;
        private static int randomPatrol;
        private static PropertyInfo pointer, mover, moverOrder, movementSpeed, patrolBase, alarm, model,
            baseCache, bonusCache, patroller, patrolPath, patrolType, patrolIndex,
            waypoint, waypointRotation, plottingFilter, squaredMagnitude, transform, rotation, angles;
        private static FieldInfo vectorY;
        private static MethodInfo setSpeed, isFlying, protectsVip, isSingle, hasArrived, currentPoint,
            getPoint, getRotation, sampleNavPoint, approximately;

        [ThreadStatic]
        private static PatrolScope current;

        private sealed class PatrolScope
        {
            internal PatrolScope Previous;
            internal SpeedSnapshot OriginalSpeed;
            internal object AI, Mover, OriginalRotation, Destination;
            internal IntPtr Owner, MoverPointer;
            internal bool Preview, OrdinaryPatrol, NoPrediction, RotationChanged;
        }

        private sealed class SpeedSnapshot
        {
            internal object Base, Bonus, Speed;
        }

        internal static void Init(Harmony harmony)
        {
            try
            {
                var ai = RequireType("RPG.Control.AIController");
                pointer = Property(RequireType("Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase"), "Pointer");
                var plan = Method(ai, "PlanPatrolEvent", typeof(bool), typeof(float));
                var show = Method(ai, "ShowPatrolPath");
                var next = Method(ai, "GetNextPatrolPoint");
                var vector = next.ReturnType;

                mover = Property(ai, "UnitMover");
                moverOrder = Property(mover.PropertyType, "UnitMoverOrder");
                movementSpeed = Property(mover.PropertyType, "MovementSpeed");
                plottingFilter = Property(moverOrder.PropertyType, "NavMeshPlottingFilter");
                var rule = typeof(int);
                foreach (var candidate in mover.PropertyType.GetMethods(AccessTools.all))
                {
                    var args = candidate.GetParameters();
                    if (candidate.Name == "PrecalculatePath" && args.Length == 3
                        && args[0].ParameterType == vector && args[1].ParameterType.IsEnum
                        && args[2].ParameterType == typeof(bool))
                    {
                        rule = args[1].ParameterType;
                        break;
                    }
                }
                var plot = Method(mover.PropertyType, "PrecalculatePath", vector, rule, typeof(bool));
                hasArrived = Method(mover.PropertyType, "HasArrived", vector);
                setSpeed = Method(ai, "SetMoveSpeed", typeof(float), typeof(long));
                baseCache = Property(ai, "cachedMoveSpeedBase");
                bonusCache = Property(ai, "cachedMoveSpeedExtraBonus");
                alarm = Property(ai, "UnitAlarmLevel");
                model = Property(ai, "MonsterType");
                isFlying = Method(model.PropertyType, "IsFlying");
                patrolBase = Property(model.PropertyType, "PatrolSpeed");
                protectsVip = Method(ai, "IsBehaviorProtectVIP");

                patroller = Property(ai, "AIUnitPatroller");
                patrolIndex = Property(patroller.PropertyType, "PatrolIndex");
                patrolPath = Property(patroller.PropertyType, "patrol");
                patrolType = Property(patrolPath.PropertyType, "patrolType");
                randomPatrol = Convert.ToInt32(Enum.Parse(patrolType.PropertyType, "Random"));
                isSingle = Method(patroller.PropertyType, "CheckPatrolSingle");
                currentPoint = Method(patroller.PropertyType, "CurrentPatrolWaypointPosition", plottingFilter.PropertyType);
                getPoint = Method(patrolPath.PropertyType, "GetWaypoint", typeof(long));
                getRotation = Method(patrolPath.PropertyType, "GetWaypointRotation", typeof(long));
                waypoint = Property(ai, "_patrolPositionWaypoint");
                waypointRotation = Property(ai, "_patrolPositionRotation");
                squaredMagnitude = Property(vector, "sqrMagnitude");
                vectorY = AccessTools.Field(vector, "y") ?? throw new MissingFieldException(vector.FullName, "y");
                transform = Property(ai, "transform");
                rotation = Property(transform.PropertyType, "rotation");
                angles = Property(rotation.PropertyType, "eulerAngles");
                approximately = Method(RequireType("UnityEngine.Mathf"), "Approximately", typeof(float), typeof(float));
                sampleNavPoint = Method(RequireType("RPG.Util.NavigationUtil"), "IsValidNavigationPoint",
                    vector.MakeByRefType(), typeof(float), plottingFilter.PropertyType);

                // The typed value result matches Vector3 in the installed interop.
                var choose = AccessTools.Method(typeof(EnemyPatrol), nameof(ChooseWaypoint)).MakeGenericMethod(vector);
                harmony.Patch(plan, prefix: Hook(nameof(Begin)), finalizer: Hook(nameof(End)));
                harmony.Patch(show, prefix: Hook(nameof(Begin)), finalizer: Hook(nameof(End)));
                harmony.Patch(next, prefix: new HarmonyMethod(choose));
                harmony.Patch(plot, prefix: Hook(nameof(BeforePath)));
                enabled = true;
                Plugin.Log.LogInfo("EnemyPatrol: patrol movement speed and path prediction hooks installed.");
                PreviewRefresh.Init(harmony, ai, show);
                PreviewMarkers.Init(harmony, ai, vector);
            }
            catch (Exception e) { Disable(e); }
        }

        private static void Begin(MethodBase __originalMethod, object __instance, out PatrolScope __state)
        {
            __state = null;
            if (!enabled) return;
            try
            {
                var unitMover = mover.GetValue(__instance);
                if (unitMover == null) return;
                __state = new PatrolScope
                {
                    Previous = current, AI = __instance, Mover = unitMover,
                    Owner = Address(__instance), MoverPointer = Address(unitMover),
                    Preview = __originalMethod.Name == "ShowPatrolPath",
                };
                if (__state.Preview)
                    __state.OriginalSpeed = new SpeedSnapshot
                    {
                        Base = baseCache.GetValue(__instance), Bonus = bonusCache.GetValue(__instance),
                        Speed = movementSpeed.GetValue(unitMover),
                    };
                current = __state;
            }
            catch (Exception e)
            {
                __state = null;
                Disable(e);
            }
        }

        private static void End(PatrolScope __state)
        {
            if (__state == null) return;
            current = __state.Previous;
            try
            {
                if (__state.RotationChanged)
                    waypointRotation.SetValue(__state.AI, __state.OriginalRotation);
                // The stock preview also calls CalculateMoveSpeed before
                // PrecalculatePath. Restore the cache from preview entry.
                if (__state.OrdinaryPatrol && __state.OriginalSpeed is SpeedSnapshot original)
                {
                    baseCache.SetValue(__state.AI, original.Base);
                    bonusCache.SetValue(__state.AI, original.Bonus);
                    movementSpeed.SetValue(__state.Mover, original.Speed);
                }
            }
            catch (Exception e) { Disable(e); }
        }

        private static bool ChooseWaypoint<T>(object __instance, ref T __result) where T : struct
        {
            var scope = current;
            if (!enabled || scope == null) return true;
            try
            {
                if (scope.Owner != Address(__instance)) return true;
                // The other branches in both callers plot event, security
                // order or hunt destinations without calling this method.
                scope.OrdinaryPatrol = true;
                if (!scope.Preview) return true;
                if (scope.Destination == null && !scope.NoPrediction)
                    PredictWaypoint(scope);
                __result = scope.Destination is T point ? point : default;
                return false;
            }
            catch (Exception e)
            {
                Disable(e);
                return true;
            }
        }

        private static void PredictWaypoint(PatrolScope scope)
        {
            var patrol = patroller.GetValue(scope.AI);
            var path = patrolPath.GetValue(patrol);
            var order = moverOrder.GetValue(scope.Mover);
            var filter = plottingFilter.GetValue(order);
            if ((bool)isSingle.Invoke(patrol, null))
            {
                scope.Destination = currentPoint.Invoke(patrol, new[] { filter });
                return;
            }

            var point = waypoint.GetValue(scope.AI);
            var cachedRotation = waypointRotation.GetValue(scope.AI);
            if ((float)squaredMagnitude.GetValue(point) >= UnsetWaypointSquared
                && (!((bool)hasArrived.Invoke(scope.Mover, new[] { point }))
                    || !FacingWaypoint(scope.AI, cachedRotation)))
            {
                scope.Destination = point;
                return;
            }

            // AdvancePatrolPoint rolls RNG for random paths. There is no known
            // next waypoint in that case until the guard actually plans.
            if (Convert.ToInt32(patrolType.GetValue(path)) == randomPatrol)
            {
                scope.NoPrediction = true;
                return;
            }

            var index = (long)patrolIndex.GetValue(patrol) + 1;
            var position = getPoint.Invoke(path, new object[] { index });
            var navArgs = new[] { position, WaypointNavRadius, filter };
            sampleNavPoint.Invoke(null, navArgs);
            scope.Destination = navArgs[0];
            scope.OriginalRotation = cachedRotation;
            scope.RotationChanged = true;
            // The renderer reads this field separately from the return value.
            // The live waypoint and patrol index remain owned by turn planning.
            waypointRotation.SetValue(scope.AI, getRotation.Invoke(path, new object[] { index }));
        }

        private static bool FacingWaypoint(object ai, object cachedRotation)
        {
            var actual = rotation.GetValue(transform.GetValue(ai));
            return (bool)approximately.Invoke(null,
                new[] { vectorY.GetValue(angles.GetValue(actual)), vectorY.GetValue(angles.GetValue(cachedRotation)) });
        }

        private static bool BeforePath(object __instance, object __1, ref bool __result)
        {
            var scope = current;
            if (!enabled || scope?.OrdinaryPatrol != true) return true;
            try
            {
                if (Convert.ToInt32(__1) != PatrolMovementRule || scope.MoverPointer != Address(__instance))
                    return true;
                if (scope.NoPrediction)
                {
                    __result = false;
                    return false;
                }

                var monster = model.GetValue(scope.AI);
                if (monster == null || (bool)isFlying.Invoke(monster, null) || (bool)protectsVip.Invoke(scope.AI, null))
                    return true;
                // CalculateMoveSpeed in Planning refreshes effects against the
                // previous base/bonus. Supply the ground patrol branch's inputs
                // just before the mover converts the budget into distance.
                var patrolBonus = Convert.ToInt32(alarm.GetValue(scope.AI)) == 0 ? 0L : 25L;
                setSpeed.Invoke(scope.AI, new[] { patrolBase.GetValue(monster), patrolBonus });
            }
            catch (Exception e) { Disable(e); }
            return true;
        }

        private static IntPtr Address(object obj) => (IntPtr)pointer.GetValue(obj);

        private static Type RequireType(string name)
            => AccessTools.TypeByName(name) ?? throw new TypeLoadException(name);

        private static PropertyInfo Property(Type type, string name)
            => AccessTools.Property(type, name) ?? throw new MissingMemberException(type.FullName, name);

        private static MethodInfo Method(Type type, string name, params Type[] args)
            => AccessTools.Method(type, name, args) ?? throw new MissingMethodException(type.FullName, name);

        private static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(EnemyPatrol), name);

        private static void Disable(Exception exception)
        {
            enabled = false;
            Plugin.Log.LogError("EnemyPatrol: patrol movement hooks disabled after an error. " + exception);
        }
    }
}
