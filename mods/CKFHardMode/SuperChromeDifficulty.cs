using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace CKFHardMode
{
    internal static class SuperChromeDifficulty
    {
        // The safehouse's difficulty confirmation uses Flexible (7) and saves
        // both models. On load, SyncGameDifficulty copies the profile mirror
        // back into the campaign, including when an older slot is restored.
        private const long Flexible = 7;
        private const string Feature = "Super Chrome Difficulty";
        internal readonly record struct Preset(int TeamLevel, float GroundOffset, float MatrixOffset, float Scale);
        private static readonly Preset[] Presets =
        {
            new(5,  2f, 1f, 1.51f),
            new(6,  2f, 1f, 1.65f),
            new(7, -3f, 1f, 4.00f),
        };

        private readonly record struct Settings(float GroundOffset, float MatrixOffset, float Scale,
            long Index, string Title)
        {
            internal bool Matches(Preset p) => Index == Flexible && GroundOffset == p.GroundOffset
                && MatrixOffset == p.MatrixOffset && Scale == p.Scale;
        }

        private sealed class Sliders
        {
            private readonly PropertyInfo ground, matrix, scale, index, title;

            internal Sliders(Type type)
            {
                ground = Property(type, "BasePowerLevelOffset");
                matrix = Property(type, "MatrixPowerLevelOffset");
                scale = Property(type, "PowerLevelScalar");
                index = Property(type, "DifficultyIndex");
                title = Property(type, "DifficultyTitle");
            }

            internal Settings Read(object row) => new((float)ground.GetValue(row), (float)matrix.GetValue(row),
                (float)scale.GetValue(row), (long)index.GetValue(row), (string)title.GetValue(row));

            internal void Write(object row, Settings values)
            {
                ground.SetValue(row, values.GroundOffset);
                matrix.SetValue(row, values.MatrixOffset);
                scale.SetValue(row, values.Scale);
                index.SetValue(row, values.Index);
                title.SetValue(row, values.Title);
            }
        }

        private static Sliders gameSliders, coreSliders;
        private static PropertyInfo managerInstance, dataLayer, liveDifficulty, gameDatabase, coreDatabase,
            profile, profileId, profileIndex, gameRowId, coreRowId, coreProfileId;
        private static MethodInfo sumScore, readGame, readCore, readProfile, updateGame, insertCore, updateCore, deleteCore,
            updateProfile, getToast, dispatchToast;
        private static ConstructorInfo flexibleDifficulty, newCoreDifficulty;
        private static (PropertyInfo Source, PropertyInfo Destination)[] mirrorFields;
        private static readonly Dictionary<long, int> appliedTiers = new();

        internal static void Init(Harmony harmony)
        {
            var difficulty = RequireType(Plugin.DifficultyTypeName);
            if (Presets.Any(p => !Fits(difficulty, "BasePowerLevelOffset", p.GroundOffset)
                              || !Fits(difficulty, "MatrixPowerLevelOffset", p.MatrixOffset)
                              || !Fits(difficulty, "PowerLevelScalar", p.Scale)))
            {
                Plugin.Log.LogWarning($"{Feature} requires slider bounds that reach 400% Power Level Boost. "
                    + "Use a slider range multiplier of 3 or higher.");
                return;
            }

            var coreDifficulty = RequireType("RPG.Database.Models.GameDifficultyCoreModel");
            var manager = RequireType("RPG.Core.GameManager");
            var dac = RequireType("RPG.Saving.DataLayer");
            var gameDb = RequireType("RPG.Database.GameDb");
            var coreDb = RequireType("RPG.Database.CoreDb");
            var coreProfile = RequireType("RPG.Database.Models.CoreGameDataModel");
            var screen = RequireType("Screen_SafehouseMain");

            gameSliders = new Sliders(difficulty);
            coreSliders = new Sliders(coreDifficulty);
            managerInstance = Property(manager, "In");
            dataLayer = Property(manager, "Dac");
            liveDifficulty = Property(manager, "GameDifficulty");
            gameDatabase = Property(dac, "GameDBI");
            coreDatabase = Property(dac, "CoreDBI");
            profile = Property(dac, "CoreGameData");
            profileId = Property(coreProfile, "Id");
            profileIndex = Property(coreProfile, "DifficultyIndex");
            gameRowId = Property(difficulty, "Id");
            coreRowId = Property(coreDifficulty, "Id");
            coreProfileId = Property(coreDifficulty, "CoreGameDataId");
            sumScore = Method(gameDb, "SumGameMissionScore");
            readGame = Method(gameDb, "ReadGameDifficulty");
            readCore = Method(coreDb, "ReadGameDifficultyCoreByGame", typeof(long));
            readProfile = Method(coreDb, "ReadCoreGameData", typeof(long));
            updateGame = Method(gameDb, "UpdateGameDifficulty", difficulty);
            insertCore = Method(coreDb, "InsertGameDifficultyCore", coreDifficulty);
            updateCore = Method(coreDb, "UpdateGameDifficultyCore", coreDifficulty);
            deleteCore = Method(coreDb, "DeleteGameDifficultyCore", typeof(long));
            updateProfile = Method(coreDb, "UpdateCoreGameData", coreProfile);
            flexibleDifficulty = difficulty.GetConstructor(new[] { typeof(long), typeof(long) })
                ?? throw new MissingMethodException(difficulty.FullName, ".ctor(Int64, Int64)");
            newCoreDifficulty = coreDifficulty.GetConstructor(Type.EmptyTypes)
                ?? throw new MissingMethodException(coreDifficulty.FullName, ".ctor()");

            // Copy the persisted model properties used by the game's Flexible
            // Difficulty mirror. Exclude row keys and the generated backing fields.
            mirrorFields = coreDifficulty.BaseType.GetProperties(BindingFlags.Public | BindingFlags.Instance |
                BindingFlags.DeclaredOnly)
                .Where(p => !p.Name.StartsWith("_", StringComparison.Ordinal) && p.Name != "Id"
                         && p.Name != "CoreGameDataId" && p.CanWrite)
                .Select(p => (Property(difficulty, p.Name), p)).ToArray();

            var toastType = RequireType("RPG.UI.SignalMenuShowToast");
            getToast = Method(RequireType("RPG.Util.Signals"), "Get").MakeGenericMethod(toastType);
            dispatchToast = Method(toastType, "Dispatch", typeof(string));

            // OnEnable creates safehouse jobs, so set the sliders before it
            // runs. The postfix displays the notice once the safehouse opens.
            harmony.Patch(Method(screen, "OnEnable"),
                prefix: new HarmonyMethod(typeof(SuperChromeDifficulty), nameof(BeforeSafehouse)),
                postfix: new HarmonyMethod(typeof(SuperChromeDifficulty), nameof(AfterSafehouse)));
            Plugin.Log.LogInfo($"{Feature}: enabled at Team PL 5, 6 and 7.");
        }

        private static void BeforeSafehouse(out string __state)
        {
            __state = null;
            try { __state = ApplyPreset(); }
            catch (Exception error) { Plugin.Log.LogError($"{Feature}: could not apply sliders: {error.GetBaseException().Message}"); }
        }

        private static void AfterSafehouse(string __state)
        {
            if (__state == null) return;
            try { dispatchToast.Invoke(getToast.Invoke(null, null), new object[] { __state }); }
            catch (Exception error) { Plugin.Log.LogWarning($"{Feature}: could not show notice: {error.GetBaseException().Message}"); }
        }

        internal static Preset SelectPreset(float teamLevel)
        {
            if (!float.IsFinite(teamLevel)) return default;
            for (int i = Presets.Length - 1; i >= 0; i--)
                if (teamLevel >= Presets[i].TeamLevel) return Presets[i];
            return default;
        }

        private static string ApplyPreset()
        {
            var manager = managerInstance.GetValue(null);
            var dac = manager == null ? null : dataLayer.GetValue(manager);
            if (dac == null) return null;
            var gameDb = gameDatabase.GetValue(dac);
            var coreDb = coreDatabase.GetValue(dac);
            var campaign = profile.GetValue(dac);
            var live = liveDifficulty.GetValue(manager);
            if (gameDb == null || coreDb == null || campaign == null || live == null) return null;

            var team = (float)sumScore.Invoke(gameDb, null);
            var preset = SelectPreset(team);
            long campaignId = (long)profileId.GetValue(campaign);
            if (preset.TeamLevel == 0 || campaignId <= 0 ||
                (appliedTiers.TryGetValue(campaignId, out int applied) && applied >= preset.TeamLevel))
                return null;

            var saved = readGame.Invoke(gameDb, null);
            var core = readCore.Invoke(coreDb, new object[] { campaignId });
            if (saved == null || (long)gameRowId.GetValue(saved) <= 0 || core == null)
                throw new InvalidOperationException("The campaign difficulty could not be read.");

            var oldGame = gameSliders.Read(saved);
            long oldIndex = (long)profileIndex.GetValue(campaign);
            long mirrorId = (long)coreRowId.GetValue(core);
            if (mirrorId > 0 && (long)coreProfileId.GetValue(core) != campaignId)
                throw new InvalidOperationException("The difficulty mirror is for a different campaign.");

            var oldCore = coreSliders.Read(core);
            // Flexible Difficulty belongs to the campaign. An older slot can
            // inherit a later preset through its profile mirror.
            if (mirrorId > 0 && Presets.Any(p => p.TeamLevel > preset.TeamLevel && oldCore.Matches(p)))
                return null;
            if (mirrorId > 0 && oldIndex == Flexible && oldGame.Matches(preset) && oldCore.Matches(preset))
            {
                if (!gameSliders.Read(live).Equals(oldGame)) gameSliders.Write(live, oldGame);
                appliedTiers[campaignId] = preset.TeamLevel;
                return null;
            }

            var title = oldGame.Index == Flexible ? oldGame.Title
                : gameSliders.Read(flexibleDifficulty.Invoke(new object[] { Flexible, oldGame.Index })).Title;
            var next = new Settings(preset.GroundOffset, preset.MatrixOffset, preset.Scale, Flexible, title);
            var mirror = newCoreDifficulty.Invoke(null);
            var copyFromCore = mirrorId > 0 && oldCore.Index == Flexible;
            foreach (var (source, destination) in mirrorFields)
                destination.SetValue(mirror, copyFromCore ? destination.GetValue(core) : source.GetValue(saved));
            if (mirrorId > 0) coreRowId.SetValue(mirror, mirrorId);
            coreProfileId.SetValue(mirror, campaignId);
            coreSliders.Write(mirror, next);

            var undo = new Stack<Action>();
            try
            {
                gameSliders.Write(saved, next);
                Save(updateGame, gameDb, saved);
                undo.Push(() => { gameSliders.Write(saved, oldGame); Save(updateGame, gameDb, saved); });

                if (mirrorId > 0)
                {
                    Save(updateCore, coreDb, mirror);
                    undo.Push(() => Save(updateCore, coreDb, core));
                }
                else
                {
                    long inserted = (long)insertCore.Invoke(coreDb, new[] { mirror });
                    if (inserted <= 0) throw new InvalidOperationException("The game refused to insert the difficulty mirror.");
                    undo.Push(() =>
                    {
                        if (deleteCore.Invoke(coreDb, new object[] { inserted }) is not 1)
                            throw new InvalidOperationException("The inserted difficulty mirror could not be removed.");
                    });
                }

                if (oldIndex != Flexible)
                {
                    profileIndex.SetValue(campaign, Flexible);
                    undo.Push(() => { profileIndex.SetValue(campaign, oldIndex); Save(updateProfile, coreDb, campaign); });
                    Save(updateProfile, coreDb, campaign);
                }

                if (!gameSliders.Read(readGame.Invoke(gameDb, null)).Equals(next) ||
                    !coreSliders.Read(readCore.Invoke(coreDb, new object[] { campaignId })).Equals(next) ||
                    (long)profileIndex.GetValue(readProfile.Invoke(coreDb, new object[] { campaignId })) != Flexible)
                    throw new InvalidOperationException("Saved slider values did not match the preset.");

                var oldLive = gameSliders.Read(live);
                undo.Push(() => gameSliders.Write(live, oldLive));
                gameSliders.Write(live, next);
            }
            catch
            {
                while (undo.TryPop(out var restore))
                {
                    try { restore(); }
                    catch (Exception error) { Plugin.Log.LogError($"{Feature}: rollback failed: {error.GetBaseException().Message}"); }
                }
                throw;
            }

            appliedTiers[campaignId] = preset.TeamLevel;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"{Feature}: Team PL {team:0.00}. Saved Power Level {next.GroundOffset:+0;-0;0}, Boost {next.Scale:P0}, Matrix {next.MatrixOffset:+0;-0;0}."));
            return $"{Feature} applied the Team PL {preset.TeamLevel} preset.";
        }

        private static void Save(MethodInfo method, object db, object row)
        {
            if (method.Invoke(db, new[] { row }) is not true)
                throw new InvalidOperationException($"The game refused {method.Name}.");
        }

        private static bool Fits(Type type, string name, float value) =>
            value >= (float)Property(type, name + "Min").GetValue(null) &&
            value <= (float)Property(type, name + "Max").GetValue(null);

        private static Type RequireType(string name) => AccessTools.TypeByName(name) ?? throw new TypeLoadException(name);
        private static PropertyInfo Property(Type type, string name) => AccessTools.Property(type, name)
            ?? throw new MissingMemberException(type.FullName, name);
        private static MethodInfo Method(Type type, string name, params Type[] arguments) =>
            AccessTools.Method(type, name, arguments) ?? throw new MissingMethodException(type.FullName, name);
    }
}
