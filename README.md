# CKF Hard Mode

Choose which difficulty changes and fixes to use in *Cyber Knights: Flashpoint*.

**Using [4.3.0](https://github.com/PhreakTurley/ckf-hardmode/releases/tag/v4.3.0)?** Disable the separate Player Balance, Enemy Variety and Hire Everyone mods to avoid duplicates. The setup below is for the next release.

## Hard Mode for Windows

**By default**, Hard Mode widens difficulty sliders, improves guard pursuit and patrols, and fixes team bonuses, Matrix Lockdown, witness reports and pet visibility.

[Optional features](docs/config-reference.md#subsystems-at-a-glance) include custom mission rewards, Power Level limits, team progression, limit break traits and a Stun Club bonus. Mission Fatigue and penalties for expired missions write to your save.

1. Close the game. Back up `%USERPROFILE%\AppData\LocalLow\TreseBrothersGames\CyberKnights\` and any custom `BepInEx\config` settings.
2. In Steam, choose **Manage → Browse local files**. Extract the Hard Mode ZIP beside `CyberKnights.exe`. Allow replacements. If upgrading from 1.0.0, remove `BepInEx\config\ckf.hardmode.json`.
3. Open `CKF-Config-Editor.exe` → **BepInEx → Hard Mode**. Check the features you want. Select a name to adjust settings, then **Save** and launch the game. **Master Switch** pauses Hard Mode without affecting Workshop mods.

## Steam Workshop

Subscribe to any of these separately, enable them in **Mods** and restart the game. No BepInEx install or editor export is needed.

- [Player Balance and Bugfixes](https://steamcommunity.com/sharedfiles/filedetails/?id=3814427009) adjusts talents, gear and consumables.
- [Enemy Variety and Scaling](https://steamcommunity.com/sharedfiles/filedetails/?id=3829942905) changes enemy rosters and armor.
- [Hire Everyone](https://steamcommunity.com/sharedfiles/filedetails/?id=3841540859) expands the starting roster for new campaigns.
- [Increased Party Size](https://steamcommunity.com/sharedfiles/filedetails/?id=3835591922) lets you bring more mercs on missions.
- [Faster Contact Limit Breaks](https://steamcommunity.com/sharedfiles/filedetails/?id=3835598199) shortens the wait between limit breaks.

The editor’s **Workshop** tab is for [creating local mod versions](gui/README.md#export-workshop-mods-to-modkit-uploader).

Unofficial mod by David, made with AI assistance. Trese Brothers Games does not provide support. [BepInEx license](release/LICENSE-BepInEx.txt.in)
