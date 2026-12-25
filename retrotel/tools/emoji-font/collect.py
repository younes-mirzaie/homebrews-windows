# Gathers the emoji pictures for RetroTel Emoji: Twemoji for every flag, Microsoft Fluent Emoji (Flat)
# for everything else, and Twemoji again for anything Fluent lacks.
import json, os, glob, shutil, sys
# usage: python3 collect.py <fluentui-emoji clone> <twemoji clone> <output svg folder>
FL = sys.argv[1] + "/assets"; TW = sys.argv[2] + "/assets/svg"; OUT = sys.argv[3]
shutil.rmtree(OUT, ignore_errors=True); os.makedirs(OUT)
TONES = {"Light": "1f3fb", "Medium-Light": "1f3fc", "Medium": "1f3fd", "Medium-Dark": "1f3fe", "Dark": "1f3ff"}
def norm(seq): return tuple(c for c in seq if c != "fe0f")
have = {}   # normalized seq -> (source path, full seq)
def add(seq, path):
    seq = tuple(s.lower() for s in seq)
    k = norm(seq)
    if k in have: return
    have[k] = (path, seq)
# our own drawings come first (overrides/, named like Twemoji's files)
for p in glob.glob(os.path.dirname(os.path.abspath(__file__)) + "/overrides/*.svg"):
    add(os.path.basename(p)[:-4].split("-"), p)
FLAG_BASES = {"1f3c1", "1f6a9", "1f38c", "1f3f4", "1f3f3"}   # chequered, triangular, crossed, black, white
def is_flag(seq):
    return seq[0] in FLAG_BASES or any(0x1F1E6 <= int(c, 16) <= 0x1F1FF for c in seq)
for p in glob.glob(TW + "/*.svg"):
    seq = os.path.basename(p)[:-4].split("-")
    if is_flag(seq): add(seq, p)
flags = len(have)
for meta in glob.glob(FL + "/*/metadata.json"):
    d = os.path.dirname(meta); m = json.load(open(meta))
    flat = glob.glob(d + "/Flat/*.svg")
    if flat: add(m["unicode"].split(), flat[0]); continue
    if os.path.isdir(d + "/Default"):
        base = m["unicode"].split()
        f = glob.glob(d + "/Default/Flat/*.svg")
        if f: add(base, f[0])
        for tone, cp in TONES.items():
            f = glob.glob(d + "/" + tone + "/Flat/*.svg")
            if not f: continue
            # find the skin-tone sequence for this tone in metadata
            seqs = [s.split() for s in m.get("unicodeSkintones", []) if cp in s.split()]
            if seqs: add(seqs[0], f[0])
fluent = len(have) - flags
for p in glob.glob(TW + "/*.svg"):
    seq = os.path.basename(p)[:-4].split("-")
    add(seq, p)
print("twemoji flags", flags, "fluent", fluent, "twemoji fill", len(have) - fluent - flags)
n = 0
for k, (path, seq) in have.items():
    if len(k) == 1 and int(k[0], 16) < 0x80: continue   # never replace # * 0-9 text characters
    variants = {k}
    if len(seq) > 1: variants = {seq}   # sequences keep their fully-qualified spelling; the other is added after the build
    for v in variants:
        shutil.copy(path, OUT + "/emoji_u" + "_".join(v) + ".svg"); n += 1
print("files", n)
