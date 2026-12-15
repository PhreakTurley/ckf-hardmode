"""The main Workshop action updates every configured mod and reports partial failures."""
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import Mock, patch

import serve
import talent_catalog


class WorkshopSettingsTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory(dir=Path(__file__).resolve().parents[1])
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.home = self.root / 'profile'
        self.current = self.home / 'AppData/LocalLow/TreseBrothersGames/CyberKnightsModUploader/WorkshopContent'
        self.game = self.root / 'steamapps/common/Cyber Knights Flashpoint'
        self.legacy = self.game.parent / 'Cyber Knights Mod Uploader/WorkshopContent'
        self.settings_file = self.root / 'settings.json'
        self.projects = {'modkitProjectDir': 'TalentRebalance', 'enemyModkitProjectDir': 'EnemyDifficulty',
                         'partySizeProjectDir': 'IncreasedPartySize', 'contactBreaksProjectDir': 'FasterLimitBreaks',
                         'hireEveryoneProjectDir': 'HireEveryone'}
        self.enterContext(patch.object(Path, 'home', return_value=self.home))
        self.enterContext(patch.object(serve, 'SETTINGS_PATH', str(self.settings_file)))

    def load(self, **stored):
        self.settings_file.write_text(json.dumps({'gameDir': str(self.game), **stored}), encoding='utf-8')
        return serve.load_settings()

    def create_project(self, root, name):
        (root / name / 'upload_content').mkdir(parents=True)
        (root / (name + '.workshop.json')).write_text('{}', encoding='utf-8')

    def test_default_locations_follow_uploader_storage(self):
        self.create_project(self.legacy, 'HireEveryone')
        older = self.load()
        self.create_project(self.current, 'HireEveryone')
        current = self.load()
        for key, name in self.projects.items():
            self.assertEqual(Path(older[key]), self.legacy / name)
            self.assertEqual(Path(current[key]), self.current / name)

    def test_saved_legacy_paths_follow_moved_projects(self):
        for name in self.projects.values():
            self.create_project(self.current, name)
        settings = self.load(**{key: str(self.legacy / name) for key, name in self.projects.items()})
        for key, name in self.projects.items():
            self.assertEqual(Path(settings[key]), self.current / name)

    def test_preserves_custom_paths_and_requires_the_relocated_project(self):
        self.create_project(self.current, 'TalentRebalance')
        self.create_project(self.legacy, 'TalentRebalance')
        (self.current / 'EnemyDifficulty' / 'upload_content').mkdir(parents=True)
        custom = str(self.root / 'custom' / 'IncreasedPartySize')
        settings = self.load(modkitProjectDir=str(self.legacy / 'TalentRebalance'),
                             enemyModkitProjectDir=str(self.legacy / 'EnemyDifficulty'),
                             partySizeProjectDir=custom, hireEveryoneProjectDir='')
        self.assertEqual(Path(settings['modkitProjectDir']), self.legacy / 'TalentRebalance')
        self.assertEqual(Path(settings['enemyModkitProjectDir']), self.legacy / 'EnemyDifficulty')
        self.assertEqual(settings['partySizeProjectDir'], custom)
        self.assertEqual(settings['hireEveryoneProjectDir'], '')

    def test_talent_refresh_uses_the_installed_contract_for_relocated_projects(self):
        name = self.projects['modkitProjectDir']
        self.create_project(self.current, name)
        (self.current / 'config.json').write_bytes(b'{"stale":true}')
        engine = self.legacy.parent
        dll = engine / serve.modkit.PARSER_DLL
        dll.parent.mkdir(parents=True)
        dll.touch()
        contract = engine / serve.modkit.PARSER_SCHEMA
        contract.parent.mkdir(parents=True)
        contract.write_bytes(b'{}')
        self.enterContext(patch.object(serve.modkit, 'DEFAULT_UPLOADER_DIR', engine))
        project = self.root / 'source'
        config = self.root / 'config'
        config.mkdir()
        (config / 'ckf.hardmode.cfg').write_bytes(b'')
        settings = self.load(modkitProjectDir=str(self.legacy / name), talentProjectDir=str(project),
                             configDirOverride=str(config))
        app = serve.App(settings, 'test')
        exporter = Mock()
        exporter.expected_files.return_value = []
        exporter.build_export.return_value = (b'{"Talent":[],"JobNode":[],"Effect":[],"MatrixEffect":[]}',
                                               b'', {'parser_contract': {'sha256': serve.modkit.state(contract)[2]}})
        self.enterContext(patch.object(app, 'api_data_status', return_value={'sha256': 'db', 'path': 'data.db'}))
        self.enterContext(patch.object(serve.modkit, 'load_exporter', return_value=exporter))
        self.enterContext(patch.object(talent_catalog, 'load_stock', return_value=({'JobNodeModel': {}}, {})))

        app.refresh_talent_catalog()
        self.assertIsNone(app.catalog_error)
        self.assertEqual([call.kwargs['parser_config'] for call in exporter.build_export.call_args_list],
                         [contract, contract])

        app.catalog_sha = None
        contract.unlink()
        app.refresh_talent_catalog()
        self.assertIn(str(contract), app.catalog_error)


class WorkshopExportTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name).resolve()
        self.config = self.root / 'config'
        self.config.mkdir()
        self.settings = {'configDirOverride': str(self.config), 'talentProjectDir': str(self.root / 'talents'),
                         'enemySourceDir': str(self.root), 'officialDataPath': str(self.root / 'data.db')}
        self.keys = ('modkitProjectDir', 'enemyModkitProjectDir', 'partySizeProjectDir', 'contactBreaksProjectDir',
                     'hireEveryoneProjectDir')
        ids = []
        for index, key in enumerate(self.keys, 1):
            project = self.root / 'uploader/WorkshopContent' / key
            (project / 'upload_content').mkdir(parents=True)
            installed = self.root / 'steamapps/workshop/content/1021210' / str(index)
            installed.mkdir(parents=True)
            (project.parent / (project.name + '.workshop.json')).write_text(json.dumps(
                {'publishedfileid': str(index), 'steamModFolder': str(installed)}))
            self.settings[key] = str(project)
            ids.append('"%d" { "size" "1" }' % index)
        self.registration = self.root / 'steamapps/workshop/appworkshop_1021210.acf'
        self.registration.write_text('"AppWorkshop" { "appid" "1021210" "WorkshopItemsInstalled" { '
                                     + ' '.join(ids) + ' } }')
        self.app = serve.App(self.settings, 'test', static_source=False)
        self.baseline = self.app.current_fingerprints(str(self.config))
        self.addCleanup(patch.stopall)
        self.check = patch.object(serve, 'run_check_schema', return_value={'ran': True, 'problems': []}).start()
        self.senders = [patch.object(module, name, return_value={
            'ok': True, 'written': [key], 'installedDir': 'installed-' + key}).start()
            for module, name, key in ((serve.modkit, 'send', 'player'), (serve.enemy_armor, 'prepare', 'enemy'),
                                      (serve.party_size, 'send', 'party'), (serve.contact_limit_breaks, 'send', 'contacts'),
                                      (serve.build_hire_everyone, 'send', 'hire'))]

    def test_main_export_updates_all_configured_mods_with_their_own_destinations(self):
        result = self.app.api_workshop_export(self.baseline)
        self.assertTrue(result['ok'], result)
        self.assertEqual([r['id'] for r in result['mods']], ['player', 'enemy', 'party', 'contacts', 'hire'])
        self.assertEqual(result['written'], ['player', 'enemy', 'party', 'contacts', 'hire'])
        for sender, key in zip(self.senders, self.keys):
            sender.assert_called_once()
            self.assertIn(self.settings[key], tuple(str(arg) for arg in sender.call_args.args))
        self.assertEqual(self.senders[2].call_args.args[-1], self.baseline)
        self.assertEqual(self.senders[3].call_args.args[-1], self.baseline)
        self.assertEqual(self.senders[4].call_args.args[-1], self.baseline)

    def test_existing_projects_can_export_without_a_hire_everyone_project(self):
        self.settings.pop('hireEveryoneProjectDir')
        result = self.app.api_workshop_export(self.baseline)
        self.assertTrue(result['ok'], result)
        self.assertEqual(result['written'], ['player', 'enemy', 'party', 'contacts'])
        self.senders[4].assert_not_called()

    def test_failure_reports_successful_mods_and_still_attempts_independent_mods(self):
        self.senders[1].side_effect = ValueError('enemy parser refused')
        result = self.app.api_workshop_export(self.baseline)
        self.assertFalse(result['ok'])
        self.assertEqual([r['ok'] for r in result['mods']], [True, False, True, True, True])
        self.assertIn('enemy parser refused', result['mods'][1]['error'])
        self.assertEqual(result['written'], ['player', 'party', 'contacts', 'hire'])
        self.assertTrue(all(sender.call_count == 1 for sender in self.senders))

    def test_stale_config_and_invalid_schema_refuse_all_exports(self):
        for expected, check in (({}, {'ran': True, 'problems': []}),
                                (self.baseline, {'ran': False, 'problems': []})):
            self.check.return_value = check
            result = self.app.api_workshop_export(expected)
            self.assertFalse(result['ok'], result)
            self.assertFalse(result['mods'])
        self.assertTrue(all(not sender.called for sender in self.senders))

    def test_missing_or_duplicate_destinations_refuse_every_write(self):
        for value in ('', self.settings[self.keys[0]]):
            self.settings[self.keys[1]] = value
            result = self.app.api_workshop_export(self.baseline)
            self.assertFalse(result['ok'], result)
            self.assertFalse(result['mods'])
            self.assertTrue(all(not sender.called for sender in self.senders))

    def test_destination_change_after_an_export_blocks_remaining_writes(self):
        def changed(*_):
            self.registration.write_text(self.registration.read_text() + '\n')
            return {'ok': True, 'written': ['player']}
        self.senders[0].side_effect = changed
        result = self.app.api_workshop_export(self.baseline)
        self.assertEqual([r['ok'] for r in result['mods']], [True, False, False, False, False])
        self.assertTrue(all(not sender.called for sender in self.senders[1:]))

    def test_tuning_change_after_an_export_blocks_remaining_writes(self):
        def changed(*_):
            (self.config / serve.enemy_rules.FILE).write_bytes(b'{}')
            return {'ok': True, 'written': ['player']}
        self.senders[0].side_effect = changed
        result = self.app.api_workshop_export(self.baseline)
        self.assertEqual([r['ok'] for r in result['mods']], [True, False, False, False, False])
        self.assertTrue(all(not sender.called for sender in self.senders[1:]))


