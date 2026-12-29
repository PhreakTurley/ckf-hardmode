using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Unity.IL2CPP.Utils;
using RPG.Core;
using RPG.UI;
using RPG.UI.Widgets.ContentBlocks;
using UnityEngine.UI;
using Slot = RPG.Core.Constants.ImplantSlot;

namespace CKFHardMode;

internal static partial class CyberwareMarket
{
    private const string CategoryIcon = "Images/Icons/ItemsCategory/Implants/DeepBrainInterface";
    private const int LoadFrames = 300;
    private static Screen_SuperMarket screen;
    private sealed record Icon(Image Target, string Path);
    private static readonly Dictionary<IntPtr, Icon> icons = new();

    private static void Preload(string path)
    {
        var cache = CacheManager.In;
        if (!string.IsNullOrEmpty(path) && cache != null && !cache.CheckSpriteCache(path)
            && !cache.IsSpriteLoadInProgress(path))
            cache.LoadSprite(path, CacheManager.CacheTagType.Safehouse);
    }

    private static void StartIcons(Screen_SuperMarket owner)
    {
        screen = owner;
        try
        {
            Preload(CategoryIcon);
            owner.StartCoroutine(ShowCategoryIcon(owner));
        }
        catch (Exception e) { Warn("Preparing Cybernetics tab icon", e); }
    }

    private static IEnumerator ShowCategoryIcon(Screen_SuperMarket owner)
    {
        for (int frame = 0; frame < LoadFrames; frame++)
        {
            yield return null;
            if (!ReferenceEquals(owner, screen)) yield break;
            try
            {
                var tabs = owner.marketCategoryMenu?.tabs;
                if (tabs == null || !tabs.ContainsKey(CommerceItemType.Cybernetic)) continue;
                var tab = tabs[CommerceItemType.Cybernetic];
                if (tab?.iconImage == null || !Apply(tab.iconImage, CategoryIcon)) continue;
                tab.hasImage = true;
                tab.iconImage.enabled = true;
                tab.iconImage.gameObject.SetActive(true);
                yield break;
            }
            catch (Exception e) { Warn("Displaying Cybernetics tab icon", e); yield break; }
        }
        log.LogWarning("Cybernetics tab icon was not ready before timeout.");
    }

    private static bool Apply(Image target, string path)
    {
        var cache = CacheManager.In;
        if (cache == null || !cache.CheckSpriteCache(path)) return false;
        var sprite = cache.GetSprite(path);
        if (sprite == null) return false;
        // A late chip load may still assign Image.sprite after UpdateItemInfo.
        target.overrideSprite = sprite;
        return true;
    }

    private static void PaintIcon(STEItemImage image, ICommerceItem item)
    {
        try
        {
            var target = image?.itemImage;
            if (target == null) return;
            if (icons.Remove(target.Pointer)) target.overrideSprite = null;
            var row = Implant(item);
            if (row == null) return;
            string path = SpritePath.GetImplantSlotPath((Slot)SlotId(row));
            if (string.IsNullOrEmpty(path)) return;
            var icon = new Icon(target, path);
            icons[target.Pointer] = icon;
            if (Apply(target, path)) return;
            Preload(path);
            screen.StartCoroutine(WaitForIcon(icon));
        }
        catch (Exception e) { Warn("Displaying implant slot icon", e); }
    }

    private static IEnumerator WaitForIcon(Icon icon)
    {
        var key = icon.Target.Pointer;
        for (int frame = 0; frame < LoadFrames; frame++)
        {
            yield return null;
            // The scroller can reuse a cell for another item during the load.
            if (!icons.TryGetValue(key, out var current) || !ReferenceEquals(current, icon)) yield break;
            try
            {
                if (icon.Target == null || Apply(icon.Target, icon.Path)) yield break;
            }
            catch (Exception e) { Warn("Loading " + icon.Path, e); yield break; }
        }
    }

    private static void LeaveCategory()
    {
        foreach (var icon in icons.Values)
        {
            try { if (icon.Target != null) icon.Target.overrideSprite = null; }
            catch (Exception e) { Warn("Restoring stock item image", e); }
        }
        icons.Clear();
        if (!browsing) return;
        try { market.buyButtonGlyph?.SetActionLabel(I18n.Instance.__("Inventory.Action.Buy")); }
        catch (Exception e) { Warn("Restoring Market action", e); }
    }

    private static void StopIcons() => screen = null;
}
