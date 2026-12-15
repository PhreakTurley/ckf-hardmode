// Check only the files the plugin consumes. Extraction supplies these files.
// The editor also ships authoring inputs, checked separately by make_release.py.
// Install reports missing and unreadable files separately and never writes.

using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;

namespace CKFHardMode
{
    internal static class Defaults
    {
        /// <summary>The settings-layout version stamped as "_version" in every
        /// settings slice (ConfigDoc.ReportStamps compares them at launch).
        /// It changes when the SHAPE of a settings file changes, which is what
        /// the stamp is for: a file carrying an older stamp is in an older
        /// layout. Until 4.0.0 that coincided with a public release, so this
        /// tracked Plugin.PluginVersion and the csproj Version; 4.1.0 is the
        /// first bump that does not, and those two are unchanged by it.
        /// scripts/make_release.py reads this literal and refuses a release
        /// where any packaged slice's "_version" disagrees, so every slice is
        /// restamped together even when only one of them changed shape.
        /// 4.1.0: fatigue.json went from two stage blocks with four
        /// byPowerLevel curves to one shared curve, one knight curve and three
        /// tier trait ids.</summary>
        internal const string DocVersion = "4.1.0";

        // Paths under BepInEx/config, forward-slashed. Every entry except
        // ckf.hardmode.cfg is also in CONFIG_FILES in scripts/make_release.py;
        // the .cfg comes from its template.
        private static readonly string[] Expected =
        {
            "ckf.hardmode.cfg",
            "ckf.hardmode.selfcheck.csv",
            ConfigDoc.DirName + "/EffectModel.limitbreak.csv",
            ConfigDoc.DirName + "/MissionPowerLevelModel.generated.json",
            ConfigDoc.DirName + "/" + ConfigDoc.FileFor(ConfigDoc.Difficulty),
            ConfigDoc.DirName + "/" + ConfigDoc.FileFor(ConfigDoc.Elapse),
            ConfigDoc.DirName + "/" + ConfigDoc.FileFor(ConfigDoc.Fatigue),
            ConfigDoc.DirName + "/" + ConfigDoc.FileFor(ConfigDoc.Missions),
            ConfigDoc.DirName + "/" + ConfigDoc.FileFor(ConfigDoc.RewardCurve),
            ConfigDoc.DirName + "/" + ConfigDoc.FileFor(ConfigDoc.TeamPl),
            ConfigDoc.DirName + "/" + ConfigDoc.FileFor(ConfigDoc.PowerLevel),
            ConfigDoc.DirName + "/" + ConfigDoc.FileFor(ConfigDoc.ModelRules),
            ConfigDoc.DirName + "/" + ConfigDoc.FileFor(ConfigDoc.SelfCheck),
        };

        private static bool ran;

        /// <summary>Called from Plugin.Load, below the master-switch bail-out
        /// and ABOVE ConfigDoc.Init(), so that what is and is not on disk is
        /// stated before anything tries to read it.</summary>
        internal static void Install()
        {
            if (ran) return;
            ran = true;

            var dir = Paths.ConfigPath;

            var missing = new List<string>();     // looked, not there
            var unknown = new List<string>();     // could not look
            int present = 0;

            foreach (var rel in Expected)
            {
                var path = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
                try
                {
                    if (File.Exists(path)) present++;
                    else missing.Add(path);
                }
                catch (Exception e)
                {
                    // Not "not there": nobody looked. Reported as its own
                    // outcome and counted with neither of the other two.
                    unknown.Add(path);
                    Plugin.Log.LogError($"Defaults: could not tell whether {path} exists: "
                        + $"{e.GetType().Name}: {e.Message}");
                }
            }

            var summary = $"Defaults: {present} of {Expected.Length} config file(s) present.";
            if (missing.Count > 0)
                summary += $" {missing.Count} missing.";
            if (unknown.Count > 0)
                summary += $" {unknown.Count} could not be checked.";

            if (missing.Count == 0 && unknown.Count == 0)
            {
                Plugin.Log.LogInfo(summary);
                return;
            }

            Plugin.Log.LogError(summary);

            foreach (var path in missing)
                Plugin.Log.LogError($"Defaults: missing {path}");
            foreach (var path in unknown)
                Plugin.Log.LogError($"Defaults: not checked {path}");

            Plugin.Log.LogError("Defaults: this mod ships those files in its zip and does not "
                + "write them. The subsystems that needed them will say they have nothing to "
                + "read, below. To put them back, extract the release zip's BepInEx\\config "
                + "folder over your game folder again; that overwrites the settings files with "
                + "the shipped ones, so copy anything you have retuned somewhere else first.");
        }
    }
}
