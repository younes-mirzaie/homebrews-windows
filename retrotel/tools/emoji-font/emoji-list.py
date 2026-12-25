import json, sys
from fontTools.ttLib import TTFont
data = json.load(open(sys.argv[1]))
font = TTFont(sys.argv[2])
cmap = font.getBestCmap()
rev = {v:k for k,v in cmap.items()}
# ligature sequences from GSUB
seqs = set()
if 'GSUB' in font:
    for lookup in font['GSUB'].table.LookupList.Lookup:
        for st in lookup.SubTable:
            if hasattr(st, 'ligatures'):
                for first, ligs in st.ligatures.items():
                    for lig in ligs:
                        comps = [first] + list(lig.Component)
                        try: seqs.add(tuple(rev[g] if g in rev else font.getReverseGlyphMap() and None for g in comps))
                        except Exception: pass
def gname_cp(g):
    return rev.get(g)
gm = {}
for cp,g in cmap.items(): gm[g]=cp
seqs=set()
for lookup in font['GSUB'].table.LookupList.Lookup:
    for st in lookup.SubTable:
        sub = st.ExtSubTable if hasattr(st,'ExtSubTable') else st
        if hasattr(sub,'ligatures'):
            for first, ligs in sub.ligatures.items():
                for lig in ligs:
                    comps=[first]+list(lig.Component)
                    if all(c in gm for c in comps): seqs.add(tuple(gm[c] for c in comps))
order = ['Smileys & Emotion','People & Body','Animals & Nature','Food & Drink','Travel & Places','Activities','Objects','Symbols','Flags']
out = {c: [] for c in order}
for e in sorted(data, key=lambda x: x['sort_order']):
    if e['category'] not in out: continue
    cps = tuple(int(x,16) for x in e['unified'].split('-'))
    ok = (len(cps)==1 and cps[0] in cmap) or cps in seqs or tuple(c for c in cps if c!=0xFE0F) in seqs
    if len(cps)==2 and cps[1]==0xFE0F and cps[0] in cmap: ok=True
    # England, Scotland and Wales are a black flag plus tag characters; the phone's text engine
    # doesn't join those, so they show as plain black flags. Leave them out of the picker.
    if any(0xE0020 <= c <= 0xE007F for c in cps): ok = False
    if ok: out[e['category']].append(''.join(chr(c) for c in cps))
tot=sum(len(v) for v in out.values())
print(tot, {k:len(v) for k,v in out.items()}, file=sys.stderr)
names={'Smileys & Emotion':'Smileys','People & Body':'People','Animals & Nature':'Nature','Food & Drink':'Food','Travel & Places':'Travel','Activities':'Activities','Objects':'Objects','Symbols':'Symbols','Flags':'Flags'}
with open(sys.argv[3],'w',encoding='utf-8') as f:
    for c in order:
        f.write(names[c]+'\t'+' '.join(out[c])+'\n')
