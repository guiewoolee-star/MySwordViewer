using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace MySwordViewer;

/// <summary>Builds the HTML documents rendered inside WebView2.</summary>
public static class Html
{
    /// <summary>"dark" | "light" | "sepia" — applied as body class on every page.</summary>
    public static string Theme = "dark";

    /// <summary>Display-time swaps: 여호와↔야훼 in the OT, 세례↔침례 in the NT.</summary>
    public static bool WordSwapOT, WordSwapNT;

    private static string PrefsDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MySwordViewer");

    public static void LoadWordSwap()
    {
        try
        {
            var f = Path.Combine(PrefsDir, "wordswap.txt");
            if (File.Exists(f))
            {
                var p = File.ReadAllText(f).Trim().Split(' ');
                WordSwapOT = p.Length > 0 && p[0] == "1";
                WordSwapNT = p.Length > 1 && p[1] == "1";
            }
        }
        catch { }
    }

    public static void SaveWordSwap()
    {
        try
        {
            Directory.CreateDirectory(PrefsDir);
            File.WriteAllText(Path.Combine(PrefsDir, "wordswap.txt"),
                $"{(WordSwapOT ? "1" : "0")} {(WordSwapNT ? "1" : "0")}");
        }
        catch { }
    }

    private static readonly Regex ReYhwh = new("여호와|야훼", RegexOptions.Compiled);
    private static readonly Regex ReBaptism = new("세례|침례", RegexOptions.Compiled);

    // Footnote regions (<RF>…</RF>) and markers (혹은/또는/헬./원어…) that
    // attach an explanatory note to a word. Inside these, the swapped word
    // must show the verse's PRE-swap form — i.e. the opposite of the new word.
    private static readonly Regex SwapFootRegion =
        new(@"<RF\b[^>]*>.*?</RF>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SwapFootMarker =
        new(@"(?:혹은|또는|헬\.?|히브리어?|그리스어?|원어|즉|달리|다른\s*말로|말하자면)\s*['""“”‘’「」]?\s*$",
            RegexOptions.Compiled);

    /// <summary>Applies the enabled word swaps to raw scripture text (books 1-39 = OT, 40-66 = NT).</summary>
    public static string SwapWords(string text, int book) =>
        SwapWordsCore(text, book, WordSwapOT, WordSwapNT);

    /// <summary>Swap core with explicit OT/NT flags — also used by the batch rewriter.</summary>
    public static string SwapWordsCore(string text, int book, bool ot, bool nt)
    {
        if (string.IsNullOrEmpty(text)) return text;
        if (book <= 39 && ot) return SwapPair(text, "여호와", "야훼").Text;
        if (book >= 40 && book <= 66 && nt) return SwapPair(text, "세례", "침례").Text;
        return text;
    }

    /// <summary>Counts how many words SwapWordsCore would change in the text.</summary>
    public static int CountSwapMatches(string text, int book, bool ot, bool nt)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        if (book <= 39) return ot ? SwapPair(text, "여호와", "야훼").Changes : 0;
        if (book >= 40 && book <= 66) return nt ? SwapPair(text, "세례", "침례").Changes : 0;
        return 0;
    }

    /// <summary>Swaps every a↔b occurrence; occurrences inside footnote regions
    /// or right after a footnote marker are set to the verse's pre-swap word
    /// instead, so the note always shows the opposite of the new main word.</summary>
    private static (string Text, int Changes) SwapPair(string text, string a, string b)
    {
        var wordRx = new Regex(a + "|" + b, RegexOptions.Compiled);
        var ms = wordRx.Matches(text);
        if (ms.Count == 0) return (text, 0);
        var regions = SwapFootRegion.Matches(text);
        bool IsFoot(int idx)
        {
            foreach (Match r in regions)
                if (idx >= r.Index && idx < r.Index + r.Length) return true;
            return idx > 0 && SwapFootMarker.IsMatch(text[..idx]);
        }
        string? mainOld = null;
        foreach (Match m in ms)
            if (!IsFoot(m.Index)) { mainOld = m.Value; break; }
        if (mainOld == null)
        {
            // no body occurrence — plain swap everywhere
            var plain = wordRx.Replace(text, m => m.Value == a ? b : a);
            return (plain, ms.Count);
        }
        var sb = new StringBuilder(text.Length);
        var pos = 0; var changes = 0;
        foreach (Match m in ms)
        {
            sb.Append(text, pos, m.Index - pos);
            var repl = IsFoot(m.Index) ? mainOld : (m.Value == a ? b : a);
            if (repl != m.Value) changes++;
            sb.Append(repl);
            pos = m.Index + m.Length;
        }
        sb.Append(text, pos, text.Length - pos);
        return (sb.ToString(), changes);
    }

    /// <summary>Renders the two swap checkboxes (used by Bible page nav and module sidebar).</summary>
    private static string SwapBoxes(string idPrefix)
    {
        string Box(string id, bool on, string label) =>
            $"<label class=\"wswap\" title=\"{WebUtility.HtmlEncode(Lang.T("h_wordSwapTitle"))}\">" +
            $"<input type=\"checkbox\" id=\"{id}\"{(on ? " checked" : "")}> " +
            WebUtility.HtmlEncode(label) + "</label>";
        return Box(idPrefix + "ot", WordSwapOT, Lang.T("h_swapYhwh")) +
               Box(idPrefix + "nt", WordSwapNT, Lang.T("h_swapBaptism"));
    }

    private static string BodyOpen => $"<body class=\"theme-{Theme}\">";

