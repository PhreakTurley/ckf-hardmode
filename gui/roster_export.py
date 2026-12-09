"""Compile exact PL weights to a native MonsterGroupMember SQL patch."""
from collections import defaultdict

from enemy_rosters import LEVELS, MEMBER_FIELDS, pl_eligible

ID = 'MonsterGroupMemberId'
BAND = ('MinPowerLevel', 'MaxPowerLevel')
SCOPE = tuple(c for c in MEMBER_FIELDS if c not in (ID, *BAND, 'WeightedRoll'))
MAX_WEIGHT = 2 ** 31 - 1
PL_KEYS = frozenset(map(str, LEVELS))
RESERVED_IDS = range(561000, 565000)
TABLE = '"MonsterGroupMember"'


def lane_key(row):
    return ':'.join(str(row[c]) for c in SCOPE)


def lane_weights(rows):
    return [sum(r['WeightedRoll'] for r in rows if pl_eligible(r, pl)) for pl in LEVELS]


def editable_lanes(data, group_sets=('groups', 'preparedGroups')):
    lanes = defaultdict(dict)
    for pool in data['pools']:
        for faction in pool['users']:
            for group_set in group_sets:
                for group in faction[group_set]:
                    for row in group['rows']:
                        lanes[lane_key(row)][row[ID]] = row
    return lanes


def prepared_overrides(data):
    """Express the prepared weights as editable changes from Official."""
    official = editable_lanes(data, ('groups',))
    prepared = editable_lanes(data, ('preparedGroups',))
    result = {}
    for lane in sorted(official.keys() | prepared.keys()):
        shipped_weights = lane_weights(official[lane].values())
        prepared_weights = lane_weights(prepared[lane].values())
        override = None
        for pl, shipped, weight in zip(LEVELS, shipped_weights, prepared_weights, strict=True):
            if weight != (shipped if override is None else override):
                result.setdefault(lane, {})[str(pl)] = weight
                override = weight
    return result


def upgrade_draft(edits, prepared):
    """Preserve format 1 weights, which took precedence from the first edit onward."""
    result = {}
    for lane, changes in edits.items():
        first = min(map(int, changes))
        result[lane] = {pl: None for pl in prepared.get(lane, {}) if int(pl) >= first} | changes
    return result


def normalize_draft(data, edits):
    if not isinstance(edits, dict):
        raise ValueError('Roster weights must be an object.')
    lanes = editable_lanes(data)
    result = {}
    for lane, changes in edits.items():
        if lane not in lanes or not isinstance(changes, dict):
            raise ValueError('An edited roster assignment is no longer available. Reload Enemy Rosters.')
        for pl, weight in changes.items():
            if pl not in PL_KEYS:
                raise ValueError('Roster edits require PL 1–20.')
            if weight is not None and (type(weight) is not int or not 0 <= weight <= MAX_WEIGHT):
                raise ValueError(f'Roster weights must be whole numbers from 0 to {MAX_WEIGHT:,}.')
        if changes:
            result[lane] = dict(changes)
    return result


def spans(weights):
    """One band per maximal positive run of a constant weight."""
    start = LEVELS.start
    previous = weights[0]
    for pl, weight in enumerate([*weights, 0], start=start):
        if weight == previous:
            continue
        if previous:
            yield start, pl, previous
        start, previous = pl, weight


def effective_weights(starting_weights, changes):
    override = None
    weights = []
    for pl, starting in zip(LEVELS, starting_weights, strict=True):
        override = changes.get(str(pl), override)
        weights.append(starting if override is None else override)
    return weights


