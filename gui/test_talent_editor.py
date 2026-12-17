"""Node removal repairs, shipped graph exemptions, and joined save identities."""
import copy
import json
from pathlib import Path
import sqlite3
import sys
import tempfile
import unittest

import serve
import talent_tree as tree


class Source:
    def __init__(self):
        self.jobs = [{'JobId': '1', 'Enabled': '1', 'JobName': 'Fixture',
                      'DefaultNode1': '100', 'DefaultNode2': '110',
                      'DefaultNode3': '0', 'DefaultNode4': '0'}]
        self.nodes = []
        for rid, req, subtree in [('100', '0', '0'), ('110', '100', '0'),
                                  ('111', '110', '110'), ('112', '111', '110'),
                                  ('113', '112', '110')]:
            self.nodes.append({'JobNodeId': rid, 'JobId': '1', 'SubTree': subtree,
                               'NodeReq1': req, 'NodeReq2': '0', 'NodeReq3': '0'})

    def read(self, table):
        return [], copy.deepcopy(self.jobs if table == 'JobModel' else self.nodes)


class TreeTests(unittest.TestCase):
    def setUp(self):
        self.source = Source()
        self.doc = serve.player_balance.empty()

    def test_reconnects_through_multiple_removed_upgrades(self):
        self.doc['removedJobNodes'] = ['111', '112']
        result = tree.validate(self.doc, self.source)
        self.assertEqual(result['repairs'], {'113': {'NodeReq1': '110'}})
        con = sqlite3.connect(':memory:')
        self.addCleanup(con.close)
        con.executescript('CREATE TABLE JobNode(JobNodeId INTEGER PRIMARY KEY, NodeReq1 INTEGER);'
                          'INSERT INTO JobNode VALUES(111,110),(112,111),(113,112);')
        con.executescript('\n'.join(tree.sql(self.doc, self.source)))
        self.assertEqual(con.execute('SELECT * FROM JobNode').fetchall(), [(113, 110)])

    def test_base_talents_are_protected(self):
        self.doc['removedJobNodes'] = ['110']
        with self.assertRaisesRegex(ValueError, 'Only upgrade nodes'):
            tree.validate(self.doc, self.source)

    def test_new_disconnection_is_rejected(self):
        self.doc['tables']['JobNode'] = {'111': {'NodeReq1': '113'}}
        with self.assertRaisesRegex(ValueError, 'unreachable JobNodes 111, 112, 113'):
            tree.validate(self.doc, self.source)

    def test_new_dangling_pointer_is_rejected(self):
        self.doc['tables']['JobNode'] = {'111': {'NodeReq1': '999'}}
        with self.assertRaisesRegex(ValueError, 'points outside'):
            tree.validate(self.doc, self.source)

    def test_shipped_disconnections_are_exempt_but_new_ones_are_not(self):
        self.source.nodes += [dict(self.source.nodes[-1], JobNodeId='150', NodeReq1='151'),
                              dict(self.source.nodes[-1], JobNodeId='151', NodeReq1='150')]
        tree.validate(self.doc, self.source)
        self.doc['tables']['JobNode'] = {'111': {'NodeReq1': '150'}}
        with self.assertRaisesRegex(ValueError, 'unreachable JobNodes 111, 112, 113'):
            tree.validate(self.doc, self.source)

    def test_repairs_do_not_drop_alternative_requirements(self):
        self.source.nodes[2]['NodeReq2'] = '100'
        self.doc['removedJobNodes'] = ['111']
        result = tree.validate(self.doc, self.source)
        self.assertEqual(result['repairs']['112'], {'NodeReq1': '110', 'NodeReq2': '100'})

    def test_cannot_silently_truncate_more_than_three_requirements(self):
        self.source.nodes[2].update(NodeReq2='100', NodeReq3='112')
        self.source.nodes[-1].update(NodeReq1='111', NodeReq2='113')
        self.doc['removedJobNodes'] = ['111']
        with self.assertRaisesRegex(ValueError, 'more than three prerequisites'):
            tree.plan(self.doc, self.source)


