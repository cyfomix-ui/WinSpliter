using System.Data;
using System.Diagnostics;

namespace WinSpliter;

internal sealed class ToolDrawer : UserControl
{
    private readonly Label _clock = new();
    private readonly Label _date = new();
    private readonly TextBox _calcInput = new();
    private readonly Label _calcResult = new();
    private readonly TextBox _memo = new();
    private readonly FlowLayoutPanel _launchers = new();
    private readonly ListBox _windows = new();
    private readonly Button _pin = new();
    private readonly System.Windows.Forms.Timer _clockTimer = new() { Interval = 1000 };
    private readonly List<LauncherItemState> _launcherStates = [];

    public event EventHandler? CloseRequested;
    public event Action<IntPtr>? AttachWindowRequested;

    public bool IsPinned
    {
        get => _pin.Text == "📌";
        set => _pin.Text = value ? "📌" : "📍";
    }

    public string MemoText { get => _memo.Text; set => _memo.Text = value ?? ""; }
    public IReadOnlyList<LauncherItemState> Launchers => _launcherStates;

    public ToolDrawer()
    {
        Width = 330;
        BackColor = Color.FromArgb(31, 31, 35);
        ForeColor = Color.White;
        Padding = new Padding(10);
        DoubleBuffered = true;

        var header = new Panel { Dock = DockStyle.Top, Height = 38, BackColor = Color.FromArgb(46, 46, 51) };
        var title = new Label { Text = "WinSpliter Tools", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font(Font, FontStyle.Bold), Padding = new Padding(8, 0, 0, 0) };
        _pin.Text = "📍"; _pin.Dock = DockStyle.Right; _pin.Width = 42; _pin.FlatStyle = FlatStyle.Flat; _pin.FlatAppearance.BorderSize = 0;
        var close = new Button { Text = "×", Dock = DockStyle.Right, Width = 42, FlatStyle = FlatStyle.Flat, ForeColor = Color.White };
        close.FlatAppearance.BorderSize = 0;
        _pin.Click += (_, _) => IsPinned = !IsPinned;
        close.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
        header.Controls.Add(title); header.Controls.Add(_pin); header.Controls.Add(close);

        var body = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            AutoScroll = true, Padding = new Padding(2), BackColor = BackColor
        };

        var clockPanel = NewSection(L10n.T("時計","Clock"), 104);
        _clock.Font = new Font("Segoe UI", 26, FontStyle.Bold); _clock.AutoSize = false; _clock.Height = 50; _clock.Dock = DockStyle.Top; _clock.TextAlign = ContentAlignment.MiddleCenter;
        _date.AutoSize = false; _date.Height = 28; _date.Dock = DockStyle.Top; _date.TextAlign = ContentAlignment.MiddleCenter; _date.ForeColor = Color.Gainsboro;
        clockPanel.Controls.Add(_date); clockPanel.Controls.Add(_clock);

