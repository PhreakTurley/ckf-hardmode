"""Maintainer pass: complete talent sheets from the official content database.

Leaves every existing override unchanged. Missing rows receive blank levers;
comments and _group carry the catalog so the installed editor needs no dump.
Run explicitly; the editor and game never regenerate tuning from stock data.
"""
import argparse
import csv
import io
import json
from pathlib import Path
import re
import tempfile
import sys
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
import static_data

import modkit

JOBS = {'ck': 1, 'wm': 2, 'cs': 3, 'aex': 5, 'sol': 7, 'dp': 8, 'sn': 11,
        'vg': 12, 'hkr': 13, 'gs': 14, 'sc': 15, 'face': 17, 'wg': 19}
# New Workshop classes write to the Player Balance document directly.
# JOBS remains the manifest of classes backed by legacy CSV packs.
DOCUMENT_JOBS = {'br': 20}
EDITOR_JOBS = JOBS | DOCUMENT_JOBS
NEW_PACKS = {'dp', 'face'}
KEYS = {'JobModel': 'JobId', 'JobNodeModel': 'JobNodeId', 'TalentModel': 'TalentId',
        'EffectModel': 'EffectId', 'MatrixEffectModel': 'MatrixEffectId'}
TALENT_LINKS = ('NodeTalent1Id', 'NodeTalentAdjustmentId', 'NodeTalentTriggerId')
NODE_TUNING = ('BuyCost', 'MaxCharges', 'RechargeTurns', 'TurnMaxUses',
               'TalentRange', 'TalentRangeAoE', 'TalentDuration', 'TalentHealing',
               'TalentDamage', 'TalentCount', 'TalentAp', 'TalentLimit')
ATTRIBUTES = ('AttStrong', 'AttFast', 'AttWill', 'AttTech')
# Numeric Effect fields declared by the installed Modkit parser's
# Mod Uploader schema, excluding its key and text asset fields.
# Keep attributes first; the captured dump checks these authored declarations.
EFFECT_TUNING = ATTRIBUTES + (
    'MaxHitPoints', 'MinLoyalty', 'WoundRes', 'StressRes', 'DeathSave', 'DumpShockRes',
    'FiringArc', 'MeleeAttack', 'RangedAttack', 'AccuracyRifle', 'AccuracyPistol',
    'AccuracyAssault', 'AccuracyCloseCombat', 'AccuracyDrone', 'StealthAccuracy',
    'OptimalRange', 'CritRate', 'CritRateStealth', 'CritRateStreak', 'CritMultiStealth',
    'CritMultiBase', 'CritVulnerable', 'PureDamageBallistic', 'PureDamageMelee',
    'PhysicalDamage', 'BallisticDamage', 'FullAutoDamage', 'DroneDamage', 'MaxDeployDrone',
    'PhysicalArmor', 'BallisticArmor', 'PureArmor', 'ArmorCrit', 'DmgReduction',
    'Evasion', 'CoverBonus', 'SightRange', 'AttackDetectRangeReduction',
    'DetectRangeReduction', 'RecoilBonus', 'RecoilRate', 'MoveSpeed',
    'MoveSpeedDebuff', 'MoveSpeedMitigate', 'InitBonus', 'ActionPoints',
    'ActionPointsPet', 'MovePoints', 'XpBonus', 'LevePoints', 'TalentLimit', 'Legwork',
    'SpecialCode', 'SpecialValue', 'SpecialMerge', 'PathRevealed', 'CommsOut',
    'DroneJammed', 'HitStreak', 'Invulnerable', 'Invisible', 'Silent', 'SafeArmor',
    'OverwatchBreak', 'Stunned', 'Immobilized', 'EffectClassification',
    'EffectClearType', 'EffectPurgeType', 'EffectGroupId', 'EffectOwner',
    'EffectHealType', 'Heals', 'Duration', 'Instant')
# Authored editing columns, checked against the installed parser declaration;
# never derived from whichever nonzero fields happen to occur in the dump.
CATALOG_COLUMNS = {'JobNodeModel': NODE_TUNING,
                   'EffectModel': EFFECT_TUNING}
REGULAR, ATTRIBUTE = 'Talents and upgrades', 'Attribute nodes'


def empty_sheet(table):
    columns = (KEYS[table],)
    if table == 'TalentModel':
        columns += ('ApCost', 'Range', 'RangeAoE', 'MaxCharges', 'RechargeTurns',
                    'PureDamage', 'PhysicalDamage', 'BallisticDamage',
                    'TargetEffectDuration', 'SelfDuration', 'TokenDuration', 'MatrixDuration')
    return (','.join(columns) + '\n').encode('utf-8')