class FieldTests(unittest.TestCase):
    def test_attribute_location_notes_match_shipped_face_positions(self):
        with tempfile.TemporaryDirectory() as folder, serve.static_data.StaticData() as source:
            app = serve.App({'configDirOverride': folder, 'officialDataPath': str(source.path)}, 'test')
            fingerprints = app.current_fingerprints(folder)
            expected = {
                'face': {'17100': 'Center branch · left side', '17260': 'Right branch',
                         '17300': 'Center branch · right side'},
                'sol': {},
            }
            for tag, notes in expected.items():
                with self.subTest(tag=tag):
                    page = app.api_catalog('talent', tag, fingerprints)['page']
                    actual = {row['id']: row['treeLocation'] for grid in page['grids']
                              for row in grid['rows'] if 'treeLocation' in row}
                    self.assertEqual(actual, notes)

    def test_breacher_uses_the_player_document_without_a_talent_sheet(self):
        pb = serve.player_balance
        with tempfile.TemporaryDirectory() as folder, serve.static_data.StaticData() as source:
            app = serve.App({'gameDir': '', 'configDirOverride': folder,
                             'officialDataPath': str(source.path)}, 'test')
            model = app.api_model(editor=True)
            section = next((s for s in model['sections'] if s.get('talentTag') == 'br'), None)
            job = next((r for r in source.read('JobModel')[1] if r['JobId'] == '20'), None)
            result = app.api_catalog('talent', 'br', model['fingerprints'])
            if not job or job['Enabled'] != '1':
                self.assertIsNone(section)
                self.assertNotIn('page', result)
                return
            self.assertEqual((section['owner'], section['title']), ('player-balance', job['JobName']))
            self.assertIn(section['id'], next(group['sections'] for group in model['navGroups']['groups']
                                              if group['id'] == 'talent-balance'))
            page = result['page']
            nodes = {r['JobNodeId'] for r in source.read('JobNodeModel')[1] if r['JobId'] == '20'}
            shown = {row['id'] for g in page['grids'] for row in g['rows']
                     if 'JobNode.BuyCost' in row['targets']}
            self.assertEqual(shown | {r['id'] for r in page['unconnectedNodes']},
                             nodes - {job['DefaultNode1']})
            row = next(r for r in page['grids'][0]['rows'] if r['id'] == '20044')
            target = row['targets']['JobNode.BuyCost']
            self.assertNotIn('overlay', target)
            self.assertEqual((target['table'], target['id'], target['column']), ('JobNode', '20044', 'BuyCost'))
            pending = {}
            app.player_edits(folder, {'playerBalance': {
                'databaseSha': pb.identity(source)['sha256'], 'cells': [dict(target, value='3')]}}, pending)
            self.assertEqual(set(pending), {pb.FILE})
            (Path(folder) / pb.FILE).write_bytes(pending[pb.FILE])
            self.assertEqual(pb.load(folder)['tables'], {'JobNode': {'20044': {'BuyCost': '3'}}})
            data, _, _ = pb.augment(b'{}', b'{"parser_source": {}}', folder, source.path)
            conn = sqlite3.connect(':memory:')
            self.addCleanup(conn.close)
            source.connection.backup(conn)
            query = 'SELECT JobNodeId, BuyCost FROM JobNode ORDER BY JobNodeId'
            expected = [(rid, 3 if rid == 20044 else value) for rid, value in conn.execute(query)]
            conn.executescript('\n'.join(json.loads(data)['RawSQL']))
            self.assertEqual(conn.execute(query).fetchall(), expected)

    def test_talent_action_exports_to_the_linked_talent(self):
        pb = serve.player_balance
        with tempfile.TemporaryDirectory() as folder, serve.static_data.StaticData() as source:
            app = serve.App({'configDirOverride': folder, 'officialDataPath': str(source.path)}, 'test')
            grid = app.api_catalog('talent', 'sol', app.current_fingerprints(folder))['page']['grids'][0]
            row = next(r for r in grid['rows'] if r['id'] == '7060')
            column = next(c for c in grid['columns'] if c['name'] == 'Talent.ActionId')
            self.assertTrue(column['always'])
            self.assertEqual(row['baseline']['Talent.ActionId'], '0')
            target = row['targets']['Talent.ActionId']
            self.assertEqual((target['table'], target['id'], target['column']), ('Talent', '712', 'ActionId'))
            self.assertNotIn('overlay', target)

            pending = {}
            app.player_edits(folder, {'playerBalance': {'databaseSha': pb.identity(source)['sha256'],
                                                        'cells': [dict(target, value='5')]}}, pending)
            (Path(folder) / pb.FILE).write_bytes(pending[pb.FILE])
            self.assertEqual(pb.load(folder)['tables'], {'Talent': {'712': {'ActionId': '5'}}})
            data, _, _ = pb.augment(b'{}', b'{"parser_source": {}}', folder, source.path)
            conn = sqlite3.connect(':memory:')
            self.addCleanup(conn.close)
            source.connection.backup(conn)
            query = 'SELECT TalentId, ActionId, WeaponMode, TargetType FROM Talent ORDER BY TalentId'
            expected = [(rid, 5 if rid == 712 else action, mode, target_type)
                        for rid, action, mode, target_type in conn.execute(query)]
            conn.executescript('\n'.join(json.loads(data)['RawSQL']))
            self.assertEqual(conn.execute(query).fetchall(), expected)

            native = pb.encode({'Talent': [{'TalentId': 712, 'Action': 'AttackPreBuff', 'SQL': 'update'}]})
            with self.assertRaisesRegex(ValueError, 'both own Talent 712 Action'):
                pb.augment(native, b'{"parser_source": {}}', folder, source.path)

    def test_drone_catalog_edits_keep_table_and_sql_identities(self):
        pb = serve.player_balance
        with tempfile.TemporaryDirectory() as folder, serve.static_data.StaticData() as source:
            app = serve.App({'configDirOverride': folder, 'officialDataPath': str(source.path)}, 'test')
            fingerprints = app.current_fingerprints(folder)
            index = app.api_catalog('index', None, fingerprints)
            self.assertIsNone(index['error'])
            self.assertEqual({p['id'] for p in index['pages'] if p['group'] == 'Drones'}, {'drones'})
            module = next(p for p in index['pages'] if p['id'] == 'implant-103')
            self.assertEqual((module['title'], module['navSubgroup']), ('BattleTac System', 'Medium & Bipedal chassis'))
            drone_page = app.api_catalog('player', 'drones', fingerprints)['page']
            loadouts, chassis = drone_page['grids']
            self.assertEqual(loadouts['table'], 'DronePrebuilt')
            self.assertEqual(chassis['table'], 'DroneChassis')
            self.assertIn(('1', 'Scanbot Pathfinder'), {(r['id'], r['name']) for r in loadouts['rows']})
            self.assertEqual(loadouts['serviceColumn']['options']['15']['references'][0]['id'], '7018')

            pilot = app.api_catalog('talent', 'dp', fingerprints)['page']
            chaff = next(r for r in pilot['grids'][0]['rows'] if r['id'] == '8320')
            damage = source.connection.execute('SELECT PureDamage FROM Talent WHERE TalentId=8015').fetchone()[0]
            self.assertEqual(chaff['baseline']['Talent.PureDamage'], str(damage))
            self.assertEqual(chaff['targets']['Talent.PureDamage']['id'], '8015')
            self.assertNotIn('overlay', chaff['targets']['Talent.PureDamage'])
            face = app.api_catalog('talent', 'face', fingerprints)['page']
            self.assertEqual(face['title'], 'Face')
            hustle = next(r for r in face['grids'][0]['rows'] if r['id'] == '17141')
            self.assertEqual(hustle['baseline']['JobNode.NodeTalentTriggerEffect'], '17030')
            face_rows = face['grids'][0]['rows']
            armwork = [r for r in face_rows if 17200 <= int(r['id']) <= 17205]
            self.assertEqual([r['id'] for r in armwork], [str(i) for i in range(17200, 17206)])
            self.assertTrue(all(r['targets']['Talent.MaxCharges']['id'] == '17009' for r in armwork))
            self.assertEqual(armwork[0]['baseline']['JobNode.TalentDuration'], '1')
            self.assertEqual(armwork[0]['baseline']['JobNode.NodeTalentAdjustmentId'], '3')
            self.assertIn('17300', {r['id'] for grid in face['grids'] for r in grid['rows']})
            unconnected = {'17106', *(str(i) for i in range(17301, 17306))}
            self.assertFalse(unconnected & {r['id'] for r in face_rows})
            self.assertEqual({r['id'] for r in face['unconnectedNodes'] if r['shipped']}, unconnected)
            face_effects = next(grid for grid in face['grids'] if grid['title'] == 'Effects')
            self.assertFalse({'16018', '16019'} & {r['id'] for r in face_effects['rows']})
            scourge = app.api_catalog('talent', 'sc', fingerprints)['page']
            scourge_effects = next(grid for grid in scourge['grids'] if grid['title'] == 'Effects')
            scourge_names = {r['id']: r['name'] for r in scourge_effects['rows']}
            self.assertEqual((scourge_names['16018'], scourge_names['16019']), ('Callus 4', 'Callus 5'))
            cells = [
                {'table': 'DroneChassis', 'id': '1', 'column': 'BaseHP', 'value': '+11'},
                {'table': 'DroneChassis', 'id': '1', 'column': 'DroneClass', 'value': '2'},
                {'table': 'DronePrebuilt', 'id': '1', 'column': 'DroneChassisId', 'value': '2'},
                {'table': 'Talent', 'id': '8015', 'column': 'PureDamage', 'value': '65'},
            ]
            pending = {}
            app.player_edits(folder, {'playerBalance': {'databaseSha': pb.identity(source)['sha256'],
                                                        'cells': cells}}, pending)
            (Path(folder) / pb.FILE).write_bytes(pending[pb.FILE])
            tuning = pb.load(folder)
            statements, _ = pb.sql(tuning, source, folder)
            conn = sqlite3.connect(':memory:')
            self.addCleanup(conn.close)
            source.connection.backup(conn)
            conn.executescript('\n'.join(statements))
            self.assertEqual(conn.execute('SELECT BaseHP,PetClass FROM PetChassis WHERE PetChassisType=1').fetchone(), (86, 2))
            self.assertEqual(conn.execute('SELECT PetChassisId FROM PetPrebuilt WHERE PetPrebuiltType=1').fetchone(), (2,))
            self.assertEqual(conn.execute('SELECT PureDamage FROM Talent WHERE TalentId=8015').fetchone(), (65,))
            with self.assertRaisesRegex(ValueError, 'missing DroneChassis'):
                pb.apply_edits(tuning, {'cells': [dict(cells[2], value='999999999')]}, source, folder)

    def test_missing_maintainer_database_keeps_unrelated_hardmode_editing_available(self):
        with tempfile.TemporaryDirectory() as folder:
            app = serve.App({'officialDataPath': str(Path(folder) / 'missing.db')}, 'test')
            app.validate_talent_tree(folder, {'ckf.hardmode.cfg': b'fixture'})
            with self.assertRaises(serve.SaveRefused):
                app.validate_talent_tree(folder, {'ckf.hardmode.d/JobNodeModel.sol.csv': b'fixture'})

    def test_icon_fields_and_effect_pointers_export_with_their_native_ids(self):
        pb = serve.player_balance
        with serve.static_data.StaticData() as source:
            doc = pb.apply_edits(pb.empty(), {'cells': [
                {'table': 'JobNode', 'id': '7021', 'column': 'IconPng', 'value': 'Strength'},
                {'table': 'JobNode', 'id': '7021', 'column': 'NodeEffect1Id', 'value': '800'},
            ]}, source)
            statements, touched = pb.sql(doc, source)
            self.assertIn(('JobNode', '7021', 'IconPng'), touched)
            self.assertTrue(any('"IconPng"=\'Strength\'' in s and '"JobNodeId"=7021' in s for s in statements))
            with self.assertRaisesRegex(ValueError, 'missing Effect'):
                pb.apply_edits(doc, {'cells': [
                    {'table': 'JobNode', 'id': '7021', 'column': 'NodeEffect1Id', 'value': '999999999'}]}, source)
            for table in ('Effect', 'MatrixEffect'):
                rows = source.read(table + 'Model')[1]
                icon = next(r['IconAsset'] for r in rows if r['IconAsset'])
                doc = pb.apply_edits(doc, {'cells': [
                    {'table': table, 'id': rows[0][pb.TABLE_KEYS[table]], 'column': 'IconAsset', 'value': icon}]}, source)
            pb.sql(doc, source)

    def test_mobile_support_talent_icon_is_selectable_and_exports_on_its_effect(self):
        pb = serve.player_balance
        with tempfile.TemporaryDirectory() as folder, serve.static_data.StaticData() as source:
            app = serve.App({'configDirOverride': folder, 'officialDataPath': str(source.path)}, 'test')
            result = app.api_catalog('talent', 'dp', app.current_fingerprints(folder))
            grid = next(grid for grid in result['page']['grids'] if grid['title'] == 'Effects')
            column = next(col for col in grid['columns'] if col['name'] == 'Effect.IconAsset')
            row = next(row for row in grid['rows'] if row['id'] == '8321')
            asset = 'talent_dronepilot_mobilesupport'
            self.assertIn(asset, {option['value'] for option in result['choices'][column['options']]})
            target = row['targets'][column['name']]
            self.assertEqual((target['table'], target['id'], target['column']), ('Effect', '8321', 'IconAsset'))
            self.assertNotIn('overlay', target)

            pending = {}
            app.player_edits(folder, {'playerBalance': {
                'databaseSha': pb.identity(source)['sha256'], 'cells': [dict(target, value=asset)]}}, pending)
            (Path(folder) / pb.FILE).write_bytes(pending[pb.FILE])
            tuning = pb.load(folder)
            with self.assertRaisesRegex(ValueError, 'choose an existing icon'):
                pb.apply_edits(tuning, {'cells': [dict(target, value='unshipped_icon_key')]}, source)
            data, _, _ = pb.augment(b'{}', b'{"parser_source": {}}', folder, source.path)
            statements = json.loads(data)['RawSQL']
            self.assertEqual(statements, [f"""UPDATE "Effect" SET "IconAsset"='{asset}' WHERE "EffectId"=8321;"""])

    def test_explicit_node_icon_overrides_only_derived_attribute_icon(self):
        pb = serve.player_balance
        with tempfile.TemporaryDirectory() as folder:
            doc = pb.empty()
            doc['tables']['JobNode'] = {'7400': {'IconPng': 'Strength'}}
            (Path(folder) / pb.FILE).write_bytes(pb.encode(doc))
            payload = {'JobNode': [{'JobNodeId': 7400, 'Icon': 'Tech', 'SQL': 'update'}]}
            receipt = {'parser_source': {}, 'automatic_attribute_icons': [
                {'node_id': 7400, 'icon': 'Tech', 'previous_icon_override': None}]}
            data, _, result = pb.augment(pb.encode(payload), pb.encode(receipt), folder, serve.static_data.DEFAULT_DB)
            self.assertEqual(json.loads(data)['JobNode'], [])
            self.assertTrue(any('"IconPng"=\'Strength\'' in sql and '"JobNodeId"=7400' in sql
                                for sql in json.loads(data)['RawSQL']))
            self.assertEqual(result['manual_attribute_icon_nodes'], ['7400'])
            self.assertEqual(result['omitted_native_icon_updates'], [7400])
            # Only the independent drone tooltip bindings remain.
            bindings = pb.talent_tooltips.DRONE_TOOLTIPS
            self.assertEqual({str(r['TalentId']): r['TalentStringKey'] for r in json.loads(data)['Talent']},
                             {tid: keys[1] for tid, keys in bindings.items()})
            self.assertEqual(result['parser_source']['records'], len(bindings))
            with_cost = {'JobNode': [dict(payload['JobNode'][0], Cost=2)]}
            cost_data, _, _ = pb.augment(pb.encode(with_cost), pb.encode(receipt), folder, serve.static_data.DEFAULT_DB)
            self.assertEqual(json.loads(cost_data)['JobNode'][0]['Cost'], 2)
            self.assertNotIn('Icon', json.loads(cost_data)['JobNode'][0])
            receipt['automatic_attribute_icons'][0]['previous_icon_override'] = 'Will'
            with self.assertRaisesRegex(ValueError, 'both own'):
                pb.augment(pb.encode(payload), pb.encode(receipt), folder, serve.static_data.DEFAULT_DB)

    def test_empty_native_updates_are_refused_but_explicit_zero_is_valid(self):
        pb = serve.player_balance
        for table, key in [('JobNode','JobNodeId'), ('Talent','TalentId'),
                           ('Effect','EffectId'), ('MatrixEffect','MatrixEffectId')]:
            with self.subTest(table=table), self.assertRaisesRegex(ValueError, 'at least one field'):
                pb.validate_native_updates({table: [{key:1, '#':'comment', 'SQL':'update'}]})
        pb.validate_native_updates({'Talent':[{'TalentId':1, 'AP':0, 'SQL':'update'}]})


