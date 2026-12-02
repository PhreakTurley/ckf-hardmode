# Security AIs and escalation

The Security AI belongs to the mission room. It determines which responses can enter the escalation draw. The opposing faction and effective enemy mission Power Level determine who can answer a reinforcement call. See [Reinforcements](reinforcements.md) for entry points and squads.

## How a room gets its Security AI

[measured] Mission generation sets a default Security AI on the mission request. A room can supply an override. The generator saves the resolved choice on the room, and the turn code reads it from that room whenever Security escalates. A multi-stage mission can therefore change Security AI between stages. The mission's opposing faction is stored separately. Native sources are `MissionFactory.ProcGenerateRoomRequest`, `MissionFactory.ProcessMissionRequest` and the new-turn coroutine in `GameAssembly.dll`.

[measured] The shared faction-and-theme selection logic appears in the procedural builders for Power Plays, Treaty, Ward War and Hacking Station missions. It reads the **opposing** faction class after checking for the hacking-only and battle objectives. The selection branch reads no Power Level. Native sources are `MissionFactory.ProcGenerateUpdateFactionAgainst` and the corresponding branches in the four mission builders. Faction categories and display names come from `Official/data.db` → `Faction` and `Official/en-US.json`.

| What the shared selector sees | Security AI it assigns |
|---|---|
| Gang opponents, such as the Fenians, Blue Ox or Free Streets Compact | STREET |
| Syndicate opponents, such as Que Milieu, the Electric Jackals, Seven Dragons or Ricksham | SYNDICATE |
| Corp or Milsec opponents, such as KEMCO, Brave Star or Arrowhead | SIGMA 5 |
| Megacorp opponents, such as Matsumoto, UltraTek, Jupiter, Warner-Braun, Rook or McKellen | SIGMA 7 on the ordinary theme branch, SIGMA 9 on the luxury Skyrise theme branch |
| Hacking-only objective | Hacking-only profile |
| Pitched battle, siege battle or battle boss objective | Pitched-battle profile |

[measured] Faction classes outside that switch keep the value already on the request. The request constructor starts at SIGMA 5. Individual mission builders can set another profile. Shadow-site and cybersite jobs explicitly set **SIGMA BLACK**. **Transatlantic Fall** explicitly sets STREET for a gang opponent and SYNDICATE otherwise. The authored room data for **Ghost Launch** specifies the pitched-battle profile for both of its room entries. The pitched-battle and hacking-only profiles have no tactical response cards in the shipped card table. The normal tactical tally-increase handler also skips those profiles. Setting up a Matrix host follows its own [Q-Sec rules](matrix-hacking.md). Native sources are the `MissionProcGenRequest` constructor, `BuildMissionRequest_M_PGen_Blacksite`, `BuildMissionRequest_M_PGen_Cybersite`, `BuildMissionRequest_M_PGen_KillBossBattle` and `GameManager.OnSignal_IncreaseRoomAlarmLevel`. Authored sources are the `MissionRoom` entries for Ghost Launch and the `SecurityDeckCard` table.

[measured] **Black Site Splicing**, the opening Amnesia mission, uses the Demo profile. **Southie Strut** uses a special negotiation profile with no tactical response cards. These are explicit room choices in `BuildMissionRequest_M_Amnesia_M0` and `BuildMissionRequest_M_HerrPiggy_LiveWire`. Mission and response names come from `Official/en-US.json` and `Official/data.db`.

[measured] All shipped escalation cards have a minimum mission PL of zero. PL affects the draw through what the room contains. For instance, procedural turret placement has a scaled mission PL 3 floor and also checks the room's profile, configuration and map. The turret response requires a ready turret point. Reinforcement roster choices and unit variants use effective **enemy** mission PL. Native sources are `DataDb.ReadSecurityDeckCards`, `MissionFactory.ProcGenerateTurrets` and `GameManager.LoadCacheBySpawner`.

