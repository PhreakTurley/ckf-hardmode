# Matrix hacking

The host's color is its Security rating. Q-Sec AI is its Response rating.
Procedural generation uses Matrix Power Level for both ratings and for the
starting IC. Ordinary file and account rarity uses a separate roll.

Native findings below are [measured] from the shipped Windows
`GameAssembly.dll` in Steam build 26999301. Table findings use the maintainer's
developer-provided [static data](static-data.md). Names come from its English
locale and the installed game.

## What the host color changes

- [measured] The shipped tutorial presents Gray (formerly Blue), Green, Yellow,
  Orange, Red, and Ultra as the scale for a host's starting defenses. Q-Sec AI
  describes the response to escalation. The HUD's raw `SecurityLevel` values
  are 0 Green, 1 Gray, 2 Yellow, 3 Orange, 4 Red, 5 Ultra. The UI maps raw value
  1 to the locale key ending in `.Blue`, which currently displays Gray.
  Evidence: `Official/en-US.json` keys `Tutorial.Matrix.HostDetails.Text`,
  `MatrixHostSecurityLevel.*`, `MatrixHostResponseLevel.*`, and the native
  `HostDetails.OnSignal_HostConnect` lookup and `RPG.Core.K+X..cctor` arrays.
  [Trese Brothers' original Blue-to-Ultra announcement](https://store.steampowered.com/news/app/1021210/view/6992487606087801601)
- [measured] `MissionFactory.ProcGenerateMatrixSecResponseLevels` rolls the
  rating pair from scaled Matrix PL and applies faction-class limits. For
  example, its raw security roll is 1–3 at PL 6 and 3–5 at PL 9 before those
  limits. The authored `MatrixHostDataModel` supplies its own rating fields.
  Evidence: `MissionFactory.ProcGenerateMatrixHosts` and
  `ProcGenerateMatrixSecResponseLevels`, and `MatrixHostDataModel` rows 1–7.
  [Trese Brothers' Matrix scaling update](https://store.steampowered.com/news/posts/?enddate=1733775385&feed=steam_community_announcements)
- [measured] Color affects what can show up in some node pools. For example,
  the CPU and SPU pool switches at Orange. Its lower-rating branch offers IC
  type 2, and the Orange-and-up branch offers type 3. Some candidates in that
  branch also require a minimum PL. Color can affect starting tally per action
  too. The CPU uses the greater of 1 and raw Security rating. Evidence:
  `MatrixFactory.BuildIceRoller`, `CalculateSecurityTally`, and
  `DataDb.ReadMatrixICDictByPowerLevel`.
- [measured] Q-Sec escalations use a separate weighted deck. The card reader
  filters by deck ID, Power Level, Response rating, Security rating, and alarm
  level. Default deck row 6 requires Power Level 2, Response rating 2, and
  Security rating 3. Evidence: `MatrixFactory.BuildHostResponseRoller`,
  `DataDb.ReadMatrixDeckCards`, and `MatrixDeckCardModel` row 6.
- [measured] Local and host-wide wake actions clear the disabled flag on
  affected IC. They preserve its current and maximum HP. The action handler
  also has code for creating a local or global IC. All shipped spawn cards
  have `CardTypeId = 1`. In this build, the deck builder prepares their IC payload
  and advances to the next card. Its weighted insertion runs on the other
  branch, so those spawn cards stay out of the pool built by that method.
  Evidence: `View_MatrixPlayer.RunPostActionCheckAndSync` actions 1–4,
  `MatrixFactory.BuildHostResponseRoller`, and `MatrixDeckCardModel` rows 1–2,
  13–21 and 100–101. The pool finding comes from the native control flow.

## Starting IC

- [measured] The host template lays out the nodes and can specify the IC on a
  node. For ordinary generated placement, the game takes a count from Matrix
  PL and node type, then draws from a weighted pool for that type. Candidate
  eligibility uses `MatrixICModel.MinPowerLevel`. Security rating changes
  some candidate pools. Each draw removes its entry from that node's roller.
  The count calculation takes its inputs from PL and the node type. Evidence:
  `MatrixFactory.ProcessMatrixRequest`,
  `CalculateIceLoadByNode`, `BuildIceRoller`, and
  `DataDb.ReadMatrixICDictByPowerLevel`.
- [measured] The count starts at 1 for PL 1–3, 2 for PL 4–5, 3 for PL 6–7,
  and 4 for PL 8–10. The node can add 0, 1, or 2 before the count roll.
  For example, Access and Firewall add 0, Data Warehouse adds 1, and CPU,
  SPU and Data Fortress add 2. Whenever the total `N` exceeds 1, the game
  rolls `floor(N/2) + d(floor(N/2))` and caps it at the node's `MaxIC`.
  Here `dN` means a uniform integer from 1 through N. The shipped caps
  for Terminal, Access, CPU and Data Fortress are 0, 3, 4 and 3 respectively.
  Evidence: `MatrixFactory.CalculateIceLoadByNode`,
  `MathUtil.RollWeighted`, and `MatrixNodeTypeModel` rows 1, 3, 4, 8, 11,
  12 and 16.
- [measured] The factory sets initial health and maximum health to the same
  roll. For regular IC at positive Matrix PL `P`, that is `15 + d15 + 5P + d(5P)`.
  Trap IC roll
  `5 + d5 + 5T + d(5T)`, where `T` is 10 at PL 1–2, 9 at PL 3–4,
  8 at PL 5–7, and 7 at PL 8–10. A template can supply a fixed HP override.
  For initial rolls, `ProcessMatrixRequest` gets PL by passing the mission's
  unscaled PL to `GameDifficultyModel.CalculatePowerLevel` with Matrix scaling
  and the cap enabled. Evidence: `MatrixFactory.ProcessMatrixRequest`,
  `BuildIceModel`, `BuildIceRoller`, `CalculateIceHitPoints`,
  `CalculateTrapHitPoints`, and `MathUtil.RollWeighted`.

| Matrix PL | Regular rolled HP | Trap rolled HP |
|---:|---:|---:|
| 3 | 32–60 | 52–100 |
| 5 | 42–80 | 47–90 |
| 10 | 67–130 | 42–80 |

## Loot quality

- [measured] Ordinary node stocking combines template placements with random
  draws. Data and financial nodes draw from file and account groups suited to
  the opposing faction. Manufacturing nodes can draw blueprints, and SPUs
  have a mixed loot path. Random blueprints use a pool of lootable blueprint rows
  capped by unscaled mission PL with a faction-class adjustment. Each blueprint
  carries the PL and rarity authored on its `BlueprintModel` row. Evidence:
  `MatrixFactory.ProcessMatrixRequest`, `BuildFileRoller`,
  `BuildAccountRoller`, `BuildBlueprintRoller`, and
  `DataDb.ReadBlueprintsByPowerLevel`.
- [measured] Supplemental loot lists also use unscaled mission PL for
  per-node placement limits. For data warehouse and financial nodes,
  the limit is 1 at PL 1–3, 2 at PL 4–5, 3 at PL 6–8, and 4 at PL 9–10.
  Evidence: `MissionFactory.ProcessMissionRequest`,
  `TryToPlaceLootListInMatrixNodes`, and
  `RulesUtil.CalculateMatrixLootItemsPerDatawarehouse` and
  `CalculateMatrixLootItemsPerFinancial`.
- [measured] To stock an ordinary file, the factory uses unscaled mission
  PL `P` and rolls `max(1, floor(0.75P) + d(floor(0.25P)))`, with zero
  added for a zero-sided die. For example, unscaled PL 7 rolls PL 6
  and unscaled PL 9 rolls PL 7–8. A template can set file PL explicitly.
  Evidence is `MatrixFactory.ProcessMatrixRequest` and
  `MathUtil.RollWeightedHeavy`.
- [measured] The factory seeds ordinary accounts with the same PL roll.
  When a node is read for download, the query joins the host row to
  the authored account. Both tables name the column `PowerLevel`.
  The later column wins, so the downloaded account carries its own
  authored PL and the ordinary sale value stays flat across mission PL.
  Files preserve the rolled PL because their authored column is
  `MinimumPowerLevel`. Evidence is `GameDb.ReadGameMatrixHostAccounts`
  (node overload), `ReadGameMatrixHostFilesByNode`,
  `SQLiteStatement.GetColumnIndex`, and the account download in
  `View_MatrixPlayer.ConnectToMatrixNode`.
  [Average values by target](loot.md#average-value-of-a-matrix-drop)
- [measured] The ordinary file and account rarity calls take zero gameplay
  inputs. Each call makes up to three 1–100 draws and advances the rarity
  one tier on 50 or higher. Per draw through this helper, that gives 49.00%
  Common, 24.99% Rare, 12.74% Epic and 13.27% Legendary. Authored objectives
  and Hacking Station injections have separate placement paths.
  Evidence: `MatrixFactory.ProcessMatrixRequest`, `MathUtil.RollRarity`,
  `MissionFactory.ProcessMissionRequest`, and
  `SafehouseDataManager.PurchaseModuleTokenOffer`.
  [Unity's integer roll bounds](https://docs.unity.com/en-us/engine/6000.3/script-reference/unityengine/random/range)
- [measured] Base sale price multiplies a file's `FilePrice` or an account's
  base amount by its rarity multiplier, truncates, then applies a minimum of
  1. It then multiplies that result by `1 + 0.10 × item PL` for files or
  `1 + 0.05 × item PL` for accounts and truncates again. In rarity order
  Common, Rare, Epic, Legendary, the first multipliers are 0.40, 1, 1.5 and 2
  for files and 0.50, 1, 1.5 and 2 for accounts. Evidence:
  `GameFileDownloadModel.CalculateBasePrice` and `GameBankAccountModel.BasePrice`.

See [Loot](loot.md) for mission loot groups, file sets, and the Hacking Station
injection families.
