"""Enemy armor ownership, clone inheritance, guarded edits and rendered controls."""
import csv
import io
from pathlib import Path
import sys
import tempfile
import unittest

import serve
import enemy_armor as armor


class ArmorTests(unittest.TestCase):
    def test_prepare_rebuilds_roster_before_the_guarded_enemy_export(self):
        from subprocess import CompletedProcess
        from unittest.mock import patch
        root = self.config / 'tools'
        for name in ('scripts/prepare_workshop.py', 'ckf-enemy-scaling/scripts/build_overlays.py'):
            path = root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text('# fixture')
        replies = [CompletedProcess([], 0, 'roster prepared', ''),
                   CompletedProcess([], 0, 'CKF_ENEMY_PREPARED {"ok":true,"installedDir":"fixture"}\n', '')]
        with patch.object(armor, 'validate'), patch.object(armor.shutil, 'which', return_value=sys.executable), \
                patch.object(armor.subprocess, 'run', side_effect=replies) as run:
            result = armor.prepare(self.config, 'selected.db', root, self.config / 'mod')
        self.assertTrue(result['ok'])
        first, second = [call.args[0] for call in run.call_args_list]
        self.assertEqual(Path(first[1]).resolve(), (root / 'ckf-enemy-scaling/scripts/build_overlays.py').resolve())
        self.assertEqual(first[2:], ['--data', 'selected.db'])
        self.assertIn('--enemy-only', second)
        self.assertIn('selected.db', second)

    def test_failed_roster_preparation_cannot_reach_the_install_step(self):
        from subprocess import CompletedProcess
        from unittest.mock import patch
        root = self.config / 'tools'
        for name in ('scripts/prepare_workshop.py', 'ckf-enemy-scaling/scripts/build_overlays.py'):
            path = root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text('# fixture')
        with patch.object(armor, 'validate'), patch.object(armor.shutil, 'which', return_value=sys.executable), \
                patch.object(armor.subprocess, 'run', return_value=CompletedProcess([], 1, '', 'roster input changed')) as run:
            with self.assertRaisesRegex(ValueError, 'Roster preparation failed: roster input changed'):
                armor.prepare(self.config, 'selected.db', root, self.config / 'mod')
        self.assertEqual(run.call_count, 1)

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.config = Path(self.temp.name)
        (self.config / 'ckf.hardmode.d').mkdir()
        self.path = self.config / armor.SHEET
        self.raw = (b'ArmorId,_clone,_serveOn,BallisticArmor,_comment\r\n'
                    b'22000,,,45,source adjustment\r\n'
                    b'990001,22000,never,,fixture clone\r\n')
        self.path.write_bytes(self.raw)
        (self.config / armor.MONSTERS).write_bytes(b'MonsterTypeId,ArmorTypeId\n1,990001\n1100,22511\n1160,22511\n')

    def test_validation_uses_replaced_assignments_and_reports_unmodified_native_defects(self):
        view = armor.validate(self.config, serve.static_data.DEFAULT_DB)
        self.assertEqual(view['unresolvedAssignments'], [])
        (self.config / armor.MONSTERS).write_bytes(b'MonsterTypeId,ArmorTypeId\n1,990001\n')
        view = armor.model(self.config, serve.static_data.DEFAULT_DB, {})
        self.assertIn({'monsterId':'1100', 'name':'Hover Tank', 'powerLevel':'1', 'armorId':'22510'},
                      view['unresolvedAssignments'])
        with self.assertRaisesRegex(ValueError, 'MonsterType 1100 -> Armor 22510'):
            armor.validate(self.config, serve.static_data.DEFAULT_DB)

    def test_proposed_missing_pointer_is_refused_before_save(self):
        proposed = {armor.MONSTERS:b'MonsterTypeId,ArmorTypeId\n1100,999999\n'}
        with self.assertRaisesRegex(ValueError, 'MonsterType 1100 -> Armor 999999'):
            armor.validate(self.config, serve.static_data.DEFAULT_DB, proposed)

    def test_unused_marker_tracks_effective_assignments_and_player_references(self):
        with serve.static_data.StaticData() as source:
            stock = {r['ArmorId']:r for r in source.read('ArmorModel')[1]}
            enemy_ids = {r['ArmorTypeId'] for r in source.read('MonsterTypeModel')[1]}
            player_id = next(rid for rid in armor.player_references(source, stock) if rid not in enemy_ids)
        self.path.write_bytes(self.raw + ('990002,22000,never,,unused clone\r\n'
                                         + player_id + ',,,,player armor\r\n').encode())
        view = armor.validate(self.config, serve.static_data.DEFAULT_DB)
        rows = {r['id']:r for r in view['page']['grids'][0]['rows']}
        self.assertFalse(rows['990001']['unused'])
        self.assertTrue(rows['990002']['unused'])
        self.assertFalse(rows[player_id]['unused'])
        proposed = {armor.MONSTERS:b'MonsterTypeId,ArmorTypeId\n1,990002\n1100,22511\n1160,22511\n'}
        view = armor.validate(self.config, serve.static_data.DEFAULT_DB, proposed)
        rows = {r['id']:r for r in view['page']['grids'][0]['rows']}
        self.assertTrue(rows['990001']['unused'])
        self.assertFalse(rows['990002']['unused'])

    def test_authored_names_use_the_effective_level_and_natural_sort(self):
        self.path.write_bytes(b'ArmorId,_clone,PowerLevel\n990001,135,9\n990002,135,10\n22104,,5\n')
        view = armor.validate(self.config, serve.static_data.DEFAULT_DB)
        rows = {r['id']:r for r in view['page']['grids'][0]['rows']}
        with serve.static_data.StaticData() as source:
            donor = source.locale['ArmorName.135']
        self.assertEqual(rows['990001']['name'], donor + ' (PL 9)')
        self.assertEqual(rows['990002']['name'], donor + ' (PL 10)')
        self.assertEqual(rows['22104']['name'], 'Sniper Guard (PL 5)')
        order = [r['id'] for r in view['page']['grids'][0]['rows']]
        self.assertLess(order.index('990001'), order.index('990002'))

    def test_clones_inherit_the_authored_source_and_keep_distinct_identity(self):
        view = armor.model(self.config, serve.static_data.DEFAULT_DB, {})
        self.assertIsNone(view['error'])
        rows = {r['id']: r for r in view['page']['grids'][0]['rows']}
        self.assertEqual(rows['990001']['cloneOf'], '22000')
        self.assertEqual(rows['990001']['baseline']['BallisticArmor'], '45')
        self.assertEqual(rows['990001']['targets']['BallisticArmor']['id'], '990001')
        self.assertIsNone(rows['22000']['cloneOf'])

    def test_noop_preserves_original_bytes(self):
        self.assertEqual(armor.apply_edits(self.config, serve.static_data.DEFAULT_DB, []), {})
        self.assertEqual(armor.apply_edits(self.config, serve.static_data.DEFAULT_DB,
            [{'id':'22000','column':'BallisticArmor','value':'45'}]), {})
        self.assertEqual(self.path.read_bytes(), self.raw)

    def test_clear_and_zero_are_distinct_and_clone_controls_survive(self):
        for value in ('', '0'):
            result = armor.apply_edits(self.config, serve.static_data.DEFAULT_DB,
                [{'id':'22000','column':'BallisticArmor','value':value}])
            rows = list(csv.DictReader(io.StringIO(result[armor.SHEET].decode())))
            self.assertEqual(rows[0]['BallisticArmor'], value)
            self.assertEqual(rows[1]['_clone'], '22000')
            self.assertEqual(rows[1]['_serveOn'], 'never')
            self.assertEqual(rows[1]['_comment'], 'fixture clone')
            self.assertEqual(self.path.read_bytes(), self.raw)

    def test_reset_all_clone_fields_preserves_its_definition_and_inheritance(self):
        self.path.write_bytes(self.raw.replace(b'never,,fixture clone', b'never,0,fixture clone'))
        view = armor.validate(self.config, serve.static_data.DEFAULT_DB)
        result = armor.apply_edits(self.config, serve.static_data.DEFAULT_DB,
            [{'id':'990001', 'column':column, 'value':''} for column in view['values']['990001']])
        rows = {r['ArmorId']:r for r in csv.DictReader(io.StringIO(result[armor.SHEET].decode()))}
        self.assertEqual(rows['990001'], {'ArmorId':'990001', '_clone':'22000', '_serveOn':'never',
                                         'BallisticArmor':'', '_comment':'fixture clone'})
        self.assertEqual(rows['22000']['BallisticArmor'], '45')
        refreshed = armor.validate(self.config, serve.static_data.DEFAULT_DB, result)
        clone = next(r for r in refreshed['page']['grids'][0]['rows'] if r['id']=='990001')
        self.assertEqual(clone['cloneOf'], '22000')
        self.assertEqual(clone['baseline']['BallisticArmor'], '45')

    def test_extra_column_can_be_added_to_existing_legacy_override(self):
        result = armor.apply_edits(self.config, serve.static_data.DEFAULT_DB,
            [{'id':'22000','column':'PhysicalArmor','value':'37'}])
        rows = {r['ArmorId']:r for r in csv.DictReader(io.StringIO(result[armor.SHEET].decode()))}
        self.assertEqual(rows['22000']['PhysicalArmor'], '37')
        self.assertEqual(rows['990001']['_clone'], '22000')

    def test_shipped_references_are_read_only_with_or_without_empty_saved_row(self):
        self.path.write_bytes(self.raw + b'18,,,,\r\n')
        view = armor.validate(self.config, serve.static_data.DEFAULT_DB)
        rows = {r['id']: r for r in view['page']['grids'][0]['rows']}
        for rid in ('18', '22001'):
            with self.subTest(rid=rid):
                self.assertTrue(rows[rid]['readOnly'])
                self.assertNotIn(rid, view['values'])
                with self.assertRaisesRegex(ValueError, 'Not an editable enemy armor cell'):
                    armor.apply_edits(self.config, serve.static_data.DEFAULT_DB,
                        [{'id':rid, 'column':'BallisticArmor', 'value':'47'}])
        self.assertEqual(self.path.read_bytes(), self.raw + b'18,,,,\r\n')

    def test_controls_nonintegers_and_unknown_targets_are_refused(self):
        for rid, column, value in [('990001','_clone','22001'), ('990001','PhysicalArmor','NaN'),
                                    ('990001','PhysicalArmor','3.5'), ('999999','PhysicalArmor','1')]:
            with self.subTest(column=column, value=value), self.assertRaises(ValueError):
                armor.apply_edits(self.config, serve.static_data.DEFAULT_DB,
                    [{'id':rid,'column':column,'value':value}])

    def test_ambiguous_parked_source_is_refused(self):
        self.path.with_suffix('.csv.disabled').write_bytes(self.raw)
        self.assertIn('Expected one active or parked', armor.model(self.config, serve.static_data.DEFAULT_DB, {})['error'])

    def test_shared_player_marker_uses_positive_table_scoped_references(self):
        with serve.static_data.StaticData() as source:
            stock = {r['ArmorId']:r for r in source.read('ArmorModel')[1]}
            refs = armor.player_references(source, stock)
            pets = source.read('DronePrebuiltModel')[1]
            pet = next(r for r in pets if r['Armor'] in stock)
            self.assertTrue(any('PetPrebuilt '+pet['DroneType'] in x for x in refs[pet['Armor']]))

    def test_save_uses_the_shared_overlay_and_refuses_stale_armor_bytes(self):
        settings = serve.load_settings()
        config = Path(serve._sandbox(serve.config_dir_for(settings), str(self.config / 'full-config')))
        app = serve.App({'gameDir':'', 'configDirOverride':str(config), 'stripReadme':False,
                         'officialDataPath':str(serve.static_data.DEFAULT_DB)}, 'test')
        model = app.api_model()
        view = model['enemyArmor']
        clone = next(r for r in view['page']['grids'][0]['rows'] if r['cloneOf'])
        previous = view['values'][clone['id']]['BallisticArmor']
        change = {'enemyArmor': {'databaseSha':view['database']['sha256'], 'cells':[
            {'id':clone['id'], 'column':'BallisticArmor', 'value':'47' if previous!='47' else '48'}]}}
        result = app.api_save(change, expect=model['fingerprints'])
        self.assertTrue(result['ok'], result)
        self.assertEqual(result['written'], [view['path']])
        refreshed = app.api_model()
        path = config / view['path']
        external = path.read_bytes() + b'# another editor changed this file\n'
        path.write_bytes(external)
        refused = app.api_save(change, expect=refreshed['fingerprints'])
        self.assertFalse(refused['ok'])
        self.assertIn(view['path'], refused['stale'])
        self.assertEqual(path.read_bytes(), external)