class EnemyPreparationTests(unittest.TestCase):
    def test_only_workshop_targets_receive_the_prepared_payload(self):
        import prepare_workshop as prepare
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        root = Path(temp.name)
        config = root / 'config'
        (config / 'ckf.hardmode.d').mkdir(parents=True)
        for name in ('ckf.hardmode.cfg', 'ckf.enemy-difficulty.json', 'ckf.player-balance.json'):
            (config / name).write_bytes(b'fixture')
        uploader = root / 'project'
        (uploader / 'upload_content').mkdir(parents=True)
        (root / 'project.workshop.json').write_bytes(b'{}')
        installed = root / 'workshop' / 'enemy'
        installed.mkdir(parents=True)
        sources = {'source_content/stories.manifest': b'enemy-difficulty.json',
                   'source_content/enemy-difficulty.json': b'{}'}
        files = {'data.sql': b'-- fixture', 'en-US.json': b'{}'}

        def parser(command, **kwargs):
            output = Path(command[command.index('-OutputDirectory') + 1])
            output.mkdir()
            for name, data in files.items():
                (output / name).write_bytes(data)
            return Mock(returncode=0)

        self.enterContext(patch.object(prepare, 'ROOT', root))
        self.enterContext(patch.object(prepare.guarded_handoff.steam_workshop, 'local_install_target',
                                       return_value=(installed, {})))
        self.enterContext(patch.object(prepare, 'enemy_build', return_value=(sources, {'source_inputs': {}})))
        self.enterContext(patch.object(prepare.subprocess, 'run', side_effect=parser))
        self.enterContext(patch.object(prepare, 'verify_enemy', return_value={'status': 'PASS'}))
        check = self.enterContext(patch.object(prepare, 'check_combination'))
        args = (config, root / 'data.db', root / 'modkit', uploader)
        result = prepare.prepare_enemy(*args)
        self.assertIn('NOT RUN', result['message'])
        check.assert_not_called()
        for target in (uploader / 'upload_content', installed):
            for name, data in files.items():
                self.assertEqual((target / '_data' / name).read_bytes(), data)
        player = installed.parent / dict(prepare.PACKS)['player'] / '_data/data.sql'
        player.parent.mkdir(parents=True)
        player.write_bytes(b'-- player')
        prepare.prepare_enemy(*args)
        check.assert_called_once_with(args[1], {'player': b'-- player', 'enemy': files['data.sql']})
        self.assertFalse((config / 'ckf.hardmode.rebalances').exists())