UI = r'''
setTimeout(function() {
 let passed=0;
 function ck(name, ok) {if(!ok) throw new Error(name);passed++;console.log('PASS '+name);}
 const schema=MODEL.schemas.find(s=>s.subsystem==='TalentsSoldier');
 SEL=MODEL.sections.find(s=>s.subsystems.includes(schema.subsystem)).id;render();
 const panel=$('#panel'), find=fn=>panel.find(fn);
 const before=JSON.stringify(buildEdits());
 const action=find(n=>n.tagName==='TR' && n.getAttribute('data-player-row')==='JobNode 7060')[0]
   .find(n=>n.tagName==='INPUT' && n.getAttribute('data-player-target')==='Talent 712.ActionId')[0];
 ck('Splatt-Patt shows Action ID by default', !!action && action.getAttribute('placeholder')==='0');
 const oldAction=action.value;
 action.value=oldAction==='5'?'0':'5';action.fire('input');
 ck('Action ID edits reach the linked talent', buildEdits().playerBalance.cells.some(c=>
   c.table==='Talent' && c.id==='712' && c.column==='ActionId' && c.value===action.value));
 action.value=oldAction;action.fire('input');
 const rows=()=>find(n=>n.tagName==='TR' && n.getAttribute('data-player-row')==='JobNode 7021');
 ck('talent and node fields share one row', rows()[0].find(n=>n.tagName==='INPUT' && n.getAttribute('data-player-target')==='JobNode 7021.BuyCost').length===1
   && rows()[0].find(n=>n.tagName==='INPUT' && /^Talent /.test(n.getAttribute('data-player-target')||'')).length>0);
 ck('talent tables use the shared grid layout', find(n=>n.tagName==='TABLE').every(n=>n.parent._cls().includes('grid-wrap')));
 ck('base talents cannot be removed', !find(n=>n.tagName==='BUTTON' && n.getAttribute('aria-label')==='Remove Job Node 7020').length);
 ck('upgrade removal is available', find(n=>n.tagName==='BUTTON' && n.getAttribute('aria-label')==='Remove Job Node 7021').length===1);
 ck('node icon and attribute effect pointer have choices', ['JobNode 7021.IconPng','JobNode 7500.NodeEffect1Id'].every(target=>
   find(n=>n.tagName==='INPUT' && n.getAttribute('data-player-target')===target && n.getAttribute('list')).length>0));
 const all=find(n=>n.tagName==='INPUT' && n.type==='checkbox' && !n.getAttribute('aria-label'))[0];
 const count=find(n=>n.tagName==='TH').length;all.checked=true;all.fire('change');
 ck('show all exposes advanced fields', find(n=>n.tagName==='TH').length>count);
 ck('view options never create edits', JSON.stringify(buildEdits())===before);
 const node=find(n=>n.tagName==='INPUT' && n.getAttribute('data-player-target')==='JobNode 7021.BuyCost')[0];
 const was=node.value;node.value=was==='17'?'18':'17';node.fire('input');
 ck('joined node edit keeps its native sheet identity', Object.values(buildEdits().overlays).some(b=>b.cells.some(c=>c.key[0]==='7021' && c.column==='BuyCost')));
 node.value=was;node.fire('input');
 const icon=find(n=>n.tagName==='INPUT' && n.getAttribute('data-player-target')==='JobNode 7021.IconPng')[0];
 const oldIcon=icon.value;icon.value='Strength';icon.fire('input');
 ck('new icon edit keeps its table and id', buildEdits().playerBalance.cells.some(c=>c.table==='JobNode' && c.id==='7021' && c.column==='IconPng'));
 icon.value=oldIcon;icon.fire('input');
 find(n=>n.tagName==='BUTTON' && n.getAttribute('aria-label')==='Remove Job Node 7021')[0].fire('click');
 ck('removal preserves the surviving upgrade rows', !rows().length && find(n=>n.getAttribute('data-player-row')==='JobNode 7022').length>0);
 ck('removal reaches the save payload', buildEdits().playerBalance.removedJobNodes.includes('7021'));
 find(n=>n.tagName==='BUTTON' && n.getAttribute('data-restore-node')==='7021')[0].fire('click');
 ck('restore returns the untouched save payload', JSON.stringify(buildEdits())===before);
 const attr=MODEL.talentBalance.pages.sol.grids.find(g=>g.title==='Attributes');
 ck('extra item carry is at the bottom of attributes', attr.rows.slice(-3).map(r=>r.id).join(',')==='7500,7501,7502');
 const previews=Object.values(MODEL.talentBalance.pages).flatMap(p=>p.grids).filter(g=>g.title==='Attributes');
 for (const [id,expected] of Object.entries(MODEL._expectedAttributeIcons || {})) {
   const grid=previews.find(g=>g.rows.some(r=>r.id===id)), row=grid.rows.find(r=>r.id===id);
   ck('export icon matches the standalone exporter for JobNode '+id, playerCell(grid,row,grid.columns[0]).base===expected);
 }
 const attrRow=attr.rows.find(r=>r.targets.exportIcon.computedIcon);
 const rule=attrRow.targets.exportIcon.computedIcon;
 const stored=JSON.stringify(W.overlays), storedPlayer=JSON.stringify(W.player);
 for (let i=0;i<rule.attributes.length;i++) for (const c of rule.attributes[i].cells)
   W.overlays[c.overlay].cells[c.row][c.ci]=i===3?'2':'0';
 render();
 let exported=()=>find(n=>n.getAttribute('data-export-icon')===attrRow.id)[0];
 ck('pending attribute changes immediately show their automatic export icon', exported().textContent===rule.attributes[3].icon);
 const editable=find(n=>n.tagName==='INPUT' && n.getAttribute('data-player-target')==='Effect '+rule.effect+'.AttStrong')[0];
 editable.value='3';editable.fire('input');
 ck('typing in an attribute refreshes the visible export icon', exported().textContent===rule.attributes[0].icon);
 const manualTarget=attrRow.targets['JobNode.IconPng'];
 if (manualTarget.overlay) W.overlays[manualTarget.overlay].cells[manualTarget.row][manualTarget.ci]='';
 W.player.tables.JobNode=W.player.tables.JobNode || {};W.player.tables.JobNode[attrRow.id]={IconPng:'ManualFixture'};
 ck('manual Workshop icons supersede automatic icons in the preview', playerCell(attr,attrRow,attr.columns[0]).base==='ManualFixture');
 delete W.player.tables.JobNode[attrRow.id];
 for (const c of rule.attributes[3].cells) W.overlays[c.overlay].cells[c.row][c.ci]='3';
 ck('tied attributes preserve the official or authored icon', playerCell(attr,attrRow,attr.columns[0]).base===attrRow.baseline.exportIcon);
 for (const a of rule.attributes) for (const c of a.cells) W.overlays[c.overlay].cells[c.row][c.ci]='0';
 ck('no positive attribute preserves the official icon', playerCell(attr,attrRow,attr.columns[0]).base===attrRow.baseline.exportIcon);
 W.overlays=JSON.parse(stored);W.player=JSON.parse(storedPlayer);render();
 ck('computed icon previews never create saved adjustments', JSON.stringify(buildEdits())===before);
 const help = panel.find(n=>n.tagName==='SUMMARY' && n.textContent==='How to edit')[0];
 ck('editing help is a disclosure beside the grid controls', !!help && !help.parent.open
   && help.parent.textContent.includes('Clear a cell to restore its baseline'));
 SEL='TalentsDronePilot';render();
 const chaff=panel.find(n=>n.getAttribute('data-player-target')==='Talent 8015.PureDamage')[0];
 ck('Drone Pilot uses the normal Talent Balance page', panel.textContent.includes('Drone Pilot') && !!chaff);
 chaff.value='65';chaff.fire('input');
 ck('Drone Pilot edits use its class sheet', W.overlays['ckf.hardmode.d/TalentModel.dp.csv'].cells.some(row=>row.includes('65')));
 SEL='TalentsFace';render();
 ck('Face uses the normal Talent Balance page', panel.textContent.includes('Insider Hustle')
   && panel.textContent.includes('Digital Coordination'));
 const locations=find(n=>n._cls().includes('pb-tree-location'));
 ck('only the three named Face attributes show shipped locations',
   locations.map(n=>[n.parent.parent.getAttribute('data-player-row'),n.textContent].join(': ')).sort().join('|')
     ==='JobNode 17100: Center branch · left side|JobNode 17260: Right branch|JobNode 17300: Center branch · right side');
 const unconnected=find(n=>n.getAttribute('data-unconnected-node')==='17304')[0];
 ck('the shipped unconnected node is labeled outside the Face grid', !!unconnected
   && unconnected.textContent.includes('Unconnected in shipped game')
   && !find(n=>n.getAttribute('data-player-row')==='JobNode 17304').length);
 const removeFace=find(n=>/^Remove Job Node \d+$/.test(n.getAttribute('aria-label') || ''))[0];
 const removedFaceId=removeFace.getAttribute('aria-label').split(' ').at(-1);
 removeFace.fire('click');
 const restore=find(n=>n.getAttribute('data-restore-node')===removedFaceId)[0];
 ck('manual removals and shipped unconnected nodes share an area', restore.parent===find(n=>n.getAttribute('data-unconnected-node')==='17304')[0].parent);
 ck('only the manually removed node is submitted', buildEdits().playerBalance.removedJobNodes.includes(removedFaceId)
   && !buildEdits().playerBalance.removedJobNodes.includes('17304'));
 restore.fire('click');
 SEL='pb:drones';render();
 const hp=panel.find(n=>n.getAttribute('data-player-target')==='DroneChassis 1.BaseHP')[0];
 const cost=panel.find(n=>n.getAttribute('data-player-target')==='DronePrebuilt 1.Cost')[0];
 ck('player drone chassis and loadouts use separate editable rows', !!hp && !!cost);
 hp.value='+11';hp.fire('input');
 cost.value='350';cost.fire('input');
 ck('drone edits keep overlapping chassis and loadout ids separate', ['DroneChassis','DronePrebuilt'].every(table=>
   buildEdits().playerBalance.cells.some(c=>c.table===table && c.id==='1')));
 console.log('Talent UI: '+passed+' passed');process.exit(0);
},0);
'''


