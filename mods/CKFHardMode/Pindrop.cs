extern alias GameUnity;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Random = GameUnity::UnityEngine.Random;

namespace CKFHardMode
{
    internal static class Pindrop
    {
        // [measured] Official/data.db, MatrixNodeTypeModel. Only class 3 is
        // excluded by the shipped RelocateHacker(true) branch in GameAssembly.dll.
        private const long AccessNodeClass = 3;
        private const long PindropTalentType = 19011;
        private const long PindropFilterEffect = 19007;
        private const long Terminal = 1;
        private const long NetworkEndpoint = 2;
        private const long Ids = 14;
        private const long TracingIds = 15;
        private const string Rerouted = "Matrix.Host.ConnectionRerouted";
        private const string NoDestination = "Matrix.Host.RelocateFailed";

        private static PropertyInfo hostNodes, connectedNode, values, current, nodeId,
            nodeType, typeId, nodeClass, nodeName, i18nInstance, talentType, effectId, descriptionTalentType;
        private static MethodInfo enumerate, moveNext, dispose, relocateTo, translate, getLocale;
        private static object filterCode;
        private static bool active, warnedSelection, warnedTooltip;
        [ThreadStatic] private static bool usingPindrop;
        [ThreadStatic] private static bool describingPindrop;

        internal static void Init(Harmony harmony)
        {
            var game = Assembly.Load("CoreRPG_v1");
            var view = game.GetType("RPG.UI.Matrix.View_MatrixPlayer", throwOnError: true);
            var node = game.GetType("RPG.Database.Models.GameMatrixNodeModel", throwOnError: true);
            var effect = game.GetType("RPG.Database.Models.MatrixEffectModel", throwOnError: true);
            var code = game.GetType("RPG.Core.Constants+EffectSpecialCode", throwOnError: true);
            var talent = game.GetType("RPG.Database.Models.GameCharacterTalentModel", throwOnError: true);
            var talentData = game.GetType("RPG.Database.Models.TalentModel", throwOnError: true);
            var owner = game.GetType("RPG.Core.ICombatEntity", throwOnError: true);
            var jobNode = game.GetType("RPG.Database.Models.JobNodeModel", throwOnError: true);
            filterCode = Enum.Parse(code, "MatrixTeleportNoAccessNodes");

            var clickTalent = RequireMethod(view, "OnClickTalent", typeof(void), talent);
            var relocate = RequireMethod(view, "RelocateHacker", typeof(string), typeof(bool));
            relocateTo = RequireMethod(view, "RelocateHackerToMatrixNode", typeof(string), node, typeof(string));
            var describe = RequireMethod(effect, "DescribeSpecialCodeWithMod", typeof(string), code, effect, effect, effect);
            var describeTalent = RequireMethod(talentData, "DescribeMatrixInternal", typeof(string), effect, owner, effect, jobNode);
            hostNodes = RequireProperty(view, "HostNodesDictionary");
            connectedNode = RequireProperty(view, "ConnectedNode", node);
            values = RequireProperty(hostNodes.PropertyType, "Values");
            enumerate = AccessTools.Method(values.PropertyType, "GetEnumerator", Type.EmptyTypes)
                ?? throw new MissingMethodException(values.PropertyType.FullName, "GetEnumerator");
            var iterator = enumerate.ReturnType;
            moveNext = RequireMethod(iterator, "MoveNext", typeof(bool));
            dispose = RequireMethod(iterator, "Dispose", typeof(void));
            current = RequireProperty(iterator, "Current", node);
            nodeId = RequireProperty(node, "Id", typeof(long));
            nodeType = RequireProperty(node, "NodeType");
            typeId = RequireProperty(nodeType.PropertyType, "NodeTypeId", typeof(long));
            nodeClass = RequireProperty(nodeType.PropertyType, "NodeClass", typeof(long));
            nodeName = RequireProperty(nodeType.PropertyType, "NodeTypeName", typeof(string));
            talentType = RequireProperty(talent, "TalentTypeId", typeof(long));
            descriptionTalentType = RequireProperty(talentData, "TalentTypeId", typeof(long));
            effectId = RequireProperty(effect, "MatrixEffectId", typeof(long));

            var i18n = game.GetType("RPG.Core.I18n", throwOnError: true);
            i18nInstance = RequireProperty(i18n, "Instance", i18n);
            translate = RequireMethod(i18n, "__", typeof(string), typeof(string),
                typeof(Il2CppReferenceArray<Il2CppSystem.Object>));
            getLocale = RequireMethod(i18n, "GetLocale", typeof(string));

            CheckNativePointers(clickTalent, relocate, relocateTo, describe, describeTalent);
            harmony.Patch(clickTalent, prefix: new HarmonyMethod(typeof(Pindrop), nameof(BeginTalent)),
                finalizer: new HarmonyMethod(typeof(Pindrop), nameof(EndTalent)));
            harmony.Patch(relocate, prefix: new HarmonyMethod(typeof(Pindrop), nameof(SelectDestination)));
            harmony.Patch(describeTalent, prefix: new HarmonyMethod(typeof(Pindrop), nameof(BeginDescription)),
                finalizer: new HarmonyMethod(typeof(Pindrop), nameof(EndDescription)));
            harmony.Patch(describe, postfix: new HarmonyMethod(typeof(Pindrop), nameof(DescribeFilter)));
            active = true;
            Plugin.Log.LogInfo("Pindrop: destination filter and tooltip hooks installed.");
        }

