"""Roster SQL round trips against the shipped member-reader predicate."""
from collections import Counter
import json
from pathlib import Path
import sqlite3
from tempfile import TemporaryDirectory
import unittest

from serve import App, enemy_rosters, roster_export

MEMBER_FIELDS = enemy_rosters.MEMBER_FIELDS
ID = roster_export.ID

# Shipped global-metadata.dat, MonsterGroupMember group reader.
READER = (
    'SELECT * FROM MonsterGroupMember WHERE MonsterGroupId = ? '
    'AND (MinPowerLevel = 0 OR MinPowerLevel <= ?) AND (MaxPowerLevel = 0 OR MaxPowerLevel > ?) '
    'AND (MinSecLevel = 0 OR MinSecLevel <= ?) AND (MaxSecLevel = 0 OR MaxSecLevel > ?) '
    'AND (Faction = 0 OR Faction = ?);'
)


def member(identity, lower, upper, weight, *, pg=1, faction=0, security=0, slot=1, exclusive=0):
    return dict(zip(MEMBER_FIELDS, (identity, 100, pg, slot, faction, lower, upper, security,
                                     0, exclusive, weight), strict=True))


def model(shipped, prepared):
    sets = [{'rows': rows} for rows in (shipped, prepared)]
    return {'pools': [{'users': [{'groups': [sets[0]], 'preparedGroups': [sets[1]]}]}],
            'provenance': {'databaseSha256': 'test-database'}}


