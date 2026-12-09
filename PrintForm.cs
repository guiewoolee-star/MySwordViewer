using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MySwordViewer;

/// <summary>Dedicated print-preview window: shows the current page at readable
/// size inside its own WebView2, with its own print/close buttons and
/// font/size controls that apply to both preview and print output.</summary>
public class PrintForm : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _fontBox = new() { Width = 150, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _sizeBox = new() { Width = 70, DropDownStyle = ComboBoxStyle.DropDownList };
    private string? _pendingHtml;
    private bool _ready;
    private string _rawHtml = "";

    private static string FontFamily = "\"Malgun Gothic\",\"맑은 고딕\",sans-serif";
    private static string FontSize = "12.5pt";

    private static readonly (string Label, string Css)[] Fonts =
    {
        ("맑은 고딕", "\"Malgun Gothic\",\"맑은 고딕\",sans-serif"),
        ("굴림", "Gulim,\"굴림\",sans-serif"),
        ("돋움", "Dotum,\"돋움\",sans-serif"),
        ("바탕", "Batang,\"바탕\",serif"),
        ("궁서", "Gungsuh,\"궁서\",serif"),
        ("명조", "serif"),
        ("고딕", "sans-serif"),
    };

    private static readonly string[] Sizes = { "10pt", "11pt", "12pt", "12.5pt", "14pt", "16pt", "18pt", "20pt" };

    private static string PrefsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MySwordViewer", "print_prefs.txt");

    private static void LoadPrefs()
    {
        try
        {
            if (!File.Exists(PrefsPath)) return;
            var lines = File.ReadAllLines(PrefsPath);
            if (lines.Length > 0 && Fonts.Any(f => f.Css == lines[0])) FontFamily = lines[0];
            if (lines.Length > 1 && Sizes.Contains(lines[1])) FontSize = lines[1];
        }
        catch { }
    }

