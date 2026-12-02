"""Official and prepared faction rosters for the Editor and reference page."""
from __future__ import annotations

from collections import defaultdict
import hashlib
import json
from pathlib import Path
import sqlite3
import sys
from contextlib import closing

from static_data import StaticData, integer_text

ROOT = Path(__file__).resolve().parents[1]
PREPARED_SQL = ROOT / 'ckf-enemy-scaling' / 'prepared' / '_data' / 'data.sql'
MEMBER_FIELDS = ['MonsterGroupMemberId', 'MonsterGroupId', 'MonsterType', 'Slot',
                 'Faction', 'MinPowerLevel', 'MaxPowerLevel', 'MinSecLevel',
                 'MaxSecLevel', 'Exclusive', 'WeightedRoll']
# CoreRPG_v1.dll metadata, enum MonsterGroupType (read October 25, 2026).
KINDS = {1: 'Patrol', 2: 'Close assault', 3: 'Long range', 5: 'Drones',
         7: 'Turrets', 8: 'Drone patrol', 9: 'Drone support', 10: 'Drone combat',
         11: 'Command', 12: 'VIP squad', 14: 'Armored VIP squad',
         15: 'Reinforcements'}
META = [('Gangs + FSC', [1000, 12000]), ('Syndicate', [1500]),
        ('Corps', [100, 40000, 43000, 45000, 47000, 48100, 90000]),
        ('Arrowhead + BraveStar', [2000, 25100])]
TANK_POWER_GROUPS = {1100, 1140, 26000, 27130}
SHORT = {1: 'Matsumoto Global', 2: 'UltraTek', 3: 'Jupiter Group',
         4: 'Warner-Braun Global', 5: 'Rook Technologies',
         6: 'McKellen Heavy Industries', 7: 'BraveStar',
         12: 'Free Streets Compact', 16: 'KEMCO Salvage', 20: 'Arrowhead Security'}


LEVELS = range(1, 21)


def pl_eligible(row, pl):
    return (row['MinPowerLevel'] == 0 or row['MinPowerLevel'] <= pl) and (
        row['MaxPowerLevel'] == 0 or pl < row['MaxPowerLevel'])


def integer_rows(db, model, columns):
    _, rows = db.read(model, required=columns)
    return [{k: (int(v) if k in columns else v) for k, v in row.items()}
            for row in rows]


def prepared_members(db, database_hash, prepared_sql):
    """Read the prepared SQL result only when its receipt matches this database."""
    receipt_path = prepared_sql.parents[2] / 'review' / 'build.json'
    try:
        receipt = json.loads(receipt_path.read_text(encoding='utf-8'))
        raw_sql = prepared_sql.read_bytes()
    except FileNotFoundError:
        return [], None, 'Prepared enemy-scaling SQL or its build receipt is missing.'
    except (UnicodeError, json.JSONDecodeError):
        return [], None, 'Prepared enemy-scaling build receipt could not be read.'
    if not isinstance(receipt, dict) or receipt.get('official_database_sha256') != database_hash:
        return [], None, 'Prepared enemy-scaling SQL was built for a different database.'
    sql_hash = hashlib.sha256(raw_sql).hexdigest()
    if receipt.get('sql_sha256') != sql_hash:
        return [], None, 'Prepared enemy-scaling SQL differs from its build receipt.'
    with closing(sqlite3.connect(':memory:')) as comparison:
        db.connection.backup(comparison)
        comparison.executescript(raw_sql.decode('utf-8-sig'))
        comparison.row_factory = sqlite3.Row
        rows = [{key: int(integer_text(row[key], 'MonsterGroupMember.' + key))
                 for key in MEMBER_FIELDS}
                for row in comparison.execute('SELECT ' + ','.join(MEMBER_FIELDS) +
                                              ' FROM MonsterGroupMember ORDER BY MonsterGroupMemberId')]
    if prepared_sql.read_bytes() != raw_sql:
        raise RuntimeError('Prepared SQL changed during the roster read; retry')
    return rows, sql_hash, None


def shipped_column_limit(faction):
    """Include every PL with a distribution change in any displayed slot or security band."""
    last = 8
    for group in faction['groups']:
        rows = group['rows']
        security = sorted({0} | {r['MinSecLevel'] for r in rows} |
                          {r['MaxSecLevel'] for r in rows if r['MaxSecLevel']})
        for sec in security:
            for slot in sorted({r['Slot'] for r in rows}):
                def distribution(pl):
                    result = defaultdict(int)
                    for row in rows:
                        if (row['Slot'] == slot and row['MinSecLevel'] <= sec
                                and (not row['MaxSecLevel'] or row['MaxSecLevel'] > sec)
                                and pl_eligible(row, pl)):
                            result[row['MonsterType'], row['Exclusive']] += row['WeightedRoll']
                    return dict(result)
                previous = distribution(8)
                for pl in range(9, 21):
                    current = distribution(pl)
                    if current != previous:
                        last = max(last, pl)
                    previous = current
    return last


