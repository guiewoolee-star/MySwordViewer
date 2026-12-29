using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace MySwordViewer;

/// <summary>
/// Reads MySword .mybible modules. These are SQLite databases; content modules
/// carry a type prefix: bbl (Bible), cmt (Commentary), dct (Dictionary),
/// bok (Book), jor (Journal).
/// </summary>
public sealed class ModuleReader : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly string _path;

    public string ModulePath => _path;
    public Dictionary<string, string> Details { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string ModuleType { get; private set; } = "";
    public string Description => Details.TryGetValue("Description", out var d) ? d : "";
    public string Abbreviation => Details.TryGetValue("Abbreviation", out var a) ? a : "";
    public string Language => Details.TryGetValue("Language", out var l) ? l : "";
    public bool RightToLeft => Details.TryGetValue("RightToLeft", out var r) && r is "1" or "True" or "true";
    private bool DetailBool(string key) =>
        Details.TryGetValue(key, out var v) && v is "1" or "True" or "true";
    public bool RightToLeftOT => DetailBool("RightToLeftOT");
    public bool RightToLeftNT => DetailBool("RightToLeftNT");

    /// <summary>RTL flag for a given book (1-39 = OT, 40+ = NT), per-testament overrides.</summary>
    public bool RightToLeftForBook(int book)
    {
        if (book >= 1 && book <= 39) return RightToLeftOT || RightToLeft;
        if (book >= 40) return RightToLeftNT || RightToLeft;
        return RightToLeft;
    }
    public string? CustomCss => Details.TryGetValue("CustomCSS", out var c) && c.Length > 0 ? c : null;
    public string? VerseRules => Details.TryGetValue("VerseRules", out var v) && v.Length > 0 ? v : null;

    public bool HasTable(string name)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=@n LIMIT 1";
        cmd.Parameters.AddWithValue("@n", name);
        return cmd.ExecuteScalar() != null;
    }

    public List<string> TableNames()
    {
        var list = new List<string>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var name = r.GetString(0);
            if (!IsShadowTable(name)) list.Add(name);
        }
        return list;
    }

    /// <summary>FTS shadow tables and other internal tables not worth browsing.</summary>
    public static bool IsShadowTable(string name) =>
        name.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("fts", StringComparison.OrdinalIgnoreCase);

    public List<ColumnInfo> ColumnsOf(string table)
    {
        var list = new List<ColumnInfo>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info([{table.Replace("]", "]]")}])";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new ColumnInfo(r.GetString(1), r.GetString(2) ?? ""));
        return list;
    }

    public sealed record ColumnInfo(string Name, string Type);

    private ModuleReader(SqliteConnection conn, string path)
    {
        _conn = conn;
        _path = path;
    }

    /// <summary>Opens a .mybible file read-only. Returns null if it is not a SQLite DB.</summary>
    public static ModuleReader? Open(string path)
    {
        // Quick magic check: SQLite files start with "SQLite format 3\0".
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buf = new byte[16];
            if (fs.Read(buf, 0, buf.Length) < 16 ||
                Encoding.ASCII.GetString(buf, 0, 15) != "SQLite format 3")
                return null;
        }
        catch { return null; }

        try
        {
            var conn = new SqliteConnection($"Data Source={path};Mode=ReadOnly");
            conn.Open();
            var reader = new ModuleReader(conn, path);
            reader.DetectType();
            reader.LoadDetails();
            return reader;
        }
        catch
        {
            return null;
        }
    }

    private void DetectType()
    {
        var name = Path.GetFileName(_path).ToLowerInvariant();
        foreach (var t in new[] { "bbl", "cmt", "dct", "bok", "jor", "map" })
            if (name.Contains($".{t}.mybible")) { ModuleType = t; return; }
        if (HasTable("Bible")) ModuleType = "bbl";
        else if (HasTable("Commentary")) ModuleType = "cmt";
        else if (HasTable("Dictionary")) ModuleType = "dct";
        else ModuleType = "db";
    }

    private void LoadDetails()
    {
        if (!HasTable("Details")) return;
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM Details LIMIT 1";
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return;
            for (int i = 0; i < r.FieldCount; i++)
            {
                var name = r.GetName(i);
                var val = r.IsDBNull(i) ? "" : r.GetValue(i)?.ToString() ?? "";
                Details[name] = val;
            }
        }
        catch { /* Details schema may vary; ignore */ }
    }

    public bool IsBible => ModuleType == "bbl" && HasTable("Bible");

    private string? _refLang;
    private bool _refLangSensed;
    private string? _sampleText;

    /// <summary>Language code used for scripture-reference parsing
    /// ("kor", "deu", "eng", …). From the Details Language field when
    /// recognized, else detected from the module's text content.
    /// "" means undetermined — the universal notation set is used.</summary>
    public string RefLang
    {
        get
        {
            if (_refLangSensed) return _refLang ?? "";
            _refLangSensed = true;
            var code = RefLinker.CanonicalLang(Language);
            if (code.Length == 0) code = RefLinker.DetectLang(SampleContentText());
            _refLang = code;
            return code;
        }
    }

    /// <summary>Samples the module's main text column (up to ~120 KB) for
    /// language detection.</summary>
    private string SampleContentText()
    {
        if (_sampleText != null) return _sampleText;
        var sb = new StringBuilder(131072);
        var candidates = new List<(string Table, string Col)>
        {
            ("Bible", "Scripture"), ("journal", "content"),
            ("commentary", "data"), ("dictionary", "data"),
        };
        foreach (var (table, col) in candidates)
        {
            if (!HasTable(table)) continue;
            var cols = ColumnsOf(table);
            if (!cols.Any(c => c.Name.Equals(col, StringComparison.OrdinalIgnoreCase))) continue;
            try
            {
                using var cmd = _conn.CreateCommand();
                cmd.CommandText =
                    $"SELECT \"{col.Replace("\"", "\"\"")}\" FROM \"{table.Replace("\"", "\"\"")}\" LIMIT 300";
                using var r = cmd.ExecuteReader();
                while (r.Read() && sb.Length < 120000)
                {
                    var v = r.IsDBNull(0) ? null : r.GetValue(0);
                    var s = v switch
                    {
                        byte[] b => Encoding.UTF8.GetString(b),
                        _ => v?.ToString()
                    };
                    if (!string.IsNullOrEmpty(s)) sb.Append(s).Append('\n');
                }
            }
            catch { /* try next candidate */ }
            if (sb.Length > 2000) break;
        }
        _sampleText = sb.ToString();
        return _sampleText;
    }

    /// <summary>True for Korean-language Bible modules (kor/ko language code,
    /// or Hangul syllables in the module metadata).</summary>
    public bool IsKoreanBible
    {
        get
        {
            if (!IsBible) return false;
            var l = Language.Trim();
            if (l.Equals("kor", StringComparison.OrdinalIgnoreCase) ||
                l.Equals("ko", StringComparison.OrdinalIgnoreCase)) return true;
            return HasHangul(Description) || HasHangul(Abbreviation);
        }
    }

    private static bool HasHangul(string s)
    {
        foreach (var c in s)
            if (c >= '가' && c <= '힣') return true;
        return false;
    }

    private static bool TryInt(object? v, out int n)
    {
        n = 0;
        if (v == null) return false;
        if (v is int i) { n = i; return true; }
        if (v is long l) { n = (int)l; return true; }
        return int.TryParse(v.ToString(), out n);
    }

    /// <summary>Returns distinct book numbers present in the Bible table.</summary>
    public List<int> BibleBooks()
    {
        var list = new List<int>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT DISTINCT Book FROM Bible ORDER BY Book";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            if (TryInt(r.IsDBNull(0) ? null : r.GetValue(0), out var b)) list.Add(b);
        return list;
    }

    public List<int> BibleChapters(int book)
    {
        var list = new List<int>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT DISTINCT Chapter FROM Bible WHERE Book=@b ORDER BY Chapter";
        cmd.Parameters.AddWithValue("@b", book);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            if (TryInt(r.IsDBNull(0) ? null : r.GetValue(0), out var c)) list.Add(c);
        return list;
    }

    public List<(int Verse, string Text)> BibleChapter(int book, int chapter)
    {
        var list = new List<(int, string)>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT Verse, Scripture FROM Bible WHERE Book=@b AND Chapter=@c ORDER BY Verse";
        cmd.Parameters.AddWithValue("@b", book);
        cmd.Parameters.AddWithValue("@c", chapter);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var verse = TryInt(r.IsDBNull(0) ? null : r.GetValue(0), out var v) ? v : 0;
            var raw = r.IsDBNull(1) ? null : r.GetValue(1);
            var text = raw switch
            {
                null => "",
                byte[] b => Encoding.UTF8.GetString(b),
                _ => raw.ToString() ?? ""
            };
            list.Add((verse, text));
        }
        return list;
    }

    // ---- verse-number remapping -------------------------------------------
    // Some modules number verses differently (e.g. German editions that count
    // Psalm superscriptions). They embed the standard verse number in the
    // text: "<FI>n<Fi>" (n counts the superscription, so standard = n-1) or a
    // "<ruby>C:V<rt>…" marker where C:V is already the standard reference.
    // ModuleVerseFor() converts a standard verse number to the module's own.

    private sealed class VerseAnchor
    {
        public int Mod, Lo, Hi;
    }

    private readonly Dictionary<(int Book, int Chapter), List<VerseAnchor>?> _verseMaps = new();

    private static readonly Regex FiNumRx = new(@"<FI>\s*(\d{1,3})", RegexOptions.Compiled);
    private static readonly Regex RubyRefRx = new(
        @"<ruby>\s*(\d{1,3})\s*:\s*(\d{1,3})\s*<rt>", RegexOptions.Compiled);
    // Invisible marker written by VerseMarker.AutoInsert: "<VS B.C.V>"
    // carries the standard verse coordinate; unknown to GbfConverter so it
    // renders as nothing.
    private static readonly Regex VsMarkRx = new(
        @"<VS\s*(\d{1,2})\.(\d{1,3})\.(\d{1,3})", RegexOptions.Compiled);

    /// <summary>Maps a standard verse number to this module's own verse number
    /// within the chapter. Returns 0 for verse-less requests; falls back to the
    /// identity mapping (clamped) for chapters without markers.</summary>
    public int ModuleVerseFor(int book, int chapter, int stdVerse)
    {
        if (stdVerse <= 0) return 0;
        var verses = BibleChapter(book, chapter);
        if (verses.Count == 0) return 0;
        var map = VerseMapFor(book, chapter, verses);
        if (map == null)
            return Math.Clamp(stdVerse, 1, verses[^1].Verse);
        VerseAnchor? prev = null, next = null;
        foreach (var a in map)
        {
            if (stdVerse >= a.Lo && stdVerse <= a.Hi) return a.Mod;
            if (a.Hi < stdVerse) prev = a;
            else { next = a; break; }
        }
        if (prev == null)
        {
            // Before the first anchor: assume 1:1 numbering backwards.
            var f = map[0];
            return Math.Clamp(f.Mod - (f.Lo - stdVerse), 1, f.Mod);
        }
        if (next == null)
        {
            // After the last anchor: assume 1:1 numbering forwards.
            var l = map[^1];
            return Math.Clamp(l.Mod + (stdVerse - l.Hi), l.Mod, verses[^1].Verse);
        }
        // In a gap between anchors: interpolate by verse density.
        var dStd = next.Lo - prev.Hi;
        var dMod = next.Mod - prev.Mod;
        if (dStd <= 0 || dMod <= 0) return next.Mod;
        var t = stdVerse - prev.Hi;
        return prev.Mod + (int)Math.Round((double)t * dMod / dStd);
    }

    private List<VerseAnchor>? VerseMapFor(int book, int chapter,
        List<(int Verse, string Text)> verses)
    {
        var key = (book, chapter);
        if (_verseMaps.TryGetValue(key, out var cached)) return cached;

        var fis = new List<int>?[verses.Count];
        var minFi = int.MaxValue;
        for (var i = 0; i < verses.Count; i++)
        {
            var ms = FiNumRx.Matches(verses[i].Text);
            if (ms.Count == 0) continue;
            var list = new List<int>(ms.Count);
            foreach (Match m in ms)
            {
                var n = int.Parse(m.Groups[1].Value);
                list.Add(n);
                if (n < minFi) minFi = n;
            }
            fis[i] = list;
        }
        // <FI> counts the superscription as verse 1 while the standard
        // numbering merges it into verse 1, so standard = FI - (minFI - 1).
        var fiOffset = minFi == int.MaxValue ? 0 : minFi - 1;

        var anchors = new List<VerseAnchor>();
        for (var i = 0; i < verses.Count; i++)
        {
            var text = verses[i].Text;
            var vm = VsMarkRx.Match(text);
            if (vm.Success && int.Parse(vm.Groups[1].Value) == book &&
                int.Parse(vm.Groups[2].Value) == chapter)
            {
                var sv = int.Parse(vm.Groups[3].Value);
                anchors.Add(new VerseAnchor { Mod = verses[i].Verse, Lo = sv, Hi = sv });
                continue;
            }
            var rm = RubyRefRx.Match(text);
            if (rm.Success && rm.Index < 250 &&
                int.Parse(rm.Groups[1].Value) == chapter)
            {
                var sv = int.Parse(rm.Groups[2].Value);
                anchors.Add(new VerseAnchor { Mod = verses[i].Verse, Lo = sv, Hi = sv });
                continue;
            }
            var fl = fis[i];
            if (fl != null && fl.Count > 0)
                anchors.Add(new VerseAnchor
                {
                    Mod = verses[i].Verse,
                    Lo = fl.Min() - fiOffset,
                    Hi = fl.Max() - fiOffset
                });
        }
        var result = anchors.Count > 0 ? anchors : null;
        _verseMaps[key] = result;
        return result;
    }

    /// <summary>Clears cached verse-number maps (after markers are written).</summary>
    public void ResetVerseMaps() => _verseMaps.Clear();

    /// <summary>True when the Bible table carries verse-number markers
    /// (&lt;FI&gt;, &lt;ruby&gt; or &lt;VS&gt;) somewhere.</summary>
    public bool HasVerseMarkers()
    {
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM Bible WHERE " +
                "Scripture LIKE '%<FI>%' OR Scripture LIKE '%<ruby>%' OR " +
                "Scripture LIKE '%<VS %'";
            return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
        }
        catch { return true; } // cannot tell — don't prompt
    }

    /// <summary>Chapters whose last verse number differs from the standard
    /// (개역개정) versification table — i.e. possibly renumbered modules.</summary>
    public List<(int Book, int Chapter)> ShiftedChapters()
    {
        var list = new List<(int Book, int Chapter)>();
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText =
                "SELECT Book, Chapter, MAX(Verse) FROM Bible GROUP BY Book, Chapter";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var b = Convert.ToInt32(r.GetValue(0));
                var c = Convert.ToInt32(r.GetValue(1));
                var maxV = Convert.ToInt32(r.GetValue(2));
                if (b < 1 || b > VerseCounts.Books.Length) continue;
                var row = VerseCounts.Books[b - 1];
                if (c < 1 || c > row.Length) continue;
                if (maxV != row[c - 1]) list.Add((b, c));
            }
        }
        catch { }
        return list;
    }

    /// <summary>Inverse of ModuleVerseFor: the standard verse number that this
    /// module verse corresponds to (identity for unmarked chapters).</summary>
    public int StandardVerseFor(int book, int chapter, int modVerse)
    {
        var verses = BibleChapter(book, chapter);
        if (verses.Count == 0) return 0;
        var map = VerseMapFor(book, chapter, verses);
        if (map == null) return modVerse;
        foreach (var a in map)
            if (a.Mod == modVerse) return a.Lo;
        // Unmarked verses (titles etc.) keep their own number — the next
        // anchor's standard number would wrongly collapse them onto it.
        return modVerse;
    }

    /// <summary>Prepends an invisible "&lt;VS B.C.V&gt;" standard-verse marker to
    /// the given verses. Returns the number of verses updated.</summary>
    public int InsertVerseMarkers(IEnumerable<(int Book, int Chapter, int Verse, int Std)> marks)
    {
        var utf8strict = new UTF8Encoding(false, true);
        var n = 0;
        using var wconn = new SqliteConnection($"Data Source=\"{_path}\"");
        wconn.Open();
        using var tx = wconn.BeginTransaction();
        foreach (var g in marks.GroupBy(m => (m.Book, m.Chapter)))
        {
            var b = g.Key.Book; var c = g.Key.Chapter;
            foreach (var m in g)
            {
                object? raw;
                using (var sel = wconn.CreateCommand())
                {
                    sel.Transaction = tx;
                    sel.CommandText = "SELECT Scripture FROM Bible " +
                        "WHERE Book=@b AND Chapter=@c AND Verse=@v";
                    sel.Parameters.AddWithValue("@b", b);
                    sel.Parameters.AddWithValue("@c", c);
                    sel.Parameters.AddWithValue("@v", m.Verse);
                    raw = sel.ExecuteScalar();
                }
                if (raw == null) continue;
                var isBlob = raw is byte[];
                string text;
                if (isBlob)
                {
                    try { text = utf8strict.GetString((byte[])raw); }
                    catch { continue; }
                }
                else text = raw.ToString() ?? "";
                if (text.Contains("<VS ")) continue;
                var nt = $"<VS {b}.{c}.{m.Std}>" + text;
                using var up = wconn.CreateCommand();
                up.Transaction = tx;
                up.CommandText = "UPDATE Bible SET Scripture=@t " +
                    "WHERE Book=@b AND Chapter=@c AND Verse=@v";
                up.Parameters.AddWithValue("@t",
                    isBlob ? (object)utf8strict.GetBytes(nt) : nt);
                up.Parameters.AddWithValue("@b", b);
                up.Parameters.AddWithValue("@c", c);
                up.Parameters.AddWithValue("@v", m.Verse);
                if (up.ExecuteNonQuery() > 0) n++;
            }
        }
        tx.Commit();
        return n;
    }

    /// <summary>Filesystem path of the open module file.</summary>
    public string FilePath => _path;

    public sealed record RowResult(List<string> Columns, List<object?[]> Rows,
        List<long> RowIds, int Total, bool Ordered);

    /// <summary>Paged raw table read for the generic module browser.</summary>
    public RowResult ReadTable(string table, int offset, int limit)
    {
        var cols = ColumnsOf(table);
        var colNames = cols.Select(c => c.Name).ToList();
        var rows = new List<object?[]>();
        var rowIds = new List<long>();
        int total = 0;

        // Count (best effort).
        try
        {
            using var cnt = _conn.CreateCommand();
            cnt.CommandText = $"SELECT COUNT(*) FROM [{table.Replace("]", "]]")}]";
            total = Convert.ToInt32(cnt.ExecuteScalar());
        }
        catch { }

        bool ordered = true;
        try
        {
            var hasRel = colNames.Any(n =>
                n.Equals("relativeorder", StringComparison.OrdinalIgnoreCase));
            var orderSql = hasRel ? "\"relativeorder\", rowid" : "rowid";
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = $"SELECT rowid, * FROM [{table.Replace("]", "]]")}] ORDER BY {orderSql} LIMIT @l OFFSET @o";
            cmd.Parameters.AddWithValue("@l", limit);
            cmd.Parameters.AddWithValue("@o", offset);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                rowIds.Add(r.IsDBNull(0) ? 0 : Convert.ToInt64(r.GetValue(0)));
                var row = new object?[r.FieldCount - 1];
                for (int i = 1; i < r.FieldCount; i++)
                    row[i - 1] = r.IsDBNull(i) ? null : r.GetValue(i);
                rows.Add(row);
            }
        }
        catch
        {
            ordered = false;
            rowIds.Clear();
            try
            {
                using var cmd = _conn.CreateCommand();
                cmd.CommandText = $"SELECT * FROM [{table.Replace("]", "]]")}] LIMIT @l OFFSET @o";
                cmd.Parameters.AddWithValue("@l", limit);
                cmd.Parameters.AddWithValue("@o", offset);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var row = new object?[r.FieldCount];
                    for (int i = 0; i < r.FieldCount; i++)
                        row[i] = r.IsDBNull(i) ? null : r.GetValue(i);
                    rows.Add(row);
                }
            }
            catch { }
        }

        return new RowResult(colNames, rows, rowIds, total, ordered);
    }

    // ---------------- Sidebar tree / item browsing ----------------

    public sealed class SideNode
    {
        public string Type { get; set; } = "item";   // book | chapter | item | more
        public string Label { get; set; } = "";
        public string? Table { get; set; }
        public long Id { get; set; }
        public int Offset { get; set; }
        public List<SideNode>? Children { get; set; }
    }

    public sealed class ExpandResult
    {
        public string? Table { get; set; }
        public List<SideNode> Nodes { get; set; } = new();
        public int Total { get; set; }
        public bool HasMore { get; set; }
    }

    public sealed class SearchHit
    {
        public string Table { get; set; } = "";
        public long Id { get; set; }
        public string Label { get; set; } = "";
    }

    public sealed class SearchGroup
    {
        public string Table { get; set; } = "";
        public List<SearchHit> Items { get; set; } = new();
    }

    private const int SidebarPageSize = 300;

    /// <summary>Picks the best human-readable label column for a table.</summary>
    public string? LabelColumn(string table)
    {
        var cols = ColumnsOf(table);
        if (cols.Count == 0) return null;
        // Higher-priority names win regardless of column order.
        var preferred = new[] { "word", "title", "name", "location", "headword", "key", "label", "term", "id" };
        foreach (var p in preferred)
        {
            var hit = cols.FirstOrDefault(c => c.Name.Equals(p, StringComparison.OrdinalIgnoreCase));
            if (hit != null) return hit.Name;
        }
        foreach (var c in cols)
            if (c.Type.Contains("TEXT", StringComparison.OrdinalIgnoreCase) ||
                c.Type.Contains("CHAR", StringComparison.OrdinalIgnoreCase) ||
                c.Type.Contains("CLOB", StringComparison.OrdinalIgnoreCase))
                return c.Name;
        return cols[0].Name;
    }

    private static string QuoteIdent(string ident) => "\"" + ident.Replace("\"", "\"\"") + "\"";

    /// <summary>
    /// Builds sidebar nodes for a table. Tables with book+chapter columns
    /// (commentaries etc.) become a book → chapter → entry tree; other tables
    /// become a flat, searchable item list.
    /// </summary>
    public ExpandResult ExpandTable(string table, int offset = 0)
    {
        var result = new ExpandResult { Table = table };
        var cols = ColumnsOf(table);
        var names = cols.Select(c => c.Name).ToList();
        var lower = names.Select(n => n.ToLowerInvariant()).ToList();
        var label = LabelColumn(table) ?? names.FirstOrDefault() ?? "";
        bool hasBook = lower.Contains("book"), hasChapter = lower.Contains("chapter");

        long total = 0;
        try
        {
            using var cnt = _conn.CreateCommand();
            cnt.CommandText = $"SELECT COUNT(*) FROM {QuoteIdent(table)}";
            total = Convert.ToInt64(cnt.ExecuteScalar());
        }
        catch { }
        result.Total = (int)Math.Min(total, int.MaxValue);

        // Hierarchical mode for commentary-style tables (kept small enough to expand fully).
        // Bible modules always use the book -> chapter -> verse tree regardless of size.
        bool bibleTree = IsBible && table.Equals("Bible", StringComparison.OrdinalIgnoreCase)
                         && hasBook && hasChapter;
        if ((hasBook && hasChapter && total > 0 && total <= 100000) || bibleTree)
        {
            result.Nodes = BuildRefTree(table, label);
            return result;
        }

        // Flat mode.
        bool isJournal = table.Equals("journal", StringComparison.OrdinalIgnoreCase);
        var orderParts = new List<string>();
        if (lower.Contains("relativeorder")) orderParts.Add("\"relativeorder\"");
        if (label.Length > 0) orderParts.Add(QuoteIdent(label));
        orderParts.Add("rowid");
        var sql = $"SELECT rowid, {QuoteIdent(label)} FROM {QuoteIdent(table)} " +
                  $"ORDER BY {string.Join(", ", orderParts)} LIMIT @l OFFSET @o";

        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("@l", SidebarPageSize);
            cmd.Parameters.AddWithValue("@o", offset);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = r.IsDBNull(0) ? 0 : Convert.ToInt64(r.GetValue(0));
                var text = r.IsDBNull(1) ? "" : Truncate(r.GetValue(1)?.ToString() ?? "", 120);
                if (isJournal) text = DedupPathLabel(text);
                result.Nodes.Add(new SideNode { Type = "item", Table = table, Id = id, Label = text });
            }
        }
        catch
        {
            // Fallback: no ORDER BY (WITHOUT ROWID tables etc.)
            try
            {
                using var cmd = _conn.CreateCommand();
                cmd.CommandText = $"SELECT rowid, {QuoteIdent(label)} FROM {QuoteIdent(table)} LIMIT @l OFFSET @o";
                cmd.Parameters.AddWithValue("@l", SidebarPageSize);
                cmd.Parameters.AddWithValue("@o", offset);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var id = r.IsDBNull(0) ? 0 : Convert.ToInt64(r.GetValue(0));
                    var text = r.IsDBNull(1) ? "" : Truncate(r.GetValue(1)?.ToString() ?? "", 120);
                    if (isJournal) text = DedupPathLabel(text);
                    result.Nodes.Add(new SideNode { Type = "item", Table = table, Id = id, Label = text });
                }
            }
            catch { }
        }

        result.HasMore = offset + result.Nodes.Count < total;
        if (result.HasMore)
            result.Nodes.Add(new SideNode { Type = "more", Table = table, Offset = offset + SidebarPageSize,
                Label = Lang.T("h_more", total - offset - result.Nodes.Count) });
        return result;
    }

    /// <summary>
    /// Flattens " / "-separated path titles, dropping leading words already
    /// shown by an earlier segment while keeping "/" between distinct paths:
    /// "Matthew / Matthew 1" → "Matthew 1",
    /// "Matthew / Matthew 1 / Mark" → "Matthew 1 / Mark".
    /// </summary>
    private static string DedupPathLabel(string s)
    {
        if (string.IsNullOrEmpty(s) || !s.Contains(" / ")) return s;
        var parts = s.Split(new[] { " / " }, StringSplitOptions.None);
        if (parts.Length < 2) return s;
        var sb = new System.Text.StringBuilder(parts[0]);
        for (int i = 1; i < parts.Length; i++)
        {
            var cur = parts[i];
            var strip = 0;
            for (int j = i - 1; j >= 0; j--)
            {
                var prev = parts[j];
                if (prev.Length > 0 && cur.Length > prev.Length &&
                    cur.StartsWith(prev + " ", StringComparison.Ordinal))
                {
                    strip = prev.Length + 1;
                    break;
                }
            }
            if (strip > 0)
            {
                var seg = cur.Substring(strip);
                if (seg.Length > 0) sb.Append(' ').Append(seg);
            }
            else sb.Append(" / ").Append(cur);
        }
        return sb.ToString();
    }

    private List<SideNode> BuildRefTree(string table, string label)
    {
        var nodes = new List<SideNode>();
        var books = new List<(long Id, object? Val)>();
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = $"SELECT DISTINCT \"Book\" FROM {QuoteIdent(table)} ORDER BY \"Book\"";
            using var r = cmd.ExecuteReader();
            while (r.Read() && books.Count < 200)
                books.Add((books.Count, r.IsDBNull(0) ? null : r.GetValue(0)));
        }
        catch { return nodes; }

        foreach (var (_, bval) in books)
        {
            var bookNode = new SideNode { Type = "book", Label = RefLabel(bval) };
            var chapters = new List<object?>();
            try
            {
                using var cmd = _conn.CreateCommand();
                cmd.CommandText = $"SELECT DISTINCT \"Chapter\" FROM {QuoteIdent(table)} WHERE \"Book\"=@b ORDER BY \"Chapter\"";
                cmd.Parameters.AddWithValue("@b", bval ?? DBNull.Value);
                using var r = cmd.ExecuteReader();
                while (r.Read() && chapters.Count < 200)
                    chapters.Add(r.IsDBNull(0) ? null : r.GetValue(0));
            }
            catch { }

            foreach (var cval in chapters)
            {
                var chNode = new SideNode { Type = "chapter", Label = Lang.T("h_chapterLabel", cval) };
                try
                {
                    using var cmd = _conn.CreateCommand();
                    cmd.CommandText = $"SELECT rowid AS rid, * FROM {QuoteIdent(table)} WHERE \"Book\"=@b AND \"Chapter\"=@c ORDER BY rowid LIMIT 1000";
                    cmd.Parameters.AddWithValue("@b", bval ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@c", cval ?? DBNull.Value);
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        var id = r.IsDBNull(0) ? 0 : Convert.ToInt64(r.GetValue(0));
                        chNode.Children ??= new List<SideNode>();
                        chNode.Children.Add(new SideNode
                        {
                            Type = "item", Table = table, Id = id,
                            Label = ItemLabel(r, label)
                        });
                    }
                }
                catch { }
                if (chNode.Children is { Count: > 0 }) bookNode.Children ??= new List<SideNode>();
                if (chNode.Children is { Count: > 0 }) bookNode.Children!.Add(chNode);
            }
            if (bookNode.Children is { Count: > 0 }) nodes.Add(bookNode);
        }
        return nodes;
    }

    private static string RefLabel(object? v)
    {
        if (v == null) return "?";
        if (TryInt(v, out var n))
            return n is >= 1 and <= 66 ? BookNames.NameOf(n) : n.ToString();
        return v.ToString() ?? "?";
    }

    private static string ItemLabel(SqliteDataReader r, string label)
    {
        // Map column name -> ordinal (first occurrence wins for duplicate names).
        var ord = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < r.FieldCount; i++)
            if (!ord.ContainsKey(r.GetName(i))) ord[r.GetName(i)] = i;

        int? fv = null, tv = null, vv = null;
        if (ord.TryGetValue("fromverse", out var fi)) fv = ColInt(r, fi);
        if (ord.TryGetValue("toverse", out var ti)) tv = ColInt(r, ti);
        if (ord.TryGetValue("verse", out var vi)) vv = ColInt(r, vi);
        if (fv.HasValue && tv.HasValue && (fv.Value > 0 || tv.Value > 0)) return $"{fv.Value}–{tv.Value}";
        if (vv.HasValue && vv.Value > 0) return vv.Value.ToString();
        if (fv.HasValue && fv.Value > 0) return fv.Value.ToString();

        if (label.Length > 0 && ord.TryGetValue(label, out var li) && li < r.FieldCount && !r.IsDBNull(li))
            return Truncate(r.GetValue(li)?.ToString() ?? "", 120);
        return "#" + (r.FieldCount > 0 ? r.GetValue(0)?.ToString() : "");
    }

    private static int? ColInt(SqliteDataReader r, int i)
    {
        if (i >= r.FieldCount || r.IsDBNull(i)) return null;
        return TryInt(r.GetValue(i), out var n) ? n : null;
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "…";

    /// <summary>Searches the label column of every browsable table.</summary>
    public List<SearchHit> SearchItems(string query, int perTable = 30)
    {
        var hits = new List<SearchHit>();
        if (string.IsNullOrWhiteSpace(query)) return hits;
        var q = "%" + query.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

        foreach (var table in TableNames())
        {
            var label = LabelColumn(table);
            if (label == null) continue;
            try
            {
                using var cmd = _conn.CreateCommand();
                cmd.CommandText = $"SELECT rowid, {QuoteIdent(label)} FROM {QuoteIdent(table)} " +
                                  $"WHERE CAST({QuoteIdent(label)} AS TEXT) LIKE @q ESCAPE '\\' LIMIT @l";
                cmd.Parameters.AddWithValue("@q", q);
                cmd.Parameters.AddWithValue("@l", perTable);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var id = r.IsDBNull(0) ? 0 : Convert.ToInt64(r.GetValue(0));
                    var text = r.IsDBNull(1) ? "" : Truncate(r.GetValue(1)?.ToString() ?? "", 120);
                    hits.Add(new SearchHit { Table = table, Id = id, Label = text });
                    if (hits.Count >= 300) return hits;
                }
            }
            catch { }
        }
        return hits;
    }

    /// <summary>SearchItems grouped by table for the sidebar UI.</summary>
    public List<SearchGroup> SearchGrouped(string query)
    {
        var groups = new List<SearchGroup>();
        foreach (var hit in SearchItems(query))
        {
            var g = groups.Find(x => x.Table == hit.Table);
            if (g == null) { g = new SearchGroup { Table = hit.Table }; groups.Add(g); }
            g.Items.Add(hit);
        }
        return groups;
    }

    /// <summary>Fetches one row by rowid and renders it as an HTML page.</summary>
    public string RowPageHtml(string table, long rowId)
    {
        var sb = new StringBuilder();
        var hasData = HasTable("data");
        sb.Append("<h3 style=\"margin-top:0\">" + System.Net.WebUtility.HtmlEncode(table) + "</h3>");
        var frBtn = IsBible && table.Equals("Bible", StringComparison.OrdinalIgnoreCase)
            ? $"<button class=\"frbtn\" data-table=\"{System.Net.WebUtility.HtmlEncode(table)}\" data-rowid=\"{rowId}\" " +
              $"title=\"{System.Net.WebUtility.HtmlEncode(Lang.T("h_frVerseTitle"))}\" " +
              $"style=\"margin-right:6px\">{System.Net.WebUtility.HtmlEncode(Lang.T("h_frVerseBtn"))}</button>"
            : "";
        sb.Append($"<div style=\"text-align:right;margin:-6px 0 10px\">{frBtn}" +
                  $"<button class=\"roweditbtn\" data-table=\"{System.Net.WebUtility.HtmlEncode(table)}\" data-rowid=\"{rowId}\">{Lang.T("h_edit")}</button></div>");
        int bibleBook = 0;
        if (IsBible && table.Equals("Bible", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var bc = _conn.CreateCommand();
                bc.CommandText = "SELECT Book FROM Bible WHERE rowid=@id LIMIT 1";
                bc.Parameters.AddWithValue("@id", rowId);
                bibleBook = TryInt(bc.ExecuteScalar(), out var bv) ? bv : 0;
            }
            catch { }
        }
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = $"SELECT * FROM {QuoteIdent(table)} WHERE rowid=@id LIMIT 1";
            cmd.Parameters.AddWithValue("@id", rowId);
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                sb.Append("<p style=\"color:#888\">" + Lang.T("s_rowNotFound") + "</p>");
                return sb.ToString();
            }
            var colNames = new string[r.FieldCount];
            var colVals = new object?[r.FieldCount];
            for (int i = 0; i < r.FieldCount; i++)
            {
                colNames[i] = r.GetName(i);
                colVals[i] = r.IsDBNull(i) ? null : r.GetValue(i);
            }
            var (ctxBook, ctxChapter) = RowContext(colNames, colVals, table);
            for (int i = 0; i < r.FieldCount; i++)
            {
                var name = colNames[i];
                var val = colVals[i];
                sb.Append("<h4 style=\"color:#9cdcfe;margin:14px 0 4px;font-size:14px\">")
                  .Append(System.Net.WebUtility.HtmlEncode(name)).Append("</h4>");
                string cellHtml;
                if (val is byte[] imgB && MediaMime(imgB) != null)
                {
                    cellHtml = MediaHtml(imgB);
                }
                else
                {
                    var dispVal = val;
                    if (table.Equals("journal", StringComparison.OrdinalIgnoreCase)
                        && name.Equals("title", StringComparison.OrdinalIgnoreCase)
                        && val is string ts)
                        dispVal = DedupPathLabel(ts);
                    cellHtml = CellToHtml(dispVal, ctxBook, ctxChapter, RefLang);
                    if (val != null && IsBible && table.Equals("Bible", StringComparison.OrdinalIgnoreCase)
                        && name.Equals("Scripture", StringComparison.OrdinalIgnoreCase))
                    {
                        var txt = val is byte[] bb2 ? Encoding.UTF8.GetString(bb2) : val.ToString() ?? "";
                        if (txt.Length > 0)
                            cellHtml = GbfConverter.Convert(Html.SwapWords(txt, bibleBook));
                    }
                    if (hasData) cellHtml = ResolveContentImages(cellHtml);
                }
                sb.Append("<div class=\"cell\">").Append(cellHtml).Append("</div>");
            }
        }
        catch (Exception ex)
        {
            sb.Append("<p style=\"color:#e06c60\">" + System.Net.WebUtility.HtmlEncode(ex.Message) + "</p>");
        }
        return sb.ToString();
    }

    /// <summary>Fetches one row and renders only its content column (e.g. "data")
    /// as an HTML fragment — used by the Strong popup.</summary>
    public string RowDataHtml(string table, long rowId)
    {
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = $"SELECT * FROM {QuoteIdent(table)} WHERE rowid=@id LIMIT 1";
            cmd.Parameters.AddWithValue("@id", rowId);
            using var r = cmd.ExecuteReader();
            if (!r.Read())
                return "<p style=\"color:#888\">" + Lang.T("s_rowNotFound") + "</p>";

            // Prefer the "data" content column; fall back to the longest text column.
            var names = new string[r.FieldCount];
            var values = new object?[r.FieldCount];
            var dataIdx = -1; var longestIdx = -1; var longestLen = -1;
            for (int i = 0; i < r.FieldCount; i++)
            {
                names[i] = r.GetName(i);
                values[i] = r.IsDBNull(i) ? null : r.GetValue(i);
                var s = values[i] switch
                {
                    byte[] b => System.Text.Encoding.UTF8.GetString(b),
                    _ => values[i]?.ToString()
                };
                var len = s?.Length ?? 0;
                if (string.Equals(names[i], "data", StringComparison.OrdinalIgnoreCase)) dataIdx = i;
                if (len > longestLen) { longestIdx = i; longestLen = len; }
            }
            var best = dataIdx >= 0 ? dataIdx : longestIdx;
            if (best >= 0)
            {
                var (cb, cc) = RowContext(names, values, table);
                var frag = CellToHtml(values[best] is byte[] bb ? System.Text.Encoding.UTF8.GetString(bb) : values[best], cb, cc, RefLang);
                return ResolveContentImages(frag);
            }
            return "<p style=\"color:#888\">" + Lang.T("h_noContent") + "</p>";
        }
        catch (Exception ex)
        {
            return "<p style=\"color:#e06c60\">" + System.Net.WebUtility.HtmlEncode(ex.Message) + "</p>";
        }
    }

    /// <summary>Extracts a book/chapter context from a row's "book"/"chapter"
    /// (or "Book"/"Chapter") columns so bookless references in its text cells
    /// resolve against the right passage. For journal rows without those
    /// columns, the book/chapter is derived from the entry "title"
    /// (e.g. "Matthew / Matthew 1", "요한계시록 22").
    /// Returns (0,0) when absent.</summary>
    internal static (int Book, int Chapter) RowContext(IReadOnlyList<string> names, IReadOnlyList<object?> values,
        string? table = null)
    {
        int book = 0, chapter = 0;
        var n = Math.Min(names.Count, values.Count);
        for (int i = 0; i < n; i++)
        {
            if (names[i].Equals("book", StringComparison.OrdinalIgnoreCase) && book == 0)
                book = CtxInt(values[i]);
            else if (names[i].Equals("chapter", StringComparison.OrdinalIgnoreCase) && chapter == 0)
                chapter = CtxInt(values[i]);
        }
        if (book == 0 && table != null &&
            table.Equals("journal", StringComparison.OrdinalIgnoreCase))
        {
            for (int i = 0; i < n; i++)
            {
                if (!names[i].Equals("title", StringComparison.OrdinalIgnoreCase)) continue;
                var ts = values[i] switch
                {
                    string s => s,
                    byte[] bb => Encoding.UTF8.GetString(bb),
                    _ => values[i]?.ToString()
                };
                var (tb, tc) = RefLinker.ContextFromTitle(ts);
                if (tb > 0) { book = tb; if (chapter == 0) chapter = tc; }
                break;
            }
        }
        return (book, chapter);
    }

    private static int CtxInt(object? v) => v switch
    {
        null => 0,
        int i => i,
        long l => (int)l,
        short s => s,
        _ => int.TryParse(v.ToString(), out var n) ? n : 0
    };

    private static string CellToHtml(object? cell, int ctxBook = 0, int ctxChapter = 0, string? lang = null)
    {
        if (cell == null) return "<i style=\"color:#666\">NULL</i>";
        if (cell is byte[] bytes) return $"<i>[BLOB {bytes.Length} bytes]</i>";
        var s = cell.ToString() ?? "";
        if (s.Contains('<') && s.Contains('>'))
            return RefLinker.AutoLink(GbfConverter.FootnotesToLinks(s), ctxBook, ctxChapter, lang); // module HTML content
        return RefLinker.AutoLink(System.Net.WebUtility.HtmlEncode(s), ctxBook, ctxChapter, lang);
    }

    // ---------------- Media blobs (image/audio/video) ----------------

    private readonly Dictionary<string, (string Uri, string Mime)?> _mediaCache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Returns the MIME type for a media blob, or null.</summary>
    private static string? MediaMime(byte[] b)
    {
        if (b.Length < 12) return null;
        if (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "image/png";
        if (b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46) return "image/gif";
        if (b[0] == 0x42 && b[1] == 0x4D) return "image/bmp";
        if (b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46)
        {
            if (b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50) return "image/webp";
            if (b[8] == 0x57 && b[9] == 0x41 && b[10] == 0x56 && b[11] == 0x45) return "audio/wav";
        }
        if (b[0] == 0x4F && b[1] == 0x67 && b[2] == 0x67 && b[3] == 0x53) return "audio/ogg";
        if (b[0] == 0x66 && b[1] == 0x4C && b[2] == 0x61 && b[3] == 0x43) return "audio/flac";
        if (b[0] == 0x49 && b[1] == 0x44 && b[2] == 0x33) return "audio/mpeg";      // ID3
        if (b[0] == 0xFF && b[1] >= 0xE0) return "audio/mpeg";                        // MP3 frame sync
        if (b[4] == 0x66 && b[5] == 0x74 && b[6] == 0x79 && b[7] == 0x70) return "video/mp4";
        return null;
    }

    private static string MediaHtml(byte[] b)
    {
        var mime = MediaMime(b) ?? "application/octet-stream";
        var uri = "data:" + mime + ";base64," + Convert.ToBase64String(b);
        if (mime.StartsWith("audio/", StringComparison.Ordinal))
            return "<audio controls src=\"" + uri + "\" style=\"max-width:100%\"></audio>";
        if (mime.StartsWith("video/", StringComparison.Ordinal))
            return "<video controls src=\"" + uri + "\" style=\"max-width:100%\"></video>";
        return "<img src=\"" + uri + "\" style=\"max-width:100%;height:auto\" alt=\"\"/>";
    }

    /// <summary>Looks up a filename (e.g. "1.jpg"/"intro.mp3") in the module's
    /// "data" table and returns a data: URI + MIME for its media blob.</summary>
    private (string Uri, string Mime)? FindMedia(string src)
    {
        var baseName = Path.GetFileName(
            src.Trim().Replace("\"", "").Replace("'", "").Replace("<", "").Replace(">", ""));
        if (baseName.Length == 0) return null;
        if (_mediaCache.TryGetValue(baseName, out var cached)) return cached;
        (string Uri, string Mime)? result = null;
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM data WHERE id=@s OR filename=@s LIMIT 1";
            cmd.Parameters.AddWithValue("@s", baseName);
            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                for (var i = 0; i < r.FieldCount; i++)
                {
                    if (r.IsDBNull(i)) continue;
                    if (r.GetValue(i) is byte[] bb)
                    {
                        var mime = MediaMime(bb);
                        if (mime != null)
                        {
                            result = ("data:" + mime + ";base64," + Convert.ToBase64String(bb), mime);
                            break;
                        }
                    }
                }
            }
        }
        catch { }
        _mediaCache[baseName] = result;
        return result;
    }

    private static readonly System.Text.RegularExpressions.Regex ImgSrcRe = new(
        "(<img\\b[^>]*?\\bsrc\\s*=\\s*)(['\"]?)([^'\">\\s]+)(\\2[^>]*>)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase |
        System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Text.RegularExpressions.Regex AnchorHrefRe = new(
        "<a\\b[^>]*?\\bhref\\s*=\\s*(['\"]?)([^'\">\\s]+)\\1[^>]*>([\\s\\S]*?)</a>",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase |
        System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Rewrites &lt;img src='file.jpg'&gt; and audio/video
    /// &lt;a href='file.mp3'&gt; references in module HTML to inline media.</summary>
    public string ResolveContentImages(string html)
    {
        if (string.IsNullOrEmpty(html) || !HasTable("data")) return html;
        if (html.IndexOf("<img", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            html = ImgSrcRe.Replace(html, m =>
            {
                var media = FindMedia(m.Groups[3].Value);
                return media == null ? m.Value
                    : m.Groups[1].Value + m.Groups[2].Value + media.Value.Uri + m.Groups[4].Value;
            });
        }
        if (html.IndexOf("<a", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            html = AnchorHrefRe.Replace(html, m =>
            {
                var media = FindMedia(m.Groups[2].Value);
                if (media == null) return m.Value;
                var mime = media.Value.Mime;
                if (!mime.StartsWith("audio/", StringComparison.Ordinal) &&
                    !mime.StartsWith("video/", StringComparison.Ordinal))
                    return m.Value;
                var name = System.Net.WebUtility.HtmlEncode(Path.GetFileName(m.Groups[2].Value));
                var tag = mime.StartsWith("audio/", StringComparison.Ordinal) ? "audio" : "video";
                return name + " <" + tag + " controls src=\"" + media.Value.Uri +
                       "\" style=\"max-width:100%\"></" + tag + ">";
            });
        }
        return html;
    }

    /// <summary>The table editor button is only offered on each module type's
    /// main HTML content column: journal.content (book/journal/map),
    /// commentary.data, dictionary.data, Bible.Scripture.</summary>
    private static bool AllowsTableEditor(string table, string col)
    {
        var t = table.ToLowerInvariant();
        var c = col.ToLowerInvariant();
        return (t == "journal" && c == "content") ||
               (t == "commentary" && c == "data") ||
               (t == "dictionary" && c == "data") ||
               (t == "bible" && c == "scripture");
    }

    // ---------------- Row editing ----------------

    /// <summary>Edit-form fragment for one row (used by the table view).</summary>
    public string EditRowHtml(string table, long rowId)
    {
        var sb = new StringBuilder();
        sb.Append($"<h3 style=\"margin:0 0 12px\">{System.Net.WebUtility.HtmlEncode(table)} " +
                  $"<span style=\"color:var(--muted);font-weight:normal;font-size:13px\">rowid {rowId}</span></h3>");
        try
        {
            var cols = ColumnsOf(table);
            var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = _conn.CreateCommand())
            {
                cmd.CommandText = $"SELECT * FROM {QuoteIdent(table)} WHERE rowid=@id LIMIT 1";
                cmd.Parameters.AddWithValue("@id", rowId);
                using var r = cmd.ExecuteReader();
                if (!r.Read())
                    return sb.ToString() + "<p style=\"color:#888\">" + Lang.T("s_rowNotFound") + "</p>";
                for (int i = 0; i < r.FieldCount; i++)
                    values[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
            }
            foreach (var c in cols)
            {
                values.TryGetValue(c.Name, out var v);
                string Enc(string? x) => System.Net.WebUtility.HtmlEncode(x);
                sb.Append("<div class=\"ef\">");
                sb.Append($"<div class=\"efl\">{Enc(c.Name)} <span>({Enc(c.Type)})</span></div>");
                if (c.Type.Contains("BLOB", StringComparison.OrdinalIgnoreCase))
                {
                    sb.Append(BlobCellHtml(c.Name, (v as byte[])?.Length ?? 0, ""));
                }
                else if (IsLockedCol(table, c.Name))
                {
                    var kv = v is byte[] kb ? Encoding.UTF8.GetString(kb) : v?.ToString() ?? "";
                    sb.Append($"<div class=\"efblob\">{Lang.T("h_readonlyCol", System.Net.WebUtility.HtmlEncode(kv))}</div>");
                }
                else
                {
                    var text = v switch
                    {
                        null => "",
                        byte[] b => Encoding.UTF8.GetString(b),
                        _ => v.ToString() ?? ""
                    };
                    var isBig = AllowsTableEditor(table, c.Name) &&
                                !table.Equals("bible", StringComparison.OrdinalIgnoreCase);
                    var isMid = table.Equals("bible", StringComparison.OrdinalIgnoreCase) &&
                                c.Name.Equals("scripture", StringComparison.OrdinalIgnoreCase);
                    var rows = isBig ? 32 : isMid ? 16 : text.Length > 400 ? 8 : 3;
                    sb.Append($"<textarea data-col=\"{Enc(c.Name)}\" rows=\"{rows}\"" +
                              (isBig ? " class=\"bigc\"" : "") + ">" + Enc(text) + "</textarea>");
                    sb.Append($"<label class=\"efn\"><input type=\"checkbox\" data-col=\"{Enc(c.Name)}\"> NULL</label>");
                    if (AllowsTableEditor(table, c.Name))
                        sb.Append("<button type=\"button\" class=\"tblbtn ghost\" style=\"font-size:11px;padding:2px 8px;margin-top:4px\">" + Lang.T("h_tableEditBtn") + "</button>");
                }
                sb.Append("</div>");
            }
        }
        catch (Exception ex)
        {
            sb.Append("<p style=\"color:#e06c60\">" + System.Net.WebUtility.HtmlEncode(ex.Message) + "</p>");
            return sb.ToString();
        }
        sb.Append("<div style=\"display:flex;gap:8px;justify-content:flex-end;margin-top:14px\">" +
                  "<button id=\"cancelbtn\" class=\"ghost\">" + Lang.T("k_cancel") + "</button>" +
                  "<button id=\"savebtn\" class=\"act\">" + Lang.T("h_save") + "</button></div>");
        return sb.ToString();
    }

    public sealed record RowEditField(string Col, string Type, string? Value, bool IsNull, bool IsBlob, bool Locked);

    /// <summary>Structural columns are never editable:
    /// Book/Chapter/Verse in the Bible table, and id everywhere except the
    /// journal table (book/journal modules use id as the entry identifier
    /// users may want to fix). relativeorder is editable: it only controls
    /// display order (ORDER BY relativeorder, rowid) and duplicates are
    /// tolerated. rowid is not a real column so it stays uneditable.</summary>
    private static bool IsLockedCol(string? table, string col)
    {
        if (col.Equals("rowid", StringComparison.OrdinalIgnoreCase) ||
            col.Equals("_rowid_", StringComparison.OrdinalIgnoreCase) ||
            col.Equals("oid", StringComparison.OrdinalIgnoreCase))
            return true;
        if (col.Equals("id", StringComparison.OrdinalIgnoreCase) &&
            !(table != null && table.Equals("journal", StringComparison.OrdinalIgnoreCase)))
            return true;
        return table != null && table.Equals("Bible", StringComparison.OrdinalIgnoreCase) &&
            (col.Equals("Book", StringComparison.OrdinalIgnoreCase) ||
             col.Equals("Chapter", StringComparison.OrdinalIgnoreCase) ||
             col.Equals("Verse", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Raw column values of one row for the inline table editor.</summary>
    public List<RowEditField> RowEditData(string table, long rowId)
    {
        var list = new List<RowEditField>();
        var colTypes = ColumnsOf(table)
            .ToDictionary(c => c.Name, c => c.Type, StringComparer.OrdinalIgnoreCase);
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = $"SELECT * FROM {QuoteIdent(table)} WHERE rowid=@id LIMIT 1";
        cmd.Parameters.AddWithValue("@id", rowId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return list;
        for (int i = 0; i < r.FieldCount; i++)
        {
            var name = r.GetName(i);
            colTypes.TryGetValue(name, out var type);
            type ??= "";
            var isBlob = type.Contains("BLOB", StringComparison.OrdinalIgnoreCase)
                      || (!r.IsDBNull(i) && r.GetValue(i) is byte[]);
            string? val = null;
            if (!r.IsDBNull(i) && !isBlob)
            {
                var v = r.GetValue(i);
                val = v is byte[] b ? Encoding.UTF8.GetString(b) : v?.ToString();
            }
            list.Add(new RowEditField(name, type, val, r.IsDBNull(i), isBlob,
                IsLockedCol(table, name)));
        }
        return list;
    }

    /// <summary>One column assignment for row insert/update.
    /// IsBlob=true means Value is base64-encoded binary.</summary>
    public sealed record RowFieldUpdate(string? Value, bool IsNull, bool IsBlob);

    /// <summary>Updates columns of one row by rowid. set.Value=null+IsNull=false
    /// stores an empty string; IsNull=true stores NULL. Returns null on success
    /// or an error message.</summary>
    public string? UpdateRow(string table, long rowId,
        IReadOnlyDictionary<string, RowFieldUpdate> sets)
    {
        try
        {
            var colTypes = ColumnsOf(table)
                .ToDictionary(c => c.Name, c => c.Type, StringComparer.OrdinalIgnoreCase);
            var parts = new List<string>();
            var pnames = new List<string>();
            int i = 0;
            using var wconn = new SqliteConnection($"Data Source=\"{_path}\"");
            wconn.Open();
            using var cmd = wconn.CreateCommand();
            foreach (var kv in sets)
            {
                if (!colTypes.TryGetValue(kv.Key, out var ctype)) continue;
                var isBlobCol = ctype.Contains("BLOB", StringComparison.OrdinalIgnoreCase);
                if (isBlobCol && !kv.Value.IsBlob) continue;   // blobs only via file upload
                if (!isBlobCol && kv.Value.IsBlob) continue;   // blob data into text col? skip
                if (IsLockedCol(table, kv.Key)) continue;
                var pname = "@p" + (i++);
                parts.Add($"{QuoteIdent(kv.Key)}={pname}");
                pnames.Add(pname);
                var prm = cmd.Parameters.Add(pname,
                    isBlobCol || kv.Value.IsBlob ? SqliteType.Blob : SqliteType.Text);
                if (kv.Value.IsNull) { prm.Value = DBNull.Value; continue; }
                if (kv.Value.IsBlob)
                {
                    try { prm.Value = Convert.FromBase64String(kv.Value.Value ?? ""); }
                    catch { prm.Value = DBNull.Value; }
                    continue;
                }
                var raw = kv.Value.Value ?? "";
                var t = ctype.ToUpperInvariant();
                if (t.Contains("INT"))
                {
                    if (long.TryParse(raw, out var lv)) prm.Value = lv;
                    else prm.Value = raw;
                }
                else if (t.Contains("REAL") || t.Contains("FLOA") || t.Contains("DOUB"))
                {
                    if (double.TryParse(raw, System.Globalization.NumberStyles.Any,
                            System.Globalization.CultureInfo.InvariantCulture, out var dv))
                        prm.Value = dv;
                    else if (double.TryParse(raw, out var dv2)) prm.Value = dv2;
                    else prm.Value = raw;
                }
                else prm.Value = raw;
            }
            if (parts.Count == 0) return Lang.T("s_noChangedCols");
            cmd.CommandText = $"UPDATE {QuoteIdent(table)} SET {string.Join(", ", parts)} WHERE rowid=@rid";
            cmd.Parameters.AddWithValue("@rid", rowId);
            var n = cmd.ExecuteNonQuery();
            if (n == 0) return Lang.T("s_rowNotFoundId");

            // Keep journal FTS index in sync after journal writes.
            if (table.Equals("journal", StringComparison.OrdinalIgnoreCase))
                RebuildJournalFts(wconn);
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Rebuilds the journalFTS search index after journal writes.</summary>
    private static void RebuildJournalFts(SqliteConnection wconn, SqliteTransaction? tx = null)
    {
        using var chk = wconn.CreateCommand();
        chk.Transaction = tx;
        chk.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='journalFTS' LIMIT 1";
        if (chk.ExecuteScalar() == null) return;
        using var fts = wconn.CreateCommand();
        fts.Transaction = tx;
        fts.CommandText = "DELETE FROM journalFTS; " +
            "INSERT INTO journalFTS(rowid,title,content,tags) " +
            "SELECT rowid,title,content,tags FROM journal";
        fts.ExecuteNonQuery();
    }

    /// <summary>Inserts a new row. Same field rules as UpdateRow.
    /// afterRowId &gt; 0 inserts right after that row (tables with a
    /// relativeorder column); otherwise journal rows are appended at the
    /// end of the list.</summary>
    public string? InsertRow(string table, IReadOnlyDictionary<string, RowFieldUpdate> fields,
        long afterRowId = 0)
    {
        try
        {
            var colTypes = ColumnsOf(table)
                .ToDictionary(c => c.Name, c => c.Type, StringComparer.OrdinalIgnoreCase);
            var cols = new List<string>();
            var vals = new List<string>();
            var isJournal = table.Equals("journal", StringComparison.OrdinalIgnoreCase);
            var hasRel = colTypes.ContainsKey("relativeorder");
            using var wconn = new SqliteConnection($"Data Source=\"{_path}\"");
            wconn.Open();
            SqliteTransaction? tx = null;
            string? relOverride = null;
            if (hasRel && afterRowId > 0)
            {
                // Positional insert: place the new row directly after the
                // anchor row. When there is no gap in relativeorder, shift
                // the following rows up by one inside a transaction.
                tx = wconn.BeginTransaction();
                long? anchor = null;
                using (var q = wconn.CreateCommand())
                {
                    q.Transaction = tx;
                    q.CommandText = $"SELECT \"relativeorder\" FROM {QuoteIdent(table)} WHERE rowid=@a";
                    q.Parameters.AddWithValue("@a", afterRowId);
                    var o = q.ExecuteScalar();
                    if (o != null && o != DBNull.Value) anchor = Convert.ToInt64(o);
                }
                if (anchor.HasValue)
                {
                    long? next = null;
                    using (var q2 = wconn.CreateCommand())
                    {
                        q2.Transaction = tx;
                        q2.CommandText = $"SELECT MIN(\"relativeorder\") FROM {QuoteIdent(table)} " +
                                         "WHERE \"relativeorder\">@r";
                        q2.Parameters.AddWithValue("@r", anchor.Value);
                        var o2 = q2.ExecuteScalar();
                        if (o2 != null && o2 != DBNull.Value) next = Convert.ToInt64(o2);
                    }
                    if (next == null || next.Value > anchor.Value + 1)
                    {
                        relOverride = (anchor.Value + 1).ToString();
                    }
                    else
                    {
                        using (var sh = wconn.CreateCommand())
                        {
                            sh.Transaction = tx;
                            sh.CommandText = $"UPDATE {QuoteIdent(table)} " +
                                             "SET \"relativeorder\"=\"relativeorder\"+1 " +
                                             "WHERE \"relativeorder\">@r";
                            sh.Parameters.AddWithValue("@r", anchor.Value);
                            sh.ExecuteNonQuery();
                        }
                        relOverride = (anchor.Value + 1).ToString();
                    }
                }
                else { tx.Dispose(); tx = null; }
            }
            if (relOverride == null && isJournal &&
                !fields.Keys.Any(k => k.Equals("relativeorder", StringComparison.OrdinalIgnoreCase)))
            {
                long max = 0;
                using (var mx = wconn.CreateCommand())
                {
                    mx.Transaction = tx;
                    mx.CommandText = "SELECT COALESCE(MAX(\"relativeorder\"),0) FROM journal";
                    max = Convert.ToInt64(mx.ExecuteScalar());
                }
                relOverride = (max + 1).ToString();
            }
            // An explicit relativeorder supplied by the user wins over the
            // auto-assigned positional value.
            if (relOverride != null &&
                !fields.Keys.Any(k => k.Equals("relativeorder",
                    StringComparison.OrdinalIgnoreCase)))
            {
                fields = new Dictionary<string, RowFieldUpdate>(fields, StringComparer.OrdinalIgnoreCase)
                {
                    ["relativeorder"] = new RowFieldUpdate(relOverride, false, false)
                };
            }
            using var cmd = wconn.CreateCommand();
            cmd.Transaction = tx;
            int i = 0;
            foreach (var kv in fields)
            {
                if (!colTypes.TryGetValue(kv.Key, out var ctype)) continue;
                if (IsLockedCol(table, kv.Key) &&
                    !kv.Key.Equals("id", StringComparison.OrdinalIgnoreCase)) continue;
                var pname = "@p" + (i++);
                cols.Add(QuoteIdent(kv.Key));
                vals.Add(pname);
                var isBlobCol = ctype.Contains("BLOB", StringComparison.OrdinalIgnoreCase);
                var prm = cmd.Parameters.Add(pname,
                    isBlobCol || kv.Value.IsBlob ? SqliteType.Blob : SqliteType.Text);
                if (kv.Value.IsNull) { prm.Value = DBNull.Value; continue; }
                if (kv.Value.IsBlob)
                {
                    try { prm.Value = Convert.FromBase64String(kv.Value.Value ?? ""); }
                    catch { prm.Value = DBNull.Value; }
                    continue;
                }
                var raw = kv.Value.Value ?? "";
                var t = ctype.ToUpperInvariant();
                if (t.Contains("INT"))
                {
                    if (long.TryParse(raw, out var lv)) prm.Value = lv;
                    else prm.Value = raw;
                }
                else if (t.Contains("REAL") || t.Contains("FLOA") || t.Contains("DOUB"))
                {
                    if (double.TryParse(raw, System.Globalization.NumberStyles.Any,
                            System.Globalization.CultureInfo.InvariantCulture, out var dv))
                        prm.Value = dv;
                    else if (double.TryParse(raw, out var dv2)) prm.Value = dv2;
                    else prm.Value = raw;
                }
                else prm.Value = raw;
            }
            if (cols.Count == 0) return Lang.T("s_noColsInput");
            cmd.CommandText = $"INSERT INTO {QuoteIdent(table)} ({string.Join(", ", cols)}) " +
                              $"VALUES ({string.Join(", ", vals)})";
            cmd.ExecuteNonQuery();
            if (isJournal) RebuildJournalFts(wconn, tx);
            tx?.Commit();
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Deletes one row by rowid. Allowed for the "data" table, the
    /// "journal" table (book/journal entries) and the "commentary" table.</summary>
    public string? DeleteRow(string table, long rowId)
    {
        var tl = table.ToLowerInvariant();
        if (!(tl == "data" || tl == "journal" || tl == "commentary"))
            return Lang.T("s_onlyDataRows");
        try
        {
            using var wconn = new SqliteConnection($"Data Source=\"{_path}\"");
            wconn.Open();
            using var cmd = wconn.CreateCommand();
            cmd.CommandText = "DELETE FROM " + QuoteIdent(table) + " WHERE rowid=@rid";
            cmd.Parameters.AddWithValue("@rid", rowId);
            var n = cmd.ExecuteNonQuery();
            if (n == 0) return Lang.T("s_rowNotFound");
            if (tl == "journal") RebuildJournalFts(wconn);
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Sorts rows of a word+relativeorder table (dictionaries) by word
    /// and rewrites relativeorder sequentially. Rows keep their own data.
    /// Order: text (가나다/abcd) → pure numbers → H+digits → G+digits.</summary>
    public string? SortRowsByWord(string table)
    {
        try
        {
            var names = ColumnsOf(table).Select(c => c.Name).ToList();
            if (!names.Contains("word", StringComparer.OrdinalIgnoreCase) ||
                !names.Contains("relativeorder", StringComparer.OrdinalIgnoreCase))
                return Lang.T("s_noWordRel");

            var rows = new List<(long Id, string Word)>();
            using (var cmd = _conn.CreateCommand())
            {
                cmd.CommandText = $"SELECT rowid, \"word\" FROM {QuoteIdent(table)}";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    rows.Add((r.GetInt64(0),
                        r.IsDBNull(1) ? "" : r.GetValue(1)?.ToString() ?? ""));
            }
            if (rows.Count == 0) return Lang.T("s_noRowsSort");

            static int Rank(string w)
            {
                var t = w.Trim();
                if (System.Text.RegularExpressions.Regex.IsMatch(t, @"^[Hh]\d+[A-Za-z]?$")) return 3;
                if (System.Text.RegularExpressions.Regex.IsMatch(t, @"^[Gg]\d+[A-Za-z]?$")) return 4;
                if (System.Text.RegularExpressions.Regex.IsMatch(t, @"^\d+$")) return 2;
                return 1;
            }
            static bool TryNum(string w, out long n)
            {
                n = 0;
                var t = w.Trim();
                if (t.Length > 1 && (t[0] == 'H' || t[0] == 'h' || t[0] == 'G' || t[0] == 'g'))
                    t = t.Substring(1);
                var mm = System.Text.RegularExpressions.Regex.Match(t, @"^\d+");
                return mm.Success && long.TryParse(mm.Value, out n);
            }

            rows.Sort((a, b) =>
            {
                var ra = Rank(a.Word); var rb = Rank(b.Word);
                if (ra != rb) return ra.CompareTo(rb);
                if (ra >= 2 && TryNum(a.Word, out var na) && TryNum(b.Word, out var nb) && na != nb)
                    return na.CompareTo(nb);
                return string.Compare(a.Word.Trim(), b.Word.Trim(),
                    StringComparison.OrdinalIgnoreCase);
            });

            using var wconn = new SqliteConnection($"Data Source=\"{_path}\"");
            wconn.Open();
            using var tx = wconn.BeginTransaction();
            using var upd = wconn.CreateCommand();
            upd.CommandText = $"UPDATE {QuoteIdent(table)} SET \"relativeorder\"=@v WHERE rowid=@id";
            var pv = upd.Parameters.Add("@v", SqliteType.Integer);
            var pi = upd.Parameters.Add("@id", SqliteType.Integer);
            for (var i = 0; i < rows.Count; i++)
            {
                pv.Value = i;
                pi.Value = rows[i].Id;
                upd.ExecuteNonQuery();
            }
            tx.Commit();
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    // ---------------- Scripture table sort (Bible / commentary) ----------------

    private static int CmpObj(object? a, object? b)
    {
        var sa = a?.ToString() ?? "";
        var sb = b?.ToString() ?? "";
        if (long.TryParse(sa, out var la) && long.TryParse(sb, out var lb) && la != lb)
            return la.CompareTo(lb);
        if (double.TryParse(sa, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var da) &&
            double.TryParse(sb, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var db) && da != db)
            return da.CompareTo(db);
        return string.Compare(sa, sb, StringComparison.OrdinalIgnoreCase);
    }

    private static bool ValidIdent(string s) =>
        System.Text.RegularExpressions.Regex.IsMatch(s, @"^\w+$");

    private static int CmpKeys(object?[] a, object?[] b)
    {
        for (var i = 0; i < a.Length && i < b.Length; i++)
        {
            var c = CmpObj(a[i], b[i]);
            if (c != 0) return c;
        }
        return 0;
    }

    /// <summary>True when rows are already ordered by the given key columns.</summary>
    public bool IsTableSorted(string table, params string[] keyCols)
    {
        try
        {
            if (!ValidIdent(table) || keyCols.Length == 0 || keyCols.Any(k => !ValidIdent(k)))
                return true;
            var sel = "SELECT rowid, " + string.Join(", ", keyCols.Select(QuoteIdent)) +
                      $" FROM {QuoteIdent(table)} ORDER BY rowid";
            var rows = new List<(long Id, object?[] Keys)>();
            using (var cmd = _conn.CreateCommand())
            {
                cmd.CommandText = sel;
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var keys = new object?[keyCols.Length];
                    for (var i = 0; i < keys.Length; i++)
                        keys[i] = r.IsDBNull(i + 1) ? null : r.GetValue(i + 1);
                    rows.Add((r.GetInt64(0), keys));
                }
            }
            if (rows.Count == 0) return true;
            var sorted = new List<(long Id, object?[] Keys)>(rows);
            sorted.Sort((x, y) =>
            {
                var c = CmpKeys(x.Keys, y.Keys);
                return c != 0 ? c : x.Id.CompareTo(y.Id);
            });
            for (var i = 0; i < rows.Count; i++)
                if (CmpKeys(rows[i].Keys, sorted[i].Keys) != 0)
                    return false;
            return true;
        }
        catch { return true; }
    }

    /// <summary>True when Bible rows are already in Book/Chapter/Verse order.</summary>
    public bool IsBibleSorted() =>
        IsTableSorted("Bible", "Book", "Chapter", "Verse");

    /// <summary>True when commentary rows are already in book/chapter/verse order.</summary>
    public bool IsCommentarySorted() =>
        IsTableSorted("commentary", "book", "chapter", "fromverse", "toverse");

    /// <summary>Physically rebuilds a table ordered by the given key columns,
    /// preserving the original schema and indexes. Returns null or an error.</summary>
    public string? SortTableByKeys(string table, params string[] keyCols)
    {
        try
        {
            if (!ValidIdent(table) || keyCols.Length == 0 || keyCols.Any(k => !ValidIdent(k)))
                return Lang.T("s_unsortable");
            var qt = QuoteIdent(table);
            var tmp = "\"" + table + "__sorted\"";
            string? createSql = null;
            var idxSqls = new List<string>();
            using (var cmd = _conn.CreateCommand())
            {
                cmd.CommandText = "SELECT type, sql FROM sqlite_master " +
                                  "WHERE tbl_name=@t AND sql IS NOT NULL";
                cmd.Parameters.AddWithValue("@t", table);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var ty = r.GetString(0);
                    var sql = r.GetString(1);
                    if (ty == "table") createSql = sql;
                    else if (ty == "index") idxSqls.Add(sql);
                }
            }
            if (createSql == null) return Lang.T("s_tableNotFound", table);
            var newSql = System.Text.RegularExpressions.Regex.Replace(createSql,
                @"CREATE\s+TABLE\s+""?" + System.Text.RegularExpressions.Regex.Escape(table) + @"""?",
                "CREATE TABLE " + tmp,
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            // Read every row; locate the key columns by name (case-insensitive).
            var colNames = new List<string>();
            var rows = new List<object?[]>();
            var keyIdx = new List<int>();
            using (var cmd = _conn.CreateCommand())
            {
                cmd.CommandText = $"SELECT rowid, * FROM {qt}";
                using var r = cmd.ExecuteReader();
                for (var i = 0; i < r.FieldCount; i++)
                {
                    var n = r.GetName(i);
                    if (i > 0) colNames.Add(n);
                }
                while (r.Read())
                {
                    var vals = new object?[colNames.Count];
                    for (var i = 0; i < vals.Length; i++)
                        vals[i] = r.IsDBNull(i + 1) ? null : r.GetValue(i + 1);
                    rows.Add(vals);
                }
            }
            foreach (var k in keyCols)
            {
                var ki = colNames.FindIndex(n => n.Equals(k, StringComparison.OrdinalIgnoreCase));
                if (ki < 0) return Lang.T("s_noSortKey", k);
                keyIdx.Add(ki);
            }

            var order = rows.Select((v, i) => (v, i)).ToList();
            order.Sort((x, y) =>
            {
                for (var k = 0; k < keyIdx.Count; k++)
                {
                    var c = CmpObj(x.v[keyIdx[k]], y.v[keyIdx[k]]);
                    if (c != 0) return c;
                }
                return x.i.CompareTo(y.i);
            });

            // An INTEGER PRIMARY KEY column is the rowid alias: leave it out of
            // the INSERT so it auto-assigns in sorted order.
            var autoPkName = (string?)null;
            {
                var intPkCids = new List<int>();
                using (var pc = _conn.CreateCommand())
                {
                    pc.CommandText = $"PRAGMA table_info({qt})";
                    using var pr = pc.ExecuteReader();
                    while (pr.Read())
                    {
                        var pk = pr.GetInt32(5);
                        var typ = pr.IsDBNull(2) ? "" : pr.GetString(2);
                        if (pk > 0 && typ.Equals("INTEGER", StringComparison.OrdinalIgnoreCase))
                            intPkCids.Add(pr.GetInt32(0));
                    }
                }
                if (intPkCids.Count == 1)
                {
                    using var pc = _conn.CreateCommand();
                    pc.CommandText = $"PRAGMA table_info({qt})";
                    using var pr = pc.ExecuteReader();
                    while (pr.Read())
                        if (pr.GetInt32(0) == intPkCids[0])
                        { autoPkName = pr.GetString(1); break; }
                }
            }
            var autoPkIdx = autoPkName == null ? -1 :
                colNames.FindIndex(n => n.Equals(autoPkName, StringComparison.OrdinalIgnoreCase));
            var insIdx = colNames.Select((_, i) => i).Where(i => i != autoPkIdx).ToList();

            using var wconn = new SqliteConnection($"Data Source=\"{_path}\"");
            wconn.Open();
            using var tx = wconn.BeginTransaction();
            using (var c0 = wconn.CreateCommand())
            {
                c0.Transaction = tx; c0.CommandText = newSql; c0.ExecuteNonQuery();
            }
            var colList = string.Join(", ", insIdx.Select(i => QuoteIdent(colNames[i])));
            var pnames = string.Join(", ", insIdx.Select(i => "@c" + i));
            using (var ins = wconn.CreateCommand())
            {
                ins.Transaction = tx;
                ins.CommandText = $"INSERT INTO {tmp} ({colList}) VALUES ({pnames})";
                var ps = new List<Microsoft.Data.Sqlite.SqliteParameter>();
                foreach (var i in insIdx)
                    ps.Add(ins.Parameters.Add("@c" + i, SqliteType.Text));
                foreach (var (v, _) in order)
                {
                    for (var pi = 0; pi < insIdx.Count; pi++)
                    {
                        var i = insIdx[pi];
                        var val = v[i];
                        if (val == null) ps[pi].Value = DBNull.Value;
                        else if (val is long lv) { ps[pi].SqliteType = SqliteType.Integer; ps[pi].Value = lv; }
                        else if (val is int iv) { ps[pi].SqliteType = SqliteType.Integer; ps[pi].Value = iv; }
                        else if (val is double dv) { ps[pi].SqliteType = SqliteType.Real; ps[pi].Value = dv; }
                        else if (val is byte[] bb) { ps[pi].SqliteType = SqliteType.Blob; ps[pi].Value = bb; }
                        else ps[pi].Value = val.ToString();
                    }
                    ins.ExecuteNonQuery();
                }
            }
            using (var c1 = wconn.CreateCommand())
            {
                c1.Transaction = tx; c1.CommandText = $"DROP TABLE {qt}"; c1.ExecuteNonQuery();
            }
            using (var c2 = wconn.CreateCommand())
            {
                c2.Transaction = tx;
                c2.CommandText = $"ALTER TABLE {tmp} RENAME TO {qt}";
                c2.ExecuteNonQuery();
            }
            foreach (var sql in idxSqls)
            {
                using var c3 = wconn.CreateCommand();
                c3.Transaction = tx; c3.CommandText = sql; c3.ExecuteNonQuery();
            }
            tx.Commit();
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Rebuilds the Bible table in Book/Chapter/Verse order.</summary>
    public string? SortBibleTable() =>
        SortTableByKeys("Bible", "Book", "Chapter", "Verse");

    /// <summary>Rebuilds the commentary table in book/chapter/verse order.</summary>
    public string? SortCommentaryTable() =>
        SortTableByKeys("commentary", "book", "chapter", "fromverse", "toverse");

    // ---------------- Bible word swap (batch) ----------------

    public int LastSwapVerses { get; private set; }
    public int LastSwapReplacements { get; private set; }

    /// <summary>Permanently swaps 여호와↔야훼 (books 1-39, when ot) and
    /// 세례↔침례 (books 40-66, when nt) in every Bible verse.
    /// Returns null or an error.</summary>
    public string? SwapBibleWords(bool ot, bool nt)
    {
        try
        {
            if (!HasTable("Bible")) return Lang.T("s_noBibleTable");
            var updates = new List<(long Id, object NewText)>();
            var totalRepl = 0;
            using (var cmd = _conn.CreateCommand())
            {
                cmd.CommandText = "SELECT rowid, Book, Scripture FROM Bible";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var id = r.IsDBNull(0) ? 0L : Convert.ToInt64(r.GetValue(0));
                    var book = TryInt(r.IsDBNull(1) ? null : r.GetValue(1), out var bv) ? bv : 0;
                    var raw = r.IsDBNull(2) ? null : r.GetValue(2);
                    var isBlob = raw is byte[];
                    var text = raw switch
                    {
                        null => "",
                        byte[] b => Encoding.UTF8.GetString(b),
                        _ => raw.ToString() ?? ""
                    };
                    if (text.Length == 0) continue;
                    var swapped = Html.SwapWordsCore(text, book, ot, nt);
                    if (swapped == text) continue;
                    totalRepl += Html.CountSwapMatches(text, book, ot, nt);
                    updates.Add((id, isBlob ? Encoding.UTF8.GetBytes(swapped) : swapped));
                }
            }
            LastSwapVerses = updates.Count;
            LastSwapReplacements = totalRepl;
            if (updates.Count == 0) return null;
            using var wconn = new SqliteConnection($"Data Source=\"{_path}\"");
            wconn.Open();
            using var tx = wconn.BeginTransaction();
            foreach (var (id, newText) in updates)
            {
                using var up = wconn.CreateCommand();
                up.Transaction = tx;
                up.CommandText = "UPDATE Bible SET Scripture=@s WHERE rowid=@id";
                up.Parameters.AddWithValue("@s", newText);
                up.Parameters.AddWithValue("@id", id);
                up.ExecuteNonQuery();
            }
            tx.Commit();
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    // ---------------- Jesus'-words FR tags ----------------

    public int LastFrVerses { get; private set; }
    public int LastFrSegments { get; private set; }
    public bool LastFrWasAlready { get; private set; }

    // Quoted speech across languages: “…” (KR/EN curly), „…“ (DE),
    // «…» (FR/RU), 「…」 (JA). Single quotes are excluded (apostrophes).
    private static readonly System.Text.RegularExpressions.Regex FrQuoteRegex =
        new("“[^”]*”|„[^“”]*[“”]|«[^»]*»|「[^」]*」",
            System.Text.RegularExpressions.RegexOptions.Compiled);
    // Korean narrative framing: "예수께서 가라사대 … 하시니라" — the words
    // between the speech verb and the closing verb are Jesus' words.
    private static readonly System.Text.RegularExpressions.Regex FrSpeechOpenRegex =
        new(@"(?:주\s*)?예수(?:\s*그리스도)?(?:\s*님)?(?:\s*께서|\s*가|\s*이)?" +
            @"(?:(?!니라|느니라|었다|였다|하였).){0,25}?" +
            @"(?:가라사대|가라사매|가라사며|이르시되|이르시대|이르시매|이르시며|" +
            @"말씀하시대|말씀하시되|말씀하시매|말씀하시고|말씀하시며)",
            System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex FrSpeechCloseRegex =
        new(@"하시니라|이르시니라|말씀하시니라|가라사니라|" +
            @"하시더라|이르시더라|말씀하시더라|" +
            @"하시니|이르시니|말씀하시니|가라사니",
            System.Text.RegularExpressions.RegexOptions.Compiled);
    /// <summary>English narrative cues that terminate a continuing speech.</summary>
    private static readonly System.Text.RegularExpressions.Regex FrEnNarrative =
        new(@"\bit came to pass\b|\bafter that\b|" +
            @"\b(?:the disciples|the Pharisees|the scribes|the chief priests|the multitude|the people|Pilate|Herod|the rulers|the Jews|they|he|she|it)\s+(?:said|saith|saying|answered|asked|cried|called|went|came|saw|heard|took|put|made|did|gave|found|suffered|perceived|understood|feared|believed|knew|followed|sought|commanded|sent|brought|taught|preached|began|ceased|finished|arose|wept|rejoiced|sighed|spake|speaketh|responded|replied)\b|" +
            @"\b(?:went|came|saw|heard|followed|took|put|made|did|gave|found|departed|returned|sat|stood|rose|suffered|perceived|understood|feared|believed|knew|sought|commanded|sent|brought|taught|preached|ceased|finished|arose|wept|sighed)\b",
            System.Text.RegularExpressions.RegexOptions.Compiled |
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    // Older translations (KJV etc.) have no quotation marks — Jesus' name plus
    // a speech verb ("Jesus saith", "Jesus antwortete", "イエスは言われた"…)
    // marks the start; the speech then runs to the end of the verse. Each
    // opener carries a language-specific "narrative stop" guard used to decide
    // whether following verses are still speech (multi-verse discourse).
    private static readonly (System.Text.RegularExpressions.Regex Rx,
        System.Text.RegularExpressions.Regex? Guard)[] FrOpenToEnd =
    {
        (new(@"(?:Iesus|Jesus|Isus|Jhsus|the Lord I?e?sus|Christ)\b[^.]{0,60}?\b(?:saith|said|saying|spake|speaketh|answereth|answered|asked|cried|called|replied|responded|began to say|began to speak|began to teach)\b",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
         FrEnNarrative),
        (new(@"\b(?:he|He)\s+(?:saith|said|saying|answereth|answered|cried|called|replied|spake|speaketh|asked|sayeth)\b|\b(?:saith|said|saying|answereth|answered|cried|called|replied|spake|speaketh)\s+he\b",
            System.Text.RegularExpressions.RegexOptions.Compiled),
         FrEnNarrative),
        (new(@"Verily,?\s+verily,?\s+I\s+say\b|Verily,?\s+I\s+say\s+unto\s+you\b",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
         FrEnNarrative),
        (new(@"\bpray\s+yee?\b\s*[:：]?\s*|\bpray\s+after\s+this\s+maner\b\s*[:：]?\s*",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
         FrEnNarrative),
        (new(@"opened his mouth[^.]{0,60}?\b(?:saying|and said)\b",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
         FrEnNarrative),
        (new(@"イエス(?:は|が)?.{0,12}?(?:答えて言われた|答えられた|言われた|語られた|仰せられた|宣言された)",
            System.Text.RegularExpressions.RegexOptions.Compiled),
         new(@"弟子たち|弟子が|群衆|祭司|パリサイ派|長老|人々|民が|人が",
             System.Text.RegularExpressions.RegexOptions.Compiled)),
        (new(@"Jesus\w*\b[^.]{0,60}\b(?:sprach|spricht|antwortete|antwortet|sagte|sagt|fragte|rief|lehrte|vermahnte|predigte)\b",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
         new(@"\b(?:ging|kam|sah|hörte|folgte|nahm|legte|machte|gab|fand|weinte|starb|begrub|bekam|brachte|rief|antwortete|fragte|es geschah|und es kam|die Jünger|die Menge|die Pharisäer|die Schriftgelehrten|Jesus|sprach|spricht|sagte|anbet|verstanden|redete|wußte|kannte|glaubte|gingen|kamen|sahen|hörten|folgten|nahmen|legten|machten|gaben|fanden|weinten|starben|begruben|bekamen|brachten|riefen|antworteten|fragten|sprachen|sagten|standen|saßen|fielen|wohnten|aßen|tranken|schliefen|wachten|stand|droh|bedroh|verstumm)\b",
             System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase)),
        (new(@"\b(?:er|Er)\s+(?:sprach|sagte|antwortete|rief)\s+zu\s+(?:ihnen|euch|dir|ihm|sie|uns)\b",
            System.Text.RegularExpressions.RegexOptions.Compiled),
         new(@"\b(?:ging|kam|sah|hörte|folgte|nahm|legte|machte|gab|fand|weinte|starb|begrub|bekam|brachte|rief|antwortete|fragte|es geschah|und es kam|die Jünger|die Menge|die Pharisäer|die Schriftgelehrten|Jesus|sprach|spricht|sagte|anbet|verstanden|redete|wußte|kannte|glaubte|gingen|kamen|sahen|hörten|folgten|nahmen|legten|machten|gaben|fanden|weinten|starben|begruben|bekamen|brachten|riefen|antworteten|fragten|sprachen|sagten|standen|saßen|fielen|wohnten|aßen|tranken|schliefen|wachten|stand|droh|bedroh|verstumm)\b",
             System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase)),
        (new(@"\b(?:sprach|sagte|antwortete|rief|fragte)\s+er\s+zu\s+(?:ihnen|euch|dir|ihm|sie|uns)\b",
            System.Text.RegularExpressions.RegexOptions.Compiled),
         new(@"\b(?:ging|kam|sah|hörte|folgte|nahm|legte|machte|gab|fand|weinte|starb|begrub|bekam|brachte|rief|antwortete|fragte|es geschah|und es kam|die Jünger|die Menge|die Pharisäer|die Schriftgelehrten|Jesus|sprach|spricht|sagte|anbet|verstanden|redete|wußte|kannte|glaubte|gingen|kamen|sahen|hörten|folgten|nahmen|legten|machten|gaben|fanden|weinten|starben|begruben|bekamen|brachten|riefen|antworteten|fragten|sprachen|sagten|standen|saßen|fielen|wohnten|aßen|tranken|schliefen|wachten|stand|droh|bedroh|verstumm)\b",
             System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase)),
        (new(@"Mund\s+auf[^.]{0,60}\b(?:sprach|lehrte|sagte|predigte)\b",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
         new(@"\b(?:ging|kam|sah|hörte|folgte|nahm|legte|machte|gab|fand|weinte|starb|begrub|bekam|brachte|rief|antwortete|fragte|es geschah|und es kam|die Jünger|die Menge|die Pharisäer|die Schriftgelehrten|Jesus|sprach|spricht|sagte|anbet|verstanden|redete|wußte|kannte|glaubte|gingen|kamen|sahen|hörten|folgten|nahmen|legten|machten|gaben|fanden|weinten|starben|begruben|bekamen|brachten|riefen|antworteten|fragten|sprachen|sagten|standen|saßen|fielen|wohnten|aßen|tranken|schliefen|wachten|stand|droh|bedroh|verstumm)\b",
             System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase)),
        (new(@"Jésus\w*\b[^.]{0,60}?\b(?:dit|répondit|parla|s'adressa|demanda)\b",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
         new(@"\b(?:s'en alla|s'en vint|il vint|il vit|il entendit|il suivit|il prit|il mit|il fit|il donna|il trouva|il cria|on lui dit|les disciples|la foule|les pharisiens|les scribes)\b",
             System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase)),
        (new(@"Jesús\w*\b[^.]{0,60}?\b(?:dijo|habló|respondió|contestó|preguntó)\b",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
         new(@"\b(?:se fue|fueron|vino|vio|oyó|oyeron|siguió|tomó|puso|hizo|dio|halló|clamó|los discípulos|la multitud|los fariseos|los escribas)\b",
             System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase)),
        (new(@"Gesù\w*\b[^.]{0,60}?\b(?:disse|rispose|parlò|chiese)\b",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
         new(@"\b(?:andò|andaron|venne|videro|vide|udì|seguirono|prese|pose|fece|dette|dissero|trovò|gridò|i discepoli|la folla|i farisei|gli scribi)\b",
             System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase)),
        (new(@"Jesus\w*\b[^.]{0,60}?\b(?:disse|respondeu|falou|perguntou)\b",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
         new(@"\b(?:foi|foram|veio|vieram|viu|viram|ouviu|ouviram|seguiu|tomou|pôs|fez|deu|disse|achou|clamou|os discípulos|a multidão|os fariseus|os escribas)\b",
             System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase)),
        (new(@"Jesus\w*\b[^.]{0,60}?\b(?:sprak|antwoordde|zeide|vraagde)\b",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
         new(@"\b(?:ging|kwam|kwamen|zag|zagen|hoorde|hoorden|volgde|namen|legde|maakte|gaf|vond|riep|riepen|zeiden|de discipelen|de menigte|de farizeeën|de schriftgeleerden)\b",
             System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase)),
        (new(@"Иисус\w*\b[^.]{0,60}?\b(?:сказал|ответил|промолвил|говорит|воскликнул|спросил)\b",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
         new(@"пош[её]л|пошли|приш[её]л|пришли|увидел|увидели|услышал|услышали|последовал|взял|взяли|положил|сделал|сделали|дал|дали|наш[её]л|крикнул|крикнули|ученики|учеников|народ|множество|фарисеи|книжники",
             System.Text.RegularExpressions.RegexOptions.Compiled)),
        (new(@"耶稣.{0,10}?(?:回答说|对他们说|对你们说|对他说|说道|说)",
            System.Text.RegularExpressions.RegexOptions.Compiled),
         new(@"有一天|门徒|众人|百姓|祭司|长老|法利赛人|希律|该亚法|彼拉多|巡抚|使者|天使|人[说看问答进来去对]",
             System.Text.RegularExpressions.RegexOptions.Compiled)),
        (new(@"耶穌.{0,10}?(?:回答說|對他們說|對你們說|對他說|說道|說)",
            System.Text.RegularExpressions.RegexOptions.Compiled),
         new(@"有一天|門徒|眾人|百姓|祭司|長老|法利西人|希律|該亞法|彼拉多|巡撫|使者|天使|人[說看問答進來去對]",
             System.Text.RegularExpressions.RegexOptions.Compiled)),
    };

    /// <summary>Removes &lt;...&gt; tags and returns the clean text plus a map
    /// from each clean char index to its raw index.</summary>
    private static string StripTagsMap(string raw, out int[] map)
    {
        var sb = new StringBuilder(raw.Length);
        var idx = new List<int>(raw.Length);
        var i = 0;
        while (i < raw.Length)
        {
            if (raw[i] == '<')
            {
                var j = raw.IndexOf('>', i + 1);
                if (j < 0) { sb.Append(raw[i]); idx.Add(i); i++; continue; }
                i = j + 1;
                continue;
            }
            sb.Append(raw[i]); idx.Add(i); i++;
        }
        map = idx.ToArray();
        return sb.ToString();
    }

    /// <summary>Finds FR candidate spans (clean-text coords, merged &amp; sorted)
    /// in one verse: “…” quotes and 예수-speech … closing-verb spans.
    /// out continues = speech likely runs into the next verse; out guard =
    /// the language-specific narrative-stop regex for that opener.</summary>
    private static List<(int S, int E)> FrSpans(string clean,
        out bool continues, out System.Text.RegularExpressions.Regex? guard,
        out char openQuote)
    {
        continues = false; guard = null; openQuote = '\0';
        var spans = new List<(int S, int E)>();
        var allQuotes = FrQuoteRegex.Matches(clean);
        foreach (System.Text.RegularExpressions.Match m in allQuotes)
        {
            if (FrQuoteIsNonJesus(clean, m.Index) ||
                FrQuoteOtherSpeaker(clean, m.Index, m.Index + m.Length)) continue;
            spans.Add((m.Index, m.Index + m.Length));
        }
        var pos = 0;
        while (pos < clean.Length)
        {
            var om = FrSpeechOpenRegex.Match(clean, pos);
            if (!om.Success) break;
            var cm = FrSpeechCloseRegex.Match(clean, om.Index + om.Length);
            if (!cm.Success)
            {
                // opener without a closing verb — speech may run to next verse,
                // trimmed at the first Korean narrative cue when present
                if (om.Index + om.Length < clean.Length)
                {
                    var kstart = om.Index + om.Length;
                    var kend = clean.Length; var kOpen = true;
                    var km = FrKoNarrative.Match(clean, kstart);
                    if (km.Success) { kend = km.Index; kOpen = false; }
                    if (kend > kstart)
                    {
                        spans.Add((kstart, kend));
                        if (kOpen) { continues = true; guard = FrKoNarrative; }
                    }
                }
                break;
            }
            spans.Add((om.Index + om.Length, cm.Index));
            pos = cm.Index + cm.Length;
        }
        // Name + speech-verb openers: speech runs to the end of the verse,
        // or to the first narrative cue when one appears mid-verse.
        foreach (var (rx, g) in FrOpenToEnd)
        {
            var m = rx.Match(clean);
            if (!m.Success) continue;
            // a match starting inside a quotation is quoted material, not narration
            var inQuote = false;
            foreach (System.Text.RegularExpressions.Match q in allQuotes)
                if (m.Index >= q.Index && m.Index < q.Index + q.Length) { inQuote = true; break; }
            if (inQuote) continue;
            var tail = clean[(m.Index + m.Length)..];
            if (tail.Trim(' ', '\t', ',', '，', '、', ';', ':', '!', '?', '.', '…', '　').Length == 0)
            {
                // opener ends the verse — the speech continues into the next one
                continues = true; guard = g ?? FrAnyNarrative; break;
            }
            var start = m.Index + m.Length;
            var end = clean.Length;
            var stillOpen = true;
            if (g != null)
            {
                var gm = g.Match(clean, start);
                if (gm.Success)
                {
                    end = gm.Index;
                    // narrative connective right before the guard belongs
                    // outside the speech ("…furchtsam? Und stand auf…")
                    var seg = clean[start..end];
                    var cm = FrTrailingConnective.Match(seg);
                    if (cm.Success) end = start + cm.Index;
                    stillOpen = false;
                }
            }
            // a closed quote inside the span delimits the speech — do not continue
            if (stillOpen && clean[start..end].IndexOfAny(new[] { '”', '」', '»', '’' }) >= 0)
                stillOpen = false;
            if (end > start)
            {
                spans.Add((start, end));
                if (stillOpen) { continues = true; guard = g ?? FrAnyNarrative; }
            }
            break;
        }
        // Unclosed quotation mark — the quote may continue into the next verse.
        if (!continues)
        {
            var uq = FrUnclosedQuoteStart(clean);
            if (uq >= 0 && uq + 1 < clean.Length &&
                !FrQuoteIsNonJesus(clean, uq) && !FrQuoteOtherSpeaker(clean, uq, clean.Length))
            {
                spans.Add((uq, clean.Length));
                continues = true; guard = FrAnyNarrative;
                openQuote = clean[uq];
            }
        }
        if (spans.Count == 0) return spans;
        spans.Sort((a, b) => a.S != b.S ? a.S.CompareTo(b.S) : a.E.CompareTo(b.E));
        var merged = new List<(int S, int E)> { spans[0] };
        for (var i = 1; i < spans.Count; i++)
        {
            var last = merged[^1];
            if (spans[i].S <= last.E)
                merged[^1] = (last.S, Math.Max(last.E, spans[i].E));
            else merged.Add(spans[i]);
        }
        merged.RemoveAll(x => x.E - x.S < 2);
        return merged;
    }

    /// <summary>Korean honorific speech verbs that mark Jesus' own words
    /// (이르시/가라사대/말씀하시…). Plain narrative verbs like 말하였다 are
    /// handled by FrKoAnySay.</summary>
    private static readonly System.Text.RegularExpressions.Regex FrKoJesusSay =
        new(@"이르시|이르셨|가라사|말씀하시|말씀하셨|대답하시|대답하셨|물으시|물으셨|외치시|외치셨|부르시|부르셨|권하시|권하셨|명하시|명하셨|교훈하시|교훈하셨|말하셨",
            System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Korean speech-attribution verbs of any speaker — used to tell
    /// whether a quoted span belongs to someone other than Jesus.</summary>
    private static readonly System.Text.RegularExpressions.Regex FrTrailingConnective =
        new(@"[\s,;:]*\b(?:und|aber|denn|so|da|alsdann|ferner|hierauf|and|but|then|when|while|for|et|mais|pero|mas|e|o|y|そして|而且|并且|而且|그리고|하지만|그러나|및)\s*$",
            System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static readonly System.Text.RegularExpressions.Regex FrKoAnySay =
        new(@"말씀하|말하|말했|말합|말씀|이르시|이르렀|이르되|이르니|대답하|대답했|대답|외치|외쳤|부르짖|불렀|불러|소리쳤|소리치|물었|물으|물었|청했|청하|간청|응답|대꾸|재촉|부르짖었|외침|말을\s?하|한마디",
            System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>예수 as a sentence subject (예수께서/예수가/예수는/예수님이…).
    /// "예수 앞에" (Jesus as object) must NOT count.</summary>
    private static readonly System.Text.RegularExpressions.Regex FrKoJesusSubject =
        new(@"예수(?:님)?(?:\s*께서|\s*가|\s*이|\s*은|\s*는)",
            System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Sentence-boundary chars used to isolate a verb's subject.</summary>
    private static readonly char[] FrSentenceEnd = { '.', '!', '?', '。', '…', '\n', '\r' };

    /// <summary>True when the opening quote at clean[quoteStart] is attributed
    /// to a speaker other than Jesus: the nearest preceding speech verb is a
    /// plain narrative verb and 예수 is not its subject.
    /// Korean-only — returns false for other languages.</summary>
    private static bool FrQuoteIsNonJesus(string clean, int quoteStart)
    {
        var from = Math.Max(0, quoteStart - 120);
        var region = clean[from..quoteStart];
        var lastJ = -1; var lastO = -1;
        foreach (System.Text.RegularExpressions.Match m in FrKoJesusSay.Matches(region))
            if (m.Index > lastJ) lastJ = m.Index;
        foreach (System.Text.RegularExpressions.Match m in FrKoAnySay.Matches(region))
            if (m.Index > lastO) lastO = m.Index;
        if (lastO < 0 || (lastJ >= 0 && lastJ > lastO)) return false;
        var absO = from + lastO;
        return !FrKoHasJesusSubject(clean, absO);
    }

    /// <summary>True when the sentence containing position pos has 예수 as the
    /// subject of the speech verb near pos.</summary>
    private static bool FrKoHasJesusSubject(string clean, int pos)
    {
        var from = Math.Max(0, pos - 60);
        var seg = clean[from..pos];
        var bd = seg.LastIndexOfAny(FrSentenceEnd);
        var subj = bd >= 0 ? seg[(bd + 1)..] : seg;
        return FrKoJesusSubject.IsMatch(subj);
    }

    /// <summary>True when the verse ends with a plain (non-Jesus) speech
    /// attribution — e.g. "…말하였다." — meaning a quote starting the NEXT
    /// verse likely belongs to that other speaker.</summary>
    private static bool FrEndsWithOtherSay(string clean)
    {
        if (clean.Length == 0) return false;
        var tailFrom = Math.Max(0, clean.Length - 80);
        var tail = clean[tailFrom..];
        var lastJ = -1; var lastO = -1;
        foreach (System.Text.RegularExpressions.Match m in FrKoJesusSay.Matches(tail))
            if (m.Index > lastJ) lastJ = m.Index;
        foreach (System.Text.RegularExpressions.Match m in FrKoAnySay.Matches(tail))
            if (m.Index > lastO) lastO = m.Index;
        if (lastO >= 0 && !(lastJ >= 0 && lastJ > lastO) &&
            tailFrom + lastO >= clean.Length - 45 &&
            !FrKoHasJesusSubject(clean, tailFrom + lastO))
            return true;
        // multilingual: last speech verb near the end attributed to another speaker
        var bestPos = -1; FrSpeakerRule? best = null;
        foreach (var r in FrSpeakerRules)
        {
            var p = FrVerbLast(r.Verb, clean, tailFrom, clean.Length);
            if (p > bestPos) { bestPos = p; best = r; }
        }
        if (best == null || bestPos < clean.Length - 45) return false;
        var cls = FrClauseBefore(clean, bestPos, 70, -1, -1);
        return FrSpeakerVerdict(best, cls) == 2;
    }

    // ---- multilingual speaker attribution for quoted speech ----

    private sealed class FrSpeakerRule
    {
        public required System.Text.RegularExpressions.Regex Verb;
        public required System.Text.RegularExpressions.Regex JesusStrong;
        public System.Text.RegularExpressions.Regex? JesusWeak;
        public System.Text.RegularExpressions.Regex? Other;   // null = any non-Jesus clause counts
        public bool JaStyle;   // JA/ZH: subject precedes the quote, verb follows it
    }

    private static int FrVerbLast(System.Text.RegularExpressions.Regex rx, string s, int from, int to)
    {
        var last = -1;
        foreach (System.Text.RegularExpressions.Match m in rx.Matches(s))
        {
            if (m.Index >= from && m.Index + m.Length <= to && m.Index > last) last = m.Index;
        }
        return last;
    }

    private static int FrVerbFirst(System.Text.RegularExpressions.Regex rx, string s, int from, int to)
    {
        foreach (System.Text.RegularExpressions.Match m in rx.Matches(s))
            if (m.Index >= from && m.Index < to) return m.Index;
        return -1;
    }

    /// <summary>Sentence segment before pos (bounded), optionally skipping the
    /// quote range [exS,exE) so quoted words don't count as the subject.</summary>
    private static string FrClauseBefore(string clean, int end, int maxBack, int exS, int exE)
    {
        var from = Math.Max(0, end - maxBack);
        var segStart = from;
        var probe = clean[from..end];
        var bd = probe.LastIndexOfAny(FrSentenceEnd);
        if (bd >= 0) segStart = from + bd + 1;
        var sb = new StringBuilder(end - segStart);
        for (var i = segStart; i < end; i++)
        {
            if (exS >= 0 && i >= exS && i < exE) { i = Math.Min(exE, end) - 1; continue; }
            sb.Append(clean[i]);
        }
        return sb.ToString();
    }

    private static string FrClauseAfter(string clean, int start, int maxFwd = 50)
    {
        var end = Math.Min(clean.Length, start + maxFwd);
        var seg = clean[start..end];
        var bd = seg.IndexOfAny(FrSentenceEnd);
        return bd >= 0 ? seg[..bd] : seg;
    }

    /// <summary>0 unknown, 1 Jesus, 2 other speaker.</summary>
    private static int FrSpeakerVerdict(FrSpeakerRule r, string clause)
    {
        if (r.JesusStrong.IsMatch(clause)) return 1;
        if (r.Other == null ? clause.Trim().Length > 0 : r.Other.IsMatch(clause)) return 2;
        if (r.JesusWeak?.IsMatch(clause) == true) return 1;
        return 0;
    }

    /// <summary>True when the quoted span [qs,qe) is attributed to a speaker
    /// other than Jesus by the nearest speech verb before or after it.</summary>
    private static bool FrQuoteOtherSpeaker(string clean, int qs, int qe)
    {
        var bestDist = int.MaxValue;
        FrSpeakerRule? best = null; var bestAfter = false;
        var bestVStart = 0; var bestVLen = 0;
        var from = Math.Max(0, qs - 140);
        var to = Math.Min(clean.Length, qe + 100);
        foreach (var r in FrSpeakerRules)
        {
            var lb = FrVerbLast(r.Verb, clean, from, qs);
            if (lb >= 0 && qs - lb < bestDist)
            {
                bestDist = qs - lb; best = r; bestAfter = false;
                bestVStart = lb; bestVLen = r.Verb.Match(clean, lb).Length;
            }
            var fa = FrVerbFirst(r.Verb, clean, qe, to);
            if (fa >= 0 && fa - qe < bestDist)
            {
                bestDist = fa - qe; best = r; bestAfter = true;
                bestVStart = fa; bestVLen = r.Verb.Match(clean, fa).Length;
            }
        }
        if (best == null) return false;
        if (best.JaStyle && bestAfter)
        {
            // JA/ZH: subject precedes the quote, the verb follows it
            var wFrom = Math.Max(0, qs - 60);
            var wTo = Math.Min(clean.Length, bestVStart + bestVLen + 25);
            var win = clean[wFrom..wTo];
            if (best.JesusStrong.IsMatch(win)) return false;
            if (best.Other?.IsMatch(win) == true) return true;
            if (best.JesusWeak?.IsMatch(win) == true) return false;
            return false;
        }
        if (!bestAfter)
        {
            var cls = FrClauseBefore(clean, bestVStart, 70, -1, -1);
            return FrSpeakerVerdict(best, cls) == 2;
        }
        // western after-quote attribution: "…", said X  or  "…. X said, "
        var clsB = FrClauseBefore(clean, bestVStart, 70, qs, qe);
        var clsA = FrClauseAfter(clean, bestVStart + bestVLen, 50);
        // only an explicit Jesus name vetoes; weak pronouns (he/him/er/il…)
        // inside the quote or objects must not override an other-speaker hit
        if (best.JesusStrong.IsMatch(clsB) || best.JesusStrong.IsMatch(clsA)) return false;
        return FrSpeakerVerdict(best, clsB) == 2 || FrSpeakerVerdict(best, clsA) == 2;
    }

    private static readonly FrSpeakerRule[] FrSpeakerRules =
    {
        new FrSpeakerRule
        {
            Verb = new(@"\b(?:said|saith|sayeth|says|say|answered|answereth|asked|asketh|cried|called|calleth|spake|speaketh|speaking|saying|replied|reply|responded|respondeth|declared|declare|declaration|exclaimed|exclaiming|shouted|shouting|demanded|demanding|whispered|whispering|uttered|uttering)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            JesusStrong = new(@"\b(?:Jesus|Iesus|Christ)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            JesusWeak = new(@"\b(?:he|him)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            Other = new(@"\b(?:the|a|an|his|her|their|our|your|my|its|this|that|these|those|some|all|many|certain|several|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|twenty|first|second|third|last|other|another|such|same|own|high|chief|great|good|evil|wicked|rich|poor|old|young|little|only|very|just|even|also|they|she|we|you|I|it|them|us|me|Peter|Pilate|Herod|John|Judas|James|Andrew|Philip|Thomas|Matthew|Nathanael|Bartholomew|Simon|Thaddaeus|Matthias|Joseph|Mary|Salome|Elizabeth|Zechariah|Caiaphas|Annas|Barabbas|disciples?|multitude|crowd|mob|pharisees?|scribes?|rulers?|officers?|servants?|centurion|woman|man|men|women|child|children|boy|girl|people|person|someone|anyone|everyone|nobody|somebody|anybody|everybody|angel|messenger|soldiers?|guards?|priest|priests|lawyer|lawyers|jews?|mother|father|son|daughter|brother|sister|master|slave|slaves|maid|maids|official|officials|elder|elders|governor|king|caesar|judge|judges|prophet|prophets|apostle|apostles|friend|friends|neighbor|neighbors|follower|followers|witness|witnesses|Herod|Agrippa|chief priests?|publicans?|tax collectors?|leper|blind|deaf|demon|demons|spirits?|centurion|ruler|rulers|officer|officers|servant|servants|disciple|disciples|multitude|multitudes|crowd|crowds|people|person|persons|woman|women|man|men|child|children|boy|boys|girl|girls|people|person|someone|anyone|everyone|nobody|somebody|anybody|everybody|angel|messenger|messengers|soldier|soldiers|guard|guards|priest|priests|lawyer|lawyers|jew|jews|mother|mothers|father|fathers|son|sons|daughter|daughters|brother|brothers|sister|sisters|master|masters|slave|slaves|maid|maids|official|officials|elder|elders|governor|governors|king|kings|caesar|judge|judges|prophet|prophets|apostle|apostles|friend|friends|neighbor|neighbors|follower|followers|witness|witnesses|they|she|we|you|I|it|them|us|me|her|his|their)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
        },
        new FrSpeakerRule
        {
            Verb = new(@"\b(?:sagte|sagen|spricht|sprach|sprachst|antwortete|antwortet|antworten|fragte|fragt|fragen|rief|rieft|rufen|lehrte|lehren|predigte|predigen|vermahnte|vermahnen|hieß|heißen|bot|bieten|sprachen|sagten|antworteten|fragten|lehrten|predigten|vermahnten|hießen|boten|riefen)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            JesusStrong = new(@"\b(?:Jesus|Iesus|der Herr|Christus|Messias)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            JesusWeak = new(@"\b(?:er|ihn|ihm|es|man)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            Other = new(@"\b(?:die|der|das|den|dem|des|ein|eine|einen|einer|eines|kein|keine|keinen|keiner|keines|viele|alle|beide|sie|es|wir|ihr|du|ich|Sie|Pilatus|Herodes|Petrus|Simon|Johannes|Jakobus|Andreas|Thomas|Nathanael|Jünger|Menge|Volk|Schriftgelehrte|Pharisäer|Sadduzäer|Hohenpriester|Knechte|Magd|Mädchen|Jungfrau|Mutter|Vater|Bruder|Schwester|Kind|Mann|Frau|Leute|Hüter|Wächter|Juden|Heiden|Römer|Grieche|Engel|Stimme|Eltern|Samariter|Zöllner|Blinde|Taube|Stumme|Geredige|Kranke|Richter|König|Hauptmann|Vorsteher|Älteste|Diener|Jünglinge?|Frauen?|Männer?|Kinder?|Menschen|Zeugen|Ankläger|Feinde|Freunde|Nachfolger|Begleiter|Gefährten|Apostel|Schüler|Brüder|Schwestern|Töchter|Söhne|Priester|Leviten|Propheten|Könige|Kaiser|Statthalter|Prokuratoren|Richter|Gerichtsdiener|Tempelwache|Hochpriester|Oberste|Häuptlinge|Fürsten|Königinnen|Kammerdiener|Sklaven|Sklavinnen|Hirten|Weise|Magier|Pharisäer|Sadduzäer|Schriftgelehrte|Älteste|Hohenpriester|Statthalter|König|Kaiser|Richter|Priester|Leviten|Propheten|Könige|Kaiser|Statthalter|Prokuratoren|Richter|Gerichtsdiener|Tempelwache|Tempelpriester|Hohenpriester|Hochpriester|Oberste|Häuptlinge|Fürsten|Königinnen|Kammerdiener|Sklaven|Sklavinnen|Hirten|Weise|Magier)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
        },
        new FrSpeakerRule
        {
            Verb = new(@"\b(?:dit|disent|disa|disais|répondit|répondirent|réponda|répondaient|parla|parlèrent|parlais|demanda|demandèrent|demandaient|s'écria|s'exclama|exclama|exclamèrent|vociféra|interrogea|questionna|appela|appelèrent|interrogea|questionna|invoqua)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            JesusStrong = new(@"\b(?:Jésus|Christ|le Seigneur|le Christ|le Fils|le Verbe)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            JesusWeak = new(@"\b(?:il|lui)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            Other = new(@"\b(?:le|la|les|un|une|des|Pilate|Hérode|Hérodiade|Pierre|Simon|Jean|Judes?|disciples?|foule|peuple|gens|multitude|scribes?|pharisiens?|sadducéens?|serviteurs?|femme|femmes|homme|hommes|enfants?|garçon|fille|soldats?|garde|ange|voix|ils|elles|juifs?|chef|prêtres?|docteurs?|publicains?|aveugles?|boîteux|paralytiques?|lépreux|samaritains?|étranger|roi|gouverneur|tribun|proconsul|mère|père|frère|soeur?|fils|filles?|veuve|ancien|madame|monsieur|messieurs|ami|ennemi|témoin|témoins|suitants?|compagnons?|apôtres?|élèves?|maîtres?|juges?|docteur|officier|huissier|huissiers|gardes?|prisonniers?|captifs?|coupables?|impies?|pécheurs?|justes?|pauvres?|riches?|malades?|infirme|paralysé|épileptique|démoniaque|possédé|épousée|époux|mari|femme|veuve|orphelin|étranger|grec|romain|samaritain|publicain|pécheur|gentil|juif|juive|salomé|josué|éthbaal|jézabel|naboth|achab|jéroboam|roboam|abias|asa|josaphat|joram|achazia|athalie|joas|amaria|ozias|jotham|achaz|ezéchias|manasse|amon|josias|joakim|joakin|sédécias|zérubbabel|esdras|néhémie|mardochée|esther|daniel|anne|joseph|Marie|salomé|élisabeth|zacharie|josué|josué|éthbaal|jézabel|naboth|achab|jéroboam|roboam|abias|asa|josaphat|joram|achazia|athalie|joas|amaria|ozias|jotham|achaz|ezéchias|manasse|amon|josias|joakim|joakin|sédécias|zérubbabel|esdras|néhémie|mardochée|esther|daniel)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
        },
        new FrSpeakerRule
        {
            Verb = new(@"\b(?:dijo|dijeron|decía|decían|habló|hablaron|respondió|respondieron|contestó|contestaron|preguntó|preguntaron|clamó|clamaron|exclamó|exclamaron|gritó|gritaron|llamó|llamaron|mandó|mandaron|ordenó|ordenaron|diciendo|hablando|respondiendo|preguntando|proclama|proclamó)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            JesusStrong = new(@"\b(?:Jesús|Cristo|el Señor|el Hijo|el Verbo|el Mesías)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            JesusWeak = new(@"\b(?:él|el|la|le|les|se)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            Other = new(@"\b(?:el|la|los|las|un|una|unos|unas|Pilato|Herodes|Pedro|Juan|Judas|Santiago|Jacobo|Andrés|Felipe|Tomás|Mateo|Bartolomé|Simón|Natanael|Tadeo|Matías|José|María|Salomé|Elisabet|Zacarías|discípulos?|multitud|gente|pueblo|escribas?|fariseos?|saducceos?|oficiales?|siervos?|criados?|mujer|mujeres|hombre|hombres|niños?|hijos?|hijas?|soldados?|guarda|guardias|ángel|voz|ellos|ellas|ustedes|jefes?|sacerdotes?|doctores?|publicanos?|ciegos?|cojos?|paralíticos?|leprosos?|samaritanos?|extranjero|rey|reyes|gobernador|procurador|consejero|madre|padre|hermano|hermana|hija|hijo|doncella|doncellas|siervo|sierva|viuda|anciano|ancianos|mayordomo|pastor|mercader|capataz|judío|judíos|griego|griegos|romano|romanos|egipcio|idumeo|moabita|amonita|cananeo|hebreo|israelita|levita|fariseo|saduceo|herodiano|zelote|sicario|publicano|gentil|gentiles|prosélito|prosélitos|hijo|hijos|descendiente|descendientes|pariente|parientes|familia|familiares|prójimo|prójimos|vecino|vecinos|conocido|conocidos|amigo|amigos|enemigo|enemigos|testigo|testigos|seguidor|seguidores|discípulo|discípulos|apóstol|apóstoles|cabeza|cabezas|primera|primeros|segundo|segundos|último|últimos|cierto|ciertos|cierta|ciertas|algún|alguna|alguno|algunos|algunas|ningún|ninguna|ninguno|ningunos|ningunas|muchos|muchas|mucho|mucha|pocos|pocas|poco|poca|todo|toda|todos|todas|otro|otra|otros|otras|mismo|misma|mismos|mismas|tal|tales|dicho|dicha|dichos|dichas|cuyo|cuya|cuyos|cuyas|tal|tales|cual|cuales|cuál|cuáles|quien|quienes|quién|quiénes|donde|dónde|adonde|adónde|cuando|cuándo|como|cómo|cuanto|cuánta|cuántos|cuántas|cuánto|cuánta|cuántos|cuántas)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
        },
        new FrSpeakerRule
        {
            Verb = new(@"\b(?:disse|dissero|diceva|dicevano|parlò|parlarono|rispose|risposero|rispondeva|contestò|chiese|chiesero|chiedeva|esclamò|esclamarono|gridò|gridarono|chiamò|chiamarono|mandò|mandarono|ordinò|ordinarono|dichiara|disse|invo)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            JesusStrong = new(@"\b(?:Gesù|Cristo|il Signore|il Figlio|il Verbo|il Messia)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            JesusWeak = new(@"\b(?:egli|lui|le|gli|si)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            Other = new(@"\b(?:il|lo|la|i|gli|le|un|una|uno|dei|delle|Pilato|Erode|Erodiade|Pietro|Simon|Giovanni|Giuda|Giacomo|Andrea|Filippo|Tommaso|Matteo|Bartolomeo|Nataniele|Taddeo|Matteo|Giuseppe|Maria|Salomè|Elisabetta|Zaccaria|discepoli|folla|popolo|gente|scribi|farisei|sadducei|officiali|servi|serva|schiavi|schiave|donna|donne|uomo|uomini|bambini|figli|figlie|soldati|guardia|guardie|angelo|voce|essi|esse|loro|capi|sacerdoti|dottori|maestri|publicani|ciechi|zoppi|paralitici|lebbrosi|samaritani|straniero|re|governatore|procuratore|consigliere|madre|padre|fratello|sorella|figlia|figlio|fanciulla|vedova|anziano|anziani|maggiordomo|pastore|mercante|capo|giudeo|giudei|greco|romano|egiziano|idumeo|moabita|ammonita|cananeo|ebreo|israelita|levita|fariseo|sadduceo|erodiano|zelota|sicario|publicano|gentile|gentili|proselito|proseliti|discendente|discendenti|parente|parenti|famiglia|familiari|prossimo|prossimi|vicino|vicini|conoscente|conoscenti|amico|amici|nemico|nemici|testimone|testimoni|seguace|seguaci|discepolo|discepoli|apostolo|apostoli|chierico|cittadino|popolano|plebeo|patrizio|schiavo|schiava|liberto|liberta|cliente|vassallo|servo|serva|custode|custodi|portinaio|portinaia|economo|fattore|fattori|pastore|guidatore|guidatori|cavaliere|cavalieri|combattente|combattenti|soldato|soldati|guardiano|guardiani|prigioniero|prigionieri|colpevole|colpevoli|empio|empia|empie|peccatore|peccatori|giusto|giusti|giusta|giuste|povero|poveri|poverella|ricco|ricchi|malato|malati|malata|malate|infermo|inferma|infermi|inferme|paralizzato|paralizzata|epilettico|epilettica|demoniaco|demoniaca|possieduto|possieduta|sposata|sposato|sposa|sposo|vedova|orfano|orfana|straniero|straniera|greco|greca|romano|romana|egiziano|egiziana|idumeo|idumea|moabita|ammonita|cananeo|cananea|ebreo|ebrea|israelita|levita|fariseo|farisea|sadduceo|sadducea|erodiano|erodiana|zelota|zelota|sicario|sicaria|publicano|publicana|gentile|gentile|proselito|proselita|discendente|parente|familiari|prossimo|prossimi|vicino|conoscente|amico|amici|nemico|nemici|testimone|seguace|discepolo|apostolo|chierico|cittadino|popolano|plebeo|patrizio|schiavo|schiava|liberto|cliente|vassallo|custode|portinaio|economo|fattore|pastore|guidatore|cavaliere|combattente|soldato|guardiano|prigioniero|colpevole|empio|peccatore|giusto|povero|ricco|malato|infermo|paralizzato|epilettico|demoniaco|possieduto|sposato|sposa|sposo|vedova|orfano|straniero|greco|romano|egiziano|idumeo|moabita|ammonita|cananeo|ebreo|israelita|levita|fariseo|sadduceo|erodiano|zelota|sicario|publicano|gentile|proselito|discendente|parente|familiari|prossimo|vicino|conoscente|amico|nemico|testimone|seguace|discepolo|apostolo|cittadino|popolano|plebeo|patrizio|schiavo|schiava|liberto|cliente|vassallo|custode|portinaio|economo|fattore|pastore|guidatore|cavaliere|combattente|soldato|guardiano|prigioniero|colpevole|empio|peccatore|giusto|povero|ricco|malato|infermo|paralizzato|epilettico|demoniaco|possieduto|sposato|sposa|sposo|vedova|orfano|straniero)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
        },
        new FrSpeakerRule
        {
            Verb = new(@"\b(?:disse|disseram|falou|falaram|respondeu|responderam|perguntou|perguntaram|exclamou|clamou|gritou|chamou|mandou|ordenou|proclamou|bradou|bradaram|falava|falavam|respondia|respondiam|dizia|diziam|falava|falavam)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            JesusStrong = new(@"\b(?:Jesus|Cristo|o Senhor|o Filho|o Verbo|o Messias)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            JesusWeak = new(@"\b(?:ele|o|a|lhe|lhes|se)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            Other = new(@"\b(?:o|a|os|as|um|uma|uns|umas|Pilatos|Herodes|Pedro|João|Judas|Tiago|André|Felipe|Tomé|Mateus|Bartolomeu|Simão|Natanael|Tadeu|Matias|José|Maria|Salomé|Isabel|Zacarias|discípulos?|multidão|escribas?|fariseus?|saducceus?|oficiais?|servos?|serva|mulher|mulheres|homem|homens|crianças?|filhos?|filhas?|soldados?|guarda|guardas|anjo|voz|eles|elas|vocês|jefes?|sacerdotes?|doutores?|publicanos?|cegos?|coxos?|paralíticos?|leprosos?|samaritanos?|estrangeiro|rei|reis|governador|procurador|conselheiro|mãe|pai|irmão|irmã|filha|filho|donzela|donzelas|siervo|viúva|ancião|anciãos|mordomo|pastor|mercador|capataz|judeu|judeus|grego|gregos|romano|romanos|egípcio|idumeu|moabita|amonita|cananeu|hebreu|israelita|levita|fariseu|saduceu|herodiano|zelote|sicário|publicano|gentio|gentios|prosélito|prosélitos|descendente|descendentes|parente|parentes|família|familiares|próximo|próximos|vizinho|vizinhos|conhecido|conhecidos|amigo|amigos|inimigo|inimigos|testemunha|testemunhas|seguidor|seguidores|discípulo|discípulos|apóstolo|apóstolos|chefe|cabeça|primeiro|primeiros|segundo|segundos|último|últimos|certo|certos|certa|certas|algum|alguma|alguns|algumas|nenhum|nenhuma|nenhuns|nenhumas|muitos|muitas|muito|muita|poucos|poucas|pouco|pouca|todo|toda|todos|todas|outro|outra|outros|outras|mesmo|mesma|mesmos|mesmas|tal|tais|dito|dita|ditos|ditas|cujo|cuja|cujos|cujas|qual|quais|quem|quem|onde|quando|como|quanto|quanta|quantos|quantas|porquê|por que|porque|pois|porém|contudo|entretanto|outrossim|ademais|além|acima|abaixo|dentro|fora|atrás|diante|perto|longe|cá|lá|aqui|ali|acolá|onde|aonde|donde|donde|donde)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
        },
        new FrSpeakerRule
        {
            Verb = new(@"\b(?:zei|zeide|zegden|zegde|sprak|spreken|sprak|spraken|antwoordde|antwoordden|vraagde|vroegen|riep|riepen|beval|bevalen|leerde|predikte|zeide|zeiden|riep|riepen|voegde|voegden|merkte|merkten| Verkondigde|verkondigden)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            JesusStrong = new(@"\b(?:Jezus|Christus|de Heer|het Lam|de Zoon)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            JesusWeak = new(@"\b(?:Hij|hij|Hem|Zich)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            Other = new(@"\b(?:de|het|een|Pilatus|Herodes|Petrus|Johannes|Judas|Jakobus|Andreas|Filippus|Thomas|Matteüs|Nathanaël|Leerlingen|discipelen|menigte|volk|volken|schriftgeleerden|Farizeeën|Sadduceeën|knechten|dienstmaagd|dame|man|vrouw|kinderen|kind|zoon|dochter|broer|zus|moeder|vader|ouders|soldaten|wachter|wakers?|engel|stem|stemmen|zij|ze|gij|u|lieden|mensen|hoofdman|overste|wettische?|hoogleraars?|publieken?|blinden?|kreupelen?|melaatsen?|samaritaan|vreemdeling|vreemdelingen|koning|koningen|landvoogd|rechter|rechters|priester|priesters|tempel|tempeldienst|bevelhebber|tetrarch|procurator|ambtenaar|ambtenaren|knecht|knechten|dienstmaagd|dienstmaagden|dame|dames|heer|mevrouw|jongen|jongens|meisje|meisjes|volwassene|volwassenen|man|mannen|vrouw|vrouwen|gezin|familie|verwant|verwanten|vriend|vrienden|vijand|vijanden|getuige|getuigen|volgeling|volgelingen|apostel|apostelen|leerling|leerlingen|meester|meesters|leraar|leraren|doctor|doctors|geleerde|geleerden|scholier|scholieren|burger|burgers|plebejer|patriciër|slaaf|slaven|vrijgelatene|vrijgelatenen|client|clients|vasal|vasallen|bewaarder|bewaarders|poortwachter|poortwachters|huishoudster|huishoudsters|econom|economen|factor|facteurs|herder|herders|Jood|Joden|Heiden|Heidenen|Griek|Grieken|Romein|Romeinen|Egypte|Egypen|Idumeeër|Moabiet|Ammoniet|Kanaaniet|Hebreeër|Israëliet|Leviet|Farizeeër|Sadduceeër|Herodiaan|Zealoot|sicariër|publieke?|proseliet|proselieten|afstammeling|afstammelingen|naaste|naasten|buur|buren|kennis|kennis|vriend|vrienden|vijand|vijanden|getuige|getuigen|volgeling|volgelingen|apostel|apostelen|leerling|leerlingen|meester|meesters|leraar|leraren|doctor|doctors|geleerde|geleerden|scholier|scholieren|burger|burgers|plebejer|patriciër|slaaf|slaven|vrijgelatene|vrijgelatenen|client|clients|vasal|vasallen|bewaarder|bewaarders|poortwachter|poortwachters|huishoudster|huishoudsters|econom|economen|factor|facteurs|herder|herders)\b",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase),
        },
        new FrSpeakerRule
        {
            Verb = new(@"(?:сказал|сказала|сказали|ответил|ответила|ответили|промолвил|промолвила|промолвили|говорит|говорят|говорил|говорили|воскликнул|воскликнула|воскликнули|спросил|спросила|спросили|призвал|призвала|призвали|повелел|повелела|повелели|крикнул|крикнула|крикнули|сказав|отвечая|промолвив|говоря|восклицнув|спросив|призвав|повелев|крикнув)",
                System.Text.RegularExpressions.RegexOptions.Compiled),
            JesusStrong = new(@"(?:Иисус|Христос|Господь|Спаситель)",
                System.Text.RegularExpressions.RegexOptions.Compiled),
            JesusWeak = new(@"(?:он|ему|им|него|него)",
                System.Text.RegularExpressions.RegexOptions.Compiled),
            Other = new(@"(?:Пилат|Ирод|Пётр|Петр|Петра|Иоанн|Иоанна|Иуда|Иакова|ученик|ученика|ученики|учеников|ученик[ау]?|учениц[ауы]?|народ|множество|люди|людей|людьми|книжники|книжников|фарисеи|фарисеев|слуги|слуг|служанка|служанки|женщина|женщины|мужчина|мужчины|дети|детей|детями|ребёнок|ребенка|ребята|солдаты|солдат|стража|стражи|стражники|стражников|ангел|ангела|голос|голоса|священники|священников|начальники|начальников|мать|матери|отец|отца|брат|брата|сестра|сестры|дочь|дочери|сын|сына|сыновья|девица|вдова|вдовы|старейшины|старейшин|старейшина|прокажённый|прокажённого|слепой|слепого|хромой|хромого|сборщик|мытарь|самарянины|чужеземец|чужеземца|царь|царя|цари|правитель|правителя|губернатор|губернатора|они|она|мы|вы|я|ты|она|оно|это|тот|та|те|весь|вся|все|сам|сама|этот|эта|эти|тот|та|то|те)",
                System.Text.RegularExpressions.RegexOptions.Compiled),
        },
        new FrSpeakerRule
        {
            Verb = new(@"(?:言われた|言った|答えた|答えられた|問うた|尋ねた|尋ねられた|叫んだ|叫び|宣言された|語られた|告げられた|語った|教えられた|教えた|仰せられた|言い|答え|問う|叫び|宣言し)",
                System.Text.RegularExpressions.RegexOptions.Compiled),
            JesusStrong = new(@"(?:イエス|キリスト)",
                System.Text.RegularExpressions.RegexOptions.Compiled),
            JesusWeak = new(@"(?:主|神)",
                System.Text.RegularExpressions.RegexOptions.Compiled),
            Other = new(@"(?:弟子|群衆|祭司|パリサイ派|パリサイ人|長老|人々|民|民衆|ヘロデ|ヘロデアン|ピラト|ペテロ|ヨハネ|ユダ|子供|女|男|声|天使|モーセ|預言者|カヤパ|バルナバ|サウロ|パウロ|使徒|使者|兵士|門番|召使い|召使いたち|母|父|兄弟|姉妹|娘|息子|妹|兄|妻|夫|家族|親類|隣人|友|知人|律法学者|文士|サドカイ派|ヘロデ派|ゼロテ党|熱心党|大祭司|祭司長|副祭司|レビ人|預言者|王|皇帝|カエサル|役人|役人たち|総督|総督府|巡撫|監査役|判事|裁判官|町の|町人|商人|羊飼い|漁師|取税人|罪人|異邦人|サマリヤ人|ギリシヤ人|ローマ人|エジプト人|モアブ人|アンモン人|カナン人|ヘブライ人|イスラエル人|レビ人|パリサイ人|サドカイ人|ヘロデ派|ゼロテ党|熱心党)",
                System.Text.RegularExpressions.RegexOptions.Compiled),
            JaStyle = true,
        },
        new FrSpeakerRule
        {
            Verb = new(@"(?:说|说道|说话|回答|答道|答说|问|喊|呼|宣告|讲|告诉|道)",
                System.Text.RegularExpressions.RegexOptions.Compiled),
            JesusStrong = new(@"(?:耶稣|耶穌|基督)",
                System.Text.RegularExpressions.RegexOptions.Compiled),
            JesusWeak = new(@"(?:主|神|上帝)",
                System.Text.RegularExpressions.RegexOptions.Compiled),
            Other = new(@"(?:门徒|门徒们|众人|百姓|祭司|祭司长|长老|律法学者|经学家|法利赛人|西门|彼得|约翰|雅各|安得烈|腓力|多马|加略人|拿但业|犹大|巴多禄|伯多禄|扫罗|保罗|兵士|罗马兵|卫兵|妇女|女人|男子|人|孩童|小孩|儿童|天使|使者|父|母|兄|弟|姊|妹|王|君王|凯撒|总督|巡抚|审判|官|仆人|奴仆|管家|商人|牧人|渔夫|税吏|罪人|外邦人|撒玛利亚人|希腊人|罗马人|利未人|先知|弥赛亚|基督|主|神|上帝|圣灵|撒但|魔鬼|该亚法|彼拉多|希律|希律王|大希律|分封王|太监|宦官|内侍|宫女|王后|王子|公主|贵族|官员|长官|官吏|差役|捕快|狱卒|囚犯|罪人|罪犯|恶人|好人|义人|不义)",
                System.Text.RegularExpressions.RegexOptions.Compiled),
            JaStyle = true,
        },
    };

    /// <summary>Korean narrative cues that end a continuing speech.</summary>
    private static readonly System.Text.RegularExpressions.Regex FrKoNarrative =
        new(@"예수께서|예수님|예수는|예수가|예수를|그 때에|그때|이에|또한|그러자|그런데|이때|그 후|한편|무리가|제자(?:들)?(?!아)|서기관|바리새인|장로|백성|사람들이|그들이|그는|그녀는|유대인|군인|빌라도|헤롯|가야바|한나|바르사바|시몬|유다가|베드로가|요한이|이를 본|이것을 본|모든 사람",
            System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Fallback guard matching narrative cues in any supported
    /// language — used for unclosed quotes and openers without a guard.</summary>
    private static readonly System.Text.RegularExpressions.Regex FrAnyNarrative =
        new(string.Join("|", FrOpenToEnd.Where(t => t.Guard != null)
                .Select(t => "(?:" + t.Guard!.ToString() + ")")) +
            "|" + FrKoNarrative.ToString(),
            System.Text.RegularExpressions.RegexOptions.Compiled |
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Index of the first closing-quote char matching the given
    /// opening quote char, or -1.</summary>
    private static int FrQuoteCloseIndex(string clean, char openCh)
    {
        for (var i = 0; i < clean.Length; i++)
        {
            var c = clean[i];
            var isClose = openCh switch
            {
                '“' => c == '”',
                '„' => c is '“' or '”',
                '«' => c == '»',
                '「' => c == '」',
                _ => false
            };
            if (isClose) return i;
        }
        return -1;
    }

    /// <summary>Index of an opening quote char whose matching closer never
    /// appears later in the text, or -1.</summary>
    private static int FrUnclosedQuoteStart(string clean)
    {
        var openIdx = -1; var openCh = '\0';
        for (var i = 0; i < clean.Length; i++)
        {
            var c = clean[i];
            if (openIdx < 0)
            {
                if (c is '“' or '„' or '«' or '「') { openIdx = i; openCh = c; }
            }
            else
            {
                var isClose = openCh switch
                {
                    '“' => c == '”',
                    '„' => c is '“' or '”',
                    '«' => c == '»',
                    '「' => c == '」',
                    _ => false
                };
                if (isClose) { openIdx = -1; openCh = '\0'; }
                else if (c is '“' or '„' or '«' or '「') { openIdx = i; openCh = c; }
            }
        }
        return openIdx;
    }

    /// <summary>Wraps quoted speech (“…” pairs) and Korean Jesus-speech
    /// spans (예수께서 가라사대 … 하시니라) in every NT verse (books 40-66)
    /// with <FR>...</FR> tags. Verses already containing FR tags are skipped.
    /// Returns null or an error.</summary>
    public string? InsertFrTags()
    {
        try
        {
            if (!HasTable("Bible")) return Lang.T("s_noBibleTable");
            var updates = new List<(long Id, object NewText)>();
            var verses = 0; var segments = 0;
            var speechOpen = false;
            var speechQuote = false;
            char speechQuoteOpen = '\0';
            var prevOtherSay = false;
            System.Text.RegularExpressions.Regex? speechGuard = null;
            var contVerses = 0;
            using (var cmd = _conn.CreateCommand())
            {
                cmd.CommandText = "SELECT rowid, Book, Chapter, Verse, Scripture FROM Bible WHERE Book>=40 " +
                                  "ORDER BY Book, Chapter, Verse";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var id = r.IsDBNull(0) ? 0L : Convert.ToInt64(r.GetValue(0));
                    var book = r.IsDBNull(1) ? 0 : Convert.ToInt32(r.GetValue(1));
                    var chapter = r.IsDBNull(2) ? 0 : Convert.ToInt32(r.GetValue(2));
                    var verse = r.IsDBNull(3) ? 0 : Convert.ToInt32(r.GetValue(3));
                    var raw = r.IsDBNull(4) ? null : r.GetValue(4);
                    var isBlob = raw is byte[];
                    var text = raw switch
                    {
                        null => "",
                        byte[] b => Encoding.UTF8.GetString(b),
                        _ => raw.ToString() ?? ""
                    };
                    if (!FrReferenceVerses.Set.Contains(book * 1000000 + chapter * 10000 + verse))
                    {
                        // not a Jesus-words verse per the KJV reference — never
                        // tag it, but a verse ending in a speech opener
                        // ("...saying,") may still open a speech that
                        // continues into the next reference verse
                        if (text.Length == 0 ||
                            text.Contains("<FR", StringComparison.OrdinalIgnoreCase) ||
                            text.Contains("<Fr", StringComparison.OrdinalIgnoreCase))
                        {
                            speechOpen = false; speechQuote = false; prevOtherSay = false;
                            continue;
                        }
                        var nclean = StripTagsMap(text, out _);
                        var nspans = FrSpans(nclean, out var ncont, out var ng, out var noq);
                        if (nspans.Count == 0 && ncont)
                        {
                            speechOpen = true; speechGuard = ng; contVerses = 0;
                            speechQuote = noq != '\0'; speechQuoteOpen = noq;
                        }
                        else { speechOpen = false; speechQuote = false; }
                        prevOtherSay = FrEndsWithOtherSay(nclean);
                        continue;
                    }
                    if (text.Length == 0) { speechOpen = false; speechQuote = false; prevOtherSay = false; continue; }
                    if (text.Contains("<FR", StringComparison.OrdinalIgnoreCase) ||
                        text.Contains("<Fr", StringComparison.OrdinalIgnoreCase))
                    {
                        speechOpen = false; speechQuote = false; prevOtherSay = false; continue;
                    }
                    var clean = StripTagsMap(text, out var map);
                    // a verse that opens with a quote right after another
                    // speaker's attribution ("…말하였다.") is not Jesus' words
                    var tstart = 0;
                    while (tstart < clean.Length &&
                           (clean[tstart] == ' ' || clean[tstart] == '\t' || clean[tstart] == '○' ||
                            clean[tstart] == '・' || clean[tstart] == '·')) tstart++;
                    if (prevOtherSay && tstart < clean.Length &&
                        clean[tstart] is '“' or '„' or '«' or '「' or '"')
                    {
                        prevOtherSay = FrEndsWithOtherSay(clean);
                        speechOpen = false; speechQuote = false;
                        continue;
                    }
                    var spans = FrSpans(clean, out var cont, out var g, out var oq);
                    string? swapped = null; var segCount = 0;
                    if (spans.Count > 0)
                    {
                        var sb = new StringBuilder();
                        var pos = 0;
                        foreach (var (s, e) in spans)
                        {
                            var rs = map[s];
                            var re = map[e - 1] + 1;
                            sb.Append(text, pos, rs - pos);
                            sb.Append("<FR>").Append(text, rs, re - rs).Append("</FR>");
                            pos = re;
                        }
                        sb.Append(text, pos, text.Length - pos);
                        swapped = sb.ToString();
                        segCount = spans.Count;
                        speechOpen = cont; speechGuard = g; contVerses = 0;
                        speechQuote = cont && oq != '\0'; speechQuoteOpen = oq;
                    }
                    else if (cont)
                    {
                        // verse ends right after a speech opener — nothing to
                        // wrap here, but the speech continues into next verses
                        speechOpen = true; speechGuard = g; contVerses = 0;
                        speechQuote = oq != '\0'; speechQuoteOpen = oq;
                    }
                    else if (speechOpen && contVerses < 25)
                    {
                        // a quote attributed to another speaker ends the
                        // continuing speech before this verse
                        var otherQuote = false;
                        if (!speechQuote)
                            foreach (System.Text.RegularExpressions.Match qm in FrQuoteRegex.Matches(clean))
                            { otherQuote = FrQuoteOtherSpeaker(clean, qm.Index, qm.Index + qm.Length); break; }
                        if (otherQuote) { speechOpen = false; speechQuote = false; }
                        // whole verse is a continuation of the previous speech;
                        // a closing quote ends a quote continuation, a Korean
                        // closing verb (하시니라…) ends speech-type continuation
                        else if (speechQuote)
                        {
                            // quote continuation ends only at the matching
                            // closing quote (bounded by the 25-verse cap);
                            // narrative-cue guards are unreliable inside
                            // quoted speech (그들은/사람들이 etc.)
                            var qc = FrQuoteCloseIndex(clean, speechQuoteOpen);
                            if (qc >= 0)
                            {
                                var re = map[qc] + 1;
                                swapped = "<FR>" + text[..re] + "</FR>" + text[re..];
                                speechOpen = false;
                            }
                            else { swapped = "<FR>" + text + "</FR>"; contVerses++; }
                        }
                        else if (speechGuard == null || !speechGuard.IsMatch(clean))
                        {
                            var cm = FrSpeechCloseRegex.Match(clean);
                            if (cm.Success && cm.Index > 0)
                            {
                                var re = map[cm.Index];
                                swapped = "<FR>" + text[..re] + "</FR>" + text[re..];
                                speechOpen = false;
                            }
                            else
                            {
                                swapped = "<FR>" + text + "</FR>";
                                contVerses++;
                            }
                        }
                        else speechOpen = false;
                        segCount = 1;
                    }
                    else { speechOpen = false; speechQuote = false; }
                    prevOtherSay = FrEndsWithOtherSay(clean);
                    if (swapped == null) continue;
                    updates.Add((id, isBlob ? Encoding.UTF8.GetBytes(swapped) : swapped));
                    verses++; segments += segCount;
                }
            }
            LastFrVerses = verses;
            LastFrSegments = segments;
            if (updates.Count == 0) return null;
            using var wconn = new SqliteConnection($"Data Source=\"{_path}\"");
            wconn.Open();
            using var tx = wconn.BeginTransaction();
            foreach (var (id, newText) in updates)
            {
                using var up = wconn.CreateCommand();
                up.Transaction = tx;
                up.CommandText = "UPDATE Bible SET Scripture=@s WHERE rowid=@id";
                up.Parameters.AddWithValue("@s", newText);
                up.Parameters.AddWithValue("@id", id);
                up.ExecuteNonQuery();
            }
            tx.Commit();
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Wraps one Bible row's whole Scripture in <FR>...</FR>.
    /// Returns null on success/already-marked, or an error.</summary>
    public string? WrapVerseFr(long rowId)
    {
        try
        {
            LastFrWasAlready = false;
            string? text = null; var isBlob = false;
            using (var cmd = _conn.CreateCommand())
            {
                cmd.CommandText = "SELECT Scripture FROM Bible WHERE rowid=@id LIMIT 1";
                cmd.Parameters.AddWithValue("@id", rowId);
                var raw = cmd.ExecuteScalar();
                if (raw == null) return Lang.T("s_rowNotFound");
                isBlob = raw is byte[];
                text = raw is byte[] b ? Encoding.UTF8.GetString(b) : raw.ToString() ?? "";
            }
            if (text.Contains("<FR", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("<Fr", StringComparison.OrdinalIgnoreCase))
            {
                LastFrWasAlready = true;
                return null;
            }
            var wrapped = "<FR>" + text + "</FR>";
            using var wconn = new SqliteConnection($"Data Source=\"{_path}\"");
            wconn.Open();
            using var up = wconn.CreateCommand();
            up.CommandText = "UPDATE Bible SET Scripture=@s WHERE rowid=@id";
            up.Parameters.AddWithValue("@s", isBlob ? Encoding.UTF8.GetBytes(wrapped) : wrapped);
            up.Parameters.AddWithValue("@id", rowId);
            up.ExecuteNonQuery();
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    public int LastRefCells { get; private set; }
    public int LastRefLinks { get; private set; }

    /// <summary>
    /// Scans the module's content column and permanently wraps detected
    /// scripture references in &lt;a href='bB.C.V'&gt; links.
    /// Cells already containing links keep them; text inside existing
    /// anchors is never re-linked. Returns null on success.
    /// </summary>
    public string? InsertRefLinks() => RewriteTextCells((t, cb, cc) =>
    {
        var n = RefLinker.InsertRefLinks(t, cb, cc, RefLang);
        return (n, CountHrefLinks(n) - CountHrefLinks(t));
    }, IsLinkInsertColumn, useRowContext: true);

    /// <summary>Column allowed for permanent link insertion, per module type:
    /// Bible→Scripture, book/journal→journal.content, commentary→commentary.data,
    /// dictionary→dictionary.data. Unknown types keep scanning all text columns.</summary>
    private bool IsLinkInsertColumn(string table, string col)
    {
        static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        return ModuleType switch
        {
            "bbl" => Eq(table, "Bible") && Eq(col, "Scripture"),
            "bok" or "jor" => Eq(table, "journal") && Eq(col, "content"),
            "cmt" => Eq(table, "commentary") && Eq(col, "data"),
            "dct" => Eq(table, "dictionary") && Eq(col, "data"),
            _ => true,
        };
    }

    /// <summary>
    /// Removes permanent &lt;a href='b…'&gt; scripture links from every
    /// TEXT-ish column, keeping the inner text. Other links are untouched.
    /// </summary>
    public string? RemoveRefLinks() => RewriteTextCells((t, cb, cc) =>
    {
        var n = RefLinker.RemoveRefLinks(t);
        return (n, CountHrefLinks(t) - CountHrefLinks(n));
    });

    /// <summary>
    /// Corrects permanent scripture links whose href target disagrees with
    /// the reference shown in the link text.
    /// </summary>
    public string? FixRefLinks() => RewriteTextCells((t, cb, cc) =>
        RefLinker.FixRefLinks(t));

    private string? RewriteTextCells(Func<string, int, int, (string Html, int Metric)> transform,
        Func<string, string, bool>? colFilter = null, bool useRowContext = false)
    {
        try
        {
            LastRefCells = 0; LastRefLinks = 0;
            var utf8strict = new UTF8Encoding(false, true);
            var updates = new List<(string Table, string Col, long Id, object Val)>();
            foreach (var table in TableNames())
            {
                // Per-row book/chapter context derived from a "title" column
                // (journal/book modules), so relative references link correctly.
                Dictionary<long, (int Book, int Chapter)>? rowCtx = null;
                if (useRowContext)
                {
                    try
                    {
                        rowCtx = new Dictionary<long, (int, int)>();
                        using var cmd = _conn.CreateCommand();
                        cmd.CommandText = $"SELECT rowid, {QuoteIdent("title")} FROM {QuoteIdent(table)}";
                        using var r = cmd.ExecuteReader();
                        while (r.Read())
                        {
                            if (r.IsDBNull(1)) continue;
                            var v = r.GetValue(1);
                            var ts = v is byte[] bb ? Encoding.UTF8.GetString(bb) : v?.ToString();
                            var (b, c) = RefLinker.ContextFromTitle(ts);
                            if (b > 0) rowCtx[Convert.ToInt64(r.GetValue(0))] = (b, c);
                        }
                    }
                    catch { rowCtx = null; }
                }
                List<ColumnInfo> cols;
                try { cols = ColumnsOf(table); }
                catch { continue; }
                foreach (var col in cols)
                {
                    if (colFilter != null && !colFilter(table, col.Name)) continue;
                    var typ = col.Type ?? "";
                    if (typ.Contains("BLOB", StringComparison.OrdinalIgnoreCase)) continue;
                    var qt = QuoteIdent(table); var qc = QuoteIdent(col.Name);
                    List<(long Id, object? Raw)> rows;
                    try
                    {
                        rows = new List<(long, object?)>();
                        using var cmd = _conn.CreateCommand();
                        cmd.CommandText = $"SELECT rowid, {qc} FROM {qt}";
                        using var r = cmd.ExecuteReader();
                        while (r.Read())
                        {
                            if (r.IsDBNull(1)) continue;
                            rows.Add((Convert.ToInt64(r.GetValue(0)), r.GetValue(1)));
                        }
                    }
                    catch { continue; } // no rowid or unreadable column
                    foreach (var (id, raw) in rows)
                    {
                        string text; var isBlob = false;
                        if (raw is byte[] b)
                        {
                            string dec;
                            try { dec = utf8strict.GetString(b); }
                            catch { continue; } // binary blob, not text
                            if (dec.IndexOf('<') < 0) continue; // not markup/text
                            text = dec; isBlob = true;
                        }
                        else if (raw is string s) text = s;
                        else continue;
                        var (rb, rc) = rowCtx != null && rowCtx.TryGetValue(id, out var rx) ? rx : (0, 0);
                        var (linked, metric) = transform(text, rb, rc);
                        if (linked == text) continue;
                        updates.Add((table, col.Name, id,
                            isBlob ? Encoding.UTF8.GetBytes(linked) : linked));
                        LastRefCells++;
                        LastRefLinks += Math.Max(0, metric);
                    }
                }
            }
            if (updates.Count == 0) return null;
            using var wconn = new SqliteConnection($"Data Source=\"{_path}\"");
            wconn.Open();
            using var tx = wconn.BeginTransaction();
            foreach (var (tb, cl, id, val) in updates)
            {
                using var up = wconn.CreateCommand();
                up.Transaction = tx;
                up.CommandText = $"UPDATE {QuoteIdent(tb)} SET {QuoteIdent(cl)}=@v WHERE rowid=@id";
                up.Parameters.AddWithValue("@v", val);
                up.Parameters.AddWithValue("@id", id);
                up.ExecuteNonQuery();
            }
            tx.Commit();
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    private static int CountHrefLinks(string html)
    {
        var n = 0; var i = 0;
        while ((i = html.IndexOf("href='b", i, StringComparison.OrdinalIgnoreCase)) >= 0)
        { n++; i += 6; }
        return n;
    }

    // ---------------- Commentary ref sync ----------------

    private Dictionary<int, int>? _verseCountCache;
    private int VerseCountFor(int book, int chapter)
    {
        _verseCountCache ??= LoadVerseCounts();
        var key = book * 1000 + chapter;
        if (_verseCountCache.TryGetValue(key, out var v)) return v;
        return VerseCounts.LastVerse(book, chapter);
    }

    /// <summary>Max verse per (book,chapter) from a .bbl.mybible beside this module,
    /// falling back to the embedded canon table.</summary>
    private Dictionary<int, int> LoadVerseCounts()
    {
        var map = new Dictionary<int, int>();
        try
        {
            var dir = Path.GetDirectoryName(_path);
            if (dir == null) return map;
            foreach (var f in Directory.GetFiles(dir, "*.bbl.mybible"))
            {
                try
                {
                    using var c = new SqliteConnection($"Data Source=\"{f}\";Mode=ReadOnly");
                    c.Open();
                    using var cmd = c.CreateCommand();
                    cmd.CommandText = "SELECT Book, Chapter, MAX(Verse) FROM Bible " +
                                      "GROUP BY Book, Chapter";
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                        map[r.GetInt32(0) * 1000 + r.GetInt32(1)] = r.GetInt32(2);
                    if (map.Count > 0) return map;
                }
                catch { /* try next bible module */ }
            }
        }
        catch { }
        return map;
    }

    private string? AutoPkColumnName(string table)
    {
        try
        {
            var intPkCids = new List<int>();
            var names = new List<string>();
            using (var pc = _conn.CreateCommand())
            {
                pc.CommandText = $"PRAGMA table_info({QuoteIdent(table)})";
                using var pr = pc.ExecuteReader();
                while (pr.Read())
                {
                    names.Add(pr.GetString(1));
                    var pk = pr.GetInt32(5);
                    var typ = pr.IsDBNull(2) ? "" : pr.GetString(2);
                    if (pk > 0 && typ.Equals("INTEGER", StringComparison.OrdinalIgnoreCase))
                        intPkCids.Add(pr.GetInt32(0));
                }
            }
            if (intPkCids.Count == 1)
            {
                using var pc = _conn.CreateCommand();
                pc.CommandText = $"PRAGMA table_info({QuoteIdent(table)})";
                using var pr = pc.ExecuteReader();
                while (pr.Read())
                    if (pr.GetInt32(0) == intPkCids[0]) return pr.GetString(1);
            }
        }
        catch { }
        return null;
    }

    /// <summary>
    /// Scans each commentary row's data header (first 4 lines) for a scripture
    /// reference and rewrites book/chapter/fromverse/toverse to match.
    /// References spanning chapters split the row into one row per chapter,
    /// each carrying a copy of the same data.
    /// Returns a stats string, or an error message.
    /// </summary>
    public int LastSyncUpdated, LastSyncSplit, LastSyncSplitParts, LastSyncUnchanged, LastSyncSkipped;

    /// <summary>Returns null on success (stats in LastSync*), or an error message.</summary>
    public string? SyncCommentaryRefs()
    {
        const string table = "commentary";
        try
        {
            var qt = QuoteIdent(table);
            var colNames = new List<string>();
            var rows = new List<(long RowId, object?[] Vals)>();
            int iBook = -1, iChap = -1, iFrom = -1, iTo = -1, iData = -1;
            using (var cmd = _conn.CreateCommand())
            {
                cmd.CommandText = $"SELECT rowid, * FROM {qt}";
                using var r = cmd.ExecuteReader();
                for (var i = 0; i < r.FieldCount; i++)
                {
                    var n = r.GetName(i);
                    if (i == 0) continue;
                    colNames.Add(n);
                    var ln = n.ToLowerInvariant();
                    if (ln is "book" or "b") iBook = colNames.Count - 1;
                    else if (ln is "chapter" or "chap" or "c") iChap = colNames.Count - 1;
                    else if (ln is "fromverse" or "from_verse" or "from") iFrom = colNames.Count - 1;
                    else if (ln is "toverse" or "to_verse" or "to") iTo = colNames.Count - 1;
                    else if (ln is "data" or "content" or "text" or "body") iData = colNames.Count - 1;
                }
                while (r.Read())
                {
                    var vals = new object?[colNames.Count];
                    for (var i = 0; i < vals.Length; i++)
                        vals[i] = r.IsDBNull(i + 1) ? null : r.GetValue(i + 1);
                    rows.Add((r.GetInt64(0), vals));
                }
            }
            if (iBook < 0 || iChap < 0 || iFrom < 0 || iTo < 0 || iData < 0)
                return Lang.T("s_cmtColsMissing");

            var autoPk = AutoPkColumnName(table);
            var autoPkIdx = autoPk == null ? -1 :
                colNames.FindIndex(n => n.Equals(autoPk, StringComparison.OrdinalIgnoreCase));
            var insIdx = colNames.Select((_, i) => i).Where(i => i != autoPkIdx).ToList();

            // Some modules store the same data once per chapter; detect that so
            // duplicated rows map to their own chapter's reference slice instead
            // of being split again.
            var dataCounts = new Dictionary<string, int>();
            foreach (var (_, vals) in rows)
            {
                var key = vals[iData]?.ToString() ?? "";
                dataCounts[key] = dataCounts.TryGetValue(key, out var n) ? n + 1 : 1;
            }

            int updated = 0, splitRows = 0, splitParts = 0, skipped = 0, unchanged = 0;
            var ops = new List<Action<SqliteConnection, SqliteTransaction>>();

            foreach (var (rowId, vals) in rows)
            {
                var dataStr = vals[iData]?.ToString();
                var curBook = ToInt(vals[iBook]);
                var curChap = ToInt(vals[iChap]);
                var refs = RefSync.FindAllInHeader(dataStr, curBook);
                if (refs.Count == 0) { skipped++; continue; }

                var shared = dataCounts[dataStr ?? ""] > 1;
                RefSync.Ref? rf = null;
                int sliceFrom = 0, sliceTo = 0, sliceBook = 0, sliceChap = 0;

                if (shared)
                {
                    // pick the reference whose chapter span contains this row's chapter
                    foreach (var cand in refs)
                    {
                        if (cand.Book2 != 0 && cand.Book2 != cand.Book) continue;
                        var endCh = cand.HasEnd ? cand.ToChapter : cand.Chapter;
                        if (curChap < cand.Chapter || curChap > endCh) continue;
                        var from = curChap == cand.Chapter ? cand.FromVerse : 1;
                        var to = curChap == endCh
                            ? (cand.HasEnd ? cand.ToVerse : cand.FromVerse)
                            : VerseCountFor(cand.Book, curChap);
                        if (to <= 0 || from > to) continue;
                        rf = cand; sliceBook = cand.Book; sliceChap = curChap;
                        sliceFrom = from; sliceTo = to;
                        break;
                    }
                    if (rf == null) { skipped++; continue; }
                }
                else
                {
                    // unique data: prefer a ref covering the current chapter, else first
                    rf = refs.FirstOrDefault(c =>
                        (c.Book2 == 0 || c.Book2 == c.Book) && curChap >= c.Chapter &&
                        curChap <= (c.HasEnd ? c.ToChapter : c.Chapter)) ??
                         refs.FirstOrDefault(c => c.Book2 == 0 || c.Book2 == c.Book);
                    if (rf == null || (rf.Book2 != 0 && rf.Book2 != rf.Book)) { skipped++; continue; }
                    sliceBook = rf.Book;
                }

                // build (chapter, from, to) segments
                var segs = new List<(int Ch, int From, int To)>();
                if (shared || !rf.HasEnd || rf.ToChapter <= rf.Chapter)
                {
                    var to = shared ? sliceTo
                        : rf.HasEnd ? rf.ToVerse : rf.FromVerse;
                    var from = shared ? sliceFrom : rf.FromVerse;
                    var ch = shared ? sliceChap : rf.Chapter;
                    if (to < from) { skipped++; continue; }
                    segs.Add((ch, from, to));
                }
                else
                {
                    var ok = true;
                    for (var c = rf.Chapter; c <= rf.ToChapter; c++)
                    {
                        var from = c == rf.Chapter ? rf.FromVerse : 1;
                        var to = c == rf.ToChapter ? rf.ToVerse : VerseCountFor(rf.Book, c);
                        if (to <= 0 || from > to) { ok = false; break; }
                        segs.Add((c, from, to));
                    }
                    if (!ok) { skipped++; continue; }
                }

                if (segs.Count == 1)
                {
                    var (ch, from, to) = segs[0];
                    if (curBook == rf.Book && ToInt(vals[iChap]) == ch &&
                        ToInt(vals[iFrom]) == from && ToInt(vals[iTo]) == to)
                    { unchanged++; continue; }
                    updated++;
                    var rid = rowId; var b = rf.Book; var c2 = ch; var f = from; var t = to;
                    ops.Add((w, tx) =>
                    {
                        using var u = w.CreateCommand();
                        u.Transaction = tx;
                        u.CommandText = $"UPDATE {qt} SET {QuoteIdent(colNames[iBook])}=@b, " +
                                        $"{QuoteIdent(colNames[iChap])}=@c, " +
                                        $"{QuoteIdent(colNames[iFrom])}=@f, " +
                                        $"{QuoteIdent(colNames[iTo])}=@t WHERE rowid=@r";
                        u.Parameters.AddWithValue("@b", b);
                        u.Parameters.AddWithValue("@c", c2);
                        u.Parameters.AddWithValue("@f", f);
                        u.Parameters.AddWithValue("@t", t);
                        u.Parameters.AddWithValue("@r", rid);
                        u.ExecuteNonQuery();
                    });
                }
                else
                {
                    splitRows++;
                    splitParts += segs.Count;
                    var rid = rowId;
                    var snapshot = vals.ToArray();
                    ops.Add((w, tx) =>
                    {
                        using (var d = w.CreateCommand())
                        {
                            d.Transaction = tx;
                            d.CommandText = $"DELETE FROM {qt} WHERE rowid=@r";
                            d.Parameters.AddWithValue("@r", rid);
                            d.ExecuteNonQuery();
                        }
                        foreach (var (ch, from, to) in segs)
                        {
                            using var ins = w.CreateCommand();
                            ins.Transaction = tx;
                            var colList = string.Join(", ", insIdx.Select(i => QuoteIdent(colNames[i])));
                            var pnames = string.Join(", ", insIdx.Select(i => "@c" + i));
                            ins.CommandText = $"INSERT INTO {qt} ({colList}) VALUES ({pnames})";
                            var ps = new List<Microsoft.Data.Sqlite.SqliteParameter>();
                            foreach (var i in insIdx)
                                ps.Add(ins.Parameters.Add("@c" + i, SqliteType.Text));
                            for (var pi = 0; pi < insIdx.Count; pi++)
                            {
                                var i = insIdx[pi];
                                object? val = snapshot[i];
                                if (i == iBook) val = rf.Book;
                                else if (i == iChap) val = ch;
                                else if (i == iFrom) val = from;
                                else if (i == iTo) val = to;
                                SetParam(ps[pi], val);
                            }
                            ins.ExecuteNonQuery();
                        }
                    });
                }
            }

            if (ops.Count > 0)
            {
                using var wconn = new SqliteConnection($"Data Source=\"{_path}\"");
                wconn.Open();
                using var tx = wconn.BeginTransaction();
                foreach (var op in ops) op(wconn, tx);
                tx.Commit();
            }
            LastSyncUpdated = updated; LastSyncSplit = splitRows;
            LastSyncSplitParts = splitParts; LastSyncUnchanged = unchanged;
            LastSyncSkipped = skipped;
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    private static int ToInt(object? v)
    {
        if (v == null) return 0;
        if (v is long l) return (int)l;
        if (v is int i) return i;
        return int.TryParse(v.ToString(), out var n) ? n : 0;
    }

    private static void SetParam(Microsoft.Data.Sqlite.SqliteParameter p, object? val)
    {
        if (val == null) p.Value = DBNull.Value;
        else if (val is long lv) { p.SqliteType = SqliteType.Integer; p.Value = lv; }
        else if (val is int iv) { p.SqliteType = SqliteType.Integer; p.Value = iv; }
        else if (val is double dv) { p.SqliteType = SqliteType.Real; p.Value = dv; }
        else if (val is byte[] bb) { p.SqliteType = SqliteType.Blob; p.Value = bb; }
        else p.Value = val.ToString();
    }

    /// <summary>Drops the "data" media table entirely.</summary>
    public string? DropDataTable()
    {
        try
        {
            using var wconn = new SqliteConnection($"Data Source=\"{_path}\"");
            wconn.Open();
            using var cmd = wconn.CreateCommand();
            cmd.CommandText = "DROP TABLE IF EXISTS " + QuoteIdent("data");
            cmd.ExecuteNonQuery();
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Creates the standard "data" media table if the module lacks one.
    /// Returns true when a table was created.</summary>
    public bool EnsureDataTable()
    {
        if (HasTable("data")) return false;
        using var wconn = new SqliteConnection($"Data Source=\"{_path}\"");
        wconn.Open();
        using var cmd = wconn.CreateCommand();
        cmd.CommandText = "CREATE TABLE data (" +
            "id TEXT, description TEXT, date TEXT, filename TEXT, " +
            "content BLOB, thumbnail BLOB)";
        cmd.ExecuteNonQuery();
        return true;
    }

    /// <summary>Blank edit form for inserting a new row. afterRowId &gt; 0
    /// marks a positional insert (new entry goes right after that row).</summary>
    public string NewRowHtml(string table, long afterRowId = 0)
    {
        var sb = new StringBuilder();
        sb.Append($"<div data-ctx=\"newrow\" data-table=\"{System.Net.WebUtility.HtmlEncode(table)}\"" +
                  (afterRowId > 0 ? $" data-after=\"{afterRowId}\"" : "") + ">");
        sb.Append($"<h3 style=\"margin:0 0 12px\">{System.Net.WebUtility.HtmlEncode(table)} " +
                  "<span style=\"color:var(--muted);font-weight:normal;font-size:13px\">" + Lang.T("h_newRowTitle") + "</span></h3>");
        foreach (var c in ColumnsOf(table))
        {
            if (IsLockedCol(table, c.Name) &&
                !c.Name.Equals("id", StringComparison.OrdinalIgnoreCase)) continue;
            // INTEGER PRIMARY KEY id columns auto-assign on insert; offering
            // the field would risk a datatype mismatch on blank input.
            if (c.Name.Equals("id", StringComparison.OrdinalIgnoreCase) &&
                c.Type.Contains("INT", StringComparison.OrdinalIgnoreCase)) continue;
            var enc = System.Net.WebUtility.HtmlEncode(c.Name);
            sb.Append("<div class=\"ef\">");
            sb.Append($"<div class=\"efl\">{enc} <span>({System.Net.WebUtility.HtmlEncode(c.Type)})</span></div>");
            if (c.Type.Contains("BLOB", StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(BlobCellHtml(c.Name, 0, ""));
            }
            else
            {
                var isBig = AllowsTableEditor(table, c.Name) &&
                            !table.Equals("bible", StringComparison.OrdinalIgnoreCase);
                var isMid = table.Equals("bible", StringComparison.OrdinalIgnoreCase) &&
                            c.Name.Equals("scripture", StringComparison.OrdinalIgnoreCase);
                sb.Append($"<textarea data-col=\"{enc}\" rows=\"{(isBig ? 32 : isMid ? 16 : 3)}\"" +
                          (isBig ? " class=\"bigc\"" : "") + "></textarea>");
                sb.Append($"<label class=\"efn\"><input type=\"checkbox\" data-col=\"{enc}\"> NULL</label>");
                if (AllowsTableEditor(table, c.Name))
                    sb.Append("<button type=\"button\" class=\"tblbtn ghost\" style=\"font-size:11px;padding:2px 8px;margin-top:4px\">" + Lang.T("h_tableEditBtn") + "</button>");
            }
            sb.Append("</div>");
        }
        sb.Append("<div style=\"display:flex;gap:8px;justify-content:flex-end;margin-top:14px\">" +
                  "<button id=\"cancelbtn\" class=\"ghost\">" + Lang.T("k_cancel") + "</button>" +
                  "<button id=\"savebtn\" class=\"act\">" + Lang.T("h_save") + "</button></div></div>");
        return sb.ToString();
    }

    /// <summary>Form for adding a column (used by the Details table page).</summary>
    public string AddColumnHtml(string table)
    {
        var sb = new StringBuilder();
        sb.Append($"<div data-ctx=\"addcol\" data-table=\"{System.Net.WebUtility.HtmlEncode(table)}\">");
        sb.Append($"<h3 style=\"margin:0 0 12px\">{System.Net.WebUtility.HtmlEncode(table)} " +
                  "<span style=\"color:var(--muted);font-weight:normal;font-size:13px\">" + Lang.T("h_newColTitle") + "</span></h3>");
        sb.Append("<div class=\"ef\">");
        sb.Append($"<div class=\"efl\">{System.Net.WebUtility.HtmlEncode(Lang.T("h_colNameLabel"))}</div>");
        sb.Append("<input id=\"colname\" type=\"text\" style=\"width:100%;padding:6px 8px\" /></div>");
        sb.Append("<div class=\"ef\">");
        sb.Append($"<div class=\"efl\">{System.Net.WebUtility.HtmlEncode(Lang.T("h_sqlTypeLabel"))}</div>");
        sb.Append("<select id=\"coltype\" style=\"padding:6px 8px\">" +
                  "<option>TEXT</option><option>INTEGER</option><option>REAL</option><option>BLOB</option></select></div>");
        sb.Append("<div style=\"display:flex;gap:8px;justify-content:flex-end;margin-top:14px\">" +
                  "<button id=\"cancelbtn\" class=\"ghost\">" + Lang.T("k_cancel") + "</button>" +
                  "<button id=\"savebtn\" class=\"act\">" + Lang.T("h_save") + "</button></div></div>");
        return sb.ToString();
    }

    /// <summary>Adds a column via ALTER TABLE. name must be a plain identifier
    /// not already present; type is whitelisted to common SQLite types.</summary>
    public string? AddColumn(string table, string name, string type)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0 || name.Length > 64 ||
            !System.Text.RegularExpressions.Regex.IsMatch(name, @"^[\p{L}_][\p{L}\p{N}_]*$"))
            return Lang.T("s_colNameInvalid");
        type = (type ?? "").Trim().ToUpperInvariant();
        if (type is not ("TEXT" or "INTEGER" or "REAL" or "BLOB" or "NUMERIC"))
            type = "TEXT";
        try
        {
            if (!HasTable(table)) return Lang.T("s_tableNotFound", table);
            if (ColumnsOf(table).Any(c =>
                    c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                return Lang.T("s_colExists");
            using var wconn = new SqliteConnection($"Data Source=\"{_path}\"");
            wconn.Open();
            using var cmd = wconn.CreateCommand();
            cmd.CommandText = $"ALTER TABLE {QuoteIdent(table)} ADD COLUMN {QuoteIdent(name)} {type}";
            cmd.ExecuteNonQuery();
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Drops a column. Restricted to the single-row Details table —
    /// other tables may carry constraints/triggers/FTS that a rebuild could
    /// break, and SQLite's DROP COLUMN is only safe for simple schemas.</summary>
    public string? DropColumn(string table, string name)
    {
        if (!table.Equals("Details", StringComparison.OrdinalIgnoreCase))
            return Lang.T("s_colDetailsOnly");
        name = (name ?? "").Trim();
        if (name.Length == 0) return Lang.T("s_colNameInvalid");
        try
        {
            if (!ColumnsOf(table).Any(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                return Lang.T("s_colNotFound", name);
            using var wconn = new SqliteConnection($"Data Source=\"{_path}\"");
            wconn.Open();
            using var cmd = wconn.CreateCommand();
            cmd.CommandText = $"ALTER TABLE {QuoteIdent(table)} DROP COLUMN {QuoteIdent(name)}";
            cmd.ExecuteNonQuery();
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Moves a column one position left (dir=-1) or right (dir=+1)
    /// by rebuilding the Details table with reordered columns.</summary>
    public string? MoveColumn(string table, string name, int dir)
    {
        if (!table.Equals("Details", StringComparison.OrdinalIgnoreCase))
            return Lang.T("s_colDetailsOnly");
        name = (name ?? "").Trim();
        if (dir is not (-1 or 1)) return Lang.T("s_colNameInvalid");
        try
        {
            // Read full column defs (cid order = display order).
            var defs = new List<(int Cid, string Name, string Type, bool NotNull, string? Dflt, int Pk)>();
            using (var pc = _conn.CreateCommand())
            {
                pc.CommandText = $"PRAGMA table_info({QuoteIdent(table)})";
                using var pr = pc.ExecuteReader();
                while (pr.Read())
                    defs.Add((pr.GetInt32(0), pr.GetString(1),
                        pr.IsDBNull(2) ? "" : pr.GetString(2) ?? "",
                        pr.GetInt32(3) != 0,
                        pr.IsDBNull(4) ? null : pr.GetString(4),
                        pr.GetInt32(5)));
            }
            var idx = defs.FindIndex(d => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) return Lang.T("s_colNotFound", name);
            var swap = idx + dir;
            if (swap < 0 || swap >= defs.Count) return null; // already at edge
            (defs[idx], defs[swap]) = (defs[swap], defs[idx]);

            static string DefSql((int Cid, string Name, string Type, bool NotNull, string? Dflt, int Pk) d)
            {
                var s = QuoteIdent(d.Name);
                if (d.Type.Length > 0) s += " " + d.Type;
                if (d.Pk > 0) s += " PRIMARY KEY";
                else if (d.NotNull) s += " NOT NULL";
                if (d.Dflt != null) s += " DEFAULT " + d.Dflt;
                return s;
            }
            var qt = QuoteIdent(table);
            var tmp = QuoteIdent(table + "__mv");
            var colList = string.Join(", ", defs.Select(d => QuoteIdent(d.Name)));
            using var wconn = new SqliteConnection($"Data Source=\"{_path}\"");
            wconn.Open();
            using var tx = wconn.BeginTransaction();
            using (var c = wconn.CreateCommand())
            {
                c.Transaction = tx;
                c.CommandText = $"CREATE TABLE {tmp} ({string.Join(", ", defs.Select(DefSql))})";
                c.ExecuteNonQuery();
            }
            using (var c = wconn.CreateCommand())
            {
                c.Transaction = tx;
                c.CommandText = $"INSERT INTO {tmp} ({colList}) SELECT {colList} FROM {qt}";
                c.ExecuteNonQuery();
            }
            using (var c = wconn.CreateCommand())
            {
                c.Transaction = tx;
                c.CommandText = $"DROP TABLE {qt}; ALTER TABLE {tmp} RENAME TO \"{table.Replace("\"", "\"\"")}\"";
                c.ExecuteNonQuery();
            }
            tx.Commit();
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>Shared markup for a BLOB cell editor (file pick / clear).</summary>
    private static string BlobCellHtml(string col, long size, string name)
    {
        var enc = System.Net.WebUtility.HtmlEncode(col);
        return "<div class=\"blobcell\" data-col=\"" + enc + "\">" +
               "<i style=\"color:#888\">" + Lang.T("h_blobTag", size).TrimEnd(']') +
               (name.Length > 0 ? " — " + System.Net.WebUtility.HtmlEncode(name) : "") + "]</i> " +
               "<input type=\"file\" class=\"blobfile\" data-col=\"" + enc + "\" style=\"display:none\">" +
               "<button type=\"button\" class=\"blobpick ghost\" style=\"padding:2px 10px;font-size:12px\">" + Lang.T("h_blobPick") + "</button> " +
               "<button type=\"button\" class=\"blobclear ghost\" style=\"padding:2px 10px;font-size:12px\">" + Lang.T("h_blobClear") + "</button> " +
               "<span class=\"blobname\" style=\"font-size:12px;color:var(--muted)\"></span></div>";
    }

    public void Dispose() => _conn.Dispose();
}
