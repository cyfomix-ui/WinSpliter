using System.Text;

namespace WinSpliter;

internal enum HelpTopic
{
    Shortcuts,
    Features,
    Specifications
}

internal sealed class HelpForm : Form
{
    private readonly WebBrowser _browser = new();

    public HelpForm(HelpTopic topic)
    {
        Text = topic switch
        {
            HelpTopic.Shortcuts => L10n.T("WinSpliter ショートカット一覧", "WinSpliter Keyboard Shortcuts"),
            HelpTopic.Features => L10n.T("WinSpliterでできること", "What WinSpliter Can Do"),
            _ => L10n.T("WinSpliter 仕様", "WinSpliter Specifications")
        };
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(780, 560);
        Size = new Size(980, 720);
        BackColor = Color.FromArgb(24, 24, 27);
        ForeColor = Color.WhiteSmoke;
        Icon = AppResources.LoadApplicationIcon();

        _browser.Dock = DockStyle.Fill;
        _browser.AllowNavigation = false;
        _browser.AllowWebBrowserDrop = false;
        _browser.IsWebBrowserContextMenuEnabled = false;
        _browser.ScriptErrorsSuppressed = true;
        _browser.WebBrowserShortcutsEnabled = true;
        _browser.DocumentText = HelpHtml.Build(topic);

        var close = new Button
        {
            Text = L10n.T("閉じる", "Close"),
            Dock = DockStyle.Right,
            Width = 120,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(46, 46, 52),
            ForeColor = Color.WhiteSmoke,
            DialogResult = DialogResult.OK,
            Margin = new Padding(8)
        };
        close.FlatAppearance.BorderColor = Color.FromArgb(100, 100, 110);
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 54, Padding = new Padding(0, 9, 14, 9), BackColor = BackColor };
        footer.Controls.Add(close);

        Controls.Add(_browser);
        Controls.Add(footer);
        CancelButton = close;
    }
}

internal static class HelpHtml
{
    public static string Build(HelpTopic topic)
    {
        var title = topic switch
        {
            HelpTopic.Shortcuts => L10n.T("ショートカット一覧", "Keyboard Shortcuts"),
            HelpTopic.Features => L10n.T("このアプリでできること", "What This App Can Do"),
            _ => L10n.T("アプリの仕様", "Application Specifications")
        };
        var body = topic switch
        {
            HelpTopic.Shortcuts => ShortcutBody(),
            HelpTopic.Features => FeatureBody(),
            _ => SpecificationBody()
        };
        return $$"""
<!doctype html><html><head><meta charset="utf-8"><meta http-equiv="X-UA-Compatible" content="IE=edge" />
<style>
html,body{background:#18181b;color:#eeeeF2;font-family:'Segoe UI',sans-serif;margin:0;padding:0;}
main{max-width:900px;margin:0 auto;padding:30px 38px 50px;}
h1{font-weight:500;font-size:30px;color:#ffd700;border-bottom:1px solid #57575f;padding-bottom:14px;}
h2{font-weight:500;font-size:21px;color:#f4d75f;margin-top:30px;}
p,li,td,th{font-size:15px;line-height:1.7;}
table{width:100%;border-collapse:collapse;margin-top:16px;background:#222227;}
th,td{border:1px solid #4a4a52;padding:10px 12px;text-align:left;vertical-align:top;}
th{background:#303037;color:#ffd700;}
code,kbd{font-family:Consolas,monospace;background:#323238;color:#ffffff;padding:2px 6px;border-radius:3px;}
.note{background:#28282e;border-left:4px solid #ffd700;padding:12px 15px;margin:18px 0;}
</style></head><body><main><h1>WinSpliter v0.93 — {{title}}</h1>{{body}}</main></body></html>
""";
    }

    private static string ShortcutBody() => L10n.Japanese ? """
<table><tr><th>キー</th><th>動作</th></tr>
<tr><td><kbd>Ctrl + Space</kbd></td><td>上部リボンを開閉します。</td></tr>
<tr><td><kbd>Tab</kbd></td><td>次のPaneへ選択を移します。</td></tr>
<tr><td><kbd>Shift + Tab</kbd></td><td>前のPaneへ選択を戻します。</td></tr>
<tr><td><kbd>Ctrl + S</kbd></td><td>現在のワークスペースを保存します。</td></tr>
<tr><td><kbd>Ctrl + O</kbd></td><td>保存したワークスペースを読み込みます。</td></tr>
<tr><td><kbd>Ctrl + Shift + D</kbd></td><td>選択中のウィンドウをPaneから切り離します。</td></tr>
<tr><td><kbd>F5</kbd></td><td>選択中のPaneへF5を送ります。</td></tr>
<tr><td><kbd>Shift + F5</kbd></td><td>ワークスペース全体の表示を有限1回だけ再同期します。</td></tr></table>
<div class="note">トレイアイコンの左クリックはワークスペース一覧、左ダブルクリックは新しい空の大枠作成です。</div>
""" : """
<table><tr><th>Key</th><th>Action</th></tr>
<tr><td><kbd>Ctrl + Space</kbd></td><td>Open or close the top ribbon.</td></tr>
<tr><td><kbd>Tab</kbd></td><td>Select the next pane.</td></tr>
<tr><td><kbd>Shift + Tab</kbd></td><td>Select the previous pane.</td></tr>
<tr><td><kbd>Ctrl + S</kbd></td><td>Save the current workspace.</td></tr>
<tr><td><kbd>Ctrl + O</kbd></td><td>Load a saved workspace.</td></tr>
<tr><td><kbd>Ctrl + Shift + D</kbd></td><td>Detach the selected window from its pane.</td></tr>
<tr><td><kbd>F5</kbd></td><td>Send F5 to the selected pane.</td></tr>
<tr><td><kbd>Shift + F5</kbd></td><td>Perform one finite full workspace display refresh.</td></tr></table>
<div class="note">Left-click the tray icon for the workspace list. Double-click it to create one new empty workspace.</div>
""";

