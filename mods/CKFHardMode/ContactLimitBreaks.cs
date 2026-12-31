using System;
using HarmonyLib;
using RPG.Core;
using RPG.Database;
using Contacts = Il2CppSystem.Collections.Generic.List<RPG.Database.Models.GameContactModel>;

namespace CKFHardMode;

internal static class ContactLimitBreaks
{
    [ThreadStatic] private static IManager active;
    private static bool reportedFilter, reportedFailure;

    internal static void Init(Harmony harmony)
    {
        var process = AccessTools.Method(typeof(ContactDataManager),
            nameof(ContactDataManager.ProcessContactLimitBreaks), new[] { typeof(IManager) })
            ?? throw new MissingMethodException(nameof(ContactDataManager.ProcessContactLimitBreaks));
        var read = AccessTools.Method(typeof(GameDb),
            nameof(GameDb.ReadGameContactsWithLimitBreak), Type.EmptyTypes)
            ?? throw new MissingMethodException(nameof(GameDb.ReadGameContactsWithLimitBreak));
        if (read.ReturnType != typeof(Contacts))
            throw new InvalidOperationException("Unexpected contact candidate list type.");

        harmony.Patch(process, prefix: new HarmonyMethod(typeof(ContactLimitBreaks), nameof(Begin)),
            finalizer: new HarmonyMethod(typeof(ContactLimitBreaks), nameof(End)));
        harmony.Patch(read, postfix: new HarmonyMethod(typeof(ContactLimitBreaks), nameof(Filter)));
        Plugin.Log.LogInfo("ContactLimitBreaks: readiness filter installed for normal contact selection.");
    }

    // Restrict the reader patch to the normal selection call. Restore the previous
    // manager even for nested calls or an exception in the game's processor.
    private static void Begin(IManager __0, out IManager __state)
    {
        __state = active;
        active = __0;
    }

    private static void End(IManager __state) => active = __state;

    // [measured] GameAssembly build 27737424, ProcessContactLimitBreaks:
    // RemoveAll (RVA A7F92D) discards lower tiers before IsMutationReady (A7FA73).
    // Supply a ready list before that ranking. Leave the count, forced reader,
    // sorting, meter choice and offer processing to the game.
    private static void Filter(ref Contacts __result)
    {
        var manager = active;
        if (manager == null || __result == null) return;
        try
        {
            int count = __result.Count;
            if (count < 2) return;
            long turn = manager.GameData.GameTurn;
            var ready = new Contacts();
            for (int i = 0; i < count; ++i)
            {
                var row = __result[i];
                // Use the same live contact the processor checks after sorting.
                var contact = manager.ReadContactById(row.Id);
                if (contact == null || contact.Id != row.Id)
                    throw new InvalidOperationException($"Cannot resolve contact {row.Id}.");
                if (contact.IsMutationReady(turn)) ready.Add(row);
            }

            int kept = ready.Count;
            if (kept == count) return;
            if (!reportedFilter)
            {
                Plugin.Log.LogInfo($"ContactLimitBreaks: turn {turn}, kept {kept} of {count} contacts before ranking.");
                reportedFilter = true;
            }
            __result = ready;
        }
        catch (Exception error)
        {
            // Only replace the result after every row has been checked.
            if (reportedFailure) return;
            reportedFailure = true;
            Plugin.Log.LogWarning($"ContactLimitBreaks: keeping the original list after a readiness check failed. {error}");
        }
    }
}
