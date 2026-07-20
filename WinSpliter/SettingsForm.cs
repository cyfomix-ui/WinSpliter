namespace WinSpliter;

internal sealed class SettingsForm : Form
{
    private readonly ComboBox level = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox language = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox splash = new();
    private readonly CheckBox hidden = new();
    private readonly CheckBox restoreLast = new();
    private readonly NumericUpDown maxWindows = new();
    private readonly NumericUpDown newWidth = new();
    private readonly NumericUpDown newHeight = new();
    private readonly Point? trayAnchor;
    private readonly TextBox pythonExecutable = new();

    public SettingsForm(Point? trayAnchor = null)
    {
        this.trayAnchor = trayAnchor;
        Text = L10n.T("WinSpliter 設定", "WinSpliter Settings");
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(760, 700);
        MinimumSize = new Size(700, 650);
        BackColor = Color.FromArgb(28, 28, 31);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10.5f, FontStyle.Regular, GraphicsUnit.Point);
        FormBorderStyle = FormBorderStyle.Sizable;
        ShowInTaskbar = false;

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(24, 22, 24, 18),
            ColumnCount = 2,
            RowCount = 12,
            BackColor = BackColor,
            GrowStyle = TableLayoutPanelGrowStyle.FixedSize
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 245));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        level.Items.AddRange(Enum.GetNames<LogLevel>());
        level.SelectedItem = SettingsStore.Current.LogLevel.ToString();
        StyleCombo(level);
        language.Items.AddRange(["Auto", "Japanese", "English"]);
        language.SelectedItem = SettingsStore.Current.Language;
        StyleCombo(language);

        splash.Text = L10n.T("起動時にスプラッシュを表示", "Show splash screen at startup");
        splash.Checked = SettingsStore.Current.ShowSplash;
        hidden.Text = L10n.T("タスクトレイに隠して起動", "Start hidden in notification area");
        hidden.Checked = SettingsStore.Current.StartHidden;
        restoreLast.Text = L10n.T("前回保存したジオメトリを起動時に復元", "Restore the last saved geometry at startup");
        restoreLast.Checked = SettingsStore.Current.RestoreLastGeometry;
        StyleCheck(splash); StyleCheck(hidden); StyleCheck(restoreLast);

        StyleNumber(maxWindows, 1, 8, SettingsStore.Current.MaxWorkspaceWindows);
        StyleNumber(newWidth, 700, 7680, SettingsStore.Current.NewWindowWidth);
        StyleNumber(newHeight, 450, 4320, SettingsStore.Current.NewWindowHeight);

        table.Controls.Add(LabelFor(L10n.T("ログ出力レベル", "Log output level")), 0, 0);
        table.Controls.Add(level, 1, 0);
        table.Controls.Add(LabelFor(L10n.T("表示言語", "Display language")), 0, 1);
        table.Controls.Add(language, 1, 1);
        table.Controls.Add(splash, 1, 2);
        table.Controls.Add(hidden, 1, 3);
        table.Controls.Add(restoreLast, 1, 4);
        table.Controls.Add(LabelFor(L10n.T("マックスウィンド数", "Maximum workspace windows")), 0, 5);
        table.Controls.Add(maxWindows, 1, 5);
        table.Controls.Add(LabelFor(L10n.T("新規ウィンドウサイズ X", "New window width X")), 0, 6);
        table.Controls.Add(newWidth, 1, 6);
        table.Controls.Add(LabelFor(L10n.T("新規ウィンドウサイズ Y", "New window height Y")), 0, 7);
        table.Controls.Add(newHeight, 1, 7);


        pythonExecutable.Text = SettingsStore.Current.PythonExecutable;
        pythonExecutable.Dock = DockStyle.Fill;
        pythonExecutable.Margin = new Padding(0, 8, 0, 8);
        pythonExecutable.BackColor = Color.FromArgb(48, 48, 53);
        pythonExecutable.ForeColor = Color.White;
        var pythonRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        pythonRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pythonRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
        var browsePython = ButtonFor(L10n.T("参照", "Browse")); browsePython.Width = 92;
        browsePython.Click += (_, _) => { using var dialog = new OpenFileDialog { Filter = "Python (python.exe)|python.exe;py.exe|Executable (*.exe)|*.exe" }; if (dialog.ShowDialog(this) == DialogResult.OK) pythonExecutable.Text = dialog.FileName; };
        pythonRow.Controls.Add(pythonExecutable, 0, 0); pythonRow.Controls.Add(browsePython, 1, 0);
        table.Controls.Add(LabelFor(L10n.T("Python実行ファイル", "Python executable")), 0, 8);
        table.Controls.Add(pythonRow, 1, 8);

        var toolButtons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = Padding.Empty };
        var testPython = ButtonFor(L10n.T("Pythonテスト", "Test Python")); testPython.Width = 130;
        testPython.Click += (_, _) => TestPython();
        var openTools = ButtonFor(L10n.T("Toolsフォルダ", "Open Tools")); openTools.Width = 140;
        openTools.Click += (_, _) => { Directory.CreateDirectory(ScriptToolManager.ToolsRoot); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{ScriptToolManager.ToolsRoot}\"") { UseShellExecute = true }); };
        var reloadTools = ButtonFor(L10n.T("ツール再読込", "Reload tools")); reloadTools.Width = 140;
        reloadTools.Click += (_, _) => { foreach (Form form in Application.OpenForms) if (form is MainForm main) main.ReloadScriptTools(); };
        toolButtons.Controls.Add(testPython); toolButtons.Controls.Add(openTools); toolButtons.Controls.Add(reloadTools);
        table.Controls.Add(toolButtons, 0, 9); table.SetColumnSpan(toolButtons, 2);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(0, 14, 0, 0),
            WrapContents = false
        };
        var ok = ButtonFor("OK");
        var cancel = ButtonFor(L10n.T("キャンセル", "Cancel"));
        ok.Click += (_, _) => SaveAndClose();
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);
        table.Controls.Add(buttons, 0, 11);
        table.SetColumnSpan(buttons, 2);
        Controls.Add(table);
        AcceptButton = ok;
        CancelButton = cancel;

        Shown += (_, _) => PositionAboveTray();
    }

    private void PositionAboveTray()
    {
        var anchor = trayAnchor ?? Cursor.Position;
        var screen = Screen.FromPoint(anchor);
        var area = screen.WorkingArea;
        const int margin = 8;
        var x = Math.Clamp(anchor.X - Width / 2, area.Left, Math.Max(area.Left, area.Right - Width));
        var y = anchor.Y - Height - margin;
        if (y < area.Top)
            y = Math.Min(area.Bottom - Height, anchor.Y + margin);
        y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - Height));
        Location = new Point(x, y);
    }

    private static Label LabelFor(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        AutoSize = false,
        Padding = new Padding(0, 4, 8, 0),
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = Color.White
    };

    private static void StyleCombo(ComboBox combo)
    {
        combo.BackColor = Color.FromArgb(48, 48, 53);
        combo.ForeColor = Color.White;
        combo.Dock = DockStyle.Fill;
        combo.Margin = new Padding(0, 7, 0, 7);
        combo.IntegralHeight = false;
        combo.DropDownHeight = 220;
    }

    private static void StyleCheck(CheckBox check)
    {
        check.Dock = DockStyle.Fill;
        check.AutoSize = false;
        check.TextAlign = ContentAlignment.MiddleLeft;
        check.Padding = new Padding(0, 2, 0, 0);
        check.ForeColor = Color.White;
    }

    private static void StyleNumber(NumericUpDown control, int minimum, int maximum, int value)
    {
        control.Minimum = minimum;
        control.Maximum = maximum;
        control.Value = Math.Clamp(value, minimum, maximum);
        control.DecimalPlaces = 0;
        control.ThousandsSeparator = true;
        control.TextAlign = HorizontalAlignment.Right;
        control.Dock = DockStyle.Fill;
        control.Margin = new Padding(0, 8, 0, 8);
        control.BackColor = Color.FromArgb(48, 48, 53);
        control.ForeColor = Color.White;
    }

    private static Button ButtonFor(string text) => new()
    {
        Text = text,
        Width = 118,
        Height = 40,
        Margin = new Padding(8, 0, 0, 0),
        FlatStyle = FlatStyle.Flat,
        BackColor = Color.FromArgb(65, 65, 72),
        ForeColor = Color.White
    };

    private void TestPython()
    {
        var candidate = pythonExecutable.Text.Trim();
        if (string.IsNullOrWhiteSpace(candidate) || !File.Exists(candidate))
        {
            MessageBox.Show(L10n.T("Python実行ファイルを選択してください。", "Select a Python executable."), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        try
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(candidate, "--version") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true });
            if (process is null) throw new InvalidOperationException("Process start failed");
            if (!process.WaitForExit(4000)) { process.Kill(true); throw new TimeoutException("Python test timed out"); }
            var output = (process.StandardOutput.ReadToEnd() + " " + process.StandardError.ReadToEnd()).Trim();
            MessageBox.Show(string.IsNullOrWhiteSpace(output) ? L10n.T("Pythonを起動できました。", "Python started successfully.") : output, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private void SaveAndClose()
    {
        SettingsStore.Current.LogLevel = Enum.Parse<LogLevel>(level.SelectedItem?.ToString() ?? "Information");
        SettingsStore.Current.Language = language.SelectedItem?.ToString() ?? "Auto";
        SettingsStore.Current.ShowSplash = splash.Checked;
        SettingsStore.Current.StartHidden = hidden.Checked;
        SettingsStore.Current.RestoreLastGeometry = restoreLast.Checked;
        SettingsStore.Current.MaxWorkspaceWindows = (int)maxWindows.Value;
        SettingsStore.Current.NewWindowWidth = (int)newWidth.Value;
        SettingsStore.Current.NewWindowHeight = (int)newHeight.Value;
        SettingsStore.Current.PythonExecutable = pythonExecutable.Text.Trim();
        SettingsStore.Save();
        L10n.Configure(SettingsStore.Current.Language);
        AppLog.Write(LogLevel.Information,
            $"Settings saved: max={SettingsStore.Current.MaxWorkspaceWindows}, newSize={SettingsStore.Current.NewWindowWidth}x{SettingsStore.Current.NewWindowHeight}");
        DialogResult = DialogResult.OK;
        Close();
    }
}