        private static void BeginTalent(object __0, out bool __state)
        {
            __state = usingPindrop;
            usingPindrop = false;
            if (!active || __0 == null) return;
            try { usingPindrop = (long)talentType.GetValue(__0) == PindropTalentType; }
            catch (Exception error) { WarnSelection(error); }
        }

        private static void EndTalent(bool __state) => usingPindrop = __state;

        private static bool SelectDestination(object __instance, bool __0, ref string __result)
        {
            // [measured] OnClickTalent passes true only with code 86 in the
            // talent/training effects. IC and host escalation callers pass false.
            if (!usingPindrop || !__0) return true;

            object destination;
            string message;
            try
            {
                var connected = connectedNode.GetValue(__instance);
                long source = (long)nodeId.GetValue(connected);
                var candidates = new List<(object Node, object Type)>();
                bool skippedLogin = false;
                var host = hostNodes.GetValue(__instance);
                var iterator = enumerate.Invoke(values.GetValue(host), null);
                try
                {
                    while ((bool)moveNext.Invoke(iterator, null))
                    {
                        var node = current.GetValue(iterator);
                        if ((long)nodeId.GetValue(node) == source) continue;
                        var type = nodeType.GetValue(node);
                        if ((long)nodeClass.GetValue(type) == AccessNodeClass) continue;
                        long id = (long)typeId.GetValue(type);
                        if (id == Terminal || id == NetworkEndpoint)
                        {
                            skippedLogin = true;
                            continue;
                        }
                        candidates.Add((node, type));
                    }
                }
                finally { dispose.Invoke(iterator, null); }

                if (!skippedLogin) return true;
                if (candidates.Count == 0)
                {
                    __result = Text(NoDestination, (string)nodeName.GetValue(nodeType.GetValue(connected)));
                    return false;
                }

                // The stock RandomElement implementation draws from this same RNG
                // and consumes no draw for a single candidate.
                int index = candidates.Count == 1 ? 0 : Random.Range(0, candidates.Count);
                var selected = candidates[index];
                destination = selected.Node;
                message = Text(Rerouted, (string)nodeName.GetValue(selected.Type));
            }
            catch (Exception error)
            {
                WarnSelection(error);
                return true;
            }

            // Both stock relocation paths update the view and write the same log.
            // Once the game's executor starts, do not retry the move on failure.
            __result = (string)relocateTo.Invoke(__instance, new[] { destination, message });
            return false;
        }

