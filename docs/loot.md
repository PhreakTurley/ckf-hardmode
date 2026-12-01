# Loot

Use this page to trace mission-loot rows, Matrix file sets, and the safehouse
token-inject families. Mission payment is a separate path documented in
[`mission-rewards.md`](mission-rewards.md). Rule-engine row editing is documented
in [`rule-engine.md`](rule-engine.md) and [`overlays.md`](overlays.md).

## What to look for on a job

[measured] Lockers are where you find ready-to-use weapons, armor, weapon
attachments, consumables and CredChips. They can also hold blueprints and
files. Matrix hosts add more chances at files, accounts and blueprints.
The job rolls its loot when it appears. A higher difficulty setting makes
enemies or host defenses stronger. Loot uses mission Power Level before
those difficulty adjustments. Gold Key rooms open up extra lockers that
often have higher-tier slots.

### Gear as Power Level rises

[measured] These are named items from the ordinary locker pools. The number
in the first column is the level printed on the item. The job's target,
map and loot rolls determine which of these can show up on a particular
run. Some lockers can draw gear above the job's own level.

| Item PL | What appears in the pool |
|---|---|
| 1–3 | Jaguar Lightsuit at PL 1, Mindscape Silencer and StreetDragon assault rifle at PL 2, and the Legendary Omaha Rifle at PL 3 |
| 4–5 | Nimbus X-Sheathe stealth armor, Malloy Silencer and Legendary Neo Razor at PL 4. Bunker Series heavy armor and the Daystar Silencer at PL 5 |
| 6 | Legendary RX-77 Matchmaker urban assault rifle, Bunker Series 2X heavy armor and Wolfram Longshot optic. Ordinary loose attachments top out here |
| 7–8 | MATS Toughsuit and the Berserker Blade at PL 7. Legendary light, stealth and heavy armor at PL 8, including Haze Lattice |
| 9–10 | SplinterShot XT sniper rifle at PL 9. ScopeTek Headshot sniper rifle and Legendary Warframe Suit at PL 10. PL 10 plans include Armor Pen 3, a bonus you can build permanently into a weapon when crafting it |