        var calcPanel = NewSection(L10n.T("電卓","Calculator"), 116);
        _calcInput.Dock = DockStyle.Top; _calcInput.Font = new Font("Consolas", 12); _calcInput.PlaceholderText = L10n.T("例: (1200+350)*1.1", "Example: (1200+350)*1.1");
        var calcButton = new Button { Text = L10n.T("計算","Calculate"), Dock = DockStyle.Top, Height = 30, FlatStyle = FlatStyle.Flat };
        _calcResult.Dock = DockStyle.Top; _calcResult.Height = 28; _calcResult.TextAlign = ContentAlignment.MiddleRight; _calcResult.Font = new Font("Consolas", 12, FontStyle.Bold);
        calcButton.Click += (_, _) => Calculate();
        _calcInput.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { Calculate(); e.SuppressKeyPress = true; } };
        calcPanel.Controls.Add(_calcResult); calcPanel.Controls.Add(calcButton); calcPanel.Controls.Add(_calcInput);

        var memoPanel = NewSection(L10n.T("一時メモ","Temporary Memo"), 158);
        _memo.Multiline = true; _memo.ScrollBars = ScrollBars.Vertical; _memo.Dock = DockStyle.Fill; _memo.BackColor = Color.FromArgb(24, 24, 27); _memo.ForeColor = Color.White;
        memoPanel.Controls.Add(_memo);

        var launcherPanel = NewSection(L10n.T("ランチャー","Launcher"), 178);
        var launcherButtons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, FlowDirection = FlowDirection.LeftToRight };
        var addProgram = SmallButton(L10n.T("+プログラム","+Program")); var addFolder = SmallButton(L10n.T("+フォルダー","+Folder"));
        addProgram.Click += (_, _) => AddProgram(); addFolder.Click += (_, _) => AddFolder();
        launcherButtons.Controls.Add(addProgram); launcherButtons.Controls.Add(addFolder);
        _launchers.Dock = DockStyle.Fill; _launchers.AutoScroll = true; _launchers.FlowDirection = FlowDirection.TopDown; _launchers.WrapContents = false;
        launcherPanel.Controls.Add(_launchers); launcherPanel.Controls.Add(launcherButtons);

        var windowPanel = NewSection(L10n.T("開いているウィンドウ","Open Windows"), 230);
        var refresh = SmallButton(L10n.T("更新","Refresh")); refresh.Dock = DockStyle.Top; refresh.Click += (_, _) => RefreshWindows();
        var attach = SmallButton(L10n.T("選択中の分割枠へドック","Dock to selected pane")); attach.Dock = DockStyle.Bottom; attach.Height = 34;
        attach.Click += (_, _) => AttachSelectedWindow();
        _windows.Dock = DockStyle.Fill; _windows.BackColor = Color.FromArgb(24,24,27); _windows.ForeColor = Color.White;
        _windows.DoubleClick += (_, _) => AttachSelectedWindow();
        windowPanel.Controls.Add(_windows); windowPanel.Controls.Add(refresh); windowPanel.Controls.Add(attach);

        body.Controls.Add(clockPanel); body.Controls.Add(calcPanel); body.Controls.Add(memoPanel); body.Controls.Add(launcherPanel); body.Controls.Add(windowPanel);
        Controls.Add(body); Controls.Add(header);

        _clockTimer.Tick += (_, _) => UpdateClock();
        _clockTimer.Start();
        UpdateClock();
        VisibleChanged += (_, _) => { if (Visible) RefreshWindows(); };
    }

    private Panel NewSection(string title, int height)
    {
        var outer = new Panel { Width = 290, Height = height, Margin = new Padding(4, 5, 4, 5), Padding = new Padding(8, 28, 8, 8), BackColor = Color.FromArgb(41,41,46) };
        var label = new Label { Text = title, Dock = DockStyle.Top, Height = 24, BackColor = Color.FromArgb(55,55,61), ForeColor = Color.White, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6,0,0,0) };
        outer.Controls.Add(label); label.BringToFront();
        return outer;
    }

    private static Button SmallButton(string text) => new() { Text = text, AutoSize = true, Height = 28, FlatStyle = FlatStyle.Flat, ForeColor = Color.White, BackColor = Color.FromArgb(62,62,68) };

    private void UpdateClock()
    {
        var now = DateTime.Now;
        _clock.Text = now.ToString("HH:mm:ss");
        _date.Text = now.ToString("yyyy/MM/dd (ddd)");
    }

    private void Calculate()
    {
        try
        {
            var expression = _calcInput.Text.Replace("×", "*").Replace("÷", "/");
            var value = new DataTable().Compute(expression, "");
            _calcResult.Text = $"= {value}";
        }
        catch { _calcResult.Text = L10n.T("式を確認してください","Check expression"); }
    }

    private void AddProgram()
    {
        using var dlg = new OpenFileDialog { Filter = L10n.T("実行ファイル (*.exe;*.bat;*.cmd;*.ps1)|*.exe;*.bat;*.cmd;*.ps1|すべてのファイル (*.*)|*.*", "Executable files (*.exe;*.bat;*.cmd;*.ps1)|*.exe;*.bat;*.cmd;*.ps1|All files (*.*)|*.*") };
        if ((FindForm() is MainForm main ? main.ShowModal(dlg) : dlg.ShowDialog(this)) != DialogResult.OK) return;
        AddLauncher(new LauncherItemState { Name = Path.GetFileNameWithoutExtension(dlg.FileName), Target = dlg.FileName });
    }

    private void AddFolder()
    {
        using var dlg = new FolderBrowserDialog();
        if ((FindForm() is MainForm main ? main.ShowModal(dlg) : dlg.ShowDialog(this)) != DialogResult.OK) return;
        AddLauncher(new LauncherItemState { Name = Path.GetFileName(dlg.SelectedPath.TrimEnd('\\')) is { Length: > 0 } n ? n : dlg.SelectedPath, Target = dlg.SelectedPath, IsFolder = true });
    }

    private void AddLauncher(LauncherItemState state)
    {
        _launcherStates.Add(state);
        var row = new Panel { Width = 265, Height = 34, Margin = new Padding(0,2,0,2) };
        var run = new Button { Text = state.Name, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, FlatStyle = FlatStyle.Flat, ForeColor = Color.White };
        var remove = new Button { Text = "×", Dock = DockStyle.Right, Width = 32, FlatStyle = FlatStyle.Flat, ForeColor = Color.White };
        run.Click += (_, _) => RunLauncher(state);
        remove.Click += (_, _) => { _launcherStates.Remove(state); _launchers.Controls.Remove(row); row.Dispose(); };
        row.Controls.Add(run); row.Controls.Add(remove); _launchers.Controls.Add(row);
    }

    private static void RunLauncher(LauncherItemState state)
    {
        try
        {
            if (state.IsFolder) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{state.Target}\"") { UseShellExecute = true });
            else Process.Start(new ProcessStartInfo(state.Target, state.Arguments ?? "") { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(state.Target) ?? "" });
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, L10n.T("起動エラー","Launch Error")); }
    }

    public void SetLaunchers(IEnumerable<LauncherItemState>? states)
    {
        _launcherStates.Clear(); _launchers.Controls.Clear();
        if (states is null) return;
        foreach (var state in states) AddLauncher(new LauncherItemState { Name = state.Name, Target = state.Target, Arguments = state.Arguments, IsFolder = state.IsFolder });
    }

    public void RefreshWindows()
    {
        var items = new List<WindowCandidate>();
        NativeMethods.EnumWindows((h, _) =>
        {
            if (!NativeMethods.IsWindowVisible(h)) return true;
            var title = NativeMethods.WindowTitle(h);
            if (string.IsNullOrWhiteSpace(title)) return true;
            NativeMethods.GetWindowThreadProcessId(h, out var pid);
            try { using var p = Process.GetProcessById((int)pid); items.Add(new WindowCandidate(h, title, p.ProcessName)); } catch { }
            return true;
        }, IntPtr.Zero);
        _windows.BeginUpdate(); _windows.Items.Clear();
        foreach (var item in items.OrderBy(x => x.ProcessName).ThenBy(x => x.Title)) _windows.Items.Add(item);
        _windows.EndUpdate();
    }

    private void AttachSelectedWindow()
    {
        if (_windows.SelectedItem is WindowCandidate item) AttachWindowRequested?.Invoke(item.Hwnd);
    }
}
