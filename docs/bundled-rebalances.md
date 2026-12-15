# Workshop content and older bundles

Install Workshop items separately. The Hard Mode plugin no longer loads native
packages. Authors can [export Workshop changes](../gui/README.md#export-workshop-mods-to-modkit-uploader)
or [prepare Enemy Difficulty](../gui/README.md#enemy-armors) in the editor.

## Coordination tooltips

Player Balance exports English descriptions for Field and Digital Coordination.
The opening states the base Token gain. The next sentence uses the effect list
that `TalentModel.DescribeInternal` supplies as `{1}`. The base effect describes
the base Leverage limit so the sentence is complete even without upgrades.
Learned or previewed upgrades join that list in the game's order.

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

Metabolize uses the shipped tooltip. The game locale includes
`Job.Adjustments.Duration.Short` and `Job.Adjustments.ConsumeChance.Short`
for duration and the chance to preserve a Combat Drug. [measured in
`Official/en-US.json`]

`JobNode` rows 16200 and 16202 each add one Turn of duration. Rows 16203 and
16204 each add 25 to `TalentCount`. `GameDb.ReadGameCharacterTalentAdjustmentTotals`
sums both columns, and `OnEvent_TurnCommand_Talent` uses the adjusted count as
the percentage roll to preserve a Combat Drug. [measured] See `Official/data.db`
and the shipped `GameAssembly.dll` identified above.

## Historical bundle verification

For older installations only, `scripts/make_release.py --check-legacy-bundles`
checks receipts and `scripts/prepare_workshop.py --check` compares payloads.
The maintainer harness in `tests/bundled-rebalances` exercises the old loader.

[measured] `Logs/HardMode-bundled-startup-20261102.log`, rows 528–529,
records both bundled entries supplied to the native list.
`Logs/HardMode-bundled-startup-Player-20261102.log`, rows 150–206, records
both SQL transactions committed and both locale files loaded from the bundled
folders. This was a main-menu startup with both Workshop copies inactive; no
campaign was loaded. Mission behavior remains subject to the Workshop packages'
documented in-game acceptance checks.