def build_data(source=None, prepared_sql=PREPARED_SQL, editor=False):
    with StaticData(source) as db:
        database_hash = hashlib.sha256(db.path.read_bytes()).hexdigest()
        factions = integer_rows(db, 'FactionModel',
                                ['FactionId', 'FactionClass', 'ProcGenSelect'])
        groups = integer_rows(db, 'MonsterGroupModel',
                              ['MonsterGroupId', 'MonsterGroupTypeId', 'FactionId',
                               'FactionClass', 'Starting', 'Randomize'])
        members = integer_rows(db, 'MonsterGroupMemberModel', MEMBER_FIELDS)
        new_members, sql_hash, comparison_notice = prepared_members(db, database_hash, prepared_sql)
        types = integer_rows(db, 'MonsterTypeModel',
                             ['MonsterTypeId', 'PowerGroupId', 'PowerLevel', 'HitPoints',
                              'ArmorTypeId', 'WeaponTypeId', 'EntityType'])
        armors = integer_rows(db, 'ArmorModel',
                              ['ArmorId', 'MaxArmorPoints', 'BallisticArmor',
                               'PhysicalArmor', 'BallisticArmorDegraded',
                               'PhysicalArmorDegraded'])
        armor_by_id = {r['ArmorId']: r for r in armors}
        weapons = integer_rows(db, 'WeaponModel', ['WeaponId', 'WeaponClass'])
        weapon_by_id = {r['WeaponId']: r for r in weapons}
        by_pg = defaultdict(list)
        for t in types:
            by_pg[t['PowerGroupId']].append(t)
        member_by_group = defaultdict(list)
        for m in members:
            member_by_group[m['MonsterGroupId']].append(m)
        new_by_group = defaultdict(list)
        for m in new_members:
            new_by_group[m['MonsterGroupId']].append(m)
        def displayed_members(rows, faction_id):
            return [m for m in rows
                    if m['Faction'] in (0, faction_id) and m['WeightedRoll'] > 0
                    and any(pl_eligible(m, pl) for pl in LEVELS)
                    and m['MonsterType'] in by_pg]

        active = [f for f in factions if f['ProcGenSelect'] == 1]
        by_patrol = defaultdict(list)
        for f in active:
            selected = []
            for kind in KINDS:
                own = [g for g in groups if g['MonsterGroupTypeId'] == kind
                       and g['FactionId'] == f['FactionId']]
                shared = [g for g in groups if g['MonsterGroupTypeId'] == kind
                          and g['FactionId'] == 0
                          and g['FactionClass'] == f['FactionClass']]
                for g in own or shared:
                    rows = displayed_members(member_by_group[g['MonsterGroupId']], f['FactionId'])
                    if rows:
                        selected.append(dict(id=g['MonsterGroupId'], kind=kind,
                                             name=KINDS[kind], starting=g['Starting'],
                                             randomize=g['Randomize'], rows=rows))
            patrol = [g for g in selected if g['kind'] == 1]
            if len(patrol) != 1:
                raise ValueError(f"Faction {f['FactionId']}: expected one patrol pool")
            faction = dict(id=f['FactionId'], name=f['FactionName'], groups=selected)
            by_patrol[patrol[0]['id']].append(faction)
            if not sql_hash and not editor:
                continue
            prepared_groups = []
            for group in selected:
                prepared = dict(group)
                if sql_hash:
                    prepared['rows'] = displayed_members(new_by_group[group['id']], f['FactionId'])
                prepared_groups.append(prepared)
            new_patrol = next(g for g in prepared_groups if g['kind'] == 1)
            new_patrol['completePL'] = max((min(max(1, r['MinPowerLevel']) for r in new_patrol['rows'] if r['MonsterType'] == pg)
                                            for pg in {r['MonsterType'] for r in new_patrol['rows']}), default=1)
            faction.update(newPatrol=new_patrol, preparedGroups=prepared_groups if editor else
                           [g for g in prepared_groups if g['kind'] in (12, 14, 15)])

        shown_factions = [f for users in by_patrol.values() for f in users]
        compared_factions = shown_factions if sql_hash or editor else []
        units = {}
        used = {m['MonsterType'] for f in shown_factions for g in f['groups'] for m in g['rows']}
        used.update(m['MonsterType'] for f in compared_factions
                    for g in [f['newPatrol'], *f['preparedGroups']] for m in g['rows'])
        for pg in sorted(used):
            matching = [t for t in by_pg[pg] if t['PowerLevel'] == 5]
            if len(matching) != 1:
                raise ValueError(f'PowerGroup {pg}: no unique official PL 5 row')
            t = matching[0]
            a = armor_by_id[t['ArmorTypeId']]
            w = weapon_by_id[t['WeaponTypeId']]
            shredded = a['MaxArmorPoints'] == 0
            suffix = 'Degraded' if shredded else ''
            ballistic = a['BallisticArmor' + suffix]
            kinetic = a['PhysicalArmor' + suffix]
            units[pg] = dict(pg=pg, name=t['MonsterName'], hp=t['HitPoints'],
                             armor=(ballistic + kinetic) / 2,
                             shredded=shredded, typeId=t['MonsterTypeId'],
                             armorId=a['ArmorId'], ballistic=ballistic, kinetic=kinetic,
                             protectionPoints=a['MaxArmorPoints'], entity=t['EntityType'],
                             weaponId=w['WeaponId'], weaponClass=w['WeaponClass'],
                             weaponClassName=w['WeaponClassName'])
        shipped_last_pl = max(shipped_column_limit(f) for f in shown_factions)
        for faction in compared_factions:
            patrol = next(g for g in faction['groups'] if g['kind'] == 1)
            initial = defaultdict(int)
            for row in patrol['rows']:
                if pl_eligible(row, 1):
                    initial[row['MonsterType']] += row['WeightedRoll']
            basic = [pg for pg, weight in initial.items() if weight == max(initial.values())]
            if len(basic) != 1:
                raise ValueError(f"Faction {faction['id']}: ambiguous basic unit")
            faction['basicPG'] = basic[0]
            candidates = {row['MonsterType'] for group in faction['groups'] + [faction['newPatrol']] + faction['preparedGroups']
                          for row in group['rows']}
            faction['categories'] = {
                pg: ('basic' if pg == basic[0] else
                     'tank' if pg in TANK_POWER_GROUPS else
                     'drone' if units[pg]['entity'] in (3, 7) else
                     'heavy' if pg == 150 or units[pg]['protectionPoints'] >= 1 else 'light')
                for pg in sorted(candidates)}
        pools = []
        for meta, ids in META:
            for gid in ids:
                users = by_patrol.pop(gid)
                label = SHORT[users[0]['id']] if len(users) == 1 else (
                    'Gangs' if gid == 1000 else 'Syndicate')
                pools.append(dict(id=gid, meta=meta, name=label, users=users))
        if by_patrol:
            raise ValueError(f'Unclassified active pools: {list(by_patrol)}')
        display_path = db.path.relative_to(ROOT) if db.path.is_relative_to(ROOT) else db.path
        provenance = dict(database=display_path.as_posix(),
                          databaseSha256=database_hash,
                          localeSha256=(hashlib.sha256(db.locale_path.read_bytes()).hexdigest()
                                        if db.locale_path in db.stamps else None),
                          counts={'factions': len(active), 'pools': len(pools),
                                  'units': len(units), 'members': len(members)},
                          enum='BepInEx/interop/CoreRPG_v1.dll: MonsterGroupType',
                          preparedSql=(prepared_sql.relative_to(ROOT).as_posix()
                                       if sql_hash and prepared_sql.is_relative_to(ROOT)
                                       else prepared_sql.as_posix() if sql_hash else None),
                          preparedSqlSha256=sql_hash)
        db.assert_unchanged()
        data = dict(pools=pools, units=units, provenance=provenance, editor=editor,
                    comparisonNotice=comparison_notice, shippedLastPL=shipped_last_pl)
        return (data, members, new_members if sql_hash else members) if editor else data


def render_html(data):
    directory = Path(sys._MEIPASS) / 'gui' if getattr(sys, 'frozen', False) else Path(__file__).resolve().parent
    template = (directory / 'roster_view.html').read_text(encoding='utf-8')
    script = (directory / 'roster_editor.js').read_text(encoding='utf-8') if data['editor'] else ''
    payload = json.dumps(data, ensure_ascii=False, separators=(',', ':')).replace('</', '<\\/')
    if data['editor']:
        # The embedded page uses the Editor's installed system fonts.
        template = '\n'.join(line for line in template.split('\n') if not line.startswith('<link rel="stylesheet"'))
    return template.replace('__ROSTER_EDITOR__', script).replace('__DATA__', payload).encode('utf-8')
