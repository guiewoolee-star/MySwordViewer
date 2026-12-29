using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MySwordViewer;

/// <summary>
/// Popup window hosting a dictionary (.dct.mybible) module for Strong-number
/// lookups. A new window is created per lookup so links never disturb the
/// window the user is reading.
/// </summary>
public class DictWindow : Form
{
    private const int PageSize = 200;

    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private ModuleReader? _module;
    private bool _ready;
    private (string Path, string? Query, string? Item)? _pending;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public DictWindow()
    {
        Text = Lang.T("d_title");
        Width = 720;
        Height = 620;
        StartPosition = FormStartPosition.CenterParent;

        Controls.Add(_web);
        _web.CoreWebView2InitializationCompleted += (_, e) =>
        {
            _ready = e.IsSuccess;
            if (!_ready) return;
            if (_pending.HasValue)
            {
                var p = _pending.Value;
                _pending = null;
                LoadModule(p.Path, p.Query, p.Item);
            }
            else if (_pendingEntry.HasValue)
            {
                var p = _pendingEntry.Value;
                _pendingEntry = null;
                LoadEntry(p.Path, p.Table, p.Id);
            }
            else if (_pendingResults.HasValue)
            {
                var p = _pendingResults.Value;
                _pendingResults = null;
                LoadResults(p.Path, p.Query);
            }
        };
        _web.WebMessageReceived += OnMessage;

        Load += async (_, _) =>
        {
            try
            {
                var env = await CoreWebView2Environment.CreateAsync();
                await _web.EnsureCoreWebView2Async(env);
                MainForm.HookExternalLinks(_web.CoreWebView2!, this);
            }
            catch { }
        };
    }

    private void EnsureModule(string path)
    {
        if (_module != null && string.Equals(_module.ModulePath, path, StringComparison.OrdinalIgnoreCase))
            return;
        _module?.Dispose();
        _module = ModuleReader.Open(path);
        if (_module == null) throw new InvalidOperationException(Lang.T("d_cannotOpen"));
    }

    /// <summary>Content-only view of one dictionary entry.</summary>
    public void LoadEntry(string path, string table, long rowId)
    {
        if (!_ready) { _pendingEntry = (path, table, rowId); return; }
        try
        {
            EnsureModule(path);
            Text = Lang.T("d_title") + " — " + (_module!.Description.Length > 0 ? _module.Description : Path.GetFileName(path));
            _web.CoreWebView2?.NavigateToString(Html.EntryPage(_module, table, rowId));
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    /// <summary>Simple result list for a Strong token; entries open on click.</summary>
    public void LoadResults(string path, string query)
    {
        if (!_ready) { _pendingResults = (path, query); return; }
        try
        {
            EnsureModule(path);
            Text = Lang.T("d_title") + " — " + (_module!.Description.Length > 0 ? _module.Description : Path.GetFileName(path));
            var hits = _module.SearchItems(query, 50);
            if (hits.Count == 0)
            {
                var digits = query.Length > 1 && (query[0] == 'H' || query[0] == 'G')
                    ? query[1..] : query;
                if (digits != query) hits = _module.SearchItems(digits, 50);
            }
            _web.CoreWebView2?.NavigateToString(Html.ResultsPage(_module, query, hits));
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private (string Path, string Table, long Id)? _pendingEntry;
    private (string Path, string Query)? _pendingResults;

    public void LoadModule(string path, string? autoQuery = null, string? autoItem = null)
    {
        if (!_ready) { _pending = (path, autoQuery, autoItem); return; }
        try
        {
            _module?.Dispose();
            _module = ModuleReader.Open(path);
            if (_module == null)
            {
                ShowError(Lang.T("d_cannotOpen"));
                return;
            }
            var desc = _module.Description.Length > 0 ? _module.Description : Path.GetFileName(path);
            Text = Lang.T("d_title") + " — " + desc;
            var tables = _module.TableNames();
            _web.CoreWebView2?.NavigateToString(
                Html.ModuleShellPage(_module, tables, autoQuery, autoItem));
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    private void ShowError(string msg)
    {
        _web.CoreWebView2?.NavigateToString(Html.InfoPage(Lang.T("d_error"), msg));
    }

    private void PostJson(object payload)
    {
        if (_web.CoreWebView2 == null) return;
        _web.CoreWebView2.PostWebMessageAsString(JsonSerializer.Serialize(payload, JsonOpts));
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_module == null || !_ready) return;
        try
        {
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
                case "expand":
                {
                    var table = root.GetProperty("table").GetString() ?? "";
                    var offset = root.TryGetProperty("offset", out var o) ? o.GetInt32() : 0;
                    var res = _module.ExpandTable(table, offset);
                    PostJson(new { action = "expanded", table, offset, nodes = res.Nodes, total = res.Total, hasMore = res.HasMore });
                    break;
                }
                case "item":
                {
                    var table = root.GetProperty("table").GetString() ?? "";
                    var id = root.GetProperty("id").GetInt64();
                    if (root.TryGetProperty("win", out var iw) && iw.GetBoolean() &&
                        _module != null)
                    {
                        MainForm.OpenModuleInNewWindow(_module.ModulePath,
                            table: table, itemId: id);
                        break;
                    }
                    PostJson(new { action = "itemhtml", html = _module.RowPageHtml(table, id) });
                    break;
                }
                case "search":
                {
                    var q = root.TryGetProperty("q", out var qq) ? qq.GetString() ?? "" : "";
                    PostJson(new { action = "searchres", results = _module.SearchGrouped(q) });
                    break;
                }
                case "openentry":
                {
                    var table = root.GetProperty("table").GetString() ?? "";
                    var id = root.GetProperty("id").GetInt64();
                    if (_module != null)
                    {
                        var path = _module.ModulePath;
                        if (root.TryGetProperty("win", out var ow) && ow.GetBoolean())
                        {
                            var nw = new DictWindow();
                            nw.Show(this);
                            nw.LoadEntry(path, table, id);
                        }
                        else
                        {
                            LoadEntry(path, table, id);
                        }
                    }
                    break;
                }
                case "table":
                {
                    var name = root.GetProperty("name").GetString() ?? "";
                    var offset = root.TryGetProperty("offset", out var off) ? off.GetInt32() : 0;
                    var result = _module.ReadTable(name, offset, PageSize);
                    var html = Html.TablePageHtml(result, name, offset, PageSize, lang: _module?.RefLang);
                    var json = JsonSerializer.Serialize(html);
                    _web.CoreWebView2?.ExecuteScriptAsync(
                        $"document.getElementById('content').innerHTML={json};window.scrollTo(0,0);");
                    break;
                }
                case "ref":
                {
                    var r = root.TryGetProperty("ref", out var rr) ? rr.GetString() : null;
                    if (r != null)
                        MainForm.OpenRefInNewWindow(_module?.ModulePath, null, r);
                    break;
                }
                case "strong":
                {
                    var n = root.TryGetProperty("num", out var nn) ? nn.GetString() : null;
                    MainForm.OpenStrongFrom(_module?.ModulePath, n);
                    break;
                }
            }
        }
        catch { }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _module?.Dispose();
        base.OnFormClosed(e);
    }
}