class EnemyPointerContractTests(unittest.TestCase):
    def data_with_extra_column(self, table):
        import export_enemy_difficulty as enemy
        reader = enemy.StaticData

        class ExtendedData:
            def __init__(self, *args, **kwargs):
                self.original = reader(*args, **kwargs)

            def __enter__(self):
                self.original.__enter__()
                self.schema = dict(self.original.schema)
                self.schema[table] = self.schema[table] + [(999, 'FixtureNewOfficialColumn', 'INTEGER', 0, '0', 0)]
                return self

            def __exit__(self, *args):
                return self.original.__exit__(*args)

            def __getattr__(self, name):
                return getattr(self.original, name)

        return ExtendedData

    def test_new_read_only_effect_columns_do_not_change_the_enemy_payload(self):
        import export_enemy_difficulty as enemy
        baseline, _ = enemy.build()
        with patch.object(enemy, 'StaticData', self.data_with_extra_column('Effect')):
            extended, _ = enemy.build()
        for path in ('source_content/enemy-difficulty.json', 'prepared/_data/data.sql',
                     'prepared/_data/en-US.json', 'review/column-ledger.csv'):
            self.assertEqual(extended[path], baseline[path], path)

    def test_written_table_column_disagreement_still_refuses_export(self):
        import export_enemy_difficulty as enemy
        with patch.object(enemy, 'StaticData', self.data_with_extra_column('Armor')):
            with self.assertRaisesRegex(ValueError, 'Parser/official SQL column disagreement: Armor'):
                enemy.build()


UI = r'''
setTimeout(async function() {
  let passed=0;function ck(name,ok) {if(!ok) throw new Error(name);passed++;console.log('PASS '+name);}
  const calls=[];let failEnemy=false;
  api=async function(path,body) {
    calls.push({path:path,body:body});
    return {ok:!failEnemy,mods:['Player Balance','Enemy Difficulty','Party Size Mod','Faster Contact Limit Breaks','Hire Everyone Mod'].map((title,index)=>
      ({title:title,ok:!(failEnemy && index===1),error:'enemy fixture refused'})),next:'Restart the game to test.'};
  };
  const button=$('#send-talents');
  await button.listeners.click[0]();
  ck('main button calls the combined export with current fingerprints', calls.length===1 && calls[0].path==='/api/workshop-export'
    && CKF.deepEqual(calls[0].body.fingerprints,MODEL.fingerprints));
  const status=$('#modkit-status');
  ck('success lists all installed mods', ['Player Balance','Enemy Difficulty','Party Size Mod','Faster Contact Limit Breaks','Hire Everyone Mod'].every(title=>
    status.textContent.includes(title+': prepared and installed locally.')));
  failEnemy=true;await button.listeners.click[0]();
  ck('partial failure names the failed mod and preserves success receipts', status.textContent.includes('Enemy Difficulty: failed: enemy fixture refused')
    && status.textContent.includes('Player Balance: prepared and installed locally.') && status.textContent.includes('finished with failures'));
  ck('button is re-enabled after the export', !button.disabled);
  console.log('Workshop export UI: '+passed+' passed');process.exit(0);
},0);
'''


if __name__ == '__main__':
    if '--ui' in sys.argv:
        sys.exit(serve.selftest_dom(serve.App(serve.load_settings(), 'test').api_model(), UI))
    unittest.main()
