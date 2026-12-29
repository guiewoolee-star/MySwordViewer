using System.Diagnostics;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MySwordViewer;

public class MainForm : Form
{
    private const int PageSize = 200;

    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly ToolStrip _toolStrip = new();
    private readonly ToolStripStatusLabel _status = new("") { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly StatusStrip _statusStrip = new();

    private ModuleReader? _module;
    private string? _currentFile;
    private static string? _strongDictPath;
    private DictWindow? _dictWin;
    private (int Book, int Chapter, int Verse)? _pendingRef;
    private (string Table, long Id)? _pendingItem;
    private int _book = 1, _chapter = 1;
    private bool _ready;

    public MainForm(string[] args)
    {
        Text = "MySword Viewer";
        Width = 1100;
        Height = 750;
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;

        Html.LoadWordSwap();
        BuildToolbar();
        Controls.Add(_web);
        Controls.Add(_toolStrip);
        _statusStrip.Items.Add(_status);
        Controls.Add(_statusStrip);

        _web.CoreWebView2InitializationCompleted += OnWebReady;
        _web.WebMessageReceived += OnWebMessage;
        _web.Dock = DockStyle.Fill;

        DragEnter += OnDragEnter;
        DragDrop += OnDragDrop;

        Load += async (_, _) =>
        {
            await InitWebView();
            var file = args.FirstOrDefault(a => File.Exists(a));
            if (file != null) OpenFile(file);
            else ShowWelcome();
        };
    }

    private bool _suppressTheme;
    private ToolStripButton? _btnOpen, _btnDict, _btnAssoc, _btnPrint, _btnAbout;
    private ToolStripComboBox? _themeBox, _langBox;

    private void BuildToolbar()
    {
        _toolStrip.Items.Clear();
        _toolStrip.RenderMode = ToolStripRenderMode.System;
        _btnOpen = new ToolStripButton(Lang.T("t_open")) { DisplayStyle = ToolStripItemDisplayStyle.Text };
        _btnOpen.Click += (_, _) => OpenWithDialog();
        _themeBox = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
        _themeBox.Items.AddRange(new object[] { Lang.T("t_themeDark"), Lang.T("t_themeLight"), Lang.T("t_themeSepia") });
        _themeBox.SelectedIndex = Html.Theme switch { "light" => 1, "sepia" => 2, _ => 0 };
        _themeBox.SelectedIndexChanged += (_, _) => { if (!_suppressTheme) ApplyTheme(_themeBox.SelectedIndex); };
        _btnDict = new ToolStripButton(Lang.T("t_dict")) { DisplayStyle = ToolStripItemDisplayStyle.Text };
        _btnDict.Click += (_, _) => PickStrongDictManually();
        _btnAssoc = new ToolStripButton(Lang.T("t_assoc")) { DisplayStyle = ToolStripItemDisplayStyle.Text };
        _btnAssoc.Click += (_, _) => RegisterFileAssociation();
        _btnPrint = new ToolStripButton(Lang.T("t_print")) { DisplayStyle = ToolStripItemDisplayStyle.Text };
        _btnPrint.Click += (_, _) => Print();
        _langBox = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
        foreach (var (_, label) in Lang.All) _langBox.Items.Add(label);
        _langBox.SelectedIndex = Lang.Current;
        _langBox.ToolTipText = Lang.T("t_lang");
        _langBox.SelectedIndexChanged += (_, _) =>
        {
            if (_langBox.SelectedIndex < 0) return;
            Lang.Set(_langBox.SelectedIndex);
            ApplyLanguage();
        };
        _btnAbout = new ToolStripButton(Lang.T("t_about")) { DisplayStyle = ToolStripItemDisplayStyle.Text };
        _btnAbout.Click += (_, _) => ShowWelcome();
        _toolStrip.Items.AddRange(new ToolStripItem[] { _btnOpen, _themeBox, _btnDict, _btnAssoc, _btnPrint, _langBox, _btnAbout });
    }

    private void ApplyLanguage()
    {
        if (_btnOpen != null) _btnOpen.Text = Lang.T("t_open");
        if (_btnDict != null) _btnDict.Text = Lang.T("t_dict");
        if (_btnAssoc != null) _btnAssoc.Text = Lang.T("t_assoc");
        if (_btnPrint != null) _btnPrint.Text = Lang.T("t_print");
        if (_btnAbout != null) _btnAbout.Text = Lang.T("t_about");
        if (_themeBox != null)
        {
            var sel = _themeBox.SelectedIndex;
            _suppressTheme = true;
            _themeBox.Items.Clear();
            _themeBox.Items.AddRange(new object[] { Lang.T("t_themeDark"), Lang.T("t_themeLight"), Lang.T("t_themeSepia") });
            _themeBox.SelectedIndex = sel >= 0 ? sel : 0;
            _suppressTheme = false;
        }
        if (_langBox != null) _langBox.ToolTipText = Lang.T("t_lang");
        if (_printForm != null && !_printForm.IsDisposed) _printForm.ApplyLanguage();
        if (_currentFile != null) { _module?.Dispose(); _module = null; OpenFile(_currentFile); }
        else if (_ready) ShowWelcome();
    }

    private void ApplyTheme(int index)
    {
        Html.Theme = index switch { 1 => "light", 2 => "sepia", _ => "dark" };
        if (_module != null && _currentFile != null)
        {
            _module.Dispose();
            _module = null;
            try { OpenFileCore(_currentFile); }
            catch (Exception ex) { _status.Text = Lang.T("s_themeErr", ex.Message); }
        }
        else if (_ready)
        {
            Navigate(Html.InfoPage("MySword Viewer", Lang.T("w_openFileHint")));
        }
    }

    private PrintForm? _printForm;

    private async void Print()
    {
        var core = _web.CoreWebView2;
        if (core == null) { _status.Text = Lang.T("s_webviewNotReady"); return; }
        try
        {
            // Grab the rendered DOM and show it in a dedicated preview window
            // so the content is readable at full size before printing.
            var json = await core.ExecuteScriptAsync("document.documentElement.outerHTML");
            var html = JsonSerializer.Deserialize<string>(json);
            if (string.IsNullOrEmpty(html)) { _status.Text = Lang.T("s_noPrintContent"); return; }
            ShowPrintPreview(html);
        }
        catch (Exception ex)
        {
            _status.Text = Lang.T("s_printErr", ex.Message);
        }
    }

    private void ShowPrintPreview(string html)
    {
        if (_printForm == null || _printForm.IsDisposed)
        {
            _printForm = new PrintForm();
            _printForm.Show(this);
        }
        else if (!_printForm.Visible) _printForm.Show();
        _printForm.BringToFront();
        _printForm.LoadHtml(html);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.P)) { Print(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private async Task InitWebView()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync();
            await _web.EnsureCoreWebView2Async(env);
            HookExternalLinks(_web.CoreWebView2!, this);
            _ready = true;
        }
        catch (Exception ex)
        {
            _status.Text = Lang.T("s_webviewInitFail");
            var msg = ex.Message ?? "";
            var dll = msg.Contains("dll", StringComparison.OrdinalIgnoreCase);
            var hint = dll
                ? Lang.T("w_initDllHint")
                : Lang.T("w_initRuntimeHint");
            MessageBox.Show(
                Lang.T("w_webviewFail") + "\n\n" + msg + hint,
                "MySword Viewer", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>External http(s) links open in the default browser and the
    /// app steps aside (minimizes) so the page is readable.</summary>
    internal static void HookExternalLinks(CoreWebView2 core, Form owner)
    {
        void OpenExternal(string uri)
        {
            if (!Uri.TryCreate(uri, UriKind.Absolute, out var u) ||
                (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps))
                return;
            try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
            catch { }
            if (owner.WindowState != FormWindowState.Minimized)
                owner.WindowState = FormWindowState.Minimized;
        }
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true; // never host a second WebView2 window
            OpenExternal(e.Uri);
        };
        core.NavigationStarting += (_, e) =>
        {
            // Pages are NavigateToString (about:blank); any real http(s)
            // navigation is an in-content link — send it to the browser.
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) &&
                (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
            {
                e.Cancel = true;
                OpenExternal(e.Uri);
            }
        };
    }

    private void OnWebReady(object? sender, CoreWebView2InitializationCompletedEventArgs e)
    {
        if (!e.IsSuccess)
            _status.Text = Lang.T("s_webviewInitFail") + ": " + e.InitializationException?.Message;
    }

    private void ShowWelcome()
    {
        Navigate(Html.InfoPage("MySword Viewer",
            Lang.T("w_welcome") +
            $"\n\n{Lang.T("w_authorLine")}" +
            $"\n{Lang.T("w_version", Application.ProductVersion)}"));
        Text = "MySword Viewer";
        _status.Text = Lang.T("w_fileSel");
    }

    private void OpenWithDialog()
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "MySword modules (*.mybible)|*.mybible|All files (*.*)|*.*",
            Title = Lang.T("s_openDlg")
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) OpenFile(dlg.FileName);
    }

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy;
    }

    private void OnDragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            OpenFile(files[0]);
    }

    // ---------------- File loading ----------------

    private void OpenFile(string path)
    {
        _status.Text = Lang.T("s_opening", path);
        _module?.Dispose();
        _module = null;
        _currentFile = path;

        try
        {
            OpenFileCore(path);
        }
        catch (Exception ex)
        {
            _status.Text = Lang.T("s_error", ex.Message);
            Navigate(Html.InfoPage(Lang.T("w_errTitle"),
                $"{Path.GetFileName(path)}\n\n{ex.GetType().Name}: {ex.Message}"));
        }
    }

    private void OpenFileCore(string path, string? autoQuery = null, string? autoItem = null)
    {
        var module = ModuleReader.Open(path);
        if (module == null)
        {
            // Not a SQLite module — show raw text if readable.
            ShowRawFile(path);
            return;
        }
        _module = module;

        var title = module.Description.Length > 0 ? module.Description : Path.GetFileName(path);
        Text = $"MySword Viewer — {title}";
        _status.Text = $"{Path.GetFileName(path)} · {Lang.T("s_type")}: {module.ModuleType.ToUpperInvariant()}";

        if (module.IsBible && _pendingItem == null)
        {
            var books = module.BibleBooks();
            if (books.Count == 0) { ShowModuleTables(module); return; }
            _book = books.Contains(_book) ? _book : books[0];
            var chapters = module.BibleChapters(_book);
            if (chapters.Count == 0) { ShowModuleTables(module); return; }
            _chapter = chapters.Contains(_chapter) ? _chapter : chapters[0];
            if (_pendingRef is { } pr)
            {
                _pendingRef = null;
                var pb = books.Contains(pr.Book) ? pr.Book : _book;
                var pchs = module.BibleChapters(pb);
                var pc = pchs.Contains(pr.Chapter) ? pr.Chapter : _chapter;
                var pmv = module.ModuleVerseFor(pb, pc, pr.Verse);
                _book = pb; _chapter = pc;
                Navigate(Html.BiblePage(module, pb, pc, books, pchs, pmv));
            }
            else
            {
                Navigate(Html.BiblePage(module, _book, _chapter, books, chapters));
            }
            MaybeOfferVerseMarkers(module, path);
            EnsureGermanVerseRules(module, path);
        }
        else
        {
            var ai = autoItem;
            if (ai == null && _pendingItem is { } pi)
            {
                ai = pi.Table + "|" + pi.Id;
            }
            _pendingItem = null;
            _pendingRef = null;
            ShowModuleTables(module, autoQuery, ai);
        }
    }

    /// <summary>For German Bible modules, makes sure Details.VerseRules
    /// carries the HERRN/HERR small-caps rules — appending missing ones and
    /// creating the field when absent.</summary>
    private void EnsureGermanVerseRules(ModuleReader module, string path)
    {
        try
        {
            if (!path.EndsWith(".bbl.mybible", StringComparison.OrdinalIgnoreCase))
                return;
            if (!GermanVerseRules.IsGerman(module)) return;
            var berr = EnsureBackup();
            if (berr != null) return;
            GermanVerseRules.Ensure(module);
        }
        catch { }
    }

    /// <summary>When a Bible module's verse numbering differs from the
    /// standard versification and it carries no markers, offer to insert
    /// invisible &lt;VS&gt; markers by aligning against a folder Bible.</summary>
    private void MaybeOfferVerseMarkers(ModuleReader module, string path)
    {
        try
        {
            if (!path.EndsWith(".bbl.mybible", StringComparison.OrdinalIgnoreCase))
                return;
            var scan = VerseMarker.Scan(module);
            if (scan.HasMarkers || !scan.Renumbered) return;
            if (VerseMarker.IsDismissed(path)) return;
            var r = MessageBox.Show(this,
                Lang.T("s_versePrompt", scan.Shifted.Count),
                Lang.T("s_versePromptTitle"),
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) { VerseMarker.Dismiss(path); return; }
            if (r == DialogResult.No) return;
            var berr = EnsureBackup();
            if (berr != null) { _status.Text = berr; return; }
            _status.Text = Lang.T("s_verseWorking");
            var n = VerseMarker.AutoInsert(module,
                Path.GetDirectoryName(Path.GetFullPath(path)) ?? "",
                s => _status.Text = s);
            module.ResetVerseMaps();
            if (n > 0)
            {
                _status.Text = Lang.T("s_verseDone", n);
                if (ReferenceEquals(_module, module) && _module.IsBible)
                {
                    var books = _module.BibleBooks();
                    var chapters = _module.BibleChapters(_book);
                    Navigate(Html.BiblePage(_module, _book, _chapter, books, chapters));
                }
            }
            else _status.Text = Lang.T("s_verseFail");
        }
        catch { }
    }

    private void HandleWordSwap(JsonElement root)
    {
        var which = root.TryGetProperty("which", out var w) ? w.GetString() : null;
        var on = root.TryGetProperty("on", out var o) && o.GetBoolean();
        var page = root.TryGetProperty("page", out var p) ? p.GetString() : null;
        var permanent = root.TryGetProperty("permanent", out var pm) && pm.GetBoolean();
        if (on && permanent && _module != null && _module.IsBible)
        {
            // Checkbox confirmed: rewrite the words in the file itself.
            // The display swap must then stay off or it would swap them back.
            var otSwap = which != "nt";
            var ntSwap = which != "ot";
            try
            {
                var berr = EnsureBackup();
                if (berr != null) { _status.Text = berr; return; }
                var err = _module.SwapBibleWords(otSwap, ntSwap);
                if (err != null) { _status.Text = Lang.T("s_swapErr", err); return; }
                if (otSwap) Html.WordSwapOT = false;
                if (ntSwap) Html.WordSwapNT = false;
                Html.SaveWordSwap();
                var stats = _module.LastSwapVerses == 0
                    ? Lang.T("h_swapAllNone")
                    : Lang.T("h_swapAllDone", _module.LastSwapVerses, _module.LastSwapReplacements);
                stats += " " + Lang.T("s_backup", Path.GetFileName(_backupPath));
                _status.Text = stats;
                PostJson(new { action = "notice", msg = stats });
                if (_currentFile != null) OpenFileCore(_currentFile);
            }
            catch (Exception ex) { _status.Text = Lang.T("s_swapErr", ex.Message); }
            return;
        }
        if (which == "ot") Html.WordSwapOT = on;
        else if (which == "nt") Html.WordSwapNT = on;
        else { Html.WordSwapOT = on; Html.WordSwapNT = on; }
        Html.SaveWordSwap();
        // Re-render only when toggled on the Bible reading page; the shell
        // keeps its own checkbox state and applies the swap on next render.
        if (page == "read" && _module != null && _module.IsBible) HandleReadMode();
    }

    private void HandleSwapAll(JsonElement root)
    {
        if (_module == null || !_module.IsBible || !_module.IsKoreanBible) return;
        var ot = root.TryGetProperty("ot", out var otEl) && otEl.GetBoolean();
        var nt = root.TryGetProperty("nt", out var ntEl) && ntEl.GetBoolean();
        if (!ot && !nt)
        {
            PostJson(new { action = "notice", msg = Lang.T("h_swapAllNoneSel") });
            return;
        }
        try
        {
            var berr = EnsureBackup();
            if (berr != null) { _status.Text = berr; return; }
            var err = _module.SwapBibleWords(ot, nt);
            if (err != null) { _status.Text = Lang.T("s_swapErr", err); return; }
            var stats = _module.LastSwapVerses == 0
                ? Lang.T("h_swapAllNone")
                : Lang.T("h_swapAllDone", _module.LastSwapVerses, _module.LastSwapReplacements);
            stats += " " + Lang.T("s_backup", Path.GetFileName(_backupPath));
            _status.Text = stats;
            PostJson(new { action = "notice", msg = stats });
        }
        catch (Exception ex) { _status.Text = Lang.T("s_swapErr", ex.Message); }
    }

    private void HandleFrAll()
    {
        if (_module == null || !_module.IsBible) return;
        try
        {
            var berr = EnsureBackup();
            if (berr != null) { _status.Text = berr; return; }
            var err = _module.InsertFrTags();
            if (err != null) { _status.Text = Lang.T("s_frErr", err); return; }
            var stats = _module.LastFrVerses == 0
                ? Lang.T("h_frAllNone")
                : Lang.T("h_frAllDone", _module.LastFrVerses, _module.LastFrSegments);
            stats += " " + Lang.T("s_backup", Path.GetFileName(_backupPath));
            _status.Text = stats;
            PostJson(new { action = "notice", msg = stats });
        }
        catch (Exception ex) { _status.Text = Lang.T("s_frErr", ex.Message); }
    }

    private void HandleRefAll()
    {
        if (_module == null) return;
        try
        {
            var berr = EnsureBackup();
            if (berr != null) { _status.Text = berr; return; }
            var err = _module.InsertRefLinks();
            if (err != null) { _status.Text = Lang.T("s_refErr", err); return; }
            var stats = _module.LastRefCells == 0
                ? Lang.T("h_refAllNone")
                : Lang.T("h_refAllDone", _module.LastRefCells, _module.LastRefLinks);
            stats += " " + Lang.T("s_backup", Path.GetFileName(_backupPath));
            _status.Text = stats;
            PostJson(new { action = "notice", msg = stats });
        }
        catch (Exception ex) { _status.Text = Lang.T("s_refErr", ex.Message); }
    }

    private void HandleUnrefAll()
    {
        if (_module == null) return;
        try
        {
            var berr = EnsureBackup();
            if (berr != null) { _status.Text = berr; return; }
            var err = _module.RemoveRefLinks();
            if (err != null) { _status.Text = Lang.T("s_unlinkErr", err); return; }
            var stats = _module.LastRefCells == 0
                ? Lang.T("h_unlinkAllNone")
                : Lang.T("h_unlinkAllDone", _module.LastRefCells, _module.LastRefLinks);
            stats += " " + Lang.T("s_backup", Path.GetFileName(_backupPath));
            _status.Text = stats;
            PostJson(new { action = "notice", msg = stats });
        }
        catch (Exception ex) { _status.Text = Lang.T("s_unlinkErr", ex.Message); }
    }

    private void HandleFixRefAll()
    {
        if (_module == null) return;
        try
        {
            var berr = EnsureBackup();
            if (berr != null) { _status.Text = berr; return; }
            var err = _module.FixRefLinks();
            if (err != null) { _status.Text = Lang.T("s_fixErr", err); return; }
            var stats = _module.LastRefCells == 0
                ? Lang.T("h_fixAllNone")
                : Lang.T("h_fixAllDone", _module.LastRefCells, _module.LastRefLinks);
            stats += " " + Lang.T("s_backup", Path.GetFileName(_backupPath));
            _status.Text = stats;
            PostJson(new { action = "notice", msg = stats });
        }
        catch (Exception ex) { _status.Text = Lang.T("s_fixErr", ex.Message); }
    }

    private void HandleFrVerse(JsonElement root)
    {
        if (_module == null || !_module.IsBible) return;
        var table = root.GetProperty("table").GetString() ?? "";
        if (!table.Equals("Bible", StringComparison.OrdinalIgnoreCase)) return;
        var rowid = root.GetProperty("rowid").GetInt64();
        try
        {
            var berr = EnsureBackup();
            if (berr != null) { _status.Text = berr; return; }
            var err = _module.WrapVerseFr(rowid);
            if (err != null) { _status.Text = Lang.T("s_frErr", err); return; }
            if (_module.LastFrWasAlready)
            {
                PostJson(new { action = "notice", msg = Lang.T("h_frAlready") });
                return;
            }
            _status.Text = Lang.T("s_saved") + " " + Lang.T("s_backup", Path.GetFileName(_backupPath));
            PostJson(new { action = "itemhtml", html = _module.RowPageHtml("Bible", rowid) });
        }
        catch (Exception ex) { _status.Text = Lang.T("s_frErr", ex.Message); }
    }

    private void HandleReadMode()
    {
        if (_module == null || !_module.IsBible) return;
        var books = _module.BibleBooks();
        if (books.Count == 0) return;
        _book = books.Contains(_book) ? _book : books[0];
        var chapters = _module.BibleChapters(_book);
        if (chapters.Count == 0) return;
        _chapter = chapters.Contains(_chapter) ? _chapter : chapters[0];
        Navigate(Html.BiblePage(_module, _book, _chapter, books, chapters));
    }

    private void ShowModuleTables(ModuleReader module, string? autoQuery = null, string? autoItem = null)
    {
        var tables = module.TableNames();
        Navigate(Html.ModuleShellPage(module, tables, autoQuery, autoItem, module.IsBible));
        if (tables.Count > 0)
            DispatchTable(tables[0], 0);
    }

    private void ShowRawFile(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            // Try UTF-8, then UTF-16 LE/BE (BOM), then ANSI(949).
            string text;
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                text = System.Text.Encoding.Unicode.GetString(bytes);
            else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                text = System.Text.Encoding.BigEndianUnicode.GetString(bytes);
            else
                text = System.Text.Encoding.UTF8.GetString(bytes);

            Text = "MySword Viewer — " + Path.GetFileName(path);
            _status.Text = $"{Path.GetFileName(path)} · {Lang.T("s_textFile")}";
            Navigate(Html.RawTextPage(Path.GetFileName(path), text, false));
        }
        catch (Exception ex)
        {
            Navigate(Html.InfoPage(Lang.T("w_noOpen"), ex.Message));
        }
    }

    // ---------------- WebView2 message handling ----------------

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_module == null || !_ready) return;
        try
        {
            // Page posts a JSON string; WebMessageAsJson wraps it as a JSON string literal.
            using var outer = JsonDocument.Parse(e.WebMessageAsJson);
            string msg;
            JsonElement root;
            if (outer.RootElement.ValueKind == JsonValueKind.String)
            {
                msg = outer.RootElement.GetString() ?? "";
                using var inner = JsonDocument.Parse(msg);
                root = inner.RootElement.Clone();
            }
            else
            {
                root = outer.RootElement.Clone();
            }
            var action = root.TryGetProperty("action", out var a) ? a.GetString() : null;

            switch (action)
            {
                case "nav":
                    HandleNav(root);
                    break;
                case "ref":
                    HandleRef(root.GetProperty("ref").GetString());
                    break;
                case "table":
                    DispatchTable(root.GetProperty("name").GetString() ?? "", root.GetProperty("offset").GetInt32());
                    break;
                case "tables":
                    if (_module != null) ShowModuleTables(_module);
                    break;
                case "readmode":
                    HandleReadMode();
                    break;
                case "expand":
                    HandleExpand(root);
                    break;
                case "item":
                    HandleItem(root);
                    break;
                case "search":
                    HandleSearch(root);
                    break;
                case "edit":
                    HandleEdit(root);
                    break;
                case "rowedit":
                    HandleRowEdit(root);
                    break;
                case "newrow":
                    HandleNewRow(root);
                    break;
                case "addcol":
                    HandleAddCol(root);
                    break;
                case "addcolsave":
                    HandleAddColSave(root);
                    break;
                case "colmove":
                    HandleColMove(root);
                    break;
                case "coldel":
                    HandleColDel(root);
                    break;
                case "insert":
                    HandleInsert(root);
                    break;
                case "mkdata":
                    HandleMakeData();
                    break;
                case "dropdata":
                    HandleDropData();
                    break;
                case "delrow":
                    HandleDeleteRow(root);
                    break;
                case "goback":
                    HandleGoBack();
                    break;
                case "syncrefs":
                    HandleSyncRefs(root);
                    break;
                case "sortdict":
                    HandleSortDict(root);
                    break;
                case "save":
                    HandleSave(root);
                    break;
                case "strong":
                    HandleStrong(root.TryGetProperty("num", out var sn) ? sn.GetString() : null);
                    break;
                case "wordswap":
                    HandleWordSwap(root);
                    break;
                case "swapall":
                    HandleSwapAll(root);
                    break;
                case "frall":
                    HandleFrAll();
                    break;
                case "frverse":
                    HandleFrVerse(root);
                    break;
                case "refall":
                    HandleRefAll();
                    break;
                case "unrefl":
                    HandleUnrefAll();
                    break;
                case "fixrefl":
                    HandleFixRefAll();
                    break;
            }
        }
        catch { }
    }

    private void HandleNav(JsonElement root)
    {
        if (_module == null || !_module.IsBible) return;
        var books = _module.BibleBooks();
        var bookDelta = root.TryGetProperty("book", out var b) ? b.GetInt32() : 0;
        var chapterReq = root.TryGetProperty("chapter", out var c) ? c.GetInt32() : 0;

        int book, chapter;
        if (bookDelta == -1 || bookDelta == 1)
        {
            // prev/next chapter across book boundaries
            var chapters = _module.BibleChapters(_book);
            var idx = chapters.IndexOf(_chapter);
            var newIdx = idx + bookDelta;
            if (newIdx < 0)
            {
                var bi = books.IndexOf(_book);
                if (bi <= 0) return;
                book = books[bi - 1];
                var pc = _module.BibleChapters(book);
                chapter = pc.Count > 0 ? pc[^1] : 1;
            }
            else if (newIdx >= chapters.Count)
            {
                var bi = books.IndexOf(_book);
                if (bi < 0 || bi >= books.Count - 1) return;
                book = books[bi + 1];
                chapter = 1;
                if (!_module.BibleChapters(book).Contains(chapter))
                    chapter = _module.BibleChapters(book).FirstOrDefault();
            }
            else
            {
                book = _book;
                chapter = chapters[newIdx];
            }
        }
        else
        {
            book = bookDelta;
            chapter = chapterReq > 0 ? chapterReq : 1;
            if (!books.Contains(book)) book = books[0];
            var chs = _module.BibleChapters(book);
            if (!chs.Contains(chapter)) chapter = chs.Count > 0 ? chs[0] : 1;
        }

        _book = book;
        _chapter = chapter;
        var chapters2 = _module.BibleChapters(book);
        Navigate(Html.BiblePage(_module, book, chapter, books, chapters2));
    }

    private void HandleRef(string? reference)
    {
        if (_module == null || string.IsNullOrEmpty(reference)) return;
        var preferred = _module != null && _module.IsBible ? _currentFile : null;
        if (OpenRefInNewWindow(_currentFile, preferred, reference) == null)
            _status.Text = Lang.T("s_noBibleFolder");
    }

    /// <summary>Picks the .bbl.mybible in the same folder that contains
    /// <paramref name="book"/>, preferring the previously used module.</summary>
    internal static string? PickBiblePath(string? fromFile, string? preferred, int book)
    {
        if (fromFile == null) return null;
        var dir = Path.GetDirectoryName(Path.GetFullPath(fromFile));
        var bibles = dir != null && Directory.Exists(dir)
            ? Directory.GetFiles(dir, "*.bbl.mybible") : Array.Empty<string>();
        var candidates = new List<string>();
        if (preferred != null && File.Exists(preferred)) candidates.Add(preferred);
        if (fromFile.EndsWith(".bbl.mybible", StringComparison.OrdinalIgnoreCase) &&
            File.Exists(fromFile))
            candidates.Add(fromFile);
        candidates.AddRange(bibles);
        foreach (var p in candidates.Distinct())
        {
            var bm = ModuleReader.Open(p);
            if (bm == null || !bm.IsBible) { bm?.Dispose(); continue; }
            if (bm.BibleBooks().Contains(book)) { bm.Dispose(); return p; }
            bm.Dispose();
        }
        return bibles.FirstOrDefault();
    }

    /// <summary>Opens a scripture reference in a new viewer window on the
    /// best-matching Bible module. Returns the new window, or null.</summary>
    internal static MainForm? OpenRefInNewWindow(string? fromFile, string? preferred,
        string reference)
    {
        if (!RefLinker.TryParseRefVerse(reference, out var book, out var chapter, out var verse))
            return null;
        var path = PickBiblePath(fromFile, preferred, book);
        if (path == null) return null;
        return OpenModuleInNewWindow(path, book, chapter, verse);
    }

    /// <summary>Opens a module in a new viewer window, optionally jumping to a
    /// Bible reference (book/chapter/verse) or a table row (table/itemId).</summary>
    internal static MainForm OpenModuleInNewWindow(string path, int book = 0,
        int chapter = 0, int verse = 0, string? table = null, long itemId = 0)
    {
        var w = new MainForm(new[] { path });
        if (book > 0) w._pendingRef = (book, chapter, verse);
        if (table != null) w._pendingItem = (table, itemId);
        w.Show();
        w.Activate();
        return w;
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private void PostJson(object payload)
    {
        if (_web.CoreWebView2 == null) return;
        _web.CoreWebView2.PostWebMessageAsString(JsonSerializer.Serialize(payload, JsonOpts));
    }

    private void HandleExpand(JsonElement root)
    {
        if (_module == null) return;
        var table = root.GetProperty("table").GetString() ?? "";
        var offset = root.TryGetProperty("offset", out var o) ? o.GetInt32() : 0;
        try
        {
            var res = _module.ExpandTable(table, offset);
            PostJson(new { action = "expanded", table, offset, nodes = res.Nodes, total = res.Total, hasMore = res.HasMore });
        }
        catch (Exception ex) { _status.Text = Lang.T("s_expandErr", ex.Message); }
    }

    private void HandleItem(JsonElement root)
    {
        if (_module == null || _currentFile == null) return;
        var table = root.GetProperty("table").GetString() ?? "";
        var id = root.GetProperty("id").GetInt64();
        // Sidebar/book links request a separate window (win=1); in-place
        // callers (cancel, post-save refresh) keep the current view.
        if (root.TryGetProperty("win", out var wn) && wn.GetBoolean())
        {
            OpenModuleInNewWindow(_currentFile, table: table, itemId: id);
            return;
        }
        try
        {
            PostJson(new { action = "itemhtml", html = _module.RowPageHtml(table, id) });
        }
        catch (Exception ex) { _status.Text = Lang.T("s_itemErr", ex.Message); }
    }

    /// <summary>Opens a local .dct.mybible dictionary module and searches for a Strong number.</summary>
    private void HandleStrong(string? num)
    {
        if (_module == null || string.IsNullOrEmpty(num) || _currentFile == null) return;
        if (!OpenStrongFrom(_currentFile, num))
            _status.Text = Lang.T("s_strongNoDict", num);
    }

    /// <summary>Opens a Strong-number lookup in a NEW dictionary window.
    /// Shared with DictWindow so links inside dictionary entries work too.</summary>
    internal static bool OpenStrongFrom(string? fromFile, string? num)
    {
        if (fromFile == null || string.IsNullOrEmpty(num)) return false;
        var dir = Path.GetDirectoryName(Path.GetFullPath(fromFile));
        var dicts = dir != null && Directory.Exists(dir)
            ? Directory.GetFiles(dir, "*.dct.mybible") : Array.Empty<string>();
        if (dicts.Length == 0) return false;

        string pick;
        if (_strongDictPath != null && File.Exists(_strongDictPath))
        {
            pick = _strongDictPath;
        }
        else if (dicts.Length == 1)
        {
            pick = dicts[0];
        }
        else
        {
            var sel = PickDictionary(dicts, Lang.T("s_pickDictTitle", num), null,
                Form.ActiveForm);
            if (sel == null) return false;
            pick = sel;
        }
        _strongDictPath = pick;

        // Content-only popup: single exact match opens the entry,
        // otherwise a simple result list is shown.
        string? entryTable = null;
        long entryId = 0;
        try
        {
            using var probe = ModuleReader.Open(pick);
            if (probe != null)
            {
                var hits = probe.SearchItems(num, 30);
                if (hits.Count == 0)
                {
                    var digits = num.Length > 1 && (num[0] == 'H' || num[0] == 'G')
                        ? num[1..] : num;
                    hits = probe.SearchItems(digits, 30);
                }
                var exact = hits.Where(h => StrongLabelMatches(h.Label, num)).ToList();
                var only = exact.Count == 1 ? exact[0]
                         : hits.Count == 1 ? hits[0] : null;
                if (only != null)
                {
                    entryTable = only.Table;
                    entryId = only.Id;
                }
            }
        }
        catch { }

        var w = new DictWindow();
        w.Show(Form.ActiveForm);
        if (entryTable != null) w.LoadEntry(pick, entryTable, entryId);
        else w.LoadResults(pick, num);
        return true;
    }

    /// <summary>Toolbar "사전 지정": choose which .dct.mybible to use for Strong lookups.</summary>
    private void PickStrongDictManually()
    {
        if (_currentFile == null) { _status.Text = Lang.T("s_openFirst"); return; }
        var dir = Path.GetDirectoryName(Path.GetFullPath(_currentFile));
        var dicts = dir != null && Directory.Exists(dir)
            ? Directory.GetFiles(dir, "*.dct.mybible") : Array.Empty<string>();
        if (dicts.Length == 0)
        {
            _status.Text = Lang.T("s_noDictFolder");
            return;
        }
        var pick = PickDictionary(dicts, Lang.T("s_pickDictTitle2"), _strongDictPath, this);
        if (pick == null) return;
        _strongDictPath = pick;
        _status.Text = Lang.T("s_dictAssigned", Path.GetFileName(pick));
        ShowDictWindow(pick, null, null);
    }

    private void ShowDictWindow(string path, string? autoQuery, string? autoItem)
    {
        if (_dictWin == null || _dictWin.IsDisposed)
        {
            _dictWin = new DictWindow();
            _dictWin.Show(this);
        }
        else if (!_dictWin.Visible) _dictWin.Show();
        _dictWin.BringToFront();
        _dictWin.LoadModule(path, autoQuery, autoItem);
    }

    /// <summary>Shows a picker listing every .dct.mybible module in the folder.</summary>
    private static string? PickDictionary(string[] dicts, string title, string? preselect,
        IWin32Window? owner = null)
    {
        var form = new Form
        {
            Text = title,
            ClientSize = new Size(480, 380),
            StartPosition = FormStartPosition.Manual,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false,
        };
        // Center inside the visible working area so the dialog can never
        // open partially off-screen.
        var wa = Screen.FromControl(owner as Control ?? new Control()).WorkingArea;
        form.Location = new Point(
            wa.Left + (wa.Width - form.Width) / 2,
            wa.Top + (wa.Height - form.Height) / 2);
        var lb = new ListBox { Dock = DockStyle.Fill };
        var paths = new List<string>();
        foreach (var f in dicts.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            var desc = Path.GetFileNameWithoutExtension(f);
            try
            {
                using var probe = ModuleReader.Open(f);
                if (probe != null && probe.Description.Length > 0)
                    desc = probe.Description;
            }
            catch { }
            paths.Add(f);
            lb.Items.Add($"{desc}  ({Path.GetFileName(f)})");
        }
        var preIdx = preselect != null ? paths.FindIndex(p =>
            string.Equals(p, preselect, StringComparison.OrdinalIgnoreCase)) : -1;
        if (preIdx >= 0) lb.SelectedIndex = preIdx;
        else
            for (int i = 0; i < paths.Count; i++)
                if (Path.GetFileName(paths[i]).Contains("strong", StringComparison.OrdinalIgnoreCase))
                { lb.SelectedIndex = i; break; }
        var ok = new Button { Text = Lang.T("k_ok"), DialogResult = DialogResult.OK, Width = 110, Height = 38 };
        var cancel = new Button { Text = Lang.T("k_cancel"), DialogResult = DialogResult.Cancel, Width = 110, Height = 38 };
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(0, 12, 12, 12),
        };
        flow.Controls.Add(ok);
        flow.Controls.Add(cancel);
        var bar = new Panel { Dock = DockStyle.Bottom, Height = 68 };
        bar.Controls.Add(flow);
        // Bottom spacer lifts the buttons ~5mm off the window edge.
        var spacer = new Panel { Dock = DockStyle.Bottom, Height = 20 };
        form.Controls.Add(lb); form.Controls.Add(bar); form.Controls.Add(spacer);
        form.AcceptButton = ok; form.CancelButton = cancel;

        string? result = null;
        if (form.ShowDialog(owner) == DialogResult.OK && lb.SelectedIndex >= 0)
            result = paths[lb.SelectedIndex];
        form.Dispose();
        return result;
    }

    /// <summary>True when a dictionary label is exactly the Strong token or starts with it
    /// followed by a non-digit (so H430 doesn't match H4300).</summary>
    private static bool StrongLabelMatches(string label, string token)
    {
        var l = label.Trim().ToUpperInvariant();
        var t = token.Trim().ToUpperInvariant();
        if (l == t) return true;
        return l.Length > t.Length && l.StartsWith(t) && !char.IsDigit(l[t.Length]);
    }

    private void HandleSearch(JsonElement root)
    {
        if (_module == null) return;
        var q = root.TryGetProperty("q", out var qq) ? qq.GetString() ?? "" : "";
        try
        {
            PostJson(new { action = "searchres", results = _module.SearchGrouped(q) });
        }
        catch (Exception ex) { _status.Text = Lang.T("s_searchErr", ex.Message); }
    }

    private string? _backupPath;

    private void HandleEdit(JsonElement root)
    {
        if (_module == null) return;
        var table = root.GetProperty("table").GetString() ?? "";
        var rowid = root.GetProperty("rowid").GetInt64();
        try
        {
            PostJson(new { action = "editdata", table, rowid,
                           row = _module.RowEditData(table, rowid) });
        }
        catch (Exception ex) { _status.Text = Lang.T("s_editErr", ex.Message); }
    }

    private void HandleRowEdit(JsonElement root)
    {
        if (_module == null) return;
        var table = root.GetProperty("table").GetString() ?? "";
        var rowid = root.GetProperty("rowid").GetInt64();
        try
        {
            PostJson(new { action = "rowedithtml", table, rowid,
                           html = _module.EditRowHtml(table, rowid) });
        }
        catch (Exception ex) { _status.Text = Lang.T("s_editErr", ex.Message); }
    }

    private static Dictionary<string, ModuleReader.RowFieldUpdate> ParseFields(JsonElement root)
    {
        var sets = new Dictionary<string, ModuleReader.RowFieldUpdate>();
        if (root.TryGetProperty("fields", out var f) && f.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in f.EnumerateObject())
            {
                string? val = null; var isNull = false; var isBlob = false;
                if (p.Value.ValueKind == JsonValueKind.Object)
                {
                    if (p.Value.TryGetProperty("v", out var v) && v.ValueKind == JsonValueKind.String)
                        val = v.GetString();
                    if (p.Value.TryGetProperty("null", out var n)) isNull = n.GetBoolean();
                    if (p.Value.TryGetProperty("blob", out var bl)) isBlob = bl.GetBoolean();
                }
                sets[p.Name] = new ModuleReader.RowFieldUpdate(val, isNull, isBlob);
            }
        }
        return sets;
    }

    private string? EnsureBackup()
    {
        if (_module == null || _currentFile == null) return Lang.T("s_noModule");
        // Some downloaded modules carry the ReadOnly attribute, which makes
        // every SQLite write fail. The user explicitly asked to edit, so
        // clear it before the first backup/write.
        try
        {
            var attr = File.GetAttributes(_currentFile);
            if ((attr & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(_currentFile, attr & ~FileAttributes.ReadOnly);
        }
        catch { }
        if (_backupPath == null)
        {
            _backupPath = _currentFile + ".bak";
            if (!File.Exists(_backupPath))
                File.Copy(_currentFile, _backupPath);
        }
        return null;
    }

    private void HandleNewRow(JsonElement root)
    {
        if (_module == null) return;
        var table = root.GetProperty("table").GetString() ?? "";
        var after = root.TryGetProperty("after", out var a) && a.ValueKind == JsonValueKind.Number
            ? a.GetInt64() : 0;
        try
        {
            PostJson(new { action = "newrowhtml", table, after,
                           html = _module.NewRowHtml(table, after) });
        }
        catch (Exception ex) { _status.Text = Lang.T("s_newRowErr", ex.Message); }
    }

    private void HandleAddCol(JsonElement root)
    {
        if (_module == null) return;
        var table = root.GetProperty("table").GetString() ?? "";
        try
        {
            PostJson(new { action = "addcolhtml", table,
                           html = _module.AddColumnHtml(table) });
        }
        catch (Exception ex) { _status.Text = Lang.T("s_colAddErr", ex.Message); }
    }

    private void HandleAddColSave(JsonElement root)
    {
        if (_module == null) return;
        var table = root.GetProperty("table").GetString() ?? "";
        var name = root.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
        var type = root.TryGetProperty("type", out var t) ? t.GetString() ?? "TEXT" : "TEXT";
        try
        {
            var berr = EnsureBackup();
            if (berr != null) { PostJson(new { action = "saveerr", msg = berr }); return; }
            var err = _module.AddColumn(table, name, type);
            if (err != null)
            {
                PostJson(new { action = "saveerr", msg = err });
                return;
            }
            _status.Text = Lang.T("h_colAdded") + " " + Lang.T("s_backup", Path.GetFileName(_backupPath));
            DispatchTable(table, 0);
        }
        catch (Exception ex)
        {
            PostJson(new { action = "saveerr", msg = ex.Message });
        }
    }

    private void HandleColMove(JsonElement root)
    {
        if (_module == null) return;
        var table = root.GetProperty("table").GetString() ?? "";
        var name = root.GetProperty("name").GetString() ?? "";
        var dir = root.TryGetProperty("dir", out var d) && d.ValueKind == JsonValueKind.Number
            ? d.GetInt32() : 0;
        try
        {
            var berr = EnsureBackup();
            if (berr != null) { PostJson(new { action = "saveerr", msg = berr }); return; }
            var err = _module.MoveColumn(table, name, dir);
            if (err != null)
            {
                PostJson(new { action = "saveerr", msg = err });
                return;
            }
            _status.Text = Lang.T("h_colMoved") + " " + Lang.T("s_backup", Path.GetFileName(_backupPath));
            DispatchTable(table, 0);
        }
        catch (Exception ex)
        {
            PostJson(new { action = "saveerr", msg = ex.Message });
        }
    }

    private void HandleColDel(JsonElement root)
    {
        if (_module == null) return;
        var table = root.GetProperty("table").GetString() ?? "";
        var name = root.GetProperty("name").GetString() ?? "";
        try
        {
            var berr = EnsureBackup();
            if (berr != null) { PostJson(new { action = "saveerr", msg = berr }); return; }
            var err = _module.DropColumn(table, name);
            if (err != null)
            {
                PostJson(new { action = "saveerr", msg = err });
                return;
            }
            _status.Text = Lang.T("h_colDeleted") + " " + Lang.T("s_backup", Path.GetFileName(_backupPath));
            DispatchTable(table, 0);
        }
        catch (Exception ex)
        {
            PostJson(new { action = "saveerr", msg = ex.Message });
        }
    }

    private void HandleInsert(JsonElement root)
    {
        if (_module == null) return;
        var table = root.GetProperty("table").GetString() ?? "";
        var sets = ParseFields(root);
        var after = root.TryGetProperty("after", out var a) && a.ValueKind == JsonValueKind.Number
            ? a.GetInt64() : 0;
        try
        {
            var berr = EnsureBackup();
            if (berr != null) { PostJson(new { action = "saveerr", msg = berr }); return; }
            var err = _module.InsertRow(table, sets, after);
            if (err != null)
            {
                PostJson(new { action = "saveerr", msg = err });
                return;
            }
            _status.Text = Lang.T("s_rowAdded") + " " + Lang.T("s_backup", Path.GetFileName(_backupPath));
            DispatchTable(table, 0);
        }
        catch (Exception ex)
        {
            PostJson(new { action = "saveerr", msg = ex.Message });
        }
    }

    private void HandleMakeData()
    {
        if (_module == null) return;
        try
        {
            if (_module.EnsureDataTable())
            {
                _status.Text = Lang.T("s_dictTableCreated");
                if (_currentFile != null) OpenFileCore(_currentFile);
            }
        }
        catch (Exception ex) { _status.Text = Lang.T("s_mkdataErr", ex.Message); }
    }

    private void HandleDropData()
    {
        if (_module == null || _currentFile == null) return;
        try
        {
            var berr = EnsureBackup();
            if (berr != null) { _status.Text = berr; return; }
            var err = _module.DropDataTable();
            if (err != null) { _status.Text = Lang.T("s_dictTableDropErr", err); return; }
            _status.Text = Lang.T("s_dictTableDropped") + " " + Lang.T("s_backup", Path.GetFileName(_backupPath));
            OpenFileCore(_currentFile);
        }
        catch (Exception ex) { _status.Text = Lang.T("s_dictTableDropErr", ex.Message); }
    }

    private void HandleDeleteRow(JsonElement root)
    {
        if (_module == null) return;
        var table = root.GetProperty("table").GetString() ?? "";
        var rowid = root.GetProperty("rowid").GetInt64();
        try
        {
            var berr = EnsureBackup();
            if (berr != null) { PostJson(new { action = "saveerr", msg = berr }); return; }
            var err = _module.DeleteRow(table, rowid);
            if (err != null)
            {
                PostJson(new { action = "saveerr", msg = err });
                return;
            }
            _status.Text = Lang.T("s_rowDeleted") + " " + Lang.T("s_backup", Path.GetFileName(_backupPath));
            var off = root.TryGetProperty("offset", out var offEl) ? offEl.GetInt32() : 0;
            DispatchTable(table, off);
        }
        catch (Exception ex)
        {
            PostJson(new { action = "saveerr", msg = ex.Message });
        }
    }

    private void HandleSortDict(JsonElement root)
    {
        if (_module == null) return;
        var table = root.GetProperty("table").GetString() ?? "";
        try
        {
            var isBible = table.Equals("Bible", StringComparison.OrdinalIgnoreCase);
            var isCmt = table.Equals("commentary", StringComparison.OrdinalIgnoreCase);
            if (isBible || isCmt)
            {
                var already = isBible ? _module.IsBibleSorted() : _module.IsCommentarySorted();
                if (already)
                {
                    PostJson(new { action = "notice", msg = Lang.T("h_alreadySorted") });
                    return;
                }
                var berr = EnsureBackup();
                if (berr != null) { _status.Text = berr; return; }
                var serr = isBible ? _module.SortBibleTable() : _module.SortCommentaryTable();
                if (serr != null) { _status.Text = Lang.T("s_sortErr", serr); return; }
                _status.Text = Lang.T("s_sorted") + " " + Lang.T("s_backup", Path.GetFileName(_backupPath));
                if (_currentFile != null) OpenFileCore(_currentFile);
                return;
            }
            var werr = EnsureBackup();
            if (werr != null) { _status.Text = werr; return; }
            var err = _module.SortRowsByWord(table);
            if (err != null) { _status.Text = Lang.T("s_sortErr", err); return; }
            _status.Text = Lang.T("s_sorted") + " " + Lang.T("s_backup", Path.GetFileName(_backupPath));
            DispatchTable(table, 0);
        }
        catch (Exception ex) { _status.Text = Lang.T("s_sortErr", ex.Message); }
    }

    private void HandleSyncRefs(JsonElement root)
    {
        if (_module == null) return;
        var table = root.GetProperty("table").GetString() ?? "";
        if (!table.Equals("commentary", StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            var berr = EnsureBackup();
            if (berr != null) { _status.Text = berr; return; }
            var syncErr = _module.SyncCommentaryRefs();
            if (syncErr != null) { _status.Text = Lang.T("s_syncErr", syncErr); return; }
            var stats = Lang.T("s_syncDone", _module.LastSyncUpdated, _module.LastSyncSplit,
                _module.LastSyncSplitParts, _module.LastSyncUnchanged, _module.LastSyncSkipped);
            _status.Text = stats + " " + Lang.T("s_backup", Path.GetFileName(_backupPath));
            PostJson(new { action = "notice", msg = stats });
            if (!_module.IsCommentarySorted())
            {
                var serr = _module.SortCommentaryTable();
                stats += serr == null ? "\n" + Lang.T("s_syncThenSorted") : "\n" + Lang.T("s_sortErr", serr);
                PostJson(new { action = "notice", msg = stats });
                if (_currentFile != null) { OpenFileCore(_currentFile); return; }
            }
            DispatchTable(table, 0);
        }
        catch (Exception ex) { _status.Text = Lang.T("s_syncErr", ex.Message); }
    }

    private void HandleSave(JsonElement root)
    {
        if (_module == null || _currentFile == null) return;
        var table = root.GetProperty("table").GetString() ?? "";
        var rowid = root.GetProperty("rowid").GetInt64();
        var sets = ParseFields(root);
        try
        {
            var berr = EnsureBackup();
            if (berr != null) { PostJson(new { action = "saveerr", msg = berr }); return; }
            var err = _module.UpdateRow(table, rowid, sets);
            if (err != null)
            {
                PostJson(new { action = "saveerr", msg = err });
                return;
            }
            _status.Text = Lang.T("s_saved") + " " + Lang.T("s_backup", Path.GetFileName(_backupPath));
            // Refresh: JS sends the table context back is not available here,
            // so ask the page to reload via a synthetic table message is not
            // possible; instead re-dispatch using last known table/offset.
            var ctx = root.TryGetProperty("ctx", out var cx) ? cx.GetString() : null;
            if (ctx == "rowedit")
            {
                PostJson(new { action = "itemhtml", html = _module.RowPageHtml(table, rowid) });
                return;
            }
            var off = root.TryGetProperty("offset", out var offEl) ? offEl.GetInt32() : 0;
            DispatchTable(table == "" ? (_lastTable ?? "") : table, off);
        }
        catch (Exception ex)
        {
            PostJson(new { action = "saveerr", msg = ex.Message });
        }
    }

    private string? _lastTable;
    private int _lastOffset;

    private void HandleGoBack()
    {
        if (_module == null) return;
        var t = _lastTable;
        var o = _lastOffset;
        ShowModuleTables(_module);
        if (t != null)
            DispatchTable(t, o);
    }

    private void DispatchTable(string name, int offset)
    {
        if (_module == null || name.Length == 0) return;
        _lastTable = name;
        _lastOffset = offset;
        try
        {
            var result = _module.ReadTable(name, offset, PageSize);
            var lowName = name.ToLowerInvariant();
            var alreadySorted =
                (lowName == "bible" && _module.IsBibleSorted()) ||
                (lowName == "commentary" && _module.IsCommentarySorted());
            var html = Html.TablePageHtml(result, name, offset, PageSize, alreadySorted, _module.RefLang);
            PostJson(new { action = "tablehtml", html, table = name, offset });
        }
        catch (Exception ex)
        {
            _status.Text = Lang.T("s_tableErr", ex.Message);
        }
    }

    private void Navigate(string html)
    {
        if (!_ready || _web.CoreWebView2 == null)
        {
            _status.Text = _ready ? "" : Lang.T("s_webviewNotReady");
            return;
        }
        _web.CoreWebView2.NavigateToString(html);
    }

    // ---------------- File association ----------------

    private void RegisterFileAssociation()
    {
        try
        {
            var exe = Environment.ProcessPath ?? Application.ExecutablePath;
            if (string.IsNullOrEmpty(exe)) { _status.Text = Lang.T("s_exePath"); return; }

            using var classes = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\MySwordViewer.File");
            classes.SetValue("", "MySword Module");
            classes.SetValue("ApplicationCompany", "MySwordViewer");
            using var cmd = classes.CreateSubKey(@"shell\open\command");
            cmd.SetValue("", $"\"{exe}\" \"%1\"");

            foreach (var ext in new[] { "mybible", "bbl.mybible", "cmt.mybible", "dct.mybible",
                                        "bok.mybible", "jor.mybible", "map.mybible" })
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey($@"Software\Classes\{(ext.StartsWith('.') ? ext : "." + ext)}");
                k.SetValue("", "MySwordViewer.File");
            }

            _status.Text = Lang.T("s_assocDone");
            MessageBox.Show(Lang.T("s_assocMsg"), Lang.T("s_assocTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            _status.Text = Lang.T("s_assocFail", ex.Message);
            MessageBox.Show(Lang.T("s_assocFail", ex.Message),
                "MySword Viewer", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
