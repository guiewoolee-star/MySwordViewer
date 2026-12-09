import sqlite3, os, sys, glob

files = []
for pat in sys.argv[1:]:
    files.extend(glob.glob(pat))

for f in files:
    print("=" * 70)
    print(os.path.basename(f))
    try:
        con = sqlite3.connect("file:" + f.replace("\\", "/") + "?mode=ro", uri=True)
        for name, sql in con.execute("select name, sql from sqlite_master where type='table'"):
            print("  TABLE", name)
            print("   ", (sql or "")[:300].replace("\n", " "))
            try:
                cnt = con.execute(f'select count(*) from "{name}"').fetchone()[0]
                print("    rows:", cnt)
            except Exception as e:
                print("    count err:", e)
        con.close()
    except Exception as e:
        print("  OPEN FAIL:", e)
