<!--
  SOURCE of the store README (README schema v3.1). Edit THIS file, then run:  python3 fold-package.py
  The fold forges HexiumDist/README.md from it with ../libs-Tools/readme-forge/forge_readme.py. Never edit that output.
  Numbers come from the code through readme_gen.py; setting names go through {{key ...}}.
-->
# 🌾 LetItGrow

{{rune ᛒ | LETITGROW | A FARM THAT TENDS ITSELF | 3d8f4b}}
{{badge VERSION | {{version}} | 8b1e1e}}
{{badge SERVER & CLIENT | INSTALL ON BOTH | 1f4e79}}

| ⚡ **{{gen growth}}** | 🫐 **{{gen wild_count}}** | 🧑‍🌾 **{{gen reach}}** | 🌙 **All night** |
|:-:|:-:|:-:|:-:|
| growth speed out of the box | wild plants to farm | a Scarecrow's furthest reach | empty servers keep farming |

> *Nobody in the village ever saw old Ketil work his fields. His barley stood in straight rows, his carrots came up three for one, and the straw man at the heart of his farm was always busier than he was. Ask him his secret and he only shrugged: "Plant it once. Then let it grow."*

### Plant a field once. Come back to a full Silo.

LetItGrow gives you control of how crops and saplings grow (anywhere, and as fast as you like), a hover timer that says exactly when a plant is ready, and grid planting that lays out a whole field in one click.

Then it adds a **Scarecrow** and a **Farm Silo**. Together they harvest, sweep up and replant your crops on their own: while you watch, while you are across the map, and, on a dedicated server, while **nobody is logged in at all**.

---

{{rune ᛞ | NEW IN {{version}} | LETITGROW SPEAKS YOUR LANGUAGE | 8b1e1e}}

| You | It |
|---|---|
| **play in German, French, Spanish, Portuguese (BR), Russian, Polish, Chinese, Korean or Japanese** | every LetItGrow word follows your game language: the Scarecrow and Farm Silo panels and their tips, the build menu's Scarecrow and Farm Silo, the hover text and grow timers, the grid tool's messages, the server's answers |
| **play in English, or any other language** | nothing changes: English, as before |
| **want a word different** | fix it yourself, or add your own language, with no rebuild (see the Toolbox) |
| **press Esc on a LetItGrow panel** | the panel closes and that is all: the pause menu no longer opens behind it |
| **play in a long language** (Russian, German, Polish...) | {{version}}: every word fits its panel; nothing is cut off at the edges |

🔹 **Machine translated.** The nine languages are machine translations until a native speaker corrects them. Setting names in the config file, console commands, the farming export and the log stay English.

🔹 **Mixed versions:** {{version}} changes no synced setting and no network message, so a 0.4.x or 0.5.0 player still joins a {{version}} server, and the other way round. A player on an older LetItGrow simply sees English; the server's answers to a Scarecrow change reach a {{version}} player in their own language either way. A character that already knew the Scarecrow and Farm Silo is not shown them as new again.

---

{{rune ᛞ | SINCE 0.5.0 | THE FOREST GROWS BACK | 3d8f4b}}

**Fell a tree and its stump grows back into the same tree, 6 minutes later** ({{key Stump Regrow Seconds}}, real time).

🔹 **Same kind, same size, same spot** · 🔹 **Nobody has to be near:** the server regrows it, even while the server is empty, and time it was down counts · 🔹 **Chop the stump away and nothing comes back** there · 🔹 **A falling log no longer breaks its stump** · 🔹 Never two trees on one spot · 🔹 `letitgrow stumps` (server or host console) says how many are waiting · 🔹 {{key Stump Regrowth Enabled}} off puts vanilla stumps back

---

{{rune ᛞ | SINCE 0.4.1 | A PANEL THAT STAYS PUT | 3d8f4b}}

🔹 **Other mods' bushes are plantable** by themselves ({{key Plant Modded Pickables}}; `letitgrow pickables` lists them) · 🔹 **Drag the Scarecrow panel** by any empty part; it opens there next time · 🔹 **The crop list fits the screen:** it opens beside the panel and scrolls when a Silo holds many kinds of seed · 🔹 Scrolling a list no longer zooms the camera · 🔹 Works with 0.4.0 servers and players both ways

