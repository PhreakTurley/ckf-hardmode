using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;

namespace CKFHardMode
{
    internal static class MatrixApCarryover
    {
        [ThreadStatic] private static IntPtr matrixEffectActionPoints;
        private static PropertyInfo unitActionPoints;
        private static MethodInfo addMatrixActionPoints;
        private static bool reportedError;

        internal static void Init(Harmony harmony)
        {
            var game = Assembly.Load("CoreRPG_v1");
            var player = game.GetType("RPG.Control.PlayerController", throwOnError: true);
            var effect = game.GetType("RPG.Database.Models.MatrixEffectModel", throwOnError: true);
            var points = game.GetType("RPG.Core.ActionPoints", throwOnError: true);
            unitActionPoints = AccessTools.Property(player, "UnitActionPoints");
            if (unitActionPoints?.PropertyType != points || unitActionPoints.GetGetMethod() == null)
                throw new MissingMemberException(player.FullName, "UnitActionPoints");

            var applyEffect = RequireNativeMethod(player, "AddMatrixEffect", effect, typeof(long), typeof(long));
            var addActionPoints = RequireNativeMethod(points, "AddActionPoints", typeof(float));
            addMatrixActionPoints = RequireNativeMethod(points, "AddMatrixActionPoints", typeof(float));
            var targets = new[] { applyEffect, addActionPoints, addMatrixActionPoints };
            var pointers = targets.Select(NativeMethodPointer).Where(p => p != IntPtr.Zero).ToArray();
            if (pointers.Distinct().Count() != pointers.Length)
                throw new InvalidOperationException("Matrix AP methods share a native proxy target.");

            harmony.Patch(addActionPoints, prefix: Hook(nameof(RouteMatrixGain)));
            harmony.Patch(applyEffect, prefix: Hook(nameof(EnterMatrixEffect)),
                finalizer: Hook(nameof(LeaveMatrixEffect)));
            Plugin.Log.LogInfo("Matrix AP Carryover: Matrix effect AP gain hooks installed.");
        }

        private static void EnterMatrixEffect(object __instance, out IntPtr __state)
        {
            __state = matrixEffectActionPoints;
            matrixEffectActionPoints = IntPtr.Zero;
            try
            {
                if (unitActionPoints.GetValue(__instance) is Il2CppObjectBase points)
                    matrixEffectActionPoints = points.Pointer;
            }
            catch (Exception error) { Warn(error); }
        }

        private static Exception LeaveMatrixEffect(IntPtr __state, Exception __exception)
        {
            matrixEffectActionPoints = __state;
            return __exception;
        }

        private static bool RouteMatrixGain(object __instance, float __0)
        {
            if (matrixEffectActionPoints == IntPtr.Zero || __0 <= 0 ||
                __instance is not Il2CppObjectBase points || points.Pointer != matrixEffectActionPoints)
                return true;

            // Both methods grant AP and dispatch the same HUD update. The Matrix
            // method leaves MaxActionPointsThisTurn alone, as it does for the
            // AP from the cyberdeck and active effects on connection.
            var owner = matrixEffectActionPoints;
            matrixEffectActionPoints = IntPtr.Zero;
            try { addMatrixActionPoints.Invoke(__instance, new object[] { __0 }); }
            catch (Exception error)
            {
                // The native method grants AP before dispatching the HUD update.
                // Do not apply the grant again if dispatch threw.
                Warn(error);
            }
            finally { matrixEffectActionPoints = owner; }
            return false;
        }

        private static MethodInfo RequireNativeMethod(Type type, string name, params Type[] parameters)
        {
            var method = AccessTools.Method(type, name, parameters);
            if (method == null || method.IsStatic || method.ReturnType != typeof(void))
                throw new MissingMethodException(type.FullName, name);
            return method;
        }

        private static IntPtr NativeMethodPointer(MethodInfo method)
        {
            var field = method.DeclaringType.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .SingleOrDefault(field => field.FieldType == typeof(IntPtr) &&
                    field.Name.StartsWith("NativeMethodInfoPtr_" + method.Name + "_", StringComparison.Ordinal));
            return field == null ? throw new MissingMemberException(method.DeclaringType.FullName, method.Name)
                : (IntPtr)field.GetValue(null);
        }

        private static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(MatrixApCarryover), name);

        private static void Warn(Exception error)
        {
            if (reportedError) return;
            reportedError = true;
            Plugin.Log.LogWarning("Matrix AP Carryover: " + error.GetBaseException().Message);
        }
    }
}