    public const string ShellCss = """
        :root { --bg:#1e1e1e; --fg:#ddd; --muted:#888; --accent:#4da3ff; --line:#333;
               --sidebg:#252526; --sidehover:#37373d; --sideactive:#094771; }
        * { box-sizing:border-box; }
        body { margin:0; font-family:"Segoe UI","Malgun Gothic","Microsoft YaHei","Microsoft JhengHei",
               "PMingLiU","MingLiU","Nirmala UI","Leelawadee UI","Microsoft Himalaya","Ebrima","Nyala",
               "DaunPenh","Khmer UI","Lao UI","Microsoft New Tai Lue","Mongolian Baiti",
               "Microsoft Yi Baiti","Myanmar Text","Latha","Vrinda","Shruti","Raavi","Tunga",
               "Kartika","Iskoola Pota","Kalinga","DokChampa","MV Boli","Gautami","Vani",
               "Meiryo","Yu Gothic","MS Gothic","NSimSun","SimSun","SimHei","KaiTi",
               sans-serif; background:var(--bg); color:var(--fg); }
        #nav { position:sticky; top:0; z-index:10; display:flex; gap:8px; align-items:center; flex-wrap:wrap;
               padding:8px 12px; background:#252526; border-bottom:1px solid var(--line); }
        #nav select, #nav button { background:#3c3c3c; color:var(--fg); border:1px solid #555; border-radius:4px;
               padding:4px 8px; font-size:14px; }
        #nav button { cursor:pointer; }
        #nav button:hover, #nav select:hover { background:#4a4a4a; }
        #nav .wswap { color:var(--fg); font-size:13px; display:flex; align-items:center; gap:4px; cursor:pointer; user-select:none; }
        #meta { font-size:12px; color:var(--muted); padding:4px 12px; }
        #content { padding:16px 24px 60px; max-width:1100px; margin:0 auto; line-height:1.7; font-size:17px; }
        .verse { margin:0 0 .35em; }
        .verse.vhl { background:rgba(255,193,7,.16); border-radius:4px; }
        .verse .vn { color:var(--accent); font-size:.75em; vertical-align:super; margin-right:.4em; user-select:none; }
        .ts { font-weight:600; margin:1em 0 .3em; color:#e8c66a; }
        .fi { font-style:italic; }
        .ot { }
        .fr { color:#e06c60; }
        .fu { text-decoration:underline; }
        rt { font-size:.55em; color:var(--muted); font-weight:400; }
        ruby.pn rt { color:#3b82f6; }
        .strong, .morph { color:var(--muted); font-size:.85em; }
        .rf { color:var(--muted); font-size:.85em; }
        .rx { color:var(--accent); cursor:pointer; text-decoration:none; }
        #content a:not(.fn):not(.rx):not(.strong), .cell a:not(.fn):not(.rx):not(.strong) { color:var(--accent); text-decoration:none; }
        #content a:not(.fn):not(.rx):not(.strong):hover, .cell a:not(.fn):not(.rx):not(.strong):hover { text-decoration:underline; }
        #content a:visited, .cell a:visited { color:var(--accent); }
        .ilw { display:inline-block; margin:0 .15em .2em 0; padding:.1em .3em; border:1px solid var(--line);
               border-radius:3px; vertical-align:top; font-size:.85em; }
        .ilw .ilo { display:block; unicode-bidi:isolate; text-align:start; }
        .ilw .ilx { display:block; color:#9cdcfe; font-style:italic; }
        .ilw .ilt { display:block; color:var(--muted); }
        .ilw .ileg { display:block; color:var(--muted); font-size:.78em;
               opacity:.85; }
        .sword { display:inline-flex; flex-direction:column; align-items:flex-start;
               vertical-align:baseline; margin:0 .08em .15em 0; }
        .sword .sw { line-height:1.25; }
        .sword .ss { font-size:.8em; color:var(--muted); line-height:1.15; font-weight:400;
               white-space:nowrap; }
        a.strong { color:var(--accent); cursor:pointer; text-decoration:none; }
        a.strong:hover { text-decoration:underline; }
        a.fn { color:#4caf50; font-size:.72em; vertical-align:super; text-decoration:none;
               cursor:pointer; margin:0 .08em; }
        a.fn:hover { color:#81c784; text-decoration:underline; }
        .notepop { position:fixed; inset:0; background:rgba(0,0,0,.55); z-index:100;
               display:flex; align-items:center; justify-content:center; }
        .np-box { background:#252526; color:var(--fg); border:1px solid #555; border-radius:6px;
               padding:18px 22px; max-width:560px; max-height:70vh; overflow:auto;
               font-size:14px; line-height:1.65; position:relative;
               box-shadow:0 4px 20px rgba(0,0,0,.5); }
        .np-x { position:absolute; top:6px; right:10px; cursor:pointer; color:#aaa; font-size:16px; }
        .np-x:hover { color:#fff; }
        body.theme-light { --bg:#f5f5f5; --fg:#222; --muted:#666; --accent:#0066cc; --line:#ccc; }
        body.theme-light #nav { background:#e8e8e8; border-bottom-color:#ccc; }
        body.theme-light #nav select, body.theme-light #nav button { background:#fff; color:#222; border-color:#bbb; }
        body.theme-light #nav button:hover, body.theme-light #nav select:hover { background:#eee; }
        body.theme-light .np-box { background:#fff; }
        body.theme-light .np-x { color:#888; }
        body.theme-light .ts { color:#8a6d00; }
        body.theme-light a.fn { color:#1a7f37; }
        body.theme-light a.fn:hover { color:#2da44e; }
        body.theme-light .ilw { border-color:#ccc; }
        body.theme-light .ilw .ilx { color:#0550ae; }
        body.theme-sepia { --bg:#f4ecd8; --fg:#433422; --muted:#7a6a55; --accent:#8a5a00; --line:#d8c9a3; }
        body.theme-sepia #nav { background:#e9dcc0; border-bottom-color:#d8c9a3; }
        body.theme-sepia #nav select, body.theme-sepia #nav button { background:#fbf3e0; color:#433422; border-color:#cbb98d; }
        body.theme-sepia #nav button:hover, body.theme-sepia #nav select:hover { background:#f0e4c8; }
        body.theme-sepia .np-box { background:#fbf3e0; }
        body.theme-sepia .np-x { color:#8a7a5c; }
        body.theme-sepia .ts { color:#8a5a00; }
        body.theme-sepia a.fn { color:#6b4e00; }
        body.theme-sepia a.fn:hover { color:#8a5a00; }
        body.theme-sepia .ilw { border-color:#d8c9a3; }
        body.theme-sepia .ilw .ilx { color:#8a5a00; }
        body.theme-light #sidebar { background:#ececec; --sidehover:#ddd; --sideactive:#cfe4f7; }
        body.theme-light details.node.book > summary { color:#8a6d00; }
        body.theme-light details.node.chapter > summary { color:#0550ae; }
        body.theme-light .ef textarea, body.theme-light .cellta { background:#fff; color:#222; border-color:#bbb; }
        body.theme-light table.db th { background:#e4e4e4; color:#222; }
        body.theme-light tr.editing td { background:#eef4fb; }
        body.theme-sepia #sidebar { background:#e9dcc0; --sidehover:#dccdaa; --sideactive:#d9c491; }
        body.theme-sepia details.node.book > summary { color:#6b4e00; }
        body.theme-sepia details.node.chapter > summary { color:#8a5a00; }
        body.theme-sepia .ef textarea, body.theme-sepia .cellta { background:#fbf3e0; color:#433422; border-color:#cbb98d; }
        body.theme-sepia table.db th { background:#e0d2ae; color:#433422; }
        body.theme-sepia tr.editing td { background:#efe4c8; }
        /* Dark-theme legibility: module HTML often hard-codes light-theme colors */
        body.theme-dark [style*="color:#000" i],
        body.theme-dark [style*="color: #000" i],
        body.theme-dark [style*="color: black" i] { color:var(--fg) !important; }
        body.theme-dark [style*="color:green" i],
        body.theme-dark [style*="color: green" i] { color:#66bb6a !important; }
        body.theme-dark [style*="color:#2e32c9" i] { color:#8aa4ff !important; }
        body.theme-dark [style*="color:#275b22" i] { color:#7fb069 !important; }
        body.theme-dark [style*="color:#0563c1" i] { color:#6ab0f3 !important; }
        body.theme-dark [style*="color:#800080" i] { color:#c07fd8 !important; }
        table.db { border-collapse:collapse; width:100%; font-size:14px; }
        table.db th, table.db td { border:1px solid var(--line); padding:5px 9px; text-align:left;
               vertical-align:top; max-width:480px; overflow-wrap:anywhere; }
        table.db th { background:#2d2d30; position:sticky; top:0; }
        table.db td.html { white-space:normal; }
        #pager { display:flex; gap:10px; align-items:center; padding:10px 0; font-size:14px; }
        #pager button { background:#3c3c3c; color:var(--fg); border:1px solid #555; border-radius:4px;
               padding:4px 12px; cursor:pointer; }
        .editbtn { background:#3c3c3c; color:var(--fg); border:1px solid #555; border-radius:4px;
               padding:2px 10px; cursor:pointer; font-size:12px; white-space:nowrap; }
        .editbtn:hover { background:#4a4a4a; }
        .act, .ghost { border-radius:4px; padding:5px 16px; cursor:pointer; font-size:14px;
               border:1px solid #555; }
        .act { background:#0e639c; color:#fff; border-color:#1177bb; }
        .act:hover { background:#1177bb; }
        .ghost { background:#3c3c3c; color:var(--fg); }
        .ghost:hover { background:#4a4a4a; }
        .ef { margin:0 0 12px; }
        .efl { font-size:12px; color:var(--muted); margin-bottom:3px; }
        .efl span { opacity:.7; }
        .ef textarea { width:100%; background:#1e1e1e; color:var(--fg);
               border:1px solid #555; border-radius:4px; padding:6px 8px;
               font-family:Consolas,monospace; font-size:13px; resize:vertical; }
        .ef textarea.bigc { min-height:680px; font-size:16px; }
        .efn { display:inline-flex; align-items:center; gap:4px; margin-top:4px;
               font-size:12px; color:var(--muted); cursor:pointer; }
        .efblob { color:var(--muted); font-size:13px; padding:6px 0; }
        .cellta { width:100%; min-width:0; box-sizing:border-box; min-height:60px;
               background:#1e1e1e; color:var(--fg);
               border:1px solid #4da3ff; border-radius:4px; padding:6px 8px;
               font-family:Consolas,monospace; font-size:13px; resize:vertical; }
        .cellta:disabled { opacity:.5; }
        .tblgrid { border-collapse:collapse; margin:10px 0; }
        .tblgrid td { border:1px solid var(--line); padding:4px 6px; min-width:70px;
                      outline:none; vertical-align:top; font-size:13px; }
        .tblgrid td:focus { background:rgba(77,163,255,.14); }
        tr.editing td { background:#262b31; }
        .layout { display:flex; height:100vh; }
        #sidebar { width:230px; flex:none; overflow-y:auto; background:var(--sidebg); border-right:1px solid var(--line);
               padding:10px; }
        #sidebar h3 { font-size:13px; color:var(--muted); margin:8px 4px 4px; }
        #sidebar a { display:block; padding:3px 8px; color:var(--fg); text-decoration:none;
               border-radius:4px; font-size:13px; cursor:pointer; white-space:nowrap;
               overflow:hidden; text-overflow:ellipsis; }
        #sidebar a:hover { background:var(--sidehover); }
        #sidebar a.active { background:var(--sideactive); }
        #sidebar details.tbl { margin:2px 0; }
        #sidebar summary { padding:5px 8px; cursor:pointer; font-size:14px; font-weight:600;
               border-radius:4px; list-style:none; }
        #sidebar summary::-webkit-details-marker { display:none; }
        #sidebar summary::before { content:"\25B8 "; color:var(--muted); }
        #sidebar details[open] > summary::before { content:"\25BE "; }
        #sidebar summary:hover { background:var(--sidehover); }
        #sidebar .cnt { color:var(--muted); font-weight:400; font-size:12px; }
        #sidebar .items { padding:0 0 4px 14px; }
        #sidebar .gridbtn { display:block; margin:2px 8px 6px 22px; font-size:11px; color:var(--accent);
               cursor:pointer; }
        #sidebar .more { color:var(--accent); cursor:pointer; padding:3px 8px; font-size:12px; }
        #sidebar .book { color:#e8c66a; font-weight:600; padding:4px 8px 2px; font-size:13px; }
        #sidebar .chapter { color:#9cdcfe; padding:2px 8px 1px 18px; font-size:12px; }
        #sidebar details.node { margin:0; }
        #sidebar details.node > summary { padding:3px 8px; font-weight:400; font-size:13px; }
        #sidebar details.node.book > summary { color:#e8c66a; font-weight:600; padding:4px 8px 2px; }
        #sidebar details.node.chapter > summary { color:#9cdcfe; font-size:12px; padding:2px 8px 1px 22px; }
        #sidebar .nchildren { padding:0 0 2px 14px; }
        #q { width:calc(100% - 16px); margin:8px; padding:5px 8px; background:#3c3c3c; color:var(--fg);
               border:1px solid #555; border-radius:4px; font-size:13px; }
        #searchres h4 { margin:10px 8px 2px; font-size:12px; color:var(--muted); }
        .cell { padding:6px 2px; }
        .cell table { border-collapse:collapse; }
        .cell td, .cell th { border:1px solid var(--line); padding:3px 8px; }
        #mainpane { flex:1; overflow-y:auto; }
        pre.raw { white-space:pre-wrap; word-break:break-word; font-family:Consolas,monospace;
               font-size:14px; padding:16px 24px; }
        @page { margin:14mm; }
        @media print {
            html { font-size:12pt; }
            body, body.theme-dark, body.theme-light, body.theme-sepia {
                background:#fff !important; color:#000 !important; }
            #nav, #sidebar, .notepop, #pager, #meta { display:none !important; }
            .layout { display:block !important; height:auto !important; }
            #mainpane { overflow:visible !important; }
            #content { max-width:none !important; padding:0 !important;
                font-size:12.5pt !important; line-height:1.75 !important; }
            .verse { margin:0 0 .5em !important; }
            .verse .vn { font-size:.8em !important; }
            .ilw { font-size:.95em !important; }
            .ilw .ilx { font-size:.9em !important; }
            .ilw .ilt { font-size:.85em !important; }
            .sword .ss, .strong, .morph, .rf { font-size:.75em !important; }
            rt { font-size:.6em !important; }
            pre.raw { font-size:10pt !important; }
            table.db { font-size:10.5pt !important; }
            table.db th, table.db td { padding:4px 8px !important; }
            .verse .vn, a.strong, .rx, a.fn { color:#000 !important; }
            rt { color:#444 !important; }
            .ilw { border-color:#999 !important; display:inline-block !important; }
            .ilw .ilx, .ilw .ilt, .strong, .morph, .rf { color:#333 !important; }
            table.db th { background:#eee !important; color:#000 !important; }
            table.db th, table.db td { border-color:#999 !important; }
            a { color:#000 !important; text-decoration:none; }
        }
        """;

