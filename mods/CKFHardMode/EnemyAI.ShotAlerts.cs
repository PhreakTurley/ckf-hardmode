using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;

namespace CKFHardMode
{
    internal static partial class EnemyAI
    {
        // WasAttackedFrom also runs on misses. Read the resolved roll on the
        // weapon action instead, after damage and the stock reaction have run.
        private sealed class ShotAction
        {
            internal readonly MethodInfo Impact;
            internal readonly PropertyInfo Shooter, Weapon, Target, Result, TargetAt, ResultAt;

            internal ShotAction(string name, bool indexed = false, bool reaction = false)
            {
                var type = RequireType("RPG.Core.Actions." + name);
                Impact = RequireMethod(type, "AttackImpact", indexed ? new[] { typeof(int) } : Type.EmptyTypes);
                if (Impact.IsStatic || Impact.ReturnType != typeof(void))
                    throw new InvalidOperationException("Unexpected AttackImpact signature on " + name);
                Shooter = RequireProperty(type, "ActingEntity");
                Weapon = reaction ? RequireProperty(type, "ActingWeapon") : null;
                Target = RequireProperty(type, indexed ? "TargetCombatEntities" :
                    reaction ? "defender" : "TargetCombatEntity");
                Result = RequireProperty(type, "attackResult");
                if (indexed)
                {
                    TargetAt = RequireProperty(Target.PropertyType, "Item", typeof(int));
                    ResultAt = RequireProperty(Result.PropertyType, "Item", typeof(int));
                }
                if (Shooter.PropertyType != RequireType("RPG.Core.ICombatEntity")
                    || (TargetAt ?? Target).PropertyType != Shooter.PropertyType
                    || (ResultAt ?? Result).PropertyType != RequireType("RPG.Combat.AttackResult")
                    || (Weapon ?? activeWeapon).PropertyType != activeWeapon.PropertyType)
                    throw new InvalidOperationException("Unexpected weapon action fields on " + name);
            }
        }

        private static readonly Dictionary<Type, ShotAction> shots = new();
        private static PropertyInfo attackHit, activeWeapon, unitHealth, isDead, shotAlarm;
        private static MethodInfo asAI, isMelee, raiseAlarm;
        private static long aggro;
        private static bool shotAlertsEnabled;

        private static void InitShotAlerts(Harmony harmony, Type ai)
        {
            asAI = typeof(Il2CppObjectBase).GetMethods().Single(m => m.Name == "TryCast"
                && m.IsGenericMethodDefinition && m.GetParameters().Length == 0).MakeGenericMethod(ai);
            attackHit = RequireProperty(RequireType("RPG.Combat.AttackResult"), "AttackHit");
            activeWeapon = RequireProperty(ai, "ActiveWeapon");
            isMelee = RequireMethod(activeWeapon.PropertyType, "IsMelee");
            unitHealth = RequireProperty(ai, "UnitHealth");
            isDead = RequireProperty(unitHealth.PropertyType, "IsDead");
            shotAlarm = RequireProperty(ai, "UnitAlarmLevel");
            aggro = Convert.ToInt64(Enum.Parse(shotAlarm.PropertyType, "Aggro"));
            raiseAlarm = RequireMethod(ai, "IncreaseAlarmLevel", typeof(long));
            if (attackHit.PropertyType != typeof(bool) || isDead.PropertyType != typeof(bool)
                || isMelee.ReturnType != typeof(bool) || raiseAlarm.ReturnType != typeof(bool))
                throw new InvalidOperationException("Unexpected NPC shot alert signature.");

            var seen = new HashSet<IntPtr>();
            foreach (var shot in new[] {
                new ShotAction("Fighter"), new ShotAction("MultiTargetFighter", indexed: true),
                new ShotAction("MovingFighter", indexed: true), new ShotAction("OverwatchMonitor", reaction: true),
                new ShotAction("CounterShotAttack", reaction: true) })
            {
                var type = shot.Impact.DeclaringType;
                var field = type.GetFields(AccessTools.all).Single(f => f.FieldType == typeof(IntPtr)
                    && f.Name.StartsWith("NativeMethodInfoPtr_AttackImpact_", StringComparison.Ordinal));
                var address = (IntPtr)field.GetValue(null);
                if (address != IntPtr.Zero && !seen.Add(address))
                    throw new InvalidOperationException("Duplicate AttackImpact proxy on " + type.Name);
                shots.Add(type, shot);
            }
            foreach (var shot in shots.Values)
                harmony.Patch(shot.Impact, postfix: Hook(shot.TargetAt == null
                    ? nameof(AfterSingleShot) : nameof(AfterIndexedShot)));
            shotAlertsEnabled = true;
            Plugin.Log.LogInfo($"EnemyAI: NPC shot alerts installed on {shots.Count} weapon actions.");
        }

        private static void AfterSingleShot(object __instance) => AfterShot(__instance, null);
        private static void AfterIndexedShot(object __instance, int __0) => AfterShot(__instance, new object[] { __0 });

        private static void AfterShot(object action, object[] index)
        {
            if (!shotAlertsEnabled) return;
            try
            {
                var shot = shots[action.GetType()];
                var shooter = shot.Shooter.GetValue(action);
                if (shooter == null || asAI.Invoke(shooter, null) is not Il2CppObjectBase attacker) return;
                var target = shot.Target.GetValue(action);
                if (index != null) target = shot.TargetAt.GetValue(target, index);
                if (target == null || asAI.Invoke(target, null) is not Il2CppObjectBase victim
                    || attacker.Pointer == victim.Pointer) return;
                var result = shot.Result.GetValue(action);
                if (index != null) result = shot.ResultAt.GetValue(result, index);
                if (!(bool)attackHit.GetValue(result)) return;
                var weapon = shot.Weapon == null ? activeWeapon.GetValue(attacker) : shot.Weapon.GetValue(action);
                if (weapon == null || Call(isMelee, weapon)) return;
                var health = unitHealth.GetValue(victim);
                if (health == null || (bool)isDead.GetValue(health)) return;

                // Let the normal alarm writer handle sleep, sharing and persistence.
                // The player-only event would also report a merc and a location.
                var before = shotAlarm.GetValue(victim);
                if (Convert.ToInt64(before) < aggro && (bool)raiseAlarm.Invoke(victim, new object[] { aggro }))
                    WriteTurnLog(victim, $"Hit by another NPC. Alarm {before} -> {shotAlarm.GetValue(victim)}.");
            }
            catch (Exception e)
            {
                shotAlertsEnabled = false;
                Plugin.Log.LogError("EnemyAI: NPC shot alerts disabled after an error. " + e);
            }
        }
    }
}
