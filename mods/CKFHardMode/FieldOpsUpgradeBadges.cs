using System;
using HarmonyLib;
using RPG.Core;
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

                long id = offer.TokenPurchaseArgument;
                var badge = offer.TokenOfferUpgradeType;
                // Field Coordination offers no replacement for Alarm Malfunction or Precomputed Aimpoints.
                if (badge == UpgradeType.FaceTalentFieldOpsReady && id is 9 or 804)
                {
                    __instance.SetStatus(string.Empty, default);
                    return;
                }

                // System Malfunction and Calibration Capture have replacement rows. Use the loaded
                // data so a Workshop mod can give either replacement a different effect or price.
                long otherId = (badge, id) switch
                {
                    (UpgradeType.FaceTalentFieldOpsReady, 602) => 6009,
                    (UpgradeType.FaceTalentFieldOps, 6009) => 602,
                    (UpgradeType.FaceTalentFieldOpsReady, 904) => 6008,
                    (UpgradeType.FaceTalentFieldOps, 6008) => 904,
                    _ => 0
                };
                if (otherId == 0) return;

                var db = SaveManager.In?.Dac?.DataDBI;
                var current = db?.ReadMissionAdvantage(id);
                var other = db?.ReadMissionAdvantage(otherId);
                if (current?.AdvantageTypeId != id || other?.AdvantageTypeId != otherId) return;

                // Compare the mission effect, room requirement, and price used by the Field Ops offer.
                if (current.AdvantageClass == other.AdvantageClass
                    && current.ActionTypeId == other.ActionTypeId
                    && current.ActionOptionId == other.ActionOptionId
                    && current.AdvantageIsMatrixOnly == other.AdvantageIsMatrixOnly
                    && current.TurnDuration == other.TurnDuration
                    && current.RoomLevel == other.RoomLevel
                    && current.TokenCost == other.TokenCost)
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