    private static string Head(ModuleReader m, string title, bool? rtlOverride = null)
    {
        var rtl = (rtlOverride ?? m.RightToLeft) ? " dir=\"rtl\"" : "";
        var css = "";
        if (m.CustomCss != null)
        {
            // Modules may embed </style><script>…</script><style> fragments;
            // keep only the CSS rules and drop scripts/style tags.
            var clean = Regex.Replace(m.CustomCss, @"<script[\s\S]*?</script>", "",
                RegexOptions.IgnoreCase);
            clean = Regex.Replace(clean, @"</?style[^>]*>", "", RegexOptions.IgnoreCase);
            css = "<style>" + clean + "</style>";
        }
        return $"""
            <!DOCTYPE html><html{rtl}><head><meta charset="utf-8">
            <title>{WebUtility.HtmlEncode(title)}</title>
            <style>{ShellCss}</style>{css}
            </head>{BodyOpen}
            """;
    }

    private static string Tail() => "</body></html>";

    /// <summary>Shared footnote popup: elements carrying data-note (a.fn links
    /// produced by GbfConverter) open a modal with the note text. Include on
    /// any page whose content may contain footnote links.</summary>
    public const string FootnoteScript = """
        <script>
        function showNote(t){
            var d=document.createElement('div'); d.className='notepop';
            d.innerHTML='<div class="np-box"><span class="np-x">&#10005;</span><div class="np-body"></div></div>';
            d.querySelector('.np-body').textContent=t;
            d.addEventListener('click',function(ev){
                if(ev.target===d||ev.target.classList.contains('np-x')) d.remove();
            });
            document.body.appendChild(d);
        }
        document.addEventListener('click',function(e){
            var f=e.target.closest('[data-note]');
            if(f){ e.preventDefault(); showNote(f.getAttribute('data-note')); }
        });
        </script>
        """;

    /// <summary>Shared scripture/Strong link handling for content-only pages
    /// (dictionary entries etc.). Pair with FootnoteScript for data-note.</summary>
    public const string LinkScript = """
        <script>
        function send(o){ if(window.chrome&&chrome.webview) chrome.webview.postMessage(JSON.stringify(o)); }
        document.addEventListener('click',function(e){
            var s=e.target.closest('[data-num]');
            if(s){ e.preventDefault(); send({action:'strong',num:s.getAttribute('data-num')}); return; }
            var a=e.target.closest('a.rx');
            if(a){ e.preventDefault(); send({action:'ref',ref:a.getAttribute('data-ref')}); }
        });
        </script>
        """;

    // ---------------- Bible module ----------------

    public static string BiblePage(ModuleReader m, int book, int chapter,
        List<int> books, List<int> chapters, int targetVerse = 0)
    {
        var title = $"{m.Description} — {BookNames.NameOf(book)} {chapter}";
        var sb = new StringBuilder();
        sb.Append(Head(m, title, m.RightToLeftForBook(book)));

        sb.Append("<div id=\"nav\"><button id=\"prev\" title=\"" +
                  WebUtility.HtmlEncode(Lang.T("h_prevCh")) + "\">&#9664;</button>");
        sb.Append("""<select id="bookSel">""");
        foreach (var b in books)
        {
            var sel = b == book ? " selected" : "";
            sb.Append($"<option value=\"{b}\"{sel}>{WebUtility.HtmlEncode(BookNames.NameOf(b))}</option>");
        }
        sb.Append("</select>");
        sb.Append("""<select id="chapSel">""");
        foreach (var c in chapters)
        {
            var sel = c == chapter ? " selected" : "";
            sb.Append($"<option value=\"{c}\"{sel}>{c}</option>");
        }
        sb.Append("</select>");
        sb.Append("<button id=\"next\" title=\"" +
                  WebUtility.HtmlEncode(Lang.T("h_nextCh")) + "\">&#9654;</button>");
        sb.Append("<button id=\"tables\" title=\"Table view / edit mode\">" +
                  WebUtility.HtmlEncode(Lang.T("h_editMode")) + "</button>");
        sb.Append("</div>");

        var meta = $"{WebUtility.HtmlEncode(m.Description)} | {WebUtility.HtmlEncode(m.Abbreviation)}" +
                   (m.Language.Length > 0 ? $" | {WebUtility.HtmlEncode(m.Language)}" : "");
        sb.Append($"<div id=\"meta\">{meta}</div>");
        sb.Append("<div id=\"content\">");

        var verses = m.BibleChapter(book, chapter);
        foreach (var (verse, raw) in verses)
        {
            var ruled = GbfConverter.ApplyVerseRules(raw, m.VerseRules);
            var swapped = SwapWords(ruled, book);
            var html = RefLinker.AutoLink(GbfConverter.Convert(swapped), book, chapter, m.RefLang);
            sb.Append($"<p class=\"verse\" id=\"v{verse}\"><span class=\"vn\">{verse}</span>{html}</p>");
        }
        sb.Append("</div>");

        if (targetVerse > 0)
            sb.Append("<script>(function(){var el=document.getElementById('v" + targetVerse +
                "');if(el){el.scrollIntoView({block:'center'});el.classList.add('vhl');}})();</script>");

        sb.Append("""
            <script>
            function send(o){ if(window.chrome&&chrome.webview) chrome.webview.postMessage(JSON.stringify(o)); }
            document.getElementById('bookSel').addEventListener('change',function(e){
                send({action:'nav',book:parseInt(e.target.value),chapter:parseInt(document.getElementById('chapSel').value)});
            });
            document.getElementById('chapSel').addEventListener('change',function(e){
                send({action:'nav',book:parseInt(document.getElementById('bookSel').value),chapter:parseInt(e.target.value)});
            });
            document.getElementById('prev').addEventListener('click',function(){send({action:'nav',book:-1,chapter:0});});
            document.getElementById('next').addEventListener('click',function(){send({action:'nav',book:1,chapter:0});});
            document.getElementById('tables').addEventListener('click',function(){send({action:'tables'});});
            // Word-swap toggles live in the module shell (edit mode) sidebar;
            // they are applied when the reading page is (re)generated.
            function showNote(t){
                var d=document.createElement('div'); d.className='notepop';
                d.innerHTML='<div class="np-box"><span class="np-x">&#10005;</span><div class="np-body"></div></div>';
                d.querySelector('.np-body').textContent=t;
                d.addEventListener('click',function(ev){
                    if(ev.target===d||ev.target.classList.contains('np-x')) d.remove();
                });
                document.body.appendChild(d);
            }
            document.addEventListener('click',function(e){
                var f=e.target.closest('[data-note]');
                if(f){ e.preventDefault(); showNote(f.getAttribute('data-note')); return; }
                var s=e.target.closest('[data-num]');
                if(s){ e.preventDefault(); send({action:'strong',num:s.getAttribute('data-num')}); return; }
                var a=e.target.closest('a.rx');
                if(a){ e.preventDefault(); send({action:'ref',ref:a.getAttribute('data-ref')}); }
            });
            </script>
            """);
        sb.Append(Tail());
        return sb.ToString();
    }

    public static string BibleHomePage(ModuleReader m, List<int> books)
    {
        var sb = new StringBuilder();
        sb.Append(Head(m, m.Description.Length > 0 ? m.Description : "Bible"));
        sb.Append("<div id=\"content\"><h2>" + WebUtility.HtmlEncode(
            m.Description.Length > 0 ? m.Description : "Bible module") + "</h2><p>" +
            WebUtility.HtmlEncode(m.Abbreviation) + "</p><ul>");
        foreach (var b in books)
            sb.Append($"<li><a class=\"rx\" data-ref=\"{b}.1\">{WebUtility.HtmlEncode(BookNames.NameOf(b))}</a></li>");
        sb.Append("</ul></div>");
        sb.Append("""
            <script>
            function send(o){ if(window.chrome&&chrome.webview) chrome.webview.postMessage(JSON.stringify(o)); }
            document.addEventListener('click',function(e){
                var a=e.target.closest('a.rx'); if(a){e.preventDefault();send({action:'ref',ref:a.getAttribute('data-ref')});}
            });
            </script>
            """);
        sb.Append(Tail());
        return sb.ToString();
    }

    // ---------------- Generic module browser ----------------

