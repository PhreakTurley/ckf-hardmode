"""Build the Hire Everyone Workshop data mod from Official content.

Only content SQL is prepared/installed. No game process or campaign is opened.
The installed Modkit parser and an independent in-memory SQL check run first.
"""
from __future__ import annotations

import argparse
from collections import Counter
from contextlib import closing
import hashlib
import json
from pathlib import Path
import sqlite3
import sys

ROOT = Path(__file__).resolve().parents[1]
if __name__ == '__main__':
    sys.path.insert(0, str(ROOT / 'gui'))
from static_data import StaticData, DEFAULT_DB, database_path, quote
from modkit import commit_files, parser_contract, payload_paths, state, prepare_parser, steam_workshop, workshop_content_dir
import hire_backstories
import hire_backstory_copy
from hire_backstories import FIRST_ID as BASE, LAST_ID, mod_id

MODKIT = Path(r'C:\Program Files (x86)\Steam\steamapps\common\Cyber Knights Mod Uploader')
UPLOADER = workshop_content_dir(MODKIT) / 'HireEveryone'
WORKSHOP = MODKIT.parents[1] / 'workshop/content/1021210/3841540859'
CONFIG = MODKIT.parent / 'Cyber Knights Flashpoint/BepInEx/config'
PROJECT = ROOT / 'ckf-hire-everyone'
FILE = 'ckf.hire-everyone.json'
SOURCE = 'hire-everyone.json'
HUB_TEMPLATE_BASE = BASE + 64
LINKED_SETUP_OFFSET = 192
BACKSTORY_BLOCK_OFFSET = 256
# The original roster's order controls its published IDs. Added Hub starters
# have separate setup block IDs so existing starter-to-Hub blocks keep theirs.
ORIGINAL_HUB = (4000, 4003, 4004, 4005, 4006, 4008, 4009, 4011, 4012,
                4013, 4014, 4015, 4016, 305000, 305100)
RACER, DESERTER, BLACK_OPS = hire_backstories.RACER, hire_backstories.DESERTER, hire_backstories.BLACK_OPS
PILOT_HUB = (*ORIGINAL_HUB, RACER, DESERTER)
HUB = (*PILOT_HUB, BLACK_OPS)
DRONE_PILOTS = (RACER, DESERTER)
HUB_SETUP_BLOCKS = {RACER: BASE + LINKED_SETUP_OFFSET - 1, DESERTER: BASE + 254,
                    BLACK_OPS: 568049}
# The Deserter uses 567200–567247. The regular per-character windows reach
# the top of the claim with Racer, and linked setup occupies 567192–567199.
BACKSTORY_BASES = {DESERTER: BASE + 199, BLACK_OPS: 568000}
RACER_STEALTH_RELOAD_BLOCK = BASE + 253
STEALTH_CONTACT_RELOAD_BLOCK = BASE + 132
STEALTH_CONTACTS = ((14, 5002), (33, 5014))
ORIGINAL_STARTERS = (14, 18, 19, 20, 22, 23, 24, 25, 28, 33, 35, 38)
NICHOLAS, NICHOLAS_HUB_BLOCK_START = 509000, 568050
STARTERS = (*ORIGINAL_STARTERS, NICHOLAS)
# Stable slots in the unused tails of the Deserter, 4000 and 4003 windows.
# Each entry is (Backstory, ContactBackstory, contact-to-merc relationship).
# Wendigo's identity is shared with Ward War. Never purge it by identity.
REPAIR_RELOAD = 567224
REPAIR_SLOTS = (567225, 567284, 567331)
HUB_CONTACTS = (
    (14, 5002, 'Protective'), (14, 5003, 'Trusts'),
    (18, 5004, 'Hates'), (18, 5005, 'Trusts'), (19, 5011, 'Respects'),
    (20, 5006, 'Owed'), (20, 5007, 'Hates'), (22, 5008, 'Owed'),
    (23, 5015, 'Protective'), (24, 5009, 'Trusts'),
    (28, 5012, 'Trusts'), (28, 5013, 'Hunting'), (33, 5014, 'Friend'),
    (35, 5020, 'Protective'), (35, 5021, 'Owed'), (35, 5022, 'Hunting'),
    (38, 5023, 'Friend'), (38, 5024, 'Hunting'),
    (NICHOLAS, 509001, 'Protective'), (NICHOLAS, 509002, 'Hunting'),
)
SLOTS = {13: 4, 19: 4, 12: 3, 5: 3, 8: 3, 2: 5, 3: 5, 7: 5, 11: 5, 14: 5, 15: 5, 20: 5}
GROUPS = {13: 'Hackers', 19: 'Wireghosts', 12: 'Vanguards', 5: 'AgentEXs',
          2: 'Warmachines', 3: 'Cyberswords', 7: 'Soldiers', 11: 'Snipers',
          14: 'Gunslingers', 15: 'Scourges', 20: 'Breachers'}
KEYS = {'Backstory': 'BackstoryId', 'Block': 'Id',
        'BlockCondition': 'BlockConditionId', 'StoryNode': 'NodeId',
        'Dialog': 'DialogId', 'StoryMatch': 'StoryMatchId', 'Tag': 'JsonId'}
IDENTITIES = {'Backstory': ('BackstoryId',), 'Block': ('BlockId',), 'StoryNode': ('StoryNodeId',),
              'Tag': ('JsonId',), 'StoryMatch': ('StoryMatchId',),
              'Dialog': ('GroupId', 'JsonId'), 'BlockCondition': ('GroupId', 'JsonId')}
AUTHORED_NUMERIC_IDS = {'Backstory': 'BackstoryId', 'Block': 'BlockId', 'StoryMatch': 'StoryMatchId',
                        'Tag': 'JsonId', 'BlockCondition': 'JsonId', 'Dialog': 'JsonId'}
ORIGINS = {
    'Post_Amnesia_TutorialSkipOrEnd': {3: 98, 5: 99},
    'Post_SynDebts_TutorialSkipOrEnd': {3: 3, 5: 2},
}
STARTING_TAGS = {slot: f'PersonID_StartingGroup_{slot}' for slot in (3, 4, 5)}
ORIGIN_CASTING = (
    ('BlockCondition', 'Pre_HasVanguard', 1, 'PCP_Emille', 'PTG_JobMem_Vanguard'),
    ('BlockCondition', 'Pre_HasAgentEX', 1, 'PCP_Soren', 'PTG_JobMem_AgentEX'),
    ('Dialog', 'D_Amnesia_Intro', 7, 'PCP_Emille', 'PTG_JobMem_Stealth'),
    ('Dialog', 'D_SynDebts_Intro', 5, 'PTG_JobMem_Soldier', 'PTG_JobMem_Combat'),
    ('Dialog', 'D_SynDebts_Intro', 6, 'PTG_JobMem_Gunslinger', None),
)
STARTING_GROUPS = [
    {'slot': 3, 'name': 'Vanguard / Agent EX', 'deploys': True},
    {'slot': 4, 'name': 'Hacker / Wireghost', 'deploys': False},
    {'slot': 5, 'name': 'Other combat classes', 'deploys': True},
]


def encode(value):
    return (json.dumps(value, indent=2, ensure_ascii=False) + '\n').encode('utf-8')


def validate(document):
    if (not isinstance(document, dict) or set(document) != {'format', 'starters', 'hub'}
            or type(document['format']) is not int or document['format'] != 1):
        raise ValueError('Hire Everyone needs a format 1 roster.')
    starters, hub = document['starters'], document['hub']
    if (not isinstance(starters, dict)
            or not {str(i) for i in ORIGINAL_STARTERS} <= starters.keys() <= {str(i) for i in STARTERS}
            or any(type(value) is not bool for value in starters.values())):
        raise ValueError('Hire Everyone needs one checkbox for each shipped combat starter.')
    if (not isinstance(hub, dict)
            or not {str(i) for i in PILOT_HUB} <= hub.keys() <= {str(i) for i in HUB}
            or any(not isinstance(row, dict) or set(row) != {'include', 'slot'}
                   or type(row['include']) is not bool or type(row['slot']) is not int
                   or row['slot'] not in (3, 4, 5) for row in hub.values())):
        raise ValueError('Hire Everyone needs a checkbox and starting group for each Hub recruit.')
    return document


def load(config_dir, backstories=None):
    path = Path(config_dir) / FILE
    if path.is_file():
        document = json.loads(path.read_text(encoding='utf-8-sig'))
        hub = document.get('hub') if isinstance(document, dict) else None
        if isinstance(hub, dict) and set(hub) == {str(bid) for bid in ORIGINAL_HUB}:
            hub[str(RACER)] = {'include': True, 'slot': SLOTS[8]}
        if isinstance(hub, dict) and set(hub) == {str(bid) for bid in PILOT_HUB[:-1]}:
            hub[str(DESERTER)] = {'include': True, 'slot': SLOTS[8]}
        document = validate(document)
    else:
        document = None
    return configured_roster(backstories, document) if backstories is not None else document


def active_roster(backstories):
    starters = STARTERS if NICHOLAS in backstories else ORIGINAL_STARTERS
    hub = HUB if BLACK_OPS in backstories else PILOT_HUB
    return starters, hub


