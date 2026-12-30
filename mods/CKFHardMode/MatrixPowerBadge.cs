extern alias GameUnity;

using System;
using System.Collections.Generic;
using HarmonyLib;
using RPG.Core;
using RPG.Database;
using RPG.Database.Models;
using RPG.Saving;
using RPG.UI.Widgets.ContentBlocks;
using RPG.UI.Widgets.Hovers;
using GameUnity::UnityEngine;
using UnityEngine.UI;
using HostRequests = Il2CppSystem.Collections.Generic.List<RPG.Database.Models.MatrixHostRequestModel>;

namespace CKFHardMode
{
    internal static class MatrixPowerBadge
    {
        private const string BadgeName = "CKFHardMode.MatrixPowerBadge";
        private const string DeckIcon = "CosmeticIcon/Cyberdeck_Alpha";
        private const long HackOnlyProcFlag = 103;
        private const long HackerJob = 13;

        private readonly record struct PendingHost(MatrixHostRequestModel Request, long Level);
        private readonly record struct LevelRange(long Min, long Max)
        {
            public override string ToString() => Min == Max ? $"{Min}" : $"{Min}–{Max}";
        }

        private static readonly Dictionary<IntPtr, PendingHost> pendingHosts = new();
        private static readonly Dictionary<(long Mission, long Host), long> layoutLevels = new();
        private static TeamHistory teamHistory;
        private static int? historyFrame;
        private static IntPtr campaignDb;
        private static bool warned;
        private static bool warnedFallback;

        internal static void Init(Harmony harmony)
        {
            HarmonyMethod Hook(string name) => new(typeof(MatrixPowerBadge), name);

            harmony.Patch(AccessTools.Method(typeof(MissionFactory), nameof(MissionFactory.ProcGenerateMatrixHosts)),
                postfix: Hook(nameof(RememberHostRequests)));
            harmony.Patch(AccessTools.Method(typeof(MatrixFactory), nameof(MatrixFactory.ProcessMatrixRequest)),
                postfix: Hook(nameof(RememberHostLayout)));
            harmony.Patch(AccessTools.Method(typeof(ViewModel_GameManagement), nameof(ViewModel_GameManagement.LoadGame)),
                prefix: Hook(nameof(ClearCampaign)));
            harmony.Patch(AccessTools.Method(typeof(ViewModel_GameManagement), nameof(ViewModel_GameManagement.LoadGameSlot)),
                prefix: Hook(nameof(ClearCampaign)));
            harmony.Patch(AccessTools.Method(typeof(GameManagerBase), nameof(GameManagerBase.LoadSaveSlot)),
                prefix: Hook(nameof(ClearCampaign)));
            harmony.Patch(AccessTools.Method(typeof(STEMissionItem), nameof(STEMissionItem.BindRow), Type.EmptyTypes),
                postfix: Hook(nameof(BindBadge)));
        }

        private static void ClearCampaign()
        {
            pendingHosts.Clear();
            layoutLevels.Clear();
            teamHistory = null;
            historyFrame = null;
            campaignDb = IntPtr.Zero;
        }

        private static void UseCampaign(GameDb db)
        {
            if (campaignDb == db.Pointer) return;
            ClearCampaign();
            campaignDb = db.Pointer;
        }

        private static void RememberHostRequests(DataLayer __0, MissionFactory.MissionProcGenRequest __1,
            HostRequests __result)
        {
            try
            {
                if (__result == null || __result.Count == 0 || __1.PowerLevels == null) return;
                UseCampaign(__0.GameDBI);
                long level = __1.PowerLevels.ScaledMatrixPowerLevel;
                for (int i = 0; i < __result.Count; i++)
                {
                    var request = __result[i];
                    // Retain the native object until it is consumed so its address stays unique.
                    pendingHosts[request.Pointer] = new PendingHost(request, level);
                }
            }
            catch (Exception error) { WarnOnce(error); }
        }

        private static void RememberHostLayout(DataLayer __0, MatrixHostRequestModel __1,
            GameMissionModel __2, GameMatrixHostModel __result)
        {
            try
            {
                UseCampaign(__0.GameDBI);
                if (pendingHosts.Remove(__1.Pointer, out var pending) && __result?.Id > 0)
                    layoutLevels[(__2.Id, __result.Id)] = pending.Level;
            }
            catch (Exception error) { WarnOnce(error); }
        }

