# Cyberware Market

A standalone BepInEx 6 IL2CPP plugin for Cyber Knights Flashpoint. Hard Mode is optional.

Open **Market → Cybernetics** to browse offers. The tab adds **Implant Slot** and **Bookmarks** to the Market filters. Use the bookmark action repeatedly to cycle through colors and clear the mark. Deselect **Unmarked** to see only favorites. A bookmark follows the implant across sellers in the same campaign.

The list and details panel use the slot heading icon when available and keep the normal chip otherwise. Purchases and installation stay in the Cyber Clinic.

## Install or remove

With the game closed, put `CKFCyberwareMarket.dll` in `BepInEx\plugins`. Remove the DLL to disable the tab. The plugin stores bookmarks separately in `BepInEx\config\ckf.cyberwaremarket.bookmarks.json`. Keep that file to retain favorites. It is local to the installation.

## Build

Use a .NET SDK with the .NET 6 targeting pack and a game installation with generated BepInEx interop assemblies. From the repository root, run

```bat
dotnet build -c Release -p:GameDir="C:\Program Files (x86)\Steam\steamapps\common\Cyber Knights Flashpoint" mods\CKFCyberwareMarket\CKFCyberwareMarket.csproj
```

The build installs the DLL if the plugins directory exists. Append `-p:Deploy=false` for a build only.

## Check the first pass

1. Compare the Market tab with Cyber Clinic offers for the same crew member and campaign, including two sellers for one implant if available. Check prices and clear existing filters first.
2. Select one slot, then several. Check that seller, rarity and bookmark selections narrow the same list. Scroll down and back to check icons on reused rows.
3. Bookmark an implant, switch categories and return. Check the color, then clear it. Verify the tab has no Buy or Implant action and ordinary Market controls still work.
4. Check `BepInEx\LogOutput.log` for `CKF Cyberware Market`. `Plugin.CollectOffers` reports the combined row count before filtering, the number of slot queries and unreadable results. A missing sample or a failed query leaves coverage unknown. A successful query alone cannot confirm agreement with the clinic.