if __name__ == '__main__':
    if '--ui' in sys.argv:
        settings = serve.load_settings()
        model = serve.App(settings, 'test-token').api_model()
        project = Path(settings.get('talentProjectDir', ''))
        if (project / 'scripts/export_talent_balance.py').is_file():
            import modkit
            exporter = modkit.load_exporter(project)
            contract = serve.modkit.parser_contract(settings['modkitProjectDir'])
            data, provenance, _ = exporter.build_export(
                Path(serve.config_dir_for(settings)) / 'ckf.hardmode.d', None, parser_config=contract)
            data, _, _ = serve.player_balance.augment(data, provenance, serve.config_dir_for(settings), serve.static_data.DEFAULT_DB)
            doc = model['playerBalance']['document']
            icons = {str(r['JobNodeId']): r['Icon'] for r in json.loads(data)['JobNode'] if 'Icon' in r}
            icons.update({rid: fields['IconPng'] for rid, fields in doc['tables'].get('JobNode', {}).items() if 'IconPng' in fields})
            attribute_ids = {r['id'] for p in model['talentBalance']['pages'].values()
                             for g in p['grids'] if g['title'] == 'Attributes' for r in g['rows']}
            model['_expectedAttributeIcons'] = {rid: icon for rid, icon in icons.items() if rid in attribute_ids}
        else:
            print('NOT RUN: standalone exporter icon comparison (Workshop repository unavailable)')
        sys.exit(serve.selftest_dom(model, UI))
    unittest.main()
