"""Talent localization for the editor preview and Player Balance export."""

import re


SPLATT_PATT = '712'
SPLATT_PATT_KEY = 'Job.Talents.Active.AttackFullAutoArc'
LIGHTFOOT_KEY = 'Job.Talents.Active.SilentMove'
PLAYER_POWER_STORY_KEY = 'PlayerPower'
PLAYER_POWER_START_ID = 559000
WORKSHOP_PREFIX = f'Job.Talents.Active.{PLAYER_POWER_STORY_KEY}.'
DRONE_TOOLTIPS = {
    '89015': ('Job.Talents.Active.EnemyDebuff.DroneJam', WORKSHOP_PREFIX + 'TsunamiUplink'),
    '89016': ('Job.Talents.Active.Cyber.HideBuff', WORKSHOP_PREFIX + 'CloakFieldEmitter'),
    '89132': ('Jobs.Talents.Active.FriendBuff.HealingThrown', WORKSHOP_PREFIX + 'StimMistDispenser'),
    '89142': ('Job.Talents.Active.FriendWithHealing.PetDrone', WORKSHOP_PREFIX + 'DroneRepair'),
    '89146': ('Jobs.Talents.Tokens.DebuffZone.ShockMine', WORKSHOP_PREFIX + 'ShockMine'),
    '89147': ('Jobs.Talents.Tokens.DebuffZone.ShockMine', WORKSHOP_PREFIX + 'ShockMine'),
    '89205': ('Job.Talents.Active.SelfBuffReduceHP', 'Job.Talents.Active.SelfBuff'),
    '89323': ('Job.Talents.Active.FriendWithHealing.PetDrone', WORKSHOP_PREFIX + 'DroneRepair'),
    '89331': ('Job.Talents.Active.SelfBuffReduceHP', 'Job.Talents.Active.SelfBuff'),
}
DRONE_DESCRIPTIONS = {
    WORKSHOP_PREFIX + 'TsunamiUplink': (
        'Jam an enemy drone within {3} and apply {1} for {15}up to {0} Turns{16}. '
        'Jamming stops it from instantly reporting its own death and blocks teammate detection while it is Unaware or Suspicious. '
        'Cancels enemy Overwatch.'),
    WORKSHOP_PREFIX + 'CloakFieldEmitter': (
        'Engage {9} to become undetectable by sight and sound and gain {1} for {15}up to {0} Turns{16}. '
        'Moving or attacking ends the effect. Does not trigger Overwatch.'),
    WORKSHOP_PREFIX + 'StimMistDispenser': (
        'Throw a stim mist canister within {3}. Teammates within {4} of the impact gain {1} '
        'for {15}up to {0} Turns{16}.'),
    WORKSHOP_PREFIX + 'DroneRepair': 'Repair one of your drones within {3}. {7} immediately.',
    WORKSHOP_PREFIX + 'ShockMine': (
        'Throw a {9} within {3}. The first enemy to enter its {4} radius loses Overwatch and is debuffed with {1}.'),
}
TRAP_TOOLTIPS = {
    '20705': ('Jobs.Talents.Tokens.DamageZone.Mine.Shred', WORKSHOP_PREFIX + 'TripwireCharge'),
    '16005': ('Jobs.Talents.Tokens.DebuffZone.Detonation', WORKSHOP_PREFIX + 'Detonation'),
    '89325': ('Jobs.Talents.Tokens.DamageZone.Mine', WORKSHOP_PREFIX + 'ExplosiveMine'),
    '89346': ('Jobs.Talents.Tokens.DamageZone.Mine', WORKSHOP_PREFIX + 'ExplosiveMine'),
}
TRAP_DESCRIPTIONS = {
    WORKSHOP_PREFIX + 'TripwireCharge': (
        'Throw an explosive mine up to {3} away. Does not trigger Overwatch. '
        'The first enemy to enter its {4} radius detonates it, and the explosion ends their action. '
        'It deals {10} Pure and {11} Ballistic Dmg to everyone within {4}, teammates included, '
        'and Shreds {17} Armor on each of them.'),
    WORKSHOP_PREFIX + 'Detonation': (
        'Infest a corpse within {3} with nano-particles to create a proximity trap. '
        'The first enemy to enter its {4} radius sets it off, and the explosion ends their action. '
        'It deals {10} Pure and {12} Kinetic Dmg to everyone in the area.'),
    WORKSHOP_PREFIX + 'ExplosiveMine': (
        'Deploy an explosive mine within {3}. The first enemy to enter its {4} radius detonates it, '
        'and the explosion ends their action. It deals {10} Pure and {12} Kinetic Dmg to everyone within {4}, teammates included.'),
}