---

{{rune ᛞ | SINCE 0.4.0 | FORAGE THAT STAYS | 3d8f4b}}

**Magecap and Jotun Puffs you grow are no longer one pick and gone.**

| You | It |
|---|---|
| **pick one you grew** from its Cultivator sapling | it stays where it is, shows a small sprout and a *Regrows in* timer, and comes back (about {{gen regrow_inplace}} out of the box) |
| **leave them to a Scarecrow** | it harvests every regrowth |
| **plant the wild** | **Lingonberry bushes** join the list |
| **placed a wild plant through another mod** | a listed one now counts as planted: timer, Scarecrow harvest, removable |
| **build a Farm Silo** | it costs {{gen silo_cost}} (it was Iron nails), and taking down an old Silo returns Bronze nails |

🔹 **Wild Magecaps and Jotun Puffs, and ones you grew before this update, are still picked once** · 🔹 **Crops keep their seed loop:** one harvest, replanted from seed

---

{{rune ᚾ | BEFORE YOU INSTALL | READ THIS | b8860b}}

| | If… | Then… |
|---|---|---|
| 🛑 | you run a **dedicated server** | install LetItGrow on the **server** too. A server without it deletes every Scarecrow and Farm Silo it loads, Silo contents and all, for good. |
| 🤝 | your **server** runs LetItGrow | **every player needs it**, updated together with the server. Anyone without it, or with a copy older than 0.4.0, is turned away: their game would destroy a regrowing Magecap or Jotun Puffs. |
| 🚪 | you join a server **without** it | you still can. A server running LetItGrow **older than 0.4.0** you cannot. |
| 🗑️ | you **uninstall** it | a regrowing Magecap or Jotun Puffs that is bare at that moment is destroyed when its area loads. |
| 🌱 | you run another **plant-everything** mod | run one, not both. |
| 🌍 | you want **vanilla's growing rules** | out of the box, the biome, heat, cold and roof rules are off and crops grow **{{gen growth}} faster**. Change `3 - Growing Conditions` and {{key Growth Speed Multiplier}} on the server. |
| 🕰️ | your **dedicated server sits empty** | its world clock keeps running with nobody online, so crops ripen and bushes regrow. {{key Time Flows While Empty}} puts back vanilla's freeze. |
| 🛡️ | your server uses **AzuAntiCheat** or a mod whitelist | the admin adds `LetItGrow.dll` to the allowed plugins. |

---

{{rune ᛊ | I | GROW ANYTHING ANYWHERE | 3d8f4b}}

**Vanilla's planting rules are switches, and "grow anywhere" is already on.**

| You get | What it means |
|---|---|
| 🌍 **Grow anywhere** | barley in the Meadows, carrots in the Ashlands, a greenhouse under a roof: the biome, heat, cold and sun rules are off by default |
| 🌾 **Still farming** | crowding, cultivated ground and vine supports stay vanilla, each its own switch |
| ⏩ **Growth speed** | {{gen growth}} by default, so a field turns over in a few in-game hours instead of days; 1 is vanilla. Bushes and mushrooms you plant regrow at the same pace (a berry bush in {{gen bush_minutes}}); wild ones keep theirs. |
| ⏱️ **Hover timer** | look at any crop or sapling that is growing: it reads how long it has left (or *Ready to harvest*), at whatever speed you run |

---

{{rune ᛏ | II | A FIELD IN ONE CLICK | 3d8f4b}}

**Plant a whole field with one click, and see it before you commit.**

| You | It |
|---|---|
| **Cultivator, pick a crop, press G** | grid mode: a ghost crop on every cell round your aim, **green** where it will plant, **red** where it cannot |
| **`[` `]` · `-` `=` · `,` `.`** | fewer or more rows · columns · spacing; the preview reshapes live |
| **Left-click** | plants every green cell at once, skips the red ones, and tells you *Planted 18/20 - 2 blocked*. It costs one use of the Cultivator. |
| **P** | where the seeds come from: your own bag, or any container within 10 m. Point it at a Farm Silo and plant straight from its stock. |
| **G again** | back to vanilla's one-at-a-time planting |