def natural_key(name):
    return tuple(int(s) if s.isdigit() else s.casefold()
                 for s in re.split(r'(\d+)', name))


def attribute_order(name):
    lane = name.split(' ', 1)[0].casefold()
    lanes = ('left', 'center', 'right')
    return (lanes.index(lane) if lane in lanes else len(lanes), natural_key(name))


def node_order(identity, nodes):
    row = nodes[identity]
    base = positive(row, 'SubTree') or identity
    return (int(base), identity != base, natural_key(row['JobNodeName']), int(identity))


def effect_owners(table, identity, users, nodes, tables):
    """Prefer actual node effect links over inherited talent associations."""
    direct = []
    for n in users:
        row = nodes[n]
        trigger = tables['TalentModel'].get(positive(row, 'NodeTalentTriggerId'), {})
        trigger_table = ('MatrixEffectModel' if trigger.get('TalentIsMatrixOnly') == '1'
                         else 'EffectModel')
        column = 'NodeEffect1Id' if table == 'EffectModel' else 'MatrixEffect1Id'
        if (positive(row, column) == identity or
            (trigger_table == table and positive(row, 'NodeTalentTriggerEffect') == identity)):
            direct.append(n)
    return sorted(direct or [n for n in users if not positive(nodes[n], 'SubTree')]
                  or users, key=lambda n: node_order(n, nodes))


def positive(row, column):
    value = int(row.get(column) or 0)
    return str(value) if value > 0 else None


def is_attribute(node, tables):
    effect = tables['EffectModel'].get(positive(node, 'NodeEffect1Id'), {})
    return any(effect.get(c, '0') != '0' for c in ATTRIBUTES)


def load_stock(dump):
    if static_data.is_database(dump):
        with static_data.StaticData(dump) as data:
            inputs = {p: modkit.state(p) for p in data.stamps}
            tables = {}
            for name, key in KEYS.items():
                _columns, rows = data.read(name, (key,))
                tables[name] = {r[key]: r for r in rows}
            return tables, inputs
    inputs = {}
    coverage_path = dump / '_coverage.csv'
    inputs[coverage_path] = modkit.state(coverage_path)
    coverage = {r['Table']: r for r in csv.DictReader(io.StringIO(
        coverage_path.read_text(encoding='utf-8-sig')))}
    tables = {}
    for name, key in KEYS.items():
        report = coverage.get(name, {})
        if report.get('Captured') != 'yes' or report.get('Capped') != 'no':
            raise ValueError('Stock dump is incomplete for ' + name)
        path = dump / (name + '.csv')
        inputs[path] = modkit.state(path)
        rows = list(csv.DictReader(io.StringIO(path.read_text(encoding='utf-8-sig'))))
        if len(rows) != int(report['Rows']):
            raise ValueError('Coverage row count disagrees for ' + name)
        by_id = {}
        for row in rows:
            identity = row[key]
            if identity in by_id and by_id[identity] != row:
                raise ValueError('Ambiguous stock (%s, %s)' % (name, identity))
            by_id[identity] = row
        tables[name] = by_id
    return tables, inputs


def catalog(tables, job):
    nodes = {k: r for k, r in tables['JobNodeModel'].items() if int(r['JobId']) == job}
    parent_ids = {}
    for identity, row in nodes.items():
        ids = [positive(row, c) for c in TALENT_LINKS]
        subtree = tables['JobNodeModel'].get(positive(row, 'SubTree'), {})
        ids += [positive(subtree, c) for c in TALENT_LINKS]
        parent_ids[identity] = list(dict.fromkeys(t for t in ids if t))
        for t in parent_ids[identity]:
            if t not in tables['TalentModel']:
                raise ValueError('Missing TalentModel %s for node %s' % (t, identity))
    talent_ids = {t for ids in parent_ids.values() for t in ids}
    owners = {'JobNodeModel': {k: [k] for k in nodes},
              'TalentModel': {t: [] for t in talent_ids},
              'EffectModel': {}, 'MatrixEffectModel': {}}

    def link(table, identity, node_id):
        if not identity:
            return
        if identity not in tables[table]:
            raise ValueError('Missing (%s, %s), referenced by node %s' %
                             (table, identity, node_id))
        users = owners[table].setdefault(identity, [])
        if node_id not in users:
            users.append(node_id)

    for identity, row in nodes.items():
        for t in parent_ids[identity]:
            link('TalentModel', t, identity)
            talent = tables['TalentModel'][t]
            for c in ('TargetEffect', 'SelfEffect'):
                link('EffectModel', positive(talent, c), identity)
            link('MatrixEffectModel', positive(talent, 'MatrixEffect'), identity)
        link('EffectModel', positive(row, 'NodeEffect1Id'), identity)
        link('MatrixEffectModel', positive(row, 'MatrixEffect1Id'), identity)
        trigger = tables['TalentModel'].get(positive(row, 'NodeTalentTriggerId'), {})
        target = ('MatrixEffectModel' if trigger.get('TalentIsMatrixOnly') == '1'
                  else 'EffectModel')
        link(target, positive(row, 'NodeTalentTriggerEffect'), identity)
    return nodes, parent_ids, owners