[measured] The same general-use blueprint enters corporate Matrix loot
earlier. A PL 6 RX-77 Matchmaker plan can appear on a PL 5 corporate job,
a PL 6 military security job, or a PL 8 gang or syndicate job. For the
PL 8 Haze Lattice plan, those thresholds are PL 7, 8 and 10. For a
faction-specific plan, target its owner. For example, the PL 6 EagleSight
assault rifle plan can enter Warner-Braun's ordinary Matrix loot at
mission PL 5. These levels give the plan a chance to appear.
[How Matrix hosts stock loot](matrix-hacking.md#loot-quality)

### Source Code starts at PL 6

[measured] Starting at mission PL 6, ordinary corporate hosts can yield
Source Code parts, including KEMCO Salvage hosts. Each set takes three
parts. Cold Storage upgrade level 2 lets you mint the set, and the
completed file can create a cyberdeck program or be sold. The six sets
yield Nuke I (FAS), Nuke II (FAS), Nuke II (HOT), Attack III (FAS),
Threaded Quantum Compressor and Dragline I. Nuke II (FAS) has no regular
market service in the shipped data.

### What each target is good for

| Target | What makes its loot valuable |
|---|---|
| Military security, such as Brave Star and Arrowhead | More ready-to-use weapons, armor and attachments, plus CredChips. Military invoice files VI–X mint into MilSec Invoices Gamma, with a $165k base value |
| Megacorps, such as Warner-Braun and UltraTek | Earlier high-level Matrix blueprints, corporate research files, and Source Code at PL 6. A Q-Anomaly Report has a $50k base value. Research Reports IV–VI mint into Research Compendium Alpha at $160k base |
| Gangs and syndicates, such as Blue Ox and Que Milieu | Lockers favor street drugs and smaller CredChips in their basic mix. Their ordinary Matrix files top out at $24k base, but UKF Fight Sims I–IV mint into UKF Combat Library at $120k base. Their bank accounts reach $18k base, close to the $17k corporate ceiling |
| KEMCO Salvage | The ordinary salvage files have $8k–$14k base values. Salvage Maps I–IV mint into Master Salvage Map at $65k base. Source Code and earlier Matrix blueprints still follow the corporate rules |

[measured] File and account amounts above are base values. Item PL, rarity
and buyer terms affect the sale price. Cold Storage upgrade levels 2, 5
and 7 unlock minting for three-, four- and five-piece sets, respectively.
[Trese Brothers' loot rebalance](https://steamcommunity.com/games/1021210/announcements/detail/580514905803724097)

[Sources for gear, Source Code and file values](#gear-and-file-evidence)

## Mission generation

The native findings are [measured] from the Windows `GameAssembly.dll` in
Steam build 27018064. Static rows come from the developer's
[content database](static-data.md), `Official/data.db`. The campaign examples
come from the September `sheets/raw-save` capture.

| Table | Database | Holds |
|---|---|---|
| `MissionLootModel` | DataDb | Candidate rows keyed by `MissionLootId`, grouped by `LootGroupId` |
| `LootBoxDataModel` | DataDb | Box placement, map box ID, box type, four assignment slots and an optional loot ID |
| `LootBoxAltPathDataModel` | DataDb | Alternate-path box membership by map GUID and box ID |
| `GameMissionLootModel` | GameDb | Generated locker contents by mission, room and box |
| `GameMatrixHostFileModel`, `GameMatrixHostAccountModel`, `GameMatrixHostBlueprintModel` | GameDb | Generated contents by host and node |

The `LootAssignmentType` enum is Red Key (1), Blue Key (2), Gold Key (3),
Random Tier 1 (4), Exact (5), None (6), Random Tier 2 (7), Random Tier 3 (8)
and Random Tier 4 (9). These are assignment slots on a box placement.

[measured] For procedural jobs, `MissionFactory.ProcGenerateLootLists` builds
the room's requests. `ProcessMissionRequest` resolves the pools, matches
placements on the selected map and path, and persists the contents. Opening a
locker reads its existing rows through `BasicLootBox.GetLootBoxItems` and
`GameDb.ReadGameMissionLootsByLootBox`. Trese Brothers also confirmed that
jobs generated before a loot-table update keep their existing loot.
[Developer confirmation](https://steamcommunity.com/app/1021210/eventcomments/4522262793490092735/#c4522263004097452180)

### Faction affinity

[measured] The ordinary physical recipe branches on the opposing faction's
`FactionClass`. For example, the Tier 1 corporate branch requests corporate
files (3000, 3003), nano items (1009, with a +2 PL offset), CredChips (4000)
and NBS (5002). The criminal branch requests criminal files (3001, +1),
street drugs (1003, +1), lower-denomination CredChips (4001) and NBS (5001).
These are inputs to the tier pool. The box's assignment slots draw from that
pool. Evidence is `MissionFactory.ProcGenerateLootListsFromProcGenRequest`
and `ProcGenerateLootLists`, `FactionModel` rows 4 and 15, and the named
`MissionLootModel` groups. The developer's faction rebalance gives a
separate Milsec example with more ready-to-use gear and fewer blueprints.
[Trese Brothers' loot rebalance](https://steamcommunity.com/games/1021210/announcements/detail/580514905803724097)

### Power Level and rarity

- [measured] A group request looks up `PowerLevelUnscaled +
  MissionLootRequestModel.PowerLevelOffset`, with the lookup ceiling clamped
  to 0–10. For the initial lookup, the candidate band is as follows. Rows
  with `MissionLootModel.PowerLevel = 0` are always eligible for that group.
  Evidence is `MissionFactory.ProcessMissionRequest` and
  `DataDb.ReadMissionLootsByGroup`.

  | Lookup PL after applying the group offset | 0–1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |
  |---|---|---|---|---|---|---|---|---|---|---|
  | Initial candidate PL band | 0–1 | 0–2 | 1–3 | 2–4 | 2–5 | 3–6 | 4–7 | 5–8 | 6–9 | 6–10 |

- [measured] On a sparse pool, the factory retries the same group with a
  wider window, which can lower the floor. Room Tier 1 retries at three rows
  or fewer. The Room Tier 3 and Tier 4 group paths retry on an empty pool.
  The November capture logged nine retries for group 2000. Evidence is
  `MissionFactory.ProcessMissionRequest`, `DataDb.ReadMissionLootsByGroup`,
  and `Logs/Nov29.txt` lines 4057–4065.
  [Trese Brothers' high-PL loot update](https://steamcommunity.com/games/1021210/announcements/detail/571520933631623654)
- [measured] `MissionLootModel.Rarity` controls a candidate's weight in the
  physical tier rollers. The weights are 6 at rarity 0, 3 at rarity 1, 2
  at rarity 2 or 3, and 1 otherwise. File candidates enter those rollers
  at weight 3. The rollers key on candidate position, so two otherwise
  identical rows contribute twice the initial weight of one where both
  enter the roller. Evidence is `MissionFactory.ProcessMissionRequest`
  and `CalculateLootWeightFromRarity`.
- [measured] A physical file gets a fresh rarity roll and its own item PL
  from unscaled mission PL `P`. The ordinary roll is
  `max(1, floor(0.75P) + d(floor(0.25P)))`, with zero added for a
  zero-sided die. At mission PL 7 that gives file PL 6. The file's stored
  faction is the opposing faction. Evidence is
  `MissionFactory.FinalizeMissionLootModel`, `MathUtil.RollWeightedHeavy`
  and `MathUtil.RollRarity`.

### What sets a locker's value

[measured] The room request supplies the candidate groups and, for Tier 3
and Tier 4 group requests, the number of picks. The map supplies compatible
slots. Boxes can carry several entries because the factory processes up to
four assignment slots per box. It also has a pass for placing leftover
Tier 3 and Tier 4 picks. A missing tier slot can leave authored loot without
a matching box. Evidence is `MissionFactory.ProcessMissionRequest`,
`LootBoxDataModel`, and `Logs/Nov7f.txt` line 420.

[measured] CredChip group 4001 contains $1k, $5k and $10k. Group 4002
contains $5k, $10k and $25k. Group 4003 contains $10k, $25k, $50k and
$100k. All those rows have PL 0. At victory the Credits branch pays the
row's `LootKey` directly. The File branch uses the key as a `MatrixFileId`
and stores ordinary files in the same model as Matrix downloads. File PL
and rarity enter the Cold Storage base price. Evidence is
`MissionLootModel` rows 406–415, the `CredChip.Name.*` locale keys,
`View_MissionRoomVictoryReward.UpdateLoots` and
`GameFileDownloadModel.CalculateBasePrice`.
[Cold Storage pricing](matrix-hacking.md#loot-quality)

### Gold Key areas

[measured] `GoldKeyLootBox` is the map box type. The `GoldKey` assignment
enum is a separate slot for the key item. The static data has 47 Gold Key
boxes across 16 map GUIDs, with 2–4 authored boxes on each. The primary
assignment slots are:

| Box type | Tier 1 | Tier 2 | Tier 3 | Tier 4 | Red or Blue Key |
|---|---:|---:|---:|---:|---:|
| Basic, 478 boxes | 245 | 123 | 63 | 40 | 7 |
| Gold Key, 47 boxes | 11 | 9 | 13 | 14 | 0 |

[measured] The factory places a stage's explicit `RoomLootStoryRandom`
entries in Gold Key boxes when those boxes are available. There is also
Gold-specific handling for Tier 3 picks. If the Tier 3 roller returns one
of the key-item rows 1–3 for a Gold box, that slot skips it. The leftover
Tier 3 pass sends those key rows to basic boxes when a compatible one is
available. Ordinary files inside Gold lockers still go through
`FinalizeMissionLootModel` and its normal file rarity roll. Evidence is
`MissionFactory.ProcessMissionRequest`, its Gold-box predicate, and
`MissionLootModel` rows 1–3.

[measured] In the captured PIANO RUN, Gold box 9 on River Street Bridge
contained a Common (rarity 0) Underworld Analysis file at PL 6. The join is
`GameMissionLootModel` row 1851 to `GameMissionRoomModel` row 131,
`RoomTypeModel` row 119 and `LootBoxDataModel` row 290 at map GUID
`8e8b23d9`. The shipped locale describes pre-mission Leverage as the
route to the Gold Key. Trese Brothers described Common loot in these boxes
as unintended and has shown that a Gold Key area can also contain a
Matrix host. Evidence for access is
`Official/en-US.json`, `Mission.Doors.GoldKey.LeverageRule`.
[Developer response on Common drops](https://steamcommunity.com/app/1021210/discussions/0/845132622315295371/#c845132622315298684)
[Hovertruck Repair Depot announcement](https://steamcommunity.com/games/1021210/announcements/detail/505066838869148161)

### Physical loot versus Matrix hosts

| | Physical locker | Matrix host |
|---|---|---|
| Ordinary pool | Room tier and faction-class recipe, drawing from `MissionLootModel` | Host and node type, drawing from faction-appropriate file/account groups and lootable blueprints |
| Stocking | Physical gear, consumables, CredChips, NBS, file chips and blueprints | File, account and blueprint slots, plus authored or supplemental placements |
| Item PL | Group offset changes eligibility. Physical files get a separate PL roll | Ordinary files and accounts use the same unscaled PL roll as physical files. Blueprint rows carry their own PL |
| Specific faction | Physical file provenance is set from `AgainstFactionId` | Ordinary blueprints allow `BlueprintModel.Faction = 0` or the exact `AgainstFactionId` |

- [measured] For ordinary Matrix files, corporate classes 1 and 2 use file
  group 1, with KEMCO using group 5 instead. Both corporate paths share
  the [Source Code unlock](#source-code-starts-at-pl-6). Criminal classes 4 and 5
  use group 3. Milsec class 3 draws from groups 2 and 4. The ordinary
  Matrix blueprint cap is unscaled PL +1 for corporate classes 1 and 2
  and −2 for criminal classes 4 and 5, clamped to 1–10 for those branches.
  Evidence is `MatrixFactory.ProcessMatrixRequest`, `BuildFileRoller`,
  `BuildAccountRoller`, `BuildBlueprintRoller`,
  `DataDb.ReadBlueprintsByPowerLevel`, and `FactionModel` rows 4, 7, 15
  and 16. [Matrix node stocking and sale prices](matrix-hacking.md#loot-quality)
- [measured] ALLEYWAY CALL had unscaled PL 9 and scaled PL 18. Its basic
  box 4 and Matrix host 137 both held Research Report IV at PL 8. The
  physical copy was rarity 1 and the host copy was rarity 0. Evidence is
  `GameMissionModel` row 118, `GameMissionRoomModel` row 136,
  `GameMissionLootModel` row 1904, `GameMatrixHostModel` row 137,
  `GameMatrixHostFileModel` row 791, `LootBoxDataModel` row 105,
  `MissionLootModel` row 3013 and `MatrixFileModel` row 74.

The campaign capture establishes stored outcomes. Its table sweep retains
observed rows, with no roll-by-roll trace or repeated sample of otherwise
identical Gold Key and ordinary locker assignments. A universal Gold Key
value multiplier or observed drop rate remains [unverified] in this capture.

### Gear and file evidence

- Locker examples join `MissionLootModel.LootKey` to the appropriate
  equipment table. The weapon examples are loot rows 101002, 102012,
  105010, 105017, 106009, 106015 and 106016. The armor examples are rows
  90012, 90063, 90121, 90305, 90309, 90310 and 90314. The attachments
  are rows 70037, 70049, 70056 and 70140. Ordinary attachment group 8000
  and the regular attachment blueprint group 60000 both end at PL 6.
  Loot row 1895 points to the PL 10 Armor Pen 3 intrinsic blueprint.
  The rule for using it is `Crafting.WeaponMod.BlueprintIntrinsic.Rule`
  in `Official/en-US.json`.
- The ordinary Matrix examples are `BlueprintModel` rows 102012
  (RX-77 Matchmaker), 309211 (Haze Lattice) and 101013 (EagleSight).
  Their eligibility uses `MatrixFactory.BuildBlueprintRoller` and
  `DataDb.ReadBlueprintsByPowerLevel`. The query samples a limited
  number of plans before the exact-faction filter.
- In `MatrixFactory.BuildFileRoller`, KEMCO and the other corporate
  factions share the unscaled PL >5 Source Code branch. The six
  `MatrixFileSetModel` rows are 3, 18–20 and 30–31. Each output's
  `MatrixFileModel.FileActionTypeId` creates a program. Nuke II (FAS) is
  `CyberdeckProgramModel` row 52 with `ServiceOptionId = -1`.
- File prices are in `MatrixFileModel` rows 37, 77, 1006, 1007, 1009
  and 1011. File-set recipes are rows 7, 8, 10 and 12 of
  `MatrixFileSetModel`. Ordinary account ceilings come from
  `MatrixFactory.BuildAccountRoller` and
  `BankAccountModel` groups 1 and 3. The Cold Storage limits are
  `SafehouseModuleModel` rows 25, 28 and 30 and
  `GameSafehouseModel.GetMaximumFilesetSize`.

## Loot group IDs

[measured] The shipped `MissionLootModel` has 186 distinct group IDs.
The capture's `_id_constants.csv` names 48 `MissionLootGroupIds` and
14 `MatrixMissionLootGroupIds`.

| Family | Ids |
|---|---|
| Items | `ItemMedical` 1000, `ItemCorporateTech` 1001, `ItemStreetGrenades` 1002, `ItemStreetDrugs` 1003, `ItemNano` 1009 |
| Credits and currency | credit chips 4000–4003, `SkyriseInfluenceChips` 4004, NBS cubes 5000–5002 |
| Gear | `Armor` 6000, `WeaponMod` 8000, `Weapon` 100000 |
| Rewards and blueprints | `BlacksiteRewards_*` 9000–9045; blueprint groups (2000-series, 40001–40011, 50000, 60000/60001) |

The Matrix and V-Chip groups:

| Id | Class | Name | Kind |
|---|---|---|---|
| 3000–3003 | `MissionLootGroupIds` | `FilesCorp`, `FilesCriminal`, `FilesCriminalFinancial`, `FilesCorpTechnoReports` | Faction files |
| 21001 | `MatrixMissionLootGroupIds` | `SyndicateMatrixHost` | Story Matrix host |
| 22001 / 23001 | `MatrixMissionLootGroupIds` | `CubeRunMatrixLootRoom1` / `2` | Story Matrix host |
| 24001 / 25001 | `MatrixMissionLootGroupIds` | `M_CarnivoreRoom1` / `2` | Declared, no rows |
| 26001 / 27001 | `MatrixMissionLootGroupIds` | `M_LoopholeHost1` / `2` | Story Matrix host |
| 28001 / 28002 | `MatrixMissionLootGroupIds` | `SibSalvCargo` / `SibSalvPrison` | Story Matrix host |
| 29000 | `MatrixMissionLootGroupIds` | `ProcGenCorp` | Proc-gen Matrix host |
| 30000–30002 | `MatrixMissionLootGroupIds` | `SafehouseTokenInjectFiles1`–`3` | Hacking Station tiers 1–3 |
| 30003 | `MatrixMissionLootGroupIds` | `SafehouseTokenInjectFilesVChips` | Hacking Station, set files |
| 30004 | `MissionLootGroupIds` | `SkyriseVChips` | Field Ops loot box, set files |

- 30003 and 30004 have identical contents (39 rows each).
- The 30000-series tiers match the Hacking Station's `TokenLevel` 1–3 in `SafehouseModuleModel`. The Hacking Station is the only `MatrixConnect = 1` module; it generates 2–9 tokens at 40→16 turns each.

## Matrix file sets (V-Chips)

This section works through Paula Law's and Dr. Ocular's Parts I–V. All eight splicer chips use the same mechanism, but not all of them are five-part sets.

### Layer 1: the part files (`MatrixFileModel`)

| MatrixFileId | Name | MinimumPowerLevel | FileSize | FilePrice |
|---|---|---|---|---|
| 149–153 | Paula Law's V-Chip Part I–V | 2, 3, 4, 4, 4 | 75–175 | 8–24 |
| 154–158 | Dr. Ocular's V-Chip Part I–V | 2, 3, 4, 4, 4 | 75–175 | 8–24 |

- All ten have `FileTypeId = 2` (`RegularFiles`) and `FileGroupId = 9` (`MatrixFileGroupIds.VChips`).
- Group 9 holds exactly 36 part files: groups 30003/30004 have 39 rows each, and 3 of those are duplicated Samdara Parts I–III.

### Layer 2: the set (`MatrixFileSetModel`)

| MatrixFileSetId | Parts | FileOutputId |
|---|---|---|
| 36 | 149–153 | 1035, Paula Law's V-Chip |
| 37 | 154–158 | 1036, Dr. Ocular's V-Chip |

- The output file has `FileActionTypeId = 2` (`CreateContactVCard`), which unlocks the splicer contact.
- The eight completed chips (1026, 1027, 1031–1036) are in no loot group. Compiling the set is the only way to get one.

### Layer 3: how parts drop

**(a) Mission loot tables.** Each chip has five `MissionLootModel` rows in each of five groups. Every row has `PowerLevel = 0` and `Rarity = 0`, so once a group is rolled, a part can drop at any mission power level.

| LootGroupId | Paula MissionLootIds | Ocular MissionLootIds |
|---|---|---|
| 30000 | 30616–30620 | 30608–30612 |
| 30001 | 30511–30515 | 30503–30507 |
| 30002 | 30548–30552 | 30563–30567 |
| 30003 | 6030–6034 | 6035–6039 |
| 30004 | 6069–6073 | 6074–6078 |

**(b) Matrix placement.** [measured] When the mission factory places a loot-list
file in a Matrix node, it raises the generated file's PL to at least
`MatrixFileModel.MinimumPowerLevel`. That floor is PL 2 for Part I, PL 3 for
Part II, and PL 4 for Parts III–V. Evidence: native
`MissionFactory.TryToPlaceLootListInMatrixNodes` and `MatrixFileModel` rows
149–158. See [Matrix hacking](matrix-hacking.md#loot-quality) for ordinary
node stocking.

### Availability across loot groups

| Chip | Loot groups |
|---|---|
| Dr. Samdara's | 3001, 30000–30004 |
| Goldstax's | 3002, 30003, 30004 |
| Splicer Mina | 3002, 30003, 30004 |
| Dr. Sevenfold's | 3003, 30000–30004 |
| Dr. Keros' | 3001, 30000–30004 |
| Vanta Drip's | 29000, 30000–30004 |
| Paula Law's | 30000–30004 |
| Dr. Ocular's | 30000–30004 |

Paula's and Ocular's chips are the only two with no themed group (no faction
file list and no story Matrix host). In the dumped rows, they are reachable only
through the safehouse and V-Chip groups [measured].

### Rule-engine levers

1. Add `MissionLootModel` rows (`LootTypeId = 3`, `LootKey` 149–158) to an existing group. For example, adding them to 3001 gives the same criminal-file exposure Keros and Samdara have.
2. Duplicate candidate rows to increase their pool weight. Groups 30003/30004 already contain repeated Samdara entries.
3. Raise `PowerLevel` to change candidate eligibility. Raising `Rarity` only changes weight in rollers that use the row's rarity.
4. Adjust `MatrixFileModel.MinimumPowerLevel` to change the file PL floor for
   Matrix loot-list placement.
5. Edit `MatrixFileSetModel`. Setting `MatrixFileId4/5` to 0 turns a five-part chip into a three-part chip.

Both drop paths write to per-save `GameDb` tables (`GameMissionLootModel`, `GameMatrixHostFileModel`, `GameFileDownloadModel`).

## Safehouse token injects

Loot-box family, Field Ops Center (`ModuleClassId` 15):

| Token type | In-game title | Effect |
|---|---|---|
| `InjectLootBoxLoot` | Delayed Shipments | Parent; opens a nested menu |
| `InjectLootBoxLootFiles` | Inject Loot Files | More faction files in loot boxes |
| `InjectLootBoxLootFilesVChips` | Inject Set Files | More file-set pieces in loot boxes |
| `InjectLootBoxLootCreds` / `…CredsRich` | Inject Credit Chips / Rich Credit Chips | More CredChips |
| `InjectLootBoxBlueprints` | Blueprint Shipping Error | More blueprints |
| `InjectLootBoxNBS` | Delayed NBS Shipments | More crafting supplies |

Matrix family, Hacking Station (`ModuleClassId` 5):

| Token type | In-game title | Effect |
|---|---|---|
| `InjectMatrixLootFiles` | Inject Matrix Files | Files on Matrix hosts |
| `InjectMatrixLootFileSets` | Inject Matrix Set Files | Set files on Matrix hosts |
| `InjectMatrixLootAccounts` | Inject Matrix Accounts | Financial instruments |
| `InjectMatrixLootFileBlueprints` | Inject Matrix Blueprints | Blueprints |

## Open questions

- [unverified] How the other 26 V-Chip parts divide across the remaining six
  completed chips.
- [unverified] The split by module was read from rule strings and class
  descriptions. No table binds a `TokenPurchaseTypeId` to a `ModuleClassId`.
  The two menus also overlap in play: spending the Face's talent charge in a
  room adds offers to that room, and the Face's Hacking talent tier 4 is
  labelled "Inject Set Files", the loot-box title.

## Related

- [`mission-rewards.md`](mission-rewards.md)
- [`overlays.md`](overlays.md)
- [`rule-engine.md`](rule-engine.md)
