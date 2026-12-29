# Hire Everyone Workshop mod

`scripts/build_hire_everyone.py` prepares additive character availability for
the `HireEveryone` Modkit project and the requested local Workshop folder
`3841540859`. The builder does not run the game, open a save, activate a mod,
or submit anything to Steam.

## Scope and authoring

The explicit `HUB` and `STARTERS` declarations own the authored characters.
The builder reads individual offers under the shipped Hub recruit categories.
It checks that the authored Hub recruits still exist and that the shipped
combat starter roster matches `STARTERS`. Additional Hub candidates
appear as **Outside mod scope** and can stay outside the starting roster.
Content and localization come from the official database and locale through
the [static reader](static-data.md).

The export reserves numeric content IDs `567000–568063` and appends
`_HireEveryone` to new string IDs. It keeps shipped references, including the
shared Hub and Origin group names. SQLite assigns its internal row IDs.
Start a new campaign for this namespace. Earlier test campaigns stored the
previous template and story node identifiers.

Hub characters receive separate starting-only Backstory templates. Their
new templates use BackstoryGroup 1. The shipped class sets the default starting
group. The Editor can assign any of the three groups to an included Hub recruit.

| Starting group | NewGame slot | Opening mission setup |
|---|---|---|
| Vanguard / Agent EX | 3 | Uses the shipped stealth group's deployment rows. Underway Racer and Eye in the Sky default to this slot and receive `JobMem_Stealth` for story casting. |
| Hacker / Wireghost | 4 | Uses `PersonID_StartingHacker` for story casting |
| Other combat classes | 5 | Uses the shipped combat group's deployment rows |

In 3.1.7, New Game assigns the selected merc a
`PersonID_StartingGroup_<slot>` tag. Both origins deploy slots 3 and 5
through shared `CharAltStart` and `CharacterStatus` conditions that target
those tags. Slot 4 has no pair. [measured] `Official/data.db`,
`BlockCondition` 717–720 and 835–838, `Tag` 509101–509103, and the shipped
`GameAssembly.dll`, `NewGameDataManager.CreateMercFromBackstory` at RVA
`0xBC8EC0` and `AddStartingGroupTag` at RVA `0xBC42E5`–`0xBC4418`.
The exporter uses the selected slot with the native deployment rows.
For older snapshots with actor-specific origin rows, it adds the matching
deployment pair for each included Hub recruit.

The Vanguard and Agent EX opening tips in both origins check for a character
with the relevant class tag. In the first Null Deal safehouse conversation,
the quantum-rider line uses the stealth casting tag to find its speaker.
The first Syndicate Debts safehouse conversation uses the combat casting tag
for the question about the crew's next move. The exporter casts line 5 of
`D_SynDebts_Intro` and removes its duplicate at line 6.
The alternate Forward Op vignette matches an active merc with `JobMem_Stealth`.

When the export places Underway Racer in slot 3, a reload block also restores
`JobMem_Stealth` to existing Racer starters that lack both casting tags. It
checks the saved starter setup flag and Racer's presence in the roster before
applying the same tag action used at New Game.

On safehouse load, a separate reload block checks for Potato and Dancehall.
If both are absent, it gives the starting stealth merc one of them at random
and applies that contact's shipped relationship tags in both directions. The
block uses the campaign's starter flags and the exported slot assignments to
find the merc. Use the campaign's original starting groups when exporting the
repair for an older save. The relationship sources are `Official/data.db`,
`BlockCondition` 497–498 and 530–531. [measured]

The clones preserve native class, cosmetics, implants, base trait fields,
identity and tags. Their initialization sets the native hired flag, runs the
starter's supporting cast and relationship setup, and queues their **Finish
Backstory** node. The prompt is eligible for the timeline and roster page
when the Origin sets `Origin_Completed`. A roster check uses the starter's
permanent actor ID. The deadline is staggered from four to seven turns after
the node is queued. At expiry the node opens the current conversation and
hands off to a roster prompt so the player can resume a dismissed dialogue.
Both entry points share the same completion flags.

