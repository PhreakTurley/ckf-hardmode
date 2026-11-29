// Slices — every toggle in ckf.hardmode.cfg, bound once, read from one place.
//
// WHY THIS FILE EXISTS
//
// A gate cannot live inside the file it gates: turning a subsystem off must
// not depend on reading the file that turning it off stops being read, and a
// syntax error in a settings file must not cost that subsystem its switch.
// ckf.hardmode.cfg is the one file that has to parse before any other loading
// happens, so that is where every gate goes.
//
// WHAT A SLICE IS. The unit a player turns on and off: one toggle, one concern.
// Most slices are one file; a talent pack is two or three, because its rows are
// rows of two or three game tables and the overlay dialect keys the target
// table off the filename. The nine settings subsystems are slices too, each
// with its own settings file in ckf.hardmode.d.
//
// EVERY KEY IS BOUND, EAGERLY, ON EVERY LAUNCH. Init binds every row of
// Binds.All (Plugin.Binds.g.cs), because BepInEx only writes a .cfg line for a
// key something bound.
//
// ORDER. Init runs ABOVE the [General] Enabled bail-out in Plugin.Load.
// Binding below it would mean a player who sets Enabled = false on a fresh
// install never gets the [Slices] lines written, so the config editor would
// have nothing to show and schema/check_schema.py would report them MISSING.
//
// AN UNREADABLE GATE IS NOT AN OFF GATE (AGENTS.md). A key whose bind throws
// is recorded Unknown, reported at Error by name, and treated as ON, because a
// silent "off" would turn a player's tuning off and look exactly like them
// having turned it off themselves.
//
// SAMPLING MOMENTS. This instrument has exactly three, all at load:
//
//   1. Init()             once, per launch, above the master-switch bail-out.
//   2. VerdictForOverlay  once per file in ckf.hardmode.d, before the file is
//                         opened.
//   3. ReportRetiredGate  once per settings subsystem, when that subsystem
//                         reads its settings file.
//
// There is NO sampling moment after load. Nothing re-reads ckf.hardmode.cfg,
// so an edit made while the game is running is not seen and is not reported as
// unseen either. Relaunching is the only way a toggle takes effect.

using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;

namespace CKFHardMode
{
    internal static class Slices
    {
        /// <summary>The section every slice toggle lives in. [General] Enabled
        /// keeps its own section and its own name, so an older .cfg still turns
        /// the mod off.</summary>
        internal const string Section = "Slices";

        internal enum Gate
        {
            On,        // bound, true
            Off,       // bound, false
            Unknown    // the bind threw; reported at Error, treated as On
        }

        // Slices.<Key> -> gate. Filled by Init from Binds.All, so this class
        // cannot drift from the generated table: every declared key is bound
        // and nothing else is.
        private static readonly Dictionary<string, Gate> gates =
            new Dictionary<string, Gate>(StringComparer.Ordinal);

        private static bool ran;

        internal static int Declared { get; private set; }
        internal static int OnCount { get; private set; }
        internal static int OffCount { get; private set; }
        internal static int UnknownCount { get; private set; }