def render_sheet(raw, table, tag, tables, nodes, parent_ids, owners):
    reader = csv.DictReader(io.StringIO(raw.decode('utf-8-sig'), newline=''))
    header = list(reader.fieldnames or [])
    key = KEYS[table]
    if not header or header[0] != key:
        raise ValueError('Unexpected key in %s.%s' % (table, tag))
    if any(c.endswith(('+', '*', '^')) for c in header if not c.startswith('_')):
        raise ValueError('Catalog only supports declared set columns')
    original = {}
    for row in reader:
        if not any((v or '').strip() for v in row.values()):
            continue
        if row[key] in original:
            raise ValueError('Duplicate live row in %s.%s' % (table, tag))
        original[row[key]] = row
    identities = set(original) | set(owners[table])
    controls = [c for c in header if c.startswith('_')]
    levers = list(dict.fromkeys(CATALOG_COLUMNS.get(table, ()) + tuple(
        c for c in header[1:] if not c.startswith('_'))))
    header = [key] + levers + controls
    for control in ('_comment', '_group', '_shipped'):
        if control not in header:
            header.append(control)
    if table == 'JobNodeModel' and '_node_kind' not in header:
        header.append('_node_kind')
    if table == 'EffectModel' and '_attribute_nodes' not in header:
        header.append('_attribute_nodes')
    rows = []
    ordering = {}

    def node_label(identity):
        r = tables['JobNodeModel'][identity]
        return r['JobNodeName']

    for identity in sorted(identities, key=int):
        stock = tables[table].get(identity)
        if stock is None:
            raise ValueError('No stock row for (%s, %s)' % (table, identity))
        users = sorted(owners[table].get(identity, []), key=lambda n: node_order(n, nodes))
        attr = bool(users) and all(is_attribute(nodes[n], tables) for n in users)
        label_users = (effect_owners(table, identity, users, nodes, tables)
                       if table in ('EffectModel', 'MatrixEffectModel') else users)
        row = dict(original.get(identity, {}))
        row[key] = identity
        parent = list(dict.fromkeys(t for n in users for t in parent_ids[n]))
        names = list(dict.fromkeys(tables['TalentModel'][t]['TalentName'] for t in parent))
        if table == 'TalentModel':
            label = stock['TalentName']
            names = [label]
        elif table == 'JobNodeModel':
            label = node_label(identity)
        else:
            label = ', '.join(dict.fromkeys(node_label(n) for n in label_users))
            if not label:
                label = ', '.join(names) or 'Effect'
        parts = [label]
        # Older official data and captures predate the drone deployment field.
        row['_shipped'] = json.dumps({c: stock[c] for c in levers
                                     if c != 'MaxDeployDrone' or c in stock}, separators=(',', ':'))
        if table == 'EffectModel' and attr:
            row['_attribute_nodes'] = json.dumps([
                int(n) for n in users if positive(nodes[n], 'NodeEffect1Id') == identity])
            connected = []
            for owner in users:
                connected += [node_label(n) for c in ('NodeReq1', 'NodeReq2', 'NodeReq3')
                              if (n := positive(nodes[owner], c))]
                dependents = [n for n, r in nodes.items() if owner in
                              [positive(r, c) for c in ('NodeReq1', 'NodeReq2', 'NodeReq3')]]
                connected += [node_label(n) for n in sorted(dependents, key=int)]
            if connected:
                parts.append('Connections: ' + ', '.join(dict.fromkeys(connected)))
        # The overlay reader addresses physical CSV lines; keep each record
        # on one line and let the GUI lay out the compact clauses.
        row['_comment'] = ' | '.join(parts)
        row['_group'] = ATTRIBUTE if attr else REGULAR
        if table == 'JobNodeModel':
            root = positive(tables['JobModel'][str(JOBS[tag])], 'DefaultNode1')
            row['_node_kind'] = ('root' if identity == root else 'attribute' if attr
                                 else 'upgrade' if positive(stock, 'SubTree') else 'base')
        if table == 'TalentModel':
            order = (int(identity),)
        elif attr:
            order = attribute_order(label)
        elif label_users:
            order = min(node_order(n, nodes) for n in label_users)
        else:
            order = (int(identity),)
        ordering[identity] = (attr, order, int(identity))
        rows.append(row)
    rows.sort(key=lambda row: ordering[row[key]])
    output = io.StringIO(newline='')
    writer = csv.DictWriter(output, header, lineterminator='\n')
    writer.writeheader()
    writer.writerows(rows)
    # Every pre-existing non-control cell must survive byte-for-cell.
    rebuilt = {r[key]: r for r in csv.DictReader(io.StringIO(output.getvalue()))}
    for identity, old in original.items():
        for c in reader.fieldnames:
            if not c.startswith('_') and (old[c] or '') != (rebuilt[identity][c] or ''):
                raise ValueError('Override changed: (%s,%s,%s)' % (table, identity, c))
    return output.getvalue().encode('utf-8'), len(rows)