class EnemyRosterTests(unittest.TestCase):
    def setUp(self):
        self.shipped = [
            member(30, 0, 5, 10), member(31, 4, 0, 4), member(32, 4, 0, 2, pg=2),
            member(33, 4, 0, 1, faction=5, security=4, slot=2, exclusive=1),
        ]
        self.db = sqlite3.connect(':memory:')
        self.addCleanup(self.db.close)
        self.db.row_factory = sqlite3.Row
        columns = ','.join(c + (' INTEGER PRIMARY KEY' if c == ID else ' INTEGER') for c in MEMBER_FIELDS)
        self.db.execute(f'CREATE TABLE MonsterGroupMember ({columns})')
        self.db.executemany('INSERT INTO MonsterGroupMember VALUES ('+','.join('?' for _ in MEMBER_FIELDS)+')',
                            [tuple(row.values()) for row in self.shipped])

    def distribution(self, pl, sec=0, faction=5):
        result = Counter()
        for row in self.db.execute(READER, (100, pl, pl, sec, sec, faction)):
            result[roster_export.lane_key(row)] += row['WeightedRoll']
        return result

    def test_official_overlap_ends_at_the_exclusive_max(self):
        key = roster_export.lane_key(self.shipped[0])
        self.assertEqual([self.distribution(pl)[key] for pl in (3, 4, 5)], [10, 14, 4])

    def test_compact_spans_round_trip_and_replay(self):
        original = self.shipped
        baseline = [member(30, 0, 1, 10), member(31, 21, 0, 4),
                    member(2000000, 1, 21, 5), *original[2:]]
        data = model(original, baseline)
        key = roster_export.lane_key(original[0])
        gated = roster_export.lane_key(original[3])
        edits = {key: {'4': 2, '6': 0, '7': 5}, gated: {'5': 3}}
        sql = roster_export.compile_sql(data, original, baseline, edits)['sql']
        for _ in range(2):
            self.db.executescript(sql)
            self.assertEqual([self.distribution(pl)[key] for pl in (-1, 0, 1, 3, 4, 5, 6, 7, 20, 21)],
                             [10, 10, 5, 5, 2, 2, 0, 5, 5, 4])
            self.assertEqual(self.distribution(5, sec=3)[gated], 0)
            self.assertEqual(self.distribution(5, sec=4, faction=6)[gated], 0)
            self.assertEqual(self.distribution(5, sec=4)[gated], 3)
            rows = self.db.execute('SELECT MinPowerLevel,MaxPowerLevel,WeightedRoll FROM MonsterGroupMember '
                                   'WHERE MonsterType=1 AND Slot=1 ORDER BY MinPowerLevel')
            self.assertEqual([tuple(row) for row in rows],
                             [(0, 1, 10), (1, 4, 5), (4, 6, 2), (7, 21, 5), (21, 0, 4)])

    def test_inheritance_keeps_leading_baselines_and_explicit_anchors(self):
        data = model(self.shipped, self.shipped)
        key = roster_export.lane_key(self.shipped[0])
        other = roster_export.lane_key(self.shipped[2])
        # PL3 and PL10 match their own starting weights. Both must still be saved.
        edits = {key: {'10': 4, '6': 0, '3': 10}}
        self.assertEqual(roster_export.normalize_draft(data, edits), edits)
        sql = roster_export.compile_sql(data, self.shipped, self.shipped, edits)['sql']
        self.db.executescript(sql)
        levels = (0, 1, 2, 3, 4, 5, 6, 7, 9, 10, 20, 21)
        self.assertEqual([self.distribution(pl)[key] for pl in levels],
                         [10, 10, 10, 10, 10, 10, 0, 0, 0, 4, 4, 4])
        self.assertEqual([self.distribution(pl)[other] for pl in (3, 4, 20)], [0, 2, 2])

    def test_unchanged_draft_exports_no_sql_against_official(self):
        data = model(self.shipped, self.shipped)
        edits = {roster_export.lane_key(self.shipped[0]): {'4': 14, '5': 4}}
        self.assertEqual(roster_export.compile_sql(data, self.shipped, self.shipped, edits)['statements'], 0)

    def test_missing_prepared_lane_can_be_restored(self):
        baseline = self.shipped[:2] + self.shipped[3:]
        key = roster_export.lane_key(self.shipped[2])
        sql = roster_export.compile_sql(model(self.shipped, baseline), self.shipped, baseline, {key: {'20': 8}})['sql']
        self.db.executescript(sql)
        self.assertEqual([self.distribution(pl)[key] for pl in (19, 20, 21)], [0, 8, 0])

    def test_clearing_prepared_overrides_inherits_then_falls_back_to_official(self):
        baseline = [member(30, 0, 5, 10), member(561000, 5, 7, 7),
                    member(561001, 7, 8, 17), member(31, 8, 0, 4), *self.shipped[2:]]
        data = model(self.shipped, baseline)
        key = roster_export.lane_key(self.shipped[0])
        anchors = {'4': 10, '5': 7, '7': 17, '8': 4}
        self.assertEqual(roster_export.prepared_overrides(data), {key: anchors})
        for edits, expected in [
            ({}, [10, 10, 7, 7, 17, 4, 4]),
            ({key: {'7': None}}, [10, 10, 7, 7, 7, 4, 4]),
            ({key: dict.fromkeys(anchors)}, [10, 14, 4, 4, 4, 4, 4]),
        ]:
            with self.subTest(edits=edits):
                self.db.execute('SAVEPOINT clear_prepared')
                sql = roster_export.compile_sql(data, self.shipped, baseline, edits)['sql']
                for statement in sql.splitlines()[2:]:
                    self.db.execute(statement)
                self.assertEqual([self.distribution(pl)[key] for pl in (3, 4, 5, 6, 7, 8, 21)], expected)
                self.db.execute('ROLLBACK TO clear_prepared')
                self.db.execute('RELEASE clear_prepared')

    def test_format_one_draft_keeps_its_weight_through_later_prepared_changes(self):
        key = roster_export.lane_key(self.shipped[0])
        prepared = {key: {'3': 12, '5': 7, '7': 17, '8': 4}}
        edits = {key: {'5': 2, '8': 3}}
        self.assertEqual(roster_export.upgrade_draft(edits, prepared),
                         {key: {'5': 2, '7': None, '8': 3}})

    def test_repeated_draft_saves_keep_an_exact_revision_and_refuse_a_stale_one(self):
        data = model(self.shipped, self.shipped)
        data.update(basis=['test-database', None], editor=True)
        key = roster_export.lane_key(self.shipped[0])
        app = App({}, 'test', static_source=False)
        with TemporaryDirectory() as folder:
            target = Path(folder) / 'ckf.enemy-rosters.json'
            app.roster_context = lambda: (data, self.shipped, self.shipped, target, {})
            payload = dict(basis=data['basis'], draftTarget=str(target), draftRevision=None,
                           edits={key: {'7': 42}})
            first = app.roster_action('save', payload)['draftRevision']
            self.assertIsInstance(first, str)
            page = app.roster_page().decode('utf-8')
            rendered, _ = json.JSONDecoder().raw_decode(page.split('const DATA = ', 1)[1])
            self.assertEqual(rendered['draftRevision'], first)
            payload.update(draftRevision=first, edits={})
            second = app.roster_action('save', payload)['draftRevision']
            self.assertNotEqual(second, first)
            with self.assertRaisesRegex(ValueError, 'draft changed on disk'):
                app.roster_action('save', payload)
            self.assertEqual(json.loads(target.read_bytes())['edits'], {})

    def test_invalid_keys_and_values_are_refused(self):
        data = model(self.shipped, self.shipped)
        key = roster_export.lane_key(self.shipped[0])
        for edits in ({'unexpected': {'4': 5}}, {key: {'21': 5}}, {key: {'4': True}}, {key: {'4': -1}}):
            with self.subTest(edits=edits), self.assertRaises(ValueError):
                roster_export.normalize_draft(data, edits)


if __name__ == '__main__':
    unittest.main()
