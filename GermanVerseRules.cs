using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace MySwordViewer;

/// <summary>
/// Ensures German Bible modules carry the HERRN/HERR rules in
/// Details.VerseRules (small-caps style for "HERR"/"HERRN").
/// Missing rules are appended automatically; when the VerseRules field
/// does not exist yet, the column is created and populated.
/// </summary>
public static class GermanVerseRules
{
    // Canonical rules — order matters: the HERRN patterns must be applied
    // before the HERR patterns or "HERRN" would be mangled first.
    private static readonly string[] RequiredPatterns =
    {
        @"([^=""""_])HERRN",
        @"([^=""""_])HERR",
        @"^HERRN",
        @"^HERR",
    };

    private static readonly string[] RequiredLines =
    {
        "([^=\"\"_])HERRN\t$1H<font size=-1>ERRN</font>",
        "([^=\"\"_])HERR\t$1H<font size=-1>ERR</font>",
        "^HERRN\tH<font size=-1>ERRN</font>",
        "^HERR\tH<font size=-1>ERR</font>",
    };

    private static readonly Regex HerrRx = new(@"\bherr", RegexOptions.Compiled |
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static int CanonIndex(string pattern)
    {
        for (var i = 0; i < RequiredPatterns.Length; i++)
            if (RequiredPatterns[i] == pattern) return i;
        return -1;
    }

    /// <summary>The regex part of a rule line (text before the first tab).</summary>
    private static string PatternOf(string line)
    {
        var t = line.IndexOf('\t');
        return (t < 0 ? line : line[..t]).Trim();
    }

    /// <summary>
    /// True for German-language Bibles: Language is de/deu/ger, or — for
    /// modules with a wrong/missing language tag — the text actually
    /// contains the German "HERR"/"HERRN" divine-name markup.
    /// </summary>
    public static bool IsGerman(ModuleReader m)
    {
        if (!m.IsBible) return false;
        var l = m.Language.Trim();
        if (l.StartsWith("de", StringComparison.OrdinalIgnoreCase) ||
            l.Equals("ger", StringComparison.OrdinalIgnoreCase) ||
            l.Equals("german", StringComparison.OrdinalIgnoreCase))
            return true;
        // Fallback: scan sample chapters for German markers — umlauts/ß or
        // the divine name ("HERR", also old-orthography "HErr").
        foreach (var (b, c, _) in new[] { (19, 23, 0), (19, 46, 0), (1, 28, 0) })
            foreach (var (_, raw) in m.BibleChapter(b, c))
                if (raw.Contains('ß') || raw.Contains('ä') ||
                    raw.Contains('ö') || raw.Contains('ü') ||
                    HerrRx.IsMatch(raw))
                    return true;
        return false;
    }

    /// <summary>
    /// Adds any missing HERRN/HERR rules to Details.VerseRules, creating
    /// the column/field when absent. Returns true when the file changed.
    /// </summary>
    public static bool Ensure(ModuleReader m)
    {
        var path = m.FilePath;
        var utf8 = new System.Text.UTF8Encoding(false, true);

        using var con = new SqliteConnection($"Data Source=\"{path}\"");
        con.Open();

        bool HasDetails()
        {
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' " +
                "AND name='Details' LIMIT 1";
            return cmd.ExecuteScalar() != null;
        }
        if (!HasDetails()) return false;

        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = "PRAGMA table_info(Details)";
            using var r = cmd.ExecuteReader();
            while (r.Read()) columns.Add(r.GetString(1));
        }

        var addedColumn = false;
        if (!columns.Contains("VerseRules"))
        {
            using var cmd = con.CreateCommand();
            cmd.CommandText = "ALTER TABLE Details ADD COLUMN VerseRules TEXT";
            cmd.ExecuteNonQuery();
            addedColumn = true;
        }

        string current;
        var hasRow = false;
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = "SELECT VerseRules FROM Details LIMIT 1";
            var val = cmd.ExecuteScalar();
            hasRow = val != null || ScalarRowExists(con);
            current = val == null || val == DBNull.Value ? "" : val.ToString() ?? "";
        }

        var lines = current.Split('\n')
            .Select(l => l.TrimEnd('\r'))
            .Where(l => l.Length > 0)
            .ToList();

        var have = new HashSet<string>(
            lines.Select(PatternOf), StringComparer.Ordinal);
        var missing = new List<int>();
        for (var i = 0; i < RequiredPatterns.Length; i++)
            if (!have.Contains(RequiredPatterns[i])) missing.Add(i);

        if (missing.Count == 0 && !addedColumn) return false;

        // Insert each missing rule before the first existing canonical rule
        // that must come after it, so HERRN stays ahead of HERR.
        foreach (var i in missing.OrderBy(x => x))
        {
            var ins = lines.Count;
            for (var k = 0; k < lines.Count; k++)
            {
                var ci = CanonIndex(PatternOf(lines[k]));
                if (ci > i) { ins = k; break; }
            }
            lines.Insert(ins, RequiredLines[i]);
        }

        var merged = string.Join("\n", lines);
        using (var cmd = con.CreateCommand())
        {
            if (hasRow)
            {
                cmd.CommandText = "UPDATE Details SET VerseRules=@v";
            }
            else
            {
                cmd.CommandText = "INSERT INTO Details(VerseRules) VALUES(@v)";
            }
            cmd.Parameters.AddWithValue("@v", merged);
            cmd.ExecuteNonQuery();
        }

        // Refresh the in-memory copy so this session renders with the rules.
        m.Details["VerseRules"] = merged;
        return true;
    }

    private static bool ScalarRowExists(SqliteConnection con)
    {
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM Details";
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }
}