[unverified] Trese Brothers' Skyrise launch notes describe entry stages using SIGMA 5 or 7 depending on faction and PL, with SIGMA 9 on the upper stage. The shared faction/theme branch is verified above. A current generated Skyrise mission with both room assignments and its exact entry-stage PL rule still needs verification. SIGMA X-TECH's current mission assignment also remains unverified. [Trese Brothers' NEW HEIGHTS announcement](https://store.steampowered.com/news/posts/?enddate=1766264143&feed=steam_community_announcements)

## When Security rolls a response

[measured] The turn transition commits event tally plus the room's automatic Tally per Turn, after subtracting pending reductions and flooring that turn's addition at zero. The HUD distinguishes pending yellow marks from committed blue marks. Security Level is the integer quotient of committed tally divided by the room's escalation interval. The procedural room baseline is 10 tally per level and +1 tally per turn, with mission and room modifiers on both. The briefing publishes the actual values. A Tally per Turn escalation increases the current room's automatic tally for later turns. Native sources are `MissionFactory.ProcGenerateRoomRequest`, `GameManager.GetSecurityLevelThisTurn`, `OnEvent_NewTurnCommand`, `ProcessSecurityDeckCard` and `GameRoomStateModel`. The tally and briefing labels come from `Official/en-US.json`.

[measured] In the current game code, a guard report of spotting a merc or detecting gunfire carries a base cost of 2 tally. Discovering a body carries 3. A camera spotting a merc carries 1, a motion detector carries 1 and a BioScan field carries 6. The turn transition can discard guard reports when the reporter died before sending them, as shown in `Logs/Nov29.txt` line 6127. Native sources are the two `GetSecurityTallyCost` implementations on `GameMonsterEventModel` and `GameSecurityEventModel`, and the new-turn coroutine.

[measured] If the newly computed Security Level exceeds the tracked prior level, the game attempts one draw. A jump from level 13 to 15 still takes one response from the options for level 15. If the filtered pool is empty, the level still rose and the turn continues without a card. A blocked escalation skips the draw. Sources are the new-turn coroutine, `Logs/PlayedLogA.txt` line 1854 and `Logs/Run77.log` lines 20469–20476. [Developer confirmation of one response per trigger](https://steamcommunity.com/app/1021210/discussions/0/840627060265284681/)

## How the response is chosen

1. **Read the current profile's cards.** [measured] Lower Security Level and room-turn thresholds are inclusive. An upper threshold is exclusive, with zero meaning open-ended. The lookup uses the new Security Level and the room's current turn counter before incrementing it. An upper Security Level of 4 therefore means the card can appear through level 3. Source is the shipped SQL in `DataDb.ReadSecurityDeckCards` and its call in the new-turn coroutine.
2. **Apply Minimum Delay between Reinforcements.** [measured] With the setting above zero, a reinforcement draw that proceeds to the spawn routine starts or resets a counter. Later unblocked escalation draws strip all four reinforcement responses while the counter is below the setting, then increment it. Quiet turns without a draw leave this counter alone. The first reinforcement can occur at the usual card thresholds. This is separate from the deck's own repeat gates. Native sources are the new-turn coroutine and `GameManager.ProcessSecurityDeckCard`. The difficulty menu uses the label **Minimum Delay between Reinforcements**.
3. **Give outnumbered security priority.** [measured] When the active enemy list has fewer entries than the player list, the game first builds a pool of eligible-by-level-and-turn reinforcement rows left after the difficulty filter. Any such rows take the entire draw. This branch skips ordinary map and repeat prerequisites. If the priority pool is empty, it falls through to the normal filter. Killing guards can therefore move reinforcements from a low-weight result to the only possible draw. Source is the enemy/player count comparison and first pass through the card list in the new-turn coroutine.
4. **Check the room and its recent responses.** [measured] The normal filter checks applicable state, such as a Matrix host in the room, disabled or sleeping devices, guards in combat, armored enemies, running body timers and ready turret points. The ordinary reinforcement gate requires a security entry point and at most 14 living enemies in the active list. It also checks the temporary state left by the previous reinforcement response. Source is the prerequisite dictionary and second card-list pass in the new-turn coroutine.
5. **Roll once using the surviving cards' weights.** [measured] The game adds each surviving row with its authored weight to a fresh weighted randomizer. Within that pool, a card's chance is its weight divided by the sum of the eligible weights. Every shipped reinforcement row has weight 1. With two reinforcement options and a weight-10 option in the normal pool, each reinforcement has a 1-in-12 chance and any reinforcement has a 1-in-6 chance. Changing the other eligible cards changes the odds even when a card's own weight stays the same. Neither filtering pass applies a multiplier based on faction, PL, turn, or Security Level. Sources are `OnEvent_NewTurnCommand`, `DynamicWeightedRandomizer.Add` and `NextWithRemoval`, and the `SecurityDeckCard` weights in `Official/data.db`.

[measured] Temporary response state affects the **next** draw. The game evaluates the normal candidates first, then runs cleanup actions on the rows it read, after timer removal. A resolved card can set its state afterward. This order makes shared repeat gates for reinforcement, reboot and turret cards work across eligible draws. Mines and shock fields use a persistent stage flag. In SIGMA 5, the initial mine response can arm up to three mines at weight 10. After it sets the flag, the follow-up can arm one mine at weight 6 while sleeping mines remain. Sources are `GameDataManager.EvaluatePreState` and `ExecutePostState` calls in the turn/card methods, and the two SIGMA 5 proximity-mine rows.

[measured] **Scrambled Protocols** acts after selection. A reinforcement card can still take the draw, including on the priority path, and the game then suppresses the spawn. The handler does not draw a substitute card. Its in-game rule covers two turns of Sec AI reinforcements. Head Hunters, VIP Hunters and VIP bodyguards have separate arrival paths. **Suppress Escalation** and **Suppressed Alarm** act earlier, at the draw itself. Tally removal such as **Blip** and **Misdirection** acts on the tally track. Sources are `OnEvent_NewTurnCommand`, `ProcessSecurityDeckCard` and the named advantage rules in `Official/data.db` and `Official/en-US.json`.

## Empty STREET and SYNDICATE draws

[measured] An increase in Security Level can leave the weighted pool empty. STREET and SYNDICATE each have six shipped responses, and each can lose its whole pool through the following checks. The game commits the higher Security Level, logs an empty draw and continues with its normal security dispatch. Sources are `DataDb.ReadSecurityDeckCards`, the new-turn coroutine in `GameAssembly.dll` and the named `SecurityDeckCard` rows in `Official/data.db`.

| Response | What keeps it in the draw |
|---|---|
| Rabble Roused on STREET and Heightened Alert on SYNDICATE | Security Levels **1–3** and room turn **2+**, with automatic tally enabled. |
| Minefield Pulse or Minefield Surge | At least one sleeping proximity mine whose configured wake threshold has been reached. The first pulse sets the flag that admits the surge on subsequent draws. |
| Reinforcement Nearby or Reinforcement Arriving | Nearby starts at Security Level **1**, room turn **3**. Arriving starts at Level **2**, turn **6**. The delay setting can remove both. In the normal pool, both also share the repeat gate and require a Security entry point. |
| Hype Rips on STREET | Security Level **2+** and an enemy at Spotted or higher. |
| Reboot Protocol on SYNDICATE | Room turn **5+**, an actively jammed device in the room and an open reboot repeat gate. The code calls `ISecurityComponent.get_IsJammed` both when checking eligibility and when selecting devices to re-enable. |

[measured] For example, at Security Level 5, an escalation can produce an empty STREET draw with no eligible sleeping mines, nobody at Spotted or higher, and reinforcement delay still in force. The equivalent SYNDICATE draw can be empty when no jammed devices can be rebooted. An outnumbered priority draw can also select a reinforcement card on a map with no usable entry point. The spawn selector then ends without placing units. Sources are the new-turn coroutine, `GameManager.ProcessSecurityDeckCard` and `GameManager.FindMonsterSpawner`.

[measured] `Logs/Run77.log` lines 20469–20476 and 22850–22857 record two such empty pools, at Security Levels **6 → 7** and **8 → 9**. In both cases, the game reads five options and zero survive. [fitted] All eight candidate counts in that mission fit either STREET or SYNDICATE using the shipped level and turn thresholds. The logged counts don't distinguish the two or identify which individual prerequisites failed.

## What distinguishes the shipped profiles

[measured] The table lists their strongest weighted tactical options, subject to the room-state checks above. Each number in parentheses is a weight. The seven named profiles below plus the Demo profile account for all 81 shipped tactical card rows. Sources are `Official/data.db` → `SecurityDeckCard` and the response labels in `Official/en-US.json`.

| Security AI | Weighted responses and distinguishing options |
|---|---|
| STREET | Initial proximity-mine arming (10), follow-up (6) and +1 automatic tally (2). Combat can enable a guard movement buff. |
| SYNDICATE | Initial proximity-mine arming (10), follow-up (6) and +1 automatic tally (2). It can also reboot disabled devices. |
| SIGMA 5 | Initial proximity-mine arming (10), follow-up (6), faster body timers (6), single-turret activation (4) and waking sleeping devices (2). |
| SIGMA 7 | Initial proximity-mine arming (10), follow-up (6), faster body timers (6), single-turret activation (6) and a weight-1 two-turret alternative at Security Level 5+. |
| SIGMA 9 | Initial shock-field arming (10), follow-up (6), faster body timers (6) and single-turret activation (8). Combat and armored enemies can enable debuffs on exposed mercs. |
| SIGMA X-TECH | Single-turret activation (10), faster body timers (6) and two weight-1 entries for two-turret activation. It has no reinforcement response in the shipped deck. |
| SIGMA BLACK | Single-turret activation (12), initial proximity-mine arming (10), faster body timers (10), follow-up mine arming (6) and two-turret activation (4). It has +2 automatic tally and the two Double Reinforcement responses. |
| Demo profile | Waking sleeping devices (10). Its other five responses have weight 1. |

[measured] Single-turret responses start at Security Level 4 for SIGMA 5 and 7, 3 for SIGMA 9 and X-TECH, and 2 for BLACK. Those thresholds use the room turn counter from turn 2 onward. A level threshold can qualify the card only when the room has a ready turret point. Source is the single-turret response in each profile and the `TurretsReady` check in the new-turn coroutine.

[measured] The body-timer response shortens every undiscovered enemy body timer that is running, flooring each at one turn. The response subtracts three turns under SIGMA 5 even though its locale text says “up to 1 Turn.” SIGMA 7 and 9 subtract two, X-TECH subtracts one and BLACK subtracts three. Sources are `GameManager.ProcessSecurityDeckCard`, the body-timer rows in `Official/data.db` and the SIGMA 5 response text in `Official/en-US.json`.

## Matrix Lockdown

[measured] SIGMA 5, 7, 9, X-TECH and BLACK can draw Matrix Lockdown when the room contains a Matrix host. It has weight **1** and leaves the Security Level and room-turn thresholds open. The game displays **Matrix high-alert!** and attempts to add **twice the mission's Power Level** to the Matrix Tally on up to three room hosts. The handler edits freshly loaded host records and then discards them. A live Matrix session uses its own record, and a later connection reads from the database again. In this build the tactical card therefore has no effect on the live or saved host. Sources are `GameManager.ProcessSecurityDeckCard`, `GameDb.ReadGameMatrixHostsByMissionRoom`, `GetRowGameMatrixHostModel`, `View_MatrixPlayer.ConnectToMatrix` and the five named cards in `Official/data.db`.

[measured] An actual Matrix escalation uses the hacker's active host Tally and the threshold set by that host's Q-Sec Response rating. The Matrix handler runs its own weighted response and saves the host record. Source is `View_MatrixPlayer.RunPostActionCheckAndSync`. [Matrix security and Q-Sec](matrix-hacking.md#what-the-host-color-changes)

## Guard buffs and anti-merc debuffs

[measured] Hype Rips, Forced March and Motivation Field each have weight **1**, start at Security Level **2**, and have an authored duration of **two turns**. At least one enemy at Spotted or higher qualifies the card. The effect handler then gives the buff to every present non-drone guard from the mission's opposing faction, regardless of each recipient's own alert state. The eligibility check scans the wider enemy list. A Spotted drone or a guard from a different faction can qualify the card even when the effect has no recipients. Nearby or line-of-sight checks play no part in distributing these buffs. Sources are the combat prerequisite in `OnEvent_NewTurnCommand`, `GameManager.ProcessSecurityDeckCard` and the linked `SecurityDeckCard` and `Effect` entries in `Official/data.db`.

| Card | Security AI | Effect |
|---|---|---|
| Hype Rips | STREET | +2 displayed Move Points. Uses the same effect as Forced March. |
| Forced March | SIGMA 9 and BLACK | +2 displayed Move Points. |
| Motivation Field | SIGMA 7, 9 and BLACK | +2 displayed Move Points and +20% Move Speed. |

[measured] The first application adds Move Points to the guard's current budget and includes the effect in subsequent turn refreshes while active. A repeat of the same effect replaces the old instance and renews its duration. Forced March and Motivation Field can overlap and add their movement bonuses. The authored value behind +2 displayed Move Points is 20. `ActionPoints.PrintActionPointsWithDecimal` divides by ten. `AIController.RefreshMovementSpeed` applies the speed field as a percentage. Other sources are `AIController.AddEffect`, `GameDb.InsertAndDeleteMonsterEffect`, `EffectModel` addition and the guard turn refresh in `OnEvent_NewTurnCommand`.

[measured] **Marked Targets** and **Anti-Armor Nano** on SIGMA 9 and BLACK, and **Nausea Field** on X-TECH, use a separate player-targeting branch that skips mercs in Hidden status. The cards have weight **1**, start at Security Level **2**, and last **two turns**. Marked Targets needs an enemy at Spotted or higher and raises crit vulnerability by 15. Anti-Armor Nano needs an armored enemy and reduces Kinetic and Ballistic Protection by 10 each. Nausea Field reduces Move Speed by 15% and Initiative by 8. Its alert says “Debuffed AP / MP,” but the linked effect carries only the speed and initiative changes. Sources are `GameManager.ProcessSecurityDeckCard`, `GameCharacterModel.IsStatusHidden`, and the linked card and effect rows in `Official/data.db`.

## Evidence

Native findings use the installed Windows `GameAssembly.dll` and its IL2CPP metadata, Steam build 27018064, SHA-256 `9664A4F723909C5AEEBBA43895B5963AB5E1C35A74262381ADDBF64D82CBB719`. Shipped content comes from the developer-provided `Official/data.db` and `Official/en-US.json`. The cited runtime captures cover examples of real turn transitions. [Static content and runtime evidence](static-data.md)
