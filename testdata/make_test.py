import sqlite3, os

d = os.path.dirname(os.path.abspath(__file__))

# --- Bible module ---
p = os.path.join(d, "test.bbl.mybible")
if os.path.exists(p):
    os.remove(p)
c = sqlite3.connect(p)
c.execute("PRAGMA page_size=32768")
c.execute("CREATE TABLE Details (Description NVARCHAR(255), Abbreviation NVARCHAR(50), Comments TEXT, Version TEXT, VersionDate DATETIME, PublishDate DATETIME, RightToLeft BOOL, OT BOOL, NT BOOL, Strong BOOL, Language TEXT, CustomCSS TEXT, VerseRules TEXT)")
c.execute("INSERT INTO Details VALUES ('Test Bible','TB','test','1.0','2024-01-01','2024-01-01',0,1,1,1,'eng','',NULL)")
c.execute("CREATE TABLE Bible(Book INT, Chapter INT, Verse INT, Scripture TEXT, Primary Key(Book,Chapter,Verse))")
verses = [
    (43, 3, 16, "<RF q= faith>For God so loved the world<Rf> that he gave <FI>his only begotten Son</Fi>, that whoever believes in him should not perish but have eternal life. <WG25><WG2316><WG3588> <RX43.3.17>"),
    (43, 3, 17, "For God did not send his Son into the world to judge the world, but that the world might be saved through him."),
    (1, 1, 1, "<TS>In the beginning<Ts> <FI>God</Fi> created the heavens and the earth. <CM>And the earth was without form"),
    (1, 1, 2, "And the earth was <FU>without form</Fu> and void, and darkness was over the face of the deep."),
    (45, 1, 1, "<Q><H><wh>word<WH3068><h><X>YHWH<x><T>LORD<t><q> <Q><H><wh>my shepherd<WH7462><h><X>ro'i<x><T>is my shepherd<t><q>"),
]
c.executemany("INSERT INTO Bible VALUES (?,?,?,?)", verses)
c.commit(); c.close()

# --- Dictionary module ---
p2 = os.path.join(d, "test.dct.mybible")
if os.path.exists(p2):
    os.remove(p2)
c = sqlite3.connect(p2)
c.execute("CREATE TABLE Details (Description NVARCHAR(255), Abbreviation NVARCHAR(50), Language TEXT, Strong BOOL)")
c.execute("INSERT INTO Details VALUES ('Test Dictionary','TD','eng',1)")
c.execute("CREATE TABLE Dictionary(Word NVARCHAR(100), Article TEXT, Primary Key(Word))")
c.execute("INSERT INTO Dictionary VALUES ('agape','<p>Agape is <b>divine love</b>. See <a href=\"#x\">link</a>.</p>')")
c.execute("INSERT INTO Dictionary VALUES ('pistis','<p>Pistis = faith.</p>')")
c.execute("CREATE TABLE Meta(Key TEXT, Value TEXT)")
c.execute("INSERT INTO Meta VALUES ('count','2')")
c.commit(); c.close()

print("created:", os.listdir(d))
