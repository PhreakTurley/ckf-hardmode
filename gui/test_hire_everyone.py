"""Exercise the Hire Everyone roster through normal Editor save/export paths."""
from pathlib import Path
from contextlib import closing
import json
import sqlite3
import shutil
import sys
import tempfile
import unittest

import serve
import build_hire_everyone as hire
from test_party_size import registered_project


class HireEveryoneTests(unittest.TestCase):
    def assert_stealth_contact_repair(self, connection):
        reload_group, absent = connection.execute("""SELECT EventId, PreConditionGroup FROM Block
            WHERE BlockId=? AND EventType='ReloadGroup'""", (hire.STEALTH_CONTACT_RELOAD_BLOCK,)).fetchone()
        self.assertCountEqual(connection.execute("""SELECT ActorId, ConditionKey, OptionId
            FROM BlockCondition WHERE GroupId=? AND ConditionType='Tag'""", (absent,)).fetchall(),
            [(actor, tag, -1) for seller, tag in [('NCP_Potato', 'PersonID_NPC_Potato'),
                                                 ('NCP_Dancehall', 'PersonID_NCP_Dancehall')]
             for actor in (seller, 'NTG_' + tag)])
        dispatcher, = connection.execute("SELECT EventId FROM Block WHERE GroupId=? AND EventType='GroupFirst'",
                                         (reload_group,)).fetchone()
        branches = connection.execute("""SELECT c.ActorId, b.PreState1, b.EventId FROM Block b
            JOIN BlockCondition c ON c.GroupId=b.PreConditionGroup
            WHERE b.GroupId=? AND b.EventType='RandomOne' AND c.ConditionType='HasCharacter'
                AND c.OptionId=1 ORDER BY b.BlockId""", (dispatcher,)).fetchall()
        self.assertEqual([(actor, state) for actor, state, _ in branches],
            [('PCP_Emille', 'NOT_Hub_14_Hired_HireEveryone'), ('PCP_Soren', 'NOT_Hub_33_Hired_HireEveryone'),
             ('PCP_UHUB_Agent_Escaped', 'HAS_Finish_4012_Queued_HireEveryone'),
             ('PCP_DronePilot_Racer', 'HAS_Finish_305800_Queued_HireEveryone'),
             ('PCP_DronePilot_Deserter', 'HAS_Finish_305900_Queued_HireEveryone')])
        for actor, _, group in branches:
            choices = connection.execute("""SELECT PostConditionGroup FROM Block WHERE GroupId=?
                AND Weight=1 AND PreConditionGroup=? ORDER BY BlockId""", (group, absent)).fetchall()
            self.assertEqual(len(choices), 2)
            for (post,), (cid, seller, seller_relationship) in zip(choices,
                    [(5002, 'NCP_Potato', 'Protective'), (5014, 'NCP_Dancehall', 'Friend')]):
                actions = connection.execute("""SELECT ConditionType, ActorId, ActorId2, ConditionKey, ConditionValue
                    FROM BlockCondition WHERE GroupId=? ORDER BY JsonId""", (post,)).fetchall()
                self.assertEqual(actions[0], ('AddCharacter', seller, '', '', cid))
                self.assertCountEqual(actions[1:], [('Tag', actor, seller, 'ADD_RelTag_Friend', 0),
                    ('Tag', seller, actor, 'ADD_RelTag_' + seller_relationship, 0)])

    def test_emille_hub_offer_runs_one_contact_setup(self):
        source, _, _ = hire.build(hire.DEFAULT_DB)
        with hire.StaticData() as original, closing(sqlite3.connect(':memory:')) as db:
            original.connection.backup(db)
            db.executescript('\n'.join(source['RawSQL']))
            self.assertEqual(db.execute("""SELECT ContactLink1, ContactLink2, BlockGroup
                FROM Backstory WHERE BackstoryId=14""").fetchone(), (5002, 5003, 'B_Backstory_Emille'))
            candidate, = db.execute("""SELECT s.BackstoryId, s.NewGame, s.ContactLink1, s.ContactLink2,
                    s.BlockGroup, n.OnAddedBlock
                FROM Block b JOIN BlockCondition c ON c.GroupId=b.PostConditionGroup
                JOIN Backstory s ON s.BackstoryId=c.ConditionValue
                JOIN StoryNode n ON 'ADD_' || n.StoryNodeId=b.StoryNode1
                WHERE n.StoryNodeId='SN_Hub_14_HireEveryone' AND c.ConditionType='AddCharacter'
                    AND s.CharStoryId='PCP_Emille'""").fetchall()
            template, slot, first, second, setup, on_added = candidate
            self.assertEqual((slot, first, second, on_added), (0, 0, 0, ''))
            self.assertEqual(db.execute("""SELECT b.EventType, b.EventId, c.ActorId, c.ConditionValue,
                    p.ConditionKey, p.OptionId FROM Block b
                LEFT JOIN BlockCondition c ON c.GroupId=b.PostConditionGroup AND c.ConditionType='AddCharacter'
                LEFT JOIN BlockCondition p ON p.GroupId=b.PreConditionGroup AND p.ConditionType='Tag'
                WHERE b.GroupId=? ORDER BY b.BlockId""", (setup,)).fetchall(), [
                    ('Event', '', 'NCP_Potato', 5002, 'PersonID_NPC_Potato', -1),
                    ('Event', '', 'NCP_Mongrel', 5003, 'PersonID_NPC_Mongrel', -1),
                    ('Group', 'B_Backstory_Emille', None, None, None, None)])
            self.assertEqual(source['RawText']['Generic'][f'Backstory.GivenName.{template}'],
                             original.locale['Backstory.GivenName.14'])
            db.row_factory = sqlite3.Row
            hire.verify_policy(db)
            db.execute('UPDATE Backstory SET ContactLink1=5002 WHERE BackstoryId=?', (template,))
            with self.assertRaisesRegex(ValueError, 'delegate contact setup'):
                hire.verify_policy(db)
            db.rollback()
            db.execute("UPDATE StoryNode SET OnAddedBlock=? WHERE StoryNodeId='SN_Hub_14_HireEveryone'", (setup,))
            with self.assertRaisesRegex(ValueError, 'replay backstory setup'):
                hire.verify_policy(db)

    def test_reload_repairs_only_a_distinct_unlinked_contact(self):
        # Exercise the exported predicates on synthetic eligible contacts.
        # The game resolves +PCP_... to the merc's PID at runtime.
        _, rows, _ = hire.build(hire.DEFAULT_DB)
        groups = hire.hire_backstories.groups(rows['Block'])
        conditions = hire.hire_backstories.groups(rows['BlockCondition'])
        matches = {r['GroupId']: r for r in rows['StoryMatch']}
        reload, = groups['B_Reload_RepairContacts_HireEveryone']
        entry = groups[reload['EventId']]
        self.assertEqual(len(entry), 20)
        self.assertFalse(any(r['TagReq1'] == 'PersonID_NPC_Wendigo' for r in matches.values()
                             if r['GroupId'].startswith('Match_Repair_')))
        for cid, identity, rel in [(5002, 'PersonID_NPC_Potato', 'RelTag_Protective'),
                                   (5003, 'PersonID_NPC_Mongrel', 'RelTag_Trusts')]:
            cast, = [r for r in entry if r['EventId'] == f'B_Repair_{cid}_HireEveryone']
            self.assertEqual(cast['PreState1'], 'HAS_Hub_14_Hired_HireEveryone')
            self.assertEqual(cast['EventType'], 'GroupFirst')
            branches = groups[cast['EventId']]
            single = {identity}
            linked = {identity, rel + '+PCP_Emille'}

            def run(contacts, roster=True):
                reserved = {}

                def has(tags, tag):
                    return tag in tags or any(t.partition('+')[0] == tag for t in tags)

                def eligible(name):
                    match = matches[name]
                    return [i for i, tags in enumerate(contacts) if i not in reserved.values()
                            and all(not match[k] or has(tags, match[k]) for k in ('TagReq1', 'TagReq2', 'TagReq3'))
                            and not any(has(tags, match[k]) for k in ('TagNot1', 'TagNot2', 'TagNot3'))]

                def passes(block):
                    for check in conditions[block['PreConditionGroup']]:
                        kind, actor, key = check['ConditionType'], check['ActorId'], check['ConditionKey']
                        if kind == 'HasCharacter':
                            if not roster or actor != 'PCP_Emille':
                                return False
                        elif kind == 'StoryMatch':
                            if bool(eligible(key)) == (check['ConditionValue'] == -1):
                                return False
                        else:
                            self.assertEqual(kind, 'Tag')
                            found = actor in reserved and has(contacts[reserved[actor]], key)
                            if found != (check['OptionId'] == 1):
                                return False
                    return True

                if not passes(cast):
                    return contacts
                action, = conditions[cast['PostConditionGroup']]
                name = action['ConditionKey']
                reserved[matches[name]['ActorId']] = eligible(name)[0]
                choice = next(b for b in branches if passes(b))
                action, = conditions[choice['PostConditionGroup']]
                target = reserved.pop(action['ActorId'])
                if action['ConditionType'] == 'Purge':
                    return contacts[:target] + contacts[target+1:]
                self.assertEqual((action['ConditionType'], action['OptionId']), ('TempStoryId', -1))
                return contacts

            for pair in ([single, linked], [linked, single]):
                self.assertEqual(run(pair), [linked])
                self.assertEqual(run(run(pair)), [linked])
                self.assertEqual(run(pair, roster=False), pair)
            for case in ([], [single], [linked], [single, single], [linked, linked], [single, linked, single],
                         [single, {identity, rel + '+PCP_Aaron'}], [linked, {'PersonID_NPC_Other'}],
                         [linked, {identity, 'RelTag_Owed+PCP_Aaron'}], [linked, {identity, 'Mem_BSCI_HatesMATS'}]):
                self.assertEqual(run(case), case)

    def test_unsafe_repair_export_is_refused(self):
        source, _, _ = hire.build(hire.DEFAULT_DB)
        with hire.StaticData() as original, closing(sqlite3.connect(':memory:')) as db:
            original.connection.backup(db)
            db.executescript('\n'.join(source['RawSQL']))
            db.row_factory = sqlite3.Row
            for edit in (
                "UPDATE StoryMatch SET TagReq2='' WHERE GroupId='Match_Repair_5002_Keep_HireEveryone'",
                "UPDATE StoryMatch SET TypeLimit=1 WHERE GroupId='Match_Repair_5002_Loose_HireEveryone'",
                "UPDATE Block SET PreState1='' WHERE EventId='B_Repair_5002_HireEveryone'",
                "UPDATE Block SET Id=99999999 WHERE PostConditionGroup='Post_Repair_5002_Purge_HireEveryone'",
                "UPDATE BlockCondition SET ActorId='NCP_Potato' WHERE GroupId='Post_Repair_5002_Purge_HireEveryone'",
                "DELETE FROM BlockCondition WHERE GroupId='Pre_Repair_5002_Purge_HireEveryone' AND ConditionValue=-1",
                "DELETE FROM BlockCondition WHERE GroupId='Post_Repair_5002_Release_HireEveryone'",
            ):
                with self.subTest(edit=edit):
                    self.assertEqual(db.execute(edit).rowcount, 1)
                    with self.assertRaisesRegex(ValueError, 'contact repair'):
                        hire.verify_policy(db)
                    db.rollback()

    def test_new_hub_entry_is_visible_and_marked_for_review(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            database = root / 'data.db'
            shutil.copy2(hire.DEFAULT_DB.parent / 'en-US.json', root / 'en-US.json')
            with hire.StaticData() as original, closing(sqlite3.connect(database)) as fixture:
                native_rows = hire.official_rows(original, ('Backstory', 'Block', 'BlockCondition'))
                native_offers, _ = hire.hire_backstories.hub_entries(native_rows)
                outside_scope = set(native_offers) - set(hire.HUB) | {4888}
                original.connection.backup(fixture)
                # Teach the fixture about one additional regular Hub offer.
                fixture.executescript("""
                    CREATE TEMP TABLE next_merc AS SELECT * FROM Backstory WHERE BackstoryId=4000;
                    UPDATE next_merc SET BackstoryId=4888, BackstoryGroup=4888;
                    INSERT INTO Backstory SELECT * FROM next_merc;
                    CREATE TEMP TABLE next_offer AS SELECT * FROM Block WHERE BlockId=91006;
                    UPDATE next_offer SET Id=384899901, BlockId=384899901, PostConditionGroup='Post_NewHub',
                        PreConditionGroup='Pre_NewHubNeedsReview';
                    INSERT INTO Block SELECT * FROM next_offer;
                    CREATE TEMP TABLE next_setup AS SELECT * FROM BlockCondition WHERE BlockConditionId=81;
                    UPDATE next_setup SET BlockConditionId=384899901, GroupId='Post_NewHub', ConditionValue2=4888;
                    INSERT INTO BlockCondition SELECT * FROM next_setup;
                """)
            result = hire.model(root, database, '')
            self.assertIsNone(result['error'], result)
            self.assertEqual({r['id'] for r in result['hub'] if r.get('backstoryIssue')}, outside_scope)
            self.assertFalse(next(r for r in result['hub'] if r['id'] == 4888)['editable'])
            self.assertNotIn('4888', result['document']['hub'])
            _, _, report = hire.build(database, result['document'])
            self.assertEqual(report['outsideStartingScope'], sorted(outside_scope))

    def test_saved_choices_get_defaults_for_characters_in_selected_snapshot(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            original = {'format': 1, 'starters': {str(bid): False for bid in hire.ORIGINAL_STARTERS},
                        'hub': {str(bid): {'include': False, 'slot': 4} for bid in hire.ORIGINAL_HUB}}
            path = root / hire.FILE
            path.write_bytes(hire.encode(original))
            result = hire.model(root, hire.DEFAULT_DB, '')
            self.assertIsNone(result['error'], result)
            self.assertEqual(result['document']['hub'].pop('305800'), {'include': True, 'slot': 3})
            self.assertEqual(result['document']['hub'].pop('305900'), {'include': True, 'slot': 3})
            self.assertEqual(result['document']['hub'].pop('306200'), {'include': True, 'slot': 5})
            self.assertTrue(result['document']['starters'].pop('509000'))
            self.assertEqual(result['document'], original)
            self.assertEqual(json.loads(path.read_bytes()), original)
            original['hub']['305800'] = {'include': False, 'slot': 5}
            path.write_bytes(hire.encode(original))
            result = hire.load(root)
            self.assertEqual(result['hub'].pop('305900'), {'include': True, 'slot': 3})
            self.assertEqual(result, original)
            self.assertEqual(json.loads(path.read_bytes()), original)

    def test_editing_old_snapshot_preserves_saved_breachers(self):
        older = hire.DEFAULT_DB.parent / '3.0.27/data.db'
        if not older.is_file():
            self.skipTest('3.0.27 official snapshot is unavailable')
        with tempfile.TemporaryDirectory() as directory:
            config = Path(directory)
            model = hire.model(config, older, '')
            self.assertIsNone(model['error'], model)
            self.assertNotIn('509000', model['document']['starters'])
            self.assertNotIn('306200', model['document']['hub'])

            saved = hire.model(config, hire.DEFAULT_DB, '')['document']
            saved['starters']['509000'] = False
            saved['hub']['306200'] = {'include': True, 'slot': 4}
            (config / 'ckf.hardmode.cfg').write_text('[General]\nEnabled = false\n', encoding='utf-8')
            (config / hire.FILE).write_bytes(hire.encode(saved))
            app = serve.App({'configDirOverride': str(config)}, 'test', static_source=older)
            loaded = app.api_model(editor=True)
            roster = loaded['hireEveryone']
            self.assertIsNone(roster['error'], roster)
            self.assertNotIn(509000, {row['id'] for row in roster['starters']})
            self.assertNotIn(306200, {row['id'] for row in roster['hub']})
            self.assertEqual(roster['document'], saved)
            roster['document']['starters']['14'] = False
            receipt = app.api_save({'hireEveryone': roster['document']}, expect=loaded['fingerprints'])
            self.assertTrue(receipt['ok'], receipt)
            saved['starters']['14'] = False
            self.assertEqual(hire.model(config, hire.DEFAULT_DB, '')['document'], saved)

    def test_save_and_export_selected_groups(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            config = root / 'config'
            config.mkdir()
            (config / 'ckf.hardmode.cfg').write_text('[General]\nEnabled = false\n', encoding='utf-8')
            project = root / 'WorkshopContent/HireEveryone'
            (project / 'upload_content').mkdir(parents=True)
            workshop = registered_project(root, project, '1001')
            app = serve.App({'configDirOverride': str(config), 'hireEveryoneProjectDir': str(project)},
                            'test', static_source=hire.DEFAULT_DB)
            loaded = app.api_model(editor=True)
            document = loaded['hireEveryone']['document']
            self.assertEqual(document['hub']['4000'], {'include': True, 'slot': 4})
            self.assertEqual(document['hub']['305800'], {'include': True, 'slot': 3})
            self.assertEqual(document['hub']['305900'], {'include': True, 'slot': 3})
            self.assertEqual(document['hub']['306200'], {'include': True, 'slot': 5})
            self.assertTrue(document['starters']['509000'])
            document['starters']['14'] = False
            document['hub']['4000']['slot'] = 5
            document['hub']['4003']['slot'] = 4
            document['hub']['4004']['include'] = False
            edits = {'hireEveryone': document}
            receipt = app.api_save(edits, expect=loaded['fingerprints'])
            self.assertTrue(receipt['ok'], receipt)
            self.assertEqual(hire.load(config), document)
            self.assertFalse(app.api_hire_export(loaded['fingerprints'])['ok'])
            receipt = app.api_hire_export(app.current_fingerprints(str(config)))
            self.assertTrue(receipt['ok'], receipt)
            prepared = workshop / '_data/data.sql'
            self.assertEqual(prepared.read_bytes(), (project / 'upload_content/_data/data.sql').read_bytes())
            with hire.StaticData(hire.DEFAULT_DB) as official, closing(sqlite3.connect(':memory:')) as selected:
                official.connection.backup(selected)
                selected.executescript(prepared.read_text(encoding='utf-8-sig'))
                self.assert_stealth_contact_repair(selected)
                self.assertEqual(selected.execute("""SELECT GroupId, ConditionType, ActorId, OptionId
                    FROM BlockCondition WHERE GroupId IN ('Pre_HasVanguard','Pre_HasAgentEX')
                    ORDER BY GroupId""").fetchall(),
                    [('Pre_HasAgentEX', 'HasCharacter', 'PTG_JobMem_AgentEX', 1),
                     ('Pre_HasVanguard', 'HasCharacter', 'PTG_JobMem_Vanguard', 1)])
                self.assertEqual(selected.execute("""SELECT ActorId, InterpolateActorId FROM Dialog
                    WHERE GroupId='D_Amnesia_Intro' AND JsonId=7""").fetchall(),
                    [('PTG_JobMem_Stealth', 'CUR_HACK')])
                self.assertEqual(selected.execute("""SELECT JsonId, ActorId FROM Dialog
                    WHERE GroupId='D_SynDebts_Intro' AND JsonId IN (5,6)""").fetchall(),
                    [(5, 'PTG_JobMem_Combat')])
                self.assertEqual(selected.execute("""SELECT Status, ActorId, TagReq1 FROM StoryMatch
                    WHERE GroupId='Match_ForwardOpStart'""").fetchall(),
                    [(1, 'PCT_SynDebts_StarterRaid', 'JobMem_Stealth')])
                deployed = selected.execute("""SELECT GroupId, ActorId, ConditionValue FROM BlockCondition
                    WHERE GroupId IN ('Post_Amnesia_TutorialSkipOrEnd', 'Post_SynDebts_TutorialSkipOrEnd')
                    AND ConditionType = 'CharAltStart' AND ActorId != 'PCT_PGen_EscortVIP'
                    ORDER BY GroupId, ActorId""").fetchall()
                self.assertEqual(deployed,
                    [('Post_Amnesia_TutorialSkipOrEnd', 'PTA_PersonID_StartingGroup_3', 98),
                     ('Post_Amnesia_TutorialSkipOrEnd', 'PTA_PersonID_StartingGroup_5', 99),
                     ('Post_SynDebts_TutorialSkipOrEnd', 'PTA_PersonID_StartingGroup_3', 3),
                     ('Post_SynDebts_TutorialSkipOrEnd', 'PTA_PersonID_StartingGroup_5', 2)])
                pools = selected.execute('SELECT BackstoryId, NewGame FROM Backstory WHERE BackstoryId IN (?,?,?) ORDER BY BackstoryId',
                                         (hire.BASE, hire.BASE + 1, hire.BASE + 2)).fetchall()
                self.assertEqual(pools, [(hire.BASE, 5), (hire.BASE + 1, 4)])
                nodes = selected.execute("""SELECT StoryNodeId FROM StoryNode
                    WHERE StoryNodeId LIKE 'SN_Finish_%_HireEveryone' AND StoryNodeType='Root'""").fetchall()
                self.assertEqual({row[0] for row in nodes}, {hire.hire_backstories.node_id(bid)
                                 for bid in hire.HUB if bid != 4004})
                self.assertEqual(selected.execute("""SELECT c.ActorId, c.ConditionKey
                    FROM Backstory s JOIN Block b ON b.GroupId=s.BlockGroup
                    JOIN BlockCondition c ON c.GroupId=b.PostConditionGroup
                    WHERE s.CharStoryId='PCP_DronePilot_Racer' AND s.NewGame=3
                    AND c.ConditionType='Tag'""").fetchall(),
                    [('PCP_DronePilot_Racer', 'ADD_JobMem_Stealth')])
                self.assertEqual(selected.execute("""SELECT r.PreState1, c.ConditionType, c.ActorId,
                    c.ConditionKey, c.OptionId, p.ConditionType, p.ActorId, p.ConditionKey
                    FROM Block r JOIN BlockCondition c ON c.GroupId=r.PreConditionGroup
                    JOIN BlockCondition p ON p.GroupId=r.PostConditionGroup
                    WHERE r.EventType='ReloadGroup' AND r.BlockId=? ORDER BY c.JsonId""",
                    (hire.RACER_STEALTH_RELOAD_BLOCK,)).fetchall(),
                    [('HAS_Finish_305800_Queued_HireEveryone', kind, 'PCP_DronePilot_Racer', key, option,
                      'Tag', 'PCP_DronePilot_Racer', 'ADD_JobMem_Stealth')
                     for kind, key, option in [('HasCharacter', '', 1), ('Tag', 'JobMem_Stealth', -1),
                                               ('Tag', 'PersonID_StartingHacker', -1)]])
                actor = 'PCP_DronePilot_Deserter'
                self.assertEqual(selected.execute("""SELECT BackstoryId, NewGame, PetPrebuiltId1, BlockGroup
                    FROM Backstory WHERE CharStoryId=? ORDER BY BackstoryId""", (actor,)).fetchall(),
                    [(305900, 0, 2, ''), (567016, 3, 2, 'B_Start_305900_HireEveryone')])
                self.assertEqual(selected.execute("""SELECT ActorId, ConditionKey FROM BlockCondition
                    WHERE GroupId='Post_Start_305900_HireEveryone' AND ConditionType='Tag'""").fetchall(),
                    [(actor, 'ADD_JobMem_Stealth')])
                self.assertEqual(selected.execute("""SELECT BackstoryId, NewGame, BlockGroup FROM Backstory
                    WHERE CharStoryId='PCP_Breacher_BlackOps' ORDER BY BackstoryId""").fetchall(),
                    [(306200, 0, ''), (567017, 5, 'B_Start_306200_HireEveryone')])
                self.assertEqual(selected.execute("""SELECT PostState3 FROM Block
                    WHERE GroupId='B_Finish_306200_Traits_HireEveryone' ORDER BY BlockId""").fetchall(),
                    [('TRT_Trait_RoomClearer',), ('TRT_Trait_Interrogator',), ('TRT_Trait_Secretive',)])
                self.assertEqual(selected.execute("""SELECT DISTINCT ConditionValue FROM BlockCondition
                    WHERE GroupId LIKE 'Post_Finish_306200_%_HireEveryone' AND ConditionType='AddCharacter'
                    ORDER BY ConditionValue""").fetchall(), [(306201,), (306203,), (306204,), (306205,)])
                self.assertEqual(selected.execute("""SELECT b.GroupId, c.ActorId, c.ConditionType, c.OptionId
                    FROM Block b JOIN BlockCondition c ON c.GroupId=b.PreConditionGroup
                    WHERE b.StoryNode1='ADD_SN_Hub_509000_HireEveryone'""").fetchall(),
                    [('B_UHUB_Recruit_Breachers', 'PTG_PersonID_PC_NG_Nicholas', 'HasCharacter', -1)])
                self.assertEqual(selected.execute("""SELECT c.ConditionValue FROM Block b
                    JOIN BlockCondition c ON c.GroupId=b.PostConditionGroup
                    WHERE b.GroupId='B_Hub_509000_Setup_HireEveryone' AND c.ConditionType='AddCharacter'
                    ORDER BY c.ConditionValue""").fetchall(), [(509001,), (509002,)])
                self.assertCountEqual(selected.execute("""SELECT c.ConditionKey, p.ConditionType, p.ConditionKey,
                    p.ConditionValue, p.ConditionCount, p.OptionId
                    FROM Block b JOIN BlockCondition c ON c.GroupId=b.PreDialogPostCondition
                    JOIN BlockCondition p ON p.GroupId=b.PostConditionGroup
                    WHERE b.GroupId IN ('B_Finish_305900_Choices_HireEveryone', 'B_Finish_305900_Prompts_HireEveryone')
                    AND p.ActorId=?""", (actor,)).fetchall(), [
                        ('ADD_Finish_305900_Choice_305912_HireEveryone', 'Tag',
                         'ADD_Tag_StolenShadowSite+Faction_McKellen', 0, 0, 0),
                        ('ADD_Finish_305900_Choice_305913_HireEveryone', 'Item', '', 305920, 1, 8),
                        ('ADD_Finish_305900_Choice_305913_HireEveryone', 'Tag',
                         'ADD_Tag_DeactivatedDeltaWare+Faction_McKellen', 0, 0, 0),
                    ] * 2)
                racer_replies = selected.execute("""SELECT b.PreDialogPostCondition, p.ActorId, p.OptionId
                    FROM Block b JOIN BlockCondition p ON p.GroupId=b.PreConditionGroup
                    JOIN BlockCondition c ON c.GroupId=b.PreDialogPostCondition
                    WHERE b.GroupId='B_Finish_305800_Choices_HireEveryone' AND p.ConditionType='Tag'
                        AND c.ConditionType='ContactMeta' AND c.ActorId=p.ActorId AND c.OptionId=2
                    ORDER BY p.OptionId""").fetchall()
                identity = 'NTG_PersonID_Recruit_DronePilot_Racer_Fabber'
                self.assertEqual([(actor, option) for _, actor, option in racer_replies], [(identity, -1), (identity, 1)])
                for group, _, presence in racer_replies:
                    operations = selected.execute("""SELECT ConditionType, ConditionValue FROM BlockCondition
                        WHERE GroupId=? AND ConditionType IN ('AddCharacter', 'ContactMeta') ORDER BY JsonId""",
                        (group,)).fetchall()
                    self.assertEqual(operations, ([('AddCharacter', 305801)] if presence == -1 else [])
                                     + [('ContactMeta', 0)])
                self.assertEqual(selected.execute("SELECT BlockId FROM Block WHERE StoryNode1='ADD_SN_Hacker_LeftForDead'").fetchall(), [(91006,)])
                agent_node = 'SN_Finish_4012_HireEveryone'
                retry_node = 'SN_Finish_4012_Retry_HireEveryone'
                launch = 'B_Finish_4012_Launch_HireEveryone'
                self.assertEqual(selected.execute("""SELECT StoryNodeType, ExpirationTurns, ExpirationBlock,
                    ExpirationStoryNode, PauseMode FROM StoryNode WHERE StoryNodeId=?""", (agent_node,)).fetchone(),
                    ('Root', 4, launch, retry_node, 0))
                self.assertEqual(selected.execute("""SELECT StoryNodeId, ChoiceMeta, EventType, EventId FROM Block
                    WHERE StoryNodeId IN (?,?) ORDER BY ChoiceMeta DESC""", (agent_node, retry_node)).fetchall(),
                    [(agent_node, 5, 'Group', launch), (retry_node, 4, 'Group', launch)])
                reply = selected.execute("""SELECT BlockId, EventType, EventId, Dialog, StoryNode1, StoryNode2, PostConditionGroup
                    FROM Block WHERE GroupId = ? AND PreDialogPostCondition IN
                    (SELECT GroupId FROM BlockCondition WHERE ConditionKey = ?)""",
                    ('B_Finish_4012_Choices_HireEveryone', 'ADD_Finish_4012_Choice_91258_HireEveryone')).fetchall()
                self.assertEqual(len(reply), 1)
                block, kind, target, dialog, removal, retry_removal, effects = reply[0]
                self.assertEqual((kind, target, removal, retry_removal),
                                 ('Event', '', 'DEL_' + agent_node, 'DEL_' + retry_node))
                self.assertTrue(dialog)
                self.assertTrue(567000 <= block <= 567999)
                self.assertEqual(selected.execute('SELECT ConditionValue FROM BlockCondition WHERE GroupId=? AND ConditionType=?',
                                                  (effects, 'Item')).fetchone(), (3606,))
                locale = json.loads((workshop / '_data/en-US.json').read_bytes())
                self.assertTrue(locale[f'BlockDesc.{block}_Female'])
                fabber = 'NCP_Finish_4003_Contact_2009_HireEveryone'
                fabber_setup = selected.execute("""SELECT b.GroupId, b.BlockId, b.PreConditionGroup, c.ActorId
                    FROM Block b JOIN BlockCondition c ON c.GroupId=b.PostConditionGroup
                    WHERE c.ConditionType='AddCharacter' AND c.ConditionValue=2009
                    AND b.GroupId IN ('B_Finish_4003_Setup_HireEveryone','B_Finish_4003_Launch_HireEveryone')
                    ORDER BY b.BlockId""").fetchall()
                self.assertEqual([row[0] for row in fabber_setup],
                                 ['B_Finish_4003_Setup_HireEveryone', 'B_Finish_4003_Launch_HireEveryone'])
                for _, _, guard, actor in fabber_setup:
                    self.assertEqual(actor, fabber)
                    self.assertIn((fabber, 'Tag_Gambler', -1), selected.execute("""
                        SELECT ActorId, ConditionKey, OptionId FROM BlockCondition
                        WHERE GroupId=? AND ConditionType='Tag'""", (guard,)).fetchall())
                self.assertEqual(selected.execute("""SELECT EventId FROM Block
                    WHERE GroupId='B_Finish_4003_Launch_HireEveryone' ORDER BY BlockId DESC LIMIT 1""").fetchone(),
                    ('B_Finish_4003_Prompts_HireEveryone',))
                self.assertEqual(selected.execute("""SELECT b.InterpolateActorId,c.ActorId,c.ConditionValue
                    FROM Block b JOIN BlockCondition c ON c.GroupId=b.PostConditionGroup
                    WHERE b.GroupId='B_Finish_4003_Choices_HireEveryone' AND c.ConditionType='CharacterStatus'""").fetchall(),
                    [(fabber, fabber, 1)])
                for bid, tag in ((4012, 'PersonID_Recruit_Agent_Escaped_Son'), (4016, 'PersonID_NCP_Judge')):
                    guards = selected.execute("""SELECT b.GroupId, p.ConditionType, p.OptionId, p.ConditionKey
                        FROM Block b JOIN BlockCondition p ON p.GroupId=b.PreConditionGroup
                        JOIN BlockCondition c ON c.GroupId=b.PostConditionGroup AND c.ConditionType='AddCharacter'
                        WHERE p.ActorId=? AND b.GroupId IN (?,?) ORDER BY b.BlockId""",
                        ('NTG_' + tag, f'B_Finish_{bid}_Setup_HireEveryone', f'B_Finish_{bid}_Launch_HireEveryone')).fetchall()
                    self.assertEqual(guards, [(f'B_Finish_{bid}_{stage}_HireEveryone', 'Tag', -1, tag)
                                              for stage in ('Setup', 'Launch')])
                self.assertEqual(selected.execute("""SELECT p.ConditionType,p.ActorId,p.ConditionKey,p.OptionId
                    FROM Block b JOIN BlockCondition p ON p.GroupId=b.PreConditionGroup
                    JOIN BlockCondition c ON c.GroupId=b.PostConditionGroup AND c.ConditionType='AddCharacter'
                    WHERE b.GroupId='B_Hub_19_Setup_HireEveryone' AND c.ConditionValue=5010""").fetchone(),
                    ('Tag', 'NTG_PersonID_NPC_Wendigo', 'PersonID_NPC_Wendigo', -1))
                self.assertEqual(selected.execute("""SELECT p.ConditionType,p.ActorId,p.ConditionKey,p.OptionId
                    FROM Block b JOIN BlockCondition p ON p.GroupId=b.PreConditionGroup
                    JOIN BlockCondition c ON c.GroupId=b.PostConditionGroup AND c.ConditionType='AddCharacter'
                    WHERE b.GroupId='B_Hub_35_LinkedSetup_HireEveryone' AND c.ConditionValue=5022""").fetchone(),
                    ('Tag', 'NTG_PersonID_NPC_Brandt', 'PersonID_NPC_Brandt', -1))
                self.assertEqual(selected.execute("""SELECT EventId FROM Block WHERE GroupId='B_Hub_35_Setup_HireEveryone'
                    AND EventType='Group'""").fetchone(), ('B_Hub_35_LinkedSetup_HireEveryone',))
                minimum = set(selected.execute("""
                    SELECT ContactBackstoryId,ContactStoryId FROM ContactBackstory WHERE NewGame=1 AND Status=1
                """))
                self.assertEqual(minimum, {(8, 'NCP_Origami'), (9, 'NCP_Ashe')})
                knight_choices = selected.execute('SELECT ContactLink1, ContactLink2 FROM Backstory WHERE NewGame=1').fetchall()
                face_choices = selected.execute('SELECT ContactLink1, ContactLink2 FROM Backstory WHERE NewGame=2').fetchall()
                self.assertEqual((len(knight_choices), len(face_choices)), (4, 3))
                for bid, fallback_id in {4005: 8, 4006: 9, 4008: 9, 4009: 8, 4012: 9, 305100: 9}.items():
                    actor, = [actor for cid, actor in minimum if cid == fallback_id]
                    fallback = selected.execute("""SELECT b.PreConditionGroup,c.ActorId,c.ConditionKey FROM Block b
                        JOIN BlockCondition c ON c.GroupId=b.PostConditionGroup
                        WHERE b.GroupId LIKE ? AND c.ConditionType='Tag'""",
                        (f'B_Finish_{bid}_Fallback_%_HireEveryone',)).fetchall()
                    self.assertEqual(len(fallback), 1)
                    guard, target, tag = fallback[0]
                    self.assertEqual(target, actor)
                    self.assertEqual(selected.execute("""SELECT ActorId,ConditionKey,OptionId FROM BlockCondition
                        WHERE GroupId=? AND ConditionType='Tag'""", (guard,)).fetchone(),
                        ('NTG_' + tag.removeprefix('ADD_'), tag.removeprefix('ADD_'), -1))
                    self.assertTrue(selected.execute("""SELECT 1 FROM Block
                        WHERE GroupId=? AND EventType='Group' AND EventId LIKE ?""",
                        (f'B_Finish_{bid}_Launch_HireEveryone', f'B_Finish_{bid}_Resolve_%_HireEveryone')).fetchone())
                for original, contact, name in ((91276, 2011, 'Raven'), (91277, 2012, 'Kelsen'), (91278, 2013, 'Ryka')):
                    variants = selected.execute("""SELECT BlockId, Dialog, PreDialogPostCondition, PostConditionGroup
                        FROM Block WHERE GroupId='B_Finish_4013_Choices_HireEveryone'
                        AND PreDialogPostCondition IN (SELECT GroupId FROM BlockCondition WHERE ConditionKey=?)""",
                        (f'ADD_Finish_4013_Choice_{original}_HireEveryone',)).fetchall()
                    self.assertEqual(len(variants), 2)
                    for option, speech, before, after in variants:
                        self.assertTrue(any(name in value for key, value in locale.items()
                                            if key.startswith(f'Dialog.{speech}.')))
                        self.assertFalse(any(name in value for key, value in locale.items()
                                             if key == f'BlockDesc.{option}' or key.startswith(f'BlockDesc.{option}_')))
                        self.assertIsNone(selected.execute("""SELECT 1 FROM BlockCondition WHERE GroupId=?
                            AND ConditionType='AddCharacter'""", (after,)).fetchone())
                    self.assertEqual(selected.execute("""SELECT backstory.ContactBackstoryId
                        FROM BlockCondition c JOIN ContactBackstory backstory ON
                        (c.ConditionValue = -1 AND backstory.BackstoryGroup = c.ConditionValue2)
                        OR backstory.ContactBackstoryId = c.ConditionValue
                        WHERE c.GroupId IN (?,?) AND c.ConditionType='AddCharacter'""",
                        (variants[0][2], variants[1][2])).fetchall(), [(contact,)])
                all_dialogue = [line for key, line in locale.items() if key.startswith(('Dialog.', 'BlockDesc.'))]
                self.assertTrue(any("when you're hacking" in line for line in all_dialogue))
                self.assertTrue(any('spinal cord' in line for line in all_dialogue))
                self.assertFalse(any('�' in line or '<style=DIalog' in line for line in all_dialogue))
                for bid in hire.HUB:
                    if bid == 4004:
                        continue
                    intro = selected.execute("""SELECT BlockId,ActorId,Dialog FROM Block
                        WHERE GroupId=? AND EventType='Choice' AND EventId=?""",
                        (f'B_Finish_{bid}_Prompts_HireEveryone', f'B_Finish_{bid}_Traits_HireEveryone')).fetchone()
                    self.assertEqual(intro[1], '')
                    self.assertNotIn(f'BlockDesc.{intro[0]}', locale)
                    start = 'I flew overwatch' if bid == 305900 else 'Before we go any further'
                    self.assertTrue(locale[f'Dialog.{intro[2]}.567000'].startswith(start))
                    followup, = selected.execute('SELECT Dialog FROM Block WHERE GroupId=?',
                                                 (f'B_Finish_{bid}_Followup_HireEveryone',)).fetchone()
                    lines = [line for key, line in locale.items() if key.startswith(f'Dialog.{followup}.')]
                    quips = {row[0] for row in selected.execute('SELECT QuipType FROM Dialog WHERE GroupId=?', (followup,))}
                    self.assertTrue(lines)
                    self.assertTrue(quips.isdisjoint({'Recruit_Global_FaceThink', 'Recruit_Global_DefineTrust'}))
                    self.assertTrue(any(line.startswith("Further define this merc's Backstory") for line in lines)
                                    or 'Recruit_Global_Define2' in quips)
                    self.assertFalse(any(line.startswith('What do you think, {1}?') or 'trust is our baseline' in line
                                         for line in lines))
                    if bid == 305800:
                        self.assertTrue(any("there's more to the story" in line for line in lines))
                        for question in ('We already know you have trouble', 'crooked bookies'):
                            self.assertFalse(any(question in line for line in lines), question)
                        hub_question = """SELECT * FROM Dialog WHERE GroupId='D_Recruit_DronePilot_Racer_PreTag'
                            AND JsonId IN (3, 4) ORDER BY JsonId"""
                        self.assertEqual(selected.execute(hub_question).fetchall(),
                                         official.connection.execute(hub_question).fetchall())
                    if bid == 305900:
                        self.assertIn('What did you take with you when you left?', lines)
                        replies = selected.execute("""SELECT DISTINCT b.Dialog, d.JsonId, d.ActorId
                            FROM Block b JOIN Dialog d ON d.GroupId=b.Dialog
                            WHERE b.GroupId='B_Finish_305900_Choices_HireEveryone' ORDER BY b.Dialog""").fetchall()
                        self.assertEqual(len(replies), 3)
                        for group, row, speaker in replies:
                            self.assertEqual((row, speaker), (567000, 'PCP_DronePilot_Deserter'))
                            self.assertFalse('hire' in locale[f'Dialog.{group}.{row}'].lower())
                    if bid == 4012:
                        self.assertTrue(locale[f'Dialog.{followup}.567001_Female'].startswith("I've got one more question"))
                        self.assertTrue(locale[f'Dialog.{followup}.567002'].startswith("Further define this merc's Backstory"))


UI = r'''
setTimeout(async function () {
  function ck(name, ok) {if (!ok) throw new Error(name);console.log('PASS '+name);}
  SEL='hire-everyone'; render();
  const panel=$('#panel');
  const control=(field,id)=>panel.find(n=>n.getAttribute('data-hire-'+field)===String(id))[0];
  ck('both shipped rosters render', panel.textContent.includes('Shipped Starters')
    && panel.textContent.includes('Shipped Underworld Hub')
    && panel.find(n=>n.getAttribute('data-hire-include')).length===MODEL.hireEveryone.starters.length+MODEL.hireEveryone.hub.length);
  ck('the shipped Hacker defaults to the Hacker/Wireghost group', control('group',4000).value==='4');
  ck('Racer defaults to the Vanguard / Agent EX group', control('group',305800).value==='3'
    && control('include',305800).checked && control('story',305800).textContent==='Finish Backstory');
  ck('Eye in the Sky defaults to the Vanguard / Agent EX group', control('group',305900).value==='3'
    && control('include',305900).checked && control('story',305900).textContent==='Finish Backstory');
  ck('unreviewed Hub candidates are outside scope', control('story',4888).textContent==='Outside mod scope'
    && MODEL.hireEveryone.hub.filter(r=>!r.editable).every(r =>
      control('story',r.id).textContent==='Outside mod scope' && control('include',r.id).disabled));
  const group=control('group',4000);
  group.value='5'; group.fire('change');
  const hub=control('include',4003);
  hub.checked=false;hub.fire('change');
  const starter=control('include',14);
  starter.checked=false;starter.fire('change');
  ck('group selector and both checkboxes enter the save payload', buildEdits().hireEveryone.hub['4000'].slot===5
    && !buildEdits().hireEveryone.hub['4003'].include && !buildEdits().hireEveryone.starters['14']);
  ck('deployment labels follow the draft', control('group',4003).disabled
    && panel.textContent.includes('Deploys in both Origin openers') && panel.textContent.includes('Outside starting roster'));
  ck('export requires saving pending edits', panel.querySelector('#send-hire').disabled);
  acceptModel(MODEL);
  const calls=[];
  api=async function (path, body) {calls.push([path,body]);return {ok:true,next:'Exported.'};};
  await panel.querySelector('#send-hire').listeners.click[0]();
  ck('standalone export sends saved fingerprints', calls.length===2 && calls[1][0]==='/api/hire-export'
    && CKF.deepEqual(calls[1][1].fingerprints, MODEL.fingerprints));
  process.exit(0);
},0);
'''


if __name__ == '__main__':
    if '--ui' in sys.argv:
        settings = serve.load_settings()
        settings['hireEveryoneProjectDir'] = str(hire.UPLOADER)
        app = serve.App(settings, 'test', static_source=hire.DEFAULT_DB)
        model = app.api_model(editor=True)
        model['hireEveryone']['hub'].append({'id': 4888, 'name': 'New Hub Merc', 'backstory': 'New Hub Merc',
            'job': 'Hacker', 'defaultSlot': 4, 'editable': False, 'backstoryIssue': 'No reviewed New Game event'})
        sys.exit(serve.selftest_dom(model, UI))
    unittest.main()