    private static void SavePrefs()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PrefsPath)!);
            File.WriteAllLines(PrefsPath, new[] { FontFamily, FontSize });
        }
        catch { }
    }

    private readonly Button _printBtn = new() { Width = 100, Height = 42, Margin = new Padding(4, 0, 0, 0) };
    private readonly Button _closeBtn = new() { Width = 100, Height = 42, Margin = new Padding(4, 0, 0, 0) };
    private readonly Label _lblFont = new() { AutoSize = true, Margin = new Padding(0, 22, 8, 0) };
    private readonly Label _lblSize = new() { AutoSize = true, Margin = new Padding(0, 22, 8, 0) };

    /// <summary>Refresh UI strings after the app language changes.</summary>
    public void ApplyLanguage()
    {
        Text = Lang.T("p_title");
        _lblFont.Text = Lang.T("p_font");
        _lblSize.Text = Lang.T("p_size");
        _printBtn.Text = Lang.T("p_printBtn");
        _closeBtn.Text = Lang.T("p_closeBtn");
    }

    public PrintForm()
    {
        LoadPrefs();
        Text = Lang.T("p_title");
        Width = 980;
        Height = 760;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = true;
        BackColor = Color.White;
        _web.DefaultBackgroundColor = Color.White;

        // Bottom bar (TableLayoutPanel — DPI-safe): font/size controls on the
        // left, print/close buttons on the right, ~5mm above the bottom edge.
        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            ColumnCount = 6,
            RowCount = 1,
            Padding = new Padding(14, 0, 14, 0),
        };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));   // 폰트:
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150)); // font combo
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));   // 크기:
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 74));  // size combo
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));  // spacer
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));   // buttons

        _lblFont.Text = Lang.T("p_font");
        _fontBox.Dock = DockStyle.Fill;
        _fontBox.Margin = new Padding(0, 16, 8, 16);
        _fontBox.DropDownStyle = ComboBoxStyle.DropDownList;
        foreach (var (label, _) in Fonts) _fontBox.Items.Add(label);
        var fi = Array.FindIndex(Fonts, f => f.Css == FontFamily);
        _fontBox.SelectedIndex = fi >= 0 ? fi : 0;
        _lblSize.Text = Lang.T("p_size");
        _sizeBox.Dock = DockStyle.Fill;
        _sizeBox.Margin = new Padding(0, 16, 8, 16);
        _sizeBox.DropDownStyle = ComboBoxStyle.DropDownList;
        _sizeBox.Items.AddRange(Sizes);
        _sizeBox.SelectedItem = FontSize;
        _fontBox.SelectedIndexChanged += (_, _) => ApplyPreview();
        _sizeBox.SelectedIndexChanged += (_, _) => ApplyPreview();

        var btnPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Margin = new Padding(0, 8, 0, 8),
        };
        _printBtn.Text = Lang.T("p_printBtn");
        _closeBtn.Text = Lang.T("p_closeBtn");
        _printBtn.Click += (_, _) => Print();
        _closeBtn.Click += (_, _) => Close();
        btnPanel.Controls.Add(_closeBtn);
        btnPanel.Controls.Add(_printBtn);

        bar.Controls.Add(_lblFont, 0, 0);
        bar.Controls.Add(_fontBox, 1, 0);
        bar.Controls.Add(_lblSize, 2, 0);
        bar.Controls.Add(_sizeBox, 3, 0);
        bar.Controls.Add(new Panel(), 4, 0);
        bar.Controls.Add(btnPanel, 5, 0);

        Controls.Add(_web);
        Controls.Add(bar);

        _web.CoreWebView2InitializationCompleted += (_, e) =>
        {
            _ready = e.IsSuccess;
            if (!_ready || _web.CoreWebView2 == null) return;
            if (_pendingHtml != null)
            {
                _web.CoreWebView2.NavigateToString(_pendingHtml);
                _pendingHtml = null;
            }
        };

        Load += async (_, _) =>
        {
            try
            {
                var env = await CoreWebView2Environment.CreateAsync();
                await _web.EnsureCoreWebView2Async(env);
            }
            catch (Exception ex)
            {
                MessageBox.Show(Lang.T("p_webviewFail", ex.Message), Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };
    }

    // Render the preview exactly as it will print: white paper, black ink,
    // navigation/sidebar hidden — not the on-screen dark theme.
    private string PreviewCss => $$"""
        <style>
        @page { margin:14mm; }
        html { font-size:{{FontSize}}; }
        body, body.theme-dark, body.theme-light, body.theme-sepia {
            background:#fff !important; color:#000 !important;
            font-family:{{FontFamily}} !important; }
        #nav, #sidebar, .notepop, #pager, #meta { display:none !important; }
        .layout { display:block !important; height:auto !important; }
        #mainpane { overflow:visible !important; }
        #content { max-width:none !important; padding:24px !important;
            font-size:{{FontSize}} !important; line-height:1.75 !important;
            font-family:{{FontFamily}} !important; }
        .verse { margin:0 0 .5em !important; }
        .verse .vn, a.strong, .rx, a.fn { color:#000 !important; }
        rt { color:#444 !important; }
        .ilw { border-color:#999 !important; }
        .ilw .ilo, .ilw .ilx, .ilw .ilt, .sword .sw { font-family:{{FontFamily}} !important; }
        .ilw .ilx, .ilw .ilt, .strong, .morph, .rf { color:#333 !important; }
        table.db th { background:#eee !important; color:#000 !important; }
        table.db th, table.db td { border-color:#999 !important; }
        pre.raw { font-family:Consolas,monospace !important; font-size:10pt !important; }
        a { color:#000 !important; text-decoration:none; }
        </style>
        """;

    private string BuildDoc(string rawHtml)
    {
        return rawHtml.Contains("</head>", StringComparison.OrdinalIgnoreCase)
            ? rawHtml.Replace("</head>", PreviewCss + "</head>")
            : PreviewCss + rawHtml;
    }

    public void LoadHtml(string html)
    {
        _rawHtml = html;
        var doc = BuildDoc(html);
        if (_ready && _web.CoreWebView2 != null)
            _web.CoreWebView2.NavigateToString(doc);
        else
            _pendingHtml = doc;
    }

    private void ApplyPreview()
    {
        if (_fontBox.SelectedIndex >= 0)
            FontFamily = Fonts[_fontBox.SelectedIndex].Css;
        if (_sizeBox.SelectedItem is string s) FontSize = s;
        SavePrefs();
        if (_rawHtml.Length > 0) LoadHtmlKeepAutoOff(_rawHtml);
    }

    private void LoadHtmlKeepAutoOff(string html)
    {
        var doc = BuildDoc(html);
        if (_ready && _web.CoreWebView2 != null)
            _web.CoreWebView2.NavigateToString(doc);
    }

    private void Print()
    {
        var core = _web.CoreWebView2;
        if (core == null) { Text = Lang.T("s_webviewNotReady"); return; }
        try
        {
            core.ShowPrintUI(CoreWebView2PrintDialogKind.Browser);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Lang.T("s_printErr", ex.Message), Text,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
