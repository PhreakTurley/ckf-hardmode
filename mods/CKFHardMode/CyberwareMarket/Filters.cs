using System;
using System.Collections.Generic;
using RPG.Core;
using RPG.Database.Models;
using RPG.UI.Widgets;
using RPG.UI.Widgets.ContentBlocks;
using RPG.UI.Widgets.Filters;
using UI.Safehouse2.Roster.Filters;
using UI.Safehouse2.Roster.InventoryFilters;
using Entries = Il2CppSystem.Collections.Generic.List<RPG.UI.Widgets.Filters.QuickFilterEntry>;

namespace CKFHardMode;

internal static partial class CyberwareMarket
{
    private sealed class FilterGroups
    {
        internal readonly STEFilter Panel;
        internal readonly IntPtr Owner;
        internal readonly Dictionary<long, int> SlotBoxes = new();
        internal readonly Dictionary<int, int> MarkBoxes = new();
        internal int SlotGroup, MarkGroup;

        internal FilterGroups(View_InventoryFilter owner, STEFilter panel)
        {
            Panel = panel;
            Owner = owner.Pointer;
        }
    }

    private static FilterGroups filters;
    private static readonly List<int> colors = new();
    private static bool HasBookmarks => bookmarks != null && !string.IsNullOrWhiteSpace(campaign);

    // Apply the local color predicate after the game's other filters.
    private static bool UseLocalBookmarks(BaseFilter __instance, ref bool __result)
    {
        if (!browsing || __instance.Filter?.Pointer != market?.filter?.Pointer
            || __instance.CommerceItemTypeFilter != CommerceItemType.Cybernetic) return true;
        __result = false;
        return false;
    }

    private static void BuildFilters(View_InventoryFilter __instance, STEFilter __1, CommerceItemType __2)
    {
        if (!browsing || __2 != CommerceItemType.Cybernetic || __1 == null || __1.Pointer != market?.filter?.Pointer) return;
        var state = new FilterGroups(__instance, __1);
        filters = state;
        try
        {
            state.SlotGroup = __1.AddFilterGroup(I18n.Instance.__("Cyber.Implants.InstallSlot"), true, true);
            foreach (var slot in slots)
            {
                string label = null;
                try { label = ImplantModel.GetImplantSlotTypeName((long)slot); }
                catch (Exception e) { Warn($"Reading {slot} label", e); }
                var box = UIFactory.CreateInputCheckbox(string.IsNullOrEmpty(label) ? slot.ToString() : label, null);
                box.SetIsOnWithoutNotify(true);
                state.SlotBoxes[(long)slot] = __1.AddCheckboxItemToGroup(state.SlotGroup, box);
            }
        }
        catch (Exception e) { Warn("Adding implant slot filters", e); }
        try
        {
            if (!HasBookmarks)
            {
                log.LogWarning("No campaign key or bookmark storage. Browsing without local bookmarks.");
                return;
            }

            // A direct jump into this category can precede the first quick bar.
            if (colors.Count == 0)
                for (int i = 1; i < Constants.BookmarkSettings.GetBookmarkLength(); i++) colors.Add(i);
            if (colors.Count == 0) colors.Add(1);
            state.MarkGroup = __1.AddFilterGroup(I18n.Instance.__("RosterCharactersFilter.Filter.Bookmarks"), true, true);
            foreach (int color in colors)
            {
                var box = UIFactory.CreateInputCheckbox("", null);
                BookmarkSubFilter.StyleBookmarkCheckbox(box, color);
                box.SetIsOnWithoutNotify(true);
                state.MarkBoxes[color] = __1.AddCheckboxItemToGroup(state.MarkGroup, box);
            }
            var unmarked = UIFactory.CreateInputCheckbox("Unmarked", null);
            unmarked.SetIsOnWithoutNotify(true);
            state.MarkBoxes[0] = __1.AddCheckboxItemToGroup(state.MarkGroup, unmarked);
            log.LogInfo($"Cybernetics filters: {state.SlotBoxes.Count} slots and {colors.Count} bookmark colors.");
        }
        catch (Exception e) { Warn("Adding bookmark filters", e); }
    }

