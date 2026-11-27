"""Generated blocks for README.src.md (called by libs-Tools/readme-forge/forge_readme.py).

The mod's own numbers are read from the code (ConfigManager.cs defaults, NaturePickables.DefaultList, the build
costs in FarmPrefabManager.cs), so the store page shows what the DLL ships with. A number that cannot be found stops
the forge.

The VANILLA_* numbers are the game's, not the mod's: they are not in this code. Read from the vanilla dump
libs-Tools/WubarrksEye_Dumps/2026-09-08_10-13-48-playtest-server-build23105022-clean-VANILLA/Values_Dump.json
(Pickable.m_respawnTimeMinutes, Plant.m_growTime / m_growTimeMax). Re-check them after a farming change in the game.
"""
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))

VANILLA_BUSH_MINUTES = 300          # raspberry, blueberry, cloudberry bush; fiddlehead
VANILLA_FORAGE_MINUTES = 240        # the four mushrooms, thistle, dandelion
VANILLA_GROW_SECONDS = (4000, 5000)  # carrot, turnip, onion, barley, flax and their seed saplings

# What each rune seals on this page (the rune legend's last column).
RUNE_SEALS = {
    "ᛒ": "the name: things grow",
    "ᛞ": "what is new",
    "ᚾ": "what you need to know first",
    "ᛊ": "growing anywhere, fast",
    "ᛏ": "straight rows: the grid",
    "ᛉ": "the Scarecrow that guards the field",
    "ᚲ": "the outline and the beams",
    "ᛜ": "planting the wild",
    "ᛇ": "the farm that never sleeps",
    "ᛃ": "the ledger of numbers",
    "ᚠ": "the toolbox",
    "ᚷ": "multiplayer",
    "ᛗ": "other mods",
    "ᛚ": "the settings",
    "ᛟ": "the credits",
}

ITEM_NAMES = {"Wood": "Wood", "LeatherScraps": "Leather scraps", "BronzeNails": "Bronze nails",
              "IronNails": "Iron nails"}


def _read(*parts):
    with open(os.path.join(HERE, *parts), encoding="utf-8-sig") as fh:
        return fh.read()


def _default(name):
    """The default value of the config entry with this name, as a float."""
    m = re.search(r'config\("[^"]+",\s*"%s",\s*(-?[\d.]+)f?\s*,' % re.escape(name), _read("ConfigManager.cs"))
    if not m:
        raise SystemExit(f"readme_gen: no numeric default for {name!r} in ConfigManager.cs")
    return float(m.group(1))


def _n(value):
    return f"{int(value):,}" if value == int(value) else f"{value:g}"


def _cost(method):
    src = _read("Farming", "FarmPrefabManager.cs")
    body = re.search(r"bool %s\(\)(.*?)return true;\s*\n        }" % method, src, re.S)
    line = re.search(r"m_resources\s*=\s*new\[\]\s*\{(.*?)\}\.Where", body.group(1), re.S) if body else None
    parts = re.findall(r'Req\("(\w+)",\s*(\d+)\)', line.group(1)) if line else []
    if not parts:
        raise SystemExit(f"readme_gen: no build cost found in {method}()")
    unknown = [item for item, _ in parts if item not in ITEM_NAMES]
    if unknown:
        raise SystemExit(f"readme_gen: no display name for {unknown}")
    return " + ".join(f"{count} {ITEM_NAMES[item]}" for item, count in parts)


def growth(forge):
    return f"{_n(_default('Growth Speed Multiplier'))}×"


def reach(forge):
    return f"{_n(_default('Max Scan Radius'))} m"


def wild_count(forge):
    m = re.search(r"const string DefaultList\s*=(.*?);", _read("Farming", "NaturePickables.cs"), re.S)
    names = [n.strip() for n in "".join(re.findall(r'"([^"]*)"', m.group(1) if m else "")).split(",") if n.strip()]
    if not names:
        raise SystemExit("readme_gen: could not read NaturePickables.DefaultList")
    return str(len(names))


def _regrow_inplace_minutes():
    return _default("Regrow In Place Minutes") / _default("Growth Speed Multiplier")


def regrow_inplace(forge):
    return f"{round(_regrow_inplace_minutes())} minutes"


def bush_minutes(forge):
    return f"about {round(VANILLA_BUSH_MINUTES / _default('Growth Speed Multiplier'))} minutes instead of {VANILLA_BUSH_MINUTES}"


def silo_cost(forge):
    return _cost("EnsureSiloClone")


def ledger(forge):
    speed = _default("Growth Speed Multiplier")
    low, high = VANILLA_GROW_SECONDS
    bush = f"about {round(VANILLA_BUSH_MINUTES / speed)} min"
    forage = f"about {round(VANILLA_FORAGE_MINUTES / speed)} min"
    inplace = f"about {round(_regrow_inplace_minutes())} min"

    out = [
        f"**What {_n(speed)}× growth speed means.** Times for plants you put in yourself.",
        "",
        "| Plant | Vanilla | Out of the box |",
        "|---|---|---|",
        f"| 🌾 **Carrot, turnip, onion, barley, flax** ripen | {round(low / 60)}–{round(high / 60)} min | **about {round(low / speed / 60)}–{round(high / speed / 60)} min** |",
        f"| 🫐 **A berry bush or fiddlehead** regrows | {VANILLA_BUSH_MINUTES} min | **{bush}** |",
        f"| 🍄 **A mushroom, thistle or dandelion** regrows | {VANILLA_FORAGE_MINUTES} min | **{forage}** |",
        f"| ♻️ **A grown Magecap or Jotun Puffs** | gone once picked | **regrows in {inplace}** |",
        "",
        "<details>",
        "<summary>📜 <b>The whole ledger</b> — costs, reach and limits</summary>",
        "",
        "| What | Out of the box |",
        "|---|---|",
        f"| **Scarecrow** costs | {_cost('EnsureScarecrowClone')} |",
        f"| **Farm Silo** costs | {_cost('EnsureSiloClone')} |",
        f"| **A wild planting** costs | {_n(_default('Planting Cost'))} of its own item |",
        f"| **A new Scarecrow's circle** | {_n(_default('Default Scan Radius'))} m |",
        f"| **Furthest reach** | {_n(_default('Max Scan Radius'))} m |",
        f"| **Silo Range** | {_n(_default('Silo Link Range'))} m to start, up to {_n(_default('Max Silo Range'))} m |",
        f"| **Silo size** | {_n(_default('Farm Silo Rows'))} × {_n(_default('Farm Silo Columns'))} slots |",
        f"| **A Scarecrow works** | every {_n(_default('Scarecrow Tick Interval'))} s, up to {_n(_default('Harvest Budget Per Tick'))} picked and {_n(_default('Replant Budget Per Tick'))} planted |",
        f"| **Largest grid** | {_n(_default('Max Rows'))} × {_n(_default('Max Columns'))}, at most {_n(_default('Max Cells Per Confirm'))} plants a click |",
        f"| **Standing crops before planting stops** | {_n(_default('Max Tracked Crops Per Scarecrow'))} |",
        f"| **Objects in a site before it is refused** | {_n(_default('Max Objects Per Site'))} |",
        f"| **Rounds an idle farm sits out** | {_n(_default('Idle Site Skip Laps'))} |",
        "",
        "</details>",
    ]
    return "\n".join(out)
