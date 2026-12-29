using System;
using System.Collections;
using BepInEx.Unity.IL2CPP.Utils;
using DuloGames.UI;
using RPG.Core;
using Slot = RPG.Core.Constants.ImplantSlot;

namespace CKFHardMode;

internal static partial class CyberwareMarket
{
    private sealed record ClinicRequest(long Character, Slot Slot, OfferKey Offer, long Expires);
    private static ClinicRequest pending;

    // Reuse the Market's primary action and its input bindings. Never let a
    // failed shortcut fall through to the purchase handler.
    private static bool OpenClinic(View_Inventory __instance)
    {
        if (!IsBrowser(__instance)) return true;
        try
        {
            var row = Implant(__instance.selectedItemModel?.Item);
            if (row == null || pending?.Expires > Environment.TickCount64) return false;
            var player = SaveManager.In?.ReadCurrentCharacter();
            long character = player?.CharacterModel?.Id ?? 0;
            if (character <= 0 || player.IsPet)
            {
                screen.ShowFailWindow("Cyber Clinic", "Select a crew member in the roster first.",
                    new Il2CppSystem.Collections.Generic.List<string>());
                return false;
            }

            var clinic = UIScreenRegistry.instance?.GetScreen(Constants.ScreenIds.Safehouse2.CyberClinic);
            if (clinic == null) throw new InvalidOperationException("Cyber Clinic screen is unavailable.");
            pending = new ClinicRequest(character, (Slot)SlotId(row), KeyOf(row), Environment.TickCount64 + 5000);
            log.LogInfo($"Opening Cyber Clinic for ImplantModel {pending.Offer.Implant} in {pending.Slot}.");
            clinic.TransitionTo();
        }
        catch (Exception e)
        {
            pending = null;
            Warn("Opening Cyber Clinic", e);
        }
        return false;
    }

    private static void ClinicOpened(Screen_CyberClinic __instance)
    {
        var request = pending;
        pending = null;
        if (request == null || request.Expires < Environment.TickCount64) return;
        try { __instance.StartCoroutine(FocusOffer(__instance, request)); }
        catch (Exception e) { Warn("Starting Cyber Clinic selection", e); }
    }

    private static IEnumerator FocusOffer(Screen_CyberClinic clinic, ClinicRequest request)
    {
        // Use the clinic's own populated slot and normal Change action so the
        // game can refuse the request. Never call purchase, remove or confirm.
        bool requested = false;
        for (int frame = 0; frame < 30 && Environment.TickCount64 <= request.Expires; frame++)
        {
            yield return null;
            try
            {
                var character = clinic.activePlayerModel?.CharacterModel;
                if (character == null) continue;
                if (character.Id != request.Character || clinic.activeInventory) yield break;
                var panel = clinic.cyberClinicSlotsView;
                var views = panel?.implantSlotsView;
                if (views == null || !views.ContainsKey(request.Slot)) continue;
                var slot = views[request.Slot]?.Slot;
                if (slot?.LoadoutItemSlotData == null) continue;
                if (slot.LoadoutItemSlotData.IsLocked) yield break;
                if (panel.currentSlot?.Pointer != slot.Pointer) panel.OnSelectSlot(slot);
                if (panel.currentSlot?.Pointer != slot.Pointer) yield break;
                panel.OnChangeItemInSlot();
                requested = true;
                break;
            }
            catch (Exception e) { Warn("Selecting the clinic slot", e); yield break; }
        }
        if (!requested)
        {
            log.LogInfo($"Cyber Clinic did not present {request.Slot} before timeout.");
            yield break;
        }

        // Wait for the slot's displayed list. Keep the clinic's filters intact.
        for (int frame = 0; frame < 60 && Environment.TickCount64 <= request.Expires; frame++)
        {
            yield return null;
            try
            {
                if (clinic.activePlayerModel?.CharacterModel?.Id != request.Character) yield break;
                var view = clinic.inventoryView?.inventoryView;
                if (!clinic.activeInventory || view == null || view.itemsSubtype != (long)request.Slot) continue;
                var list = view.inventoryItemsList;
                var items = list?.itemsData;
                if (items == null || items.Count == 0) continue;
                for (int i = 0; i < items.Count; i++)
                {
                    var row = Implant(items[i]?.Item);
                    if (row == null || KeyOf(row) != request.Offer || SlotId(row) != (long)request.Slot) continue;
                    if (list.JumpToInventoryItemAndSelect(i))
                    {
                        log.LogInfo($"Cyber Clinic selected ImplantModel {request.Offer.Implant}.");
                        yield break;
                    }
                    break;
                }
            }
            catch (Exception e) { Warn("Highlighting the clinic offer", e); yield break; }
        }
        log.LogInfo($"Cyber Clinic did not select ImplantModel {request.Offer.Implant} in {request.Slot}.");
    }
}
