import sqlite3, sys

f = sys.argv[1]
con = sqlite3.connect("file:" + f.replace("\\", "/") + "?mode=ro", uri=True)

print("--- tables ---")
for name, sql in con.execute("select name, sql from sqlite_master where type='table'"):
    print("TABLE", name, ":", (sql or "")[:400].replace("\n", " "))

print("--- Details ---")
try:
    cur = con.execute("select * from Details limit 1")
    cols = [d[0] for d in cur.description]
    row = cur.fetchone()
    for c, v in zip(cols, row):
        s = str(v)
        print(f"  {c} = {s[:500]}")
except Exception as e:
    print("details err:", e)

print("--- sample verses ---")
try:
    for r in con.execute("select Book,Chapter,Verse,Scripture from Bible where Book=1 and Chapter=1 limit 5"):
        print(r[0], r[1], r[2], ":", repr(r[3][:400]))
except Exception as e:
    print("bible err:", e)