        private static void BindBadge(STEMissionItem __instance)
        {
            STEEquipmentParam stock = null;
            STEEquipmentParam badge = null;
            try
            {
                stock = __instance.equipmentParam;
                if (stock == null) return;

                var parent = stock.transform.parent;
                var existing = parent.Find(BadgeName);
                if (existing != null)
                {
                    badge = existing.GetComponent<STEEquipmentParam>();
                    // A pooled row can previously have displayed a Matrix-only mission.
                    stock.gameObject.SetActive(true);
                    badge.gameObject.SetActive(false);
                }

                var mission = __instance.GameMissionModel;
                var db = SaveManager.In?.Dac?.GameDBI;
                if (db == null || mission == null || mission.Id <= 0) return;
                UseCampaign(db);
                var hosts = db.ReadGameMatrixHostsByMission(mission.Id);
                if (hosts == null || hosts.Count == 0) return;

                long minimum = long.MaxValue;
                long maximum = long.MinValue;
                bool estimated = false;
                for (int i = 0; i < hosts.Count; i++)
                {
                    if (layoutLevels.TryGetValue((mission.Id, hosts[i].Id), out long level))
                    {
                        minimum = Math.Min(minimum, level);
                        maximum = Math.Max(maximum, level);
                    }
                    else estimated = true;
                }

                bool usedTeam = false;
                if (estimated && Estimate(db, mission, out usedTeam) is { } guess)
                {
                    minimum = Math.Min(minimum, guess.Min);
                    maximum = Math.Max(maximum, guess.Max);
                }

                bool matrixOnly = IsMatrixOnly(db, mission);
                if (badge == null)
                {
                    badge = GameUnity::UnityEngine.Object.Instantiate(stock, parent, false);
                    badge.gameObject.name = BadgeName;
                    var clonedHover = badge.GetComponent<STEHoverable>();
                    if (clonedHover != null)
                    {
                        badge.lastHover = clonedHover;
                        badge.hasHover = true;
                    }
                    badge.ShowIcon(DeckIcon);
                }

                PositionBadge(stock, badge, matrixOnly);
                string display = minimum <= maximum ? new LevelRange(minimum, maximum).ToString() : "—";
                badge.SetText(estimated && display != "—" ? $"≈{display}" : display);
                string description = display == "—"
                    ? "The Matrix layout Power Level is unavailable for this offer."
                    : usedTeam ? "Estimated from this mission's levels, Team PL when the offer appeared, and current difficulty settings."
                    : estimated ? "Estimated layout Power Level using this offer's saved levels and current difficulty settings."
                    : "Layout Power Level used to generate the Matrix host.";
                var hoverType = stock.lastHover?.model?.GetHoverType() ?? default;
                var hover = new STEHoverModel("Matrix Power Level", description, "", hoverType);
                badge.AddHover(hover.Cast<ISTEHoverModel>());
                badge.gameObject.SetActive(true);
                stock.gameObject.SetActive(!matrixOnly);
            }
            catch (Exception error)
            {
                if (badge != null) badge.gameObject.SetActive(false);
                if (stock != null) stock.gameObject.SetActive(true);
                WarnOnce(error);
            }
        }

        private static void PositionBadge(STEEquipmentParam stock, STEEquipmentParam badge, bool matrixOnly)
        {
            var stockRect = stock.transform.Cast<RectTransform>();
            var badgeRect = badge.transform.Cast<RectTransform>();
            var position = stockRect.anchoredPosition;
            if (!matrixOnly)
            {
                // The stock badge fits to its text and is anchored at its right edge.
                LayoutRebuilder.ForceRebuildLayoutImmediate(stockRect);
                float width = stock.gameObject.activeInHierarchy ? stockRect.rect.width : 56f;
                position.x -= width + 6f;
            }
            badgeRect.anchoredPosition = position;
        }

