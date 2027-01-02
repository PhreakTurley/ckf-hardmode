"""Mod ownership, retained headings, and shared-weapon navigation policy."""
from collections import Counter
import copy
from pathlib import Path
import tempfile
import sys
import unittest

import navigation
import serve
import enemy_rules
import player_balance
import static_data


class NavigationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.settings = serve.load_settings()
        cls.model = serve.App(cls.settings, 'test-token').api_model()
        cls.original = player_balance.catalog(serve.config_dir_for(cls.settings), cls.settings.get('officialDataPath'))

    def test_section_owners_follow_the_implementation_that_uses_them(self):
        expected = {'EnemyArmor': 'enemy-balance', 'General': 'hard-mode'}
        retired = {s['subsystem'] for s in serve.load_schemas() if s.get('retiredGate')}
        for schema in self.model['schemas']:
            if schema['subsystem'] in retired:
                self.assertTrue(schema['subsystem'].startswith('Talents'))
                self.assertNotIn('enable', schema)
                self.assertFalse(any(f['in']=='cfg' for f in schema['fields']))
        for section in self.model['sections']:
            for subsystem in section['subsystems']:
                self.assertEqual(section['owner'], 'player-balance' if subsystem.startswith('Talents') else expected.get(subsystem, 'hard-mode'))
        with self.assertRaisesRegex(ValueError, 'Split the mixed-mod'):
            navigation.section_owner({'id':'mixed', 'subsystems':['EnemyArmor', 'Fatigue']})

    def test_dead_air_is_a_hard_mode_bug_fix(self):
        section, = [s for s in self.model['sections'] if 'DeadAirBioScan' in s['subsystems']]
        self.assertEqual((section['owner'], section['group']), ('hard-mode', 'fixes'))

    def test_deck_armor_is_a_hard_mode_bug_fix(self):
        section, = [s for s in self.model['sections'] if 'MatrixDeckArmor' in s['subsystems']]
        self.assertEqual((section['owner'], section['group']), ('hard-mode', 'fixes'))

    def test_plugin_switches_ship_independently_of_workshop(self):
        schemas = serve.load_schemas()
        declared = {field['path']: field['default'] for schema in schemas
                    if not schema.get('retiredGate') for field in schema['fields']
                    if field['in'] == 'cfg'}
        enabled = {'General.Enabled', 'Slices.ContactLimitBreaks', 'Slices.CyberwareMarket', 'Slices.Difficulty', 'Slices.EnemyAI',
                   'Slices.DeadAirBioScan', 'Slices.EnemyPatrol', 'Slices.FieldOpsUpgradeBadges', 'Slices.MatrixLockdown',
                   'Slices.MatrixApCarryover', 'Slices.MatrixDeckArmor', 'Slices.MatrixConversations',
                   'Slices.MatrixPowerBadge', 'Slices.MobileSupport', 'Slices.PetRecovery', 'Slices.Pindrop',
                   'Slices.DroneHearing', 'Slices.DroneFlight', 'Slices.WallMarker', 'Slices.TurnBonuses', 'Slices.HuntRetry',
                   'Slices.TeamBonuses', 'Slices.WitnessReports', 'Slices.FileSetDefaults'}
        self.assertEqual({key for key, value in declared.items() if value}, enabled)
        self.assertEqual({s['enable']['cfg'] for s in self.model['schemas'] if s.get('enable')},
                         set(declared))
        template = Path(__file__).resolve().parents[1] / 'release' / 'ckf.hardmode.cfg.in'
        with tempfile.TemporaryDirectory() as temp:
            root = Path(serve._sandbox(serve.config_dir_for(self.settings), str(Path(temp) / 'config')))
            cfg = root / 'ckf.hardmode.cfg'
            cfg.write_bytes(template.read_bytes())
            app = serve.App({'gameDir': '', 'configDirOverride': str(root),
                             'officialDataPath': str(root / 'missing.db')}, 'test-token')
            model = app.api_model(editor=True)
            self.assertTrue(model['check']['ran'])
            self.assertEqual(model['check']['problems'], [])
            values = model['values']['cfg']
            self.assertEqual({k: v['value'] for k, v in values.items() if v['present']}, declared)

            def snapshot():
                return {p: p.read_bytes() for p in root.rglob('*') if p.is_file()}

            before = snapshot()
            result = app.api_save({'cfg': {'Slices.TeamBonuses': {'value': False}}},
                                  expect=model['fingerprints'])
            self.assertTrue(result['ok'], result)
            before[cfg] = before[cfg].replace(b'TeamBonuses = true', b'TeamBonuses = false')
            self.assertEqual(snapshot(), before)
            after = app.api_model(editor=True)['values']['cfg']
            self.assertTrue(after['Slices.EnemyAI']['value'])
            self.assertFalse(after['Slices.TeamBonuses']['value'])
            self.assertTrue(after['Slices.MatrixConversations']['value'])
            current = app.api_model(editor=True)
            result = app.api_save({'cfg': {'Slices.MatrixConversations': {'value': False}}},
                                  expect=current['fingerprints'])
            self.assertTrue(result['ok'], result)
            before[cfg] = before[cfg].replace(b'MatrixConversations = true', b'MatrixConversations = false')
            self.assertEqual(snapshot(), before)
            current = app.api_model(editor=True)
            result = app.api_save({'cfg': {'Slices.CyberwareMarket': {'value': False}}},
                                  expect=current['fingerprints'])
            self.assertTrue(result['ok'], result)
            before[cfg] = before[cfg].replace(b'CyberwareMarket = true', b'CyberwareMarket = false')
            self.assertEqual(snapshot(), before)

    def test_partition_preserves_every_record_and_its_metadata(self):
        def records(pages):
            return Counter((g.get('key'), g['table'], r['id'], repr(r))
                           for p in pages for g in p['grids'] for r in g['rows'])
        partitioned = navigation.catalog_pages(self.original['pages'])
        self.assertEqual(records(self.original['pages']), records(partitioned))
        enemy_rules.decorate(partitioned)
        self.assertEqual(records(partitioned), records(self.model['playerBalance']['pages']))
        self.assertEqual({p['title'] for p in self.original['pages']},
                         {p['title'] for p in self.model['playerBalance']['pages']})
        self.assertEqual(len({p['id'] for p in self.model['playerBalance']['pages']}),
                         len(self.model['playerBalance']['pages']))

    def test_enemy_rules_and_protected_hard_mode_rows_are_separated(self):
        pages = self.model['playerBalance']['pages']
        enemy = next(p for p in pages if p['id']=='enemy-balance-rules')
        self.assertEqual(enemy['owner'], 'enemy-balance')
        self.assertEqual({r['id'] for g in enemy['grids'] for r in g['rows']}, player_balance.ENEMY_RULES)
        for page in pages:
            for grid in page['grids']:
                for row in grid['rows']:
                    if row.get('owner'):
                        self.assertEqual(page['owner'], navigation.ROW_OWNERS[row['owner']])
        self.assertTrue(any(p['id']=='hard-mode-traits' for p in pages))

    def test_actual_shared_weapons_are_present_only_under_player_balance(self):
        with static_data.StaticData(self.settings.get('officialDataPath')) as source:
            enemy_ids={r['WeaponTypeId'] for r in source.read('MonsterTypeModel')[1]}
        weapon_pages=[p for p in self.model['playerBalance']['pages'] if any(g['table']=='Weapon' for g in p['grids'])]
        shared={r['id'] for p in weapon_pages for g in p['grids'] if g['table']=='Weapon' for r in g['rows']} & enemy_ids
        self.assertTrue(shared, 'The shared-weapon check needs actual overlap with enemy references.')
        self.assertTrue(all(p['owner']=='player-balance' for p in weapon_pages))

    def test_weapon_rows_cannot_be_routed_to_an_enemy_category(self):
        pages=[{'id':'weapon','title':'Weapons','group':'Weapons','grids':[
            {'table':'Weapon','columns':[],'rows':[{'id':'1','owner':'Enemy Balance'}]}]}]
        before=copy.deepcopy(pages)
        result=navigation.catalog_pages(pages)
        self.assertEqual(result[0]['owner'], 'player-balance')
        self.assertEqual(pages, before)


