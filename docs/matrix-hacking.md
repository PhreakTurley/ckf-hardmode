# Matrix hacking

The host's color is its Security rating. Q-Sec AI is its Response rating.
Matrix Power Level controls procedural host size and ratings. The
starting IC count and health use the Matrix difficulty calculation
during stocking. Ordinary file and account rarity uses a separate roll.

Native findings are [measured] from the shipped Windows `GameAssembly.dll`.
The defense analysis uses Steam build 26999301. Ordinary stocking and
host values use build 27018064. Table findings use the developer-provided
[static data](static-data.md) and its English locale.

## Matrix PL and host size

[measured] Procedural host sizing and the two host ratings use the
job's scaled **Matrix Power Level**. The difficulty setting of the same
name supplies the flat Matrix bonus, and Power Level Scale applies
after that bonus. Some jobs then add their own boost to that Matrix PL,
with a ceiling of 10.

| Job | Extra Matrix PL |
|---|---:|
| Buttoned-Up Havoc | +1 |
| Pandora's Suitcase | +1 |
| Cluster Drop | +2 |
| Midair Bedlam | +2 |
| Unsecured Assets | +2 |

[measured] The size roll uses that adjusted Matrix PL when the job
leaves the host's size open.

| Matrix PL | Small | Medium | Large |
|---|---:|---:|---:|
| 0–3 | 100% | 0 | 0 |
| 4–5 | ⅓ | ⅔ | 0 |
| 6–7 | ⅓ | ⅓ | ⅓ |
| 8–9 | 0 | ⅔ | ⅓ |
| 10 | 0 | 0 | 100% |

[measured] A job can set a specific size. The Hacking Station's
**Counter-intel 1, 2 and 3** loot jobs use **Small, Medium and Large**
respectively, while their ratings still roll from Matrix PL. The Heist
CPU variants of Skyrise Data Site and Skyrise Haven force their
secondary control host to Small. A map can also name a fixed
template. The Hospital Rooftop's authored host uses a Medium corporate
layout.

[measured] With size set, the host's purpose selects the layout pool.
Standard loot, solo Spike CPU, and the different security-control
host combinations have separate pools. The game chooses a template
uniformly from the eligible pool. The standard loot pools have
7 Small layouts with 9–14 nodes, 9 Medium layouts with 16–19 nodes,
and 7 Large layouts with 19–23 nodes.

[measured] Ordinary file and blueprint rolls still use unscaled
mission PL, and account values use the account's own PL. A boost
from Matrix PL 3 to 5 changes an open size roll from guaranteed Small
to a two-thirds chance of Medium. This changes the number and mix of
downloads by changing layouts.

Evidence is Steam build 27018064's
`ConfigureProcGenPowerLevels`, `GameDifficultyModel.CalculatePowerLevel`,
`AdjustScaledMatrixPowerLevel`, and `ProcGenerateMatrixHosts`.
`BuildMissionRequest_M_PGen_Hack` applies the first three named boosts.
`BuildProcRequestFromDatabase` reads the last two from
`Official/data.db` `MissionModel` rows 8 and 10. The size roll is
`ProcGenerateMatrixHostSize` with a d3 and its PL jump table.
`BuildMissionRequest_M_PGen_HackingStation` assigns the loot tier,
and `ProcGenerateSpecificRoom` writes that tier into the loot host's
size. Its Skyrise secondary-host branches write Small. The fixed
Hospital Rooftop template is `MatrixHostDataModel` row 3 joined to
`RoomTypeModel` row 115 by `LevelGUID`. The ordinary layout lists
are in `ProcGenerateHostLootTemplate`.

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

[measured] The game stocks the host when it generates the job. The
template supplies the node layout and can specify fixed loot. The
ordinary pass then makes these rolls, drawing from one host-wide pool
for each loot type. A random pick leaves its pool for the rest of
that host.

| Node | Ordinary stock |
|---|---|
| Data Warehouse or Data Fortress | One file draw |
| Financial Hub or Financial Fortress | One account draw |
| Manufacturing Store or Manufacturing Vault | One blueprint draw |
| SPU | 25% file, 12.5% account, 12.5% blueprint, 50% empty |

[measured] A roll is empty if its pool runs out. This can happen on
account-heavy layouts against gangs and syndicates, which have six
ordinary account candidates. The first three pairs of nodes each use
the same ordinary loot rule as their counterpart. Host Security and
Response ratings control defenses.

Evidence is `MatrixFactory.ProcessMatrixRequest`, the node dispatch at
RVA CD7AA5, the SPU roll at CD7ACE, and the three host-wide builders
`BuildFileRoller`, `BuildAccountRoller` and `BuildBlueprintRoller`.
The seven node names come from `MatrixNodeTypeModel` rows 8–10, 12
and 16–18 and their English names. The six-account pool comes from
`BankAccountModel` and `DataDb.ReadBankAccounts`.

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

### Ordinary blueprint value by opponent

[measured] For blueprints, the game samples up to 50 lootable plans
at or below a faction-adjusted ceiling. From that sample it retains
plans available to every faction and plans tagged to the exact
target. Each retained plan has equal weight and keeps its own PL
and rarity. The ceiling is mission PL +1 for corporate targets and
KEMCO, mission PL for military security, and mission PL −2 for gangs
and syndicates, within PL 1–10.