        // DescribeMatrixInternal combines the base and training effects before the
        // shared special-code formatter sees them. The job tree also formats the
        // upgrade's original row directly through DescribeMatrixTalentTrigger.
        private static void BeginDescription(object __instance, out bool __state)
        {
            __state = describingPindrop;
            describingPindrop = false;
            if (!active) return;
            try { describingPindrop = (long)descriptionTalentType.GetValue(__instance) == PindropTalentType; }
            catch (Exception error) { WarnTooltip(error); }
        }

        private static void EndDescription(bool __state) => describingPindrop = __state;

        private static void DescribeFilter(object __instance, object __0, ref string __result)
        {
            if (!active || !Equals(__0, filterCode) || string.IsNullOrWhiteSpace(__result)) return;
            try
            {
                if (!describingPindrop && (long)effectId.GetValue(__instance) != PindropFilterEffect) return;
                if ((string)getLocale.Invoke(null, null) == "en-US")
                {
                    var names = new[] { Terminal, NetworkEndpoint, 3L, 11L, 13L, Ids, TracingIds, 19L, 20L };
                    __result = "relocation avoids " + string.Join(", ", names.Select(NodeText));
                    return;
                }

                // Keep the locale's existing sentence and name each omitted node
                // using the same translated label as on the map.
                var additions = new[] { Terminal, NetworkEndpoint, Ids, TracingIds };
                __result += " (+ " + string.Join(", ", additions.Select(NodeText)) + ")";
            }
            catch (Exception error) { WarnTooltip(error); }
        }

        private static string NodeText(long id) => Text($"MatrixNode.Name.{id}");

        private static void WarnSelection(Exception error)
        {
            if (warnedSelection) return;
            warnedSelection = true;
            Plugin.Log.LogWarning("Pindrop: destination check failed. " + error.GetBaseException().Message);
        }

        private static void WarnTooltip(Exception error)
        {
            if (warnedTooltip) return;
            warnedTooltip = true;
            Plugin.Log.LogWarning("Pindrop: could not describe the destination filter. " + error.GetBaseException().Message);
        }

        private static string Text(string key, params string[] args)
        {
            var nativeArgs = new Il2CppReferenceArray<Il2CppSystem.Object>(args.Length);
            for (int i = 0; i < args.Length; i++) nativeArgs[i] = args[i];
            var i18n = i18nInstance.GetValue(null) ?? throw new InvalidOperationException("Locale is unavailable.");
            return (string)translate.Invoke(i18n, new object[] { key, nativeArgs });
        }

        private static PropertyInfo RequireProperty(Type type, string name, Type result = null)
        {
            var property = AccessTools.Property(type, name);
            if (property == null || !property.CanRead || (result != null && property.PropertyType != result))
                throw new MissingMemberException(type.FullName, name);
            return property;
        }

        private static MethodInfo RequireMethod(Type type, string name, Type result, params Type[] parameters)
        {
            var method = AccessTools.Method(type, name, parameters);
            if (method == null || method.ReturnType != result)
                throw new MissingMethodException(type.FullName, name);
            return method;
        }

        private static void CheckNativePointers(params MethodInfo[] methods)
        {
            var seen = new HashSet<IntPtr>();
            foreach (var method in methods)
            {
                var pointer = method.DeclaringType.GetFields(AccessTools.all).SingleOrDefault(field =>
                    field.IsStatic && field.FieldType == typeof(IntPtr)
                    && field.Name.StartsWith("NativeMethodInfoPtr_" + method.Name + "_", StringComparison.Ordinal));
                if (pointer == null)
                    throw new MissingFieldException(method.DeclaringType.FullName, "Native pointer for " + method.Name);
                var address = (IntPtr)pointer.GetValue(null);
                if (address != IntPtr.Zero && !seen.Add(address))
                    throw new InvalidOperationException("Unexpected shared native target for " + method.Name);
            }
        }
    }
}
