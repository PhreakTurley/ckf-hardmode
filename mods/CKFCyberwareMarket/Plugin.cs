using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using RPG.Core;
using RPG.Database.Models;
using RPG.UI;
using RPG.UI.Widgets.ContentBlocks;
using Slot = RPG.Core.Constants.ImplantSlot;
using Items = Il2CppSystem.Collections.Generic.List<ICommerceItem>;
using Kind = CommerceItemType;

namespace CKFCyberwareMarket;

[BepInPlugin(Id, "CKF Cyberware Market", "0.1.0")]
public sealed partial class Plugin : BasePlugin
{
    private const string Id = "ckf.cyberwaremarket";
    private static ManualLogSource log;
    private static Bookmarks bookmarks;
    private static View_Inventory market;
    private static bool browsing;
    private static bool querying;
    private static bool queried;
    private static string campaign;
    private static readonly List<Slot> slots = new();
    private static readonly HashSet<string> warnings = new();

    private static void Warn(string operation, Exception e)
    {
        if (warnings.Add(operation)) log.LogWarning($"{operation}: {e}");
    }

    public override void Load()
    {
        log = Log;
        try { bookmarks = new Bookmarks(Path.Combine(Paths.ConfigPath, Id + ".bookmarks.json")); }
        catch (Exception e) { Warn("Local bookmarks disabled. Could not read the bookmark file", e); }

        var harmony = new Harmony(Id);
        void Hook<T>(string method, string before = null, string after = null, string cleanup = null)
        {
            HarmonyMethod Patch(string name) => name == null ? null : new HarmonyMethod(typeof(Plugin), name);
            harmony.Patch(AccessTools.Method(typeof(T), method)
                ?? throw new MissingMethodException(typeof(T).Name, method), Patch(before), Patch(after),
                finalizer: Patch(cleanup));
        }

        try
        {
            // Install the action guards before making the new category reachable.
            Hook<View_Inventory>(nameof(View_Inventory.CanBuy), nameof(BlockAction));
            Hook<View_Inventory>(nameof(View_Inventory.CanImplant), nameof(BlockAction));
            Hook<View_Inventory>(nameof(View_Inventory.OnBuyItemClicked), nameof(AllowTransaction));
            Hook<View_Inventory>(nameof(View_Inventory.OnImplantClicked), nameof(AllowTransaction));
            Hook<View_Inventory>(nameof(View_Inventory.CanSetBookmark), nameof(CanBookmark));
            Hook<View_Inventory>(nameof(View_Inventory.OnBookmarkItemClicked), nameof(CycleBookmark));
            Hook<View_Inventory>(nameof(View_Inventory.RefreshActionButtons), after: nameof(RefreshActions));
            Hook<View_Inventory>(nameof(View_Inventory.ShowMarket), nameof(SelectCategory), cleanup: nameof(EndQuery));
            Hook<View_Inventory>(nameof(View_Inventory.RefreshMarketItemsData), nameof(BeginQuery), cleanup: nameof(EndQuery));
            harmony.Patch(AccessTools.Method(typeof(MarketInventoryDataManager), nameof(MarketInventoryDataManager.GetMarketItems)),
                postfix: new HarmonyMethod(typeof(Plugin), nameof(CollectOffers)));
            Hook<UI.Safehouse2.Roster.InventoryFilters.BaseFilter>(
                nameof(UI.Safehouse2.Roster.InventoryFilters.BaseFilter.IsAllowShowBookmarkFilter), nameof(UseLocalBookmarks));
            Hook<View_InventoryFilter>(nameof(View_InventoryFilter.CreateMarketFilterForType), after: nameof(BuildFilters));
            Hook<View_InventoryFilter>(nameof(View_InventoryFilter.PassFilter), after: nameof(FilterOffer));
            Hook<View_InventoryFilter>(nameof(View_InventoryFilter.CollectQuickFilterEntries), after: nameof(QuickFilters));
            Hook<STEInventoryItemView>(nameof(STEInventoryItemView.UpdateItemInfo), after: nameof(PaintRow));
            Hook<STEInventoryItemView>(nameof(STEInventoryItemView.UpdateBookmark), after: nameof(PaintBookmark));
            Hook<STEItemInventoryDescriptionView>(nameof(STEItemInventoryDescriptionView.ShowItemDescription), after: nameof(PaintDetails));
            Hook<Screen_SuperMarket>(nameof(Screen_SuperMarket.OnEnable), nameof(Open));
            Hook<Screen_SuperMarket>(nameof(Screen_SuperMarket.OnDisable), nameof(Close));
            Hook<View_MarketCategoryMenu>(nameof(View_MarketCategoryMenu.Awake), nameof(PrepareMenu));
            Hook<Screen_SuperMarket>(nameof(Screen_SuperMarket.Awake), nameof(PrepareScreen));
            Log.LogInfo("Cyberware Market hooks installed.");
        }
        catch (Exception e)
        {
            harmony.UnpatchSelf();
            Log.LogError($"Cyberware Market disabled: {e}");
        }
    }