The timeline skips active story nodes whose stored `ExpiresTurn` is `-1`.
[measured] Shipped `GameAssembly.dll` on Unity 6000.3.12f1,
`SaveManager.PopulateTimelineEvents` at RVA `0xF54EC6` and
`GameDataManager.BuildStoryNode` at RVA `0xAC0D8F`–`0xAC0E74`.

`scripts/hire_backstories.py` adapts each reviewed Hub conversation into two
choices. The timeline and roster use the **Finish Backstory** label. The
conversation opens with the merc's greeting. The trait choice leads to the
follow-up, with the Face question and the trust warning removed. The follow-up
choice plays the reply, applies its
effects, and closes the prompt. An interrupted conversation resumes from
its saved choice. Starter setup creates fixed contacts by their shipped
backstory and reuses existing contacts by identity. Opening an unfinished
conversation also checks for missing setup contacts. The exporter checks the
actors and interpolation targets in each choice and reply. The three Fireteam
Shadow Wolf options describe the contact by role. The chosen survivor is
created before their name appears in the reply. The exported English dialogue
and choice labels include starter-only copyedits. The shipped Hub conversations
handle later recruitment. Menu descriptions use the native backstory text when
available, otherwise the associated trait text.

Finish Backstory uses the shipped Hub sponsor requirements and trait choices.

The 3.1.7 **Snatch Team** Breacher defaults to starting slot 5. Finish
Backstory retains the shipped Room Clearer, Interrogator, and Secretive trait
choices, the Warner-Braun liaison, and the choice of three enemy contacts.
The shipped informant casting rules run first, with Origami available as
the guaranteed fallback. [measured] `Official/data.db`, `Backstory` 306200,
`Block` 306200–306218, `ContactBackstory` 306201 and 306203–306205,
and `StoryMatch` 544–545.

The minimum active contact pool is Origami and Dr. Ashe. [measured] The shipped
`NewGameDataManager.CreateContacts` passes 1 to
`DataDb.ReadContactBackstorysNewGame` in `GameAssembly.dll`. In
`Official/data.db`, `ContactBackstory` 8 and 9 have both `NewGame=1` and
`Status=1`. The four Knight templates have no `ContactLink1/2`. The three Face
templates link three different contact pairs. See `Backstory` 9–12, 13, 15,
and 16. The starter stories try the native casting rules first. If a contact
role remains empty, they use one of the two guaranteed contacts.

| Starter backstory | Guaranteed fallback |
|---|---|
| Counter-Intel Turned Warden, Cybersword weapon developer, retired sniper | Origami |
| Rebuilt Cybersword, betrayed soldier, escaped Agent EX, cult Warmachine | Dr. Ashe |

Contact creation and cast recovery test the contact's tag through the contact
lookup. `HasCharacter` calls the player roster lookup, so the exporter uses
it for merc checks and uses `Tag` for contact checks. [measured] Shipped
`GameAssembly.dll`, `GameDataManager.EvaluatePreconditionBlockCondition` at
RVAs `0xAC5001`–`0xAC503F` and `0xAC418F`–`0xAC423A`. A shared identity is
reused through new-game setup, dialogue recovery, or a later Hub offer.
Wendigo's Ward War and starter contact templates, `ContactBackstory` 1058 and
5010, share `PersonID_NPC_Wendigo`. [measured] `Official/data.db`.
Molly's Hub setup also guards Brandt, whom her shipped setup creates outside
the two linked contacts. [measured] `Official/data.db`, `Block` 86 and
`BlockCondition` 557.

The shipped Vanguard Hub offer casts the Fabber during offer setup and
activates the contact on the matching choice. Backstory 2009 refers to
`PersonID_Recruit_UHUB_Vanguard_Fabber`, which has no row in `Tag`.
[measured] `Official/data.db`, `BlockCondition` 181 and 193, `StoryMatch`
290, `ContactBackstory` 2009, and `Tag`. The starter version uses a permanent
actor ID for both the Fabber's name and the choice effect.

