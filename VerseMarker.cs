using System.Net;
using System.Text.RegularExpressions;

namespace MySwordViewer;

/// <summary>
/// Detects Bible modules whose verse numbers differ from the standard
/// versification and auto-inserts invisible "&lt;VS B.C.V&gt;" markers by
/// aligning verse text against a reference Bible module in the same folder.
/// </summary>
public static class VerseMarker
{
    private static readonly Regex TagStripRx = new(@"<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex TokenRx = new(@"[\p{L}\p{N}]+", RegexOptions.Compiled);
    // Footnote blocks carry cross-reference text ("Ps 124,2") that would
    // pollute the token set used for verse alignment.
    private static readonly Regex FootRx = new(
        @"<RF\b[\s\S]*?</?[Rr][Ff]>", RegexOptions.Compiled);

    private static string PrefsDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MySwordViewer");
    private static string OffFile => Path.Combine(PrefsDir, "verseprompt.off");

    public static bool IsDismissed(string path)
    {
        try
        {
            if (!File.Exists(OffFile)) return false;
            var full = Path.GetFullPath(path);
            return File.ReadAllLines(OffFile).Any(l =>
                string.Equals(l.Trim(), full, StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    public static void Dismiss(string path)
    {
        try
        {
            Directory.CreateDirectory(PrefsDir);
            File.AppendAllText(OffFile, Path.GetFullPath(path) + Environment.NewLine);
        }
        catch { }
    }

    // Genuine renumbered editions (e.g. German Bibles counting Psalm
    // superscriptions) shift dozens to hundreds of chapters. A handful of
    // differing chapters is just normal versification variance between
    // editions (e.g. Mark 13, Rev 12) and does not warrant prompting.
    private const int MinShiftedChapters = 20;

    public sealed class ScanResult
    {
        public bool HasMarkers;
        public List<(int Book, int Chapter)> Shifted = new();
        public bool Renumbered => Shifted.Count >= MinShiftedChapters;
    }

    public static ScanResult Scan(ModuleReader m)
    {
        return new ScanResult
        {
            HasMarkers = m.HasVerseMarkers(),
            Shifted = m.ShiftedChapters(),
        };
    }

    private static HashSet<string> Tokens(string raw)
    {
        var text = WebUtility.HtmlDecode(
            TagStripRx.Replace(FootRx.Replace(raw, " "), " ")).ToLowerInvariant();
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match t in TokenRx.Matches(text))
            if (t.Value.Length >= 2) set.Add(t.Value);
        return set;
    }

    private sealed class RefVerse
    {
        public int Std;
        public required HashSet<string> Toks;
    }

    /// <summary>Reference chapter verses keyed by their standard verse number.</summary>
    private static List<RefVerse> ChapterRefs(ModuleReader reference, int b, int c)
    {
        var list = new List<RefVerse>();
        foreach (var (v, raw) in reference.BibleChapter(b, c))
        {
            var std = reference.StandardVerseFor(b, c, v);
            if (std <= 0) continue;
            var toks = Tokens(raw);
            if (toks.Count > 0)
                list.Add(new RefVerse { Std = std, Toks = toks });
        }
        return list;
    }

    /// <summary>Best token-overlap score of tt against the reference verses;
    /// returns the matching standard verse via out params.</summary>
    private static double BestScore(HashSet<string> tt, List<RefVerse> refs,
        out int bestStd, out int bestCommon)
    {
        bestStd = 0; bestCommon = 0;
        var best = 0.0;
        foreach (var r in refs)
        {
            var inter = tt.Count(r.Toks.Contains);
            if (inter < 3) continue;
            // Short verses (titles, fragments) score by containment so they
            // can match inside a longer reference verse; longer verses use
            // the overlap coefficient to penalize partial matches.
            var denom = tt.Count < 12 ? tt.Count : Math.Max(tt.Count, r.Toks.Count);
            var s = (double)inter / denom;
            if (s > best) { best = s; bestStd = r.Std; bestCommon = inter; }
        }
        return best;
    }

    private static double ScoreCandidate(ModuleReader target, ModuleReader reference,
        List<(int Book, int Chapter)> shifted)
    {
        var step = Math.Max(1, shifted.Count / 8);
        var sample = shifted.Where((_, i) => i % step == 0).Take(8).ToList();
        double sum = 0; var n = 0;
        foreach (var (b, c) in sample)
        {
            var refs = ChapterRefs(reference, b, c);
            if (refs.Count == 0) continue;
            var tverses = target.BibleChapter(b, c);
            var vstep = Math.Max(1, tverses.Count / 6);
            for (var i = 0; i < tverses.Count && n < 60; i += vstep)
            {
                var tt = Tokens(tverses[i].Text);
                if (tt.Count < 4) continue;
                sum += BestScore(tt, refs, out _, out _);
                n++;
            }
        }
        return n == 0 ? 0 : sum / n;
    }

    /// <summary>
    /// Aligns the target module's shifted chapters against the best-matching
    /// reference Bible in the same folder and writes "&lt;VS&gt;" markers.
    /// Returns the number of verses marked, 0 when nothing matched, -1 on
    /// failure (no usable reference or no confident alignments).
    /// </summary>
    public static int AutoInsert(ModuleReader target, string dir, Action<string>? status)
    {
        var shifted = target.ShiftedChapters();
        if (shifted.Count == 0) return -1;

        status?.Invoke("reference bible scan…");
        var cands = new List<ModuleReader>();
        foreach (var p in Directory.GetFiles(dir, "*.bbl.mybible"))
        {
            if (string.Equals(Path.GetFullPath(p),
                    Path.GetFullPath(target.FilePath),
                    StringComparison.OrdinalIgnoreCase)) continue;
            ModuleReader? mm;
            try { mm = ModuleReader.Open(p); }
            catch { continue; }
            if (mm == null || !mm.IsBible) { mm?.Dispose(); continue; }
            // A usable reference must itself use standard numbering —
            // either unshifted, or carrying verse markers we can read.
            if (mm.ShiftedChapters().Count > 0 && !mm.HasVerseMarkers())
            { mm.Dispose(); continue; }
            cands.Add(mm);
        }
        if (cands.Count == 0) return -1;

        ModuleReader? best = null;
        var bestScore = 0.0;
        foreach (var c in cands)
        {
            var s = ScoreCandidate(target, c, shifted);
            if (s > bestScore) { bestScore = s; best = c; }
        }
        foreach (var c in cands) if (c != best) c.Dispose();
        if (best == null || bestScore < 0.25)
        {
            best?.Dispose();
            return -1;
        }

        var marks = new List<(int Book, int Chapter, int Verse, int Std)>();
        foreach (var (b, c) in shifted)
        {
            status?.Invoke($"{b}.{c} aligning…");
            var refs = ChapterRefs(best, b, c);
            if (refs.Count == 0) continue;
            foreach (var (v, raw) in target.BibleChapter(b, c))
            {
                var tt = Tokens(raw);
                if (tt.Count < 4) continue;
                var s = BestScore(tt, refs, out var std, out var common);
                if (s >= 0.35 && common >= 3)
                    marks.Add((b, c, v, std));
            }
        }
        best.Dispose();
        if (marks.Count == 0) return -1;
        return target.InsertVerseMarkers(marks);
    }
}
