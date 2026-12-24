# Finishes the nanoemoji build of RetroTel Emoji:
# - every sequence also matches without U+FE0F (people type both),
# - a character whose emoji needs U+FE0F shows the emoji on its own too.
# usage: python3 finish.py <nanoemoji output .ttf> <final .ttf>
import sys
from fontTools.ttLib import TTFont
from fontTools.ttLib.tables import otTables

f = TTFont(sys.argv[1])
bases = set(f["COLR"].ColorLayers.keys())
st = f["GSUB"].table.LookupList.Lookup[0].SubTable[0]

# sequences without FE0F
for first, ligs in list(st.ligatures.items()):
    have = {tuple(l.Component) for l in ligs}
    for l in list(ligs):
        comp = [c for c in l.Component if c != "uniFE0F"]
        if comp and len(comp) != len(l.Component) and tuple(comp) not in have:
            n = otTables.Ligature(); n.LigGlyph = l.LigGlyph; n.Component = comp
            ligs.append(n); have.add(tuple(comp))

# characters that only had a blank glyph point at their FE0F emoji instead
fe = {first: l.LigGlyph for first, ligs in st.ligatures.items() for l in ligs if l.Component == ["uniFE0F"]}
ren = {g: G for g, G in fe.items() if g not in bases}
for t in f["cmap"].tables:
    for cp, g in list(t.cmap.items()):
        if g in ren: t.cmap[cp] = ren[g]
out = {}
for first, ligs in st.ligatures.items():
    for l in ligs:
        l.Component = [ren.get(c, c) for c in l.Component]
        out.setdefault(ren.get(first, first), []).append(l)
for k, ligs in out.items():
    seen, keep = set(), []
    for l in ligs:
        if tuple(l.Component) not in seen: seen.add(tuple(l.Component)); keep.append(l)
    keep.sort(key=lambda l: -len(l.Component))   # longest sequences first
    out[k] = keep
st.ligatures = out
f.save(sys.argv[2])