Underway Racer's Fabber choice uses the shipped contact backstory and applies
its `ContactMeta` action to the contact's identity before the reply. Contact
creation is guarded by the same identity. [measured] `Official/data.db`,
`Block` 305812, `BlockCondition` group `Post_Recruit_DronePilot_Racer_Tag1`
and `ContactBackstory` 305801.

Eye in the Sky's starter conversation opens with the pilot's account of the
McKellen desertion. Its three follow-up choices keep the native Shadow Site
tag, deactivated HotMesh and Cyber Site tag, or three Drone Module Blueprints.
The blueprint reward uses the shipped team-power gates and tiers.
[measured] `Official/data.db`, `Block` 305912–305921,
`BlockCondition` 2669–2676, and `StoryMatch` 366, 392 and 394.

Selected combat starters receive new Hub entries in their respective class
groups. These use a Hub-only Backstory template, a HasCharacter condition against
the character's identity tag, distinct hired/cooldown states, and new recruitment
nodes. The offer exposes recruit, delay and decline choices, using the native
60-turn offer and 360-turn rejection cooldown values. Hiring uses the native
Recruit/TempStoryId cleanup. Declining uses Purge and the cooldown node.

The Hub template keeps the starter's identity and sets `NewGame` and both
contact links to zero. Its `BlockGroup` checks each contact's identity before
creation, then runs the relationship setup. The offer's `OnAddedBlock` stays
empty. The original New Game template is unchanged.

[measured] The player-character `AddCharacter` path calls
`CreateCharacterFromBackstory` with the flag that runs `CreateBackstoryLate`.
That routine creates contacts for nonzero links, then processes the backstory
group. See shipped `GameAssembly.dll`, `ExecuteSinglePostCondition` at RVAs
`0xB12323` and `0xB15698–0xB156A4`, `CreateCharacterFromBackstory` at
`0xBED4C2` and `0xBEE9A2–0xBEE9C8`, and `CreateBackstoryLate` at
`0xBECD78–0xBED105`. Emille's original links point to Potato and Mongrel.
See `Official/data.db`, `Backstory` 14, `ContactBackstory` 5002–5003,
`Block` 46 and `BlockCondition` 497–500.

**Nicholas** joins the Breachers category with his shipped Hostile Takeover
backstory and the linked contacts Renata Voss and Lucan Pryce. His offer
calls the original relationship setup. [measured] `Official/data.db`,
`Backstory` and `Block` 509000 and `ContactBackstory` 509001–509002,
and `Official/en-US.json`, `ContactBackstory.GivenName` and `Surname`
for 509001–509002.
The two Breacher controls appear when their templates exist in the selected
snapshot. Opening or editing an older snapshot preserves choices already saved
for them.

Faces and the player's Cyber Knight are outside the authored recruitment scope.
The four unfinished native Hub entries gated by `Pre_AlwaysFail` are outside the
available roster and are not enabled by this mod.

## Repairing duplicate Hub contacts in existing campaigns

`scripts/build_hire_everyone.py:emit_duplicate_repair` adds a reload check
for the contact pairs in `HUB_CONTACTS`. It requires the mod's saved Hub
hire flag and the merc on the roster. Changing the editor's selection later
doesn't disable repairs for past hires. Wendigo is excluded because two
shipped backstories share the identity described above.

For each pair, a read-only story match checks for a keeper with the contact
identity and the expected relationship to the merc. A separate match assigns
a temporary role to a candidate with the same identity. Before using `Purge`,
the repair rechecks that role's identity, the keeper's presence and the
absence of another eligible candidate. Any shipped `RelTag_*` or `Mem_*` tag
on the candidate vetoes removal. The fallback clears the temporary role.
The repair never targets a permanent actor for deletion or transfers progress
between contacts. Back up the campaign before testing.

[measured] Both matches use the template's status and the game's eligibility
filters, including an empty temporary role and contact readiness. An
ineligible copy can be skipped until a later reload. The game expands the
merc actor in a qualified tag to a player ID. The tag comparison accepts an
empty actor on either side. See shipped `GameAssembly.dll`,
`GameDb.ReadGameContactsStoryEligible` at RVAs `0xBA1086–0xBA109A` and
`0xBA1722–0xBA1890`, `GameDataManager.GetTagAdd` at `0xB27029–0xB270CA`,
and `StoryMatchModel.IsTagMatch` at `0xEF0E1D–0xEF0E94`.