    private static string FeatureBody() => L10n.Japanese ? """
<h2>複数アプリを一つの大枠で管理</h2><p>Explorer、PowerShell、エディター、ブラウザーなど、通常のWindowsアプリを分割Paneへ配置できます。</p>
<h2>自由な分割とサイズ調整</h2><p>右側・下側へのPane追加、2～4列／行、2×2レイアウト、Splitterによる比率調整に対応します。</p>
<h2>ジオメトリ保存と復元</h2><p>Pane構成、対象アプリ、位置とサイズを保存し、後から呼び戻せます。複数の大枠も管理できます。</p>
<h2>左ツールレール</h2><p>時計、電卓、ペイント、設定、登録したアプリやフォルダー、外部Script Toolを素早く起動できます。</p>
<h2>外部Script Tool</h2><p><code>Tools</code>フォルダーへtool.jsonとPython／PowerShell／EXEを置くことで、本体を変更せずに機能を追加できます。</p>
<h2>タスクトレイ常駐</h2><p>ワークスペース一覧、ジオメトリ、設定、Help、終了操作をトレイから利用できます。</p>
""" : """
<h2>Manage Multiple Apps in One Frame</h2><p>Place normal Windows applications such as Explorer, PowerShell, editors, and browsers into divided panes.</p>
<h2>Flexible Splitting and Resizing</h2><p>Add panes to the right or below, choose 2–4 columns or rows, use a 2×2 layout, and adjust ratios with splitters.</p>
<h2>Save and Restore Geometry</h2><p>Save pane layouts, target applications, positions, and sizes, then recall them later. Multiple workspace frames are supported.</p>
<h2>Left Tool Rail</h2><p>Quickly launch the clock, calculator, Paint, Settings, registered apps and folders, and external Script Tools.</p>
<h2>External Script Tools</h2><p>Add features without modifying the main application by placing tool.json and a Python, PowerShell, or EXE entry point under the <code>Tools</code> folder.</p>
<h2>Notification Area Operation</h2><p>Open workspace lists, geometry controls, Settings, Help, and Exit from the tray icon.</p>
""";

    private static string SpecificationBody() => L10n.Japanese ? """
<table><tr><th>項目</th><th>仕様</th></tr>
<tr><td>対応OS</td><td>Windows 11を主対象とする64bit Windows</td></tr>
<tr><td>フレームワーク</td><td>.NET 8 Windows Forms / win-x64 / Single-file publish</td></tr>
<tr><td>表示</td><td>Per-Monitor V2 DPI、マルチモニター、負座標モニター</td></tr>
<tr><td>Pane上限</td><td>1ワークスペース最大8 Pane</td></tr>
<tr><td>大枠上限</td><td>設定値1～8。既定4</td></tr>
<tr><td>保存場所</td><td><code>%LOCALAPPDATA%\WinSpliter</code></td></tr>
<tr><td>外部ツール</td><td>JSON Lines標準入出力。Python、PowerShell、実行ファイル</td></tr>
<tr><td>言語</td><td>日本語／英語。Autoでは日本語UI環境のみ日本語、それ以外は英語</td></tr>
<tr><td>ライセンス</td><td>MIT License。名称と画面イメージ維持は作者からの要望</td></tr></table>
<div class="note">WinSpliterは外部アプリのHWNDを管理します。対象アプリ側の更新や権限差により、配置できないウィンドウが存在する場合があります。</div>
""" : """
<table><tr><th>Item</th><th>Specification</th></tr>
<tr><td>Operating system</td><td>64-bit Windows, primarily Windows 11</td></tr>
<tr><td>Framework</td><td>.NET 8 Windows Forms / win-x64 / single-file publish</td></tr>
<tr><td>Display</td><td>Per-Monitor V2 DPI, multiple monitors, and negative monitor coordinates</td></tr>
<tr><td>Pane limit</td><td>Up to 8 panes per workspace</td></tr>
<tr><td>Workspace limit</td><td>Configurable from 1 to 8; default 4</td></tr>
<tr><td>Data location</td><td><code>%LOCALAPPDATA%\WinSpliter</code></td></tr>
<tr><td>External tools</td><td>JSON Lines over standard I/O; Python, PowerShell, and executable tools</td></tr>
<tr><td>Languages</td><td>Japanese and English. Auto uses Japanese only in a Japanese UI environment and English otherwise.</td></tr>
<tr><td>License</td><td>MIT License. Keeping the product name and visual identity is an author request.</td></tr></table>
<div class="note">WinSpliter manages HWNDs belonging to external applications. Some windows may not be placeable because of application updates or different privilege levels.</div>
""";
}
