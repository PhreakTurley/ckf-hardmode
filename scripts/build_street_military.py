"""Build StreetMilitary with the installed Workshop parser. Never submits to Steam.

Run without arguments to check the payload, --prepare to update the uploader,
or --install to also update an already registered Steam Workshop copy.
"""
import argparse
import json
from pathlib import Path
import sqlite3
import sys

from static_data import StaticData

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'gui'))
import modkit
import steam_workshop

PROJECT = 'StreetMilitary'
WORKSHOP_ID = '3865718198'
SOURCE = 'street-military.json'
BASE = 568000
TITLE = 'Street Military Items'

# Stable item offsets. Player talent IDs use the same offsets from BASE + 100.
# offset, MonsterTalent, level, cost, expected Effect, inventory description
ITEMS = (
    (0, 844, 4, 8, 64141, 'Blue Ox Brutewains call it boot glue. The harder you fight the blue sludge, the faster it sets.'),
    (1, 830, 5, 16, 64138, 'Fenian Faerie Dusters brew this one for the first wave. By the second breath, everybody wants point.'),
    (2, 831, 5, 16, 64137, 'The Blue Ox Bulwarks swear by their house blend. Feels like growing a second hide under your vest.'),
    (3, 832, 5, 16, 64136, 'Los Zagales chemists change the recipe every night. Same yellow haze over the dance floor.'),
    (4, 933, 5, 16, 64156, 'McKellen Heavy Industries found a cheaper way to make its heavy infantry run. It comes in a can.'),
    (5, 834, 5, 16, 64201, 'Los Zagales Slaggas cook up this special sauce. One splash and your smart armor forgets what a bullet is.'),
    (6, 880, 5, 16, 64199, 'A calling card from the Syndicate Blooders. The shrapnel keeps cutting long after the echo dies.'),
)
BUFF_KEY = PROJECT + '.Cloud'
MELTA_KEY = PROJECT + '.ArmorMelta'
DEBUFF_KEY = 'Jobs.Talents.Active.Grenade.Debuff'
SHARED = ('Range', 'RangeAoE', 'TargetEffect', 'TargetEffectDuration', 'Volume',
          'PureDamage', 'PhysicalDamage', 'BallisticDamage', 'ExtraAsset',
          'TokenVfx', 'EventSFX', 'GroupNameSFX', 'TypeSFX')


def require(ok, message):
    if not ok:
        raise ValueError(message)


def encode(doc):
    return (json.dumps(doc, indent=2, ensure_ascii=False) + '\n').encode()


def render(data):
    """Use player throw actions and select enemy values when the game's SQL runs."""
    cloud = 'Throw up to {3}. Teammates within {4} gain {1} '
    numbered = {
        BUFF_KEY: {
            'zero': cloud + 'for the {15}remainder of this turn{16}.',
            'one': cloud + '{15}until end of next turn{16}.',
            'other': cloud + 'for the {15}next {0} turns{16}.',
        },
    }
    texts = {
        MELTA_KEY: 'Throw up to {3}. Deal {10} Pure Dmg and shred 2 Armor within {4}.',
    }
    # ContactDataManager.PopulateMutationOffer and ProcessMutationOffer check
    # UpgradeReady == 1 before offering / applying the next service level.
    sql = [
        f'UPDATE ContactService SET UpgradeReady = 1 WHERE ServiceGroupId = 20 '
        f'AND ServiceTypeId = {sid} AND ServiceLevel = {level} AND UpgradeReady = {old};'
        for sid, level, old in [(5003, 3, 2), (5005, 4, 0)]
    ]
    talent_cols, _ = data.read('TalentModel', labels=False)
    enemies = {int(r['MonsterTalentId']): r for r in data.read('MonsterTalentModel')[1]}
    for offset, source, level, cost, effect, desc in ITEMS:
        item, talent = BASE + offset, BASE + 100 + offset
        row = enemies[source]
        friendly = row['MonsterTalentTypeId'] == '5'
        require(int(row['TargetEffect']) == effect, f'Review changed MonsterTalent {source}')
        name = data.locale[f'MonsterTalent.Name.{source}']
        texts[f'Item.Name.{item}'] = texts[f'Talent.Name.{talent}'] = name
        texts[f'Item.Desc.{item}'] = desc
        key = BUFF_KEY if friendly else MELTA_KEY if source == 834 else DEBUFF_KEY
        # Medi-Cloud and Concussion Grenade supply player-side FLOOR targeting,
        # item animation, AP cost and charges. Pin the shipped throw icons because
        # other mods can change the template to a smoke grenade.
        template = 75025 if friendly else 75007
        expr = {k: f'm."{k}"' for k in SHARED}
        # OnCompleteFollowPath reads TokenVfx in AIGrenadeFighter and Vfx in
        # GrenadeFighter. Both use the same rotation at the point of impact.
        expr.update(TalentId=str(talent), TalentTypeId=str(talent),
                    IconPng="'talent_item_grenade_heal'" if friendly else "'talent_item_grenade'",
                    TalentStringKey=f"'{key}'", Vfx='m.TokenVfx')
        columns = ', '.join(f'"{k}"' for k in talent_cols)
        values = ', '.join(expr.get(k, f'p."{k}"') for k in talent_cols)
        sql.append(f'INSERT INTO Talent ({columns}) SELECT {values} FROM Talent p '
                   f'JOIN MonsterTalent m ON m.MonsterTalentId = {source} '
                   f'WHERE p.TalentId = {template} AND NOT EXISTS '
                   f'(SELECT 1 FROM Talent WHERE TalentId = {talent});')
        sql.append('INSERT INTO Item (ItemTypeId, ItemClass, Asset3DTypeId, ServiceOptionId, '
                   'FactionId, LeverageClass, Rarity, PowerLevel, Cost, TalentId) '
                   f'SELECT {item}, 2, t.ExtraAsset, s.ServiceOptionId, 0, 0, 0, {level}, {cost}, t.TalentId '
                   f'FROM ContactService s JOIN Talent t ON t.TalentId = {talent} '
                   f'WHERE s.ServiceGroupId = 20 AND s.ServiceLevel = {level} '
                   f'AND NOT EXISTS (SELECT 1 FROM Item WHERE ItemTypeId = {item});')
    require(not (texts.keys() | numbered.keys()) & data.locale.keys(), 'StreetMilitary locale collision')
    require(DEBUFF_KEY in data.locale, 'Missing grenade tooltip')
    return {'Metadata': {'StoryKey': PROJECT, 'StartingId': BASE},
            'RawSQL': sql, 'RawText': {'Generic': texts, 'Numbered': numbered}}