def apply_workshop_descriptions(payload, source, splatt_attack):
    """Bind descriptions to the reviewed talents without changing shared templates."""
    talents = {r['TalentId']: r for r in source.read('TalentModel', labels=False)[1]}
    loot = {r['LootKey'] for r in source.read('MissionLootModel', labels=False)[1] if r['LootTypeId'] == '1'}
    lootable_modules = {r['OutputId'] for r in source.read('BlueprintModel', labels=False)[1]
                       if r['BlueprintClassId'] == '6' and r['Lootable'] == '1' and r['BlueprintId'] in loot}
    obtainable_talents = {r[field] for r in source.read('ImplantModel', labels=False)[1]
                          if r['ImplantTypeId'] in lootable_modules
                          for field in ('ImplantTalentId', 'ImplantTalentId2', 'ImplantTalentId3')}
    updates = {str(r['TalentId']): r for r in payload.get('Talent', [])}
    texts = {}
    splatt = talents.get(SPLATT_PATT, {})
    if splatt_attack is None:
        splatt_attack = splatt.get('ActionId')
    if splatt_attack in (5, '5', 'AttackPreBuff') and splatt.get('TalentStringKey') == SPLATT_PATT_KEY:
        texts[SPLATT_PATT_KEY] = 'Make a Full Auto attack with {1}.'
    lightfoot = source.locale.get(LIGHTFOOT_KEY)
    if (talents.get('3002', {}).get('TalentStringKey') == LIGHTFOOT_KEY
            and isinstance(lightfoot, str) and '{1}' not in lightfoot):
        texts[LIGHTFOOT_KEY] = lightfoot + '\n{1}'
    bindings = {talent: keys for talent, keys in DRONE_TOOLTIPS.items() if talent in obtainable_talents}
    descriptions = DRONE_DESCRIPTIONS | TRAP_DESCRIPTIONS
    for talent, (stock_key, new_key) in (bindings | TRAP_TOOLTIPS).items():
        if talents.get(talent, {}).get('TalentStringKey') != stock_key:
            continue
        if talent not in updates:
            updates[talent] = {'TalentId': int(talent), 'SQL': 'Update'}
            payload.setdefault('Talent', []).append(updates[talent])
        update = updates[talent]
        if update.get('TalentStringKey', new_key) != new_key:
            raise ValueError(f'Player Balance already assigns a different description to Talent {talent}')
        update['TalentStringKey'] = new_key
        if new_key in descriptions:
            texts[new_key] = descriptions[new_key]
    generic = payload.setdefault('RawText', {}).setdefault('Generic', {})
    for key, value in texts.items():
        if generic.get(key, value) != value:
            raise ValueError(f'Player Balance already assigns different hover text for {key}')
        generic[key] = value
    return texts


# TalentModel.Describe and DescribeMatrix place these fields in locale arguments.
FIELDS = {
    'ap': 'ApCost', 'range': 'Range', 'aoe': 'RangeAoE', 'mode': 'WeaponMode',
    'pure': 'PureDamage', 'ballistic': 'BallisticDamage', 'physical': 'PhysicalDamage',
    'tokenDuration': 'TokenDuration', 'teamLimit': 'TeamTurnMaxUses', 'turnLimit': 'TurnMaxUses',
}
FIRING_MODES = ('NA', 'SS', 'SA', 'BF', 'FA', 'Melee', 'Shotgun', 'DualSMG',
                'PistolsOrRevolvers', 'Revolver', 'DualPistols', 'CyberClaws')
