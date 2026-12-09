using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace MySwordViewer;

/// <summary>
/// Converts MySword/theWord-style GBF tags (documented at mysword.info/modules-format)
/// into HTML suitable for WebView2.
/// </summary>
public static class GbfConverter
{
    // Paired block tags: canonical uppercase name -> (open html, close html).
    // Closing tags in modules are written with a lowercase first letter (e.g. <Fi>).
    private static readonly Dictionary<string, (string Open, string Close)> Paired = new()
    {
        ["FI"] = ("<i class=\"fi\">", "</i>"),
        ["FO"] = ("<span class=\"ot\">", "</span>"),
        ["FR"] = ("<span class=\"fr\">", "</span>"),
        ["FU"] = ("<span class=\"fu\">", "</span>"),
        ["TS"] = ("<div class=\"ts\">", "</div>"),
        ["RF"] = ("<span class=\"rf\">", "</span>"),
    };

    private static readonly Regex TagRegex = new(@"<\s*(/?)\s*([A-Za-z]+)(\d*)\s*([^>]*)>", RegexOptions.Compiled);
    // Interlinear blocks first: each <Q>...</q> becomes an inline word unit
    // showing original / transliteration / translation.
    // (Opening <Q> is uppercase, closing <q> lowercase — matched case-sensitively.)
    private static readonly Regex InterlinearRegex = new(@"<Q>[\s\S]*?<q>", RegexOptions.Compiled);
    // Footnotes: <RF q=①>note text<Rf> or <RF>note</Rf> — rendered as a green
    // popup link; the q attribute supplies the marker, otherwise "note"/"?".
    private static readonly Regex FootnoteRegex = new(@"<RF\b[^>]*>[\s\S]*?</?[Rr][Ff]>", RegexOptions.Compiled);
    private static readonly Regex FootnotePartsRegex = new(@"<RF\b([^>]*)>([\s\S]*?)</?[Rr][Ff]>", RegexOptions.Compiled);
    private static readonly Regex QAttrRegex = new(@"\bq\s*=\s*['""]?([^'""\s>]+)", RegexOptions.Compiled);
    // Interlinear part tags per mysword.info/modules-format:
    //   H/G = original-language text, X = transliteration, T or E = translation.
    //   D, wh, wg, wt are markers (ignored / inline content).
    private static readonly Regex InterlinearPartRegex = new(@"<([HhGgXxTtEe])>([\s\S]*?)<\1>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex StripTagsRegex = new(@"<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex BrTagRegex = new(@"<\s*br\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex StrongTailRegex = new(@"(?:\s*<(?:WH|WG)\d*>\s*)+$", RegexOptions.Compiled);
    private static readonly Regex StrongNumRegex = new(@"<(WH|WG)(\d*)>", RegexOptions.Compiled);

    /// <summary>Strong numbers as clickable links, shown as H1234/G1234 (opens local dictionary).</summary>
    private static string StrongLinks(IEnumerable<Match> matches)
    {
        var seen = new HashSet<string>();
        var parts = new List<string>();
        foreach (Match g in matches)
        {
            var token = (g.Groups[1].Value == "WH" ? "H" : "G") + g.Groups[2].Value;
            if (!seen.Add(token)) continue;
            parts.Add($"<a class=\"strong\" data-num=\"{token}\">{token}</a>");
        }
        return string.Join(" ", parts);
    }
    // Some modules (e.g. 日本語新改訳_インターリニア) embed the translation in a
    // <J ...>...</j> tag inside each <Q> interlinear block.
    private static readonly Regex JPartRegex = new(@"<J\b[^>]*>([\s\S]*?)<j>", RegexOptions.Compiled);
    // Japanese gloss fallbacks for words whose <J> is empty in the module data
    // (e.g. 日本語新改訳_インターリニア leaves "behold" untranslated).
    private static readonly Dictionary<string, string> JFallback = new()
    {
        ["H2009"] = "見よ", ["H2005"] = "見よ", ["G2400"] = "見よ",
    };
    // Real HTML tags embedded in module content are passed through untouched.
    private static readonly HashSet<string> HtmlTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "A", "B", "BR", "DIV", "EM", "I", "P", "RP", "RT", "RUBY", "S", "SMALL", "SPAN", "STRONG", "SUB", "SUP", "U",
    };

    /// <summary>Converts GBF-tagged scripture text to HTML.</summary>
    public static string Convert(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        text = ExtractFootnotes(text);

        // Interlinear blocks first: each <Q>...</q> becomes an inline word unit
        // showing original / transliteration / translation.
        var sb = new StringBuilder();
        int pos = 0;
        foreach (Match m in InterlinearRegex.Matches(text))
        {
            AppendText(sb, text[pos..m.Index]);
            sb.Append(ConvertInterlinear(m.Value));
            pos = m.Index + m.Length;
        }
        AppendText(sb, text[pos..]);
        return sb.ToString();
    }

    /// <summary>Rewrites &lt;RF&gt;…&lt;/Rf&gt; footnote blocks into popup links
    /// (&lt;a class="fn" data-note="…"&gt;) inside an HTML fragment — used for
    /// table cells and entry pages that bypass full GBF conversion.</summary>
    public static string FootnotesToLinks(string html) => ExtractFootnotes(html);

    /// <summary>Replaces &lt;RF&gt;…&lt;/Rf&gt; footnote blocks with green popup links.</summary>
    private static string ExtractFootnotes(string text)
    {
        var sb = new StringBuilder();
        int pos = 0;
        foreach (Match m in FootnoteRegex.Matches(text))
        {
            sb.Append(text[pos..m.Index]);
            sb.Append(FootnoteHtml(m.Value));
            pos = m.Index + m.Length;
        }
        sb.Append(text[pos..]);
        return sb.ToString();
    }

    private static string FootnoteHtml(string block)
    {
        var m = FootnotePartsRegex.Match(block);
        if (!m.Success) return string.Empty;
        var attrs = m.Groups[1].Value;
        var note = WebUtility.HtmlDecode(
            StripTagsRegex.Replace(m.Groups[2].Value, " ")).Trim();
        if (note.Length == 0) note = Lang.T("g_noContent");

        var qm = QAttrRegex.Match(attrs);
        var label = qm.Success ? qm.Groups[1].Value
                   : attrs.Trim().Length > 0 ? "?" : "note";
        if (label.Length > 8) label = "?";

        return $"<a class=\"fn\" data-note=\"{WebUtility.HtmlEncode(note)}\">" +
               $"{WebUtility.HtmlEncode(label)}</a>";
    }

    private static void AppendText(StringBuilder sb, string raw)
    {
        int pos = 0;
        foreach (Match m in TagRegex.Matches(raw))
        {
            AppendPlain(sb, raw[pos..m.Index]);
            HandleTag(sb, m.Groups[1].Value == "/", m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value, m.Value);
            pos = m.Index + m.Length;
        }
        AppendPlain(sb, raw[pos..]);
    }

    private static void AppendPlain(StringBuilder sb, string text)
    {
        if (text.Length == 0) return;
        // Decode then re-encode so pre-existing entities don't get double-escaped.
        sb.Append(WebUtility.HtmlEncode(WebUtility.HtmlDecode(text)));
    }

    private static void HandleTag(StringBuilder sb, bool isSlash, string name, string digits, string attrs, string raw)
    {
        string key = name.ToUpperInvariant();
        if (HtmlTags.Contains(key))
        {
            sb.Append(raw); // embedded HTML (e.g. <span class='natural'>)
            return;
        }

        // Closing tags are written TheWord-style with a lowercase letter after
        // the first uppercase one (e.g. <Fi>, <Rf>), or XML-style </Tag>.
        bool closing = isSlash || char.IsLower(name[0]) || (name.Length > 1 && char.IsLower(name[1]));

        if (closing)
        {
            if (Paired.TryGetValue(key, out var p)) sb.Append(p.Close);
            // Unpaired/interlinear closers are simply dropped.
            return;
        }

        switch (key)
        {
            case "CM": // paragraph end marker
                sb.Append("<br>");
                break;
            case "WG":
            case "WH":
            {
                var token = (key == "WH" ? "H" : "G") + digits;
                sb.Append("<sup class=\"strong\">")
                  .Append($"<a class=\"strong\" data-num=\"{WebUtility.HtmlEncode(token)}\">")
                  .Append(WebUtility.HtmlEncode(token)).Append("</a></sup>");
                break;
            }
            case "WT":
                sb.Append("<sup class=\"morph\">").Append(WebUtility.HtmlEncode(digits)).Append("</sup>");
                break;
            case "PI":
            case "PF":
            {
                int n = int.TryParse(digits, out var v) ? Math.Clamp(v, 0, 7) : 0;
                if (n > 0) sb.Append($"<span style=\"display:inline-block;width:{n}em\"></span>");
                break;
            }
            case "CI":
                sb.Append(' ');
                break;
            case "RX":
            {
                // Cross-reference, e.g. <RX43.3.16> or <RX bJohn 3:16>
                var reference = (digits + attrs).Trim();
                if (reference.Length > 0)
                    sb.Append($"<a class=\"rx\" data-ref=\"{WebUtility.HtmlEncode(reference)}\">[{WebUtility.HtmlEncode(reference)}]</a>");
                break;
            }
            default:
                if (Paired.TryGetValue(key, out var pair))
                    sb.Append(pair.Open);
                // Unknown/self tags are dropped; inner text is preserved.
                break;
        }
    }

    /// <summary>Strips tags from an interlinear part's content but keeps
    /// &lt;br&gt;/&lt;br/&gt; as real line breaks (e.g. 한글&lt;br&gt;English glosses).</summary>
    private static string CleanPart(string raw)
    {
        var sb = new StringBuilder();
        int pos = 0;
        foreach (Match m in BrTagRegex.Matches(raw))
        {
            AppendEncoded(sb, raw[pos..m.Index]);
            sb.Append("<br>");
            pos = m.Index + m.Length;
        }
        AppendEncoded(sb, raw[pos..]);
        var result = sb.ToString().Trim();
        return result.Replace("<br>", "").Trim().Length == 0 ? string.Empty : result;
    }

    private static void AppendEncoded(StringBuilder sb, string s)
    {
        if (s.Length == 0) return;
        sb.Append(WebUtility.HtmlEncode(WebUtility.HtmlDecode(
            StripTagsRegex.Replace(s, string.Empty))));
    }

    /// <summary>
    /// Converts one interlinear <Q> block into an inline unit:
    /// original-language word | transliteration | translation.
    /// Blocks without H/X/T parts (word-tagged text like 개정++) are rendered
    /// as ordinary inline text instead.
    /// </summary>
    private static string ConvertInterlinear(string block)
    {
        var parts = InterlinearPartRegex.Matches(block);
        if (parts.Count == 0)
        {
            // Not an interlinear unit — word-tagged text like 개정++
            // (<Q>word<WH123><q>): render the word with Strong numbers below it.
            var inner = block.Length >= 6 ? block[3..^3] : block;
            var tail = StrongTailRegex.Match(inner);
            if (tail.Success && tail.Index > 0)
            {
                var wordSb = new StringBuilder();
                AppendText(wordSb, inner[..tail.Index]);
                var wordHtml = wordSb.ToString();
                if (wordHtml.Trim().Length > 0)
                {
                    var tailStrongs = StrongNumRegex.Matches(tail.Value);
                    if (tailStrongs.Count > 0)
                        return $"<span class=\"sword\"><span class=\"sw\">{wordHtml}</span>" +
                               $"<span class=\"ss\">{StrongLinks(tailStrongs)}</span></span>";
                }
            }
            var sb0 = new StringBuilder();
            AppendText(sb0, inner);
            return sb0.ToString();
        }

        // Lead-in content before the first part tag (e.g. ABP's <wg>greek<WG123>)
        // is original-language text too.
        var contentStart = block.IndexOf('>') + 1;
        var origSb = new StringBuilder();
        if (parts[0].Index > contentStart)
            AppendText(origSb, block[contentStart..parts[0].Index]);

        string origPart = "", translit = "";
        var transParts = new List<string>();
        var gramParts = new List<string>();
        foreach (Match pm in parts)
        {
            var inner = CleanPart(pm.Groups[2].Value);
            if (inner.Length == 0) continue;
            switch (char.ToUpperInvariant(pm.Groups[1].Value[0]))
            {
                case 'H':
                case 'G': origPart += inner; break;
                case 'X': translit = inner; break;
                case 'T': transParts.Add(inner); break;
                case 'E':
                    // E wrapping <small>…</small> is grammar info (e.g.
                    // 原典分解's "전치사, 명사 여성 단수"); otherwise a translation.
                    if (pm.Groups[2].Value.Contains("<small", StringComparison.OrdinalIgnoreCase))
                        gramParts.Add(inner);
                    else
                        transParts.Add(inner);
                    break;
            }
        }

        // <J>...</j> carries the module's own translation (e.g. Japanese gloss)
        // and replaces the T/E glosses when present.
        var jMatch = JPartRegex.Match(block);
        var jHasText = false;
        if (jMatch.Success)
        {
            var jInner = CleanPart(jMatch.Groups[1].Value);
            if (jInner.Length > 0) { transParts.Clear(); transParts.Add(jInner); jHasText = true; }
        }

        // When a <J> tag exists but is empty, the module data lacks the
        // translation — prefer a small Strong-number fallback over the
        // English T/E gloss. Modules without <J> are unaffected.
        if (jMatch.Success && !jHasText)
        {
            var sm = StrongNumRegex.Match(block);
            if (sm.Success)
            {
                var key = (sm.Groups[1].Value == "WH" ? "H" : "G") + sm.Groups[2].Value;
                if (JFallback.TryGetValue(key, out var fb))
                { transParts.Clear(); transParts.Add(fb); }
            }
        }

        var sb = new StringBuilder("<span class=\"ilw\">");
        var origHtml = origSb.ToString() + origPart;
        var strongs = StrongNumRegex.Matches(block);
        if (origHtml.Length > 0 || strongs.Count > 0)
        {
            sb.Append("<span class=\"ilo\" dir=\"auto\">");
            if (strongs.Count > 0)
            {
                // Original word on top, Strong numbers below (clickable).
                sb.Append("<span class=\"sword\"><span class=\"sw\">")
                  .Append(origHtml).Append("</span><span class=\"ss\">")
                  .Append(StrongLinks(strongs)).Append("</span></span>");
            }
            else
            {
                sb.Append(origHtml);
            }
            sb.Append("</span>");
        }
        if (translit.Length > 0) sb.Append($"<span class=\"ilx\" dir=\"auto\">{translit}</span>");
        foreach (var t in transParts)
            sb.Append($"<span class=\"ilt\" dir=\"auto\">{t}</span>");
        foreach (var g in gramParts)
            sb.Append($"<span class=\"ileg\" dir=\"auto\">{g}</span>");
        sb.Append("</span>");
        return sb.ToString();
    }

    /// <summary>
    /// Applies the module's Details.VerseRules (regex-based text replacements)
    /// to raw scripture before tag conversion.
    /// </summary>
    public static string ApplyVerseRules(string scripture, string? verseRules)
    {
        if (string.IsNullOrWhiteSpace(verseRules)) return scripture;

        foreach (var line in verseRules.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('\t');
            if (parts.Length < 2) continue;
            var pattern = parts[0].Trim();
            var replacement = parts[1];
            if (pattern.Length == 0) continue;
            try
            {
                scripture = Regex.Replace(scripture, pattern, replacement,
                    RegexOptions.None, TimeSpan.FromSeconds(2));
            }
            catch (RegexMatchTimeoutException) { }
            catch (ArgumentException) { }
        }
        return scripture;
    }
}
