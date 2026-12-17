using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace CKFHardMode
{
    internal static class EnemyAlertPresentation
    {
        private const string LabelKey = "CKFHardMode.Monster.AlertLevel.OnGuard";
        private const string EnglishLabel = "On Guard";
        private static Type monsters;
        private static int alerted;
        private static PropertyInfo maleKeys, femaleKeys, translationData, asObject, dictionary, entry, value;
        private static MethodInfo containsKey;
        private static ConstructorInfo text;
        private static bool reportedError;

        internal static void Init(Harmony harmony, Type ai)
        {
            var game = ai.Assembly;
            var alarm = ai.GetNestedType("AiAlarmLevel", AccessTools.all)
                ?? throw new MissingMemberException(ai.FullName, "AiAlarmLevel");
            alerted = Convert.ToInt32(Enum.Parse(alarm, "Alerted"));
            monsters = game.GetType("RPG.Core.K+Z+Monsters", throwOnError: true);
            maleKeys = RequireProperty(monsters, "AlertLevelMale");
            femaleKeys = RequireProperty(monsters, "AlertLevelFemale");
            var i18n = game.GetType("RPG.Core.I18n", throwOnError: true);
            translationData = RequireProperty(i18n, "translationData");
            var node = translationData.PropertyType;
            asObject = RequireProperty(node, "AsObject");
            dictionary = RequireProperty(asObject.PropertyType, "m_Dict");
            entry = RequireProperty(node, "Item", typeof(string));
            value = RequireProperty(node, "Value");
            containsKey = AccessTools.Method(dictionary.PropertyType, "ContainsKey", new[] { typeof(string) })
                ?? throw new MissingMethodException(dictionary.PropertyType.FullName, "ContainsKey");
            var jsonData = node.Assembly.GetType("Lib.SimpleJSON.JSONData", throwOnError: true);
            text = jsonData.GetConstructor(new[] { typeof(string) })
                ?? throw new MissingMethodException(jsonData.FullName, ".ctor(string)");
            var initLocale = AccessTools.Method(i18n, "InitConfig", new[] { typeof(string) })
                ?? throw new MissingMethodException(i18n.FullName, "InitConfig(string)");

            harmony.Patch(initLocale, postfix: new HarmonyMethod(typeof(EnemyAlertPresentation), nameof(AfterLocaleLoaded)));
            Plugin.Log.LogInfo("EnemyAI: On Guard label hook installed. It applies when the locale loads.");
            AfterLocaleLoaded();
        }

        private static void AfterLocaleLoaded()
        {
            try
            {
                var root = translationData.GetValue(null);
                if (root == null) return;
                var map = dictionary.GetValue(asObject.GetValue(root));
                RuntimeHelpers.RunClassConstructor(monsters.TypeHandle);
                IL2CPP.il2cpp_runtime_class_init(Il2CppClassPointerStore.GetNativeClassPointer(monsters));
                var male = (Il2CppStringArray)maleKeys.GetValue(null);
                var female = (Il2CppStringArray)femaleKeys.GetValue(null);
                string oldMale = male[alerted], oldFemale = female[alerted];
                if ((oldMale != "Monster.AlertLevel.Suspicious.Male" && oldMale != LabelKey)
                    || (oldFemale != "Monster.AlertLevel.Suspicious.Female" && oldFemale != LabelKey))
                    throw new InvalidOperationException("The level 2 hover keys differ from the expected keys.");

                object[] key = { LabelKey };
                bool added = !(bool)containsKey.Invoke(map, key);
                if (added) entry.SetValue(root, text.Invoke(new object[] { EnglishLabel }), key);
                var label = (string)value.GetValue(entry.GetValue(root, key));
                if (string.IsNullOrWhiteSpace(label) || (added && label != EnglishLabel))
                    throw new InvalidOperationException("The On Guard localization key could not be read back.");

                // The hover formatter still chooses a special status before indexing these arrays.
                if (oldMale != LabelKey || oldFemale != LabelKey)
                {
                    try
                    {
                        male[alerted] = LabelKey;
                        female[alerted] = LabelKey;
                        if (male[alerted] != LabelKey || female[alerted] != LabelKey)
                            throw new InvalidOperationException("The level 2 hover keys could not be read back.");
                    }
                    catch
                    {
                        male[alerted] = oldMale;
                        female[alerted] = oldFemale;
                        throw;
                    }
                }

                if (added || oldMale != LabelKey || oldFemale != LabelKey)
                    Plugin.Log.LogInfo($"EnemyAI: both level {alerted} hover keys resolve to '{label}'.");
            }
            catch (Exception e)
            {
                if (reportedError) return;
                reportedError = true;
                Plugin.Log.LogError("EnemyAI: On Guard label setup failed. " + e);
            }
        }

        private static PropertyInfo RequireProperty(Type type, string name, params Type[] index)
            => type.GetProperty(name, AccessTools.all, null, null, index, null)
                ?? throw new MissingMemberException(type.FullName, name);
    }
}
