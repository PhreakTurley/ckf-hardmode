"""Copyedits for the English text reused by starter backstories."""

DESERTER_GREETING = (
    "I flew overwatch for <style=DialogName>McKellen</style>. One night they ordered me to fire on a wounded crew "
    "trying to get away. I let them go. I deserted before McKellen could lock me up."
)

REPLACEMENTS = {
    'BlockDesc.305909': "I'm a <style=DialogTerm>Professional</style>. I run the checks even when the plan falls apart.",
    'BlockDesc.305910': "I'm <style=DialogTerm>Secretive</style>. New name, no records, no trail.",
    'BlockDesc.305912': 'I copied flight logs that lead to a <style=DialogTerm>Shadow Site</style>.',
    'BlockDesc.305913': 'I shut down my military-grade <style=DialogTerm>HotMesh Linker</style> before I ran.',
    'BlockDesc.305914': 'I brought three stolen <style=DialogTerm>Drone Module Blueprints</style> for the crew.',
    'Dialog.D_Recruit_DronePilot_Deserter_Trait2.1': 'Preflight, comms, fallback route. Same routine on every job.',
    'Dialog.D_Recruit_DronePilot_Deserter_Trait3.1': "Keep my old name to yourself and I'll keep your secrets too.",
    'Dialog.D_Recruit_DronePilot_Deserter_PreTag.1': 'One of our jobs might take us up against McKellen. Can you handle that?',
    'Dialog.D_Recruit_DronePilot_Deserter_PreTag.2': "I know their protocols. It'll help us stay ahead of them.",
    'Dialog.D_Recruit_DronePilot_Deserter_PreTag.4': 'What did you take with you when you left?',
    'Dialog.D_Recruit_DronePilot_Deserter_Tag1.2': "Those routes go somewhere McKellen kept off the maps. I'll share "
                                                'the coordinates when I know you better.',
    'Dialog.D_Recruit_DronePilot_Deserter_Tag2.2': "If we can bring the link back without telling McKellen where I sleep, "
                                                "I'll use it again.",
    'Dialog.D_Recruit_DronePilot_Deserter_Tag3.2': "I copied the schematics off a depot fabber the night I left. They're yours.",
}