def defaults(backstories):
    starters, hub = active_roster(backstories)
    return {'format': 1, 'starters': {str(bid): True for bid in starters},
            'hub': {str(bid): {'include': True, 'slot': SLOTS[backstories[bid]['JobTypeId']]}
                    for bid in hub}}


def configured_roster(backstories, document):
    selected = defaults(backstories)
    if document is not None:
        for field in ('starters', 'hub'):
            selected[field].update(document[field])
    return selected


def official_rows(data, tables):
    data.connection.row_factory = sqlite3.Row
    return {table: [dict(r) for r in data.connection.execute('SELECT * FROM ' + quote(table))]
            for table in tables}


def uses_starting_group_tags(tags, conditions):
    starting_tags = set(STARTING_TAGS.values())
    actors = {'PTA_' + tag for tag in starting_tags}
    return (any(row['TagId'] in starting_tags for row in tags)
            or any(row['GroupId'] in ORIGINS and row['ActorId'] in actors for row in conditions))


def model(config_dir, database, project):
    result = {'document': None, 'groups': STARTING_GROUPS, 'projectDir': project, 'error': None,
              'titles': {'starters': 'Shipped Starters', 'hub': 'Shipped Underworld Hub'}}
    try:
        if database is False:
            raise ValueError('Select Official data.db under Workshop export to load the shipped rosters.')
        with StaticData(database) as data:
            if not data.locale:
                raise ValueError('Place Official en-US.json beside data.db to show character names.')
            content = official_rows(data, ('Backstory', 'Trait', *hire_backstories.STORY_TABLES))
            rows = {r['BackstoryId']: r for r in content['Backstory']}
            traits = {r['TagMatch']: r['TraitId'] for r in content['Trait']}
            result['document'] = load(config_dir, rows)
            starters, hub = active_roster(rows)
            entries, _unfinished = hire_backstories.hub_entries(content)
            stories = hire_backstories.Stories(content, data.locale)
            for key, ids in (('starters', starters), ('hub', (*hub, *sorted(set(entries) - set(hub))))):
                result[key] = []
                for bid in ids:
                    row = rows[bid]
                    title = (data.locale.get(f'Backstory.Title.{bid}_Male')
                             or data.locale.get(f'Trait.Name.{traits.get(row["BackstoryTrait"])}_Male')
                             or row['BackstoryTrait'] or f'Backstory {bid}')
                    item = {'id': bid, 'name': data.locale.get(f'Backstory.GivenName.{bid}', title),
                        'backstory': title, 'job': data.locale.get(f'Job.Name.{row["JobTypeId"]}.Male', f'Class {row["JobTypeId"]}'),
                        'defaultSlot': SLOTS.get(row['JobTypeId'])}
                    if key == 'hub':
                        item['editable'] = bid in hub
                        try:
                            hire_backstories.check_coverage(stories, row, entries[bid],
                                                            BASE + BACKSTORY_BLOCK_OFFSET, hire_backstories.deadline(0))
                        except (KeyError, ValueError) as exc:
                            item['backstoryIssue'] = str(exc)
                    result[key].append(item)
    except (KeyError, OSError, ValueError, sqlite3.Error) as exc:
        result['error'] = str(exc)
    return result


def literal(value):
    if value is None:
        return 'NULL'
    if isinstance(value, (int, float)):
        return str(value)
    return "'" + str(value).replace("'", "''") + "'"


def origin_casting_sql():
    statements = []
    for table, group, sequence, original, replacement in ORIGIN_CASTING:
        if table == 'BlockCondition':
            guard = '"ConditionType"=\'HasCharacter\' AND "OptionId"=1'
        else:
            target = 'CUR_HACK' if group == 'D_Amnesia_Intro' else ''
            guard = f'"InterpolateActorId"={literal(target)} AND "State"=\'\''
        action = (f'DELETE FROM {quote(table)}' if replacement is None
                  else f'UPDATE {quote(table)} SET "ActorId"={literal(replacement)}')
        statements.append(f'{action} WHERE "GroupId"={literal(group)} AND "JsonId"={sequence} '
                          f'AND "ActorId"={literal(original)} AND {guard};')
    statements.append(
        "UPDATE StoryMatch SET TagReq1='JobMem_Stealth' WHERE GroupId='Match_ForwardOpStart' "
        "AND ActorId='PCT_SynDebts_StarterRaid' AND Status=1 AND Optional=0 "
        "AND TagReq1='PersonID_PC_Emile';"
    )
    return statements


def emit_stealth_contact_repair(stories, backstories, document, add, condition):
    absent = mod_id('Pre_StealthContactsAbsent')
    contacts = []
    for bid, cid in STEALTH_CONTACTS:
        starter, contact = backstories[bid], stories.contact_ids[cid]
        original_actor, seller = starter['CharStoryId'], contact['ContactStoryId']
        if starter['NewGame'] != 3 or starter['ContactLink1'] != cid or contact['Status'] != 1 or not seller:
            raise ValueError(f'Review the shipped stealth starter and contact pair {bid}/{cid}')
        identity, tag = hire_backstories.contact_identity(contact, seller, stories.tags)
        hire_backstories.contact_presence(condition, absent, identity, tag, False)
        if seller != identity:
            hire_backstories.contact_presence(condition, absent, seller, tag, False)
        relationships = [r for b in stories.blocks[starter['BlockGroup']]
                         for r in stories.conditions[b['PostConditionGroup']]
                         if r['ConditionType'] == 'Tag' and r['ConditionKey'].startswith('ADD_RelTag_')
                         and {r['ActorId'], r['ActorId2']} == {original_actor, seller}]
        if len(relationships) != 2 or {r['ActorId'] for r in relationships} != {original_actor, seller}:
            raise ValueError(f'Review the shipped stealth contact relationship {bid}/{cid}')
        contacts.append((cid, seller, original_actor, relationships))

    entry, starters = mod_id('B_StealthContactEntry'), mod_id('B_StealthContactStarters')
    add('Block', BlockId=STEALTH_CONTACT_RELOAD_BLOCK, GroupId=mod_id('B_Reload_StealthContact'),
        EventType='ReloadGroup', EventId=entry, PreConditionGroup=absent)
    add('Block', BlockId=STEALTH_CONTACT_RELOAD_BLOCK + 1, GroupId=entry,
        EventType='GroupFirst', EventId=starters)
    # A stock merc recruited later has a Hub hired flag. An alternate starter
    # has the initialization flag from its New Game template.
    stock = [(bid, 'NOT_' + mod_id(f'Hub_{bid}_Hired')) for bid, _ in STEALTH_CONTACTS]
    hub = active_roster(backstories)[1]
    alternates = [(bid, 'HAS_' + mod_id(f'Finish_{bid}_Queued')) for bid in hub]
    for index, (bid, state) in enumerate(stock + alternates):
        if bid in hub and document['hub'][str(bid)] != {'include': True, 'slot': 3}:
            continue
        block_id = STEALTH_CONTACT_RELOAD_BLOCK + 2 + 3 * index
        actor = backstories[bid]['CharStoryId']
        roster = mod_id(f'Pre_StealthContactStarter_{bid}')
        choices = mod_id(f'B_StealthContactChoices_{bid}')
        condition(roster, 'HasCharacter', ActorId=actor, OptionId=1)
        add('Block', BlockId=block_id, GroupId=starters, PreState1=state,
            PreConditionGroup=roster, EventType='RandomOne', EventId=choices)
        for offset, (cid, seller, original_actor, relationships) in enumerate(contacts, 1):
            post = mod_id(f'Post_StealthContact_{bid}_{cid}')
            add('Block', BlockId=block_id + offset, GroupId=choices, Weight=1,
                PreConditionGroup=absent, PostConditionGroup=post)
            condition(post, 'AddCharacter', ActorId=seller, ConditionValue=cid)
            for relation in relationships:
                fields = {key: relation[key] for key in ('ActorId', 'ActorId2', 'ConditionKey', 'OptionId')}
                for key in ('ActorId', 'ActorId2'):
                    if fields[key] == original_actor:
                        fields[key] = actor
                condition(post, 'Tag', **fields)