    public static string ModuleShellPage(ModuleReader m, List<string> tables,
        string? autoQuery = null, string? autoItem = null, bool isBible = false)
    {
        var title = m.Description.Length > 0 ? m.Description : Path.GetFileName(m.ModulePath);
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>" +
                  WebUtility.HtmlEncode(title) + "</title><style>" + ShellCss + "</style></head>" + BodyOpen);
        sb.Append("<div class=\"layout\"><div id=\"sidebar\">");
        if (isBible)
        {
            sb.Append("<a id=\"readmode\" href=\"#\" style=\"color:var(--accent);font-weight:600\">" +
                      WebUtility.HtmlEncode(Lang.T("h_readmode")) + "</a>");
            if (m.IsKoreanBible)
            {
                sb.Append("<div style=\"margin:2px 0 6px;font-size:12px\">" +
                          SwapBoxes("msw") + "</div>");
                sb.Append("<a href=\"#\" id=\"swapall\" title=\"" +
                          WebUtility.HtmlEncode(Lang.T("h_swapAllTitle")) + "\" " +
                          "style=\"color:#e0a030;font-size:12px;display:block\">" +
                          WebUtility.HtmlEncode(Lang.T("h_swapAllBtn")) + "</a>");
            }
            sb.Append("<a href=\"#\" id=\"frall\" title=\"" +
                      WebUtility.HtmlEncode(Lang.T("h_frAllTitle")) + "\" " +
                      "style=\"color:#e06c60;font-size:12px;display:block;margin-top:2px\">" +
                      WebUtility.HtmlEncode(Lang.T("h_frAllBtn")) + "</a>");
        }
        sb.Append("<a href=\"#\" id=\"refall\" title=\"" +
                  WebUtility.HtmlEncode(Lang.T("h_refAllTitle")) + "\" " +
                  "style=\"color:#7ab3e0;font-size:12px;display:block;margin-top:2px\">" +
                  WebUtility.HtmlEncode(Lang.T("h_refAllBtn")) + "</a>");
        sb.Append("<a href=\"#\" id=\"unrefall\" title=\"" +
                  WebUtility.HtmlEncode(Lang.T("h_unlinkAllTitle")) + "\" " +
                  "style=\"color:#a55;font-size:12px;display:block;margin-top:2px\">" +
                  WebUtility.HtmlEncode(Lang.T("h_unlinkAllBtn")) + "</a>");
        sb.Append("<a href=\"#\" id=\"fixrefl\" title=\"" +
                  WebUtility.HtmlEncode(Lang.T("h_fixAllTitle")) + "\" " +
                  "style=\"color:#e0a030;font-size:12px;display:block;margin-top:2px\">" +
                  WebUtility.HtmlEncode(Lang.T("h_fixAllBtn")) + "</a>");
        var autoAttr = !string.IsNullOrEmpty(autoQuery)
            ? $" data-auto=\"{WebUtility.HtmlEncode(autoQuery)}\"" : "";
        sb.Append("<input id=\"q\" type=\"search\" placeholder=\"" +
                  WebUtility.HtmlEncode(Lang.T("h_searchPh")) + "\" autocomplete=\"off\"" +
                  autoAttr + ">");
        sb.Append("<div id=\"searchres\"></div>");
        if (!m.HasTable("data"))
            sb.Append("<a href=\"#\" id=\"mkdata\" style=\"color:var(--accent);font-size:12px\">" +
                      WebUtility.HtmlEncode(Lang.T("h_mkdata")) + "</a>");
        sb.Append("<div id=\"tables\">");
        var autoItemAttr = autoItem != null
            ? $" data-item=\"{WebUtility.HtmlEncode(autoItem)}\"" : "";
        sb.Append($"<div id=\"autostate\" style=\"display:none\"{autoItemAttr}></div>");
        foreach (var t in tables)
        {
            var delLink = t.Equals("data", StringComparison.OrdinalIgnoreCase)
                ? "<a href=\"#\" class=\"deltbl\" data-table=\"data\" title=\"" +
                  WebUtility.HtmlEncode(Lang.T("h_deltblTitle")) + "\" " +
                  "style=\"color:#a55;font-size:11px;margin-left:6px\">" +
                  WebUtility.HtmlEncode(Lang.T("h_deltbl")) + "</a>"
                : "";
            sb.Append($"<details class=\"tbl\" data-table=\"{WebUtility.HtmlEncode(t)}\">" +
                      $"<summary>{WebUtility.HtmlEncode(t)}</summary>" +
                      "<span class=\"gridbtn\">" + WebUtility.HtmlEncode(Lang.T("h_gridbtn")) + "</span>" + delLink +
                      "<div class=\"items\"></div></details>");
        }
        sb.Append("</div></div>");
        sb.Append("<div id=\"mainpane\"><div id=\"content\" style=\"padding:16px 24px\">" +
                  "<p style=\"color:#888\">" + WebUtility.HtmlEncode(Lang.T("h_sidebarHint")) + "</p></div></div></div>");
        sb.Append("<script>var L=" + Lang.JsJson + ";</script>");
        sb.Append("""
            <script>
            function send(o){ if(window.chrome&&chrome.webview) chrome.webview.postMessage(JSON.stringify(o)); }
            function esc(s){ var d=document.createElement('div'); d.textContent=s; return d.innerHTML; }
            function setContent(html){ document.getElementById('content').innerHTML=html; }
            ['mswot','mswnt'].forEach(function(id){
                var el=document.getElementById(id);
                if(el) el.addEventListener('change',function(){
                    var which=id==='mswot'?'ot':'nt';
                    if(el.checked){
                        var part=which==='ot'?L['h_swapPartOt']:L['h_swapPartNt'];
                        el.checked=false;
                        warnDelete(part+'\n\n'+L['h_swapAllTail'],
                            function(){ send({action:'wordswap',which:which,on:true,permanent:1,page:'shell'}); },
                            L['h_swapAllRun']);
                    } else {
                        send({action:'wordswap',which:which,on:false,page:'shell'});
                    }
                });
            });
            function warnOnly(msg){
                var ov=document.createElement('div');
                ov.style.cssText='position:fixed;inset:0;background:rgba(0,0,0,.55);display:flex;align-items:center;justify-content:center;z-index:300';
                var box=document.createElement('div');
                box.style.cssText='background:var(--bg,#1e1e1e);color:var(--fg,#eee);border:1px solid var(--line,#444);border-radius:8px;padding:20px 24px;max-width:440px;box-shadow:0 8px 30px rgba(0,0,0,.45)';
                var t=document.createElement('div');
                t.style.cssText='font-size:15px;font-weight:600;margin-bottom:10px;color:#e0a030';
                t.textContent=L['h_warnTitle'];
                var b=document.createElement('div');
                b.style.cssText='font-size:13px;line-height:1.7;margin-bottom:18px;white-space:pre-line';
                b.textContent=msg;
                var br=document.createElement('div');
                br.style.cssText='display:flex;gap:8px;justify-content:flex-end';
                var no=document.createElement('button'); no.className='ghost'; no.textContent=L['k_cancel'];
                function done(){ ov.remove(); }
                no.onclick=done;
                ov.onclick=function(e){ if(e.target===ov) done(); };
                br.appendChild(no);
                box.appendChild(t); box.appendChild(b); box.appendChild(br);
                ov.appendChild(box); document.body.appendChild(ov);
                no.focus();
            }

            var sa=document.getElementById('swapall');
            if(sa) sa.addEventListener('click',function(e){
                e.preventDefault();
                var ot=document.getElementById('mswot').checked;
                var nt=document.getElementById('mswnt').checked;
                if(!ot&&!nt){ warnOnly(L['h_swapAllNoneSel']); return; }
                var parts=[];
                if(ot) parts.push(L['h_swapPartOt']);
                if(nt) parts.push(L['h_swapPartNt']);
                warnDelete(parts.join('\n')+'\n\n'+L['h_swapAllTail'],
                    function(){ send({action:'swapall',ot:ot,nt:nt}); }, L['h_swapAllRun']);
            });
            var fa=document.getElementById('frall');
            if(fa) fa.addEventListener('click',function(e){
                e.preventDefault();
                warnDelete(L['h_frAllMsg'], function(){ send({action:'frall'}); }, L['h_insert']);
            });
            var ra=document.getElementById('refall');
            if(ra) ra.addEventListener('click',function(e){
                e.preventDefault();
                warnDelete(L['h_refAllMsg'], function(){ send({action:'refall'}); }, L['h_insert']);
            });
            var ur=document.getElementById('unrefall');
            if(ur) ur.addEventListener('click',function(e){
                e.preventDefault();
                warnDelete(L['h_unlinkAllMsg'], function(){ send({action:'unrefl'}); }, L['k_delete']);
            });
            var fr2=document.getElementById('fixrefl');
            if(fr2) fr2.addEventListener('click',function(e){
                e.preventDefault();
                warnDelete(L['h_fixAllMsg'], function(){ send({action:'fixrefl'}); }, L['h_insert']);
            });

            function warnDelete(msg, cb, okLabel){
                var ov=document.createElement('div');
                ov.style.cssText='position:fixed;inset:0;background:rgba(0,0,0,.55);display:flex;align-items:center;justify-content:center;z-index:300';
                var box=document.createElement('div');
                box.style.cssText='background:var(--bg,#1e1e1e);color:var(--fg,#eee);border:1px solid var(--line,#444);border-radius:8px;padding:20px 24px;max-width:440px;box-shadow:0 8px 30px rgba(0,0,0,.45)';
                var t=document.createElement('div');
                t.style.cssText='font-size:15px;font-weight:600;margin-bottom:10px;color:#e0a030';
                t.textContent= okLabel ? L['h_warnTitle'] : L['h_delTitle'];
                var b=document.createElement('div');
                b.style.cssText='font-size:13px;line-height:1.7;margin-bottom:18px;white-space:pre-line';
                b.textContent=msg;
                var br=document.createElement('div');
                br.style.cssText='display:flex;gap:8px;justify-content:flex-end';
                var no=document.createElement('button'); no.className='ghost'; no.textContent=L['k_cancel'];
                var yes=document.createElement('button'); yes.className='act'; yes.textContent=okLabel||L['k_delete'];
                yes.style.background=okLabel?'#2b5f8f':'#a33'; yes.style.borderColor=yes.style.background;
                function done(v){ ov.remove(); if(v) cb(); }
                no.onclick=function(){done(false);};
                yes.onclick=function(){done(true);};
                ov.onclick=function(e){ if(e.target===ov) done(false); };
                br.appendChild(no); br.appendChild(yes);
                box.appendChild(t); box.appendChild(b); box.appendChild(br);
                ov.appendChild(box); document.body.appendChild(ov);
                no.focus();
            }

            function showNotice(msg){
                var ov=document.createElement('div');
                ov.style.cssText='position:fixed;inset:0;background:rgba(0,0,0,.55);display:flex;align-items:center;justify-content:center;z-index:300';
                var box=document.createElement('div');
                box.style.cssText='background:var(--bg,#1e1e1e);color:var(--fg,#eee);border:1px solid var(--line,#444);border-radius:8px;padding:20px 24px;max-width:440px;box-shadow:0 8px 30px rgba(0,0,0,.45)';
                var t=document.createElement('div');
                t.style.cssText='font-size:15px;font-weight:600;margin-bottom:10px;color:#7fb3d5';
                t.textContent=L['h_noticeTitle'];
                var b=document.createElement('div');
                b.style.cssText='font-size:13px;line-height:1.7;margin-bottom:18px;white-space:pre-line';
                b.textContent=msg;
                var ok=document.createElement('button'); ok.className='act'; ok.textContent=L['k_ok'];
                ok.style.cssText='display:block;margin:0 auto;padding:6px 28px';
                function done(){ ov.remove(); }
                ok.onclick=done;
                ov.onclick=function(e){ if(e.target===ov) done(); };
                box.appendChild(t); box.appendChild(b); box.appendChild(ok);
                ov.appendChild(box); document.body.appendChild(ov);
                ok.focus();
            }

            function isContentCol(t,c){
                t=(t||'').toLowerCase(); c=(c||'').toLowerCase();
                return (t==='journal'&&c==='content')||(t==='commentary'&&c==='data')||
                       (t==='dictionary'&&c==='data')||(t==='bible'&&c==='scripture');
            }

            function openTableEditor(ta){
                var vs=ta.selectionStart||0, ve=ta.selectionEnd||0;
                var val=ta.value, ts=-1, te=-1;
                var re=/<table\b[\s\S]*?<\/table\s*>/gi, m;
                while((m=re.exec(val))!==null){
                    if(m.index<=vs && m.index+m[0].length>=ve){ ts=m.index; te=m.index+m[0].length; break; }
                }
                var rows=[];
                if(ts>=0){
                    var d=document.createElement('div'); d.innerHTML=val.slice(ts,te);
                    var trs=d.querySelectorAll('tr');
                    for(var i=0;i<trs.length;i++){
                        var cells=[];
                        var cels=trs[i].querySelectorAll('th,td');
                        for(var j=0;j<cels.length;j++) cells.push(cels[j].innerHTML);
                        rows.push(cells);
                    }
                }
                if(rows.length===0) rows=[['','']];
                var maxc=0; rows.forEach(function(r){ if(r.length>maxc) maxc=r.length; });
                rows.forEach(function(r){ while(r.length<maxc) r.push(''); });

                var ov=document.createElement('div');
                ov.style.cssText='position:fixed;inset:0;background:rgba(0,0,0,.55);display:flex;align-items:center;justify-content:center;z-index:300';
                var box=document.createElement('div');
                box.style.cssText='background:var(--bg,#1e1e1e);color:var(--fg,#eee);border:1px solid var(--line,#444);border-radius:8px;padding:18px 22px;max-width:92vw;max-height:85vh;overflow:auto;box-shadow:0 8px 30px rgba(0,0,0,.45)';
                var t=document.createElement('div');
                t.style.cssText='font-size:15px;font-weight:600;margin-bottom:6px';
                t.textContent= ts>=0 ? L['h_tableEdit'] : L['h_tableInsert'];
                var hint=document.createElement('div');
                hint.style.cssText='font-size:12px;color:var(--muted);margin-bottom:10px';
                hint.textContent=L['h_tableHint'];
                var sc=document.createElement('div'); sc.style.cssText='overflow:auto;max-height:55vh';
                var gt=document.createElement('table'); gt.className='tblgrid';
                function renderGrid(){
                    gt.innerHTML='';
                    rows.forEach(function(r){
                        var tr=document.createElement('tr');
                        r.forEach(function(c){
                            var td=document.createElement('td'); td.contentEditable='true';
                            td.innerHTML=(c==null||c==='')?'<br>':c;
                            tr.appendChild(td);
                        });
                        gt.appendChild(tr);
                    });
                }
                renderGrid();
                sc.appendChild(gt);

                var bar=document.createElement('div'); bar.style.cssText='display:flex;gap:6px;flex-wrap:wrap;margin:10px 0';
                function mkBtn(label,fn){
                    var b=document.createElement('button'); b.className='ghost';
                    b.textContent=label; b.style.cssText='font-size:12px;padding:3px 10px';
                    b.onclick=fn; return b;
                }
                bar.appendChild(mkBtn(L['h_addRow'],function(){
                    var n=rows.length?rows[0].length:1;
                    rows.push(new Array(n).fill('')); renderGrid();
                }));
                bar.appendChild(mkBtn(L['h_delRow'],function(){ if(rows.length>1){rows.pop();renderGrid();} }));
                bar.appendChild(mkBtn(L['h_addCol'],function(){ rows.forEach(function(r){r.push('');}); renderGrid(); }));
                bar.appendChild(mkBtn(L['h_delCol'],function(){
                    var min=99; rows.forEach(function(r){if(r.length<min)min=r.length;});
                    if(min>1){rows.forEach(function(r){r.pop();});renderGrid();}
                }));

                var br2=document.createElement('div'); br2.style.cssText='display:flex;gap:8px;justify-content:flex-end';
                var no=document.createElement('button'); no.className='ghost'; no.textContent=L['k_cancel'];
                var yes=document.createElement('button'); yes.className='act'; yes.textContent= ts>=0?L['h_replace']:L['h_insert'];
                function close(){ov.remove();}
                no.onclick=close;
                ov.onclick=function(e){ if(e.target===ov) close(); };
                yes.onclick=function(){
                    var out=['<table border="1" style="border-collapse:collapse">'];
                    var trs2=gt.querySelectorAll('tr');
                    for(var i=0;i<trs2.length;i++){
                        out.push('<tr>');
                        var tds=trs2[i].querySelectorAll('td');
                        for(var j=0;j<tds.length;j++){
                            var h=tds[j].innerHTML.replace(/<br\s*\/?>$/i,'').trim();
                            if(h==='<br>'||h==='') h='<br>';
                            out.push('<td style="border:1px solid #999;padding:4px 8px;vertical-align:top">'+h+'</td>');
                        }
                        out.push('</tr>');
                    }
                    out.push('</table>');
                    var ins=out.join('');
                    if(ts>=0) ta.value=val.slice(0,ts)+ins+val.slice(te);
                    else ta.value=val.slice(0,vs)+ins+val.slice(ve);
                    var pos=(ts>=0?ts:vs)+ins.length;
                    ta.focus(); ta.setSelectionRange(pos,pos);
                    close();
                };
                br2.appendChild(no); br2.appendChild(yes);
                box.appendChild(t); box.appendChild(hint); box.appendChild(sc); box.appendChild(bar); box.appendChild(br2);
                ov.appendChild(box); document.body.appendChild(ov);
            }

            function renderNodes(nodes, container){
                nodes.forEach(function(n){
                    if(n.type==='book'||n.type==='chapter'){
                        var d=document.createElement('details'); d.className='node '+n.type;
                        var sm=document.createElement('summary'); sm.textContent=n.label; d.appendChild(sm);
                        var c=document.createElement('div'); c.className='nchildren';
                        renderNodes(n.children||[],c); d.appendChild(c);
                        container.appendChild(d);
                    } else if(n.type==='item'){
                        var a=document.createElement('a'); a.href='#'; a.textContent=n.label;
                        a.onclick=function(e){e.preventDefault();openItem(n.table,n.id,a);};
                        container.appendChild(a);
                    } else if(n.type==='more'){
                        var m=document.createElement('div'); m.className='more'; m.textContent=n.label;
                        m.onclick=function(){ m.remove(); send({action:'expand',table:n.table,offset:n.offset}); };
                        container.appendChild(m);
                    }
                });
            }

            function openItem(table,id,el){
                document.querySelectorAll('#sidebar a.active').forEach(function(x){x.classList.remove('active');});
                if(el) el.classList.add('active');
                send({action:'item',table:table,id:id});
            }

            document.querySelectorAll('#sidebar details.tbl').forEach(function(d){
                var table=d.getAttribute('data-table');
                var loaded=false;
                d.addEventListener('toggle',function(){
                    if(!d.open||loaded) return; loaded=true;
                    send({action:'expand',table:table,offset:0});
                });
                d.querySelector('.gridbtn').addEventListener('click',function(e){
                    e.preventDefault(); e.stopPropagation();
                    send({action:'table',name:table,offset:0});
                });
            });

            var curTable=null, curOffset=0, editTable=null, editRowid=0, editTr=null, editData=null;
            document.addEventListener('click',function(e){
                var sn=e.target.closest('[data-num]');
                if(sn){ e.preventDefault();
                    send({action:'strong',num:sn.getAttribute('data-num')}); return; }
                var rx=e.target.closest('a.rx');
                if(rx){ e.preventDefault();
                    send({action:'ref',ref:rx.getAttribute('data-ref')}); return; }
                var rm=e.target.closest('#readmode');
                if(rm){ e.preventDefault(); send({action:'readmode'}); return; }
                var pb=e.target.closest('#pager button');
                if(pb){ e.preventDefault();
                    if(pb.disabled) return;
                    send({action:'table',name:pb.getAttribute('data-table'),offset:parseInt(pb.getAttribute('data-offset'))||0});
                    return; }
                var eb=e.target.closest('.editbtn');
                if(eb){ e.preventDefault();
                    editTr=eb.closest('tr');
                    send({action:'edit',table:eb.getAttribute('data-table'),rowid:parseInt(eb.getAttribute('data-rowid'))});
                    return; }
                var nb=e.target.closest('.newrowbtn');
                if(nb){ e.preventDefault();
                    send({action:'newrow',table:nb.getAttribute('data-table')});
                    return; }
                var cb=e.target.closest('.colbtn');
                if(cb){ e.preventDefault();
                    send({action:'addcol',table:cb.getAttribute('data-table')});
                    return; }
                var cm=e.target.closest('.colmv');
                if(cm){ e.preventDefault();
                    send({action:'colmove',table:cm.getAttribute('data-table'),
                          name:cm.getAttribute('data-col'),dir:parseInt(cm.getAttribute('data-dir'))||0});
                    return; }
                var cd=e.target.closest('.coldel');
                if(cd){ e.preventDefault();
                    warnDelete(L['h_delColMsg'].replace('{0}',cd.getAttribute('data-col')),
                        function(){ send({action:'coldel',table:cd.getAttribute('data-table'),name:cd.getAttribute('data-col')}); },
                        L['k_delete']);
                    return; }
                var ib=e.target.closest('.insrowbtn');
                if(ib){ e.preventDefault();
                    send({action:'newrow',table:ib.getAttribute('data-table'),after:parseInt(ib.getAttribute('data-after'))||0});
                    return; }
                var md=e.target.closest('#mkdata');
                if(md){ e.preventDefault(); send({action:'mkdata'}); return; }
                var bp=e.target.closest('.blobpick');
                if(bp){ e.preventDefault();
                    var bc=bp.closest('.blobcell');
                    var fi=bc?bc.querySelector('.blobfile'):null;
                    if(fi) fi.click();
                    return; }
                var bc2=e.target.closest('.blobclear');
                if(bc2){ e.preventDefault();
                    var w2=bc2.closest('.blobcell');
                    if(w2){ w2.dataset.blob=''; w2.dataset.cleared='1';
                            var nm=w2.querySelector('.blobname'); if(nm) nm.textContent=L['h_blobCleared']; }
                    return; }
                var stb=e.target.closest('.sortbtn');
                if(stb){ e.preventDefault();
                    var _st=stb.getAttribute('data-table')||'';
                    var _low=_st.toLowerCase();
                    var _isBible=_low==='bible';
                    var _isCmt=_low==='commentary';
                    if((_isBible||_isCmt)&&stb.getAttribute('data-sorted')==='1'){
                        showNotice(L['h_alreadySorted']);
                        return;
                    }
                    var _msg=_isBible?L['h_sortBibleMsg']:_isCmt?L['h_sortCmtMsg']:L['h_sortDictMsg'];
                    warnDelete(_msg,
                        function(){ send({action:'sortdict',table:_st}); }, L['h_sortRun']);
                    return; }
                var syb=e.target.closest('.syncbtn');
                if(syb){ e.preventDefault();
                    warnDelete(L['h_syncMsg'],
                        function(){ send({action:'syncrefs',table:syb.getAttribute('data-table')}); }, L['h_syncRun']);
                    return; }
                var dt=e.target.closest('.deltbl');
                if(dt){ e.preventDefault();
                    warnDelete(L['h_dropDataMsg'],
                        function(){ send({action:'dropdata'}); });
                    return; }
                var dr=e.target.closest('.delrowbtn');
                if(dr){ e.preventDefault();
                    warnDelete(L['h_delRowMsg'],
                        function(){ send({action:'delrow',table:dr.getAttribute('data-table'),rowid:parseInt(dr.getAttribute('data-rowid')),offset:curOffset}); });
                    return; }
                var tb=e.target.closest('.tblbtn');
                if(tb){ e.preventDefault();
                    var _ts=tb.closest('td,.ef');
                    var _ta=_ts?_ts.querySelector('textarea'):null;
                    if(_ta) openTableEditor(_ta);
                    return; }
                var rb=e.target.closest('.roweditbtn');
                if(rb){ e.preventDefault();
                    send({action:'rowedit',table:rb.getAttribute('data-table'),rowid:parseInt(rb.getAttribute('data-rowid'))});
                    return; }
                var fb=e.target.closest('.frbtn');
                if(fb){ e.preventDefault();
                    send({action:'frverse',table:fb.getAttribute('data-table'),rowid:parseInt(fb.getAttribute('data-rowid'))});
                    return; }
                var sv=e.target.closest('.rsave');
                if(sv){ e.preventDefault(); saveRowEdit(sv); return; }
                var cn=e.target.closest('.rcancel');
                if(cn){ e.preventDefault();
                    if(curTable) send({action:'table',name:curTable,offset:curOffset});
                    return; }
                if(e.target.closest('#savebtn')){
                    e.preventDefault();
                    var fields=collectFields(document.getElementById('content'));
                    var _w=document.querySelector('#content [data-ctx]');
                    var _cx=_w?_w.getAttribute('data-ctx'):'';
                    if(_cx==='newrow'){
                        send({action:'insert',table:_w.getAttribute('data-table')||'',after:parseInt(_w.getAttribute('data-after'))||0,fields:fields});
                    } else if(_cx==='addcol'){
                        var _cn=document.getElementById('colname');
                        var _ct=document.getElementById('coltype');
                        send({action:'addcolsave',table:_w.getAttribute('data-table')||'',
                              name:_cn?_cn.value:'',type:_ct?_ct.value:'TEXT'});
                    } else {
                        send({action:'save',table:editTable,rowid:editRowid,offset:curOffset,ctx:_cx,fields:fields});
                    }
                    return; }
                if(e.target.closest('#cancelbtn')){
                    e.preventDefault();
                    var _cc=document.querySelector('#content [data-ctx]');
                    if(_cc&&_cc.getAttribute('data-ctx')==='rowedit'&&editTable){ send({action:'item',table:editTable,id:editRowid}); return; }
                    if(_cc&&_cc.getAttribute('data-ctx')==='newrow'){ if(curTable) send({action:'table',name:curTable,offset:curOffset}); return; }
                    if(_cc&&_cc.getAttribute('data-ctx')==='addcol'){ if(curTable) send({action:'table',name:curTable,offset:curOffset}); return; }
                    if(curTable) send({action:'table',name:curTable,offset:curOffset});
                    return; }
            });

            function blobCellHTML(col,size,name){
                return '<div class="blobcell" data-col="'+col+'">'+
                    '<i style="color:#888">'+L['h_blobTag'].replace('{0}',size).replace(/\]$/,'')+(name?' — '+name:'')+']</i> '+
                    '<input type="file" class="blobfile" data-col="'+col+'" style="display:none"> '+
                    '<button type="button" class="blobpick ghost" style="padding:2px 10px;font-size:12px">'+L['h_blobPick']+'</button> '+
                    '<button type="button" class="blobclear ghost" style="padding:2px 10px;font-size:12px">'+L['h_blobClear']+'</button> '+
                    '<span class="blobname" style="font-size:12px;color:var(--muted)"></span></div>';
            }

            function collectFields(scope){
                var fields={};
                scope.querySelectorAll('textarea[data-col]').forEach(function(t){
                    var col=t.getAttribute('data-col');
                    var cb=scope.querySelector('input[type=checkbox][data-col="'+CSS.escape(col)+'"]');
                    fields[col]={v:t.value, null:cb?cb.checked:false};
                });
                scope.querySelectorAll('.blobcell[data-col]').forEach(function(w){
                    var col=w.getAttribute('data-col');
                    if(w.dataset.blob){ fields[col]={v:w.dataset.blob,null:false,blob:true}; }
                    else if(w.dataset.cleared){ fields[col]={v:'',null:true}; }
                });
                return fields;
            }

            // Freeze the table's current column widths while a row is being
            // edited: textareas have an intrinsic min width that would
            // otherwise make the auto table layout resize every column.
            // The colgroup is dropped automatically when the table view is
            // re-rendered after save/cancel.
            function freezeTableWidths(tbl){
                if(!tbl||tbl.querySelector('colgroup')) return;
                var cg=document.createElement('colgroup');
                tbl.querySelectorAll('thead th').forEach(function(th){
                    var col=document.createElement('col');
                    col.style.width=Math.max(20,Math.round(th.getBoundingClientRect().width))+'px';
                    cg.appendChild(col);
                });
                tbl.insertBefore(cg,tbl.firstChild);
                tbl.style.tableLayout='fixed';
            }

            function startRowEdit(){
                if(!editTr||!editData) return;
                freezeTableWidths(editTr.closest('table'));
                var tds=editTr.querySelectorAll('td[data-col]');
                tds.forEach(function(td){
                    var col=td.getAttribute('data-col');
                    var d=editData.find(function(x){return x.col===col;});
                    if(!d) return;
                    td.dataset.orig=td.innerHTML;
                    if(d.isBlob){
                        var _bm=(td.textContent||'').match(/\d+/);
                        td.innerHTML=blobCellHTML(col, _bm?_bm[0]:'', '');
                        return;
                    }
                    if(d.locked){ return; } // Book/Chapter/Verse stay read-only
                    td.innerHTML='';
                    var ta=document.createElement('textarea');
                    ta.className='cellta'; ta.value=d.value||'';
                    ta.setAttribute('data-col',col); // collectFields keys on this
                    ta.disabled=!!d.isNull;
                    td.appendChild(ta);
                    var lb=document.createElement('label'); lb.className='efn';
                    var cb=document.createElement('input'); cb.type='checkbox'; cb.className='nullcb';
                    cb.setAttribute('data-col',col);
                    cb.checked=!!d.isNull;
                    cb.onchange=function(){ta.disabled=cb.checked;};
                    lb.appendChild(cb); lb.appendChild(document.createTextNode(' NULL'));
                    td.appendChild(lb);
                    if(isContentCol(editTable,col)){
                        var tb2=document.createElement('button');
                        tb2.type='button'; tb2.className='tblbtn ghost';
                        tb2.style.cssText='font-size:11px;padding:2px 8px;margin-top:4px;display:block';
                        tb2.textContent=L['h_tableEditBtn'];
                        td.appendChild(tb2);
                    }
                });
                var act=editTr.querySelector('td.rowact');
                if(act){
                    act.innerHTML='<button class="rsave" style="margin-right:4px">'+L['h_save']+'</button>'+
                                  '<button class="rcancel">'+L['k_cancel']+'</button>';
                }
                editTr.classList.add('editing');
            }

            function saveRowEdit(btn){
                if(!editTr||!editTable) return;
                send({action:'save',table:editTable,rowid:editRowid,offset:curOffset,
                      fields:collectFields(editTr)});
            }

            document.addEventListener('change',function(e){
                var fi=e.target;
                if(!fi.classList||!fi.classList.contains('blobfile')) return;
                var f=fi.files&&fi.files[0]; if(!f) return;
                var w=fi.closest('.blobcell'); if(!w) return;
                var rd=new FileReader();
                rd.onload=function(){
                    var res=String(rd.result||'');
                    var b64=res.indexOf(',')>=0?res.split(',').pop():res;
                    w.dataset.blob=b64; delete w.dataset.cleared;
                    var nm=w.querySelector('.blobname');
                    if(nm) nm.textContent=f.name+' ('+Math.round(f.size/1024)+'KB)';
                };
                rd.readAsDataURL(f);
            });

            var qt=null;
            document.getElementById('q').addEventListener('input',function(e){
                var q=e.target.value.trim();
                clearTimeout(qt);
                if(!q){ document.getElementById('searchres').innerHTML='';
                          document.getElementById('tables').style.display=''; return; }
                qt=setTimeout(function(){ send({action:'search',q:q}); },300);
            });

            if(window.chrome&&chrome.webview){
                chrome.webview.addEventListener('message',function(ev){
                    var msg; try{msg=JSON.parse(ev.data);}catch(_){return;}
                    if(msg.action==='expanded'){
                        var d=document.querySelector('details.tbl[data-table="'+CSS.escape(msg.table)+'"]');
                        if(!d) return;
                        var box=d.querySelector('.items');
                        if(!msg.offset) box.innerHTML='';
                        renderNodes(msg.nodes||[],box);
                        var s=d.querySelector('summary');
                        if(msg.total!=null) s.innerHTML=esc(d.getAttribute('data-table'))+' <span class="cnt">'+msg.total+'</span>';
                    } else if(msg.action==='searchres'){
                        document.getElementById('tables').style.display='none';
                        var r=document.getElementById('searchres'); r.innerHTML='';
                        (msg.results||[]).forEach(function(g){
                            var h=document.createElement('h4'); h.textContent=g.table+' ('+g.items.length+')'; r.appendChild(h);
                            g.items.forEach(function(it){
                                var a=document.createElement('a'); a.href='#'; a.textContent=it.label;
                                a.onclick=function(e){e.preventDefault();openItem(it.table,it.id,a);};
                                r.appendChild(a);
                            });
                        });
                        if(!(msg.results||[]).length) r.innerHTML='<p style="color:#888;padding:8px">'+L['h_noResults']+'</p>';
                    } else if(msg.action==='itemhtml'){
                        setContent(msg.html);
                    } else if(msg.action==='tablehtml'){
                        curTable=msg.table||null; curOffset=msg.offset||0;
                        setContent(msg.html);
                    } else if(msg.action==='editdata'){
                        editTable=msg.table||null; editRowid=msg.rowid||0; editData=msg.row||[];
                        if(editTr) startRowEdit();
                    } else if(msg.action==='newrowhtml'){
                        setContent(msg.html);
                    } else if(msg.action==='addcolhtml'){
                        setContent(msg.html);
                    } else if(msg.action==='rowedithtml'){
                        editTable=msg.table||null; editRowid=msg.rowid||0;
                        setContent('<div data-ctx="rowedit">'+msg.html+'</div>');
                    } else if(msg.action==='notice'){
                        showNotice(msg.msg||'');
                    } else if(msg.action==='saveerr'){
                        var e2=document.createElement('div');
                        e2.style.cssText='position:fixed;top:12px;right:12px;background:#5a1d1d;color:#fff;padding:10px 16px;border-radius:6px;z-index:200';
                        e2.textContent=msg.msg||'save failed';
                        document.body.appendChild(e2);
                        setTimeout(function(){e2.remove();},4000);
                    }
                });
            }
            var st=document.getElementById('autostate');
            var ai=st?st.getAttribute('data-item'):'';
            if(ai){ var p=ai.split('|'); openItem(p[0],parseInt(p[1])); }
            var aq = document.getElementById('q').getAttribute('data-auto')||'';
            if(aq){ var q=document.getElementById('q'); q.value=aq;
                    q.dispatchEvent(new Event('input')); }
            </script>
            """);
        sb.Append(FootnoteScript);
        sb.Append(Tail());
        return sb.ToString();
    }

    public static string TablePageHtml(ModuleReader.RowResult result, string table, int offset, int pageSize,
        bool alreadySorted = false, string? lang = null)
    {
        var sb = new StringBuilder();
        var hasWord = result.Columns.Any(c => c.Equals("word", StringComparison.OrdinalIgnoreCase));
        var hasRel = result.Columns.Any(c => c.Equals("relativeorder", StringComparison.OrdinalIgnoreCase));
        var hasBCV = result.Columns.Any(c => c.Equals("Book", StringComparison.OrdinalIgnoreCase)) &&
                     result.Columns.Any(c => c.Equals("Chapter", StringComparison.OrdinalIgnoreCase)) &&
                     result.Columns.Any(c => c.Equals("Verse", StringComparison.OrdinalIgnoreCase));
        var isCmt = table.Equals("commentary", StringComparison.OrdinalIgnoreCase) &&
                    result.Columns.Any(c => c.Equals("book", StringComparison.OrdinalIgnoreCase)) &&
                    result.Columns.Any(c => c.Equals("chapter", StringComparison.OrdinalIgnoreCase)) &&
                    result.Columns.Any(c => c.Equals("fromverse", StringComparison.OrdinalIgnoreCase));
        var canSort = (hasWord && hasRel) || hasBCV || isCmt;
        var sortTitle = (hasBCV || isCmt) && !(hasWord && hasRel)
            ? Lang.T("h_sortTitleBCV") : Lang.T("h_sortTitleWord");
        var sortBtn = canSort
            ? $" <button class=\"sortbtn ghost\" data-table=\"{WebUtility.HtmlEncode(table)}\" " +
              $"data-sorted=\"{(alreadySorted ? "1" : "0")}\" " +
              $"style=\"font-size:12px;padding:2px 10px\" title=\"{WebUtility.HtmlEncode(sortTitle)}\">{WebUtility.HtmlEncode(Lang.T("h_sortBtn"))}</button>"
            : "";
        var syncBtn = isCmt
            ? $" <button class=\"syncbtn ghost\" data-table=\"{WebUtility.HtmlEncode(table)}\" " +
              "style=\"font-size:12px;padding:2px 10px\" " +
              $"title=\"{WebUtility.HtmlEncode(Lang.T("h_syncTitle"))}\">{WebUtility.HtmlEncode(Lang.T("h_syncBtn"))}</button>"
            : "";
        var isDetails = table.Equals("Details", StringComparison.OrdinalIgnoreCase);
        sb.Append($"<h3 style=\"margin-top:0\">{WebUtility.HtmlEncode(table)} " +
                  $"<span style=\"color:#888;font-weight:normal\">({Lang.T("h_rowsCount", result.Total)})</span> " +
                  (isDetails
                      ? $"<button class=\"colbtn ghost\" data-table=\"{WebUtility.HtmlEncode(table)}\" " +
                        $"style=\"font-size:12px;padding:2px 10px\">{WebUtility.HtmlEncode(Lang.T("h_newCol"))}</button>"
                      : $"<button class=\"newrowbtn ghost\" data-table=\"{WebUtility.HtmlEncode(table)}\" " +
                        $"style=\"font-size:12px;padding:2px 10px\">{WebUtility.HtmlEncode(Lang.T("h_newRow"))}</button>") +
                  sortBtn + syncBtn + "</h3>");

        if (result.Rows.Count == 0)
        {
            sb.Append("<p style=\"color:#888\">No rows.</p>");
        }
        else
        {
            bool canEdit = result.Ordered && result.RowIds.Count == result.Rows.Count;
            sb.Append("<table class=\"db\"><thead><tr>");
            for (int ci = 0; ci < result.Columns.Count; ci++)
            {
                var c = result.Columns[ci];
                sb.Append("<th>").Append(WebUtility.HtmlEncode(c));
                if (isDetails)
                {
                    var encC = WebUtility.HtmlEncode(c);
                    var tAttr = $"data-table=\"{WebUtility.HtmlEncode(table)}\" data-col=\"{encC}\"";
                    sb.Append(" <span class=\"colops\" style=\"white-space:nowrap\">");
                    if (ci > 0)
                        sb.Append($"<button class=\"colmv ghost\" {tAttr} data-dir=\"-1\" title=\"{WebUtility.HtmlEncode(Lang.T("h_moveColTitle"))}\" style=\"font-size:11px;padding:0 4px\">&#9664;</button>");
                    if (ci < result.Columns.Count - 1)
                        sb.Append($"<button class=\"colmv ghost\" {tAttr} data-dir=\"1\" title=\"{WebUtility.HtmlEncode(Lang.T("h_moveColTitle"))}\" style=\"font-size:11px;padding:0 4px\">&#9654;</button>");
                    sb.Append($"<button class=\"coldel ghost\" {tAttr} title=\"{WebUtility.HtmlEncode(Lang.T("h_delColTitle"))}\" style=\"font-size:11px;padding:0 4px\">&#10005;</button>");
                    sb.Append("</span>");
                }
                sb.Append("</th>");
            }
            if (canEdit) sb.Append("<th style=\"width:120px\"></th>");
            sb.Append("</tr></thead><tbody>");
            for (int ri = 0; ri < result.Rows.Count; ri++)
            {
                var row = result.Rows[ri];
                var (ctxBook, ctxChapter) = ModuleReader.RowContext(result.Columns, row, table);
                sb.Append("<tr>");
                for (int ci = 0; ci < row.Length; ci++)
                {
                    var cell = row[ci];
                    var colName = ci < result.Columns.Count ? result.Columns[ci] : "";
                    var attrs = $" data-col=\"{WebUtility.HtmlEncode(colName)}\"";
                    if (cell == null) attrs += " data-null=\"1\"";
                    else if (cell is byte[]) attrs += " data-blob=\"1\"";
                    sb.Append("<td").Append(attrs).Append(">").Append(CellHtml(cell, ctxBook, ctxChapter, lang)).Append("</td>");
                }
                if (canEdit)
                {
                    sb.Append($"<td class=\"rowact\"><button class=\"editbtn\" data-table=\"{WebUtility.HtmlEncode(table)}\" data-rowid=\"{result.RowIds[ri]}\">{WebUtility.HtmlEncode(Lang.T("h_edit"))}</button>");
                    var tl = table.ToLowerInvariant();
                    if (tl == "journal" || tl == "commentary")
                        sb.Append($" <button class=\"insrowbtn ghost\" data-table=\"{WebUtility.HtmlEncode(table)}\" data-after=\"{result.RowIds[ri]}\" " +
                                  $"title=\"{WebUtility.HtmlEncode(Lang.T("h_insBelowTitle"))}\" style=\"font-size:12px;padding:2px 8px\">{WebUtility.HtmlEncode(Lang.T("h_insBelowBtn"))}</button>");
                    if (tl == "data" || tl == "journal" || tl == "commentary")
                        sb.Append($" <button class=\"delrowbtn ghost\" data-table=\"{WebUtility.HtmlEncode(table)}\" data-rowid=\"{result.RowIds[ri]}\" " +
                                  $"title=\"{WebUtility.HtmlEncode(Lang.T("h_delItemTitle"))}\" style=\"font-size:12px;padding:2px 8px\">{WebUtility.HtmlEncode(Lang.T("h_delItemBtn"))}</button>");
                    sb.Append("</td>");
                }
                sb.Append("</tr>");
            }
            sb.Append("</tbody></table>");
        }

        int prev = Math.Max(0, offset - pageSize);
        int next = offset + pageSize;
        sb.Append("<div id=\"pager\">");
        sb.Append($"<button data-table=\"{WebUtility.HtmlEncode(table)}\" data-offset=\"{prev}\"" +
                  $"{(offset <= 0 ? " disabled" : "")}>&#9664; Prev</button>");
        sb.Append($"<span>{offset + 1}–{offset + result.Rows.Count} / {result.Total}</span>");
        sb.Append($"<button data-table=\"{WebUtility.HtmlEncode(table)}\" data-offset=\"{next}\"" +
                  $"{(offset + result.Rows.Count >= result.Total ? " disabled" : "")}>Next &#9654;</button>");
        sb.Append("</div>");
        return sb.ToString();
    }

    private static string CellHtml(object? cell, int ctxBook = 0, int ctxChapter = 0, string? lang = null)
    {
        if (cell == null) return "<i style=\"color:#666\">NULL</i>";
        if (cell is byte[] bytes) return $"<i>[BLOB {bytes.Length} bytes]</i>";
        var s = cell.ToString() ?? "";
        if (s.Contains('<') && s.Contains('>'))
            return RefLinker.AutoLink(GbfConverter.FootnotesToLinks(s), ctxBook, ctxChapter, lang); // module HTML content — render as-is
        return RefLinker.AutoLink(WebUtility.HtmlEncode(s), ctxBook, ctxChapter, lang);
    }

    /// <summary>Content-only page for a single dictionary row (Strong popup).</summary>
    public static string EntryPage(ModuleReader m, string table, long rowId)
    {
        var sb = new StringBuilder();
        sb.Append(Head(m, $"{m.Description} — {table}"));
        sb.Append("<div id=\"content\" style=\"padding:16px 24px;max-width:900px;margin:0 auto\">");
        sb.Append(m.RowDataHtml(table, rowId));
        sb.Append("</div>");
        sb.Append(FootnoteScript);
        sb.Append(LinkScript);
        sb.Append(Tail());
        return sb.ToString();
    }

    /// <summary>Simple result list for Strong lookups; clicking opens the entry.</summary>
    public static string ResultsPage(ModuleReader m, string query, List<ModuleReader.SearchHit> hits)
    {
        var sb = new StringBuilder();
        sb.Append(Head(m, $"{m.Description} — {query}"));
        sb.Append("<div id=\"content\" style=\"padding:16px 24px;max-width:900px;margin:0 auto\">");
        sb.Append($"<h3 style=\"margin-top:0\">Strong {WebUtility.HtmlEncode(query)}" +
                  $" <span style=\"color:var(--muted);font-weight:normal;font-size:13px\">" +
                  WebUtility.HtmlEncode(Lang.T("h_resultsCount", hits.Count)) + "</span></h3>");
        if (hits.Count == 0)
        {
            sb.Append("<p style=\"color:var(--muted)\">" + WebUtility.HtmlEncode(Lang.T("h_dictNoResults")) + "</p>");
        }
        else
        {
            sb.Append("<ul style=\"list-style:none;padding:0;margin:0\">");
            foreach (var h in hits)
            {
                sb.Append($"<li style=\"margin:.15em 0\"><a class=\"rx\" href=\"#\" " +
                          $"data-table=\"{WebUtility.HtmlEncode(h.Table)}\" data-id=\"{h.Id}\">" +
                          $"{WebUtility.HtmlEncode(h.Label)}</a> <span style=\"color:var(--muted);font-size:12px\">" +
                          $"{WebUtility.HtmlEncode(h.Table)}</span></li>");
            }
            sb.Append("</ul>");
        }
        sb.Append("""
            <script>
            function send(o){ if(window.chrome&&chrome.webview) chrome.webview.postMessage(JSON.stringify(o)); }
            document.addEventListener('click',function(e){
                var a=e.target.closest('a.rx');
                if(a){ e.preventDefault();
                    send({action:'openentry',table:a.getAttribute('data-table'),id:parseInt(a.getAttribute('data-id')),win:1}); }
            });
            </script>
            """);
        if (m.IsBible)
            sb.Append("<script>var _bd=document.querySelector(\"details.tbl[data-table=\'Bible\']\");" +
                      "if(_bd){_bd.open=true;send({action:\"expand\",table:\"Bible\",offset:0});}</script>");
        sb.Append(Tail());
        return sb.ToString();
    }

    // ---------------- Fallbacks ----------------

    public static string InfoPage(string title, string message, bool backButton = false)
    {
        var btn = backButton
            ? "<div style=\"text-align:center;margin-top:24px\">" +
              "<button id=\"bk\" style=\"padding:8px 32px;font-size:14px;cursor:pointer\">" +
              WebUtility.HtmlEncode(Lang.T("k_ok")) + "</button></div>" +
              "<script>function send(o){if(window.chrome&&chrome.webview)" +
              "chrome.webview.postMessage(JSON.stringify(o));}" +
              "document.getElementById('bk').onclick=function(){send({action:'goback'});};</script>"
            : "";
        return """
            <!DOCTYPE html><html><head><meta charset="utf-8"><style>
            body{font-family:'Segoe UI','Malgun Gothic','Microsoft YaHei','Nirmala UI','Ebrima','Nyala',sans-serif;background:#1e1e1e;color:#ddd;
            display:flex;align-items:center;justify-content:center;height:100vh;margin:0}
            .box{max-width:720px;padding:24px;text-align:left}
            .box h2{text-align:center}
            .box p{white-space:pre-line;line-height:1.8;font-size:15px}</style></head>
            """ + BodyOpen + "<div class=\"box\">" +
            "<h2>" + WebUtility.HtmlEncode(title) + "</h2><p>" +
            WebUtility.HtmlEncode(message) + "</p>" + btn + "</div></body></html>";
    }

    public static string RawTextPage(string title, string text, bool rtl)
    {
        var dir = rtl ? " dir=\"rtl\"" : "";
        return "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>" +
               WebUtility.HtmlEncode(title) + "</title><style>" + ShellCss +
               "body{font-size:14px}</style></head>" + BodyOpen + "<pre class=\"raw\"" + dir + ">" +
               WebUtility.HtmlEncode(text) + "</pre></body></html>";
    }
}