[measured] The contact branch of `Purge` resolves its actor and passes the
resulting ID to `DeleteGameContact`. See `GameAssembly.dll`,
`GameDataManager.ExecuteSinglePostCondition` at `0xB1AEDC–0xB1AFA8`,
`ReadContactFromActor` at `0xB2FD15`, and `GameDb.DeleteGameContact` at
`0xB3EEBC`. The verifier checks the fallback order by internal `Id` as in
`GameDb.ReadBlocksByGroupId` at `0xB82D21`.

## Prepare and install

In the Editor, open **Hire Everyone Mod**. Use **Include in Underworld Hub**
for shipped combat starters. For Hub recruits, use **Include at New Game** and
choose a **Starting group**. Save persists the roster in
`BepInEx/config/ckf.hire-everyone.json`. The default roster includes every
supported character with class-based groups. Use **Export Hire Everyone to
Modkit** to build and install the saved roster locally. Export uses the
[Workshop project and Steam registration checks](../gui/README.md#export-workshop-mods-to-modkit-uploader).

The **New Game event** column shows each Hub character's coverage. **Missing
event** identifies an authored entry whose shipped content needs review.
To support a character outside the mod's scope, add their reviewed trait and
follow-up block IDs to `CONVERSATIONS`, review their contact and casting
actions, and update the authored Hub roster. Save and export run the same
coverage checks on the selected roster.

Requires the official database/locale and the installed Cyber Knights Mod
Uploader, including its parser DLL and schema. From `cmd.exe`:

```bat
cd /d "D:\ckf-data-modding"
python "D:\ckf-data-modding\scripts\build_hire_everyone.py" --selftest
python "D:\ckf-data-modding\scripts\build_hire_everyone.py"
python "D:\ckf-data-modding\scripts\build_hire_everyone.py" --install
```

Preparation creates local generated artifacts under `ckf-hire-everyone/`:
`source_data/stories.manifest`, `source_data/hire-everyone.json`,
`prepared/_data/data.sql`, `prepared/_data/en-US.json`, and `review.json`.
The maintained authoring source is the builder, not these generated files.

`--install` checks that the existing HireEveryone Modkit project is
registered to Workshop item `3841540859` before writing its parser sources,
its `upload_content/_data`, and the specified Workshop item's `_data`.
Destination mtime/hash guards and readback verification use
`gui/modkit.py:commit_files`.

## Validation and first game test

The installed Data Parser produces the delivered SQL and locale. The verifier
applies that SQL to an in-memory copy of Official content and checks the
reviewed origin casting edits, the exact additions, and the localization.
It rejects other updates and deletes, validates content links, and checks
repeat application. Independent
policy checks verify selected groups, cloned character fields, origin deployment,
hired flags, selected starter offers, starter-only activation, guarded contact
creation, path completion and choice checkpoints.

`review.json` records the current roster, input/output hashes and check results.
These are content checks. Starting setup, contact casting, recruitment, expiry
and duplicate suppression in the running game remain [unverified].

Review the generated setup before a live test. In both Origins, start with a
Hub character and look for **Finish Backstory** on the top timeline and on
the character page. Try the timeline entry for one starter and let another
reach its deadline. Check the resulting traits and contacts, confirm that
finishing clears the prompt, and hire a different Hub merc through their
ordinary offer.

For the reverse direction, load a campaign from before Emille's Hub offer
was generated. Recruit her and check for exactly one Potato and one Mongrel,
each linked to Emille. Repeat with Potato already present.

[unverified] After review, load a backed-up campaign with Emille hired
through the Hub and two eligible copies of Potato or Mongrel. Check that the
copy linked to Emille retains its services and influence, the unlinked copy
is gone and a second reload leaves the survivor unchanged. Check a campaign
with a single copy as a control.