def emit_duplicate_repair(stories, backstories, add, condition):
    # Old hires can outlive the editor selection. Only the saved Hub hired
    # flag and the actual merc authorize a repair, never the current roster.
    entry = mod_id('B_RepairContacts')
    add('Block', BlockId=REPAIR_RELOAD, GroupId=mod_id('B_Reload_RepairContacts'),
        EventType='ReloadGroup', EventId=entry)
    identities = Counter(c['TagID'] for c in stories.contact_ids.values())
    protected = sorted(t for t in stories.tags if t.startswith(('RelTag_', 'Mem_')))
    for i, (bid, cid, relation) in enumerate(HUB_CONTACTS):
        if bid not in backstories:
            continue
        starter, contact = backstories[bid], stories.contact_ids[cid]
        merc, actor = starter['CharStoryId'], contact['ContactStoryId']
        tag, rel = contact['TagID'], 'RelTag_' + relation
        setup = [r for b in stories.blocks[starter['BlockGroup']]
                 for r in stories.conditions[b['PostConditionGroup']] if r['ActorId'] == actor]
        linked = cid in (starter['ContactLink1'], starter['ContactLink2']) or any(
            r['ConditionType'] == 'AddCharacter' and r['ConditionValue'] == cid for r in setup)
        if (not linked or not tag.startswith('PersonID_') or identities[tag] != 1
                or tag not in stories.tags or rel not in protected or contact['Status'] not in (1, 2, 6)
                or not any(r['ConditionType'] == 'Tag' and
                           (r['ConditionKey'].removeprefix('ADD_'), r['ActorId2'])
                           in ((rel, merc), (rel + '+' + merc, '')) for r in setup)):
            raise ValueError(f'Review Hub contact repair for Backstory {bid}, ContactBackstory {cid}')

        key = f'Repair_{cid}'
        anchor, loose = mod_id(f'Match_{key}_Keep'), mod_id(f'Match_{key}_Loose')
        role = mod_id(f'NCT_{key}')
        # The keeper is only a precondition. Never cast it or change its tags.
        add('StoryMatch', StoryMatchId=BASE + 2*i, GroupId=anchor, Status=contact['Status'],
            ActorId=mod_id(f'NCT_{key}_Keep'), TagReq1=tag, TagReq2=rel + '+' + merc)
        add('StoryMatch', StoryMatchId=BASE + 2*i + 1, GroupId=loose, Status=contact['Status'],
            ActorId=role, TagReq1=tag, TagNot1=rel, TagNot2='RelTag_Likes', TagNot3='RelTag_Dislikes')
        pre, cast, decide = mod_id(f'Pre_{key}'), mod_id(f'Post_{key}_Cast'), mod_id(f'B_{key}')
        guard, purge, release = (mod_id(s) for s in
                                 (f'Pre_{key}_Purge', f'Post_{key}_Purge', f'Post_{key}_Release'))
        hired = 'HAS_' + mod_id(f'Hub_{bid}_Hired')
        slot = REPAIR_SLOTS[i // 7] + 3 * (i % 7)
        condition(pre, 'HasCharacter', ActorId=merc, OptionId=1)
        condition(pre, 'StoryMatch', ConditionKey=loose)
        condition(pre, 'StoryMatch', ConditionKey=anchor)
        condition(pre, 'Tag', ActorId=role, ConditionKey=tag, OptionId=-1)
        condition(cast, 'StoryMatch', ConditionKey=loose)
        add('Block', BlockId=slot, GroupId=entry, PreState1=hired, PreConditionGroup=pre,
            PostConditionGroup=cast, EventType='GroupFirst', EventId=decide)

        # The temporary role takes the candidate out of the eligible pool.
        # A second loose match is ambiguous. Release the role on every veto.
        condition(guard, 'Tag', ActorId=role, ConditionKey=tag, OptionId=1)
        condition(guard, 'StoryMatch', ConditionKey=anchor)
        condition(guard, 'StoryMatch', ConditionKey=loose, ConditionValue=-1)
        for name in protected:
            condition(guard, 'Tag', ActorId=role, ConditionKey=name, OptionId=-1)
        condition(purge, 'Purge', ActorId=role)
        condition(release, 'TempStoryId', ActorId=role, ConditionKey=role, OptionId=-1)
        add('Block', BlockId=slot + 1, GroupId=decide, PreState1=hired,
            PreConditionGroup=guard, PostConditionGroup=purge)
        add('Block', BlockId=slot + 2, GroupId=decide, PostConditionGroup=release)


def build(database, document=None):
    with StaticData(database) as data:
        columns = {t: [c[1] for c in data.schema[t] if not c[5]] for t in KEYS}
        for table in ('Backstory', 'StoryMatch', 'Tag'):
            columns[table] = [c[1] for c in data.schema[table]]
        rows = official_rows(data, (*KEYS, 'Trait', 'ContactBackstory'))
        backstories = {r['BackstoryId']: r for r in rows['Backstory']}
        contacts = {r['ContactBackstoryId']: r for r in rows['ContactBackstory']}
        starters, hub = active_roster(backstories)
        group_deployment = uses_starting_group_tags(rows['Tag'], rows['BlockCondition'])
        locale = data.locale
        if not locale:
            raise ValueError('Official/en-US.json is required for character descriptions.')
        entries, disabled = hire_backstories.hub_entries(rows)
        missing = set(hub) - entries.keys()
        if missing:
            raise ValueError('Authored Hub recruits missing from the shipped roster: ' + str(sorted(missing)))
        stories = hire_backstories.Stories(rows, locale)
        current_starters = {r['BackstoryId'] for r in rows['Backstory'] if r['NewGame'] in (3, 4, 5)}
        if current_starters != set(starters):
            raise ValueError('Combat starter roster changed: ' + str(sorted(current_starters)))
        document = configured_roster(backstories, validate(document) if document is not None else None)

        authored, texts, added, roster = [], {}, {t: [] for t in KEYS}, []
        reserved = {table: {tuple(row[k] for k in fields) for row in rows[table]}
                    for table, fields in IDENTITIES.items()}
        condition_counts = Counter()
        finish_events = []
        next_block = BASE
        next_block_limit = STEALTH_CONTACT_RELOAD_BLOCK
        next_linked_setup_block = BASE + LINKED_SETUP_OFFSET

        def add(table, **values):
            nonlocal next_block
            if table == 'Block' and 'BlockId' not in values:
                if next_block >= next_block_limit:
                    raise ValueError('Starter and Hub blocks exceed their reserved portion of the ID range.')
                values['BlockId'] = next_block
                next_block += 1
            cols = columns[table]
            unknown = set(values) - set(cols)
            if unknown:
                raise ValueError(f'{table}: unknown authored fields {unknown}')
            row = {c[1]: (0 if 'INT' in c[2].upper() else '')
                   for c in data.schema[table] if c[1] in cols}
            row.update(values)
            if table == 'Block':
                row['EventType'] = values.get('EventType', 'Event')
            identity = IDENTITIES[table]
            row_key = tuple(row[k] for k in identity)
            if row_key in reserved[table]:
                raise ValueError(f'{table}: reserved identity already exists: {row}')
            reserved[table].add(row_key)
            where = ' AND '.join(f'{quote(k)}={literal(row[k])}' for k in identity)
            authored.append((table, cols, row, where))
            added[table].append(row)
            return row

        def condition(group, kind, seq=None, **fields):
            condition_counts[group] += 1
            if seq is None:
                seq = BASE + condition_counts[group] - 1
            return add('BlockCondition', GroupId=group, JsonId=seq, ConditionType=kind, **fields)

        def has_character(group, actor, exists):
            condition(group, 'HasCharacter', ActorId=actor, OptionId=1 if exists else -1)

        def linked_setup_block(group, **fields):
            nonlocal next_linked_setup_block
            if next_linked_setup_block > BACKSTORY_BASES[DESERTER]:
                raise ValueError('Linked contact setup exceeds its reserved IDs.')
            row = add('Block', GroupId=group, BlockId=next_linked_setup_block, **fields)
            next_linked_setup_block += 1
            return row

        for index, bid in enumerate(hub):
            source = backstories[bid]
            selection = document['hub'][str(bid)]
            if not selection['include']:
                if bid in ORIGINAL_HUB:
                    next_block += 1  # Keep the published block ID of every other character.
                continue
            slot = selection['slot']
            block, main, setup = entries[bid]
            if block['PreConditionGroup']:
                raise ValueError('Review changed Hub precondition: ' + str(block['BlockId']))
            clone = dict(source)
            clone_id = BASE + index
            init_group = mod_id(f'B_Start_{bid}')
            post = mod_id(f'Post_Start_{bid}')
            clone.update(BackstoryId=clone_id, BackstoryGroup=1,
                         NewGame=slot, BlockGroup=init_group)
            add('Backstory', **clone)
            # The starter clone alone runs setup; the original Hub template and
            # its recruitment conversation retain their native records.
            base = BACKSTORY_BASES.get(bid, BASE + BACKSTORY_BLOCK_OFFSET
                                       + hire_backstories.BLOCKS_PER_BACKSTORY * index)
            finish_events.append((bid, source, block, main['ActorId'], setup, base, hire_backstories.deadline(index)))
            casting_tag = ''
            if slot == 4:
                casting_tag = 'PersonID_StartingHacker'
            elif slot == 3 and bid in DRONE_PILOTS:
                casting_tag = 'JobMem_Stealth'
            if casting_tag:
                condition(post, 'Tag', ActorId=source['CharStoryId'], ConditionKey='ADD_' + casting_tag)
            queued = mod_id(f'Finish_{bid}_Queued')
            if bid == RACER and slot == 3:
                # The queued flag also exists in campaigns from before the casting tag.
                actor = source['CharStoryId']
                repair = mod_id('Pre_Reload_RacerStealth')
                has_character(repair, actor, True)
                for tag in ('JobMem_Stealth', 'PersonID_StartingHacker'):
                    condition(repair, 'Tag', ActorId=actor, ConditionKey=tag, OptionId=-1)
                add('Block', BlockId=RACER_STEALTH_RELOAD_BLOCK, GroupId=mod_id('B_Reload_RacerStealth'),
                    EventType='ReloadGroup', PreState1='HAS_' + queued,
                    PreConditionGroup=repair, PostConditionGroup=post)
            start_id = {'BlockId': HUB_SETUP_BLOCKS[bid]} if bid in HUB_SETUP_BLOCKS else {}
            add('Block', GroupId=init_group, PostConditionGroup=post if casting_tag else '',
                EventType='Group', EventId=hire_backstories.setup_id(bid),
                StoryNode1='ADD_' + hire_backstories.node_id(bid),
                PreState1='NOT_' + queued, PostState2='ADD_' + queued,
                PostState1=block['PreState1'].replace('NOT_', 'ADD_', 1), **start_id)
            traits = [r for r in rows['Trait'] if r['TagMatch'] == source['BackstoryTrait']]
            if len(traits) != 1:
                raise ValueError('Backstory trait must resolve uniquely: ' + str(bid))
            tid = traits[0]['TraitId']
            for gender in ('Male', 'Female'):
                texts[f'Backstory.Title.{clone_id}_{gender}'] = locale.get(
                    f'Backstory.Title.{bid}_{gender}', locale[f'Trait.Name.{tid}_{gender}'])
                texts[f'Backstory.Desc.{clone_id}_{gender}'] = locale.get(
                    f'Backstory.Desc.{bid}_{gender}', locale[f'Trait.Desc.{tid}_{gender}'])
            for suffix in ('CodeName', 'GivenName', 'Surname'):
                key = f'Backstory.{suffix}.{bid}'
                if key in locale:
                    texts[f'Backstory.{suffix}.{clone_id}'] = locale[key]
            roster.append({'direction': 'Hub to start', 'source': bid, 'template': clone_id,
                           'slot': slot, 'name': locale[f'Trait.Name.{tid}_Male'],
                           'starterBackstoryEvent': hire_backstories.node_id(bid),
                           'deadlineTurns': hire_backstories.deadline(index),
                           'openingDeployment': {group: starts[slot] for group, starts in ORIGINS.items() if slot in starts}})

        for index, bid in enumerate(starters):
            source = backstories[bid]
            if bid == NICHOLAS:
                next_block, next_block_limit = NICHOLAS_HUB_BLOCK_START, LAST_ID + 1
            if not document['starters'][str(bid)]:
                next_block += 7 + bool(source['BlockGroup']) + sum(bool(source[key]) for key in ('ContactLink1', 'ContactLink2'))
                continue
            key = f'Hub_{bid}'
            actor = mod_id('PCT_' + key)
            node, cooldown_node = mod_id('SN_' + key), mod_id('SN_' + key + '_Cooldown')
            absent, create, hire, fire = (mod_id(name) for name in
                                         (f'Pre_{key}_Absent', f'Post_{key}_Create',
                                          f'Post_{key}_Hire', f'Post_{key}_Fire'))
            options, setup_group = mod_id(f'B_{key}_Options'), mod_id(f'B_{key}_Setup')
            hired, cooldown, expired = (mod_id(f'{key}_{state}') for state in ('Hired', 'Cooldown', 'Expires'))
            expiry_block, cooldown_block = mod_id(f'B_{key}_Expires'), mod_id(f'B_{key}_Cooldown')
            # AddCharacter already processes both links and the backstory group.
            # Give the Hub a single guarded setup path, even on a repeat offer.
            template = HUB_TEMPLATE_BASE + index
            add('Backstory', **dict(source, BackstoryId=template, BackstoryGroup=template,
                                    NewGame=0, ContactLink1=0, ContactLink2=0, BlockGroup=setup_group))
            for field in ('Title', 'Desc', 'GivenName', 'Surname', 'CodeName'):
                for suffix in ('', '_Male', '_Female'):
                    original = f'Backstory.{field}.{bid}{suffix}'
                    if original in locale:
                        texts[f'Backstory.{field}.{template}{suffix}'] = locale[original]
            has_character(absent, 'PTG_' + source['TagID'], False)
            primary = condition(create, 'AddCharacter', ActorId=actor, ConditionValue=template, ConditionValue3=1)
            name = locale.get(f'Backstory.GivenName.{bid}', '')
            if name:
                texts[f'BlockCondition.Name.{create}.{primary["JsonId"]}'] = name
            condition(hire, 'Recruit', ActorId=actor, ConditionValue=1)
            condition(hire, 'TempStoryId', ActorId=actor, OptionId=-1, ConditionKey=actor)
            condition(fire, 'Purge', ActorId=actor)
            add('Block', GroupId='B_UHUB_Recruit_' + GROUPS[source['JobTypeId']], Weight=20,
                PreState1='NOT_' + hired, PreState2='NOT_' + cooldown,
                PreConditionGroup=absent, PostConditionGroup=create,
                PostState1='ADD_' + cooldown, StoryNode1='ADD_' + node, EventType='Recruit')
            add('StoryNode', StoryNodeId=node, GroupId=node, StoryNodeType='Recruit',
                ExpirationBlock=expiry_block, ExpirationTurns=60)
            add('StoryNode', StoryNodeId=cooldown_node, GroupId=node, StoryNodeType='Regular',
                ExpirationBlock=cooldown_block, ExpirationTurns=360)
            # Reuse the starter's original contacts and relationship setup.
            # Existing contacts are checked before creation; their current state
            # is retained if another story already introduced them.
            for cid in (source['ContactLink1'], source['ContactLink2']):
                if not cid:
                    continue
                contact = contacts[cid]
                pre_contact, post_contact = mod_id(f'Pre_{key}_Contact_{cid}'), mod_id(f'Post_{key}_Contact_{cid}')
                contact_actor = hire_backstories.permanent_contact_actor(contact, key)
                identity, tag = hire_backstories.contact_identity(contact, contact_actor, stories.tags)
                hire_backstories.contact_presence(condition, pre_contact, identity, tag, False)
                condition(post_contact, 'AddCharacter', ActorId=contact_actor, ConditionValue=cid)
                add('Block', GroupId=setup_group, PreConditionGroup=pre_contact, PostConditionGroup=post_contact)
            if source['BlockGroup']:
                native_setup = stories.blocks[source['BlockGroup']]
                if not native_setup:
                    raise ValueError('Starter initialization group missing: ' + source['BlockGroup'])
                target = source['BlockGroup']
                creators = [(b, c) for b in native_setup for field in ('PreDialogPostCondition', 'PostConditionGroup')
                            for c in stories.conditions[b[field]] if c['ConditionType'] == 'AddCharacter']
                if creators:
                    # Molly's native setup also creates Brandt outside ContactLink1/2.
                    if [(b['BlockId'], c['BlockConditionId']) for b, c in creators] != [(86, 557)]:
                        raise ValueError('Review contact creation in shipped setup for Backstory ' + str(bid))
                    native, action = creators[0]
                    if (len(native_setup) != 1 or native['EventType'] != 'Event' or native['PreConditionGroup']
                            or native['PreState1'] or native['PreState2'] or native['PreDialogPostCondition']
                            or native['Dialog']):
                        raise ValueError('Review Brandt setup before adapting it for a Hub offer')
                    contact = stories.contact(action)
                    actor_id = hire_backstories.permanent_contact_actor(contact, key)
                    identity, tag = hire_backstories.contact_identity(contact, actor_id, stories.tags)
                    guard = mod_id(f'Pre_{key}_LinkedSetup')
                    create_contact = mod_id(f'Post_{key}_LinkedContact')
                    effects = mod_id(f'Post_{key}_LinkedEffects')
                    target = mod_id(f'B_{key}_LinkedSetup')
                    hire_backstories.contact_presence(condition, guard, identity, tag, False)
                    condition(create_contact, 'AddCharacter', ActorId=actor_id, ConditionValue=contact['ContactBackstoryId'])
                    linked_setup_block(target, PreConditionGroup=guard, PostConditionGroup=create_contact)
                    for row in stories.conditions[native['PostConditionGroup']]:
                        if row != action:
                            values = {k: v for k, v in row.items() if k not in
                                      ('BlockConditionId', 'GroupId', 'JsonId', 'ConditionType')}
                            condition(effects, row['ConditionType'], **values)
                    values = {k: native[k] for k in columns['Block'] if k not in ('BlockId', 'GroupId')}
                    values['PostConditionGroup'] = effects
                    linked_setup_block(target, **values)
                add('Block', GroupId=setup_group, EventId=target, EventType='Group')
            talk = add('Block', GroupId=mod_id(f'B_{key}_Talk'), StoryNodeId=node,
                       ActorId=actor, InterpolateActorId=actor, DialogSide=1, ChoiceMeta=7,
                       EventId=options, EventType='Choice')
            for gender in ('Male', 'Female'):
                texts[f'BlockDesc.{talk["BlockId"]}_{gender}'] = locale[f'Backstory.Desc.{bid}_{gender}']
            yes = add('Block', GroupId=options, ActorId='PCP_Knight', InterpolateActorId=actor,
                      ChoiceMeta=6, PostConditionGroup=hire, PostState1='ADD_' + hired,
                      PostState2='DEL_' + cooldown, StoryNode1='DEL_' + node,
                      StoryNode2='DEL_' + cooldown_node)
            for gender in ('Male', 'Female'):
                texts[f'BlockDesc.{yes["BlockId"]}_{gender}'] = 'Recruit {1}.'
            later = add('Block', GroupId=options, ActorId='PCP_Knight', ChoiceMeta=2,
                        PreState1='NOT_' + expired)
            texts[f'BlockDesc.{later["BlockId"]}'] = 'I need more time to decide.'
            no = add('Block', GroupId=options, ActorId='PCP_Knight', InterpolateActorId=actor,
                     ChoiceMeta=-2, PostConditionGroup=fire, StoryNode1='DEL_' + node,
                     StoryNode2='ADD_' + cooldown_node)
            for gender in ('Male', 'Female'):
                texts[f'BlockDesc.{no["BlockId"]}_{gender}'] = 'Decline {1}.'
            add('Block', GroupId=expiry_block, PostState1='ADD_' + expired,
                EventId=options, EventType='Choice')
            add('Block', GroupId=cooldown_block, PostState1='DEL_' + cooldown,
                PostState2='DEL_' + expired)
            roster.append({'direction': 'Starter to Hub', 'source': bid, 'template': template,
                           'group': GROUPS[source['JobTypeId']], 'name': name})

        # New Game assigns the shipped starting-group tags to every starting
        # character. Earlier sources deploy each actor by its permanent ID.
        if not group_deployment:
            for index, bid in enumerate(hub):
                selection = document['hub'][str(bid)]
                if not selection['include']:
                    continue
                slot = selection['slot']
                actor = backstories[bid]['CharStoryId']
                for group, starts in ORIGINS.items():
                    if slot in starts:
                        seq = BASE + 2 * index
                        condition(group, 'CharAltStart', seq, ActorId=actor, ConditionValue=starts[slot])
                        condition(group, 'CharacterStatus', seq + 1, ActorId=actor, ConditionValue=1, ConditionValue2=1)

        for bid, source, offer, temporary, setup, base, turns in finish_events:
            hire_backstories.emit(stories, bid, source, offer, temporary, setup,
                                  base, turns, add, condition, texts)
        emit_stealth_contact_repair(stories, backstories, document, add, condition)
        emit_duplicate_repair(stories, backstories, add, condition)

        sql = [f'INSERT INTO {quote(table)} ({", ".join(map(quote, cols))}) '
               f'SELECT {", ".join(literal(row[c]) for c in cols)} '
               f'WHERE NOT EXISTS (SELECT 1 FROM {quote(table)} WHERE {where});'
               for table, cols, row, where in authored]
        sql.extend(origin_casting_sql())
        source = {'Metadata': {'Name': 'Hire Everyone', 'StartingId': BASE},
                  'RawSQL': sql, 'RawText': {'Generic': texts}}
        return source, added, {'roster': roster, 'excludedUnfinished': sorted(disabled),
                               'outsideStartingScope': sorted(entries.keys() - set(hub)),
                               'startingSlots': dict(Counter(r['slot'] for r in roster if 'slot' in r))}


def verify_namespace(rows):
    native_groups = {'Block': {'B_UHUB_Recruit_' + group for group in GROUPS.values()},
                     'BlockCondition': ORIGINS}
    local_fields = {'Backstory': ('BlockGroup',), 'Block': ('StoryNodeId', 'PreConditionGroup',
                   'PreDialogPostCondition', 'PostConditionGroup', 'StoryNode1', 'StoryNode2', 'StoryNode3', 'Dialog'),
                    'StoryNode': ('StoryNodeId', 'OnAddedBlock', 'ExpirationStoryNode', 'ExpirationBlock'),
                    'Tag': ('TagId',)}
    for table, added in rows.items():
        id_field = AUTHORED_NUMERIC_IDS.get(table)
        for row in added:
            if id_field and not BASE <= row[id_field] <= LAST_ID:
                raise ValueError(f'{table}.{id_field} is outside the Hire Everyone ID range: {row[id_field]}')
            group = row.get('GroupId')
            if group and group not in native_groups.get(table, ()) and not group.endswith('_HireEveryone'):
                raise ValueError(f'{table}.GroupId lacks the HireEveryone suffix: {group}')
            for col in local_fields.get(table, ()):
                if row[col] and not row[col].endswith('_HireEveryone'):
                    raise ValueError(f'{table}.{col} lacks the HireEveryone suffix: {row[col]}')


def verify(database, sql_bytes, text_bytes, expected, source_text, document=None):
    verify_namespace(expected)
    with StaticData(database) as original, closing(sqlite3.connect(':memory:')) as memory:
        casting = origin_casting_sql()
        additions, *edits = sql_bytes.decode('utf-8-sig').rstrip('\r\n').rsplit('\n', len(casting))
        if [line.removesuffix('\r') for line in edits] != casting:
            raise ValueError('Packaged casting edits differ from the reviewed statements')
        intro = 'Dialog.D_SynDebts_Intro.'
        if not original.locale.get(intro + '5') or any(
                original.locale.get(intro + '5' + suffix) != original.locale.get(intro + '6' + suffix)
                for suffix in ('', '_Male', '_Female')):
            raise ValueError('Review the two shipped Syndicate Debts combat replies before merging them')
        original.connection.backup(memory)
        memory.execute('SAVEPOINT expected_casting')
        for statement in casting:
            if memory.execute(statement).rowcount != 1:
                raise ValueError(f'Expected one shipped casting row for {statement}')
        before = {t: memory.execute('SELECT * FROM ' + quote(t)).fetchall() for t in original.schema}
        memory.execute('ROLLBACK TO expected_casting')
        memory.execute('RELEASE expected_casting')

        def authorizer(action, table, column, db, trigger):
            if action in (sqlite3.SQLITE_UPDATE, sqlite3.SQLITE_DELETE):
                return sqlite3.SQLITE_DENY
            if action == sqlite3.SQLITE_INSERT and table not in KEYS:
                return sqlite3.SQLITE_DENY
            return sqlite3.SQLITE_OK

        def apply():
            memory.set_authorizer(authorizer)
            try:
                memory.executescript(additions)
            finally:
                memory.set_authorizer(None)
            memory.executescript('\n'.join(edits))

        apply()
        memory.row_factory = sqlite3.Row
        after = {}
        for table in original.schema:
            baseline = set(before[table])
            current = [tuple(r) for r in memory.execute('SELECT * FROM ' + quote(table))]
            if not baseline <= set(current):
                raise ValueError('Existing native row changed: ' + table)
            new = [r for r in memory.execute('SELECT * FROM ' + quote(table)) if tuple(r) not in baseline]
            want = expected.get(table, [])
            got = [{c: r[c] for c in want[0]} for r in new] if want else []
            if len(new) != len(want) or sorted(got, key=repr) != sorted(want, key=repr):
                raise ValueError('Inserted row mismatch: ' + table)
            after[table] = current
        parsed = json.loads(text_bytes.decode('utf-8-sig'))
        if parsed != source_text:
            raise ValueError('Parser localization differs from reviewed source.')
        apply()
        for table in original.schema:
            if [tuple(r) for r in memory.execute('SELECT * FROM ' + quote(table))] != after[table]:
                raise ValueError('Repeat application changed content: ' + table)
        # Check every authored link against native + added content.
        blocks = {r['GroupId'] for r in memory.execute('SELECT * FROM Block')}
        conditions = {r['GroupId'] for r in memory.execute('SELECT * FROM BlockCondition')}
        nodes = {r['StoryNodeId'] for r in memory.execute('SELECT * FROM StoryNode')}
        matches = {r[0] for r in memory.execute('SELECT DISTINCT GroupId FROM StoryMatch')}
        dialogs = {r[0] for r in memory.execute('SELECT DISTINCT GroupId FROM Dialog')}
        for r in expected['Block']:
            for col in ('PreConditionGroup', 'PostConditionGroup', 'PreDialogPostCondition'):
                if r[col] and r[col] not in conditions:
                    raise ValueError('Missing condition group: ' + r[col])
            routes = r['EventType'] in ('Group', 'GroupFirst', 'TalkOn', 'Choice', 'RandomOne')
            if (routes or (r['EventType'] == 'ReloadGroup' and r['EventId'])) and r['EventId'] not in blocks:
                raise ValueError('Missing block group: ' + r['EventId'])
            if r['Dialog'] and r['Dialog'] not in dialogs:
                raise ValueError('Missing dialogue group: ' + r['Dialog'])
            for col in ('StoryNode1', 'StoryNode2', 'StoryNode3'):
                if r[col] and r[col][4:] not in nodes:
                    raise ValueError('Missing story node: ' + r[col])
        for r in expected['StoryNode']:
            for col in ('OnAddedBlock', 'ExpirationBlock'):
                if r[col] and r[col] not in blocks:
                    raise ValueError('Missing node block: ' + r[col])
            if r['ExpirationStoryNode'] and r['ExpirationStoryNode'] not in nodes:
                raise ValueError('Missing successor node: ' + r['ExpirationStoryNode'])
        for r in expected['BlockCondition']:
            if r['ConditionType'] == 'StoryMatch' and r['ConditionKey'] not in matches:
                raise ValueError('Missing casting group: ' + r['ConditionKey'])
        verify_policy(memory, document, parsed)
    return {'status': 'PASS', 'otherNativeRowsUnchanged': True, 'originCastingEdits': len(casting),
            'repeatApplication': 'PASS',
            'addedRows': {t: len(rs) for t, rs in expected.items()},
            'localizationKeys': len(parsed), 'gameplay': 'NOT RUN: review before a game session'}


def verify_policy(connection, document=None, locale=None):
    """Check the requested roster and guards independently of generated rows."""
    backstories = {r['BackstoryId']: dict(r) for r in connection.execute('SELECT * FROM Backstory')}
    blocks = [dict(r) for r in connection.execute('SELECT * FROM Block')]
    conditions = [dict(r) for r in connection.execute('SELECT * FROM BlockCondition')]
    tags = [dict(r) for r in connection.execute('SELECT * FROM Tag')]
    starters, hub = active_roster(backstories)
    document = configured_roster(backstories, validate(document) if document is not None else None)
    verify_contact_guards(connection, blocks, conditions)
    hire_backstories.verify_events(connection, hub, document, locale)
    roster_actors = {backstories[bid]['CharStoryId'] for bid in (*hub, *starters)}
    deployment_actors = roster_actors | {'PTA_' + tag for tag in STARTING_TAGS.values()}
    group_deployment = uses_starting_group_tags(tags, conditions)
    if group_deployment and not set(STARTING_TAGS.values()) <= {r['TagId'] for r in tags if r['TagClass'] == 23}:
        raise ValueError('Origin deployment is missing a shipped starting-group identity tag.')
    for group, starts in ORIGINS.items():
        origin = 'OriginStory_' + group.split('_')[1]
        if not any(b['GroupId'] == origin and b['PostConditionGroup'] == group for b in blocks):
            raise ValueError('Shipped origin no longer calls its deployment group: ' + origin)
        if group_deployment:
            actors = {'PTA_' + STARTING_TAGS[slot]: start for slot, start in starts.items()}
        else:
            actors = {backstories[bid]['CharStoryId']: starts[backstories[bid]['NewGame']]
                      for bid in starters if backstories[bid]['NewGame'] in starts}
            for bid in hub:
                entry = document['hub'][str(bid)]
                if entry['include'] and entry['slot'] in starts:
                    actors[backstories[bid]['CharStoryId']] = starts[entry['slot']]
        actual = Counter((r['ActorId'], r['ConditionType'], r['ConditionValue'], r['ConditionValue2'])
                         for r in conditions if r['GroupId'] == group and r['ActorId'] in deployment_actors)
        wanted = Counter(row for actor, start in actors.items()
                         for row in ((actor, 'CharAltStart', start, 0), (actor, 'CharacterStatus', 1, 1)))
        if actual != wanted:
            raise ValueError('Origin deployment does not match the shipped and selected groups: ' + group)
    for index, source_id in enumerate(hub):
        native = backstories[source_id]
        clone = backstories.get(BASE + index)
        selection = document['hub'][str(source_id)]
        if not selection['include']:
            if clone is not None:
                raise ValueError('Excluded Hub character has a starting template: ' + str(source_id))
            continue
        wanted_slot = selection['slot']
        wanted = dict(native, BackstoryId=BASE + index, BackstoryGroup=1,
                      NewGame=wanted_slot, BlockGroup=mod_id(f'B_Start_{source_id}'))
        if clone != wanted:
            raise ValueError('Starting template changed character data or uses the wrong slot: ' + str(source_id))
        original_entries = [b for b in blocks if (b['GroupId'] or '').startswith('B_UHUB_Recruit_')
                            and any(c['GroupId'] == b['PostConditionGroup']
                                    and c['ConditionType'] == 'AddCharacter'
                                    and c['ConditionValue2'] == native['BackstoryGroup']
                                    and (c['ActorId'] or '').startswith('PCT_') for c in conditions)]
        if len(original_entries) != 1:
            raise ValueError('Original Hub entry lost: ' + str(source_id))
        flag = original_entries[0]['PreState1'].replace('NOT_', 'ADD_', 1)
        init = [b for b in blocks if b['GroupId'] == clone['BlockGroup']]
        if len(init) != 1 or init[0]['PostState1'] != flag:
            raise ValueError('Starting Hub character lacks its native hired guard: ' + str(source_id))
        wanted_tags = []
        if wanted_slot == 4:
            wanted_tags.append((native['CharStoryId'], 'ADD_PersonID_StartingHacker'))
        if wanted_slot == 3 and source_id in DRONE_PILOTS:
            wanted_tags.append((native['CharStoryId'], 'ADD_JobMem_Stealth'))
        actual_tags = [(r['ActorId'], r['ConditionKey']) for r in conditions
                       if r['GroupId'] == init[0]['PostConditionGroup'] and r['ConditionType'] == 'Tag']
        if actual_tags != wanted_tags:
            raise ValueError('Starting casting tags do not match selected group: ' + str(source_id))
    racer = document['hub'][str(RACER)]
    reloads = {b['BlockId']: b for b in blocks
               if BASE <= b['BlockId'] <= LAST_ID and b['EventType'] == 'ReloadGroup'}
    if reloads.pop(STEALTH_CONTACT_RELOAD_BLOCK, None) is None:
        raise ValueError('Missing stealth contact reload')
    verify_duplicate_repair(connection, reloads.pop(REPAIR_RELOAD, None), blocks, conditions, backstories)
    wanted_reloads = {RACER_STEALTH_RELOAD_BLOCK} if racer['include'] and racer['slot'] == 3 else set()
    if reloads.keys() != wanted_reloads:
        raise ValueError('Racer stealth reload does not match the selected roster')
    for repair in reloads.values():
        actor = backstories[RACER]['CharStoryId']
        checks = [(r['ConditionType'], r['ActorId'], r['ConditionKey'], r['OptionId'])
                  for r in conditions if r['GroupId'] == repair['PreConditionGroup']]
        actions = [(r['ConditionType'], r['ActorId'], r['ConditionKey'], r['OptionId'])
                   for r in conditions if r['GroupId'] == repair['PostConditionGroup']]
        if (repair['PreState1'] != 'HAS_' + mod_id(f'Finish_{RACER}_Queued')
                or checks != [('HasCharacter', actor, '', 1), ('Tag', actor, 'JobMem_Stealth', -1),
                              ('Tag', actor, 'PersonID_StartingHacker', -1)]
                or actions != [('Tag', actor, 'ADD_JobMem_Stealth', 0)]):
            raise ValueError('Racer stealth reload must only repair a starting Racer missing the stealth tag')
    templates = {HUB_TEMPLATE_BASE + i: bid for i, bid in enumerate(starters)}
    nodes = dict(connection.execute('SELECT StoryNodeId, OnAddedBlock FROM StoryNode'))
    actions = hire_backstories.groups(conditions)
    actual = []
    for b in blocks:
        if not BASE <= b['BlockId'] <= LAST_ID or b['EventType'] != 'Recruit':
            continue
        creation = actions[b['PostConditionGroup']]
        if len(creation) != 1 or creation[0]['ConditionType'] != 'AddCharacter' or creation[0]['ConditionValue3'] != 1:
            raise ValueError('Recruit entry lacks exactly one player character')
        template = creation[0]['ConditionValue']
        if template not in templates:
            raise ValueError('Recruit entry must use a Hub-only starter template: ' + str(template))
        bid = templates[template]
        actual.append(bid)
        native = backstories[bid]
        setup = mod_id(f'B_Hub_{bid}_Setup')
        wanted = dict(native, BackstoryId=template, BackstoryGroup=template, NewGame=0,
                      ContactLink1=0, ContactLink2=0, BlockGroup=setup)
        if backstories.get(template) != wanted:
            raise ValueError('Hub template must preserve the starter and delegate contact setup: ' + str(bid))
        node = mod_id(f'SN_Hub_{bid}')
        if b['StoryNode1'] != 'ADD_' + node or nodes.get(node) != '':
            raise ValueError('Hub offer must not replay backstory setup: ' + str(bid))
        setup_blocks = sorted((row for row in blocks if row['GroupId'] == setup), key=lambda row: row['BlockId'])
        links = [native[field] for field in ('ContactLink1', 'ContactLink2') if native[field]]
        created = [c['ConditionValue'] for row in setup_blocks for c in actions[row['PostConditionGroup']]
                   if c['ConditionType'] == 'AddCharacter']
        target = mod_id('B_Hub_35_LinkedSetup') if bid == 35 else native['BlockGroup']
        if (created != links or len(setup_blocks) != len(links) + bool(target)
                or (target and (setup_blocks[-1]['EventType'], setup_blocks[-1]['EventId']) != ('Group', target))):
            raise ValueError('Hub setup must create each linked contact once before relationships: ' + str(bid))
        if b['GroupId'] != 'B_UHUB_Recruit_' + GROUPS[native['JobTypeId']]:
            raise ValueError('Starter is in the wrong Hub class: ' + str(bid))
        guards = [c for c in conditions if c['GroupId'] == b['PreConditionGroup']]
        if len(guards) != 1 or guards[0]['ConditionType'] != 'HasCharacter' or guards[0]['OptionId'] != -1 or guards[0]['ActorId'] != 'PTG_' + native['TagID']:
            raise ValueError('Starter lacks the existing-character guard: ' + str(bid))
    if sorted(actual) != sorted(bid for bid in starters if document['starters'][str(bid)]):
        raise ValueError('Starter Hub coverage is incomplete or duplicated')


def verify_duplicate_repair(connection, reload, blocks, conditions, backstories):
    """Follow each contact purge backwards to the candidate and keeper lookups."""
    entry = mod_id('B_RepairContacts')
    groups = hire_backstories.groups(blocks)
    actions = hire_backstories.groups(conditions)
    matches = hire_backstories.groups(dict(r) for r in connection.execute('SELECT * FROM StoryMatch'))
    contacts = {r['ContactBackstoryId']: r for r in connection.execute('SELECT * FROM ContactBackstory')}
    protected = {r[0] for r in connection.execute(
        "SELECT TagId FROM Tag WHERE TagId GLOB 'RelTag_*' OR TagId GLOB 'Mem_*'")}
    rules = [(bid, cid, rel) for bid, cid, rel in HUB_CONTACTS if bid in backstories]
    if not reload or reload['EventId'] != entry or len(groups[entry]) != len(rules):
        raise ValueError('Missing or incomplete Hub contact repair reload')

    def checks(group):
        return Counter((r['ConditionType'], r['ActorId'], r['ConditionKey'], r['OptionId'], r['ConditionValue'])
                       for r in actions[group])

    purges = set()
    for bid, cid, rel in rules:
        merc = backstories[bid]['CharStoryId']
        tag, status = contacts[cid]['TagID'], contacts[cid]['Status']
        role, hired = mod_id(f'NCT_Repair_{cid}'), 'HAS_' + mod_id(f'Hub_{bid}_Hired')
        keep, loose = mod_id(f'Match_Repair_{cid}_Keep'), mod_id(f'Match_Repair_{cid}_Loose')
        for name, actor, required, excluded in (
                (keep, mod_id(f'NCT_Repair_{cid}_Keep'), 'RelTag_' + rel + '+' + merc, ('', '', '')),
                (loose, role, '', ('RelTag_' + rel, 'RelTag_Likes', 'RelTag_Dislikes'))):
            selectors = matches[name]
            if len(selectors) != 1:
                raise ValueError('Missing or ambiguous contact repair selector ' + name)
            actual = {k: v for k, v in selectors[0].items() if v and k not in ('StoryMatchId', 'GroupId')}
            wanted = dict(Status=status, ActorId=actor, TagReq1=tag, TagReq2=required,
                          TagNot1=excluded[0], TagNot2=excluded[1], TagNot3=excluded[2])
            if actual != {k: v for k, v in wanted.items() if v}:
                raise ValueError('Unsafe contact repair selector ' + name)

        decision = mod_id(f'B_Repair_{cid}')
        callers = [b for b in blocks if b['EventId'] == decision]
        # GameDb.ReadBlocksByGroupId orders by the internal Id.
        branches = sorted(groups[decision], key=lambda b: b['Id'])
        if len(callers) != 1 or len(branches) != 2:
            raise ValueError(f'Invalid contact repair routes for {cid}')
        cast, (remove, release) = callers[0], branches
        anchor = ('StoryMatch', '', keep, 0, 0)
        candidate = ('StoryMatch', '', loose, 0, 0)
        guard = Counter([anchor, ('Tag', role, tag, 1, 0), ('StoryMatch', '', loose, 0, -1)])
        guard.update(('Tag', role, name, -1, 0) for name in protected)
        if (cast['GroupId'] != entry or cast['EventType'] != 'GroupFirst'
                or remove['EventType'] != 'Event' or release['EventType'] != 'Event'
                or any(b['PreDialogPostCondition'] or b['Dialog'] for b in (cast, remove, release))
                or cast['PreState1'] != hired or remove['PreState1'] != hired
                or checks(cast['PreConditionGroup']) != Counter([
                    ('HasCharacter', merc, '', 1, 0), candidate, anchor, ('Tag', role, tag, -1, 0)])
                or checks(cast['PostConditionGroup']) != Counter([candidate])
                or checks(remove['PreConditionGroup']) != guard
                or checks(remove['PostConditionGroup']) != Counter([('Purge', role, '', 0, 0)])
                or release['PreConditionGroup'] or release['PreState1'] or release['PreState2']
                or checks(release['PostConditionGroup']) != Counter([('TempStoryId', role, role, -1, 0)])):
            raise ValueError(f'Unsafe contact repair guard or fallback for {cid}')
        purges.add((remove['BlockId'], remove['PostConditionGroup'], role))
    actual = [(b['BlockId'], b[field], r['ActorId']) for b in blocks if BASE <= b['BlockId'] <= LAST_ID
              for field in ('PreDialogPostCondition', 'PostConditionGroup') for r in actions[b[field]]
              if r['ConditionType'] == 'Purge' and not r['ActorId'].startswith('PCT_')]
    if Counter(actual) != Counter(purges):
        raise ValueError('Unexpected contact purge outside the guarded Hub repair')


def verify_contact_guards(connection, blocks, conditions):
    actions = hire_backstories.groups(conditions)
    contacts = [dict(r) for r in connection.execute('SELECT * FROM ContactBackstory')]
    by_id = hire_backstories.groups(contacts, 'ContactBackstoryId')
    by_pool = hire_backstories.groups(contacts, 'BackstoryGroup')
    tags = {r[0] for r in connection.execute('SELECT TagId FROM Tag')}
    for row in conditions:
        if (row['GroupId'].endswith('_HireEveryone') and row['ConditionType'] == 'HasCharacter'
                and row['ActorId'].startswith(('NCP_', 'NCT_', 'NTG_'))):
            raise ValueError(f'Contact {row["ActorId"]} still uses the mercenary lookup')
    for block in blocks:
        if not block['GroupId'].endswith('_HireEveryone'):
            continue
        for field in ('PreDialogPostCondition', 'PostConditionGroup'):
            for row in actions[block[field]]:
                if row['ConditionType'] != 'AddCharacter' or row['ActorId'].startswith('PCT_'):
                    continue
                if not row['ActorId'].startswith(('NCP_', 'NCT_')):
                    raise ValueError(f'Invalid contact actor for {block["BlockId"]}: {row["ActorId"]}')
                candidates = (by_pool[row['ConditionValue2']] if row['ConditionValue'] == -1
                              else by_id[row['ConditionValue']])
                if len(candidates) != 1:
                    raise ValueError(f'Contact creation in {block["BlockId"]} needs one reviewed backstory')
                identity, tag = hire_backstories.contact_identity(candidates[0], row['ActorId'], tags)
                if not any(r['ConditionType'] == 'Tag' and r['OptionId'] == -1
                           and r['ActorId'] == identity and r['ConditionKey'] == tag
                           for r in actions[block['PreConditionGroup']]):
                    raise ValueError(f'Unguarded contact creation in {block["BlockId"]}: {identity}')


def validate_roster(database, document):
    source, expected, _summary = build(database, document)
    texts = source['RawText']['Generic']
    verify(database, '\n'.join(source['RawSQL']).encode('utf-8'), encode(texts), expected, texts, document)


def prepare(database, document, project, contract, inputs):
    source, expected, summary = build(database, document)
    source_bytes = encode(source)
    files, parser_inputs = prepare_parser(source_bytes, project, contract, SOURCE)
    for path, checked in parser_inputs.items():
        if path in inputs and inputs[path] != checked:
            raise ValueError('Parser input changed during preparation: ' + str(path))
        inputs[path] = checked
    report = verify(database, files['data.sql'], files['en-US.json'], expected, source['RawText']['Generic'], document)
    report.update(summary)
    report['files'] = {n: hashlib.sha256(b).hexdigest() for n, b in files.items()}
    return source_bytes, files, report


def project_outputs(project, workshop):
    manifest = project / 'source_data/stories.manifest'
    source = manifest.parent / SOURCE
    payloads = payload_paths(project, workshop)
    expected = {p: state(p) for p in (manifest, source, *payloads)}
    if expected[manifest] is not None:
        entries = [s.strip() for s in manifest.read_text(encoding='utf-8-sig').splitlines()
                   if s.strip() and not s.lstrip().startswith('#')]
        if entries != [SOURCE]:
            raise ValueError('The selected project contains another mod manifest; choose Hire Everyone.')
    return manifest, source, payloads, expected


def send(config_dir, project_dir, database=None, expect=None):
    if not str(project_dir).strip():
        raise ValueError('Choose the initialized Hire Everyone Modkit folder.')
    project, config = Path(project_dir).resolve(), Path(config_dir).resolve()
    if project == config or config in project.parents or not (project / 'upload_content').is_dir():
        raise ValueError('Choose the initialized Hire Everyone Modkit folder outside the live config directory.')
    workshop, inputs = steam_workshop.local_install_target(project, state)
    database = database_path(database)
    tuning = config / FILE
    contract = parser_contract(project)
    inputs.update({p: state(p) for p in (database, database.parent / 'en-US.json', tuning, contract)})
    if expect is not None:
        for key, path in ((FILE, tuning), ('@official-data.db', database)):
            if expect.get(key) != (inputs[path][2] if inputs[path] else None):
                raise ValueError('Hire Everyone inputs changed on disk; reload before sending.')
    manifest, source, payloads, expected = project_outputs(project, workshop)
    source_bytes, files, report = prepare(database, load(config), project, contract, inputs)
    outputs = {manifest: (SOURCE + '\n').encode(), source: source_bytes}
    outputs.update({p: files[p.name] for p in payloads})
    written = commit_files(outputs, expected, inputs)
    return {'ok': True, 'written': written, 'installedDir': str(workshop), 'files': report['files'],
            'next': 'Hire Everyone prepared and installed locally. Start or restart Cyber Knights to test.'}


def selftest(database):
    import copy
    source, expected, _summary = build(database)
    sql_bytes = ('\n'.join(source['RawSQL']) + '\n').encode('utf-8')
    text_bytes = encode(source['RawText']['Generic'])
    verify(database, sql_bytes, text_bytes, expected, source['RawText']['Generic'])
    with StaticData(database) as original, closing(sqlite3.connect(':memory:')) as memory:
        original.connection.backup(memory)
        memory.executescript(sql_bytes.decode())
        for native, starter in ((291, 567353), (297, 567402), (301, 567546)):
            select = 'SELECT TagReq1 FROM StoryMatch WHERE StoryMatchId=?'
            shipped = original.connection.execute(select, (native,)).fetchone()
            if not shipped or any(memory.execute(select, (identity,)).fetchone() != shipped
                                  for identity in (native, starter)):
                raise AssertionError(f'Hub and Finish Backstory sponsor tags differ from the shipped row {native}')
        mission_casts = 'SELECT * FROM StoryMatch WHERE StoryMatchId IN (96, 175) ORDER BY StoryMatchId'
        if memory.execute(mission_casts).fetchall() != original.connection.execute(mission_casts).fetchall():
            raise AssertionError('Hire Everyone changed mission casting')
        traits = original.connection.execute('''SELECT BlockId, PostState3 FROM Block
            WHERE BlockId IN (305908, 305909, 305910) ORDER BY BlockId''').fetchall()
        starter_traits = memory.execute('''SELECT BlockId, PostState3 FROM Block
            WHERE GroupId='B_Finish_305900_Traits_HireEveryone' ORDER BY BlockId''').fetchall()
        if len(traits) != 3 or [tag for _, tag in starter_traits] != [tag for _, tag in traits]:
            raise AssertionError('Deserter starter choices differ from the shipped trait set')
        native_id, _ = traits[0]
        starter_id, _ = starter_traits[0]
        if source['RawText']['Generic'][f'BlockDesc.{starter_id}'] != original.locale[f'BlockDesc.{native_id}']:
            raise AssertionError('Deserter starter text differs from the shipped first trait choice')
    passed = ['origin casting, shipped sponsor tags and Deserter traits, additive scope, pointers, slots, duplicate guards, and repeat application']
    for name, operation in [
        ('native UPDATE refused', 'UPDATE Backstory SET NewGame=0 WHERE BackstoryId=22;'),
        ('unreviewed dialogue UPDATE refused', 'UPDATE Dialog SET ActorId=\'PCP_Face\' WHERE DialogId=3380;'),
        ('native sponsor UPDATE refused', "UPDATE StoryMatch SET TagReq1='Faction_Syndicates' WHERE StoryMatchId=291;"),
        ('native DELETE refused', 'DELETE FROM Backstory WHERE BackstoryId=22;'),
        ('unrelated INSERT refused', 'INSERT INTO Rule (RuleId) VALUES (567000);')]:
        try:
            verify(database, operation.encode() + b'\n' + sql_bytes, text_bytes, expected, source['RawText']['Generic'])
        except (ValueError, sqlite3.DatabaseError):
            passed.append(name)
        else:
            raise AssertionError(name)
    # Change both the SQL result and its expected rows: policy checks must still
    # catch an incorrect slot or a missing duplicate guard.
    for name in ('wrong starting slot refused', 'missing duplicate guard refused', 'mercenary lookup for contact refused'):
        altered = copy.deepcopy(expected)
        if name.startswith('wrong'):
            altered['Backstory'][0]['NewGame'] = 5
        elif name.startswith('mercenary'):
            guard = next(r for r in altered['BlockCondition'] if r['ActorId'] == 'NTG_PersonID_Recruit_Agent_Escaped_Son'
                         and r['ConditionType'] == 'Tag' and r['OptionId'] == -1)
        else:
            guard = next(r for r in altered['BlockCondition'] if r['GroupId'] == mod_id(f'Pre_Hub_{STARTERS[0]}_Absent'))
            guard['OptionId'] = 1
        with StaticData(database) as original:
            memory = sqlite3.connect(':memory:')
            original.connection.backup(memory)
            memory.executescript(sql_bytes.decode())
            if name.startswith('wrong'):
                memory.execute('UPDATE Backstory SET NewGame=5 WHERE BackstoryId=?', (BASE,))
            elif name.startswith('mercenary'):
                memory.execute("UPDATE BlockCondition SET ConditionType='HasCharacter' WHERE GroupId=?", (guard['GroupId'],))
            else:
                memory.execute('UPDATE BlockCondition SET OptionId=1 WHERE GroupId=?', (guard['GroupId'],))
            memory.row_factory = sqlite3.Row
            try:
                verify_policy(memory)
            except ValueError:
                passed.append(name)
            else:
                raise AssertionError(name)
            finally:
                memory.close()
    with StaticData(database) as original:
        original.connection.row_factory = sqlite3.Row
        selection = defaults({r['BackstoryId']: r for r in original.connection.execute('SELECT * FROM Backstory')})
    selection['hub']['4000']['slot'] = 3
    # Start with the moved-in stealth candidate, then remove other coverage.
    # Adding a slot-3 candidate legitimately introduces its reserved blocks.
    _, covered_rows, _summary = build(database, selection)
    selection['starters']['14'] = False
    selection['hub']['4003']['slot'] = 5
    selection['hub']['4004']['slot'] = 4
    selection['hub']['4005']['include'] = False
    selection['hub'][str(RACER)]['slot'] = 5
    selection['hub'][str(DESERTER)]['include'] = False
    alternate, rows, _summary = build(database, selection)
    texts = alternate['RawText']['Generic']
    verify(database, '\n'.join(alternate['RawSQL']).encode(), encode(texts), rows, texts, selection)
    original_block_ids = {r['BlockId']: r['GroupId'] for r in covered_rows['Block']}
    if any(original_block_ids.get(r['BlockId']) != r['GroupId'] for r in rows['Block']):
        raise AssertionError('Roster exclusions renumbered previously exported blocks')
    passed.append('group changes and exclusions in both origins, starter filtering and stable IDs')
    with StaticData(database) as original:
        with sqlite3.connect(':memory:') as memory:
            original.connection.backup(memory)
            memory.executescript('\n'.join(alternate['RawSQL']))
            group = 'Post_Amnesia_TutorialSkipOrEnd'
            actor = memory.execute("SELECT ActorId FROM BlockCondition WHERE GroupId=? "
                                   "AND ActorId IN ('PTA_PersonID_StartingGroup_3','PCP_UHUB_Hacker') "
                                   "AND ConditionType='CharAltStart'", (group,)).fetchone()[0]
            memory.execute("DELETE FROM BlockCondition WHERE GroupId=? "
                           "AND ActorId=? AND ConditionType='CharAltStart'", (group, actor))
            memory.row_factory = sqlite3.Row
            try:
                verify_policy(memory, selection)
            except ValueError as exc:
                if 'Origin deployment' not in str(exc):
                    raise
                passed.append('missing origin deployment row refused')
            else:
                raise AssertionError('Missing origin deployment row passed')
    return passed


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--data', type=Path, default=DEFAULT_DB)
    parser.add_argument('--out', type=Path, default=PROJECT)
    parser.add_argument('--config', type=Path, default=CONFIG)
    parser.add_argument('--install', action='store_true')
    parser.add_argument('--selftest', action='store_true')
    args = parser.parse_args()
    if args.selftest:
        print(json.dumps({'status': 'PASS', 'checks': selftest(args.data)}, indent=2))
        return
    schema = parser_contract(UPLOADER)
    watched = [args.data, args.data.parent / 'en-US.json', Path(__file__), Path(hire_backstories.__file__),
               Path(hire_backstory_copy.__file__), schema, args.config / FILE]
    inputs = {p: state(p) for p in watched}
    destinations = [args.out / 'source_data/stories.manifest', args.out / 'source_data/hire-everyone.json',
                    args.out / 'prepared/_data/data.sql', args.out / 'prepared/_data/en-US.json',
                    args.out / 'review.json']
    expected_states = {p: state(p) for p in destinations}
    if args.install:
        workshop, registration = steam_workshop.local_install_target(UPLOADER, state)
        if workshop != WORKSHOP.resolve():
            raise ValueError('HireEveryone must be registered to Workshop item ' + WORKSHOP.name)
        inputs.update(registration)
        manifest, source, payloads, install_states = project_outputs(UPLOADER, workshop)
        expected_states.update(install_states)
    source_bytes, files, report = prepare(args.data, load(args.config), UPLOADER, schema, inputs)
    report['inputs'] = {str(p): s[2] if s is not None else None for p, s in inputs.items()}
    outputs = {args.out / 'source_data/stories.manifest': b'hire-everyone.json\n',
               args.out / 'source_data/hire-everyone.json': source_bytes,
               args.out / 'review.json': encode(report)}
    outputs.update({args.out / 'prepared/_data' / n: b for n, b in files.items()})
    if args.install:
        outputs.update({manifest: (SOURCE + '\n').encode(), source: source_bytes})
        outputs.update({p: files[p.name] for p in payloads})
    written = commit_files(outputs, expected_states, inputs)
    print(json.dumps({'status': 'PASS', 'written': written, 'report': report}, indent=2, ensure_ascii=True))


if __name__ == '__main__':
    main()
