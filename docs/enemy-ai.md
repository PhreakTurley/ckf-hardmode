# Enemy AI

Use this page to interpret the game's named per-turn AI log and the traced
reposition tables. Enemy-stat levers are in
[`tuning-enemies.md`](tuning-enemies.md); the two `RuleModel` rows containing
`AI` affect presentation or relevance, not behavior
([`gotchas.md`](gotchas.md)).

The baseline capture is `[measured, Logs/PlayedLogB.log]`: one mission and 269
traced unit turns in which the player was never engaged. Combat-reposition
sections name their separate `Logs/Run71.log` sample explicitly. The later
live-fight capture is `Logs/Run77.log`.

## Capture and instrumentation

The game builds a named per-turn account and prints it to the Unity log:

```
TURN LOG 9 for Qumu (MK FireCON) on INIT 21
-) Starting turn as Alerted
-) Starting position at (-0.46, -1.99, -15.77)
...
-) Ending turn as Alerted
```

That reaches `LogOutput.log` only with `[Logging.Disk] WriteUnityLog = true` in
`BepInEx.cfg`, whose shipped default is `false` ([`gotchas.md`](gotchas.md)). For
return values the log does not print, `AIController.AddTurnLog(String)`
and `AIRepositionPlanner.AddTurnRepositionLog(String)` are the append calls; a
Data Dump `[Diagnostics] TraceMethods` postfix on them prints the string. The
live spec is in `ckf.datadump.cfg`; `FindMethods` prints each signature so an
unresolved name shows as a warning rather than silence.

Named states resolve through `_id_constants.csv`: `AiCurrentState` Planning 0,
EndingTurn 1, Patrol 2, Hunting 3, Chasing 4, Attacking 5, Reposition 6,
Delaying 7, Dying 8, PostTalentAction 9.

## Alarm levels

The guard's live value is `GameMonsterModel.AiAlarmLevel`. The nine values below
come from the installed BepInEx `ckf-dump/_id_constants.csv` rows 483–491.
The behavior and label mappings were checked against native method bodies in
the installed `GameAssembly.dll` (Steam build 26999301). [measured]

| Value | Internal state | Default hover text | What sets it and what it does |
| ---: | --- | --- | --- |
| -2 | `DeepSleep` | Hover omitted | A map spawner with `StartDeepSleep` can start an enemy in deep sleep. The regular proximity wake check is skipped, and ordinary increases are refused. |
| -1 | `Asleep` | Hover omitted | The normal starting-spawn path can put a unit to sleep. On initial map load, a nearby merc or the always-awake behavior can put it straight at `Unaware`. After load, the proximity check wakes it to `Unaware` inside Rule 6's shipped distance of 40 m. An accepted alarm increase can also wake it and assign a higher level. |
| 0 | `Unaware` | Unaware | The awake baseline for ordinary guards. They can stand at a post or follow a patrol. Spawners can set this as the initial level, and it is the normal proximity wake-up destination. |
| 1 | `Suspicious` | Suspicious | A suspicion event can be raised by a partial sighting or detected movement noise. Hearing gunfire or an explosion can also raise the guard to 1, as can a qualifying talent token or security order. Guards can rotate toward a disturbance and investigate it. |
| 2 | `Alerted` | Suspicious | Body discovery, the sighted-attack event, an alerting debuff, and some security orders request 2. The guard can investigate or use eligible talents at this level. Zyn's grenade actions while staying at 2 are recorded below. |
| 3 | `Spotted` | Alerted | The guard is at the target-acquisition level. A full merc sighting requests 3 for the guard and flags the merc as Spotted. The opposing-AI sighting event requests 3 for both units. Combat planning can also take a guard to this level. |
| 4 | `Aggro` | Alerted | The guard is in combat. The attack and combat reposition paths can request 4, and taking an attack that invokes the attacked-by event can jump to 4. Aggressive spawns and local alert sharing can also set it. An attack still needs a viable target. |
| 5 | `HeadHunterVIP` | VIP Hunter | The VIP Hunter spawn override assigns 5. Planning can use the VIP's location directly. Run77 records VIP Hunters selecting Dakota. |
| 6 | `HeadHunterKnight` | Head Hunter via faction | The spawn path can assign 6 when the mission is against the Head Hunters faction (`Faction` 22). The hover label and the main Head Hunter check use the unit's Head Hunters faction. Ordinary Head Hunter groups can spawn at 4 and still use Head Hunter targeting. |

Sources for the table [measured]

- Spawn and sleep: `GameManager.TriggerMonsterSpawner`, `SpawnMonster` and
  `OnEvent_TurnCommandLoadLevelFinalize`, plus `AIController.Update`,
  `IsSleeping` and `IncreaseAlarmLevel`. Static distance is
  `Official/data.db` (`Rule`, 6). `Logs/Run77.log` rows 8629–8637 show an Asleep turn.
- Suspicion and target acquisition: `AIController.IsTargetVisible` and
  `CheckPlayersVisible`. Event destinations are assigned by
  `AIEventsResponseDispatcher.CreateSuspicionEvent`, `CreateHeardGunfireEvent`,
  `CreateTokenSpottedEvent`, `CreateBodyFoundEvent`, `CreateSpottedAttackEvent`,
  `CreateAlertedByDeBuffEvent`, `SendSecurityOrderToAgent`,
  `CreateSpottedEvent` and `CreateEnemySpottedEvent`.
- Combat: `AIController.WasAttackedFrom` and `PlannerExecuteAttackTarget`,
  `AIEventsResponseDispatcher.CreateAttackedByEnemyEvent`, and
  `AIRepositionPlanner.PlannerExecuteReposition`. Drako's turn shows the path
  from 2 through target acquisition into reposition and an attack.
  `Logs/Run77.log` rows 21640–21692.
