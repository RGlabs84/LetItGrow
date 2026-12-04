#!/usr/bin/env python3
"""Check Translations/<Language>/letitgrow.json against the English compiled into UI/LigLocalization.cs (9L schema;
after Njord's and BlightedHeart's tools/check_translations.py, token prefix lig_).

Every check ends PASS or FAIL with a denominator. A missing key is not an error (English shows), only reported.
  python -I tools/check_translations.py            check
  python -I tools/check_translations.py --english  (re)write Translations/English/letitgrow.json from the code first
"""
import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
LANGS = ["English", "German", "French", "Spanish", "Portuguese_Brazilian", "Russian", "Polish", "Chinese", "Korean", "Japanese"]
FORBIDDEN = set(" (){}[]+-!?/\\&%,.:-=<>\n'")     # Valheim's Localization word ends (and an apostrophe), for token names
ENTRY = re.compile(r'\{\s*"(lig_\w+)",\s*"((?:[^"\\]|\\.)*)"\s*\}')

src = (ROOT / "UI" / "LigLocalization.cs").read_text(encoding="utf-8")
block = src[src.index("Dictionary<string, string> English"):]
block = block[:block.index("};")]


def unescape(s):
    return s.encode("utf-8").decode("unicode_escape").encode("latin-1").decode("utf-8") if "\\" in s else s


order = [k for k, _ in ENTRY.findall(block)]
english = {k: unescape(v) for k, v in ENTRY.findall(block)}

if "--english" in sys.argv:
    path = ROOT / "Translations" / "English" / "letitgrow.json"
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps({k: english[k] for k in order}, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(f"wrote {path.relative_to(ROOT)} ({len(order)} keys)")

checks, fails, notes = 0, [], []


def need(ok, msg):
    global checks
    checks += 1
    if not ok:
        fails.append(msg)


need(len(english) > 0, "no English dictionary found in UI/LigLocalization.cs")
need(len(order) == len(english), "a key appears twice in the English dictionary")
for key in english:
    need(not (set(key) & FORBIDDEN), f"token {key} holds a character Valheim's Localization ends a word on")

skip = {"tools", "obj", "bin", "Unity", "UnityBundleBuilder"}
files = [p for p in ROOT.rglob("*.cs") if not (set(p.relative_to(ROOT).parts) & skip)]
code = "".join(p.read_text(encoding="utf-8") for p in files if p.name != "LigLocalization.cs")
code += src[src.index("Dictionary<string, string> English"):][len(block):]   # LigText's own helpers (Duration), not the dictionary

# world-data (ZDO) keys share the lig_ prefix: a constant declaration is never a word
zdo_keys = set(re.findall(r'const string \w+\s*=\s*"(lig_[A-Za-z0-9_]+)"', code))
used = set()
stems = set(re.findall(r'LigText\.Count\("(lig_[a-z0-9_]+)"', code))
for stem in stems:
    used |= {stem + "_one", stem + "_many"}
# every "lig_..." literal in the code (LigText.L / En / Pick, both arms of a ?:, the compass points), and "$lig_..." tokens
literals = {k for k in re.findall(r'"\$?(lig_[a-z0-9_]+)"', code) if not k.endswith("_")} - zdo_keys - stems   # a key ending "_" is a prefix (9L trap 10)
# keys built at run time: ScarecrowController.GetHoverText's  kind + "_full" / kind + "_use"  with LigText.Count
dynamic_stems = {"lig_hover_linked", "lig_hover_silo"}
for stem in dynamic_stems:
    for part in ("_full", "_use"):
        used |= {stem + part + "_one", stem + part + "_many"}
used |= literals - dynamic_stems
for key in sorted(used):
    need(key in english, f"code uses {key} but it has no English text")
for key in sorted(set(english) - used):
    need(False, f"{key} has English text but no code uses it")

for lang in LANGS:
    path = ROOT / "Translations" / lang / "letitgrow.json"
    need(path.is_file(), f"{lang}: {path.relative_to(ROOT)} missing")
    if not path.is_file():
        continue
    raw = path.read_bytes()
    need(not raw.startswith(b"\xef\xbb\xbf"), f"{lang}: file has a UTF-8 BOM")
    try:
        data = json.loads(raw.decode("utf-8"))
    except Exception as e:      # noqa: BLE001
        need(False, f"{lang}: not valid UTF-8 JSON ({e})")
        continue
    for key, text in data.items():
        need(key in english, f"{lang}: unknown key {key}")
        need(isinstance(text, str), f"{lang}: {key} is not a string")
        if key not in english or not isinstance(text, str):
            continue
        want = sorted(set(re.findall(r"\$\d", english[key])))
        need(sorted(set(re.findall(r"\$\d", text))) == want, f"{lang}: {key} must keep the placeholders {want}")
        need(re.search(r"\$(?!\d)", text) is None, f"{lang}: {key} holds a '$' that is not $1/$2 (Valheim would read it as a token)")
        need("\n" not in text or "\n" in english[key], f"{lang}: {key} holds a line break the English has not")
        need(re.search(r"\[[A-Za-z0-9_]+\]", text) is None or re.search(r"\[[A-Za-z0-9_]+\]", english[key]) is not None,
             f"{lang}: {key} holds a [word] (reads as a missing token)")
        for tag in ("<color=orange>", "</color>"):
            need(text.count(tag) == english[key].count(tag), f"{lang}: {key} must keep {tag} as the English has it")
    if lang == "English":
        need(data == english, "English JSON differs from the English compiled into UI/LigLocalization.cs")
    missing = [k for k in english if not data.get(k)]
    notes.append(f"{lang}: {len(english) - len(missing)} of {len(english)} keys" + (f" (English shows for: {', '.join(missing)})" if missing else ""))

print(f"  code uses {len(used)} tokens; English has {len(english)}")
for n in notes:
    print("  " + n)
print(f"check_translations: {len(fails)} failed of {checks} checks -> {'PASS' if not fails else 'FAIL'}")
for f in fails:
    print("  FAIL", f)
sys.exit(1 if fails else 0)
