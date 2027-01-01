"""Cuts Exiled Exchange 2's stats.ndjson (MIT) down to what the trade link needs.
usage: python -I make_trade_stats.py stats.ndjson StashTagger/trade-stats.json
Output: mod text with # for numbers -> e: explicit ids, i: implicit ids, w/a: the id on weapons/armour, n: no value (reduced etc.)"""
import json, re, sys

def ids(row, kind):
    return (((row.get("trade") or {}).get("ids") or {}).get(kind) or [])[:1]

out = {}
def put(text, kinds):
    key = re.sub(r"^\+", "", text.lower())
    if "\n" in key: return
    for k, v in kinds.items():
        if not v: continue
        if k == "n": out.setdefault(key, {})["n"] = 1
        elif k in "wa": out.setdefault(key, {})[k] = v
        else:
            have = out.setdefault(key, {}).setdefault(k, [])
            have += [x for x in v if x not in have]

for line in open(sys.argv[1], encoding="utf-8"):
    if not line.strip(): continue
    row = json.loads(line)
    parts = row["stats"] if "stats" in row else [row]
    test = (row.get("resolve") or {}).get("test") or []
    for n, part in enumerate(parts):
        local = {"WEAPON": "w", "ARMOUR": "a"}.get(test[n] if n < len(test) and isinstance(test[n], str) else None)
        for m in part["matchers"]:
            if "value" in m and "#" in m["string"]: continue  # one of many named variants; its id takes an option
            kinds = {"n": bool(m.get("negate")) or part.get("better") != 1 or "value" in m}
            if local: kinds[local] = (ids(part, "explicit") or [None])[0]
            else: kinds.update(e=ids(part, "explicit"), i=ids(part, "implicit"))
            put(m["string"], kinds)
out = {k: v for k, v in sorted(out.items()) if set(v) - {"n"}}
ok = re.compile(r"^(explicit|implicit)\.[a-z0-9_|]+$")
for v in out.values():
    for k, x in v.items():
        for i in (x if isinstance(x, list) else [x] if k != "n" else []): assert ok.match(i), i
json.dump(out, open(sys.argv[2], "w", encoding="utf-8", newline="\n"), ensure_ascii=False, separators=(",", ":"))
print(len(out), "mods")