def replace_lane(rows, template, weights):
    low, high = LEVELS.start, LEVELS.stop
    scope = {c: template[c] for c in SCOPE}
    new = [dict(scope, MinPowerLevel=lo, MaxPowerLevel=hi, WeightedRoll=weight)
           for lo, hi, weight in spans(weights)]
    # Keep native rows outside the edit window, including open and PL0 ranges.
    for row in rows:
        lo, hi = (row[c] for c in BAND)
        values = {c: row[c] for c in MEMBER_FIELDS if c != ID}
        if lo < low:
            new.append(dict(values, MaxPowerLevel=min(hi or low, low)))
        if hi == 0 or hi > high:
            new.append(dict(values, MinPowerLevel=max(lo, high)))
    new.sort(key=lambda r: (r['MinPowerLevel'], r['MaxPowerLevel'], r['WeightedRoll']))
    # Coalesce across an edit boundary only when the neighboring spans are
    # unambiguous. Overlaps outside PL1–20 preserve their original member rows.
    disjoint = all(left['MaxPowerLevel'] and left['MaxPowerLevel'] <= right['MinPowerLevel']
                   for left, right in zip(new, new[1:]))
    merged = []
    for row in new:
        if (disjoint and merged and merged[-1]['MaxPowerLevel'] == row['MinPowerLevel']
                and merged[-1]['WeightedRoll'] == row['WeightedRoll']):
            merged[-1]['MaxPowerLevel'] = row['MaxPowerLevel']
        else:
            merged.append(row)
    return merged


def compile_sql(data, shipped, baseline, edits):
    edits = normalize_draft(data, edits)
    assignments = editable_lanes(data)
    official = editable_lanes(data, ('groups',))
    prepared = prepared_overrides(data)
    native = {r[ID]: r for r in shipped}
    lanes = defaultdict(list)
    for row in baseline:
        lanes[lane_key(row)].append(row)
    output = []
    for lane in sorted(lanes.keys() | edits.keys()):
        rows = sorted(lanes[lane], key=lambda r: r[ID])
        if lane not in edits:
            output.extend(rows)
            continue
        changes = prepared.get(lane, {}) | edits[lane]
        weights = effective_weights(lane_weights(official[lane].values()),
                                    {pl: weight for pl, weight in changes.items() if weight is not None})
        if weights == lane_weights(rows):
            output.extend(rows)
            continue
        template = next(iter(assignments[lane].values()))
        replacement = replace_lane(rows, template, weights)
        # Preserve exact rows first, then reuse remaining IDs from the lane.
        available = {r[ID]: r for r in rows}
        for row in replacement:
            match = next((i for i, old in available.items()
                          if all(old[c] == row[c] for c in row)), None)
            if match is not None:
                row[ID] = match
                del available[match]
        spare = iter(sorted(available))
        for row in replacement:
            if ID not in row:
                row[ID] = next(spare, None)
        output.extend(replacement)

    # Retain native IDs and give generated rows the EnemyVariety reservation.
    # Existing prepared IDs are remapped in their original order.
    generated = sorted((r for r in output if r[ID] not in native),
                       key=lambda r: (r[ID] is None, r[ID] or 0,
                                      lane_key(r), r['MinPowerLevel'], r['MaxPowerLevel']))
    if len(generated) > len(RESERVED_IDS) or (generated and set(native).intersection(RESERVED_IDS)):
        raise ValueError('The roster does not fit in the reserved EnemyVariety member ID range.')
    output = [dict(r, **{ID: i}) for i, r in zip(RESERVED_IDS, generated)] + [
        r for r in output if r[ID] in native]
    effective = {r[ID]: r for r in output}
    database_hash = data['provenance']['databaseSha256']
    sql = ['-- CKF Enemy Rosters', f'-- Official/data.db SHA-256 {database_hash}']
    for identity in sorted(native.keys() - effective.keys()):
        sql.append(f'DELETE FROM {TABLE} WHERE "{ID}"={identity};')
    for identity, row in sorted(effective.items()):
        if identity not in native:
            columns = ','.join(f'"{c}"' for c in MEMBER_FIELDS)
            values = ','.join(str(row[c]) for c in MEMBER_FIELDS)
            exact = ' AND '.join(f'"{c}"={row[c]}' for c in MEMBER_FIELDS)
            sql.append(f'INSERT INTO {TABLE} ({columns}) SELECT {values} '
                       f'WHERE NOT EXISTS (SELECT 1 FROM {TABLE} WHERE {exact});')
        else:
            assignments = [f'"{c}"={row[c]}' for c in MEMBER_FIELDS if row[c] != native[identity][c]]
            if assignments:
                sql.append(f'UPDATE {TABLE} SET {",".join(assignments)} WHERE "{ID}"={identity};')
    return {'sql': '\n'.join(sql) + '\n', 'statements': len(sql) - 2}
