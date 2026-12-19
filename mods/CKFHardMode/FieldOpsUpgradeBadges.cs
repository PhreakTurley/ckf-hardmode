using System;
using HarmonyLib;
using RPG.UI.Widgets.ContentBlocks;
using OfferType = RPG.Core.Constants.Safehouse.SafehouseModuleTokenType;
using UpgradeType = RPG.Core.Constants.Safehouse.SafehouseTokenOfferUpgradeType;

namespace CKFHardMode
{
    internal static class FieldOpsUpgradeBadges
    {
        private static bool warned;

        internal static void Init(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(STETokensPurchaseOfferItemView),
                "SetStatusCosts", Type.EmptyTypes)
                ?? throw new MissingMethodException(nameof(STETokensPurchaseOfferItemView), "SetStatusCosts");
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(FieldOpsUpgradeBadges), nameof(HideFalseBadge)));
        }

        private static void HideFalseBadge(STETokensPurchaseOfferItemView __instance)
        {
            try
            {
                var offer = __instance.TokenOffer;
                if (offer == null || offer.TokenPurchaseTypeId != (long)OfferType.PurchaseLeverage) return;

                // Field Coordination offers no replacement for Alarm Malfunction or Precomputed Aimpoints.
                if (offer.TokenOfferUpgradeType == UpgradeType.FaceTalentFieldOpsReady
                    && offer.TokenPurchaseArgument is 9 or 804)
                    __instance.SetStatus(string.Empty, default);
            }
            catch (Exception error)
            {
                if (warned) return;
                warned = true;
                Plugin.Log.LogWarning($"Could not verify the Field Ops upgrade badge. {error}");
            }
        }
    }
}