        // ---- the file table ---------------------------------------------------
        //
        // Overlay filename -> the slice key that gates it. Transcribed from the
        // "Files this toggle gates:" block in each schema's `doc` array, which
        // is where the pairing is declared; keep the two in step by hand. One
        // row no schema's block declares: the MissionPowerLevelModel mirror
        // (see its own comment).
        //
        // A name here that is not on disk costs nothing; a file on disk with no
        // entry here is reported as unclaimed rather than silently skipped.
        //
        // THE TEN SETTINGS FILES ARE IN THIS TABLE AND ARE NOT OVERLAY FILES.
        // ConfigDoc reads them; Overlays skips them by name before it opens
        // them (ConfigDoc.OwnsFile), because a settings file deserialised as a
        // RuleFile yields zero rules and no error. They are listed here for the
        // other reader of this member: scripts/validate_rules.py --enabled-set
        // parses this table at run time to decide which files the enabled set
        // contains, and a settings file absent from it would be reported as
        // claimed by no slice. Keep the one-entry-per-line shape it parses.
        //
        // OrdinalIgnoreCase: the names come off a Windows filesystem, and a
        // case difference must not quietly unclaim a file and hand it the
        // always-on path.
        private static readonly Dictionary<string, string> OverlayOwner =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "ArmorModel.csv",            "LegacyEnemyData" },
            { "WeaponModel.csv",           "LegacyEnemyData" },
            { "MonsterTypeModel.csv",      "LegacyEnemyData" },
            { "EffectModel.aex.csv",        "TalentsAEX" },
            { "EffectModel.ck.csv",         "TalentsCyberKnight" },
            { "EffectModel.cs.csv",         "TalentsCS" },
            { "EffectModel.dp.csv",         "TalentsDronePilot" },
            { "EffectModel.face.csv",       "TalentsFace" },
            { "EffectModel.gs.csv",         "TalentsGunslinger" },
            { "EffectModel.hkr.csv",        "TalentsHacker" },
            { "EffectModel.sc.csv",         "TalentsSawbones" },
            { "EffectModel.sn.csv",         "TalentsSniper" },
            { "EffectModel.sol.csv",        "TalentsSoldier" },
            { "EffectModel.vg.csv",         "TalentsVanguard" },
            { "EffectModel.wg.csv",         "TalentsWraith" },
            { "EffectModel.wm.csv",         "TalentsWarMachine" },
            { "JobNodeModel.aex.csv",       "TalentsAEX" },
            { "JobNodeModel.ck.csv",        "TalentsCyberKnight" },
            { "JobNodeModel.cs.csv",        "TalentsCS" },
            { "JobNodeModel.dp.csv",        "TalentsDronePilot" },
            { "JobNodeModel.face.csv",      "TalentsFace" },
            { "JobNodeModel.gs.csv",        "TalentsGunslinger" },
            { "JobNodeModel.hkr.csv",       "TalentsHacker" },
            { "JobNodeModel.sc.csv",        "TalentsSawbones" },
            { "JobNodeModel.sn.csv",        "TalentsSniper" },
            { "JobNodeModel.sol.csv",       "TalentsSoldier" },
            { "JobNodeModel.vg.csv",        "TalentsVanguard" },
            { "JobNodeModel.wg.csv",        "TalentsWraith" },
            { "JobNodeModel.wm.csv",        "TalentsWarMachine" },
            { "MatrixEffectModel.hkr.csv",  "TalentsHacker" },
            // The limit-break trait effects. Its own slice, not Fatigue's: this
            // file changes what a limit-break trait DOES, while Slices.Fatigue
            // decides who is granted one and when. The game grants these same
            // traits through its own Stress Limit Break with no help from this
            // mod, so the two are separable and are separate switches.
            { "EffectModel.limitbreak.csv", "LimitBreakTraits" },
            // Not declared by any schema's "Files this toggle gates:" block.
            // gen_teampl_labels.py generates this file from teampl.override
            // merged over teampl.table, which is Progression's own data, so it
            // belongs to the Progression slice. Ungated, it would give a stock
            // award with a label that disagrees, and nothing would log it.
            { "MissionPowerLevelModel.generated.json", "Progression" },
            { "RuleModel.csv",              "RuleModel" },
            { "TalentModel.aex.csv",        "TalentsAEX" },
            { "TalentModel.ck.csv",         "TalentsCyberKnight" },
            { "TalentModel.cs.csv",         "TalentsCS" },
            { "TalentModel.dp.csv",         "TalentsDronePilot" },
            { "TalentModel.face.csv",       "TalentsFace" },
            { "TalentModel.gs.csv",         "TalentsGunslinger" },
            { "TalentModel.hkr.csv",        "TalentsHacker" },
            { "TalentModel.sc.csv",         "TalentsSawbones" },
            { "TalentModel.sn.csv",         "TalentsSniper" },
            { "TalentModel.sol.csv",        "TalentsSoldier" },
            { "TalentModel.vg.csv",         "TalentsVanguard" },
            { "TalentModel.wg.csv",         "TalentsWraith" },
            { "TalentModel.wm.csv",         "TalentsWarMachine" },
            { "consumables-chems.csv",      "ConsumablesChems" },
            // The nine subsystem settings files (implants-global.json is below).
            // Read by ConfigDoc, not by Overlays. See the note at the head of
            // this table.
            { "difficulty.json",            "Difficulty" },
            { "elapse.json",                "Elapse" },
            { "fatigue.json",               "Fatigue" },
            { "missions.json",              "MissionRewards" },
            { "modelrules.json",            "ModelRules" },
            { "powerlevel.json",            "PowerLevel" },
            { "rewardcurve.json",           "RewardCurve" },
            { "selfcheck.json",             "SelfCheck" },
            { "teampl.json",                "Progression" },
            { "consumables-devices.csv",    "ConsumablesDevices" },
            { "consumables-grenades.csv",   "ConsumablesGrenades" },
            { "consumables-matrix.csv",     "ConsumablesMatrix" },
            { "consumables-medical.csv",    "ConsumablesMedical" },
            { "consumables-sploitkits.csv", "ConsumablesSploitkits" },
            { "cyberweapons-claws.csv",     "CyberweaponsClaws" },
            { "cyberweapons-lasers.csv",    "CyberweaponsLasers" },
            // Twelve spawn pools, not thirteen. MonsterGroupId 500 (the Corp
            // shared pool) is fielded only by Demo Corp, whose
            // FactionModel.ProcGenSelect is 0, so no generated mission builds
            // it and gen_spawn_weights.py writes no file for it. See
            // schema/spawnweights.schema.json and docs/tuning-enemies.md.
            { "MonsterGroupMemberModel.spawn-corp-a.csv", "SpawnWeights" },
            { "MonsterGroupMemberModel.spawn-gang.csv", "SpawnWeights" },
            { "MonsterGroupMemberModel.spawn-syndicate.csv", "SpawnWeights" },
            { "MonsterGroupMemberModel.spawn-corp-c.csv", "SpawnWeights" },
            { "MonsterGroupMemberModel.spawn-fsc.csv", "SpawnWeights" },
            { "MonsterGroupMemberModel.spawn-bravestar.csv", "SpawnWeights" },
            { "MonsterGroupMemberModel.spawn-warnerbraun.csv", "SpawnWeights" },
            { "MonsterGroupMemberModel.spawn-ultratek.csv", "SpawnWeights" },
            { "MonsterGroupMemberModel.spawn-matsumoto.csv", "SpawnWeights" },
            { "MonsterGroupMemberModel.spawn-mckellen.csv", "SpawnWeights" },
            { "MonsterGroupMemberModel.spawn-jupiter.csv", "SpawnWeights" },
            { "MonsterGroupMemberModel.spawn-kemco.csv", "SpawnWeights" },
            { "implants-global.json",       "ImplantsGlobal" },
            { "implants-slot01.csv",        "ImplantsSlot01" },
            { "implants-slot02.csv",        "ImplantsSlot02" },
            { "implants-slot03.csv",        "ImplantsSlot03" },
            { "implants-slot04.csv",        "ImplantsSlot04" },
            { "implants-slot05.csv",        "ImplantsSlot05" },
            { "implants-slot06.csv",        "ImplantsSlot06" },
            { "implants-slot07.csv",        "ImplantsSlot07" },
            { "implants-slot08.csv",        "ImplantsSlot08" },
            { "implants-slot09.csv",        "ImplantsSlot09" },
            { "implants-slot10.csv",        "ImplantsSlot10" },
            { "implants-slot11.csv",        "ImplantsSlot11" },
        };

        // ---- binding ----------------------------------------------------------

        /// <summary>Bind every declared key and say what the .cfg answered.
        ///
        /// Called from Plugin.Load ABOVE the [General] Enabled bail-out, so the
        /// file BepInEx writes carries every key on every launch, including one
        /// where the mod is switched off. See the header on why.
        ///
        /// Returns the [General] Enabled entry, which is the one key with its
        /// own section and the one the caller bails out on.</summary>
        internal static ConfigEntry<bool> Init(ConfigFile config)
        {
            if (ran) return master;
            ran = true;

            var unknownKeys = new List<string>();

            foreach (var def in Binds.All)
            {
                // Every key in the table is a bool and the generator has no
                // other type for a slice toggle. A non-bool is a defect in
                // the schema, not a configuration a player can reach, so it is
                // named rather than skipped.
                if (def.ValueType != typeof(bool))
                {
                    Plugin.Log.LogError("Slices: \"" + def.Id + "\" is declared "
                        + def.ValueType.Name + " in Plugin.Binds.g.cs, not Boolean. It is NOT "
                        + "bound, so BepInEx writes no line for it and nothing reads it. Fix the "
                        + "schema and re-run scripts/gen_binds.py. Treated as ON for this "
                        + "launch, because nothing read it.");
                    gates[def.Id] = Gate.Unknown;
                    unknownKeys.Add(def.Id);
                    continue;
                }

                try
                {
                    var entry = Binds.Bind<bool>(config, def.Section, def.Key);
                    if (def.Section == "General" && def.Key == "Enabled") master = entry;
                    gates[def.Id] = entry.Value ? Gate.On : Gate.Off;
                }
                catch (Exception e)
                {
                    // NOT "off". Nobody looked (AGENTS.md).
                    gates[def.Id] = Gate.Unknown;
                    unknownKeys.Add(def.Id);
                    Plugin.Log.LogError("Slices: could not bind \"" + def.Id + "\": "
                        + e.GetType().Name + ": " + e.Message + ". That is NOT the same as the "
                        + "key being false — nothing read it — so this slice is treated as ON "
                        + "for this launch rather than silently turned off.");
                }
            }

            Declared = Binds.All.Length;
            OnCount = gates.Values.Count(g => g == Gate.On);
            OffCount = gates.Values.Count(g => g == Gate.Off);
            UnknownCount = gates.Values.Count(g => g == Gate.Unknown);

            // THE SUMMARY LINE. It names the three outcomes separately and
            // names every key that is not On, because a line reporting only a
            // total cannot tell "off" from "there were none" (AGENTS.md). The
            // Off list is what a later "skipped" line is checked
            // against; the Unknown list is what says the instrument could not
            // look.
            var off = gates.Where(kv => kv.Value == Gate.Off)
                           .Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();

            var line = "Slices: " + Declared + " key(s) declared in Plugin.Binds.g.cs, "
                     + (Declared - UnknownCount) + " read from ckf.hardmode.cfg — "
                     + OnCount + " on, " + OffCount + " off, " + UnknownCount + " unreadable."
                     + (off.Count == 0 ? " Nothing is switched off."
                                       : " Off: " + string.Join(", ", off) + ".")
                     + (unknownKeys.Count == 0 ? ""
                                       : " Unreadable: " + string.Join(", ", unknownKeys)
                                       + " — see the error(s) above.");

            if (UnknownCount > 0) Plugin.Log.LogError(line);
            else Plugin.Log.LogInfo(line);

            if (master == null)
                Plugin.Log.LogError("Slices: [General] Enabled was not bound. The master switch "
                    + "is the one key that has to work when everything else on disk is broken; "
                    + "the mod runs as if it were true this launch.");

            return master;
        }

        private static ConfigEntry<bool> master;

        // ---- reading a gate ---------------------------------------------------

        /// <summary>The gate for one slice key, named without its section:
        /// Of("Fatigue") reads [Slices] Fatigue.</summary>
        internal static Gate Of(string key)
        {
            Gate g;
            if (gates.TryGetValue(Section + "." + key, out g)) return g;

            // Init has not run, or the key is not in the generated table. Both
            // are defects in this assembly rather than configurations, and both
            // are "could not look".
            Plugin.Log.LogError("Slices: no gate for \"" + Section + "." + key + "\". Either "
                + "Slices.Init has not run yet or scripts/gen_binds.py does not declare that "
                + "key. Treated as ON for this launch.");
            return Gate.Unknown;
        }

        /// <summary>True unless the gate is explicitly false. Unknown is ON —
        /// see the header.</summary>
        internal static bool On(string key)
        {
            return Of(key) != Gate.Off;
        }

        /// <summary>The sentence a subsystem logs when its gate is off. One
        /// wording, so every subsystem's off-line names the same file and the
        /// same key.</summary>
        internal static string OffBecause(string key, string consequence)
        {
            return "[" + Section + "] " + key + " is false in ckf.hardmode.cfg — " + consequence;
        }

        // ---- the retired JSON gates -------------------------------------------

        /// <summary>Report an "enabled" key still sitting at the root of a
        /// subsystem's settings file.
        ///
        /// The subsystem gates are in ckf.hardmode.cfg. The retired key is
        /// still PARSED, so a file carrying it keeps loading instead of being
        /// refused for a key that maps to no member. It is not read, and
        /// nothing branches on it: it is a retired key, not a second gate.
        ///
        /// A retired key that is reported by nothing is the silent failure the
        /// unknown-key buckets exist to prevent, and a retired key whose value
        /// is FALSE is worse than that — the player switched something off and
        /// it is ON. That case gets its own sentence.</summary>
        /// <param name="value">null when the file does not carry the key.
        /// </param>
        internal static void ReportRetiredGate(string subsystem, string section,
                                               string sliceKey, bool? value)
        {
            if (value == null) return;

            var head = subsystem + ": " + ConfigDoc.Where(section)
                     + " carries \"enabled\": "
                     + (value.Value ? "true" : "false") + ". That key is RETIRED and is not "
                     + "read. The gate is [" + Section + "] " + sliceKey
                     + " in ckf.hardmode.cfg, which is "
                     + (Of(sliceKey) == Gate.Off ? "false"
                        : Of(sliceKey) == Gate.On ? "true" : "unreadable") + ".";

            if (!value.Value && Of(sliceKey) != Gate.Off)
                Plugin.Log.LogError(head + " YOUR SETTING HAS NOT CARRIED OVER: you had this "
                    + "subsystem switched off in the JSON and it is ON this launch. Set ["
                    + Section + "] " + sliceKey + " = false in ckf.hardmode.cfg to switch it "
                    + "off again, then delete the \"enabled\" line from that file.");
            else
                Plugin.Log.LogWarning(head + " Deleting the line changes nothing.");
        }

        // ---- the per-file verdict ---------------------------------------------

        /// <summary>What to do with one file in ckf.hardmode.d, decided BEFORE
        /// the file is opened.</summary>
        internal sealed class Verdict
        {
            /// <summary>False only when a slice claims this file and its gate
            /// is explicitly false.</summary>
            internal bool Open;
            /// <summary>The slice key that claims the file, or null when no
            /// slice does.</summary>
            internal string SliceKey;
        }

        /// <summary>The verdict for one overlay filename. Called once per file,
        /// before the read. A file no slice claims is OPENED — turning the
        /// enemy gear overlays off here would be a silent tuning change — and the
        /// caller counts and names them so "nothing claims this" is never
        /// indistinguishable from "a slice claims it and it is on".</summary>
        internal static Verdict VerdictForOverlay(string fileName)
        {
            string key;
            if (fileName == null || !OverlayOwner.TryGetValue(fileName, out key))
                return new Verdict { Open = true, SliceKey = null };

            return new Verdict { Open = Of(key) != Gate.Off, SliceKey = key };
        }
    }
}