        private static bool IsMatrixOnly(GameDb db, GameMissionModel mission)
        {
            if (mission.MaxCharacters == 1)
            {
                var requirements = db.ReadGameMissionRequirementsByMission(mission.Id);
                for (int i = 0; requirements != null && i < requirements.Count; i++)
                    if (requirements[i].RequiresJobTypeId == HackerJob) return true;
            }

            var rooms = db.ReadGameMissionRoomsByMission(mission.Id);
            if (rooms == null || rooms.Count == 0) return false;
            var flags = mission.FlagList ?? db.ReadGameMissionRoomFlagsByMission(mission.Id);
            if (flags == null || flags.Count == 0) return false;

            var hackingRooms = new HashSet<long>();
            for (int i = 0; i < flags.Count; i++)
                if (flags[i].FlagTypeId == HackOnlyProcFlag) hackingRooms.Add(flags[i].MissionRoomId);
            for (int i = 0; i < rooms.Count; i++)
                if (!hackingRooms.Contains(rooms[i].Id)) return false;
            return true;
        }

        private readonly record struct TeamRange(float Min, float Max);

        private sealed class TeamHistory
        {
            private readonly Dictionary<long, double> awards = new();
            private float current;
            private long lastTurn;
            private bool reconciled;

            internal static TeamHistory Read(GameDb db)
            {
                float team = db.SumGameMissionScore();
                if (!float.IsFinite(team) || team <= 0) return null;
                var scores = db.ReadGameMissionScores();
                if (scores == null || scores.Count == 0 || scores.Count != db.CountGameMissionScore())
                    return null;

                var table = SaveManager.In.Dac.DataDBI.ReadMissionPowerLevels();
                var fractions = new Dictionary<(long Action, long Level), float>();
                for (int i = 0; i < table.Count; i++)
                {
                    var row = table[i];
                    fractions.Add((row.ActionClass, row.MissionPowerLevel), row.PowerLevelFraction);
                }

                var history = new TeamHistory { current = team };
                double total = 0;
                for (int i = 0; i < scores.Count; i++)
                {
                    var score = scores[i];
                    long turn = score.GameTurn;
                    history.lastTurn = Math.Max(history.lastTurn, turn);
                    if (!fractions.TryGetValue((score.ActionClass, score.MissionPowerLevel), out float gain))
                        continue;
                    if (gain < 0 || !float.IsFinite(gain)) return null;
                    history.awards[turn] = history.awards.GetValueOrDefault(turn) + gain;
                    total += gain;
                }
                // The aggregate and individual cells arrive as floats. Allow one
                // rounding step, but never reconstruct history from a different total.
                history.reconciled = (float)total >= MathF.BitDecrement(team) && (float)total <= MathF.BitIncrement(team);
                return history;
            }

            internal TeamRange? At(long created)
            {
                if (created > lastTurn) return new TeamRange(current, current);
                if (!reconciled) return null;

                // A score dated the same turn may have landed either side of the offer.
                double before = 0;
                foreach (var (turn, gain) in awards)
                    if (turn < created) before += gain;
                float through = created == lastTurn ? current : (float)(before + awards.GetValueOrDefault(created));
                return through > 0 ? new TeamRange((float)before, through) : null;
            }
        }

        private static TeamRange? TeamAtOffer(GameDb db, long turn)
        {
            if (turn <= 0) return null;
            try
            {
                // The board binds several rows together. Read the score history once
                // for that frame, and never carry it across a save load.
                int frame = Time.frameCount;
                if (historyFrame != frame)
                {
                    historyFrame = frame;
                    teamHistory = null;
                    teamHistory = TeamHistory.Read(db);
                }
                return teamHistory?.At(turn);
            }
            catch (Exception error)
            {
                WarnFallback(error);
                return null;
            }
        }

        private static void WarnFallback(Exception error)
        {
            if (warnedFallback) return;
            warnedFallback = true;
            Plugin.Log.LogWarning($"Matrix Power Level badge using mission levels only. {error}");
        }

        private static LevelRange? Estimate(GameDb db, GameMissionModel mission, out bool usedTeam)
        {
            usedTeam = false;
            var difficulty = db.ReadGameDifficulty();
            if (difficulty == null) return null;
            difficulty.Validate();
            return Estimate(mission.PowerLevelUnscaled, mission.GetMonsterPowerLevel(),
                difficulty.BasePowerLevelOffset, difficulty.MatrixPowerLevelOffset, difficulty.PowerLevelScalar,
                TeamAtOffer(db, mission.CreatedTurn), out usedTeam);
        }

