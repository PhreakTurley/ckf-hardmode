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
        // Only weapon impacts count. Check the intended defender after the
        // game handles damage and its own reaction, including on a miss.
        private sealed class WeaponAction
        {
            internal readonly MethodInfo Impact;
            internal readonly PropertyInfo Shooter, Target, TargetAt;

            internal WeaponAction(string name, bool indexed = false, bool reaction = false)
            {
                var type = RequireType("RPG.Core.Actions." + name);
                Impact = RequireMethod(type, "AttackImpact", indexed ? new[] { typeof(int) } : Type.EmptyTypes);
                if (Impact.IsStatic || Impact.ReturnType != typeof(void))
                    throw new InvalidOperationException("Unexpected AttackImpact signature on " + name);
                Shooter = RequireProperty(type, "ActingEntity");
                Target = RequireProperty(type, indexed ? "TargetCombatEntities" :
                    reaction ? "defender" : "TargetCombatEntity");
                if (indexed) TargetAt = RequireProperty(Target.PropertyType, "Item", typeof(int));
                if (Shooter.PropertyType != RequireType("RPG.Core.ICombatEntity")
                    || (TargetAt ?? Target).PropertyType != Shooter.PropertyType)
                    throw new InvalidOperationException("Unexpected weapon action fields on " + name);
            }
        }

        private static readonly Dictionary<Type, WeaponAction> attacks = new();
        private static PropertyInfo unitHealth, isDead, attackAlarm;
        private static MethodInfo asAI, raiseAlarm;
        private static long aggro;
        private static bool attackAlertsEnabled;

        private static void InitAttackAlerts(Harmony harmony, Type ai)
        {
            asAI = typeof(Il2CppObjectBase).GetMethods().Single(m => m.Name == "TryCast"
                && m.IsGenericMethodDefinition && m.GetParameters().Length == 0).MakeGenericMethod(ai);
            unitHealth = RequireProperty(ai, "UnitHealth");
            isDead = RequireProperty(unitHealth.PropertyType, "IsDead");
            attackAlarm = RequireProperty(ai, "UnitAlarmLevel");
            aggro = Convert.ToInt64(Enum.Parse(attackAlarm.PropertyType, "Aggro"));
            raiseAlarm = RequireMethod(ai, "IncreaseAlarmLevel", typeof(long));
            if (isDead.PropertyType != typeof(bool) || raiseAlarm.ReturnType != typeof(bool))
                throw new InvalidOperationException("Unexpected NPC attack alert signature.");

            var seen = new HashSet<IntPtr>();
            foreach (var attack in new[] {
                new WeaponAction("Fighter"), new WeaponAction("MultiTargetFighter", indexed: true),
                new WeaponAction("MovingFighter", indexed: true), new WeaponAction("OverwatchMonitor", reaction: true),
                new WeaponAction("CounterShotAttack", reaction: true) })
            {
                var type = attack.Impact.DeclaringType;
                var field = type.GetFields(AccessTools.all).Single(f => f.FieldType == typeof(IntPtr)
                    && f.Name.StartsWith("NativeMethodInfoPtr_AttackImpact_", StringComparison.Ordinal));
                var address = (IntPtr)field.GetValue(null);
                if (address != IntPtr.Zero && !seen.Add(address))
                    throw new InvalidOperationException("Duplicate AttackImpact proxy on " + type.Name);
                attacks.Add(type, attack);
            }
            foreach (var attack in attacks.Values)
                harmony.Patch(attack.Impact, postfix: Hook(attack.TargetAt == null
                    ? nameof(AfterSingleAttack) : nameof(AfterIndexedAttack)));
            attackAlertsEnabled = true;
            Plugin.Log.LogInfo($"EnemyAI: NPC attack alerts installed on {attacks.Count} weapon actions.");
        }

        private static void AfterSingleAttack(object __instance) => AfterAttack(__instance, null);
        private static void AfterIndexedAttack(object __instance, int __0) => AfterAttack(__instance, new object[] { __0 });

        private static void AfterAttack(object action, object[] index)
        {
            if (!attackAlertsEnabled) return;
            try
            {
                var attack = attacks[action.GetType()];
                var shooter = attack.Shooter.GetValue(action);
                if (shooter == null || asAI.Invoke(shooter, null) is not Il2CppObjectBase attacker) return;
                var target = attack.Target.GetValue(action);
                if (index != null) target = attack.TargetAt.GetValue(target, index);
                if (target == null || asAI.Invoke(target, null) is not Il2CppObjectBase victim
                    || attacker.Pointer == victim.Pointer) return;
                var health = unitHealth.GetValue(victim);
                if (health == null || (bool)isDead.GetValue(health)) return;

                // Let the normal alarm writer handle sleep, sharing and persistence.
                // The player-only event would also report a merc and a location.
                var before = attackAlarm.GetValue(victim);
                if (Convert.ToInt64(before) < aggro && (bool)raiseAlarm.Invoke(victim, new object[] { aggro }))
                    WriteTurnLog(victim, $"Attacked by another NPC. Alarm {before} -> {attackAlarm.GetValue(victim)}.");
            }
            catch (Exception e)
            {
                attackAlertsEnabled = false;
                Plugin.Log.LogError("EnemyAI: NPC attack alerts disabled after an error. " + e);
            }
        }
    }
}
