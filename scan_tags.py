import sqlite3, re, glob, os, sys
from collections import Counter

files = []
for pat in sys.argv[1:]:
    files.extend(glob.glob(pat))

tagre = re.compile(r"<\s*/?\s*([A-Za-z]+)(\d*)[^>]*>")
alltags = Counter()
empty_after = []

for f in files:
    try:
        con = sqlite3.connect("file:" + f.replace("\\", "/") + "?mode=ro", uri=True)
        # sample verses across books
        rows = con.execute("select Scripture from Bible order by Book, Chapter, Verse limit 3000").fetchall()
        con.close()
    except Exception:
        continue
    fname = os.path.basename(f)
    local = Counter()
    for (s,) in rows:
        if not s:
            continue
        for m in tagre.finditer(s):
            t = m.group(1)
            if t and t[0].isalpha():
                key = t.upper() if t[0].isupper() else t
                # normalize paired closers
                alltags[t.upper()] += 1
                local[t.upper()] += 1
        # crude: count verses that are mostly tags
        stripped = tagre.sub("", s)
        if len(stripped.strip()) < 3 and len(s) > 10:
            empty_after.append((fname, s[:80]))
    unusual = {t: c for t, c in local.items() if t not in
               {"Q","H","X","T","D","G","E","WH","WG","WT","CM","FI","FO","FR","FU","TS","RF","RX","PI","PF","CI","H","X","T","Q"}}
    if unusual:
        print(fname, "->", unusual)

print("\n=== all tag names ===")
print(sorted(alltags.items(), key=lambda x: -x[1])[:60])
print("\n=== suspicious near-empty verses:", len(empty_after))
for fn, s in empty_after[:15]:
    print(" ", fn, ":", s)