        private static LevelRange? Estimate(long unscaled, long combat, float combatOffset, float matrixOffset,
            float scalar, TeamRange? team, out bool usedTeam)
        {
            usedTeam = false;
            if (!float.IsFinite(matrixOffset) || !float.IsFinite(scalar) || scalar < 0)
                return null;

            // The saved whole PL loses the team's fractional progress. Search that
            // bucket using the same single-precision inputs as native generation.
            int first = BitConverter.SingleToInt32Bits(unscaled <= 1 ? float.Epsilon : (float)unscaled);
            int last = unscaled <= 0
                ? BitConverter.SingleToInt32Bits(int.MaxValue)
                : BitConverter.SingleToInt32Bits((float)unscaled + 1f) - 1;
            if (first > last) return null;
            bool modified = PowerLevelCap.TryGetLimits(false, out long combatMin, out long combatMax);
            PowerLevelCap.TryGetLimits(true, out long matrixMin, out long matrixMax);
            if (!modified)
            {
                // Enemy PL can exceed the mission ceiling. Check high offers
                // against the active enemy ceiling, independently of Matrix PL.
                combatMax = matrixMax = 10;
                if (combat > 10)
                {
                    try { combatMax = Math.Max(10, SaveManager.In.Dac.DataDBI.ReadRule(82)?.Value ?? 10); }
                    catch (Exception error) { WarnFallback(error); }
                }
            }

            long GroundAt(int bits) => Scale(BitConverter.Int32BitsToSingle(bits), combatOffset, scalar,
                modified, combatMin, combatMax);

            bool matchedCombat = false;
            if (combat > 0 && float.IsFinite(combatOffset) && GroundAt(first) <= combat && GroundAt(last) >= combat)
            {
                int lower = FirstMatching(first, last, bits => GroundAt(bits) >= combat);
                int upper = FirstMatching(lower, last, bits => GroundAt(bits) > combat) - 1;
                // If today's settings can't reproduce the saved ground PL, leave the whole bucket available.
                if (lower <= upper)
                {
                    first = lower;
                    last = upper;
                    matchedCombat = true;
                }
            }

            if (unscaled <= 0 && !matchedCombat) return null;

            // A changed difficulty or progression table can make today's scores
            // incompatible with an old offer. Keep the mission estimate in that case.
            if (team is { } range && (matchedCombat || combat <= 0))
            {
                int lower = Math.Max(first, BitConverter.SingleToInt32Bits(range.Min));
                int upper = Math.Min(last, BitConverter.SingleToInt32Bits(range.Max));
                if (lower <= upper)
                {
                    first = lower;
                    last = upper;
                    usedTeam = true;
                }
            }

            return new LevelRange(
                Scale(BitConverter.Int32BitsToSingle(first), matrixOffset, scalar, modified, matrixMin, matrixMax),
                Scale(BitConverter.Int32BitsToSingle(last), matrixOffset, scalar, modified, matrixMin, matrixMax));
        }

        private static int FirstMatching(int first, int last, Func<int, bool> matches)
        {
            // A monotonic search returns last + 1 if the bucket never reaches the threshold.
            int end = last + 1;
            while (first < end)
            {
                int middle = first + (end - first) / 2;
                if (matches(middle)) end = middle;
                else first = middle + 1;
            }
            return first;
        }

        private static long Scale(float team, float offset, float scalar, bool modified, long minimum, long maximum)
        {
            if (modified && team > 0f)
            {
                double raw = ((double)team + offset) * (scalar == 0f ? 1.0 : scalar);
                return (long)Math.Clamp(Math.Round(raw, MidpointRounding.AwayFromZero), minimum, maximum);
            }

            float adjusted = team + offset;
            if (MathF.Abs(scalar - 1f) > 0.1f) adjusted *= scalar;
            return (long)Math.Clamp(MathF.Round(adjusted), 1f, (float)maximum);
        }

        private static void WarnOnce(Exception error)
        {
            if (warned) return;
            warned = true;
            Plugin.Log.LogWarning($"Matrix Power Level badge hook failed. {error}");
        }
    }
}