    // The inventory and cold storage screens also have View_MarketCategoryMenu.
    // Either the screen or its child can receive Awake first.
    private static void PrepareMenu(View_MarketCategoryMenu __instance)
    {
        try
        {
            var screen = __instance.GetComponentInParent<Screen_SuperMarket>(true);
            if (screen != null && screen.marketCategoryMenu?.Pointer == __instance.Pointer)
                AppendTab(__instance);
        }
        catch (Exception e) { Warn("Market menu initialization", e); }
    }

    private static void PrepareScreen(Screen_SuperMarket __instance)
    {
        try { AppendTab(__instance.marketCategoryMenu); }
        catch (Exception e) { Warn("Market screen initialization", e); }
    }

    private static void AppendTab(View_MarketCategoryMenu menu)
    {
        var existing = menu?.tabsInfo;
        if (existing == null) return;
        for (int i = 0; i < existing.Length; i++)
            if (existing[i]?.CommerceType == Kind.Cybernetic) return;

        var tabs = new Il2CppReferenceArray<MarketTabModel>(existing.Length + 1);
        for (int i = 0; i < existing.Length; i++) tabs[i] = existing[i];
        tabs[existing.Length] = new MarketTabModel
        {
            Name = "Headers.Cybernetics", CommerceType = Kind.Cybernetic,
            IconPath = SpritePath.DefaultImplantImage, ActiveCategory = true
        };
        menu.tabsInfo = tabs;
        log.LogInfo("Added Cybernetics to the Market category menu.");
    }

    private static void Open(Screen_SuperMarket __instance)
    {
        market = __instance.inventoryView;
        browsing = false;
        querying = false;
        filters = null;
        campaign = null;
        slots.Clear();
        try { campaign = GameManager.In?.GameData?.GameKey; }
        catch (Exception e) { Warn("Reading campaign key", e); }

        foreach (Slot slot in Enum.GetValues<Slot>())
        {
            try
            {
                if (!ImplantModel.IsHumanImplantSlotType((long)slot)) continue;
                slots.Add(slot);
                var path = SpritePath.GetImplantSlotPath(slot);
                var cache = CacheManager.In;
                if (!string.IsNullOrEmpty(path) && cache != null && !cache.CheckSpriteCache(path)
                    && !cache.IsSpriteLoadInProgress(path))
                    cache.LoadSprite(path, CacheManager.CacheTagType.Safehouse);
            }
            catch (Exception e) { Warn($"Preparing {slot} filter or icon", e); }
        }
    }

    private static void Close(Screen_SuperMarket __instance)
    {
        if (market?.Pointer != __instance.inventoryView?.Pointer) return;
        market = null;
        browsing = false;
        querying = false;
        filters = null;
        campaign = null;
    }

    private static void SelectCategory(View_Inventory __instance, Kind __0, out bool __state)
    {
        if (__instance.Pointer == market?.Pointer)
        {
            browsing = __0 == Kind.Cybernetic;
            filters = null;
        }
        BeginQuery(__instance, out __state);
    }

