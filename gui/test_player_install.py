"""Exercise a player installation without a Workshop project or Official database."""
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import serve
import make_release as release


class PlayerInstallTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.cfg = self.root / release.CFG_NAME
        source = Path(serve.config_dir_for(serve.load_settings()))
        for name in release.cs_expected():
            dest = self.root / name
            dest.parent.mkdir(parents=True, exist_ok=True)
            if dest == self.cfg:
                template = Path(release.RELEASE_DIR) / 'ckf.hardmode.cfg.in'
                dest.write_bytes(release.render(str(template), release.csproj_version()))
            else:
                dest.write_bytes((source / name).read_bytes())
        guard = patch.object(serve.App, 'data_source', side_effect=AssertionError('database lookup'))
        guard.start()
        self.addCleanup(guard.stop)
        self.app = serve.App({'gameDir': '', 'configDirOverride': str(self.root)},
                             'test-token', player=True)

    def test_clean_install_validates_and_saves(self):
        model = self.app.api_model(editor=True)
        self.assertTrue(model['playerOnly'])
        self.assertFalse(model['deferredCatalogs'])
        self.assertFalse(model['officialDataPath'])
        self.assertEqual({s['owner'] for s in model['sections']}, {'hard-mode'})
        self.assertTrue(model['check']['ran'])
        self.assertEqual(model['check']['problems'], [])
        edits = {'cfg': {'Slices.TeamBonuses': {'value': False}}}
        before = self.cfg.read_bytes()
        check = self.app.api_validate(edits, expect=model['fingerprints'])
        self.assertTrue(check['ok'], check)
        self.assertEqual(before, self.cfg.read_bytes())
        result = self.app.api_save(edits, expect=model['fingerprints'])
        self.assertTrue(result['ok'], result)
        self.assertEqual(result['written'], [release.CFG_NAME])
        self.assertEqual(self.cfg.read_bytes(), before.replace(
            b'TeamBonuses = true', b'TeamBonuses = false'))

    def test_runtime_tuning_still_enforces_ranges(self):
        name = 'ckf.hardmode.d/difficulty.json'
        path = self.root / name
        original = path.read_bytes()

        def slider(value):
            return {'json': {name: {'scalars': {'sliderRangeMultiplier': {'value': value}}}}}

        rejected = self.app.api_save(slider(101))
        self.assertFalse(rejected['ok'], rejected)
        self.assertTrue(any(p['kind'] == 'RANGE' for p in rejected['check']['problems']))
        self.assertEqual(path.read_bytes(), original)
        result = self.app.api_save(slider(2))
        self.assertTrue(result['ok'], result)
        self.assertEqual(self.app.api_model()['values']['json'][name]['sliderRangeMultiplier']['value'], 2)

    def test_upgrade_ignores_authoring_files_and_refuses_mixed_edits(self):
        before = self.app.api_model()['fingerprints']
        leftover = self.root / serve.party_size.FILE
        leftover.write_bytes(b'invalid Workshop document')
        model = self.app.api_model()
        self.assertEqual(before, model['fingerprints'])
        self.assertEqual(model['check']['problems'], [])
        original = self.cfg.read_bytes()
        for invalid in ({'partySize': {'maximum': 3}},
                        {'cfg': {'Slices.PlayerRebalance': {'value': True}}}):
            edits = {'cfg': {'Slices.TeamBonuses': {'value': False}}}
            for key, values in invalid.items():
                edits.setdefault(key, {}).update(values)
            self.assertFalse(self.app.api_validate(edits)['ok'])
            self.assertFalse(self.app.api_save(edits, force=True)['ok'])
        self.assertEqual(original, self.cfg.read_bytes())
        self.assertEqual(leftover.read_bytes(), b'invalid Workshop document')


if __name__ == '__main__':
    unittest.main()