- Hunters: `GameManager.TriggerMonsterSpawner`, `AIController.IsVIPHunter`,
  `IsHeadHunter` and the hunter target-selection branches in `Update`.
  `Official/data.db` identifies `Faction` 22. Run77 shows VIP targeting at 5
  and repeated faction-specific Head Hunter targeting at 4. The developer's revised Head Hunter decision tree prioritizes
  the bounty and can actively fight local security.
  `Logs/Run77.log` rows 12391–12560 and 14525–16223.
  [Savage Hunters](https://steamcommunity.com/games/1021210/announcements/detail/708913968494673971).

The shipped `MonsterType` table has three movement speeds, `PatrolSpeed`,
`ChasingSpeed` and `AggroSpeed`. The most common combination is 2.75 / 3.75 /
4.25. [measured, `Official/data.db` `MonsterType`]

Nearby teammates can pass on a higher ordinary alarm level, including
`Spotted` and `Aggro`. The scan requires an unobstructed ray within 8 m and the
sharing checks exclude sources at 5 and 6. The quip selector uses the same
quip for `Spotted` and `Aggro`. The regular increase routine preserves a higher
existing level, so the end of an investigation alone does not restore
`Unaware`. [measured, `AIGroupInteraction.ScanForOtherAIControllers`,
`InteractWithOthers`, `InteractionIncreaseOwnAlertLevel`, `TrySendAlertQuip`,
and `AIController.IncreaseAlarmLevel`]

The separate merc-side `CharacterAlarmLevel` is NeverSeen 0, Suspected 1,
BeingHunted 2, Spotted 3, Marked 4. The game passes it to enemy event response.
This is the system behind merc labels such as Hidden, Hunted and Spotted.
Mercs who are already Spotted can be pursued by guards that never personally
saw them. [measured, `CoreRPG_v1.dll` `CharacterAlarmLevel` metadata,
`AIEventsResponseDispatcher.RespondToEvent`, shipped locale
`Character.AlertLevel.*`], [Trese Brothers on targeting Spotted mercs](https://steamcommunity.com/app/1021210/discussions/0/594015710347336058/).

### When one NPC attacks another

[measured, Steam build 27539754, `GameAssembly.dll`] After applying damage,
`Fighter.AttackImpact` calls the surviving defender's `WasAttackedFrom` even
on a miss. `AIController.WasAttackedFrom` branches on the attacker's
`ICombatEntity.IsUnitPlayer()`. Only the player branch calls
`AIEventsResponseDispatcher.CreateAttackedByEnemyEvent`, which requests
`Aggro` (4) and reports the merc. With an AI attacker, an active
`AIHeadHunterTactics` registers the attacker. Other guards go straight to
`SynchronizeComponentsToModels` without a direct alarm request.
`AIHeadHunterTactics.get_IsActive` checks `AIController.IsHeadHunter`.
Hearing the shot and seeing an opponent are separate events.

With **Enemy AI** enabled, `EnemyAI.AttackAlerts.cs` (`AfterAttack`) requests
`Aggro` through `AIController.IncreaseAlarmLevel` for each surviving NPC
targeted by another NPC's melee or ranged weapon attack, even on a miss.
This includes moving attacks, overwatch and countershots.
The hook leaves targeting, merc detection and the Head Hunter response to
the game. It skips self-attacks and units already at 4 or higher.
The native alarm writer still refuses DeepSleep and handles group reactions
and persistence [measured, `AIController.IncreaseAlarmLevel`, same build].

### Detection when a merc shoots at a guard

[measured, `GameAssembly.dll`, Steam build 27096291] In the ordinary
single-target firearm path, the game applies the shot result before notifying
the target that it was attacked. A surviving target runs the same reaction on
a hit or a miss. The attacked guard requests `Aggro` (4) for itself and makes
a separate detection report for the shooter:

- **Spotted (3)** if a ray from the guard's attack point hits the shooter
  within the larger of the guard's effective `SightDistance` and the
  `MaxRange` of the guard's active weapon. This reaction has no facing or
  field-of-view check.
- **Hunted (2)** if the ray fails, including when the shooter is outside that
  range or smoke rules prevent the sightline. A separately acquired Spotted
  report still counts. The attacked guard can record the shooter's position
  as an investigation destination even when this reaction reports Hunted.

The shipped Guard (`MonsterType`, 1) has 18 m sight and carries the 30 m
Assault Rifle PL 1 (`Weapon`, 20000). Its direct-attack check can therefore
report Spotted with a clear ray at 25 m, and reports Hunted from the victim
beyond 30 m. Gunshot hearing uses a separate event. A guard killed by the shot
skips its direct-attack report, while a surviving witness can make its own
report. [measured, `Official/data.db`, `Fighter.AttackImpact`,
`RulesUtil.ApplyDamageResult` and `RaycastSightlineCheck`,
`AIController.WasAttackedFrom` and `get_SightDistance`,
`AIEventsResponseDispatcher.CreateAttackedByEnemyEvent`,
`CreateSpottedAttackEvent` and `CreateHeardGunfireEvent`,
`PlayerAlarmLevel.GetUnitAlarmLevel`]

### Merc detection rollback and decay

The installed v3.0.17 (Steam build 27018064) has two paths in `GameAssembly.dll`.

- **A witness dies before its sighting is saved.** A full sighting adds a pending
  Spotted (3) report for that merc, keyed by the reporting guard's ID. The merc's
  effective status is the highest of its saved status and reports from guards
  that are still on the enemy list and alive. Removing the last guard with a
  pending sighting exposes the previous status, which can be Hidden or Hunted.
  A surviving report can still hold the status up. At the global turn boundary
  the game saves any increase and clears the pending reports.
  [measured, `AIEventsResponseDispatcher.CreateSpottedEvent` and
  `IncreasePlayerAlarmLevel`, `PlayerController.IncreaseAlarmLevelFromAI`,
  `PlayerAlarmLevel.GetUnitAlarmLevel` and `UpdateCurrentTurnAlarmLevel`,
  `GameManager.<OnEvent_NewTurnCommand>.MoveNext`]
- **Spotted was already saved.** The passive drop to Hunted is checked at the
  merc's next turn start with `TurnFlagFirstTurn` set. It applies only at
  effective status 3. A stun that ends the activation early can skip the check.
  Any entry in `GameManager.EnemyList` with raw AI alarm **2 or higher** blocks
  it, including guards that display as **Suspicious** at raw 2 and hunters at
  raw 5 or 6. The scan uses the raw alarm alone. A dead enemy can still count
  until it leaves the list. Each merc runs the check separately on their own
  turn, so removing the last blocker between activations can leave two mercs
  at different statuses. This check leaves Hunted unchanged.
  [measured, `PlayerController.StartUnitTurn` and `EndUnitTurn`,
  `AIController.get_UnitAlarmLevel` and `GetAiMapHoverText`,
  `K.Z.Monsters`, `GameManager.ProcessCommandQueue` and
  `OnSignal_RemoveFromEnemyList`]

The Pitched Battle and Live Wire Negotiation security profiles can start
mercs at internal status **Marked (4)**. The merc hover also labels level 4
**Spotted**, and the passive check applies only to level 3.
[measured, `Constants.SecurityAI.SecurityDecks`, `GameManager.AddPlayerCharacter`,
`OnEvent_TurnCommandLoadLevelFinalize`, `PlayerController.StartUnitTurn`,
`OnMapCharacterHoverView.UpdatePlayerCharacter`, `K.Z.Characters`]

Fleeting and the drone-targeted Blackout cap saved detection at Hunted and
clear pending guard reports when effective detection exceeds Hunted.
[measured, `PlayerController.AddEffect`, `PlayerAlarmLevel.ResetAITurnAlarmLevel`,
`Official/data.db` (`Talent`, 11007) → (`Effect`, 11006) and
(`Talent`, 8019) → (`Effect`, 8311)]

Trese Brothers described ordinary recovery as Spotted to Hunted after a turn
without Alerted enemies. The v2.2.11 notes describe restoring the prior status
when a witness dies before reporting. The v3.0.11 notes list a separate fix for
Spotted mercs failing to drop to Hunted after all Alerted enemies are removed.
[Developer replies, February and September 2025](https://steamcommunity.com/app/1021210/discussions/0/594015710347336058/),
[v2.2.11 patch notes](https://steamcommunity.com/games/1021210/announcements/detail/787688820859470126),
[v3.0.11 patch notes](https://steamcommunity.com/games/1021210/announcements/detail/708914968608638109).

`Logs/Nov29.txt` rows 605–610 record death cleanup removing an enemy. The
capture does not record the merc's detection before and after the removal.

### Investigation decisions at levels 0–4

The alarm value and the investigation destination are separate. The regular
alarm writer only raises the value. At turn start, ordinary guards with an
eligible Spotted merc and alarm 3 or higher go straight to combat planning.
Otherwise preplanning can resume an active hunt, try the highest-priority
actionable personal event, then try a security order. The regular preplanning
path falls back to patrol at levels 0–2. A replan during the turn tries
personal events and orders before its hunt and patrol fallbacks. [measured,
`AIController.PrePlanTurn`, `Update`, `HasSpottedPlayerTargets`,
`IncreaseAlarmLevel`]

| Source | Requests level | What the guard does with the event |
| --- | ---: | --- |
| Partial sighting, heard sneak/sprint movement or an accepted player lure | 1 | Records a position and tries to turn toward it immediately. The later movement plan can use that position. The response code tracks whether it has already answered a movement or partial-spot event. |
| Heard gunfire or grenade explosion | 1 | For ordinary guards at 0–1, tries to face the source. The guard can pursue the sound itself if the horizontal distance is less than twice its effective `DetectDistance` or it already has at least three Gunshot Heard records in its event list. A grenade uses a separate radius of three times `DetectDistance` in this branch. Otherwise a gunshot record can be logged as processed and left out of personal movement planning. At 2–4, the ordinary gunshot response skips that immediate rotation, but the close/repeated-sound test can still make a waypoint actionable. |
| Seen smoke token | 1 | The response can create a smoke investigation for an Unaware guard. |
| Find a body, or witness an attack | 2 | A guard below 2 can turn and act on the new event. Body discovery can still be logged by a higher-level guard. The event response distinguishes a new corpse report from a previously known body. |
| Stun-bearing debuff zone | 2 after effect application | The Shock Mine family reaches this handler. Applying the stun normally already requests 3. |
| Sec AI dispatch | 1 or 2 | **2** for a guard or camera reporting an intruder, or a body report. **1** for detected noise, gunfire, a missing agent, trip wire, motion detector, pressure sensor, BioScan field, shock field or faked ping. It is the dispatched unit that receives this floor. |
| Full merc sighting or qualifying opposing-AI sighting | 3 | Requests target-acquisition level. Sightings and already-Spotted targets can lead into combat planning. |
| Merc attack against the guard | 4 | The attacked-by-merc event requests full combat level directly. Combat attack and reposition paths can also promote a guard to 4 when they commit. |

[measured, `AIEventsResponseDispatcher.CreateSuspicionEvent`,
`RespondToEvent`, `CreateHeardGunfireEvent`, `CountGameMonsterEvent`,
`CreateTokenSpottedEvent`, `CreateBodyFoundEvent`, `CreateSpottedAttackEvent`,
`CreateAlertedByDeBuffEvent`, `SendSecurityOrderToAgent`,
`GameMonsterOrderModel.LogEventType`, `TalenTokenBuffZoneBase.TriggerEffect`,
and `AIController.AddEffect`]
The three-shot gate counts existing event records at the time a new report
arrives. The count method itself has no game-turn filter.

`TalenTokenBuffZoneBase.TriggerEffect` calls the level-2 handler on the
triggering non-player unit if the zone's primary effect is a talent debuff
(`EffectClassification = 10`) with `Stunned > 0`. The shipped token talents
that match are **Shock Mine** (`Talent` 76003 → `Effect` 76002),
**Shock Mine Layer** (89146 → 59420) and **Shock Mine Layer Mk II**
(89147 → 59421). All three load token type 10. The zone applies the effect before
calling the level-2 handler. On a successful stun, `AIController.AddEffect`
has already requested 3 and the later call preserves that higher value.
Disorient starts a hunt at the guard's own position and requests 1. The
damage-over-time, drone damage-over-time and life-stealing branches of
`AddEffect` request 1. Brain Worm's targeting effect can request 3.
[measured, `Official/data.db` tables `Talent`, `MonsterTalent` and `Effect`,
`MonsterFactory.LoadTokenPrefab`, `TalenTokenBuffZoneBase.TriggerEffect`,
`AIController.AddEffect`, `IncreaseAlarmLevel`]

For personal events the queue sorts by descending type priority and selects
one that still needs attention. Some examples are attacked 10, full sighting 9,
witnessed attack 8, heard gunshot 5, body or lure 4, movement noise 3, and smoke
2. Sec AI orders are ranked separately. An unreachable point can be resolved
without reaching it. Arrival can resolve the incident and generate a series
of search waypoints around the location. The normal ground guard hunt starts
with 3–4 hunt moves and its counter falls as moves finish. A player lure has
an arrival path that skips starting that usual area search. [measured,
`GameMonsterEventModel.GetPriority` and `NeedsAttentionFromAi`,
`AIEventsResponseDispatcher.RefreshTopPriorityMonsterEvent`,
`RefreshTopPrioritySecurityOrder`, `CreateHuntMoveEvent`,
`AIController.PlanMoveToMonsterEvent`, `PlanMoveToMonsterOrder`,
`GetHuntMoveTurns`, `Update`]
`Logs/Run77.log` rows 15872–15879 show Fifo turning an event into hunt
waypoints. Rows 16006–16010 show Ioda doing so after a security order.

**On Guard is the walk-to-run threshold when a ground guard is chasing.**
A guard can enter `Chasing` while investigating a personal event or following
a security order. Patrolling and hunting add 25 percentage points to the
move-speed modifier at alarm level 1 and above. [measured,
`GameAssembly.dll`, Steam build 27539754,
`AIController.PlanMoveToMonsterEvent`, `PlanMoveToMonsterOrder`,
`CalculateMoveSpeed` and `MoverBase.StartValidatedMoveAction`]

| AI action | Suspicious (level 1) | On Guard (level 2 `Alerted`, Hard Mode hover) |
| --- | --- | --- |
| `Patrol` or `Hunting` | `PatrolSpeed` with the +25 percentage-point modifier | `PatrolSpeed` with the +25 percentage-point modifier |
| `Chasing` | Walk using `PatrolSpeed` with the +25 percentage-point modifier | Run using `AggroSpeed` |

`SetMoveSpeed` adds the patrol modifier to the bonus from active effects.
The `Chasing` branch uses the patrol calculation at levels 0–1 and switches
to `AggroSpeed` at 2+. `Attacking` and `Reposition` also select `AggroSpeed`.
[measured, build 27539754, `AIController.CalculateMoveSpeed` and `SetMoveSpeed`]

The mover uses the resulting speed to convert the available movement and
action points into a path distance. For the shipped Guard (`MonsterType`, 1)
with no active speed effect, chasing speed rises from **3.4375** (2.75 × 1.25)
to **4.25**. With the same points and a destination far enough away, that
allows about **24% more path distance**. A guard can end its move earlier by
reaching the destination. [measured, `Official/data.db` (`MonsterType`, 1)
and build 27539754, `MoverBase.PrecalculatePath`, `CalculateDistanceFromAp`,
`GetTrueMovementSpeed` and `UpdateBase`]

The talent validator separately checks each talent's `MinAlertLevel`.
Shipped examples are Release Drone at 1, Red Shift at 2, and Overwatch at 3.
The shipped `MonsterTalent` table has no minimum at 4 or above.
[measured, `MonsterTalentUseValidation`, `Official/data.db` `MonsterTalent`
IDs 150, 890, and 1, and their `MonsterTalent.Name.*` keys in `Official/en-US.json`]

Level 3 already gets the 3+ combat-planning gates, including the
exception to ordinary distance-based turn skipping and ability to plan
against an eligible Spotted merc without personally spotting them. Level 4
is written when ordinary attack or reposition paths commit. One conditional
difference is that the direct sight checks keep a guard linked to a
security device at zero effective sight distance below 4. That suppression
lifts at 4. [measured, `AIController.PrePlanTurn`, `Update`,
`PlannerExecuteAttackTarget`, `IsTargetVisible`, `CheckIsTokensVisible`,
`AIRepositionPlanner.PlannerExecuteReposition`]

A security-device link is an explicit map-authored reference on a spawner.
The spawned unit stores the device ID and its controller resolves that ID
to a specific object. When both the ID and the object are present and the
unit is below 4, the controller supplies 0 m as its own visual range. At 4
the controller supplies the unit's normal sight range. The device has its
own detection logic. On a qualifying trigger, a camera or another device can
look up its linked unit, raise it straight to 4, and mark the triggering merc
Spotted. The shipped combat message describes the activated unit as a turret.
[measured, `GameManager.TriggerMonsterSpawner`, `SpawnMonster`,
`ReadEnemyBySecurityDeviceId`, `AIController.PopulateModels`,
`get_SightDistance`, `SecurityCamera.Update`,
`SecuritySuperBase.TriggerLinkedEnemy` and
`Official/en-US.json` key `Map.Security.LinkedSecurity.ActivatedTurret`]

### Hover labels, alert pips, and Workshop localization

`RPG.Core.K.Z.Monsters` initializes two arrays of locale keys indexed by levels
0–4. Both use the pattern Unaware, Suspicious, Suspicious, Alerted, Alerted.
`AIController.GetAiMapHoverText` looks up the selected key and appends the
translated text to the unit name. It first checks, in order, whether the unit
is friendly, disoriented, brain-wormed, a member of the Head Hunters faction,
or at VIP Hunter level. Those branches select `Friendly`, `Disorient`,
`BrainWorm`, `HeadHunter` or `VIPHunter` under the same
`Monster.AlertLevel` prefix. All have `.Male` and `.Female` versions.
The bullet meter has its own mapping. [measured, `GameAssembly.dll`, Steam
build 27539754, `OnMapAlarmLevelView.UpdateAIAlarmLevel`,
`STEProgressBar.SetValue`, and `RPG.Core.K.Z.Monsters` initializer,
with locale keys in `Official/en-US.json` under `Monster.AlertLevel.*`]

| Internal guard state | Shipped hover label | Shipped pips | Hard Mode hover label | Hard Mode pips |
| --- | --- | ---: | --- | ---: |
| 0 `Unaware` | Unaware | 0 | Unaware | 0 |
| 1 `Suspicious` | Suspicious | 1 | Suspicious | 1 |
| 2 `Alerted` | Suspicious | 1 | On Guard | 2 |
| 3 `Spotted` | Alerted | 2 | Alerted | 2 |
| 4 `Aggro` | Alerted | 3 | Alerted | 3 |

`OnMapCharacterHoverView.UpdateAICharacter` skips sleeping enemies and uses
the three-pip Aggro display for Head Hunters. The level 5 `HeadHunterVIP`
case does not set a pip count. [measured, build 27539754,
`OnMapCharacterHoverView.UpdateAICharacter` and
`OnMapAlarmLevelView.UpdateAIAlarmLevel`]

The Enemy AI slice changes only the level 2 pip count after the view sets its
shipped colors. See `EnemyAlertPresentation.AfterUpdateAlarms`.

The three effect or allegiance labels can override a guard's ordinary label.
Ally is set by a friendly spawn. Disoriented is set by the Disorient effect,
which makes the guard search around their position. Brain Wormed is set by
a targeting effect that makes enemies attack other enemies and ignore the
mercs for its duration. [measured, `GameManager.TriggerMonsterSpawner`,
`SpawnMonster`, `AIController.GetAiMapHoverText` and `Official/en-US.json`
keys `Job.Effects.SpecialCodes.Disorient` and
`Job.Effects.SpecialCodes.EnemyShootsOwn`]

A Workshop mod can rename the existing keys via `RawText.Generic` or
`upload_content/_data/en-US.json`. An override of `Suspicious` affects levels
1 and 2 together, and an override of `Alerted` affects levels 3 and 4
together. The shipped UI picks the locale key and the pip count in compiled
code. A distinct level 2 key or pip count requires a runtime patch. The
[modding atlas](first-party-modding-atlas.md#tactical-data-and-runtime-inspection)
describes the Workshop data levers and the console command that shows live
values. [Data Parser RawText](https://cyberknightswiki.tresebrothers.com/Modding_Use_Cases#Method_B:_RawSQL_and_RawText_Inside_the_JSON_Data_Parser),
[direct locale files](https://cyberknightswiki.tresebrothers.com/Modding_Data#Directly_Provide_Files_from_Another_Tool).

## Combat entry is gated by Aggro in the captured turns

`[measured, Logs/Run71.log — 63 unit turns across 6 combat turns, 16 named units]`
The split is total. Every turn that ran the combat reposition carried the line

```
#) Identified <merc> that is Spotted+, we are Spotted+, calculating attack vector
#) PlannerExecuteReposition with a Best Shot or Viable Target
```

and every turn that did not, did not.

| Turn starts at | n | Destination source | Ran combat reposition |
|---|---|---|---|
| Aggro | 35 | none — combat reposition | 35 |
| Alerted | 20 | SecurityOrder 19, MonsterEvent 1 | 2, both after escalating to Aggro mid-turn |
| Suspicious | 5 | SecurityOrder 2, Patrol 1 | 2, both after escalating to Aggro mid-turn |
| Asleep | 3 | none | 0 |

**In this Run71 sample, Alerted or Suspicious enemies following a security
dispatch order did not enter the combat reposition path before reaching Aggro.**
Their turn is `Update 4.1) We have a valid destination with
source SecurityOrder at (x,y,z) which is N m away`, it walks there, and on
arrival `UnitMover has stopped, Chasing State Returning to Planning from
Chasing` and the turn ends. The distance it stops at is the order's destination,
not a range to your team. Worked cases: Thedo on turn 5 (Alerted, SecurityOrder
12.0 m away) and Qapo on turns 3, 4 and 5 (Alerted, SecurityOrder 18.7 m away on
turn 5), both stopping short of the fight; Qapo reached Aggro only on turn 6 and
repositioned and attacked in the same turn. Psi on turn 3 does it from
Suspicious. An enemy that runs up, stops with action points to spare and ends
its turn has arrived at its order, and nothing about range or the reposition
planner is involved.

In Run71, `P) Alarm level spotted, will not skip` appears on exactly the 35
Aggro-start turns and nowhere else; `P) we are asleep (Asleep)` on the 3 Asleep
turns. Run77 also prints the spotted line for Spotted and HeadHunterVIP turns.

### Combat-reposition sequence

```
#) Planning classic reposition to closest viable target: <merc>
#) Reposition planning completed with 58 options
#) Trying reposition to weight 33 at RPG.Control.RepositionOption
#) Succeeded and starting preplanned movement.
Finished AiCurrentState.Reposition
#) have repositioned, attacking Best target of 2
```

39 planner runs, 37 reaching `Trying reposition`, 37 succeeding, 27 ending in an
attack. `fullMove` was `True` 32 times and `False` 7. Every one of the 26 runs
whose hint block said `Impassible Blocked? True` was `fullMove = True`; all 7
`False` runs had `Impassible Blocked? False`, and 5 of those 7 also had
`Inside Optimal: True`. A unit already in optimal range with a clear path is the
case that shifts rather than advances `[fitted]` — the three printed hints do not
determine it on their own.

## Run77: a live fight and separate grenade actions

`[measured, Logs/Run77.log]` The capture has 86 named unit turns across game
turns 1–12. The starting alarm tiers were Alerted 43, Suspicious 15, Unaware 10,
Aggro 9, Asleep 5, HeadHunterVIP 3 and Spotted 1 (`TURN LOG` blocks, lines
8629–24030). Five turns changed tier: Qupo Spotted → Aggro (turn 2, line 9528),
Sitha Suspicious → Aggro (turn 3, line 11829), Fifo Suspicious → Alerted (turn 5,
line 14128), Zyn Suspicious → Alerted (turn 7, line 17296), and Drako Alerted →
Aggro (turn 11, line 21640). These are end-of-turn observations; the log does
not identify every event that caused a change.

The buffered turn logs and the owner-tagged live traces both show 15 combat
reposition calls: `PlannerExecuteReposition(..., fullMove)` was `True` 12 times
and `False` 3 times (trace lines 9481–21603). The 15 turns started Aggro 9,
HeadHunterVIP 3, Spotted 1, Suspicious 1 and Alerted 1. The last three ended
Aggro. Sitha began with a SecurityOrder destination and Drako with a
MonsterEvent destination; each logged another `AiCurrentState.Planning` pass
before combat reposition (lines 11834–12023 and 21645–21668). Qupo's Spotted
turn chose an enemy target, shifted, then logged `Attacking - Target is invalid`
(lines 9535–9570). A reposition call therefore does not by itself establish a
completed attack.

`[measured, Logs/Run77.log]` Brain Worm was used before Qupo's turn (lines
9034–9046), and Qupo's planning named Gux and Jeq, both enemies, as viable
targets (lines 9535–9547). `[source: David]` Qupo was the Brain Worm target;
the debuff made this first attacking enemy turn against its allies. The log
does not itself name the Brain Worm target.

`[measured, Logs/Run77.log]` Drako followed a SecurityOrder on turn 10 (lines
20678–20685), then entered combat reposition and a Fighter action on turn 11
(lines 21624–21633 and 21640–21692). `[source: David]` Drako was a normal guard
sent by security dispatch; he turned, saw the team, and was the only other
enemy who actually attacked during this mission.

The three HeadHunterVIP turns name Dakota as the target and say `VIP Hunters
cheat and always know about the VIP` (lines 12391–12560). Eight Aggro turns
for Saga, War Elephant, Kabo and Pota instead print `Head Hunters cheat and
always know about the target` while naming multiple mercs (lines 14525–16223).
Those are the game's own planning messages; the capture does not reveal how
the individual units were selected for these roles.

`[measured, Logs/Run77.log]` Zyn (F-Duster, entity 1154) ran an
`AIGrenadeFighter` action ending in `AttackImpact()` on turns 7, 8, 9, 11 and
12 (live lines 17276–17290, 18055–18069, 19442–19456, 22213–22227 and
23628–23643). Its named turn log ended Alerted on all five turns (lines
17296–17304, 18075–18345, 19462–19475, 22233–22246 and 23649–23701).
None of these turns logged combat reposition. Thus the standard combat
reposition path does not cover this grenade action. The log does not name the
grenade target.

`[measured, Logs/Run77.log]` The trace setup announced patches for
`AIController.CanMove` and `AIRepositionPlanner.AddTurnRepositionLog` (lines
2206 and 2266), but neither emitted a live trace row. Other traced methods did,
including 15 `PlannerExecuteReposition` rows and 52
`PrintTurnRepositionLog` rows. The silence leaves it unresolved whether these
two append/decision methods were not called or their patches did not observe
the calls.

## How the combat reposition planner chooses a move

These branches are from Steam build 27018064, in
`GameAssembly.dll`.

- **Shift preserves a firing position.** `AIRepositionPlanner.CalculateRepositionOptions`
  uses Shift when the request permits a partial move and the guard can pay its
  weapon's AP cost. Its movement budget is what remains after that cost.
  `RepositionOption.CalculateShiftWeight` rejects positions with no firing
  line. If the current position has both cover from the target and a firing
  line, the function multiplies its base weight by five before applying the
  cover and distance multipliers. [measured, `AIRepositionPlanner.CalculateRepositionOptions`,
  `RepositionPlanner.CalculateShiftWeights`, `RepositionOption.CalculateShiftWeight`]
- **Full combat movement scores reachable positions.** The full mover can
  sample around a planned point toward the target and fall back to samples
  around the guard. It requires a path to the sampled square within its
  movement budget. In the ordinary local fallback, it passes
  `ignoreRequirementMoveFromPointToTarget = true`. This bypasses both the
  requirement for a valid onward path to the target and the rejection for a
  longer remaining path. Closing straight-line distance and entering weapon
  range help the score. Cover and a firing line can outweigh that progress.
  The guard's current position can also enter the full-move list at weight
  zero. [measured, `RepositionPlanner.CalculateCombatWeights`,
  `TryAddCombatWeightPossiblePosition`, `RepositionOption.CalculateCombatWeight`]
- **Executing the list can produce zero movement.** The planner tries higher
  weights first and runs `PrePlanMovement` on each proposed move until one
  succeeds or the list is exhausted. If it reaches the current-position
  option, it marks repositioning used and returns to `Planning` immediately.
  If every proposed move fails, it tries post-action talents, which can clear
  all remaining AP. Even an accepted movement plan can be shortened by the
  mover's AP limit or adjusted for cover and other characters.
  [measured, `RepositionPlanner.CalculateCombatWeights`,
  `CalculateShiftWeights`, `AIRepositionPlanner.PlannerExecutePlannedReposition`,
  `AIController.PrePlanMovement`, `PlannerExecuteTalentPostActions`,
  `MoverBase.PrecalculatePath`]
- **A new turn can make the same choice.** The ordinary turn reset clears the
  two reposition flags. Each setup clears the old candidate list and scores
  fresh samples. The ordinary `AIController.Update` calls pass
  `advanceAlongPath = false`. The Head Hunter's post-shot advance enables
  the separate path-advance branch when `AdvanceAlongPath` is enabled.
  That branch requires at least one metre of progress along a valid
  navigation route and falls back to combat weights if it has no options. A regular guard can repeatedly hold safe cover or take
  short moves without shortening the route around an obstruction.
  [measured, `AIController.Update`, `AIHeadHunterTactics.TryPostShotAdvance`, `Reposition`,
  `AIRepositionPlanner.StartUnitTurn`, `CalculateRepositionOptions`,
  `RepositionPlanner.Setup`, `RepositionOption.CalculateWeightToAdvance`]

## Hard Mode enemy planning

On the ordinary first-acquisition path, `AIController.IsTargetVisible`
can confirm a merc immediately within 5 m once the cone and sightline tests
pass. Beyond 5 m, that path checks whether the sight slider has reached the
merc's distance. `FloorConeLowCoverCheck.CalculateSlider` grows that
distance over game time while the guard has an eligible sightline.
[measured, `GameAssembly.dll` Steam build 27018064]

`EnemyAI.AfterPlayersVisible` tracks a sighting while the native sightline
flag is true and the sight check still returns false. When a patrol, chase
or hunt stops and still has spendable movement, `BeforeTravelCompletion`
lets the native slider update run before the handler can clear the
remaining points. `AfterReadyToEnd` also lets the next visibility check
run if turn completion would come first. The wait ends when sight is lost,
the budget runs out or the slider's time to reach the outer edge plus one
second for smoothing has elapsed. Full confirmation uses the normal
sighting event and queues `Planning`.

A corpse can also interrupt a patrol, chase or hunt. `EnemyAI.BeforeBodyCheck`
records whether the guard was moving on its own turn. `BeforeTravelCompletion`
protects the next planning pass only when the game accepts the discovery and
switches the guard to `Planning`. The game still decides whether to stop and
which event to pursue. [measured, `GameAssembly.dll`, Steam build 27737424,
`AIController.CheckDeadBodiesVisible`, `AIEventsResponseDispatcher.CreateBodyFoundEvent`,
`RespondToEvent` and `StopMoveAndRotate`]

For either interruption, `AfterReadyToEnd` can defer turn completion while
the guard has positive initiative, can move and has enough action or move
points to spend. `BeforeInvestigateTalent` releases the hold as soon as the
game starts planning, even if it chooses another action. Discovering a body
preserves the guard's chance to replan after spotting a merc later that turn.
The mod grants no extra points. A deferred body response writes
`Deferred turn end until planning began after a mid-turn body discovery.`
to the guard's turn log.

`EnemyAI.BeforeReposition` requests the game's path-advance options when an
ordinary guard is repositioning and the game's attack validator rejects
every proposed target. The game tries to plan a valid move that shortens the
remaining nav route. Its combat weights remain the fallback when no
advancing position can be planned. See the
[Enemy AI switch](config-reference.md#enemyai).

## Measured reposition-planner behavior

All of this is `[measured, Logs/Run71.log]`: 41 option tables, 704 candidate
positions, 16 named units, every enemy at PL 18.

### Line of sight and the range band in this capture

`No Line of Sight` (49 rows) and `Beyond Flank Allowance` (17 rows) appear
**only** in tables whose hint block says `Inside Max: True`. Zero of either when
the target is beyond max weapon range.

Out of max range, a position without line of sight is not discarded — it is kept
and scored as `Advancing!`, `Getting into range!` or `Getting optimal range!`.
In range, it is discarded. So an out-of-range unit plans from a candidate set in
which nothing can shoot: all 13 out-of-range tables contained zero positions with
line of sight, and in every one the winning position had none.

### Cover weights in this capture

Perfect separation across 114 rows:

| label | n | Cover From Target | Cover Points | Cover Weight | Dist Weight |
|---|---|---|---|---|---|
| `Advancing!` | 53 | `-` on all 53 | 0 on all 53 | 1.00 on all 53 | 1.25 |
| `Getting optimal range!` | 138 | `-` on all | 0 on all | 1.00 on all | 2.50 / 1.50 / 1.25 |
| `Taking cover!` | 61 | `X` on all 61 | mean 2.18, max 3 | 4.50 (42) or 3.50 (19) | 1.00 - 2.50 |

The label names what the square offers. A unit that runs straight at the player
without taking cover had no candidate square with cover from the target; every
option it saw carried Cover Weight 1.00 in those tables.

`Cover Weight` takes the values 1.00, 3.50 and 4.50; `Dist Weight` takes 1.00,
1.25, 1.50, 2.25 and 2.50. Cover therefore multiplies by up to 4.5 against a
distance term that never exceeds 2.5.

### A unit out of range can stop almost where it stands

Best option's resulting distance, for every unit whose target was beyond max
range:

| unit | start | after | closed | winning label |
|---|---|---|---|---|
| Gux (WB Guard) | 60.30 | 38 | 22.3 | Advancing! |
| Fwi (WB Assault) | 54.69 | 31 | 23.7 | Advancing! |
| Rhi (WB Assault) | 46.47 | 23 | 23.5 | Advancing! |
| Uma (WB Guard) | 47.07 | 29 | 18.1 | Getting into range! |
| Gux (WB Guard) | 37.95 | 18 | 20.0 | Taking cover! |
| Alto (WB FireCOM) | 37.61 | 17 | 20.6 | Getting optimal range! |
| Thul (WB Assault) | 32.45 | 12 | 20.5 | Getting optimal range! |
| Fwi (WB Assault) | 30.82 | 8 | 22.8 | Taking cover! |
| Omxi (WB FireCOM) | 27.53 | 14 | 13.5 | Getting optimal range! |
| Rhi (WB Assault) | 22.20 | 10 | 12.2 | Flanking! |
| **Alto (WB FireCOM)** | **26.77** | **19** | **7.8** | **Taking cover!** |
| **Thedo (WB FireCOM)** | **30.58** | **30** | **0.6** | **Taking cover!** |

The two outliers are also the two largest candidate sets, 49 and 58 options
against 3-35 everywhere else.

### Both a straight-line and a path distance are tracked

Every table's hint block prints both: `Starting Distance: 4.153407 / Nav:
17.594`. `RepositionOption` carries `DistanceToTarget` and
`NavDistanceToTarget` as separate fields, and each option row has a `Nav Assist`
flag `[measured, CoreRPG_v1.dll metadata]`.

The two diverge often and by a lot. 7 of 39 tables had a nav-to-straight-line
ratio of 1.47 or more: Beta 4.15 / 17.59 (ratio 4.24), Uma 5.15 / 13.41 (2.60),
Gux 5.55 / 11.32 (2.04), Sixo 7.69 / 14.01 (1.82), Beta 17.69 / 31.15 (1.76),
Qupo 13.32 / 19.84 (1.49), Epsilon 11.87 / 17.51 (1.48). That is the shape of a
position that is close through a wall and far around it.

## `FlankAllowance`

[measured] In `Logs/Run71.log`, row 9087 gives Rhi's 97.1° candidate
weight `-1` and the label `Beyond Flank Allowance`. Its `LOS?` and
`Cover From Target` fields both show `-`.

[measured] The combat reposition planner reads the moving enemy's
`MonsterTypeModel.FlankAllowance`. It measures the 3D angle at the target
between the rays to the enemy's current position and to the proposed
destination. A move straight toward the target that stops short of it
measures 0°.
The candidate passes when its angle is at most half the effective allowance.
In the close-range calculation, `d` is the straight-line distance in metres
from the candidate destination to the target.

```text
effective = FlankAllowance
if d < 10 and FlankAllowance < 180:
    effective += (180 - FlankAllowance) * clamp((12 - d) / 10, 0, 1)
maximum_angle = effective / 2
```

With an allowance of 120°, the maximum angle is 60° at 10 m or more,
81° at 5 m, and 90° at 2 m or less. Source is `GameAssembly.dll`,
Steam build 27308830, in `RepositionOption.IsPointWithinAngleView`,
`CalculateShiftWeight` and `CalculateCombatWeight`.

[measured] Both planners run their angle check before evaluating the
candidate's firing line and cover. A failed check leaves those log fields at
their defaults. Raising the allowance can let a wider move reach scoring.
Source is `GameAssembly.dll`, `RepositionOption.CalculateShiftWeight`
and `CalculateCombatWeight`.

- **Shift** always runs the angle check in `CalculateShiftWeight`. A failed
  candidate gets weight `-1` and stays in the ranked list. Source is
  `GameAssembly.dll`, `RepositionOption.CalculateShiftWeight` and
  `RepositionPlanner.TryAddShiftWeightPossiblePosition`.
- **Full combat movement** runs the check when its two navigation-distance
  inputs (enemy to candidate and candidate to target) add up to less than 30 m. A failed candidate gets weight `-1` and `IgnorePoint`, so
  the planner skips adding it to the list. Source is `GameAssembly.dll`,
  `RepositionOption.CalculateCombatWeight` and
  `RepositionPlanner.TryAddCombatWeightPossiblePosition`.

[measured] Examples from the shipped `MonsterType` rows in `Official/data.db`:

| Archetype | Power group ID | PL 1 | PL 10 | PL 18 |
|---|---:|---:|---:|---:|
| WB Guard | 40000 | 60 | 90 | 90 |
| WB Assault, WB FireCOM, Suppressant | 40002, 40003, 530 | 90 | 115 | 115 |
| WB Captain | 40001 | 120 | 180 | 180 |
| Guard Sniper | 200 | 90 | 180 | 180 |
| Hover Tank | 1100 | 120 | 120 | 120 |

## An alarm level that rises mid-turn is noticed sometimes, not always

`[measured, Logs/Run71.log]` A unit that is already Aggro when
`AiCurrentState.Planning` runs always fights: 35 turns, 35 combat repositions.
The question is what happens when the alarm rises *after* planning has already
committed the unit to a destination.

Ten units escalated to Aggro during a turn. Two of them had no destination and
were Aggro by the time the first `Planning` pass ran, so they fought on it (Gux
and Uma, turn 1). The other eight were mid-move on a `SecurityOrder` or
`MonsterEvent` destination when the escalation happened. **Two of those eight
noticed and redirected; six did not.**

The observable difference is a second `AiCurrentState.Planning` pass *during*
the move, before any reposition:

```
AiCurrentState.Planning
Update 4.1) We have a valid destination with source SecurityOrder at (...) 24.15448 m away
   [88 frames of movement]
AiCurrentState.Planning                                    <-- second pass
#) Identified Panther that is Spotted+, we are Spotted+, calculating attack vector
#) PlannerExecuteReposition with a Best Shot or Viable Target
```

The six that failed have exactly one `Planning` line, then the movement frames,
then `AiCurrentState.PostTalentAction`. The Spotted+ check is never re-run, so
the unit walks out its order and the turn ends with it newly Aggro and having
done nothing. Across all 23 destination-following turns in the capture, only
those two ran a second `Planning` pass.

| turn | unit | destination | move frames | second Planning | nearest Aggro ally at turn start |
|---|---|---|---|---|---|
| 4 | Omxi (WB FireCOM) | SecurityOrder 24.2 m | 89 | **yes** | 7.7 m |
| 6 | Qapo (WB Assault) | MonsterEvent 10.2 m | 59 | **yes** | 19.0 m |
| 3 | Epsilon (Suppressant) | SecurityOrder 24.0 m | 56 | no | 18.8 m |
| 3 | Qupo (Guard Sniper) | SecurityOrder 23.5 m | 39 | no | 1.6 m |
| 4 | Sixo (WB Captain) | SecurityOrder 32.3 m | 179 | no | 28.7 m |
| 4 | Alto (WB FireCOM) | SecurityOrder 22.5 m | 149 | no | 10.6 m |
| 5 | Thedo (WB FireCOM) | SecurityOrder 12.0 m | 179 | no | 12.3 m |
| 5 | Oju (WB Captain) | SecurityOrder 15.7 m | 180 | no | 1.5 m |

### Skipping a turn interrupts the movement on ShareAlertLevel or VisualDetectPlayer

`[measured, Run71.log]` Skipping an enemy turn routes it through a fast-forward
that carries an interrupt reason:

```
AIC.FastForward Turn Called with Mover=True and ShareAlertLevel
FastForward distance to interruption is 6.376199 and 6.421266 vs final point 12.79746
CompleteFastForwardMovementWhenMoving (-26.43, 0.03, 2.60) ... Moving and RotationReached
```

14 of the 63 turns called it. The reason was `None` on 10 and named on 4, and
**exactly those 4 produced a distance-to-interruption line**:

| turn | unit | reason | fast-forward stopped at |
|---|---|---|---|
| 1 | Rhi (WB Assault) | `ShareAlertLevel` | 50% of the final point |
| 2 | Rhi (WB Assault) | `ShareAlertLevel` | 79% |
| 3 | Beta (WB Guard) | `ShareAlertLevel` | 69% |
| 3 | Qapo (WB Assault) | `VisualDetectPlayer` | 55% |

`MoverBase.fastForwardWhenMoveDistanceBeforeInterrupt`
`[measured, CoreRPG_v1.dll metadata]` is the field behind it. The two named
reasons are exactly the two events a player describes as "it stopped the moment
it noticed something".

What this does **not** establish is that the unit's movement is truncated.
`CompleteFastForwardMovementWhenMoving` hands back to normal movement, and
Qapo's turn-3 move covered its full 24.1 m despite being interrupted at 55% of a
19.1 m segment. So the interrupt ends the *fast-forward*, and the rest is played
out at normal speed. Whether that also changes what the unit decides is
`[unverified]`.

### No post-stop window or clean turn-length measure

`[measured]` Counting the turn manager's own `ReadyToEndTurn` polls between a
movement-stop marker and the unit's next `-> True`: 0 polls in the large
majority of cases, with a handful at 1, 2 and ~32. There is no consistent
window in which a stopped unit sits before its turn resolves, so a "timeout
after standing still" does not show up in this capture.

Frame counts cannot establish a per-turn time budget in this capture. Skipped
turns are fast-forwarded, compressing their frame counts, and 14 of the 63 turns
were skipped. Excluding them leaves no stable relation: Omxi on turn 3 took 11.1
frames per metre against 1.3–2.9 for neighboring turns.

Log-order rules:

- **The Unity TURN LOG is buffered and flushed when the turn ends.** Its lines
  appear in the file after the turn they describe, so they cannot be interleaved
  with live `[MoverBase]` or `TRACE` lines, and trace rows that sit inside a
  `TURN LOG` block usually belong to the *next* unit. Order within the buffered
  blob is real; order between the blob and anything else is not.
- **`[MoverBase] Calling() stop because we are at the destination and rotation`
  is the arrival marker**, 68 occurrences. `Update.Patrol/Chasing) UnitMover has
  stopped` is only the Patrol/Chasing handler; its absence does not establish
  that a unit failed to arrive.

### What triggers a second planning pass

These branches are from Steam build 27018064, in
`GameAssembly.dll`.

- **A sighting can queue planning.** In `Patrol`, `Chasing` and `Hunting`,
  `AIController.Update` calls `CheckPlayersVisible`. A successful sight check
  invokes `CreateSpottedEvent`, which requests alarm 3 and can stop the move
  with AP recoup enabled. The caller sets the activity to `Planning` unless
  it is already `Delaying` or `EndingTurn`. It then returns without running
  planning in that update. The direct player-attack response requests alarm 4
  and can also stop movement. Both event handlers pass
  `changeStateToPlanning = false` to `StopMoveAndRotate`. On the ordinary
  sighting path, it is the caller's activity check that queues planning.
  [measured, `AIController.Update`, `CheckPlayersVisible`,
  `WasAttackedFrom`, `AIEventsResponseDispatcher.CreateSpottedEvent`,
  `CreateAttackedByEnemyEvent`, `StopMoveAndRotate`]
- **Turn completion runs first.** On the next update, `ReadyToEndTurn`
  is checked before the activity switch. It requires a finished AP budget,
  an idle action scheduler and a state other than `EndingTurn`.
  `ActionPoints.IsTurnFinished` accepts initiative at or below zero or
  general AP below the minimum spend of 10 internal units. Move-only points
  are excluded from that threshold. A positive result sends the guard to
  `PostTalentAction` or `EndingTurn`, even if its state was just set to
  `Planning`. The normal 0.25-second end delay postpones the handoff after
  `EndingTurn` is selected. [measured, `AIController.Update`,
  `ReadyToEndTurn`, `EndUnitTurn`, `ActionPoints.IsTurnFinished`,
  `ActionPoints..cctor`]
- **A stopped patrol can discard its AP.** `Patrol` and `Chasing` check for
  a sighting first. If that check does not queue planning and the mover is
  inactive, the same handler sets `Planning` internally and checks whether a
  personal event or order can start a hunt. The ordinary no-hunt fallthrough
  clears all AP. Confirmed arrival stores the waypoint for advancing patrol,
  but the same AP clear also runs when arrival is false. The finished-hunt
  branch also sets `Planning` and clears AP. Those writes can leave
  `ReadyToEndTurn` taking priority on the next update.
  [measured, `AIController.Update`, `ActionPoints.RemoveAllActionPoints`]

### The zero-root-motion timeout

`MoverBase.OnAnimatorMove` accumulates time while the movement animation
produces effectively zero root-motion velocity and resets the count when
velocity returns. The mover constructor gives `ZeroVelocityExitTime` a
six-second default. Past that threshold it calls
`Stop(forceInteruption: true, recoupAp: false)`. A cost-bearing validated
move debits its points up front, so this stop can leave the guard out of AP
even though it barely moved. The mover ends the move and releases the action
scheduler. The controller then applies its normal turn rules.
[measured, `MoverBase..ctor`, `OnAnimatorMove`,
`StartValidatedMoveAction`, `SpendMoverActionPoints`, `Stop`, `EndMovement`,
`AIController.ReadyToEndTurn`]

### Additional observed state behavior

`[measured, Logs/PlayedLogA.txt]` 46 turns, every one `Starting turn as Alerted`
and `Ending turn as Alerted`. Not one transition between tiers was captured, and
no tier other than Alerted appeared as a turn state.

`[measured, Logs/PlayedLogB.log]` eight `[!!] Wakes up from Asleep and rolls
Initiative of N` — waking rolls initiative on the spot.

`[measured, PlayedLogA.txt]` alarm decays on a schedule: ` [-] Alarm Reduced by 0`
fires once per game turn, immediately after `## PROCESSING NEW TURN (n)` and
before the monster-event tally. It reduced by 0 on all seven turns captured, so
the decay step exists and its size under other conditions is unknown.

Hunting carries a turn budget: `H) Completed Hunt Move this turn, reducing Hunt
Turns to N`, observed counting 3, 2, 1, 0 (`AIController.GetHuntMoveTurns()`).
A hunt ends with `H) Hunt to target is COMPLETED AI Position=(...). Cancel Hunting.`

## Two turn shapes

**Nothing to do** — 40 of 269 turns. `PrePlanTurn` returns `True` and the unit
ends without moving:

```
PrePlanTurn                                      -> True
ReadyToEndTurn                                   -> True
AddTurnLog  AiCurrentState.PostTalentAction
AddTurnLog  AiCurrentState.Attacking - talent try no target
AddTurnLog  #) Considering valid filter options after Reposition 0
ReadyToEndTurn                                   -> True
```

**A patrol leg** — 229 of 269. `PrePlanTurn` returns `False` and the turn runs
live, `ReadyToEndTurn` polled once a frame while the unit walks:

```
AddTurnLog  P-Patrol) Destination is set ((2.05, 0.01, 18.81)) and SKIP FLAG = False
PrePlanTurn                                      -> False
ReadyToEndTurn  x31                              -> False
AddTurnLog  AiCurrentState.Planning
AddTurnLog  Update 4.1) We have a valid destination with source Patrol at (...) which is 12.57 m away
AddTurnLog  Update 4.1) Starting UnitMover for patrol
ReadyToEndTurn  x60-x239                         -> False
AddTurnLog  Update.Patrol/Chasing) UnitMover has stopped, Patrol State Returning to Planning from Patrol
AddTurnLog  Update.Patrol/Chasing) have arrived at patrol waypoint, setting up patrol point advance and ending turn
ReadyToEndTurn                                   -> True
<the same three-line coda>
```

`PrePlanTurn -> True` is not "the unit is busy": every `True` in the sample was
followed immediately by `ReadyToEndTurn -> True` and a turn with no movement.
A stunned unit is the exception to both shapes — `P) we are Stunned!`,
`PrePlanTurn -> False`, then `ReadyToEndTurn -> True` straight away.

## The coda is not a bug signature

Every traced turn ends with the same three lines, whatever it did:

```
AiCurrentState.PostTalentAction
AiCurrentState.Attacking - talent try no target
#) Considering valid filter options after Reposition N
```

24 codas in the sample; 23 carried the `Reposition` line (the stunned unit's did
not). `N` was 0 fourteen times and 1 nine times. These fire after a *completed*
patrol move as readily as after a no-op turn, so "Attacking - talent try no
target" means the end-of-turn talent check found nobody in range. It is not
evidence that a unit failed to act.

## A patrolling unit ends its turn on arrival

`have arrived at patrol waypoint, setting up patrol point advance and ending
turn` closed 9 of the 15 patrol legs in the sample. The turn ends at the
waypoint whatever action points remain: patrol legs are not sized to the AP
budget. An unaware patroller that walks into the player's line of sight,
reaches its waypoint and stops has done exactly this and nothing is wrong.
`[fitted]` as the explanation for a single such sighting in this session — the
trace carries no per-unit identity in this capture, so no row can be matched to
a particular enemy. The identity tag added to `Trace.cs` afterwards closes that
gap.

Every `Destination is set` line in the sample carried `SKIP FLAG = False`,
15 of 15.

## Empty instruments in the baseline capture

An instrument's silence is not evidence, so what was watched and stayed empty:

- **No combat reposition.** `AIRepositionPlanner.CalculateRepositionOptions` and
  `PlannerExecuteReposition` were patched and produced zero rows in 3,600 lines.
  All 801 `RepositionOption.LogThis` rows end `Hunting.`, so only
  `RepositionPlanner.CalculateHuntWeights` ran. The `fullMove` boolean that picks
  advance over shift was never evaluated, so the half-move question
  ([`TASKS.md`](../TASKS.md)) has no data yet.
- **`AIController.CanMove` produced zero rows** across both captures while
  patched. Not called on these paths, or the patch did not take; unresolved.
- **`AddTurnRepositionLog` produced zero rows while `PrintTurnRepositionLog`
  fired 104 times.** Either the reposition log is printed empty, or the patch
  did not take. Both are one-line string appends, which is the IL2CPP
  body-folding trap in [`gotchas.md`](gotchas.md) `[fitted]`. The instance tag
  disambiguates it: a folded call now surfaces with its real owner in the tag.

## Instrument limits

- **One per-frame message can eat a whole cap.** `#) Execute Talents for
  Investigate Action 0` repeated 278, 240 and 106 times consecutively and took
  630 of the 800-line `AddTurnLog` budget. `Trace.cs` now collapses consecutive
  identical lines and a suppressed repeat does not count against the cap.
- **Trace printed no instance** before that same change, so two units' turns read
  identically. It now prefixes `[<UnitDisplayName> #<EntityId>]`, and a type with
  neither (`AIRepositionPlanner`) is named through its owner.
- **A tail capture is not a capture.** `Logs/PlayedLogA.txt` is the end of a
  session: `AddTurnLog` and `ReadyToEndTurn` had already hit their caps, so it
  holds only `LogThis`, `PrintTurnRepositionLog`, `PrePlanTurn` and `CanHunt`.