def semantics(data):
    parsed = json.loads(data)
    return {(t, r[KEYS[t + 'Model']]): {k: v for k, v in r.items() if k != '#'}
            for t in ('Talent', 'JobNode', 'Effect', 'MatrixEffect') for r in parsed[t]}


def complete(config, dump, project, parser_config=None):
    if parser_config is None:
        parser_config = modkit.parser_contract()
    contract_state = modkit.state(parser_config)
    if contract_state is None:
        raise FileNotFoundError('Mod Uploader parser contract is missing: ' + str(parser_config))
    script = project / 'scripts/export_talent_balance.py'
    script_state = modkit.state(script)
    exporter = modkit.load_exporter(project)
    tables, inputs = load_stock(dump)
    inputs[script] = script_state
    inputs[parser_config] = contract_state
    cfg = config / 'ckf.hardmode.cfg'
    inputs[cfg] = modkit.state(cfg)
    files = [config / 'ckf.hardmode.d' / name for name, _, _ in exporter.expected_files()]
    expected = {p: modkit.state(p) for p in files}
    originals = {}
    for p in files:
        if p.exists():
            originals[p] = p.read_bytes()
        elif p.name.split('.')[1] in NEW_PACKS:
            originals[p] = empty_sheet(p.name.split('.')[0])
        elif p.name == 'EffectModel.hkr.csv':
            originals[p] = b'EffectId,_comment\n'
        elif p.name == 'TalentModel.wg.csv':
            # Authored editing columns; the dump only supplies their baselines.
            originals[p] = (b'TalentId,ApCost,Range,RangeAoE,MaxCharges,RechargeTurns,'
                            b'TargetEffectDuration,SelfDuration,TokenDuration,MatrixDuration,_comment\n')
        else:
            raise ValueError('Missing live sheet: ' + str(p))
    outputs, counts, legacy_attribute_nodes = {}, {}, {}
    for tag, job in JOBS.items():
        nodes, parents, owners = catalog(tables, job)
        legacy_attribute_nodes['EffectModel.%s.csv' % tag] = {
            int(effect): [int(n) for n in users if positive(nodes[n], 'NodeEffect1Id') == effect]
            for effect, users in owners['EffectModel'].items()
            if users and all(is_attribute(nodes[n], tables) for n in users)}
        for p in files:
            if p.name.split('.')[1] != tag:
                continue
            outputs[p], counts[p.name] = render_sheet(originals[p], p.name.split('.')[0],
                tag, tables, nodes, parents, owners)
    with tempfile.TemporaryDirectory(prefix='ckf-catalog-check-') as td:
        staged = Path(td) / 'ckf.hardmode.d'
        staged.mkdir()
        (staged.parent / cfg.name).write_bytes(cfg.read_bytes())
        for p, data in originals.items():
            (staged / p.name).write_bytes(data)
        original_export, _, original_metadata = exporter.build_export(
            staged, None, legacy_attribute_nodes, parser_config=parser_config)
        for p, data in outputs.items():
            (staged / p.name).write_bytes(data)
        proposed, _, proposed_metadata = exporter.build_export(staged, None, parser_config=parser_config)
        if any(metadata['parser_contract']['sha256'] != contract_state[2]
               for metadata in (original_metadata, proposed_metadata)):
            raise ValueError('The Mod Uploader parser contract changed during catalog validation')
        if semantics(original_export) != semantics(proposed):
            raise ValueError('Catalog would change the exported overrides')
    written = modkit.commit_files(outputs, expected, inputs)
    return {'rows': counts, 'written': written, 'overrides_unchanged': True}


if __name__ == '__main__':
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--config', type=Path, required=True)
    ap.add_argument('--data', '--dump', dest='dump', type=Path, default=static_data.DEFAULT_DB,
                    help='static content DB; explicit CSV captures remain supported')
    ap.add_argument('--project', type=Path, required=True)
    ap.add_argument('--parser-config', type=Path, help='override the installed Mod Uploader schema path')
    args = ap.parse_args()
    print(json.dumps(complete(args.config, args.dump, args.project, args.parser_config), indent=2))