    private static void QuickFilters(View_InventoryFilter __instance, Entries __0)
    {
        if (market == null || __0 == null) return;
        try
        {
            if (!browsing)
            {
                if (__instance.Pointer != market.inventoryFilter?.Pointer) return;
                var native = new List<int>();
                for (int i = 0; i < __0.Count; i++)
                {
                    var entry = __0[i];
                    if (entry.Row == QuickFilterRow.Bookmarks && entry.BookmarkIndex > 0
                        && !native.Contains(entry.BookmarkIndex)) native.Add(entry.BookmarkIndex);
                }
                if (native.Count > 0)
                {
                    colors.Clear();
                    colors.AddRange(native);
                }
                return;
            }

            var state = filters;
            if (state?.Owner != __instance.Pointer) return;
            foreach (var pair in state.MarkBoxes)
            {
                if (pair.Key == 0) continue;
                __0.Add(new QuickFilterEntry
                {
                    Row = QuickFilterRow.Bookmarks, Kind = QuickFilterEntryKind.Checkbox,
                    GroupId = state.MarkGroup, CheckboxId = pair.Value, BookmarkIndex = pair.Key, Label = ""
                });
            }
        }
        catch (Exception e) { Warn("Building Cybernetics quick filters", e); }
    }

    private static void FilterOffer(View_InventoryFilter __instance, ICommerceItem __0, ref bool __result)
    {
        var state = filters;
        if (!__result || !browsing || state?.Owner != __instance.Pointer) return;
        try
        {
            var row = Implant(__0);
            if (row == null) return;
            if (state.SlotBoxes.TryGetValue(SlotId(row), out int slotBox)
                && !state.Panel.IsCheckedItemInGroup(state.SlotGroup, slotBox))
            {
                __result = false;
                return;
            }
            var mark = bookmarks?.Get(campaign, DataId(row)) ?? 0;
            if (state.MarkBoxes.TryGetValue(mark, out int markBox))
                __result = state.Panel.IsCheckedItemInGroup(state.MarkGroup, markBox);
        }
        catch (Exception e) { Warn("Checking Cybernetics filters", e); }
    }

    private static bool CanBookmark(View_Inventory __instance, ref bool __result)
    {
        if (!IsBrowser(__instance)) return true;
        __result = false;
        try
        {
            var row = Implant(__instance.selectedItemModel?.Item);
            __result = HasBookmarks && colors.Count > 0 && row != null && DataId(row) > 0;
        }
        catch (Exception e) { Warn("Checking bookmark selection", e); }
        return false;
    }

    private static void RefreshActions(View_Inventory __instance)
    {
        if (!IsBrowser(__instance)) return;
        try
        {
            var action = __instance.buyButtonGlyph;
            if (action != null)
            {
                bool selected = Implant(__instance.selectedItemModel?.Item) != null;
                action.SetActive(selected);
                if (selected)
                {
                    action.SetActionLabel("Open in Cyber Clinic");
                    action.SetButtonInteractable(true);
                }
            }
            __instance.implantButtonGlyph?.SetActive(false);
            bool enabled = false;
            CanBookmark(__instance, ref enabled);
            __instance.bookmarkButtonGlyph?.SetActive(enabled);
            if (enabled) __instance.bookmarkButtonGlyph?.SetButtonInteractable(true);
        }
        catch (Exception e) { Warn("Updating Cybernetics actions", e); }
    }

    private static bool CycleBookmark(View_Inventory __instance)
    {
        if (!IsBrowser(__instance)) return true;
        try
        {
            var selected = __instance.selectedItemModel;
            var row = Implant(selected?.Item);
            if (row != null && HasBookmarks)
            {
                bookmarks.Cycle(campaign, DataId(row), colors);
                selected.UpdateBookmark();
                __instance.RefreshListView(true);
            }
        }
        catch (Exception e) { Warn("Changing a local bookmark", e); }
        return false;
    }

    private static void PaintBookmark(STEInventoryItemView __instance)
    {
        if (MarketRow(__instance)) ShowBadge(__instance);
    }

    private static void ShowBadge(STEInventoryItemView __instance)
    {
        try
        {
            var row = Implant(__instance.InventoryItem?.Item);
            var badge = __instance.bookmarkView;
            if (row == null || badge == null) return;
            int color = bookmarks?.Get(campaign, DataId(row)) ?? 0;
            badge.SetActive(color > 0);
            if (color > 0) badge.SetBookmark(color);
        }
        catch (Exception e) { Warn("Showing a local bookmark", e); }
    }
}
