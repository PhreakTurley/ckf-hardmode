# Loot

Use this page to trace mission-loot rows, Matrix file sets, and the safehouse
token-inject families. Mission payment is a separate path documented in
[`mission-rewards.md`](mission-rewards.md). Rule-engine row editing is documented
in [`rule-engine.md`](rule-engine.md) and [`overlays.md`](overlays.md).

## Loot by Power Level

[measured] A job stocks its lockers and Matrix hosts when it is generated.
Mission PL is the mission's Power Level before difficulty adjustments.
Item PL is the level printed on a piece of gear.

### Locker gear at each item PL

[measured] Counts are distinct ready-to-use items available in ordinary
locker loot across the game. The job and map determine which kinds of
gear a given locker can roll.

| Item PL | Weapons | Merc armor | Drone armor | Removable attachments | Examples and changes |
|---:|---:|---:|---:|---:|---|
| 1 | 2 | 3 | 3 | 10 | TrueSight railgun, E-Blade, Jaguar Lightsuit, Vindicator Scope |
| 2 | 12 | 4 | 3 | 19 | Assault rifles, urban assault rifles, pistols, revolvers, SMGs, sniper rifles and E-rifles join the pool. StreetDragon and Mindscape Silencer are examples. |
| 3 | 11 | 3 | 3 | 27 | Shotguns join the pool with A4 Defender and ScopeTek Ironback. Legendary Omaha Rifle is a sniper option. |
| 4 | 7 | 6 | 3 | 28 | Legendary Neo Razor, Nimbus X-Sheathe stealth armor and Malloy Silencer |
| 5 | 9 | 6 | 0 | 27 | Heavy Coso XV shotgun, Bunker Series heavy armor and Daystar Silencer |
| 6 | 17 | 8 | 0 | 12 | Legendary RX-77 Matchmaker, Bunker Series 2X and Wolfram Longshot. Last level with removable attachments in the ordinary locker pool. |
| 7 | 15 | 6 | 0 | 0 | Berserker Blade, MT Insight sniper rifle and MATS Toughsuit |
| 8 | 13 | 3 | 0 | 0 | Zimbabwe M12 assault rifle and three Legendary armors, one each in light, stealth and heavy |
| 9 | 8 | 3 | 0 | 0 | SplinterShot XT sniper rifle and Shimmer XM stealth armor. All eight weapons are Common and all three armors are Legendary. |
| 10 | 5 | 3 | 0 | 0 | ScopeTek Headshot sniper rifle and Warframe Suit heavy armor. All five weapons are Common and all three armors are Legendary. Plans such as Armor Pen 3 can permanently build a bonus into a weapon during crafting. |

### How early the same gear can drop

[measured] These are ceilings when the job supplies the relevant roll.
The locker column applies to the highest-grade ordinary weapon roll.
The Matrix column applies to blueprints any faction can stock.

| Mission PL | Locker weapon, corporate | Locker weapon, military security | Locker weapon, gang/syndicate | Matrix plan, corporate | Matrix plan, military security | Matrix plan, gang/syndicate |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 3 | 2 | 1 | 2 | 1 | 1 |
| 2 | 4 | 3 | 2 | 3 | 2 | 1 |
| 3 | 5 | 4 | 3 | 4 | 3 | 1 |
| 4 | 6 | 5 | 4 | 5 | 4 | 2 |
| 5 | 7 | 6 | 5 | 6 | 5 | 3 |
| 6 | 8 | 7 | 6 | 7 | 6 | 4 |
| 7 | 9 | 8 | 7 | 8 | 7 | 5 |
| 8 | 10 | 9 | 8 | 9 | 8 | 6 |
| 9 | 10 | 10 | 9 | 10 | 9 | 7 |
| 10 | 10 | 10 | 10 | 10 | 10 | 8 |

- [measured] The **PL 8 Zimbabwe M12** fits that top-grade
  locker weapon roll at mission PL **6 corporate, 7 military security,
  and 8 gang/syndicate**. Other locker slots have their own rules.
- [measured] The **PL 6 RX-77 Matchmaker blueprint** can appear in the
  Matrix at mission PL **5 corporate, 6 military security, and 8
  gang/syndicate**. The **PL 8 Haze Lattice blueprint** starts at **7,
  8 and 10** respectively.

### Equipment and blueprint catalogues by target