[measured] The table gives the mean base sale price in thousands of
credits for a fresh blueprint, by representative opponent. Files
and accounts have their own [per-drop averages](loot.md#average-value-of-a-matrix-drop).

| Mission PL | Warner-Braun | Brave Star | Que Milieu | KEMCO Salvage |
|---:|---:|---:|---:|---:|
| 1 | 6.3 | 5.8 | 5.8 | 6.3 |
| 2 | 9.2 | 6.3 | 5.8 | 9.2 |
| 3 | 14.7 | 9.2 | 5.8 | 14.7 |
| 4 | 20.7 | 15.2 | 6.3 | 20.7 |
| 5 | 31.4 | 21.7 | 9.2 | 30.7 |
| 6 | 38.3 | 31.5 | 14.7 | 37.7 |
| 7 | 48.1 | 38.4 | 20.7 | 47.6 |
| 8 | 55.0 | 48.1 | 30.7 | 54.4 |
| 9 | 70.1 | 54.9 | 37.7 | 69.7 |
| 10 | 70.1 | 70.0 | 47.6 | 69.7 |

[measured] The value includes all remaining uses on a fresh plan.
Weapons, merc armor and attachments are priced at 20% of listed
blueprint cost. Consumable plans use 30% of listed cost per remaining
use. The other lootable blueprint classes use 30% of listed cost.
The game truncates the result. At PL 10 the six megacorps span
$69.7k–$73.4k per plan, with Rook at $73.4k.

Evidence is `BuildBlueprintRoller`, the 50-row overload of
`DataDb.ReadBlueprintsByPowerLevel`, `BlueprintModel` in
the official database, the blueprint download callback of
`View_MatrixPlayer.ConnectToMatrixNode` and
`GameBlueprintModel.get_BaseSalePrice`. The download sets the
use counter to zero. The figures average the base sale figure
of eligible plans, since each retained plan is equally likely.

### Ordinary haul by host layout

[measured] These counts include SPU odds and average over the
standard loot templates for each [host size](#matrix-pl-and-host-size).

| Loot host layout | Templates | Files | Accounts | Plans |
|---|---:|---:|---:|---:|
| Small | 7 | 1.86 | 1.43 | 0.71 |
| Medium | 9 | 3.81 | 2.07 | 1.40 |
| Large | 7 | 3.75 | 2.80 | 2.23 |
| Edge Processing Host example | 1 | 1.25 | 2.13 | 0.13 |
| Data Cache Host example | 1 | 4.75 | 1.38 | 2.38 |

[measured] The table below estimates the total base sale value of all
ordinary downloads in thousands of credits. Each cell is **small /
medium / large**. It combines file and account prices with fresh plan
prices, and assumes a full clear of the chosen layout.

| Mission PL | Warner-Braun | Brave Star | Que Milieu | KEMCO Salvage |
|---:|---:|---:|---:|---:|
| 1 | 53.7 / 99.7 / 112.4 | 46.4 / 85.5 / 97.4 | 46.5 / 84.1 / 97.5 | 40.1 / 71.9 / 85.0 |
| 2 | 55.7 / 103.8 / 118.9 | 46.7 / 86.2 / 98.5 | 46.5 / 84.1 / 97.5 | 42.2 / 75.9 / 91.4 |
| 3 | 62.7 / 117.7 / 137.3 | 51.3 / 95.3 / 110.0 | 48.8 / 88.8 / 102.1 | 47.7 / 87.1 / 107.1 |
| 4 | 73.2 / 138.9 / 163.3 | 60.8 / 114.4 / 133.9 | 53.9 / 99.1 / 112.7 | 55.9 / 103.4 / 128.3 |
| 5 | 80.9 / 153.9 / 187.2 | 65.4 / 123.6 / 148.4 | 55.9 / 103.2 / 119.1 | 63.0 / 117.4 / 150.6 |
| 6 | 91.9 / 176.1 / 214.9 | 75.4 / 143.4 / 176.3 | 62.6 / 116.5 / 136.9 | 83.1 / 158.1 / 196.7 |
| 7 | 101.6 / 195.4 / 242.2 | 82.3 / 157.1 / 195.6 | 68.7 / 128.6 / 154.0 | 92.4 / 176.5 / 223.1 |
| 8 | 111.3 / 214.8 / 267.1 | 93.0 / 178.5 / 225.0 | 79.3 / 149.7 / 183.3 | 101.2 / 194.2 / 246.5 |
| 9 | 122.1 / 236.0 / 300.9 | 97.9 / 188.1 / 240.2 | 84.3 / 159.5 / 198.9 | 112.1 / 215.6 / 280.4 |
| 10 | 125.3 / 242.6 / 307.4 | 111.2 / 214.4 / 278.9 | 93.6 / 178.1 / 225.6 | 114.7 / 221.0 / 285.8 |

[measured] A captured PL 9 Warner-Braun job had two different
layouts in one room. The **Security Badge AccessPort** layout has
two data nodes, three manufacturing nodes and two SPUs. Its
ordinary haul averages **$305.4k** at that PL. The **Systems
Control Host** layout has two data nodes, five financial nodes,
two manufacturing nodes and one SPU, for **$275.3k**. The first
layout offers fewer downloads on average and its extra blueprint
slot is worth more. These are estimates for the recorded layouts
using ordinary stocking and base sale prices.

Layout evidence is build 27018064's
`MissionFactory.ProcGenerateMatrixHosts`,
`ProcGenerateHostLootTemplate` and the native `MatrixFactory`
template builders for each selected key. The four example layouts
match every node in order in the repository's September
`GameMatrixHostModel` and `GameMatrixNodeModel` captures for host
rows 133–134 and 137–138. `GameMissionModel` row 118 gives the
shared opponent and mission PL for the last two. Expected counts
cap each draw type at the size of its host pool, including the
random number of eligible blueprints in the 50-row sample.

See [Loot](loot.md) for mission loot groups, file sets, and the Hacking Station
injection families.