<details>
<summary>📖 <b>Read the saga</b> — how the grid lands, and what turns a cell red</summary>

The grid spreads out round your placement ghost, and its rows turn when you rotate the ghost. Every cell finds its own ground height, so a slope is fine.

A cell goes red when something already stands there, when the ground is not cultivated and the plant needs it, when it would sit too close to a neighbour, or when a grown crop is still standing in it. Red cells are skipped one by one; they never stop the rest of the grid from planting.

The server sets the largest grid and the most cells one click may plant, so a big field on a shared server is planted in a few clicks rather than one. The preview has its own local switch, and every key can be rebound.

</details>

---

{{rune ᛉ | III | THE SCARECROW AND THE SILO | 3d8f4b}}

**Build a Scarecrow, stock a Silo, walk away.**

| You | It |
|---|---|
| **Build a Scarecrow** (Hammer, Crafting tab) | watches its patch of ground: harvests what is ripe, sweeps loose farm drops off the floor (a dropped sword is safe), and replants from Silo stock |
| **Build Farm Silos near it** | it uses every Silo in its Silo Range (10 m to start) that no other Scarecrow has linked, drawing seeds from the nearest with stock and putting harvests in the nearest with room |
| **E on the Scarecrow** | its panel: the crop, the shape and size, on or off, seeds per plant, a seed reserve it will not spend, and the seed ratio |
| **Assign Crop** | lists only what your Silos hold, with live counts and what each one gives back. Crops that pay for themselves come first. |
| **Fill every Silo** | the farm pauses instead of spilling: ripe crops wait in the ground (*FULL, harvest paused*) and are picked once there is room |

📦 **The Farm Silo** holds 8 × 8 by default and resizes live when the server changes it · seed items fill from the top-left, produce from the bottom-right.

<details>
<summary>📖 <b>Read the saga</b> — why it is careful with seed, and who may change a farm</summary>

**It checks before it plants.** Whichever of the biome, roof, heat and cold rules you left on, real spacing between plants, and (unless you ignore crowding) whether a new plant would crowd one already growing: the Scarecrow checks the spot before it spends a seed on it.

**The server decides.** Every change in the panel goes to the server, which checks that it came from the Scarecrow's builder or an admin and keeps it inside the server's limits.

**A field with a seed loop stays tidy.** With a seed ratio set (see *A farm that never needs restocking* in the Toolbox), the seed-making plants take the spots nearest the Scarecrow and the regular crops the ones farthest out, so a band of seed plants forms round the post with clean rows outside it.

</details>

---

{{rune ᚲ | IV | SHAPE IT · LINK IT | 3d8f4b}}

**Your farm does not have to be a circle, and you choose which Silos feed it.**

<!-- screenshot slot (no public address yet): a Scarecrow farming a turned rectangle, its green outline on the ground -->

| Shape | What you set |
|---|---|
| **Circle** | one **Radius**, a metre at a time |
| **Square** | a **Side** in whole metres, and a **Rotation** in 5° steps that wraps all the way round |
| **Rectangle** | a **Width** and a **Length** in whole metres, and the same **Rotation** |
| **Turned** | the planting rows turn with it: a field laid at an angle is planted in straight lines along that angle |
| **Hovered** | the Scarecrow names its area: *Farming a 20 x 30m rectangle, turned 15°* |

🟩 **The green ground outline draws the real shape** · ✂️ **A square or rectangle picks only the crops inside its line**, never plants on top of a neighbour's just outside it, and still sweeps up drops that rolled a little past it · 📏 **The server's reach limit counts to the farthest corner**: at the default {{gen reach}} a square tops out at about 56 m a side, and a rectangle's width and length trade off against each other

