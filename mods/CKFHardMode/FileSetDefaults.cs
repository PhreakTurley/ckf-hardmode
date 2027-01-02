using System;
using System.Collections.Generic;
using HarmonyLib;
using RPG.Core;
using RPG.Database.Models;
using File = RPG.Database.Models.GameFileDownloadModel;
using Set = RPG.Database.Models.MatrixFileSetModel;
using Sets = Il2CppSystem.Collections.Generic.List<RPG.Database.Models.MatrixFileSetModel>;

namespace CKFHardMode;

// [measured] Build 27790130, WriteMatrixFileSet (0x1805F2733–275A) samples
// rarity and uses AvgPowerLevel (integer division at 0x180EE7A28). The player
// wants rarity first, then level, then the smallest discarded remainder.
internal static class FileSetDefaults
{
    // Keep only the highest rarity for each ingredient. Any useful choice
    // loses at most (slot count - 1) levels relative to the best possible sum.
    internal static File[] Choose(List<File>[] choices)
    {
        int n = choices.Length;
        if (n < 1 || n > 5) return null;
        var plans = new File[n][];
        plans[0] = new File[n];
        long total = 0;
        for (int slot = 0; slot < n; slot++)
        {
            var files = choices[slot];
            if (files == null || files.Count == 0) return null;
            long rarity = long.MinValue, power = 0;
            foreach (var file in files)
                if (file.Rarity > rarity || (file.Rarity == rarity && file.PowerLevel > power))
                {
                    rarity = file.Rarity;
                    power = file.PowerLevel;
                }
            total = checked(total + power);
            var next = new File[n][];
            foreach (var file in files)
            {
                if (file.Rarity != rarity) continue;
                long loss = power - file.PowerLevel;
                if (loss >= n) continue;
                for (int prior = 0; prior + loss < n; ++prior)
                {
                    int index = prior + (int)loss;
                    if (plans[prior] == null || next[index] != null) continue;
                    next[index] = (File[])plans[prior].Clone();
                    next[index][slot] = file;
                }
            }
            plans = next;
        }
        for (int loss = (int)(total % n); loss >= 0; --loss)
            if (plans[loss] != null) return plans[loss];
        return null;
    }

    // One session only. Keep IDs, never a previous inventory's file objects,
    // across menu opens. A successful mint starts a new copy of that set.
    private static readonly Dictionary<long, long[]> manual = new();
    private static readonly Dictionary<long, (Set Model, File[] Files)> active = new();
    private static IntPtr database;
    private static string gameId;
    private static bool applying, enabled;
    private static View_InventoryFileSets loading;
    private static bool afterMint;

    internal static void Init(Harmony harmony)
    {
        HarmonyMethod Hook(string name) => new(typeof(FileSetDefaults), name);
        // [measured] ShowFileSetsInventory reads the list at 0x180DE0286.
        // OnMintItemClicked calls RefreshItemsData after WriteMatrixFileSet
        // (0x180DDEF3F, 0x180DDF040). Neither sort nor filter starts a plan.
        foreach (var name in new[] { "ShowFileSetsInventory", "RefreshItemsData" })
            harmony.Patch(AccessTools.DeclaredMethod(typeof(View_InventoryFileSets), name, Type.EmptyTypes),
                prefix: Hook(name == "RefreshItemsData" ? nameof(BeginRefill) : nameof(BeginOpen)),
                finalizer: Hook(nameof(EndLoad)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(FileSetDataManager), "ReadMatrixFileSets",
            new[] { typeof(IManager) }), postfix: Hook(nameof(OnList)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(FileSetDataManager), "ReadMatrixFileSet",
            new[] { typeof(IManager), typeof(Set) }), postfix: Hook(nameof(OnDetail)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(Set), "ReplaceFileInFileSet",
            new[] { typeof(int), typeof(File) }), postfix: Hook(nameof(OnReplace)));
        enabled = true;
        Plugin.Log.LogInfo("FileSetDefaults installed for Cold Storage.");
    }

    private static void BeginOpen(View_InventoryFileSets __instance)
    {
        loading = __instance;
        afterMint = false;
        active.Clear();
    }

    private static void BeginRefill(View_InventoryFileSets __instance)
    {
        BeginOpen(__instance);
        afterMint = true;
    }

    private static void EndLoad() => loading = null;

    private static bool Mintable(Set set, long limit)
    {
        // [measured] OnMintItemClicked checks completion and safehouse limit
        // at 0x180DDEEAE and 0x180DDEEE8–EF11. The dictionary is one-based.
        return set != null && set.FileSetComplete && set.MatrixFileRequiredCount > 0
            && set.MatrixFileRequiredCount <= 5 && set.MatrixFileRequiredCount <= limit
            && set.MatrixFileFoundCount == set.MatrixFileRequiredCount
            && set.SetFilesDict?.Count == set.MatrixFileRequiredCount
            && set.SetFiles?.Count == set.MatrixFileRequiredCount;
    }