# EffectModel.DescribeAsList uses localized modifiers. The signed value is
# passed through unless the localized debuff text supplies its own sign.
EFFECTS = {
    'MeleeAttack': ('AccuracyMelee.Buff', 'AccuracyMelee.Debuff'),
    'RangedAttack': ('AccuracyRanged.Buff', 'AccuracyRanged.Debuff'),
    'AccuracyDrone': ('AccuracyDrone.Buff', 'AccuracyDrone.Debuff'),
    'CritRate': ('Critical',), 'CritRateStealth': ('CriticalStealthRate',),
    'CritRateStreak': ('CriticalStreak',), 'CritVulnerable': ('CriticalVulnerablity',),
    'CritMultiBase': ('CriticalDamage',), 'CritMultiStealth': ('CriticalDamageStealth',),
    'PureDamageBallistic': ('PureDamageBuff', 'PureDamageDebuff'),
    'PureDamageMelee': ('PureDamageBuff.Melee', 'PureDamageDebuff.Melee'),
    'PhysicalDamage': ('PhysicalDamageBuff', 'PhysicalDamageDebuff'),
    'BallisticDamage': ('BallisticDamageBuff', 'BallisticDamageDebuff'),
    'DroneDamage': ('DroneDamageBuff', 'DroneDamageDebuff'),
    'PhysicalArmor': ('PhysicalArmorBuff', 'PhysicalArmorDebuff'),
    'BallisticArmor': ('BallisticArmorBuff', 'BallisticArmorDebuff'),
    'PureArmor': ('PureArmorBuff', 'PureArmorDebuff'),
    'Evasion': ('Evasion.Buff', 'Evasion.Debuff'),
    'DetectRangeReduction': ('DetectRangeReduction', 'DetectRangeReduction.Debuff'),
    'RecoilBonus': ('Recoil.Buff', 'Recoil.Debuff'),
    'RecoilRate': ('RecoilRate.Buff', 'RecoilRate.Debuff'),
    'MoveSpeed': ('MoveSpeed.Buff', 'MoveSpeed.Debuff'),
    'Invulnerable': ('Invulnerable',), 'Silent': ('Silent',),
    'InitBonus': ('InitiativeBuff', 'InitiativeDebuff'),
    'ActionPoints': ('ActionPoints.Buff', 'ActionPoints.Debuff'),
    'MovePoints': ('MovePoints.Buff', 'MovePoints.Debuff'),
    'StressRes': ('StressRes.Buff', 'StressRes.Debuff'),
    'WoundRes': ('WoundRes.Buff', 'WoundRes.Debuff'),
}
MATRIX_EFFECTS = {
    'ActionPoints': ('AP.Buff', 'AP.Debuff'),
    'IoPercent': ('IOPercent.Buff',),
    'DeckShield': ('Shield.Buff', 'Shield.Debuff'),
}
HEALING = {
    1: ('HealsHp',), 2: ('HealsArmor', 'HealsArmorNegative'), 3: ('HealsStress',),
    4: ('HealsRecoil',), 10: ('DamageOverTime',), 14: ('DroneDamageOverTime',),
    15: ('ReduceHealth', 'ReduceHealth.Debuff'),
}


def localized(value):
    if isinstance(value, dict):
        return {key: localized(text) for key, text in value.items() if isinstance(text, str)}
    if isinstance(value, str):
        return re.sub(r'<(?:/?(?:b|i|nobr|color|style))(?:=[^<>]+)?>', '', value)
    return None


def presentation(locale):
    def rules(prefix, mapping):
        return {field: [localized(locale.get(prefix + key)) for key in keys]
                for field, keys in mapping.items()}

    return {
        'fields': FIELDS,
        'effectRules': rules('Job.Effects.', EFFECTS),
        'matrixRules': rules('Job.MatrixEffects.', MATRIX_EFFECTS),
        'healingRules': rules('Job.Effects.', HEALING),
        'modes': [locale.get('Gear.Weapon.FiringMode.' + mode, '') for mode in FIRING_MODES],
        'units': {'ActionPoints': 10, 'MovePoints': 10},
        'absolute': ['DetectRangeReduction', 'RecoilRate'],
        'absoluteDebuffs': ['Evasion'],
        'healingColumns': ['EffectHealType', 'Heals'],
        'weaponCritColumn': 'CritMultiBase',
        'weaponStealthCritColumn': 'CritMultiStealth',
        'specialColumns': ['SpecialCode', 'MoveSpeedDebuff', 'MoveSpeedMitigate', 'Stunned'],
        'specialText': {key: localized(locale.get('Job.Effects.' + key)) for key in (
            'SpecialCodes.InvisibleWhileNotMoving', 'SpecialCodes.MoveSpeedMitigation', 'MoveSpeed.Debuff',
            'Stunned', 'StunChance', 'StunImmune', 'StunResist')},
        'limits': [localized(locale.get('Job.Talents.Active.' + key)) for key in
                   ('GlobalMaxUsePerTurn', 'MaxUsePerTurn')],
    }


def talent_preview(locale, name, group, key, matrix, has_target, has_self, tokens, weapon):
    """Describe the joined fields read by each placeholder in the stock template."""
    self_only = has_self and not has_target and not tokens
    if matrix:
        duration, main = 'MatrixDuration', 'matrix effect'
    elif tokens:
        duration, main = 'TokenDuration', 'target effect'
    elif self_only:
        duration, main = 'SelfDuration', 'self effect'
    else:
        duration, main = 'TargetEffectDuration', 'target effect'
    text = localized(locale.get(key))
    # The installed English locale has the drone buff wording, but omits this
    # key. Mark the sibling template as a preview when rendering it.
    fallback = None
    if not text and key == 'Job.Talents.Active.FriendBuff.PetDrone.ReduceHP':
        fallback = localized(locale.get('Job.Talents.Active.FriendBuff.PetDrone'))
    return {
        'name': name, 'group': group, 'text': text, 'fallback': fallback, 'matrix': matrix,
        'durationColumn': duration, 'mainEffect': group + ' ' + main, 'selfEffect': group + ' self effect',
        'weapon': weapon,
    }
