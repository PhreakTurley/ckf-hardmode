# Reinforcements

Sec AI reinforcements come from a weighted Security Escalation. [Security AIs and escalation](escalation.md) explains the choice of profile, the draw and the player effects that can stop it.

## When a wave can be called

[measured] These are the shipped card thresholds, before room-state and difficulty checks. **Turn** is the room's turn counter before it advances. All of these responses have weight 1. Sources are the named reinforcement rows in `Official/data.db` → `SecurityDeckCard`, the corresponding descriptions in `Official/en-US.json` and the query in `DataDb.ReadSecurityDeckCards`.

| Security AI | Reinforcement Arriving! | Reinforcement Nearby! | Double Reinforcement! | Double Reinforcement Nearby! |
|---|---|---|---|---|
| STREET and SYNDICATE | Level 2+, turn 6+ | Level 1+, turn 3+ | — | — |
| SIGMA 5 | Level 2+, turn 2+ | Level 1+, turn 4+ | — | — |
| SIGMA 7 and SIGMA 9 | Level 1+, turn 2+ | Level 1+, turn 4+ | — | — |
| SIGMA BLACK | Levels 1–3, turn 2+ | Levels 1–3, turn 4+ | Level 4+, turn 2+ | Level 5+, turn 3+ |
| SIGMA X-TECH | — | — | — | — |
| Demo profile | Level 2+, turn 2+ | Level 3+, turn 4+ | — | — |

[measured] The action runs during the turn transition. It queues the camera move, brief wait and spawn before regular initiative resumes. In `Logs/Nov29.txt` lines 6111–6159, Security Level rises from 0 to 1 with one surviving response, then the game executes a spawn before dispatching Security and finalizing turn 3. The same capture records a separate story-driven Head Hunters arrival at lines 6166–6204. A spawn command can come from either path. Native sources are `GameManager.ProcessSecurityDeckCard`, `FindAndSpawnMonsters` and `TriggerMonsterSpawnCommands`.

## Where the wave enters

[measured] **Arriving** picks a point at random from the eligible set. **Nearby** picks the closest eligible point to a selectable merc. **Double** requests two distinct points using the corresponding method and can use fewer if the set runs short. Each selected point brings its own authored number of units. Of 626 non-turret spawn entries tagged for Security in the stock map data, 503 specify three units. The rest specify one, two, four or five. Map variants and the active route can affect which points the game considers. Sources are `GameManager.SetupMonsterSpawners`, `ProcessSecurityDeckCard`, `FindMonsterSpawner`, `TriggerMonsterSpawner` and the `MonsterSpawn` rows in `Official/data.db`.

[measured] The location selector prefers to exclude points within 5 m of active extraction, unless the nearest selectable merc to the point is more than 30 m away. It keeps the original set if that filter empties it. It then prefers points more than 20 m from the nearest selectable merc when enough points remain for the requested wave. Those preferences can therefore let an arrival happen near the team or extraction. The routine for regular Security arrivals bypasses the opening-spawn visibility test. Individual units still need valid floor or navmesh placement, clearance from walls and distance from other characters. Native sources are `GameManager.FindMonsterSpawner`, `NeedCheckMonsterBeforeSpawn` and `MonsterSpawnerPointCalculation.GetValidSpawnPoint`.

## Who arrives

[measured] The standard mid-mission path changes ordinary Patrol, Close Assault, Special Forces, Basic Squad and Command entry points to the **Reinforcements** roster. A point can also call an authored group or enemy family. For a roster by type, the game tries the current opponent's mid-mission roster first, then the matching faction-class fallback. If those fail, it can retry without the opening/mid-mission restriction and finally use a generic group for that type. The current opposing faction initially comes from the mission's opponent. Native sources are `GameManager.Awake`, `LoadCacheBySpawner`, and the `DataDb` faction and group readers.

[measured] Effective **enemy mission PL**, current Security Level and faction filter the roster members. Minima are inclusive and any nonzero maxima are exclusive. For the ordered rosters used by standard reinforcements, the game makes a weighted roll for each slot. An exclusive member can be restricted by how many enemies of its family are already present. The selected family uses its exact enemy-PL variant when available, otherwise the highest variant below that PL, then its base type if neither exists. An enemy can therefore gain stats at higher PL even when the roster's list of families has stopped changing. Native sources are `DataDb.ReadMonsterGroupMembersByGroup`, `MonsterSpawner.GetMonsterType`, `GameManager.SelectBestMatchMonsterByPowerLevel` and `GameMissionModel.GetMonsterPowerLevel`.

[measured] In a stock three-person **Jupiter Group** wave, the first slot is a J2 Anchor. The second chooses from Douser, J4 FireCOM, J6 SIG and J3 Extinguisher. The third can add J7 Mecha at enemy PL 3, and adds Hover Tank and Helios Gunboat to the options at enemy PL 4 and Security Level 5. **Brave Star** starts its roster with SWAT and SWAT-FO, with VTOL entering the third-slot pool at enemy PL 4 and Security Level 4. These are shipped eligibility examples. The turn log verifies the arrival timing but contains no roster candidate list for the ordinary wave. Data sources are the Jupiter Group and Brave Star `MonsterGroup` rows and their `MonsterGroupMember` and `MonsterType` entries in `Official/data.db`, with names from `Official/en-US.json`.

## Modding the two rolls

Use `SecurityDeckCardModel` to adjust the escalation response weights and eligibility. The outnumbered branch can give reinforcement rows the entire pool regardless of the weights of other cards. Use `MonsterGroupMemberModel` to change the roster's eligible enemies and their weights. See [roster pools](tuning-enemies.md#roster-pools-monstergroupmembermodel) for the rule-engine fields. The map spawn point owns the wave size.

The [escalation evidence](escalation.md#evidence) identifies the game build and static source used for these checks.