UI = r'''
setTimeout(function () {
  let passed=0;
  function ck(name,ok) {if (!ok) throw new Error(name);passed++;console.log('PASS '+name);}
  function owner(id) {return $('#index').find(n=>n.attrs['data-mod-owner']===id)[0];}
  const owners=$('#index').find(n=>!!n.attrs['data-mod-owner']);
  ck('each owning mod has one separate container', owners.length===MODEL.modOwners.length
    && MODEL.modOwners.every(o=>owners.filter(n=>n.attrs['data-mod-owner']===o.id).length===1));
  ck('owning mods are never nested inside each other', owners.every(o=>!o.find(n=>n!==o && !!n.attrs['data-mod-owner']).length));
  for (const section of MODEL.sections) {
    ck(section.title+' is under its owning mod', owner(section.owner).find(n=>n.attrs['data-section-id']===section.id).length===1);
  }
  for (const page of MODEL.playerBalance.pages) {
    ck(page.title+' catalog is under '+page.owner, owner(page.owner).find(n=>n.attrs['data-player-page']===page.id).length===1);
  }
  ck('Player Balance retains Talent Balance', owner('player-balance').find(n=>n.attrs['data-native-group']==='talent-balance').length===1);
  ck('Enemy Gear belongs only to Workshop', owner('enemy-balance').find(n=>n.attrs['data-native-group']==='enemy-gear').length===1
    && !owner('hard-mode').find(n=>n.attrs['data-native-group']==='enemy-gear').length);
  ck('BepInEx has its own groups and no bundled mods', ['combat','fixes','crew','missions','advanced'].every(g=>owner('hard-mode').find(n=>n.attrs['data-native-group']===g).length===1)
    && !owner('hard-mode').find(n=>n.attrs['data-native-group']==='bundled-rebalances').length);
  ck('platforms are named once', $('#index').find(n=>n.attrs['data-platform']).map(n=>n.textContent).join('|')==='BepInEx|Workshop');
  ck('Workshop mods have no plugin toggles', owners.filter(o=>o!==owner('hard-mode')).every(o=>!o.find(n=>n.tagName==='INPUT').length));
  ck('Workshop export tools stay off the plugin page',$('#modkit-export').hidden);
  const features=()=>$('#panel').find(n=>!!n.attrs['data-feature']);
  const feature=k=>features().find(n=>n.attrs['data-feature']===k).find(n=>n.tagName==='INPUT')[0];
  ck('all individual features are on the master page',features().length===MODEL.schemas.filter(s=>s.enable && s.enable.cfg!==MODEL.masterKey && !s.subsystem.endsWith('Fixture')).length);
  const market=feature('CyberwareMarket').checked;
  feature('CyberwareMarket').checked=!market;feature('CyberwareMarket').fire('change');
  ck('Cyberware Market toggles independently',feature('CyberwareMarket').checked!==market
     && dirtyPaths().join()==='Slices.CyberwareMarket');
  feature('CyberwareMarket').checked=market;feature('CyberwareMarket').fire('change');
  const contactFix=feature('ContactLimitBreaks');
  const oldFix=contactFix.checked;
  contactFix.checked=!oldFix;contactFix.fire('change');
  ck('contact limit breaks toggle independently',contactFix.checked!==oldFix
     && dirtyPaths().join()==='Slices.ContactLimitBreaks');
  contactFix.checked=oldFix;contactFix.fire('change');
  const armor=feature('MatrixDeckArmor');
  const oldArmor=armor.checked;
  armor.checked=!oldArmor;armor.fire('change');
  ck('Deck Armor toggles independently',feature('MatrixDeckArmor').checked!==oldArmor
     && dirtyPaths().join()==='Slices.MatrixDeckArmor');
  armor.checked=oldArmor;armor.fire('change');
  const conversations=feature('MatrixConversations').checked;
  feature('MatrixConversations').checked=!conversations;feature('MatrixConversations').fire('change');
  ck('Matrix conversations toggle independently',feature('MatrixConversations').checked!==conversations
     && dirtyPaths().join()==='Slices.MatrixConversations');
  feature('MatrixConversations').checked=conversations;feature('MatrixConversations').fire('change');
  const before=feature('TeamBonuses').checked;
  const ai=feature('EnemyAI').checked;
  feature('TeamBonuses').checked=!before;feature('TeamBonuses').fire('change');
  ck('team bonuses toggle independently of guard AI',feature('EnemyAI').checked===ai && feature('TeamBonuses').checked!==before
     && dirtyPaths().join()==='Slices.TeamBonuses');
  feature('TeamBonuses').checked=before;feature('TeamBonuses').fire('change');
  const switchTo=name=>$('#index').find(n=>n.attrs['data-platform']===name)[0].fire('click');
  switchTo('Workshop');
  ck('Workshop shows only Workshop owners and the export tools',owner('hard-mode').hidden && !owner('player-balance').hidden && !$('#modkit-export').hidden);
  switchTo('BepInEx');
  ck('BepInEx returns to the feature list',!owner('hard-mode').hidden && owner('player-balance').hidden && features().length>0);
  ck('shared weapons have no enemy sidebar entries', !owner('enemy-balance').find(n=>String(n.attrs['data-player-page'] || '').startsWith('weapon-')).length);
  const page=MODEL.playerBalance.pages.find(p=>p.owner==='player-balance' && p.id.startsWith('weapon-'));
  const item=owner('player-balance').find(n=>n.attrs['data-player-page']===page.id)[0];
  const link=item.find(n=>n.tagName==='A')[0];
  ck('Hard Mode page names are real links separate from their gate controls',
    owner('hard-mode').find(n=>n.attrs['data-section-id']).every(n=>n.children[0].tagName==='A'
      && n.children[0].getAttribute('href') && !n.children[0].find(c=>c.tagName==='INPUT').length));
  ck('catalog page has a URL that can be opened directly', link.getAttribute('href')===selectionURL('pb:'+page.id));
  link.fire('click');
  ck('Workshop pages expose export tools',!$('#modkit-export').hidden);
  ck('regrouped links still select their existing editing page', SEL==='pb:'+page.id && $('#panel').textContent.includes(page.title));
  owner('player-balance').open=false;owner('player-balance').fire('toggle');render();
  ck('mod folding survives a render', !owner('player-balance').open);
  owner('player-balance').open=true;owner('player-balance').fire('toggle');render();
  ck('mod can be reopened without changing the selected page', owner('player-balance').open && SEL==='pb:'+page.id);
  ck('navigation introduced no pending edits', dirtyPaths().length===0);
  console.log('Mod-owned sidebar: '+passed+' passed');process.exit(0);
},0);
'''

if __name__ == '__main__':
    if '--ui' in sys.argv:
        sys.exit(serve.selftest_dom(serve.App(serve.load_settings(),'test-token').api_model(), UI))
    unittest.main()