    private static void OnList(Sets __result)
    {
        if (!enabled || loading == null || __result == null) return;
        var view = loading;
        loading = null;
        try
        {
            var manager = SaveManager.In;
            var db = manager.Dac.GameDBI;
            var limit = manager.GameSafehouse.GetMaximumFilesetSize;
            if (database != db.Pointer || gameId != db.GameId)
            {
                manual.Clear();
                database = db.Pointer;
                gameId = db.GameId;
            }
            if (afterMint && view.selectedItemModel?.Item is Set minted)
                manual.Remove(minted.MatrixFileSetId);

            // One read for the whole tab. The replacement picker uses the same
            // join by MatrixFileId (GameDb 0x180BA55C4, 0x180BA5C01).
            var inventory = db.ReadGameFileDownloadsWithData();
            var groups = new Dictionary<long, List<File>>();
            for (int i = 0; i < inventory.Count; i++)
            {
                var file = inventory[i];
                if (file == null || file.Id <= 0 || file.PowerLevel < 0) continue;
                if (!groups.TryGetValue(file.MatrixFileId, out var group))
                    groups.Add(file.MatrixFileId, group = new List<File>());
                group.Add(file);
            }
            int eligible = 0;
            for (int i = 0; i < __result.Count; i++)
            {
                var set = __result[i];
                if (!Mintable(set, limit)) continue;
                eligible++;
                var plan = Plan(set, groups);
                if (plan == null) continue;
                Apply(set, plan);
                active[set.MatrixFileSetId] = (set, plan);
            }
            Plugin.Log.LogInfo($"FileSetDefaults: {(afterMint ? "refill" : "open")}, ready {active.Count}/{eligible} mintable sets.");
        }
        catch (Exception e) { Disable(e); }
    }

    private static File[] Plan(Set set, Dictionary<long, List<File>> groups)
    {
        var choices = new List<File>[(int)set.MatrixFileRequiredCount];
        var seen = new HashSet<long>();
        manual.TryGetValue(set.MatrixFileSetId, out var saved);
        var pinned = new File[choices.Length];
        for (int i = 0; i < choices.Length; ++i)
        {
            if (!set.SetFilesDict.ContainsKey(i + 1)) return null;
            var current = set.SetFilesDict[i + 1];
            if (current == null || !seen.Add(current.MatrixFileId)
                || !groups.TryGetValue(current.MatrixFileId, out var files)) return null;
            choices[i] = files;
            if (saved != null && saved.Length == choices.Length)
                pinned[i] = files.Find(f => f.Id == saved[i]);
        }
        if (saved == null) return Choose(choices);
        // A player edited this set. Keep every still-owned selection, falling
        // back to the game's current ingredient only for a missing copy.
        for (int i = 0; i < pinned.Length; i++) pinned[i] ??= set.SetFilesDict[i + 1];
        return pinned;
    }

    // [measured] Opening the detail pane re-reads the same model (0x1807E39E3)
    // and clears its files (0x1805F1B21). Restore the cached selection only.
    private static void OnDetail(Set __1)
    {
        if (!enabled || active.Count == 0 || __1 == null) return;
        try
        {
            if (active.TryGetValue(__1.MatrixFileSetId, out var plan)
                && plan.Model.Pointer == __1.Pointer && Mintable(__1, SaveManager.In.GameSafehouse.GetMaximumFilesetSize))
                Apply(__1, plan.Files);
        }
        catch (Exception e) { Disable(e); }
    }

    private static void Apply(Set set, File[] files)
    {
        if (set.MatrixFileRequiredCount != files.Length) return;
        for (int i = 0; i < files.Length; i++)
            if (!set.SetFilesDict.ContainsKey(i + 1) ||
                set.SetFilesDict[i + 1].MatrixFileId != files[i].MatrixFileId) return;
        applying = true;
        try
        {
            for (int i = 0; i < files.Length; i++)
                if (set.SetFilesDict[i + 1].Id != files[i].Id)
                    set.ReplaceFileInFileSet(i + 1, files[i]);
        }
        finally { applying = false; }
    }

    private static void OnReplace(Set __instance)
    {
        if (!enabled || applying) return;
        try
        {
            var set = __instance;
            if (!active.TryGetValue(set.MatrixFileSetId, out var plan) || plan.Model.Pointer != set.Pointer) return;
            var files = new File[plan.Files.Length];
            var ids = new long[files.Length];
            for (int i = 0; i < files.Length; ++i)
            {
                files[i] = set.SetFilesDict[i + 1];
                ids[i] = files[i].Id;
            }
            manual[set.MatrixFileSetId] = ids;
            active[set.MatrixFileSetId] = (set, files);
        }
        catch (Exception e) { Disable(e); }
    }

    private static void Disable(Exception e)
    {
        enabled = false;
        active.Clear();
        Plugin.Log.LogError("FileSetDefaults disabled after an error. " + e);
    }
}
