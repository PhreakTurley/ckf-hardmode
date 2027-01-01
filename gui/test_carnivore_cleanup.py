"""Player Balance must release only the converted VIP at Carnivore cleanup."""
from contextlib import closing
import json
from pathlib import Path
import sqlite3
import sys
import tempfile
from types import SimpleNamespace
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'scripts'))
import player_balance as pb
import static_data


class CarnivoreCleanupTests(unittest.TestCase):
    def test_opt_in_releases_one_role_without_changing_any_shipped_row(self):
        with static_data.StaticData() as source, tempfile.TemporaryDirectory() as directory:
            config = Path(directory)
            for enabled in (None, False, True):
                doc = pb.empty()
                if enabled is not None:
                    doc['carnivoreCleanup'] = enabled
                (config / pb.FILE).write_bytes(pb.encode(doc))
                data, _, _ = pb.augment(b'{}', b'{"parser_source":{}}', config, source.path)
                statements = json.loads(data)['RawSQL']
                if not enabled:
                    self.assertEqual(statements, [])
                    continue
                self.assertEqual(len(statements), 3)
                with closing(sqlite3.connect(':memory:')) as db:
                    source.connection.backup(db)
                    before = db.execute('SELECT * FROM BlockCondition ORDER BY BlockConditionId').fetchall()
                    self.assertEqual([db.execute(sql).rowcount for sql in statements], [1, 4, 1])
                    self.assertEqual([db.execute(sql).rowcount for sql in statements], [0, 0, 0])
                    self.assertEqual(db.total_changes, 6)
                    after = db.execute('SELECT * FROM BlockCondition ORDER BY BlockConditionId').fetchall()
                    self.assertEqual(after[:-5], before)
                    self.assertEqual(after[-5][1:], ('Post_Carnivore_Cleanup', 'TempStoryId',
                        'NCT_Carnivore_VIP', '', 4, 0, 0, 0, 0, -1, 'NCT_Carnivore_VIP', ''))
                    block, = db.execute("SELECT EventType, PreState1, Singleton, PreConditionGroup, "
                                        "PostConditionGroup FROM Block WHERE BlockId=559001").fetchall()
                    self.assertEqual(block[:3], ('ReloadGroup', 'HAS_S_Carnivore_Completed', 1))
                    checks = db.execute("SELECT ActorId, ConditionType, ConditionKey, OptionId, ConditionValue "
                                        "FROM BlockCondition WHERE GroupId=? ORDER BY JsonId", (block[3],)).fetchall()
                    self.assertEqual(checks, [
                        ('NCT_Carnivore_VIP', 'Tag', 'PersonID_NCP_CarnivoreWire', 1, 0),
                        ('NCT_Carnivore_VIP', 'Tag', 'Srv_ProgramsUtility_PL1', 1, 0),
                        ('NCT_Carnivore_VIP', 'ContactServiceGroup', '', 0, 26)])
                    self.assertEqual(after[-1][1:], (block[4], 'TempStoryId',
                        'NCT_Carnivore_VIP', '', 1, 0, 0, 0, 0, -1, 'NCT_Carnivore_VIP', ''))

    def test_refuse_changed_baseline_and_skip_conflicting_mod(self):
        with static_data.StaticData() as source:
            statement, *_ = pb.carnivore_cleanup(source)
            for edit in (
                "UPDATE Block SET PostConditionGroup='AnotherGroup' WHERE BlockId=14021",
                "UPDATE BlockCondition SET ActorId2='OtherVIP' WHERE BlockConditionId=622",
                "UPDATE BlockCondition SET JsonId=4 WHERE BlockConditionId=599",
                "UPDATE BlockCondition SET ActorId='NCT_Carnivore_VIP' WHERE BlockConditionId=599",
            ):
                with self.subTest(edit=edit), closing(sqlite3.connect(':memory:')) as db:
                    source.connection.backup(db)
                    db.execute(edit)
                    with self.assertRaisesRegex(ValueError, 'Carnivore'):
                        pb.carnivore_cleanup(SimpleNamespace(connection=db))
                    self.assertEqual(db.execute(statement).rowcount, 0)

    def test_reload_refuses_collisions_and_incomplete_guards(self):
        with static_data.StaticData() as source:
            _, conditions, repair = pb.carnivore_cleanup(source)
            for edit in (
                "UPDATE Block SET PostState1='' WHERE BlockId=14021",
                "UPDATE ContactBackstory SET TagID='Other' WHERE ContactBackstoryId=1001",
                "UPDATE ContactService SET ServiceGroupId=27 WHERE ServiceTypeId=4007",
                "INSERT INTO Block (BlockId, GroupId) VALUES (559001, 'OtherMod')",
                "INSERT INTO BlockCondition (GroupId) VALUES ('Pre_CarnivoreRelease_PlayerPower')",
            ):
                with self.subTest(edit=edit), closing(sqlite3.connect(':memory:')) as db:
                    source.connection.backup(db)
                    db.execute(edit)
                    with self.assertRaisesRegex(ValueError, 'Carnivore'):
                        pb.carnivore_cleanup(SimpleNamespace(connection=db))
                    self.assertEqual(db.execute(conditions).rowcount, 0)
                    self.assertEqual(db.execute(repair).rowcount, 0)
            with closing(sqlite3.connect(':memory:')) as db:
                source.connection.backup(db)
                self.assertEqual(db.execute(repair).rowcount, 0)
                self.assertEqual(db.execute(conditions).rowcount, 4)
                db.execute("UPDATE BlockCondition SET OptionId=0 "
                           "WHERE GroupId='Pre_CarnivoreRelease_PlayerPower' AND JsonId=1")
                self.assertEqual(db.execute(repair).rowcount, 0)


if __name__ == '__main__':
    unittest.main()
