using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using HarmonyLib;

namespace CKFHardMode
{
    internal static class PlayerCoordination
    {
        internal const string LocaleResource = "CKFHardMode.PlayerCoordination.en-US.json";

        internal sealed record Upgrade(int Tokens, int Leverages);
        internal sealed record Rule(string Template, int Leverages, Dictionary<string, Upgrade> Upgrades)
        {
            internal string Describe(Func<string, bool> hasEffect)
            {
                int tokens = 1;
                int leverages = Leverages;
                foreach (var (effect, upgrade) in Upgrades)
                {
                    if (!hasEffect(effect)) continue;
                    tokens += upgrade.Tokens;
                    leverages += upgrade.Leverages;
                }
                return string.Format(CultureInfo.InvariantCulture, Template,
                    tokens == 1 ? "1 Room Token" : tokens.ToString(CultureInfo.InvariantCulture) + " Room Tokens",
                    leverages);
            }
        }

        private static (long Id, string Base, Rule Rule)[] descriptions;
        private static PropertyInfo talentId, faceEffect;
        private static MethodInfo hasSpecialCode;
        private static Dictionary<string, object> codes;
        private static bool reportedFailure;

        internal static IReadOnlyDictionary<long, Rule> ReadRules()
        {
            using var resource = typeof(PlayerCoordination).Assembly.GetManifestResourceStream(LocaleResource)
                ?? throw new InvalidOperationException("Missing Player Balance Coordination locale");
            return JsonSerializer.Deserialize<Dictionary<long, Rule>>(resource)
                ?? throw new InvalidOperationException("Empty Player Balance Coordination locale");
        }

        internal static void Init(Harmony harmony)
        {
            var talent = AccessTools.TypeByName("RPG.Database.Models.TalentModel")
                ?? throw new TypeLoadException("RPG.Database.Models.TalentModel");
            talentId = StunClub.RequireProperty(talent, "TalentId", typeof(long));
            faceEffect = talent.GetProperty("FaceEffectData")
                ?? throw new MissingMemberException(talent.FullName, "FaceEffectData");
            var effect = faceEffect.PropertyType;
            hasSpecialCode = AccessTools.Method(effect, "HasSpecialCode")
                ?? throw new MissingMethodException(effect.FullName, "HasSpecialCode");
            var codeType = hasSpecialCode.GetParameters().Single().ParameterType;
            var owner = AccessTools.TypeByName("RPG.Core.ICombatEntity")
                ?? throw new TypeLoadException("RPG.Core.ICombatEntity");
            var node = AccessTools.TypeByName("RPG.Database.Models.JobNodeModel")
                ?? throw new TypeLoadException("RPG.Database.Models.JobNodeModel");
            var target = AccessTools.Method(talent, "DescribeInternal", new[] { effect, effect, owner, effect, node })
                ?? throw new MissingMethodException(talent.FullName, "DescribeInternal");
            var rules = ReadRules();
            codes = rules.Values.SelectMany(rule => rule.Upgrades.Keys).Distinct()
                .ToDictionary(code => code, code => Enum.Parse(codeType, code));
            descriptions = rules.Select(pair => (pair.Key, pair.Value.Describe(_ => false), pair.Value)).ToArray();
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(PlayerCoordination), nameof(AfterDescribe)));
            Plugin.Log.LogInfo("Player Balance: Coordination tooltip totals hook ready.");
        }

        private static void AfterDescribe(object __instance, ref string __result)
        {
            if (__result == null || __instance == null) return;
            foreach (var (id, baseline, rule) in descriptions)
            {
                // This exact prefix is supplied by the Player Balance locale.
                if (!__result.StartsWith(baseline, StringComparison.Ordinal)) continue;
                try
                {
                    if ((long)talentId.GetValue(__instance) != id) return;
                    var effects = faceEffect.GetValue(__instance);
                    if (effects == null) return;
                    var opening = rule.Describe(code => (bool)hasSpecialCode.Invoke(effects, new[] { codes[code] }));
                    __result = opening + __result.Substring(baseline.Length);
                }
                catch (Exception error)
                {
                    if (!reportedFailure)
                    {
                        reportedFailure = true;
                        Plugin.Log.LogWarning("Player Balance: could not format Coordination totals: " + error.Message);
                    }
                }
                return;
            }
        }
    }
}
