using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RPG.Map.Security;

namespace CKFHardMode
{
    internal static class DeadAirBioScan
    {
        // [measured] Official/data.db, TalentModel 8011 (Dead Air).
        private const long DeadAir = 8011;
        private static PropertyInfo turnState, tokenModel, talentType, activeTurns;
        private static object turnStart;
        private static bool warned;
        [ThreadStatic] private static bool releasingDeadAir;

        internal static void Init(Harmony harmony)
        {
            var game = Assembly.Load("CoreRPG_v1");
            var manager = game.GetType("RPG.Core.GameManager", true);
            var token = game.GetType("RPG.Map.Token.ITalentToken", true);
            var model = game.GetType("ITalentTokenModel", true);
            var field = game.GetType("RPG.Map.Security.BioScanField", true);
            var state = game.GetType("RPG.Core.GameManager+GameTurnState", true);
            turnState = RequireProperty(manager, "TurnState", state);
            turnStart = Enum.Parse(state, "TurnStart");
            tokenModel = RequireProperty(token, "TalentToken", model);
            talentType = RequireProperty(model, "TalentTypeId", typeof(long));
            activeTurns = RequireProperty(model, "ActiveTurns", typeof(long));

            var release = RequireTarget(manager, "ReleaseAllTokenJams", token);
            var add = RequireTarget(field, "AddSecurityEvent", typeof(int));
            var pointer = NativePointer(release);
            var eventPointer = NativePointer(add);
            if (pointer != IntPtr.Zero && pointer == eventPointer)
                throw new InvalidOperationException("Bio-Scan and token release share a native target.");

            harmony.Patch(add, prefix: new HarmonyMethod(typeof(DeadAirBioScan), nameof(AllowReport)));
            harmony.Patch(release, prefix: new HarmonyMethod(typeof(DeadAirBioScan), nameof(BeginRelease)),
                finalizer: new HarmonyMethod(typeof(DeadAirBioScan), nameof(EndRelease)));
            // Keep the field fix available if a later build changes pressure scanners.
            try
            {
                var enable = AccessTools.DeclaredMethod(typeof(PressureScanner),
                    nameof(PressureScanner.EnableDevice), Type.EmptyTypes);
                if (enable?.ReturnType != typeof(bool) || enable.IsStatic)
                    throw new MissingMethodException("PressureScanner.EnableDevice");
                harmony.Patch(enable, prefix: new HarmonyMethod(typeof(DeadAirBioScan), nameof(BeginPressure)),
                    finalizer: new HarmonyMethod(typeof(DeadAirBioScan), nameof(EndPressure)));
                Plugin.Log.LogInfo("DeadAirBioScan: pressure scanner expiry guard installed.");
            }
            catch (Exception error)
            {
                Plugin.Log.LogWarning($"DeadAirBioScan: keeping stock pressure scanner reports. {error}");
            }
            Plugin.Log.LogInfo("DeadAirBioScan: turn-end report fix installed.");
        }

        // [measured] GameAssembly.dll build 27790130, OnEvent_NewTurnCommand.MoveNext
        // sets TurnStart before ticking tokens. GameCharacterTalentTokenModel.IsAlive
        // tests ActiveTurns > 0. DestroyGameTalentToken releases jams before the
        // coroutine sums registered events (0x181018DFD, 0x18101A713).
        private static void BeginRelease(object __instance, object __0, out bool __state)
        {
            __state = releasingDeadAir;
            releasingDeadAir = false;
            try
            {
                if (!Equals(turnState.GetValue(__instance), turnStart)) return;
                var model = tokenModel.GetValue(__0);
                releasingDeadAir = (long)talentType.GetValue(model) == DeadAir
                    && (long)activeTurns.GetValue(model) <= 0;
            }
            catch (Exception error)
            {
                if (warned) return;
                warned = true;
                Plugin.Log.LogWarning("DeadAirBioScan: could not read token expiry. Keeping stock reports. "
                    + error.GetBaseException().Message);
            }
        }

        private static void EndRelease(bool __state) => releasingDeadAir = __state;

        // [measured] Build 27790130, PressureScanner.EnableDevice checks isTriggered
        // at 0x180A24E41 before the notification, event insert and registration
        // (0x180A2515D/183). Leave the device activation, animation and block intact.
        // Restore the exact previous flag even if the native call fails or nests.
        private static void BeginPressure(PressureScanner __instance, out bool __state)
        {
            __state = false;
            if (!releasingDeadAir || __instance.isTriggered) return;
            __instance.isTriggered = true;
            __state = true;
        }

        private static void EndPressure(PressureScanner __instance, bool __state)
        {
            if (__state) __instance.isTriggered = false;
        }

        // [measured] BioScanField.EnableDevice calls AddSecurityEvent synchronously
        // (0x1809FD017). Leave reactivation and the separate StartDeviceTurn scan
        // alone. Skip the report before it is inserted or registered.
        private static bool AllowReport(int __0)
        {
            if (!releasingDeadAir) return true;
            Plugin.Log.LogInfo($"DeadAirBioScan: skipped expiry report for {__0} signatures.");
            return false;
        }

        private static PropertyInfo RequireProperty(Type type, string name, Type expected)
        {
            var property = AccessTools.Property(type, name);
            return property?.PropertyType == expected && property.GetMethod is { IsStatic: false }
                ? property : throw new MissingMemberException(type.FullName, name);
        }

        private static MethodInfo RequireTarget(Type type, string name, Type parameter)
        {
            var method = AccessTools.DeclaredMethod(type, name, new[] { parameter });
            return method?.ReturnType == typeof(void) && !method.IsStatic
                ? method : throw new MissingMethodException(type.FullName, name);
        }

        private static IntPtr NativePointer(MethodInfo method)
        {
            var field = method.DeclaringType.GetFields(AccessTools.all).Single(f =>
                f.IsStatic && f.FieldType == typeof(IntPtr) &&
                f.Name.StartsWith("NativeMethodInfoPtr_" + method.Name + "_", StringComparison.Ordinal));
            return (IntPtr)field.GetValue(null);
        }
    }
}
