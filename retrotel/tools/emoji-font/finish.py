# Finishes the nanoemoji build of RetroTel Emoji:
# - every sequence also matches without U+FE0F (people type both),
# - a character whose emoji needs U+FE0F shows the emoji on its own too,
# - flags the phone's text engine can't join (tag and ZWJ sequences) also get one private code each,
#   which the app swaps in for display only (Core10/EmojiDisplay.cs keeps the same list).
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

# private display codes, U+F0001 on, in this order (keep in step with Core10/EmojiDisplay.cs)
PRIVATE = [
    "1F3F4 E0067 E0062 E0065 E006E E0067 E007F",   # England
    "1F3F4 E0067 E0062 E0073 E0063 E0074 E007F",   # Scotland
    "1F3F4 E0067 E0062 E0077 E006C E0073 E007F",   # Wales
    "1F3F4 200D 2620",                             # pirate flag
    "1F3F3 200D 1F308",                            # rainbow flag
    "1F3F3 200D 26A7",                             # transgender flag
]
cmap = f.getBestCmap()
def glyph_for(seq):
    first = cmap[seq[0]]; rest = [cmap[c] for c in seq[1:]]
    for l in st.ligatures.get(first, []):
        if [c for c in l.Component if c != "uniFE0F"] == rest: return l.LigGlyph
    raise SystemExit("no glyph for " + " ".join("%X" % c for c in seq))
for i, text in enumerate(PRIVATE):
    g = glyph_for([int(x, 16) for x in text.split()])
    for t in f["cmap"].tables:
        if t.format == 12: t.cmap[0xF0001 + i] = g
f.save(sys.argv[2])