def verify(data, files, texts):
    """Exercise the generated SQL against an in-memory copy of the official data."""
    require(json.loads(files['en-US.json'].decode('utf-8-sig')) == texts, 'Parser locale mismatch')
    sql = files['data.sql'].decode('utf-8-sig')
    db = sqlite3.connect(':memory:')
    try:
        data.connection.backup(db)
        db.row_factory = sqlite3.Row
        for table, key in [('Item', 'ItemTypeId'), ('Talent', 'TalentId'), ('Talent', 'TalentTypeId')]:
            require(not db.execute(f'SELECT 1 FROM {table} WHERE {key} BETWEEN 568000 AND 568999').fetchone(),
                    f'ID collision in {table}.{key}')
        # Check every service, including unrelated groups, after applying the SQL.
        services = dict(db.execute('SELECT ServiceTypeId, UpgradeReady FROM ContactService'))
        services.update({5003: 1, 5005: 1})

        def authorize(action, table, column, database, trigger):
            if action in (sqlite3.SQLITE_READ, sqlite3.SQLITE_SELECT, sqlite3.SQLITE_FUNCTION):
                return sqlite3.SQLITE_OK
            if action == sqlite3.SQLITE_INSERT and table in ('Talent', 'Item'):
                return sqlite3.SQLITE_OK
            if action == sqlite3.SQLITE_UPDATE and (table, column) == ('ContactService', 'UpgradeReady'):
                return sqlite3.SQLITE_OK
            return sqlite3.SQLITE_DENY
        db.set_authorizer(authorize)
        for _ in range(2):
            db.executescript(sql)
            require(db.total_changes == 16, 'Expected 14 inserts and two service upgrades, repeatable')
            require(dict(db.execute('SELECT ServiceTypeId, UpgradeReady FROM ContactService')) == services,
                    'Unexpected service change')
            levels = db.execute('SELECT ServiceLevel, UpgradeReady FROM ContactService '
                                'WHERE ServiceGroupId = 20 ORDER BY ServiceLevel')
            require([tuple(r) for r in levels] == [(1, 1), (2, 1), (3, 1), (4, 1), (5, 0)],
                    'Incomplete Street Military Items upgrade chain')
        for offset, source, level, cost, effect, desc in ITEMS:
            item = BASE + offset
            stock = db.execute('''SELECT i.* FROM Item i
                JOIN Weapon3DAsset w ON w.WeaponModelId = i.Asset3DTypeId
                JOIN ContactService s ON s.ServiceOptionId = i.ServiceOptionId
                WHERE i.ItemTypeId = ? AND s.ServiceGroupId = 20 AND s.ServiceLevel = ?
                AND s.ServiceFlow = 7''', (item, level)).fetchall()
            require(len(stock) == 1, f'Missing or duplicated stock {item}')
            i = stock[0]
            require((i['ServiceOptionId'], i['PowerLevel'], i['Cost'], i['ItemClass'], i['TalentId'])
                    == (99 + level, level, cost, 2, item + 100), f'Wrong shop values for {item}')
            t = db.execute('SELECT * FROM Talent WHERE TalentId=?', (item + 100,)).fetchone()
            m = db.execute('SELECT * FROM MonsterTalent WHERE MonsterTalentId=?', (source,)).fetchone()
            e = db.execute('SELECT * FROM Effect WHERE EffectId=?', (effect,)).fetchone()
            friendly = offset in (1, 2, 3, 4)
            require(e and e['EffectClassification'] == (1 if friendly else 10)
                    and t['TargetEffect'] == effect and all(t[k] == m[k] for k in SHARED)
                    and t['IconPng'] == ('talent_item_grenade_heal' if friendly else 'talent_item_grenade')
                    and m['TokenVfx'] and t['Vfx'] == m['TokenVfx']
                    and t['ExtraAsset'] == i['Asset3DTypeId'], f'Broken effect or delivery for {item}')
            require((t['TalentTypeId'], t['TargetType'], t['TalentIsActive'], t['ActionId'],
                     t['ApCost'], t['MaxCharges'], t['Token']) == (item + 100, 'FLOOR', 1, 3, 20, 1, 0),
                    f'Wrong player action for {item}')
            require(texts[f'Item.Name.{item}'] == texts[f'Talent.Name.{item+100}']
                    == data.locale[f'MonsterTalent.Name.{source}'] and texts[f'Item.Desc.{item}'] == desc
                    and t['TalentStringKey'] in (texts.keys() | data.locale.keys()), f'Missing text {item}')
    finally:
        db.close()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument('--prepare', action='store_true')
    modes.add_argument('--install', action='store_true')
    args = parser.parse_args()
    project = modkit.workshop_content_dir() / PROJECT
    metadata = project.with_suffix('.workshop.json')
    source = project / 'source_data' / SOURCE
    manifest = source.with_name('stories.manifest')
    folder = project / 'upload_content' / '_data'
    paths = [manifest, source, folder / 'data.sql', folder / 'en-US.json']
    require(all(project.resolve() in path.resolve().parents for path in paths)
            and metadata.resolve().parent == project.parent.resolve(), 'Unexpected project path')
    paths.append(metadata)
    inputs = {Path(__file__): modkit.state(__file__)}
    if args.install:
        workshop, guards = steam_workshop.local_install_target(project, modkit.state)
        inputs.update(guards)
        paths += modkit.payload_paths(project, workshop)[2:]
    expected = {path: modkit.state(path) for path in paths}
    meta = json.loads(metadata.read_text(encoding='utf-8-sig'))
    require(meta['publishedfileid'] == WORKSHOP_ID, 'Wrong StreetMilitary Workshop item')
    require(not manifest.exists() or manifest.read_text(encoding='utf-8-sig').strip() == SOURCE,
            'Unexpected StreetMilitary manifest')
    with StaticData() as data:
        inputs.update({p: modkit.state(p) for p in data.stamps})
        doc = render(data)
        files, guards = modkit.prepare_parser(encode(doc), project, modkit.parser_contract(project), SOURCE)
        inputs.update(guards)
        verify(data, files, doc['RawText']['Generic'] | doc['RawText']['Numbered'])
    print('PASS: Modkit parser, service levels 1-5, 7 stock entries, player throws, enemy effects, locale and repeat application')
    if not (args.prepare or args.install):
        return
    outputs = {manifest: (SOURCE + '\n').encode(), source: encode(doc)}
    for name, content in files.items():
        outputs[folder / name] = content
        if args.install:
            outputs[workshop / '_data' / name] = content
    if meta['title'] == 'My New Mod Pack' and meta.get('pendingInitialSteamSettings'):
        meta['title'] = TITLE
        if not meta.get('tags'):
            meta['tags'] = ['Equipment', 'Strategy/Safehouse']
        if not meta.get('lastChangeNote'):
            meta['lastChangeNote'] = 'Adds Stall Grenade at level 4 and six new grenades at level 5 of Street Military Items.'
        outputs[metadata] = encode(meta)
    else:
        inputs[metadata] = expected[metadata]
    written = modkit.commit_files(outputs, expected, inputs)
    require(all(p.read_bytes() == content for p, content in outputs.items()), 'Output readback failed')
    print(f'Verified {len(outputs)} files ({len(written)} changed) in {project}')
    if args.install:
        print(f'Installed and verified {workshop}')


if __name__ == '__main__':
    main()
