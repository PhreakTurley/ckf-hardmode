# Prepare the combined Hard Mode download

`BundledRebalances.Init` reads the `PlayerRebalance`, `HireEveryone`, and
`EnemyRebalance` switches independently of `ModelRules`. For each enabled package
it checks the SQL and locale hashes in `receipt.json`. Its
`GetSortedModsList` postfix adds an active, process-local entry for the game's
native mod loader.

`BeforeWriteList` removes the synthetic entries from the argument passed to
`WriteToModsListFile`, preserving the caller's list and the player's real mod
selections. An active Workshop copy of any enabled bundled mod blocks the
bundled handoff. Disable the corresponding Workshop copies before using the
bundle. The game's loader applies the bundled entries after other mods, in
Player Rebalance, Hire Everyone, Enemy Difficulty order.

The release enables the three native packages and Slider Widening. Mission
Fatigue, Limit Break Traits, the legacy enemy overlays, and the other slices
are opt-in through the configuration editor.

## Payload preparation

The archive places the packages under the game's config directory.

```text
BepInEx/config/ckf.hardmode.rebalances/
    player/receipt.json
    player/_data/data.sql
    player/_data/en-US.json
    hire/receipt.json
    hire/_data/data.sql
    hire/_data/en-US.json
    enemy/receipt.json
    enemy/_data/data.sql
    enemy/_data/en-US.json
```

Use the [balance editor](../gui/README.md#workshop-player-catalogs) to author
and install the individual Workshop mods locally. For an exact installed-setup
release, stage the installed SQL and English locale files with the live Hard
Mode tuning. Use a new output directory under the ignored `dist/` tree.

From `cmd.exe`:

```bat
cd /d "D:\ckf-data-modding"
python scripts\build_bundled_rebalances.py --config "C:\Program Files (x86)\Steam\steamapps\common\Cyber Knights Flashpoint\BepInEx\config" --capture-installed "C:\Program Files (x86)\Steam\steamapps\workshop\content\1021210" --out "D:\ckf-data-modding\dist\task-tmp\release-config"
```

The staging command uses each package's verifier against Official data, checks
the three packages together in the installed order, and records hashes for the
exact SQL and locale bytes. It reads the live inputs without replacing them.
Pass the staged directory to `make_release.py --config`. The release builder
checks all three receipts again before packaging. Remove the staging directory
after verifying the ZIP.

## Coordination tooltips

Player Balance exports English descriptions for Field and Digital Coordination.
The opening states the base Token gain. The next sentence uses the effect list
that `TalentModel.DescribeInternal` supplies as `{1}`. The base effect describes
the base Leverage limit so the sentence is complete even without upgrades.
Learned or previewed upgrades join that list in the game's order. The same
locale entries serve the Workshop and bundled copies.

The totals are upper bounds on eligible offer changes. Field Ops has ten base
offer paths, three more with Field Coordination 1 and one more with Field
Coordination 5. Hacking has eight base paths and up to one more each from Digital
Coordination 1, 3, 4 and 6. The base use grants one Token, and Field Coordination
5 or Digital Coordination 6 adds one, subject to room capacity. [measured]
The evidence comes from `SafehouseDataManager.ReadModuleTokenOffers`,
`ReadOneShotProgramAdvantageIds`, and `PurchaseModuleTokenOffer` in the shipped
`GameAssembly.dll` with SHA-256
`D0A64E35F40EBC6EFBF970F1A1CC881E6B7C18D6878CBB9054EB7F3EAC57FFB7`.

## Metabolize tooltip

Player Rebalance appends the base duration bonus to the shipped prose in
`JobNode.Desc.16200`. Metabolize's passive overview reads the key without format arguments.
`STEJobTreeTalentUpgradeView.BindDescription` formats `Job.Adjustments.Join.Short`
with that prose, the name of the affected talent group, and a list of supported
adjustments. That list includes AP and omits duration and `TalentCount`.
The talent group name is shared with other Combat Drug descriptions, including
Armwork. The node descriptions render separately from the overview.
Metabolize's prose ends with a TextMeshPro alpha tag that hides the uncolored
group label. The game's stock green and yellow AP highlights restore opacity
for learned and previewed AP. This changes only the Metabolize locale key.
The overview's triggered-effect list reads saved `GameCharacterTalentTrigger`
rows. `GameDataManager.BuildJobNode` writes those rows at training time.
`PlayerDataManager.PopulateSingleTalent` also puts charge-triggered effects on
the playable talent. `PlayerController.AddTalentSelfEffect` can apply them as
separate combat effects, so they are unsuitable as tooltip-only data.

`JobNode` rows 16200 and 16202 each add one Turn of duration. Rows 16203 and
16204 each add 25 to `TalentCount`. `GameDb.ReadGameCharacterTalentAdjustmentTotals`
sums both columns, and `OnEvent_TurnCommand_Talent` uses the adjusted count as
the percentage roll to preserve a Combat Drug. [measured] See `Official/data.db`
and the shipped `GameAssembly.dll` identified above.

## Verification boundary

The native handoff harness is `tests/bundled-rebalances/Harness.csproj` in the
maintainer checkout. It checks active entries, folder resolution, repeated
requests, exclusion from saved mod selections, overlap refusal and corrupt
payload rejection. The existing fatigue harness covers its runtime logic. See the [workflow](workflow.md) for the release gates.

[measured] `Logs/HardMode-bundled-startup-20261102.log`, rows 528–529,
records both bundled entries supplied to the native list.
`Logs/HardMode-bundled-startup-Player-20261102.log`, rows 150–206, records
both SQL transactions committed and both locale files loaded from the bundled
folders. This was a main-menu startup with both Workshop copies inactive; no
campaign was loaded. Mission behavior remains subject to the Workshop packages'
documented in-game acceptance checks.