| You | It |
|---|---|
| **Link Silos** (in the Scarecrow's panel) | lists every Silo in reach by distance and direction (*Silo 8m NE · 340 items*): **Link** the ones this farm should use |
| **Shift + E on a Farm Silo** | the same from the Silo's side: every Scarecrow nearby, **Link** or **Unlink** |
| **Link a Silo** | it is **reserved**: only the Scarecrows linked to it draw from it or fill it. A Scarecrow with links uses only its own. |
| **Link nothing** | a Scarecrow uses every Silo in reach that nobody has reserved |
| **Silo Range** (in the Scarecrow's panel) | how far away its Silos may stand, a metre at a time, up to the server's limit (40 m by default) |
| **Look** | vanilla's workbench beam joins a Scarecrow to the Silos it uses, while either panel is open or while you hover either piece |

🔒 **Only the builder or an admin** can change a Scarecrow's area · **linking needs both pieces to be yours** (or an admin) · unlinking needs only one, so you can always take your Silo back.

<details>
<summary>📖 <b>Read the saga</b> — why the corners count</summary>

When nobody is near a farm, the server loads the ground round its Scarecrow to tend it, and that ground reaches reliably about 64 m out. {{key Max Scan Radius}} makes sure nothing the Scarecrow touches is farther out than that: for a circle it is the radius, for a square or rectangle it is the corner. So a box is as big as it can be while its corners stay inside the limit, and a long rectangle gets narrower as it gets longer.

</details>

---

{{rune ᛜ | V | PLANT THE WILD | 3d8f4b}}

**Berries, mushrooms and wild greens are yours to farm.**

| Plant | What you get |
|---|---|
| 🫐 **Berry bushes** | raspberry, blueberry, cloudberry, lingonberry |
| 🍄 **Mushrooms** | common, yellow, blue and Smokepuff |
| 🌼 **Wild greens** | thistle, dandelion, fiddlehead |
| 🌱 **Planting** | from the Cultivator, for one of its own item: a Raspberries plants a raspberry bush. It starts bare, a bush or a small sprout, and regrows at your growth speed; hover it and a *Regrows in* timer counts down. |
| ♻️ **Forage that stays** | **Magecap** and **Jotun Puffs** grown from their own saplings regrow where they stand after each pick |
| 🧑‍🌾 **Farming it** | the grid lays them out, a Scarecrow harvests every regrowth, and the replant pass fills empty spots from your stock: a berry hedge that feeds itself |
| ↩️ **Wrong spot?** | the remove click (Hammer or Cultivator) takes out a planted wild plant and hands back what planting it costs (one item for a grown Magecap or Jotun Puffs). The Cultivator's remove click also lifts a planted crop or tree sapling, seed refunded. |
| 🛠️ **More** | admins can add any other regrowing pickable by its prefab name |

What you plant is the real vanilla object.

<details>
<summary>📖 <b>Read the saga</b> — what stays, what is picked once, and plants from other mods</summary>

**Why they used to vanish.** In the game's own data Magecap and Jotun Puffs have no regrow time, so picking one removes it. LetItGrow gives each one **you grew** a regrow time of its own ({{key Regrow In Place Minutes}}, divided by {{key Growth Speed Multiplier}}) and keeps it where it is.

**What is picked once.** Wild Magecaps and Jotun Puffs are never changed. Ones that grew before you had this feature stay one-time too: nothing tells them apart from wild ones. A grown one that is already regrowing keeps regrowing, even if its name is later taken off the {{key Regrow In Place List}}.

**Crops are not forage.** Carrot, turnip, onion, barley, flax, kale, oats and poteitr give one harvest and are replanted from seed.

**Planted by another mod.** A wild plant on your {{key Nature Pickable List}} that a player placed through another mod's Cultivator entry is treated as planted: sprout, timer and Scarecrow harvest. While that mod is still installed, its own remove rules and refund apply.

</details>

---

{{rune ᛇ | VI | THE FARM NEVER SLEEPS | 3d8f4b}}

**A Scarecrow works whether you are standing there, across the map, or logged off a dedicated server.**

| When | The farm |
|---|---|
| 🌙 **Nobody is online** | a dedicated server's world clock keeps running, so crops ripen and bushes regrow all night |
| 🗺️ **Everyone is far away** | the server visits each Scarecrow in turn, holds its ground loaded for a harvest and replant, and moves on |
| 👀 **You are right there** | when its visit comes round, the server stays with your farm while you are there, working every few seconds, for a few minutes at a stretch |
| 💤 **There is nothing to do** | a farm waiting on you (ripe crops held by full Silos, an empty field with no seeds, or switched off) sits out a few rounds; walk up and it is back on the next one |
| 🧱 **It is too big to load** | a site holding more objects than the server's limit is refused and logged, never loaded, until it is cleared |

<details>
<summary>📖 <b>Read the saga</b> — why an empty server needs its clock, and why a site can be refused</summary>

**Vanilla stops time when the last player logs out**, and a plant's age is measured against that clock, so nothing planted on an empty server could ever ripen. LetItGrow keeps the clock running on an empty dedicated server; that is what gives the overnight farm something to tend.

**Leave {{key Away Tending Enabled}} on.** These visits are how a dedicated server works a farm at all, even one you are standing beside. In single player and on a world you host, a farm near the host works without them.

**Loading a farm's ground costs the server** every object in it, on every visit. So the server counts them first, from its own records, without loading anything, and refuses a site over {{key Max Objects Per Site}}, warning in its log at most every 10 minutes. A normal farm is nowhere near the limit; a field with crops stacked on top of each other is what it catches, and *Clean up a stacked field* in the Toolbox clears one.

**It shares the work with AwayFromHome.** Both keep distant ground loaded, and the two never hold the same ground at once.

</details>

---

{{rune ᛃ | THE LEDGER | THE NUMBERS OUT OF THE BOX | 3d3d3d}}

{{gen ledger}}

---

{{rune ᚠ | THE TOOLBOX | QUICK START · KEYS · HOW-TO | 1b1b1b | 8b1e1e | e8c35a}}

**First ten minutes:** build a **Scarecrow** with the Hammer (Crafting tab) → cultivate the ground round it → build a **Farm Silo** next to it and put in **Carrot Seeds** and a few **Carrots** → **E** on the Scarecrow → **Assign Crop** → Carrot Seeds → set **Seed Ratio** to 3 → pick a Shape and size → walk away.

| Key | Does | Console command | Does |
|---|---|---|---|
| **G** | grid mode (Cultivator) | `letitgrow count <radius> [keep]` | **admins:** count the stacked crops round you |
| **`[` / `]`** | grid rows | `letitgrow purge <radius> [keep]` | **admins:** remove them |
| **`-` / `=`** | grid columns | `letitgrow pickables` | list other mods' bushes the Cultivator can plant |
| **`,` / `.`** | grid spacing | `letitgrow stumps` | **server or host:** how many felled trees are waiting to grow back |
| **P** | grid seed source | | |
| **Middle mouse** | plant the grid (left-click does too) | | |
| **E** on a Scarecrow | its panel | | |
| **Shift + E** on a Farm Silo | its Scarecrow links (**E** still opens it) | | |

<details>
<summary>🛠️ <b>Install</b></summary>

**With a mod manager** (Gale recommended): install LetItGrow; BepInEx comes with it.

**By hand:**

1. Install **BepInExPack Valheim**.
2. Put `LetItGrow.dll` in `BepInEx/plugins/`.
3. Plant something.

On a server, install it on the server **and** on every player's game.

</details>

<details>
<summary>🔁 <b>A farm that never needs restocking</b></summary>

What a Scarecrow can keep going depends on what each plant gives back:

| You assign | It costs | Each plant gives | Runs on its own? |
|---|---|---|---|
| **Barley · Flax** | 1 | 2 of the same | ✅ yes |
| **A wild plant** (berry bush, mushroom, thistle…) | 1 of its item | 1 on every regrowth | ✅ yes |
| **Magecap · Jotun Puffs** | 1 of its item | 1 on every regrowth | ✅ yes |
| **Carrot Seeds** (turnip, onion alike) | 1 seed | 1 Carrot | 🔁 with a Seed Ratio |
| **Carrot** (turnip, onion alike) | 1 Carrot | 3 Carrot Seeds | ❌ this is the seed maker |
| Beech, oak or pine sapling | 1 seed | a tree, not pickable | ❌ a Scarecrow cannot harvest trees |

**Closing the carrot loop:** assign **Carrot Seeds** and set a **Seed Ratio** in the Scarecrow's panel. For every N crop plants it puts in one Carrot to grow into 3 Carrot Seeds; the panel tells you the N at which the farm keeps itself going (3 for carrots). When seeds do run out, it plants from the harvest to make more. Stock the Silo once and the farm banks the surplus from then on.

</details>

<details>
<summary>🍄 <b>Grow Magecap and Jotun Puffs that stay</b></summary>

1. Plant the **sapling** with the Cultivator, as in vanilla.
2. Let it grow.
3. Pick it. The plant stays, shows a sprout, and counts down to the next one.

To keep vanilla's one pick, empty the {{key Regrow In Place List}} on the server. Ones already regrowing carry on.

</details>

<details>
<summary>📐 <b>Fit a farm to a field</b></summary>

1. Stand at the Scarecrow and press **E**.
2. Pick **Square** or **Rectangle**. The green outline on the ground shows the area as you change it.
3. Set the size: **Side** for a square, **Width** and **Length** for a rectangle.
4. Turn it with **Rotation** until the outline lies along your field.
5. Close the panel. Hover the Scarecrow to check what it is farming.

If a size will not go any higher, the corner has reached the server's limit: shorten the other side to lengthen this one.

</details>

<details>
<summary>🔗 <b>Give a farm its own Silos</b></summary>

1. Press **E** on the Scarecrow. If the Silo you want is farther than **Silo Range**, raise it with **+**.
2. Press **Link Silos**. Each row is a Silo by distance and direction, with how much it holds.
3. Press **Link** on each Silo this farm should use. From then on it uses only those, and nobody else's Scarecrow takes from them.
4. Hover the Scarecrow: the beams show which Silos it is using.

To share a Silo between two farms, link it to both. To undo it all, press **Unlink all**. Working from the Silo instead? **Shift + E** on it lists the Scarecrows nearby.

</details>

<details>
<summary>🧹 <b>Clean up a stacked field (admins)</b></summary>

Early versions of LetItGrow could plant crops on top of each other on a farm whose Silos were full. That no longer happens, but a field that was already stacked stays stacked. Stand at the farm and, in the console (F5) or in chat with a leading `/`:

1. `letitgrow count <radius> [keep]`: a dry run. It lists, by crop, how many stand beyond `keep` on one spot (1 by default).
2. `letitgrow purge <radius> [keep]`: removes exactly those, a batch at a time, with no drops.

It works even on a farm too big for the server to load, and the server checks that you are an admin. Nothing runs on its own, and at the default `keep` a lone wild mushroom near the farm is never "stacked".

</details>

<details>
<summary>🌍 <b>Fix a word, or add your language</b></summary>

LetItGrow speaks English plus nine languages, built in. To change a word, or add a language Valheim has that LetItGrow lacks, with no rebuild:

1. Open `BepInEx/config/LetItGrow/Translations/TEMPLATE-English.json`: every LetItGrow word in English, rewritten whenever the English changes.
2. Make a folder named after Valheim's own language name, e.g. `BepInEx/config/LetItGrow/Translations/German/` (or `Portuguese_Brazilian`, `Swedish`, ...), and put a `.json` file in it with only the keys you want to change.
3. Keep `$1`, `$2`, `$3` where the English has them: the numbers and names go there. Restart the game.

Your file wins over the built-in words, key by key; a key you leave out stays as built in, and English shows wherever a language has no word. A broken file is skipped with a warning in the log, never an error.

</details>

---

{{rune ᚷ | MULTIPLAYER | THE SERVER KEEPS THE FARM | 1f4e79}}

| Works with it only on your game | Needs it on the server | Needs it on the server and every player |
|---|---|---|
| single player and a world you host: everything · on a server without it: the hover timer and grid planting, with your own settings | the Scarecrow farming · away tending · the clock running on an empty server · the cleanup commands · the farm statistics export | the Scarecrow and Farm Silo · the Scarecrow's panel · planting the wild · forage that stays · the server's settings applied to everyone |

> ⚠️ **Install on both, update together.** A server running LetItGrow refuses players without it or with an older copy, and this version does not join a server running an older one. Servers without LetItGrow are not affected. Single player does not care.

---

{{rune ᛗ | COMPATIBILITY | PLAYS WITH OTHERS | 2e5e3a}}

| Mod | How they get on |
|---|---|
| ⚠️ **Plant-everything mods** | run one, not both. Where another mod has already made a plant buildable, LetItGrow adds no second entry (the log says so), and a listed wild plant you place with it still counts as planted. |
| **AwayFromHome** | shares the server's distant-ground loading: the two keepers never hold the same ground at once, so a Keeper Stone and a Scarecrow can stand side by side. |
| **AzuAntiCheat · mod whitelists** | add `LetItGrow.dll` to the server's allowed plugins. |

---

{{rune ᛚ | SETTINGS | CONFIGURATION MANAGER · F1 | b8860b}}

All safe to leave alone. **Configuration Manager** (`F1`) in game, or `BepInEx/config/wubarrk.letitgrow.cfg`.

<details>
<summary>🔒 <b>Server-synced</b> — set on the server, admins only</summary>

| Section | Setting | What it does |
|---|---|---|
| 1 - General | {{key Lock Configuration}} | only admins change synced settings (on) |
| 2 - Growth Speed | {{key Growth Speed Multiplier}} | how fast crops, saplings and planted pickables grow (18; 1 is vanilla) |
| 3 - Growing Conditions | {{key Ignore Sun Requirement}} · {{key Ignore Biome Requirement}} · {{key Ignore Heat Requirement}} · {{key Ignore Cold Requirement}} | on: grow anything anywhere, under a roof too |
| 3 - Growing Conditions | {{key Ignore Space Requirement}} · {{key Ignore Cultivation Requirement}} · {{key Ignore Attach Requirement}} | off: crowding, cultivated ground and vine supports stay vanilla |
| 4 - Hover Timer | {{key Show Grow Timer}} | the hover timer |
| 5 - Automation - General | {{key Enable Automation}} | every Scarecrow on or off |
| 5 - Automation - General | {{key Scarecrow Tick Interval}} · {{key Scarecrow Rescan Interval}} | how often a Scarecrow works (5 s) and re-reads its field (15 s) |
| 5 - Automation - General | {{key Vacuum Harvest Into Silo}} | harvests go into the Silos, not onto the ground |
| 6 - Automation - Scarecrow | {{key Default Scan Radius}} | a new Scarecrow's circle (12 m) |
| 6 - Automation - Scarecrow | {{key Max Scan Radius}} | how far from the Scarecrow its farthest point may reach: a circle's edge, a square's or rectangle's corner (40 m, up to 50) |
| 6 - Automation - Scarecrow | {{key Harvest Budget Per Tick}} · {{key Replant Budget Per Tick}} | crops picked and planted per pass (10 each) |
| 6 - Automation - Scarecrow | {{key Sectioned Seed Planting}} | seed-making plants near the post, crops outside them (on) |
| 6 - Automation - Scarecrow | {{key Max Tracked Crops Per Scarecrow}} | above this many standing crops (6,000) a Scarecrow harvests but plants no more |
| 7 - Automation - Farm Silo | {{key Farm Silo Rows}} · {{key Farm Silo Columns}} | the Silo's size (8 × 8), applied live to every Silo |
| 7 - Automation - Farm Silo | {{key Silo Link Range}} | the Silo Range a new Scarecrow starts with (10 m); each Scarecrow can change its own |
| 7 - Automation - Farm Silo | {{key Max Silo Range}} | the furthest any Scarecrow's Silo Range can go (40 m, up to 50) |
| 8 - Grid Placement (Cultivator) | {{key Max Rows}} · {{key Max Columns}} · {{key Max Cells Per Confirm}} | the grid's limits (10 · 10 · 64) |
| 8 - Grid Placement (Cultivator) | {{key Default Spacing}} | the grid's starting spacing (1 m) |
| 10 - Automation - Away Tending | {{key Away Tending Enabled}} | visiting farms so they work (on) |
| 10 - Automation - Away Tending | {{key Ring}} · {{key Dwell Seconds}} · {{key Settle Timeout Seconds}} · {{key Scan Interval Seconds}} · {{key Minimum Cycle Seconds}} | how much ground a visit loads, how long it stays, and how the rounds are paced |
| 10 - Automation - Away Tending | {{key Time Flows While Empty}} | the clock keeps running with nobody online (on) |
| 10 - Automation - Away Tending | {{key Max Objects Per Site}} | a site holding more objects than this (10,000) is refused, not loaded |
| 10 - Automation - Away Tending | {{key Idle Site Skip Laps}} | how many rounds a farm with nothing to do sits out (6; 0 never) |
| 12 - Telemetry | {{key Telemetry Export}} | farm statistics for BarrkBOT, once a minute (on) |
| 13 - Nature Pickables | {{key Plant Nature Pickables}} · {{key Nature Pickable List}} | which wild pickables the Cultivator plants; any regrowing one, by prefab name |
| 13 - Nature Pickables | {{key Planting Cost}} · {{key Start Bare}} · {{key Sprout Scale}} · {{key Cultivated Ground Only}} | what a planting costs (1), whether it starts bare (on), how big a bare sprout is (0.5), cultivated ground only (on) |
| 13 - Nature Pickables | {{key Regrow In Place List}} | which sapling-grown, one-time plants stay and regrow (Magecap and Jotun Puffs; empty is off) |
| 13 - Nature Pickables | {{key Regrow In Place Minutes}} | how long they take (240), before the growth speed divides it |
| 15 - Stump Regrowth | {{key Stump Regrowth Enabled}} | felled trees' stumps grow back, and logs do not break stumps (on) |
| 15 - Stump Regrowth | {{key Stump Regrow Seconds}} | real seconds from felling to a tree again (360); the growth speed does not change it |

</details>

<details>
<summary>🖥️ <b>Local to your game</b> — yours alone</summary>

| Section | Settings |
|---|---|
| **8 - Grid Placement (Cultivator)** | {{key Grid Mode Toggle Key}} · {{key Grid Rows Increase Key}} · {{key Grid Rows Decrease Key}} · {{key Grid Columns Increase Key}} · {{key Grid Columns Decrease Key}} · {{key Grid Spacing Increase Key}} · {{key Grid Spacing Decrease Key}} · {{key Grid Confirm Key}} · {{key Grid Seed Source Key}} · {{key Show Grid Preview}} |
| **9 - Debug** | {{key Debug Logging}} |
| **11 - Visual Tuning (Local)** | {{key Show Radius Ring}} (the green outline of a Scarecrow's area while its panel is open) · {{key Scarecrow Visual Y Offset}} · {{key Farm Silo Visual Y Offset}} |

</details>

---

{{rune ᛟ | CREDITS | THANK YOU | 1b1b1b | c9a227 | 1b1b1b}}

**Needs:** [BepInExPack Valheim](https://valheim.thunderstore.io/package/denikson/BepInExPack_Valheim/) `5.4.2360` · ServerSync by blaxxun is compiled in; there is nothing else to download.

The Scarecrow panel's gilt frame is Wubarrk's shared VikingOS frame (MIT), compiled in unchanged.

> 🔗 Also by me: **AwayFromHome**, whose Keeper Stone keeps a pen, a smelting yard or a workshop working while nobody is in it, side by side with your Scarecrows.

*Made by Wubarrk, [ravenirongames.com](https://ravenirongames.com/). Bug reports welcome on [Discord](https://discord.com/invite/GTTCnGS6Ym).* **License:** MIT: use, change and share it freely, commercially too; just keep the copyright notice. Full text in `LICENSE.md`.

<details>
<summary>ᛟ <b>The runes on this page</b> — every banner is sealed with one</summary>

{{runes}}

</details>