# Keys refer to the shipped source so editor settings and exported IDs cannot
# change which line gets edited. Fragments apply to all gender variants.
EDITS = {
    'BlockDesc.91013': (('Fortiifed', 'Fortified'),),
    'BlockDesc.91015': (('that way that’s', 'that way. That’s'), ("that way that's", "that way. That's")),
    'BlockDesc.91017': (('an hard evidence', 'hard evidence'),),
    'Dialog.D_Hacker_LeftForDead_PreTag.3': (('This one come', 'This one may come'),),
    'Dialog.D_Hacker_LeftForDead_PreTag.7': (('the milsec corporate', 'the milsec provider'),),
    'Dialog.D_Hacker_LeftForDead_PreTag.15': (
        ('Why should we pick you up with the extra risk you bring on?', 'How should we handle the extra risk you bring?'),),
    'Dialog.D_Hacker_LeftForDead_Trait2.1': (('when your hacking', "when you're hacking"),),
    'Dialog.D_Hacker_LeftForDead_Tag1.2': (('ward of any Head Hunters', 'ward off any Head Hunters'),),
    'Dialog.D_Hacker_LeftForDead_Tag1.3': (("Let me join up, let's", "Now that I'm on the team, let's"),),
    'Dialog.D_Hacker_LeftForDead_Tag2.3': (('together, someday', 'together'),),
    'BlockDesc.91073': (('their sharp-sharp', "they're sharp-sharp"),),
    'BlockDesc.91074': (('back up, you', 'back up and you'),),
    'BlockDesc.91078_Female': (('her life and he is', 'her life, and she is'),),
    'BlockDesc.91078_Male': (('his life and he is', 'his life, and he is'),),
    'Dialog.D_Vanguard_Setup_PreTag.3': (('and the lost', 'and lost'),),
    'Dialog.D_Vanguard_Setup_PreTag.8': (("I'll take your lead", "I'll follow your lead"),),
    'Dialog.D_Vanguard_Setup_Tag1.6': (('when the time comes you and me', 'when the time comes, you and I'),),
    'Dialog.D_Vanguard_Setup_Tag3.4': (('if we do not recruit {1}', "without {1}'s help"),),
    'BlockDesc.91098': (('does have a respect for the fact that', 'respects that'),),
    'Dialog.D_Vanguard_Betray_PreTag.6': (('trade offs', 'trade-offs'),),
    'Dialog.D_Vanguard_Betray_Tag1.2': (("it in I've", "it in, and I've"),),
    'Dialog.D_Vanguard_Betray_Tag2.3': (
        ('{2} exist solely on the matrix, ethereal matrix operators', 'As a {2}, {6} can operate entirely in the matrix'),
        ('risks that exposes', 'risks that expose')),
    'Dialog.D_Vanguard_Betray_Tag3.2': (('having trusted transporter', 'having a trusted transporter'),),
    'Dialog.D_Sword_WeaponDev_PreTag.1': (('those kind of skills', 'those kinds of skills'),),
    'Dialog.D_Sword_WeaponDev_Tag1.2': (('was unfortunate mistake', 'was an unfortunate mistake'),),
    'Dialog.D_Sword_WeaponDev_Tag2.3': (('is very strange way', 'is a very strange way'),),
    'BlockDesc.91119': (('run in', 'run-in'), ("street captain's", 'street captains')),
    'BlockDesc.91138': (('into trial cybernetic', 'into a trial cybernetic'),),
    'BlockDesc.91139': (('right, I need', 'right. I need'),),
    'Dialog.D_Sword_Betray_PreTag.3': (('how you were able to afford', 'how were you able to afford'),),
    'Dialog.D_Sword_Betray_Trait2.1': (("fighting, it won't phase me", "fighting. It won't faze me"),),
    'Dialog.D_Sword_Betray_Trait3.1': (("fighting, I'm ready", "fighting. I'm ready"),),
    'Dialog.D_Sword_Betray_Tag2.1': (('stop your from', 'stop you from'),),
    'BlockDesc.91194': (('cool-head', 'cool head'), ('things are get', 'things get')),
    'BlockDesc.91199': (('couldn\ufffdt', "couldn't"), ('deltaware, maybe', 'deltaware. Maybe')),
    'Dialog.D_Soldier_Betray_Trait2.1': (('one stead ahead', 'one step ahead'),),
    'BlockDesc.91219': (('spinal chord', 'spinal cord'),),
    'Dialog.D_Sniper_Retired_Tag1.1': (('is powerful incentive', 'is a powerful incentive'),),
    'Dialog.D_Sniper_Retired_Tag2.1': (('is a rare', 'is rare'),),
    'BlockDesc.91233': (("I'm past", "I'm more than"), ("</style>, I'm zone smart", "</style>. I'm zone smart")),
    'BlockDesc.91237': (('right, I need', 'right. I need'),),
    'BlockDesc.91238': (('eager to seeing', 'eager to see'),),
    'Dialog.D_Slinger_LoneWolf_Trait2.1': (('pay-grade', 'pay grade'),),
    'Dialog.D_Slinger_LoneWolf_Tag3.3': (('them in a ditch riddled full of bullets', 'them riddled with bullets in a ditch'),),
    'BlockDesc.91253': (("don't know if is", "don't know if it's"),),
    'BlockDesc.91258': (('able to deactivate so', 'able to deactivate it so'), ('So its useless', "So it's useless")),
    'Dialog.D_Agent_Escaped_PreTag.3': (('I know but I can tell your hiding', "I know, but I can tell you're hiding"),),
    'Dialog.D_Agent_Escaped_Trait3.1': (('barely ever deviates', 'barely ever deviate'),),
    'Dialog.D_Agent_Escaped_Tag1.1': (('I can but the damage', 'I can, but the damage'),),
    'Dialog.D_Agent_Escaped_Tag1.3': (('time consuming', 'time-consuming'), ('under-control', 'under control')),
    'BlockDesc.91272': (("I've saw", "I've seen"),),
    'BlockDesc.91273': (('long range support', 'long-range support'), ('If its', "If it's"), ('any day .', 'any day.')),
    'BlockDesc.91276': (('<style=DialogName>Raven</style>', 'Our old gun runner'), ('something but', 'something, but')),
    'BlockDesc.91277': (('<style=DialogName>Kelsen</style>', 'Our combat-drug cook'), ('took a stint as', 'worked for a while as')),
    'BlockDesc.91278': (('<style=DialogName>Ryka</style>', 'The last survivor'),),
    'Dialog.D_Sniper_BestShot_PreTag.4': (('us survivors from Fireteam Shadow Wolf when we split our separate ways',
                                             'survivors from Fireteam Shadow Wolf when we went our separate ways'),),
    'Dialog.D_Sniper_BestShot_PreTag.6': (('an another', 'and another'),),
    'Dialog.D_Sniper_BestShot_Tag1.2': (("If you join up, we'll", "Now that you're with us, we'll"),),
    'Dialog.D_Sniper_BestShot_Tag2.2': (('pharmies, trust me', 'pharmies. Trust me'),),
    'Dialog.D_Sniper_BestShot_Tag2.3': (('real life combat', 'real-life combat'),),
    'Dialog.D_Scourge_WithFriend_PreTag.5': (('afford it or', 'afford it, or'),),
    'Dialog.D_Scourge_WithFriend_Tag1.2': (('and - it has', 'and it has'),),
    'Dialog.D_Scourge_WithFriend_Tag2.5': (("I'm not sure, maybe", "I'm not sure. Maybe"),),
    'BlockDesc.91316': (('started a street-rat', 'started out as a street rat'),),
    'BlockDesc.91321': (('a mess {9} territory', 'a mess in {9} territory'),),
    'Dialog.D_Warmachine_Sister_PreTag.5': (("if we're going to take you on", "now that you're on the team"),),
    'Dialog.D_Warmachine_Sister_Tag3.3': (('protect a building well ...', 'protect a building. Well ...'),),
    'BlockDesc.91337': (('</style>and', '</style> and'), ('back together again', 'back together again.')),
    'BlockDesc.91338': (('</style> .', '</style>.'),),
    'BlockDesc.91343': (('life and squad enough times', 'life and saved the squad enough times that'),),
    'Dialog.D_Hacker_DadFame_Tag1.5': (('when the time comes you and me', 'when the time comes, you and I'),),
    'Dialog.D_Hacker_DadFame_Tag3.2': (('a reliable one too, {1}', 'a reliable one, too. {1}'),),
    'BlockDesc.305008': (('Growing up in <style', 'Growing up in the <style'), ('</style>, you can count', '</style>. You can count')),
    'BlockDesc.305009': (('just fighting, I was', 'just fighting. I was'), ("</style>, I have", "</style>. I have")),
    'Dialog.D_Recruit_Hacker_Atlanta_Trait1.1': (('an option, I learned', 'an option. I learned'),),
    'Dialog.D_Recruit_Hacker_Atlanta_Trait2.2': (('Someone gang', 'Some gang'), ("there, that's", "there. That's")),
    'Dialog.D_Recruit_Hacker_Atlanta_Tag1.2': (('good ones, you', 'good ones. You'),),
    'Dialog.D_Recruit_Hacker_Atlanta_Tag1.3_Male': (('in debt to his', 'in debt to him'),),
    'Dialog.D_Recruit_Hacker_Atlanta_Tag2.1': (('An experience splicer', 'An experienced splicer'),),
    'Dialog.D_Recruit_Hacker_Atlanta_Tag2.4': (("death, convinced", "death and convinced"),),
    'Dialog.D_Recruit_Hacker_Atlanta_Tag3.2': (('pick me up some', 'pick me up on some'),),
    'Dialog.D_Recruit_Hacker_Atlanta_Tag3.4': (('Take me on your squad, let us', "Now that I'm on your squad, let's"),),
    'Dialog.D_Recruit_Warmachine_Cult_PreTag.2': (('a part a movement', 'part of a movement'),),
    'Dialog.D_Recruit_Warmachine_Cult_PreTag.7': (('propreitary', 'proprietary'),),
    'Dialog.D_Recruit_Warmachine_Cult_Trait1.1': (('have lead us', 'have led us'),),
    'Dialog.D_Recruit_Warmachine_Cult_Tag1.2': (('supplies, otherwise its', "supplies. Otherwise, it's"),),
    'Dialog.D_Recruit_Warmachine_Cult_Tag1.3': (('said its highly', "said it's highly"),),
    'Dialog.D_Recruit_Warmachine_Cult_Tag2.2': (('spinal chord, there', 'spinal cord. There'),),
    'Dialog.D_Recruit_DronePilot_Racer_PreTag.5': (
        ("Don't make it sound so bad. Yeah, the", 'The'),
        ("is after me, but I've got more to offer than that.", "is after me, but there's more to the story."),),
    'Dialog.D_Recruit_DronePilot_Racer_Tag3.1': (("that's paints", 'that paints'),),
    'Dialog.D_Recruit_DronePilot_Racer_Tag3.2': (
        ('Bring me onto the squad, and give me some time to trust you,', 'Give me some time to trust you,'),),
    'Dialog.D_Recruit_Breacher_BlackOps_Tag1.1': (
        ('So if we take you on, we know {1} is in the crosshairs too.', 'Then {1} is in the crosshairs too.'),),
    'Dialog.D_Recruit_Breacher_BlackOps_Tag1.4': (
        ('the informant who introduced this recruit', 'the Breacher’s former informant'),),
    'Dialog.D_Recruit_Breacher_BlackOps_Tag2.5': (('your new recruit', 'your Breacher'),),
}


def edit(key, text):
    base = key.removesuffix('_Male').removesuffix('_Female')
    text = REPLACEMENTS.get(base, text)
    for before, after in EDITS.get(base, ()) + (EDITS.get(key, ()) if key != base else ()):
        text = text.replace(before, after)
    return text.replace('<style=DIalog', '<style=Dialog').replace('\ufffd', '—')