UI = r'''
setTimeout(function() {
 let passed=0;function ck(name,ok) {if(!ok) throw new Error(name);passed++;console.log('PASS '+name);}
 SEL=MODEL.enemyArmor.sectionId;render();
 const panel=$('#panel'), find=fn=>panel.find(fn), page=MODEL.enemyArmor.page;
 ck('enemy armor has a dedicated navigation section', MODEL.sections.some(s=>s.id===SEL && s.title==='Enemy Armors'));
 ck('clones have an explicit visible identity', find(n=>n._cls().includes('pb-clone') && /Clone \d+ \(from \d+\)/.test(n.textContent)).length>0);
 const armorRows=()=>find(n=>n.getAttribute('data-player-row')?.startsWith('Armor '));
 ck('all armor rows are in one table without pagination', find(n=>n.tagName==='TABLE').length===1 &&
    armorRows().length===page.grids[0].rows.length && !find(n=>n.tagName==='BUTTON' && n.textContent==='Next').length);
 const shipped=page.grids[0].rows.find(r=>r.id==='18');
 const shippedRow=armorRows().find(n=>n.getAttribute('data-player-row')==='Armor 18');
 ck('shipped armor displays values without edit controls', shipped.readOnly &&
    shippedRow.find(n=>n.tagName==='TD' && n.title==='Shipped armor reference').length>0 &&
    !shippedRow.find(n=>n.tagName==='INPUT').length);
 const search=find(n=>n.tagName==='INPUT' && n.getAttribute('type')==='search')[0];
 search.value='Clone';search.fire('input');
 ck('armor search keeps every match in the same table', armorRows().length===page.grids[0].rows.filter(r=>r.cloneOf).length &&
    !find(n=>n.tagName==='BUTTON' && n.textContent==='Next').length);
 search.value='';search.fire('input');
 const unused=page.grids[0].rows.find(r=>r.unused), used=page.grids[0].rows.find(r=>!r.unused);
 ck('unused armor has a visible disclaimer', find(n=>n._cls().includes('pb-unused') && n.textContent==='Unused armor').length>0);
 const unchanged=JSON.stringify(buildEdits());
 const hide=find(n=>n.tagName==='INPUT' && n.getAttribute('aria-label')==='Hide unused armor')[0];
 hide.checked=true;hide.fire('change');
 ck('hide unused removes unused rows and retains used armor', !find(n=>n.getAttribute('data-player-row')==='Armor '+unused.id).length && find(n=>n.getAttribute('data-player-row')==='Armor '+used.id).length>0);
 ck('hiding rows does not change tuning', JSON.stringify(buildEdits())===unchanged);
 hide.checked=false;hide.fire('change');
 ck('unchecking restores unused rows', find(n=>n.getAttribute('data-player-row')==='Armor '+unused.id).length>0);
 const before=JSON.stringify(W.player), clone=page.grids[0].rows.find(r=>r.cloneOf);
 const input=find(n=>n.tagName==='INPUT' && n.getAttribute('data-player-target')==='Armor '+clone.id+'.BallisticArmor')[0];
 const previous=input.value;input.value=previous==='47'?'48':'47';input.fire('input');
 ck('armor edits enter their own save block', buildEdits().enemyArmor.cells.some(c=>c.id===clone.id && c.column==='BallisticArmor'));
 ck('armor editing does not change player tuning', JSON.stringify(W.player)===before);
 ck('unsaved edits block package preparation', find(n=>n.getAttribute('id')==='prepare-enemy')[0].disabled);
 input.value=previous;input.fire('input');
 ck('restoring an armor value clears its pending edit', !enemyArmorChanges().cells.length);
 const row=page.grids[0].rows[0];row.playerUse=true;row.acquisition=['Fixture positive player reference'];render();
 ck('shared armor declares its player use', find(n=>n._cls().includes('pb-enemy') && n.textContent==='Also used by players').length>0);
 const all=find(n=>n.tagName==='INPUT' && n.type==='checkbox')[0];all.checked=true;all.fire('change');
 ck('advanced armor columns remain available', find(n=>n.tagName==='INPUT' && /\.ServiceOptionId$/.test(n.getAttribute('data-player-target') || '')).length>0);
 console.log('Enemy armor UI: '+passed+' passed');process.exit(0);
},0);
'''

if __name__ == '__main__':
    if '--ui' in sys.argv:
        sys.exit(serve.selftest_dom(serve.App(serve.load_settings(),'test').api_model(), UI))
    unittest.main()