    // GetMarketItems is static and shared with the clinic. Limit augmentation
    // to the main Market view's own load or refresh, including nested refreshes.
    private static void BeginQuery(View_Inventory __instance, out bool __state)
    {
        __state = querying;
        querying = IsBrowser(__instance);
        if (querying && !__state) queried = false;
    }

    private static void EndQuery(bool __state)
    {
        if (querying && !__state && !queried)
            log.LogWarning("No unfiltered Cybernetics query observed during this Market refresh. Slot coverage unknown.");
        querying = __state;
    }

    private static bool IsBrowser(View_Inventory view) => browsing && view.Pointer == market?.Pointer;
    private static bool AllowTransaction(View_Inventory __instance) => !IsBrowser(__instance);

    private static bool BlockAction(View_Inventory __instance, ref bool __result)
    {
        if (!IsBrowser(__instance)) return true;
        __result = false;
        return false;
    }

    private static GameCharacterImplantModel Implant(ICommerceItem item) =>
        item?.CommerceItemType == Kind.Cybernetic ? item.TryCast<GameCharacterImplantModel>() : null;

    private static long DataId(GameCharacterImplantModel row) =>
        row.ImplantData?.ImplantTypeId ?? row.ImplantTypeId;

    private static long SlotId(GameCharacterImplantModel row) =>
        row.ImplantData?.ImplantSlot ?? row.ImplantSlot;

    // Keep the game's populated commerce rows, including its prices and sellers.
    // Query each slot too, since an unqualified request need not cover all slots.
    private static void CollectOffers(IManager __0, Kind __1, long __2, long __3, Items __result)
    {
        if (!querying || !browsing || __1 != Kind.Cybernetic || __2 != 0 || __result == null) return;
        queried = true;
        var seen = new HashSet<(long Implant, long Service, long Seller)>();
        int failures = 0;
        void Include(Items items, bool append)
        {
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var row = Implant(item);
                if (row == null) { failures++; continue; }
                var key = (DataId(row), row.CommerceItemServiceOptionId, row.ImplantData?.SoldByContactId ?? 0);
                if (seen.Add(key) && append) __result.Add(item);
            }
        }

        try
        {
            Include(__result, false);
            foreach (Slot slot in slots)
            {
                try
                {
                    var offers = MarketInventoryDataManager.GetMarketItems(__0, __1, (long)slot, __3);
                    if (offers == null) failures++;
                    else Include(offers, true);
                }
                catch (Exception e) { failures++; Warn($"Querying {slot}", e); }
            }
            log.LogInfo($"Cybernetics: {__result.Count} rows, {slots.Count} slot queries, {failures} unreadable results.");
        }
        catch (Exception e) { Warn("Incomplete Cybernetics offer list", e); }
    }

    private static bool MarketRow(STEInventoryItemView view)
    {
        if (!browsing) return false;
        try { return view.GetComponentInParent<View_Inventory>(true)?.Pointer == market?.Pointer; }
        catch (Exception e) { Warn("Identifying Market rows", e); return false; }
    }

    private static void PaintRow(STEInventoryItemView __instance)
    {
        if (!MarketRow(__instance)) return;
        PaintIcon(__instance.itemImage, __instance.InventoryItem?.Item);
        ShowBadge(__instance);
    }

    private static void PaintDetails(STEItemInventoryDescriptionView __instance, ICommerceItem __1)
    {
        if (browsing && __instance.Pointer == market?.itemInventoryDescriptionView?.Pointer)
            PaintIcon(__instance.itemImage, __1);
    }

    private static void PaintIcon(STEItemImage image, ICommerceItem item)
    {
        try
        {
            var row = Implant(item);
            if (row == null || image?.itemImage == null) return;
            string path = SpritePath.GetImplantSlotPath((Slot)SlotId(row));
            var cache = CacheManager.In;
            // Leave the stock chip untouched unless the replacement is ready.
            if (string.IsNullOrEmpty(path) || cache == null || !cache.CheckSpriteCache(path)) return;
            var sprite = cache.GetSprite(path);
            if (sprite != null) image.itemImage.sprite = sprite;
        }
        catch (Exception e) { Warn("Displaying implant slot icon", e); }
    }
}