[measured] These are eligible drops across mission PL 1–10 for ordinary
procedural loot. A locker still needs a room that rolls the category and
a slot where the result can fit. Authored prizes and supplemental Matrix
stock have [their own lookup rules](#when-missions-raise-loot-pl).

#### Lootboxes

[measured] All three target types draw from the same 99 ready weapons,
57 sets of armor (45 merc and 12 drone) and 123 removable attachments.
The PL bands and frequency of gear rolls differ. Ready consumables
and consumable plans have distinct selections.

| Target | Ready consumables across all tiers | Consumable blueprint selections |
|---|---|---|
| Corporate, including KEMCO | 11. Nano-Stimkit is unique to this selection. It also includes First Aid Kit and tech such as Dazzler. | Medical, tech and explosives. The tech selection includes Advanced Dazzler and Patch X-Kit Ultra. |
| Military security | 22, including three levels of U-Suture. Medical Kit, Nano-Medical Kit and Advanced Medi-Cloud are also unique to this selection. It shares grenades with gangs. | Medical, street drugs and explosives. Examples include Medical Kit, Valhalla Sunshine and XTE Grenade. |
| Gangs and syndicates | 19. Blue Juice, Turqo Juice and Niznitrate Hogobloxin are unique to this selection. It also includes grenades and tech. | Street drugs and explosives. Examples include Bliss, Bloodshot and XTE Grenade. |

[measured] Seven ready consumables appear across all three. They are
Bio Recycler, Bio-Stitch Bandages, Dazzler, Ion Supercharger, Patch X-Kit,
Shock Mine and Smoke Grenade. Corporate and military security can get
those from the Tier 2 tech roll. The gang recipe includes the same tech
selection in Tier 4.

[measured] All three target types share plans for merc weapons and armor,
drone weapons, removable attachments and permanent weapon upgrades.
Corporate and military-security recipes also include 13 drone armor
plans and six extra Epic or Legendary stealth and heavy armor plans at
item PL 6–8. A gang locker can hold ready drone armor. Its ordinary plan rolls
omit drone armor and those six merc armor plans.

#### Matrix hosts

[measured] Ordinary manufacturing nodes give blueprints. Equipment and
consumables downloaded from these nodes are crafting plans. Every target
type draws from the same neutral blueprint catalogue, up to its item PL
ceiling. At mission PL 3 the ceilings are item PL 4 for corporations
and KEMCO, PL 3 for military security and PL 1 for gangs and syndicates.

| Blueprint type | Full shared catalogue | Corporate and KEMCO at mission PL 3 | Military security at mission PL 3 | Gangs and syndicates at mission PL 3 |
|---|---:|---:|---:|---:|
| Merc weapons | 95 | 25 | 19 | 0 |
| Merc armor | 37 | 20 | 14 | 5 |
| Consumables | 47 | 35 | 24 | 5 |
| Weapon attachments and built-in upgrades | 284 | 194 | 131 | 19 |
| Drone modules | 99 | 69 | 53 | 2 |
| Drone weapons | 40 | 16 | 12 | 4 |
| Drone armor | 17 | 17 | 13 | 5 |
| **Total** | **619** | **376** | **266** | **40** |

[measured] The first neutral merc weapon plans are item PL 2. The
FK-17 Blink fits at mission PL 1 corporate or KEMCO, PL 2 military
security and PL 4 gang or syndicate. All six other families have some
plans as early as mission PL 1 against every target. The 99 drone
module plans are available in ordinary Matrix hosts, and ordinary
lockers have no drone module plans. The shared PL 5 Nano-Medical Kit
plan reaches corporate hosts at mission PL 4, military security at
PL 5 and gangs at PL 7. Gang hosts top out at item PL 8 in the
ordinary roll. The PL 10
Armor Pen 3 plan reaches corporate hosts at mission PL 9 and military
security at PL 10. A PL 10 gang job can roll it in an ordinary locker.

[measured] Another 48 plans are reserved for the exact host target.
These are all merc weapons and merc armor. The counts cover every PL.
Each target adds only the plans that fit its current ceiling.

| Target | Extra weapon plans | Extra armor plans |
|---|---:|---:|
| Matsumoto Global | 2 | 3 |
| UltraTek | 4 | 3 |
| Jupiter Group | 4 | 1 |
| Warner-Braun Global | 1 | 2 |
| Rook Technologies | 7 | 10 |
| McKellen Heavy Industries | 3 | 2 |
| Brave Star | 3 | 3 |

[measured] KEMCO, the other military-security targets, and gangs and
syndicates add no branded plans to this roll. The exact-target rule is
specific to the ordinary Matrix roll. The PL 6 EagleSight needs
Warner-Braun at mission PL 5 or later in the Matrix. Its ordinary
locker blueprint is eligible at mission PL 6 against any of the three
target types. Cyberdeck programs from [Source Code](#source-code-starts-at-pl-6)
come through file sets.

[Sources and calculation](#gear-and-file-evidence)

### Average value of a Matrix drop

[measured] An ordinary random Matrix file or account gives each candidate
equal weight. Each draw removes that entry for the rest of the host.
Below is the average base sale value of one ordinary file, in thousands of
credits. It includes the random rarity and item level. Buyer terms,
complete file sets, and special mission placements are outside these
averages.

| Mission PL | Corporate file | Military security file | Gang/syndicate file | KEMCO file |
|---:|---:|---:|---:|---:|
| 1 | 17.6 | 14.5 | 13.1 | 10.3 |
| 2 | 17.6 | 14.5 | 13.1 | 10.3 |
| 3 | 19.3 | 15.8 | 14.3 | 11.2 |
| 4 | 22.6 | 18.6 | 16.8 | 13.3 |
| 5 | 22.6 | 18.6 | 16.8 | 13.3 |
| 6 | 25.9 | 20.2 | 18.3 | 21.4 |
| 7 | 27.3 | 21.3 | 19.3 | 22.6 |
| 8 | 29.9 | 23.3 | 21.1 | 24.7 |
| 9 | 29.9 | 23.3 | 21.1 | 24.7 |
| 10 | 31.6 | 24.7 | 22.4 | 26.1 |

[measured] The average **account** stays the same at each mission PL.
Once downloaded, it uses the account's own Power Level for pricing.
Gangs and syndicates average **$12.68k**, corporations including KEMCO
average **$11.53k**, and military security averages **$10.76k**.
[How Cold Storage prices downloads](matrix-hacking.md#loot-quality)

### Source Code starts at PL 6

[measured] Source Code is **45%** of the first ordinary file draw in
other corporate hosts at mission PL 6 or higher and **53%** in KEMCO
Salvage hosts. Both add the same 18 parts. KEMCO has fewer other files
competing for the pick. The new parts account for most of KEMCO's increase in average file value
at PL 6. Cold Storage upgrade level 2 lets you mint three matching parts.
For example, E1, E2 and E3 make Nuke II (FAS), which has no regular
market service in the shipped data. The other complete sets make
Nuke I (FAS), Nuke II (HOT), Attack III (FAS), Threaded Quantum
Compressor and Dragline I.

### File odds and value in basic lockers

[measured] In these ordinary lowest-tier locker draws, files compete
with consumables, CredChips and crafting cubes. The table gives the
chance of a file on the first draw from the pool and the average price
if it rolls a file. Several slots can share a pool, and individual
jobs can add their own loot.

| Mission PL | Corporate chance | Corporate file | Military security chance | Military security file | Gang/syndicate chance | Gang/syndicate file |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 62.3% | $18.0k | 27.1% | $15.7k | 70.6% | $12.4k |
| 2 | 60.6% | $18.0k | 28.1% | $15.7k | 65.9% | $12.4k |
| 3 | 60.6% | $19.7k | 28.6% | $17.2k | 57.1% | $13.5k |
| 4 | 60.6% | $23.0k | 31.4% | $20.1k | 57.1% | $15.9k |
| 5 | 60.6% | $23.0k | 37.2% | $20.1k | 58.8% | $15.9k |
| 6 | 60.6% | $24.9k | 37.2% | $21.8k | 62.5% | $17.3k |
| 7 | 60.6% | $26.4k | 37.2% | $23.0k | 62.5% | $18.2k |
| 8 | 60.6% | $28.9k | 37.2% | $25.2k | 62.5% | $20.0k |
| 9 | 60.6% | $28.9k | 37.2% | $25.2k | 62.5% | $20.0k |
| 10 | 60.6% | $30.5k | 37.2% | $26.6k | 62.5% | $21.1k |

At mission PL 6, military security lockers have a 34.9% chance of a
consumable on this draw. The corporate chance is 16.5% and the
gang or syndicate chance is 14.6%. The full job haul also depends on
how many slots and nodes the map gives you.

### PL 3 locker odds by faction

[measured] The map gives each locker up to four assignment slots.
A slot can request one of four loot tiers or a key or other specific
item. The room builds the loot pools for the mission's target. Multiple
slots on one locker can draw from the same tier, or from different
tiers.

On **River Street Bridge**, whose map minimum is PL 3, the Security
Cabinet has a Tier 1 and a Tier 2 slot. The ordinary Secured Box has a
single Tier 4 slot. Behind the Gold Key door, the two lockers labelled
Locker - Gamma have Tier 2 + Tier 3 and Tier 2 + Tier 4 respectively.
Higher-tier slots also appear in regular lockers on this map.
The mission and path determine which authored slots are in play.

#### How many items go in one locker

[measured] The first pass attempts **one loot entry per active slot**.
A Tier 1 + Tier 2 locker normally gets one entry from each pool. A Tier 4
slot tries to place one of the room's Tier 4 prizes, and it stays empty
if that list has run out. Up to four assignment slots are authored on a
locker. A loot entry can itself be a stack, such as five crafting cubes.

| PL 3 target | Tier 1 starting candidates | Tier 2 starting candidates | Tier 3 prizes requested per room | Tier 4 prizes requested per room |
|---|---:|---:|---:|---:|
| Corporate, including KEMCO | 35 | 58–314 | 5–7 | 4–6 |
| Military security | 46 | 33–401 | 6 | 5–6 |
| Gang or syndicate | 34 | 50–327 | 5 | 6 |

[measured] Tiers 1 and 2 share their candidate pools across the stage's
lockers. The candidate counts include repeated entries, and each active
slot attempts one draw. The Tier 2 recipe rolls which categories go
in, so its starting pool size varies.

[measured] Tiers 3 and 4 first build a room-wide list of prizes. The
table counts requested prizes for the ordinary recipe when that tier
is enabled. For example, military security's six Tier 3 prizes are
**one research file, two stacks of crafting cubes, two CredChips, and
one piece of gear**. If a category has no eligible item at the
requested PL, that request can produce fewer prizes. The ordinary
Tier 4 recipe trims its request list to six before choosing items.

[measured] After the first pass, an ordinary leftover Tier 3 or Tier 4
prize picks randomly among slots that successfully placed an item of
that tier. Each filled slot gives its box one chance to receive the
next extra, and the chosen slot stays eligible. A box can receive
several extras. If a tier has only one successful slot, it gets every
ordinary leftover of that tier. A tier with no successful slot has no
destination for its ordinary leftovers. Key items have their own
fallback rules.

For example, River Street Bridge has four authored Tier 3 slots. On a
PL 3 military security job with all four eligible and the ordinary six
Tier 3 prizes, each slot gets one prize in the first pass. The two
remaining prizes independently pick among the four filled slots. A
locker with one such slot averages **1.5 Tier 3 entries**. Its chances
of ending with one, two or three Tier 3 entries are **56.25%**,
**37.5%** and **6.25%**. If the path leaves just one successful Tier 3
slot, it gets all six. Mission-specific items can add entries apart
from the tier passes.

#### How maps and routes change the haul

[measured] Of the 17 layouts with a listed minimum of PL 1, 2 or 3,
16 have authored physical lockers. All 16 have Tier 3 and Tier 4 slots
somewhere in their full layout. Slumroad Junction has no authored
lockers. When the game generates a mission, it picks a route layout
for the map. That layout decides which lockers are active before loot
is placed. Some routes on a map with both tiers lose one or both.

[measured] These counts are ordinary loot slots. A locker can have
several slots, and included Gold Key lockers still need to be opened.
The full-layout rows count all slots authored for the map.

| Map and layout | Lockers | Tier 1 | Tier 2 | Tier 3 | Tier 4 |
|---|---:|---:|---:|---:|---:|
| Dusted Hover-Evac, one route | 9 | 10 | 3 | 2 | 2 |
| River Street Bridge, one route | 9 | 3 | 5 | 4 | 4 |
| Hovertruck Repair Depot, route with Gold Key lockers | 8 | 5 | 6 | 4 | 3 |
| Hovertruck Repair Depot, route with regular lockers only | 5 | 3 | 4 | 2 | 0 |
| Cargo Field, routes with one locker | 1 | 1 | 1 | 0 | 0 |
| Cargo Field, route with ten lockers | 10 | 9 | 12 | 1 | 2 |
| Street Palisade, full layout | 5 | 6 | 4 | 6 | 0 |
| Abandoned Construction, full layout | 5 | 5 | 2 | 0 | 0 |

[measured] The two nine-locker routes above attempt **13** Tier 1 and 2
draws at Dusted Hover-Evac and **8** at River Street Bridge. Both can
hold all the room's ordinary Tier 3 and 4 prizes. All of Hovertruck
Repair Depot's Tier 4 slots are in Gold Key lockers. The five-locker
route has nowhere to place Tier 4. At PL 3, a military-security room
with the ordinary Tier 4 recipe enabled requests five or six such
prizes. A route with zero Tier 4 slots loses every prize that recipe
successfully picked.

[measured] This happened in play. A Street Palisade Kill Boss job
reported Tier 4 loot with no matching locker. A River Street Bridge
Treaty Battle and Treaty Siege Battle reported the same failure for
both tiers. Those captures establish that the loot can go unplaced.
They are from a later campaign and give no PL 3 frequency.

#### Tier 1 and Tier 2

[measured] These are the odds for the first draw from each ordinary room
pool at mission PL 3. The Tier 2 figures average over the possible room
recipes. Mission objectives and Leverage can add loot.

| Tier 1 target | File | Consumable | CredChip | Crafting cubes |
|---|---:|---:|---:|---:|
| Corporate, including KEMCO | 60.6% | 16.5% | 16.5% | 6.4% |
| Military security | 28.6% | 50.0% | 10.7% | 10.7% |
| Gang or syndicate | 57.1% | 21.9% | 11.4% | 9.5% |

[measured] A file entry gets three tickets. For the other entries in these
pools, Common gets six tickets, Rare gets three and Epic or Legendary
gets two. Repeated rows each get tickets. The military security pool has
three Common U-Suture entries. Together they have 18 of the 168 tickets,
so the first Tier 1 draw has a **10.7%** chance of an U-Suture. That's
the same combined chance as all six CredChip denominations in that pool.
The corporate and military security Tier 1 pools can both roll a $100k
CredChip. The gang or syndicate Tier 1 denominations are $1k, $5k and $10k.

| Tier 2 target | Blueprint | Ready-to-use gear | File | Consumable | CredChip or crafting cubes |
|---|---:|---:|---:|---:|---:|
| Corporate, including KEMCO | 43.1% | 27.3% | 17.3% | 5.5% | 6.8% |
| Military security | 39.4% | 39.8% | 12.2% | 8.6% | 0.0% |
| Gang or syndicate | 38.0% | 14.5% | 33.0% | 13.5% | 1.0% |

[measured] Building the Tier 2 pool adds a ready-to-use gear category on
every corporate or military security room using the ordinary recipe.
Gangs and syndicates add one about half the time. The military security
pick favours weapons. Weapons alone make up **18.5%** of its first Tier 2
draw, compared with **7.9%** for corporate and **2.9%** for gang or syndicate.
Weapon, attachment, armor and blueprint entries drawn from Tier 1 or
Tier 2 leave the pool. A second entry for the same item can still roll.
Files, consumables, CredChips and cubes return to the pool.

#### Tier 3 and Tier 4

[measured] Stronger slots work from prizes the room has already picked.
For each category requested, the factory draws the listed number of
eligible rows with equal weight and without replacement within that
request. It then allocates those picks to lockers. As a result, the
richest CredChip is just as likely as the least valuable one **within
one cash request**. This differs from the Tier 1 weighted CredChip draw.

| Tier 3 target | Cash requested for the whole PL 3 room |
|---|---|
| Corporate, including KEMCO | About half the time it adds one chip. The possible amounts are $1k, $5k, $10k, $25k, $50k and $100k. The average when it adds one is $31.83k. |
| Military security | Two picks, each from $10k, $25k, $50k and $100k. Combined expected value is $92.50k if both are placed and collected. |
| Gang or syndicate | One pick from $5k, $10k and $25k. The average is $13.33k. |

See the [room's full request recipes](#tier-3-and-tier-4-requests-by-mission-pl)
for the other Tier 3 picks.

[measured] If the mission enables Tier 4, the shared gear part of the
recipe initially requests a weapon about 62.5% of the time, an attachment
50% and armor 37.5%. Some outcomes request two types. This is one part of
the room's recipe and precedes any trimming or box placement. When it
requests a weapon on a PL 3 job, the starting weapon range is **PL 2–5
corporate, PL 2–4 military security, or PL 1–3 gang or syndicate**. That
changes which identical gear items can show up. A PL 5 Guardian Class
assault rifle fits the corporate range in this roll. Among the weapon
rows that fit, **41.0%** are PL 4 or 5 for corporate targets, **23.3%**
are PL 4 for military security, and **0%** are PL 4 or 5 for gangs
and syndicates.

The factory can distribute spare Tier 3 or 4 picks among compatible
boxes. The chances above describe the first slot draw or the requested
room prizes as labelled. Finding a specific item across an entire
mission also depends on the map slots and any extra loot the job adds.

[Sources and calculation](#gear-and-file-evidence)

### Tier 3 and Tier 4 requests by mission PL

[measured] These are the ordinary procedural room's item requests when
both tiers are enabled. Each listed item counts once, including a
stack of cubes. The table describes the categories before the game
trims an overloaded request list or looks up eligible items.

| Target and tier | Items requested at PL 1–3 | Changes starting at PL 4 |
|---|---|---|
| Corporate, including KEMCO, Tier 3 | One research file, one cube stack (blue ×2, ×5 or ×8, or red ×2, ×4 or ×6), one expanded equipment plan, one ready attachment and one medical, tech or grenade plan (equal chances, +1 PL). Independent 50% chances for a ready weapon (+1 PL) and a CredChip ($1k, $5k, $10k, $25k, $50k or $100k). | Adds a 50% chance of a broad equipment plan. |
| Military security, Tier 3 | One research file, two stacks of five cubes, two CredChips ($10k, $25k, $50k or $100k each) and one ready gear pick. Gear is 50% weapon (+1 PL), 33⅓% attachment (+2 PL), 16⅔% armor (+2 PL). | One CredChip has a 50% chance of being replaced by an expanded equipment plan. |
| Gang or syndicate, Tier 3 | One criminal file, one stack of two cubes, one CredChip ($5k, $10k or $25k), one standard equipment plan and one ready gear pick (+1 PL). Gear is ⅓ weapon and ⅔ attachment. | Adds a 50% chance of an expanded equipment plan. |
| Corporate, including KEMCO, Tier 4 | One stack of five cubes, one standard equipment plan and one research file. Independent 50% chances for a corporate file and for each of two broad equipment plans. Also rolls the shared ready gear below. | The research file is replaced by an expanded equipment plan. |
| Military security, Tier 4 | One CredChip ($5k, $10k or $25k), one corporate file, one ready attachment (+2 PL), one standard equipment plan and a 50% chance of a broad equipment plan. Also rolls the shared ready gear below. | Adds two independent 50% chances, one for a weapon or drone weapon plan and one for another standard equipment plan. |
| Gang or syndicate, Tier 4 | One tech consumable (+2 PL), one stack of two cubes, one criminal finance file, one standard equipment plan and one ready attachment (+1 PL). Also rolls the shared ready gear below. | The dedicated ready attachment has a 50% chance of being replaced by an attachment plan. |

[measured] The **shared Tier 4 ready gear** roll asks for a weapon
(50% of rolls), an attachment (25%) or armor (25%). Each outcome has
a 50% chance of adding a second piece. A weapon adds an attachment,
an attachment adds armor and armor adds a weapon. The table below
gives the initial item PL band for this roll. The first two numbers
in each faction cell are the total item requests for Tier 3 and
Tier 4 after trimming, before checking the item pools.

| Mission PL | Corporate T3 / T4 | Corporate gear | Military T3 / T4 | Military gear | Gang T3 / T4 | Gang gear |
|---:|---:|---:|---:|---:|---:|---:|
| 1 | 5–7 / 4–6 | 1–3 | 6 / 5–6 | 1–2 | 5 / 6 | 1 |
| 2 | 5–7 / 4–6 | 2–4 | 6 / 5–6 | 1–3 | 5 / 6 | 1–2 |
| 3 | 5–7 / 4–6 | 2–5 | 6 / 5–6 | 2–4 | 5 / 6 | 1–3 |
| 4 | 5–7 / 4–6 | 3–6 | 6 / 5–6 | 2–5 | 5–6 / 6 | 2–4 |
| 5 | 5–7 / 4–6 | 4–7 | 6 / 5–6 | 3–6 | 5–6 / 6 | 2–5 |
| 6 | 5–7 / 4–6 | 5–8 | 6 / 5–6 | 4–7 | 5–6 / 6 | 3–6 |
| 7 | 5–7 / 4–6 | 6–9 | 6 / 5–6 | 5–8 | 5–6 / 6 | 4–7 |
| 8 | 5–7 / 4–6 | 6–10 | 6 / 5–6 | 6–9 | 5–6 / 6 | 5–8 |
| 9 | 5–7 / 4–6 | 6–10 | 6 / 5–6 | 6–10 | 5–6 / 6 | 6–9 |
| 10 | 5–7 / 4–6 | 6–10 | 6 / 5–6 | 6–10 | 5–6 / 6 | 6–10 |

[measured] Standard equipment plans can be weapons, drone weapons,
attachments, built-in weapon upgrades or Rare merc armor. Expanded
adds higher-rarity merc armor plans. Broad also adds PL 6–8
stealth and heavy armor plans and PL 1–4 drone armor plans. PL 5 reweights the plan
categories across these rolls. PL 7 reweights the broad roll again.
For example, the three extra categories in a broad roll together
get 6.2% of the category draws at PL 5–6 and 8.7% at PL 7+, before
checking which items are eligible. The game chooses a category first.
If the category has no eligible item even after widening the band,
that request can produce nothing. Corporate Tier 3 tech and grenade
plans can resolve as early as mission PL 1. The medical plan first
has eligible items at mission PL 3. The files in these recipes
include reports, dossiers, invoices, and V-Chip parts.

## Mission generation

The native findings are [measured] from the Windows `GameAssembly.dll` in
Steam build 27018064. Static rows come from the developer's
[content database](static-data.md), `Official/data.db`. The campaign examples
come from the September `sheets/raw-save` capture.

| Table | Database | Holds |
|---|---|---|
| `MissionLootModel` | DataDb | Candidate rows keyed by `MissionLootId`, grouped by `LootGroupId` |
| `LootBoxDataModel` | DataDb | Box placement, map box ID, box type, four assignment slots and an optional loot ID |
| `LootBoxAltPathDataModel` | DataDb | Alternate-path box membership by map GUID and box ID |
| `GameMissionLootModel` | GameDb | Generated locker contents by mission, room and box |
| `GameMatrixHostFileModel`, `GameMatrixHostAccountModel`, `GameMatrixHostBlueprintModel` | GameDb | Generated contents by host and node |

The `LootAssignmentType` enum is Red Key (1), Blue Key (2), Gold Key (3),
Random Tier 1 (4), Exact (5), None (6), Random Tier 2 (7), Random Tier 3 (8)
and Random Tier 4 (9). These are assignment slots on a box placement.

[measured] For procedural jobs, `MissionFactory.ProcGenerateLootLists` builds
the room's requests. `ProcessMissionRequest` resolves the pools, matches
placements on the selected map and path, and persists the contents. Opening a
locker reads its existing rows through `BasicLootBox.GetLootBoxItems` and
`GameDb.ReadGameMissionLootsByLootBox`. Trese Brothers also confirmed that
jobs generated before a loot-table update keep their existing loot.
[Developer confirmation](https://steamcommunity.com/app/1021210/eventcomments/4522262793490092735/#c4522263004097452180)

### Faction affinity

[measured] The ordinary physical recipe branches on the opposing faction's
`FactionClass`. For example, the Tier 1 corporate branch requests corporate
files (3000, 3003), nano items (1009, with a +2 PL offset), CredChips (4000)
and NBS (5002). The criminal branch requests criminal files (3001, +1),
street drugs (1003, +1), lower-denomination CredChips (4001) and NBS (5001).
These are inputs to the tier pool. The box's assignment slots draw from that
pool. Evidence is `MissionFactory.ProcGenerateLootListsFromProcGenRequest`
and `ProcGenerateLootLists`, `FactionModel` rows 4 and 15, and the named
`MissionLootModel` groups. The developer's faction rebalance gives a
separate Milsec example with more ready-to-use gear and fewer blueprints.
[Trese Brothers' loot rebalance](https://steamcommunity.com/games/1021210/announcements/detail/580514905803724097)

### Power Level and rarity

- [measured] A group request looks up `PowerLevelUnscaled +
  MissionLootRequestModel.PowerLevelOffset`, with the lookup ceiling clamped
  to 0–10. For the initial lookup, the candidate band is as follows. Rows
  with `MissionLootModel.PowerLevel = 0` are always eligible for that group.
  Evidence is `MissionFactory.ProcessMissionRequest` and
  `DataDb.ReadMissionLootsByGroup`.

  | Lookup PL after applying the group offset | 0–1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |
  |---|---|---|---|---|---|---|---|---|---|---|
  | Initial candidate PL band | 0–1 | 0–2 | 1–3 | 2–4 | 2–5 | 3–6 | 4–7 | 5–8 | 6–9 | 6–10 |

- [measured] On a sparse pool, the factory retries the same group with a
  wider window, which can lower the floor. Room Tier 1 retries at three rows
  or fewer. The Room Tier 3 and Tier 4 group paths retry on an empty pool.
  The November capture logged nine retries for group 2000. Evidence is
  `MissionFactory.ProcessMissionRequest`, `DataDb.ReadMissionLootsByGroup`,
  and `Logs/Nov29.txt` lines 4057–4065.
  [Trese Brothers' high-PL loot update](https://steamcommunity.com/games/1021210/announcements/detail/571520933631623654)
- [measured] `MissionLootModel.Rarity` controls a candidate's weight in the
  physical tier rollers. The weights are 6 at rarity 0, 3 at rarity 1, 2
  at rarity 2 or 3, and 1 otherwise. File candidates enter those rollers
  at weight 3. The rollers key on candidate position, so two otherwise
  identical rows contribute twice the initial weight of one where both
  enter the roller. Evidence is `MissionFactory.ProcessMissionRequest`
  and `CalculateLootWeightFromRarity`.
- [measured] A physical file gets a fresh rarity roll and its own item PL
  from unscaled mission PL `P`. The ordinary roll is
  `max(1, floor(0.75P) + d(floor(0.25P)))`, with zero added for a
  zero-sided die. At mission PL 7 that gives file PL 6. The file's stored
  faction is the opposing faction. Evidence is
  `MissionFactory.FinalizeMissionLootModel`, `MathUtil.RollWeightedHeavy`
  and `MathUtil.RollRarity`.

### What sets a locker's value

[measured] The room request supplies the candidate groups and, for Tier 3
and Tier 4 group requests, the number of picks. The map supplies compatible
slots. Boxes can carry several entries because the factory processes up to
four assignment slots per box. It also has a pass for placing leftover
Tier 3 and Tier 4 picks. A missing tier slot can leave authored loot without
a matching box. Evidence is `MissionFactory.ProcessMissionRequest`,
`LootBoxDataModel`, and `Logs/Nov7f.txt` line 420.

[measured] CredChip group 4001 contains $1k, $5k and $10k. Group 4002
contains $5k, $10k and $25k. Group 4003 contains $10k, $25k, $50k and
$100k. All those rows have PL 0. At victory the Credits branch pays the
row's `LootKey` directly. The File branch uses the key as a `MatrixFileId`
and stores ordinary files in the same model as Matrix downloads. File PL
and rarity enter the Cold Storage base price. Evidence is
`MissionLootModel` rows 406–415, the `CredChip.Name.*` locale keys,
`View_MissionRoomVictoryReward.UpdateLoots` and
`GameFileDownloadModel.CalculateBasePrice`.
[Cold Storage pricing](matrix-hacking.md#loot-quality)

### When missions raise loot PL

[measured] The verified boosts widen or shift the eligible PL band
for a particular pool. Weapons, armor and blueprints keep their own
item PL. Ordinary physical and Matrix loot start from the job's
unscaled PL, then apply the relevant pool's rules.

| Where | What changes |
|---|---|
| Ordinary procedural lockers | The opponent and loot category set the offset. For the shared Tier 4 ready gear roll, corporate targets use mission PL +2, military security +1, and gangs or syndicates +0. |
| Shadow Site prize lockers | The game rolls +2 or +3 with equal chances for the batch of special prizes selected for the second stage. It chooses a prize from each selected pool using the boosted PL. |
| Plan B and Black Site Splicing | A special Tier 2 locker pool looks up medical blueprints at mission PL +1. On a PL 3 run the Medical Kit and Medi-Cloud plans qualify at item PL 4. |
| Ordinary Matrix manufacturing nodes | The blueprint ceiling is mission PL +1 for corporate targets and KEMCO, mission PL for military security, and mission PL −2 for gangs and syndicates. |
| Extra Matrix stock on procedural jobs | The standard corporate and military-security supplement uses mission PL +1 for its tech and medical plan pool. On a PL 3 military-security job, this admits the PL 4 Medi-Cloud plan. The ordinary manufacturing roll on that host has a PL 3 ceiling. |
| Cube Run Matrix hosts | The L-Grid Field supplement uses +1 and can include the PL 3 Ion Supercharger plan from mission PL 2. The NanoFab East Apron supplement uses +2 and can include PL 5 Nano-Medical Kit and Bio-Stitch Cloud plans from mission PL 3. |

[measured] For example, a PL 6 Shadow Site rolling the Warner-Braun
raildart blueprint pool uses a PL 8 or PL 9 lookup. The PL 8 lookup
can pick a PL 5 Braun Raildart or PL 7 Braun Raildriver blueprint.
The PL 9 lookup can pick the Raildriver or the PL 9 Braun Railspike
blueprint. The Railspike has a **25%** chance in this worked pool,
because the +3 roll and the pick from the two eligible plans each
have a one-half chance.

[measured] For Matrix files, an ordinary roll gets its own file PL.
Extra files placed from a loot list can instead pick up a minimum
PL from the file's definition. In a PL 3 KEMCO host the ordinary
KEMCO Invoices III is PL 2. The same file placed from the supplemental
list has a floor of PL 4. Averaging over ordinary rarities, those
two item PLs are worth $14.50k and $17.05k at base sale prices.
A pool offset alone can have zero effect. In Loophole Heist, the
extra host stock looks up +2, and all entries in those pools
qualify at every lookup PL.

Trese Brothers raised the starting floor of the standard loot lookup
for high-PL jobs in Update #49. The [shipped lookup bands](#power-level-and-rarity)
give the current floors. The ordinary Matrix blueprint roller uses
its own ceiling-only lookup.

### Gold Key areas

[measured] `GoldKeyLootBox` is the map box type. The `GoldKey` assignment
enum is a separate slot for the key item. The static data has 47 Gold Key
boxes across 16 map GUIDs, with 2–4 authored boxes on each. The primary
assignment slots are:

| Box type | Tier 1 | Tier 2 | Tier 3 | Tier 4 | Red or Blue Key |
|---|---:|---:|---:|---:|---:|
| Basic, 478 boxes | 245 | 123 | 63 | 40 | 7 |
| Gold Key, 47 boxes | 11 | 9 | 13 | 14 | 0 |

[measured] The stage's explicit `RoomLootStoryRandom` entries use
regular lockers. The factory removes Gold Key boxes from that pass's
destination list. Gold boxes have special handling for Tier 3 picks.
If the Tier 3 roller returns one
of the key-item rows 1–3 for a Gold box, that slot skips it. The leftover
Tier 3 pass sends those key rows to basic boxes when a compatible one is
available. Ordinary files inside Gold lockers still go through
`FinalizeMissionLootModel` and its normal file rarity roll. Evidence is
`MissionFactory.ProcessMissionRequest`, its Gold-box predicate, and
`MissionLootModel` rows 1–3.

[measured] In the captured PIANO RUN, Gold box 9 on River Street Bridge
contained a Common (rarity 0) Underworld Analysis file at PL 6. The join is
`GameMissionLootModel` row 1851 to `GameMissionRoomModel` row 131,
`RoomTypeModel` row 119 and `LootBoxDataModel` row 290 at map GUID
`8e8b23d9`. The shipped locale describes pre-mission Leverage as the
route to the Gold Key. Trese Brothers described Common loot in these boxes
as unintended and has shown that a Gold Key area can also contain a
Matrix host. Evidence for access is
`Official/en-US.json`, `Mission.Doors.GoldKey.LeverageRule`.
[Developer response on Common drops](https://steamcommunity.com/app/1021210/discussions/0/845132622315295371/#c845132622315298684)
[Hovertruck Repair Depot announcement](https://steamcommunity.com/games/1021210/announcements/detail/505066838869148161)

### Physical loot versus Matrix hosts

| | Physical locker | Matrix host |
|---|---|---|
| Ordinary pool | Room tier and faction-class recipe, drawing from `MissionLootModel` | Host and node type, drawing from faction-appropriate file/account groups and lootable blueprints |
| Stocking | Physical gear, consumables, CredChips, NBS, file chips and blueprints | File, account and blueprint slots, plus authored or supplemental placements |
| Item PL | Group offset changes eligibility. Physical files get a separate PL roll | Ordinary files keep their rolled PL. Downloaded accounts and blueprints use their listed PL |
| Specific faction | Physical file provenance is set from `AgainstFactionId` | Ordinary blueprints allow `BlueprintModel.Faction = 0` or the exact `AgainstFactionId` |

- [measured] For ordinary Matrix files, corporate classes 1 and 2 use file
  group 1, with KEMCO using group 5 instead. Both corporate paths share
  the [Source Code unlock](#source-code-starts-at-pl-6). Criminal classes 4 and 5
  use group 3. Milsec class 3 draws from groups 2 and 4. The ordinary
  Matrix blueprint cap is unscaled PL +1 for corporate classes 1 and 2
  and −2 for criminal classes 4 and 5, clamped to 1–10 for those branches.
  Evidence is `MatrixFactory.ProcessMatrixRequest`, `BuildFileRoller`,
  `BuildAccountRoller`, `BuildBlueprintRoller`,
  `DataDb.ReadBlueprintsByPowerLevel`, and `FactionModel` rows 4, 7, 15
  and 16. [Matrix node stocking and sale prices](matrix-hacking.md#loot-quality)
- [measured] ALLEYWAY CALL had unscaled PL 9 and scaled PL 18. Its basic
  box 4 and Matrix host 137 both held Research Report IV at PL 8. The
  physical copy was rarity 1 and the host copy was rarity 0. Evidence is
  `GameMissionModel` row 118, `GameMissionRoomModel` row 136,
  `GameMissionLootModel` row 1904, `GameMatrixHostModel` row 137,
  `GameMatrixHostFileModel` row 791, `LootBoxDataModel` row 105,
  `MissionLootModel` row 3013 and `MatrixFileModel` row 74.

The campaign capture establishes stored outcomes. Its table sweep retains
observed rows, with no roll-by-roll trace or repeated sample of otherwise
identical Gold Key and ordinary locker assignments. A universal Gold Key
value multiplier or observed drop rate remains [unverified] in this capture.

### Gear and file evidence

- The catalogue counts unique ready item keys within each target's
  ordinary recipe. In `MissionFactory.ProcGenerateLootLists`, the
  consumable requests reference groups 1009 and 1001 for corporate,
  1000, 1002 and 1001 for military security, and 1003, 1002 and 1001 for
  gangs. Join `MissionLootModel` type 2 to `ItemModel.ItemTypeId`.
  Consumable plans use 2000–2002 for corporate, 2000, 2002 and 2003 for
  military security, and 2002–2003 for gangs. Join type 1 to
  `BlueprintModel.BlueprintId` and class 3 output to `ItemModel.ItemTypeId`.
  The broad blueprint helper adds 40003, 40007 and 40011. All three
  target recipes include the weapon plan group 50000 and the two weapon
  modification plan groups 60000–60001 through the helper. Sample
  `MissionLootModel` rows are 737 (EagleSight), 750 (FK-17 Blink),
  1895 (Armor Pen 3) and 12122 (Haze Lattice). The physical loot query is
  `DataDb.ReadMissionLootsByGroup` and selects by group and PL.
- The Matrix catalogue counts `BlueprintModel` rows with `Lootable = 1`
  by blueprint class and target. The PL 3 columns count neutral rows
  with item PL at or below 4, 3 and 1 respectively. The named-faction table
  groups the remaining rows by `Faction`, joined to `FactionModel`.
  The ordinary routine in `MatrixFactory.BuildBlueprintRoller` reads the
  target and sets the ceiling at RVA C1BF1D–C1BFC2, samples the PL-qualified
  list through the 50-row `DataDb.ReadBlueprintsByPowerLevel` overload,
  and keeps neutral or exact-target plans at C1C033–C1C08C. Sample
  `BlueprintModel` rows are 24 (Nano-Medical Kit), 101013 (EagleSight),
  102007 (FK-17 Blink), 200117 (Armor Pen 3) and 309211 (Haze Lattice).
- The ready-to-use gear counts group the ordinary `MissionLootModel`
  weapon (100000), armor (6000) and attachment (8000) entries by
  `PowerLevel`. `LootKey` identifies the item in its own equipment table.
  `ArmorModel.ArmorClass` separates merc from drone armor. The PL 8
  Zimbabwe M12 is loot row 101027. The Tier 4 weapon path in
  `MissionFactory.ProcGenerateLootLists` gives it a ceiling shift of
  +2 corporate, +1 military security, or 0 gang/syndicate.
  `ProcessMissionRequest` passes that ceiling to
  `DataDb.ReadMissionLootsByGroup`.
- Ordinary Matrix plan examples are `BlueprintModel` rows 102012,
  309211 and 101013. Their eligibility is in
  `MatrixFactory.BuildBlueprintRoller` and
  `DataDb.ReadBlueprintsByPowerLevel`. The query samples plans before
  applying the exact-faction test. Loot row 1895 links to the PL 10 Armor
  Pen 3 plan. Its use is described by the locale key
  `Crafting.WeaponMod.BlueprintIntrinsic.Rule`.
- `MatrixFactory.BuildFileRoller` and `BuildAccountRoller` add each
  candidate at default weight 1. `ProcessMatrixRequest` uses
  `DynamicWeightedRandomizer.NextWithRemoval`. The data sources are
  `MatrixFileModel` file groups 1 (corporate), 2 and 4 (military security),
  3 (gang and syndicate), 5 (KEMCO), and 6 (Source Code). Ordinary
  `BankAccountModel` groups are 1 (corporate, including KEMCO), 2
  (military security), and 3 (gang and syndicate). The means enumerate
  every candidate and rarity outcome. File means also enumerate the
  mission's item-PL roll. Use the native float32 rounding and both
  truncations in each [base-price calculation](matrix-hacking.md#loot-quality).
- The account price model also reproduces the `BasePrice` of all 25
  rows in `sheets/raw-save/GameBankAccountModel.csv`. Their PL and
  amount match their authored accounts. For example, captured row 224
  is Legendary at PL 2 with a base price of $19k. Its authored
  `BankAccountModel` row 21 has PL 2 and a base amount of $9k.
- For the basic PL 6 locker draw, use the initial weights in
  `MissionFactory.ProcessMissionRequest` and the faction recipes in
  `ProcGenerateLootLists`. Total file, consumable, CredChip and cube
  weights are 66/18/18/7 corporate, 48/45/18/18 military security, and
  60/14/12/10 gang/syndicate. The conditional file mean uses each
  file candidate's `MatrixFileModel.FilePrice` and the normal file
  rarity and item-PL rolls.
- Both corporate branches in `MatrixFactory.BuildFileRoller` add
  18 Source Code parts above unscaled PL 5. The other corporate pool
  contains 22 ordinary files. KEMCO's contains 16. The six
  `MatrixFileSetModel` rows are 3, 18–20 and 30–31. Nuke II (FAS) is
  `CyberdeckProgramModel` row 52 with `ServiceOptionId = -1`. The
  three-file limit first appears in `SafehouseModuleModel` row 25.
- PL 3 map examples use `RoomTypeModel` row 119 and
  `LootBoxDataModel` rows 282, 283, 289 and 290. The four slot fields
  are read in `MissionFactory.ProcessMissionRequest`.
- The PL 3 first-draw tables combine the ordinary faction recipes in
  `MissionFactory.ProcGenerateLootLists` with the candidate windows of
  `DataDb.ReadMissionLootsByGroup` and the weights of
  `CalculateLootWeightFromRarity`. Tier 1 total weights for file,
  consumable, CredChip and cube are 66/18/18/7 corporate, 48/84/18/18
  military security, and 60/23/12/10 gang/syndicate. Tier 2 probabilities
  average each normalized pool over the `MathUtil.NextDice` and
  `NextBool` branches and the weighted category choices in
  `ProcGenerateBlueprintLoot`. Mission and stage additions are outside
  this comparison. The lower-tier roller removes the entry, then
  explicitly reinserts reusable item types in `ProcessMissionRequest`.
- Tier 3 cash amounts are `MissionLootModel` rows 400–405 and 409–415.
  Tier 3 and Tier 4 request quantities are applied when
  `ProcessMissionRequest` calls `RandomElementWithRemove` on each
  request's group. The four-way Tier 4 gear roll and its faction offsets
  are in `ProcGenerateLootLists`. The same method can trim its Tier 4
  request list to six before resolving it against a map. The Guardian
  Class is `MissionLootModel` row 101010. The same ordinary weapon
  group contributes 16 of 39 rows at PL 4+ for corporate targets,
  7 of 30 for military security, and 0 of 25 for gangs or syndicates.
- PL 3 candidate counts use each selected group's complete starting list
  in `ProcessMissionRequest`, before any draw. For Tier 2, enumerate the
  recipe's category branches in `ProcGenerateLootLists` and resolve each
  group with `ReadMissionLootsByGroup`. The blueprint helper
  `ProcGenerateBlueprintLoot` writes its third argument to
  `MissionGroupCount`. Its result uses the default `PowerLevelOffset`
  of zero. The Tier 3 and 4 request counts
  sum `MissionGroupCount` in those recipes after the request-list trim.
  River Street Bridge has Tier 3 slots in `LootBoxDataModel` rows 284,
  286, 287 and 290. For overflow, `ProcessMissionRequest` records one
  box-list entry per successful assignment. Each surplus non-key prize
  uses `RandomElement` on its tier's list, which selects an index with
  `Random.Range(0, Count)` and leaves the list intact. The separate
  `RoomLootStoryRandom` pass removes Gold boxes from its destination list.
- The map comparison joins `RoomTypeModel.LevelGUID` to
  `LootBoxDataModel.LevelGUID`, then counts all four assignment columns.
  `ProcGenerateRoomRequest` uses the job's route override or picks
  from its allowed options. `ProcessMissionRequest` keeps a locker
  if its base path is zero or
  matches the stage, or if a supplemental `LootBoxAltPathDataModel`
  row matches the stage. A negative row for that path then removes
  it. The supplemental join uses both `LevelGUID` and `LootBoxId`.
  The table's routes appear in `PlayerSpawnModel` rows 170 (Dusted
  Hover-Evac), 319 (River Street Bridge), 69 and 74 (Hovertruck Repair
  Depot), and 518–520 (Cargo Field). The full-layout examples are
  `RoomTypeModel` rows 86 and 81 with `LootBoxDataModel` rows
  271–275 and 147–151 respectively. Captured warnings are in
  `Logs/Nov7f.txt` rows 408 and 420, `Logs/Nov7c.txt` rows 441 and
  446–452, and `Logs/Nov7d.txt` rows 437 and 449–454.
- The per-PL tables are the ordinary `ProcGenerateLootLists` branches
  selected by the target's `FactionClass` (official `FactionModel`,
  including rows 4, 7, 9 and 16). `ProcGenerateLootListsFromProcGenRequest`
  passes `UnscaledMissionPowerLevel` and the two tier flags. Classes 1/2,
  3/6 and 4/5 share the three recipes. In the shipped executable the
  three Tier 3 branches start at RVAs E0553C, E05AE9 and E0586A,
  and Tier 4 at E05D69, E0617A and E05FB1 respectively. The Tier 4
  gear roll begins at E063D4. Both lists are ordered by a fresh
  `NextBool` per request before trimming. At eight ordinary Tier 3
  requests the game removes one, and Tier 4 keeps at most six.
  Tier 3 Military has two items in its high-value cube request.
  `ProcGenerateBlueprintLoot` sets the category weights and the
  requested item count. Its second argument 0/1, 2 or 3 corresponds
  to standard, expanded or broad. The broad extra categories use
  `MissionLootModel` groups 40003, 40007 and 40011. Join to
  `BlueprintModel` by blueprint ID and `ArmorModel` by output ID.
  The three groups contain stealth, heavy and drone armor respectively.
  The corporate consumable plan start levels are from groups
  2000–2002 with the +1 offset. Cash and NBS stacks come from
  `MissionLootModel` rows 400–405, 409–415 and 500–511.
- For the Shadow Site examples, `BuildMissionRequest_M_PGen_Blacksite`
  rolls the bonus before it loops through the prize pools. It queries
  `ReadMissionLootsByGroup` with the unscaled mission PL plus that
  bonus, picks a random eligible row, and passes the exact loot ID
  to the second stage. The Raildart, Raildriver and Railspike are
  `MissionLootModel` rows 9000–9002 joined to `BlueprintModel`
  and `WeaponModel`.
- `BuildMissionRequest_M_SynDebts_M0` and
  `BuildMissionRequest_M_Amnesia_M0` put a +1 medical plan request
  in Room Tier 2. The two eligible item-PL 4 plans are
  `MissionLootModel` rows 108 and 111. `ProcGenerateLootLists`
  adds +1 to the supplemental plan pool shared by corporate and
  military-security rooms. The PL 4 Medi-Cloud entry is row 311.
- `BuildMissionRequest_M_BroDear_M1` adds +1 to the first room's
  Matrix list and +2 to the second room's list. The Ion Supercharger
  and two PL 5 plans are `MissionLootModel` rows 156, 168 and 169.
  `BuildMissionRequest_M_SynDebts_M3` requests the two Loophole
  pools at +2. Both lists contain only PL 0 eligibility rows.
  `ProcessMissionRequest` resolves those requests against unscaled
  mission PL plus the offset. `TryToPlaceLootListInMatrixNodes`
  applies the file minimum before inserting the host row.
  `MissionLootModel` row 243 points to `MatrixFileModel` row 59
  for KEMCO Invoices III. `BuildFileRoller` supplies its ordinary
  KEMCO pool. Its expected sale prices use the ordinary rarity roll
  and `GameFileDownloadModel.CalculateBasePrice`.

## Loot group IDs

[measured] The shipped `MissionLootModel` has 186 distinct group IDs.
The capture's `_id_constants.csv` names 48 `MissionLootGroupIds` and
14 `MatrixMissionLootGroupIds`.

| Family | Ids |
|---|---|
| Items | `ItemMedical` 1000, `ItemCorporateTech` 1001, `ItemStreetGrenades` 1002, `ItemStreetDrugs` 1003, `ItemNano` 1009 |
| Credits and currency | credit chips 4000–4003, `SkyriseInfluenceChips` 4004, NBS cubes 5000–5002 |
| Gear | `Armor` 6000, `WeaponMod` 8000, `Weapon` 100000 |
| Rewards and blueprints | `BlacksiteRewards_*` 9000–9045; blueprint groups (2000-series, 40001–40011, 50000, 60000/60001) |

The Matrix and V-Chip groups:

| Id | Class | Name | Kind |
|---|---|---|---|
| 3000–3003 | `MissionLootGroupIds` | `FilesCorp`, `FilesCriminal`, `FilesCriminalFinancial`, `FilesCorpTechnoReports` | Faction files |
| 21001 | `MatrixMissionLootGroupIds` | `SyndicateMatrixHost` | Story Matrix host |
| 22001 / 23001 | `MatrixMissionLootGroupIds` | `CubeRunMatrixLootRoom1` / `2` | Story Matrix host |
| 24001 / 25001 | `MatrixMissionLootGroupIds` | `M_CarnivoreRoom1` / `2` | Declared, no rows |
| 26001 / 27001 | `MatrixMissionLootGroupIds` | `M_LoopholeHost1` / `2` | Story Matrix host |
| 28001 / 28002 | `MatrixMissionLootGroupIds` | `SibSalvCargo` / `SibSalvPrison` | Story Matrix host |
| 29000 | `MatrixMissionLootGroupIds` | `ProcGenCorp` | Proc-gen Matrix host |
| 30000–30002 | `MatrixMissionLootGroupIds` | `SafehouseTokenInjectFiles1`–`3` | Hacking Station tiers 1–3 |
| 30003 | `MatrixMissionLootGroupIds` | `SafehouseTokenInjectFilesVChips` | Hacking Station, set files |
| 30004 | `MissionLootGroupIds` | `SkyriseVChips` | Field Ops loot box, set files |

- 30003 and 30004 have identical contents (39 rows each).
- The 30000-series tiers match the Hacking Station's `TokenLevel` 1–3 in `SafehouseModuleModel`. The Hacking Station is the only `MatrixConnect = 1` module; it generates 2–9 tokens at 40→16 turns each.

## Matrix file sets (V-Chips)

This section works through Paula Law's and Dr. Ocular's Parts I–V. All eight splicer chips use the same mechanism, but not all of them are five-part sets.

### Layer 1: the part files (`MatrixFileModel`)

| MatrixFileId | Name | MinimumPowerLevel | FileSize | FilePrice |
|---|---|---|---|---|
| 149–153 | Paula Law's V-Chip Part I–V | 2, 3, 4, 4, 4 | 75–175 | 8–24 |
| 154–158 | Dr. Ocular's V-Chip Part I–V | 2, 3, 4, 4, 4 | 75–175 | 8–24 |

- All ten have `FileTypeId = 2` (`RegularFiles`) and `FileGroupId = 9` (`MatrixFileGroupIds.VChips`).
- Group 9 holds exactly 36 part files: groups 30003/30004 have 39 rows each, and 3 of those are duplicated Samdara Parts I–III.

### Layer 2: the set (`MatrixFileSetModel`)

| MatrixFileSetId | Parts | FileOutputId |
|---|---|---|
| 36 | 149–153 | 1035, Paula Law's V-Chip |
| 37 | 154–158 | 1036, Dr. Ocular's V-Chip |

- The output file has `FileActionTypeId = 2` (`CreateContactVCard`), which unlocks the splicer contact.
- The eight completed chips (1026, 1027, 1031–1036) are in no loot group. Compiling the set is the only way to get one.

### Layer 3: how parts drop

**(a) Mission loot tables.** Each chip has five `MissionLootModel` rows in each of five groups. Every row has `PowerLevel = 0` and `Rarity = 0`, so once a group is rolled, a part can drop at any mission power level.

| LootGroupId | Paula MissionLootIds | Ocular MissionLootIds |
|---|---|---|
| 30000 | 30616–30620 | 30608–30612 |
| 30001 | 30511–30515 | 30503–30507 |
| 30002 | 30548–30552 | 30563–30567 |
| 30003 | 6030–6034 | 6035–6039 |
| 30004 | 6069–6073 | 6074–6078 |

**(b) Matrix placement.** [measured] When the mission factory places a loot-list
file in a Matrix node, it raises the generated file's PL to at least
`MatrixFileModel.MinimumPowerLevel`. That floor is PL 2 for Part I, PL 3 for
Part II, and PL 4 for Parts III–V. Evidence: native
`MissionFactory.TryToPlaceLootListInMatrixNodes` and `MatrixFileModel` rows
149–158. See [Matrix hacking](matrix-hacking.md#loot-quality) for ordinary
node stocking.

### Availability across loot groups

| Chip | Loot groups |
|---|---|
| Dr. Samdara's | 3001, 30000–30004 |
| Goldstax's | 3002, 30003, 30004 |
| Splicer Mina | 3002, 30003, 30004 |
| Dr. Sevenfold's | 3003, 30000–30004 |
| Dr. Keros' | 3001, 30000–30004 |
| Vanta Drip's | 29000, 30000–30004 |
| Paula Law's | 30000–30004 |
| Dr. Ocular's | 30000–30004 |

Paula's and Ocular's chips are the only two with no themed group (no faction
file list and no story Matrix host). In the dumped rows, they are reachable only
through the safehouse and V-Chip groups [measured].

### Rule-engine levers

1. Add `MissionLootModel` rows (`LootTypeId = 3`, `LootKey` 149–158) to an existing group. For example, adding them to 3001 gives the same criminal-file exposure Keros and Samdara have.
2. Duplicate candidate rows to increase their pool weight. Groups 30003/30004 already contain repeated Samdara entries.
3. Raise `PowerLevel` to change candidate eligibility. Raising `Rarity` only changes weight in rollers that use the row's rarity.
4. Adjust `MatrixFileModel.MinimumPowerLevel` to change the file PL floor for
   Matrix loot-list placement.
5. Edit `MatrixFileSetModel`. Setting `MatrixFileId4/5` to 0 turns a five-part chip into a three-part chip.

Both drop paths write to per-save `GameDb` tables (`GameMissionLootModel`, `GameMatrixHostFileModel`, `GameFileDownloadModel`).

## Safehouse token injects

Loot-box family, Field Ops Center (`ModuleClassId` 15):

| Token type | In-game title | Effect |
|---|---|---|
| `InjectLootBoxLoot` | Delayed Shipments | Parent; opens a nested menu |
| `InjectLootBoxLootFiles` | Inject Loot Files | More faction files in loot boxes |
| `InjectLootBoxLootFilesVChips` | Inject Set Files | More file-set pieces in loot boxes |
| `InjectLootBoxLootCreds` / `…CredsRich` | Inject Credit Chips / Rich Credit Chips | More CredChips |
| `InjectLootBoxBlueprints` | Blueprint Shipping Error | More blueprints |
| `InjectLootBoxNBS` | Delayed NBS Shipments | More crafting supplies |

Matrix family, Hacking Station (`ModuleClassId` 5):

| Token type | In-game title | Effect |
|---|---|---|
| `InjectMatrixLootFiles` | Inject Matrix Files | Files on Matrix hosts |
| `InjectMatrixLootFileSets` | Inject Matrix Set Files | Set files on Matrix hosts |
| `InjectMatrixLootAccounts` | Inject Matrix Accounts | Financial instruments |
| `InjectMatrixLootFileBlueprints` | Inject Matrix Blueprints | Blueprints |

## Open questions

- [unverified] How the other 26 V-Chip parts divide across the remaining six
  completed chips.
- [unverified] The split by module was read from rule strings and class
  descriptions. No table binds a `TokenPurchaseTypeId` to a `ModuleClassId`.
  The two menus also overlap in play: spending the Face's talent charge in a
  room adds offers to that room, and the Face's Hacking talent tier 4 is
  labelled "Inject Set Files", the loot-box title.

## Related

- [`mission-rewards.md`](mission-rewards.md)
- [`overlays.md`](overlays.md)
- [`rule-engine.md`](rule-engine.md)
