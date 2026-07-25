namespace WinSpliter;

internal sealed class SettingsForm : ThemedDialogForm
{
    private readonly ComboBox level = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox language = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox splash = new();
    private readonly CheckBox hidden = new();
    private readonly CheckBox restoreLast = new();
    private readonly CheckBox logEnabled = new();
    private readonly PaddedNumericUpDown maxWindows = new();
    private readonly PaddedNumericUpDown newWidth = new();
    private readonly PaddedNumericUpDown newHeight = new();
    private readonly PaddedNumericUpDown paneColumns = new();
    private readonly PaddedNumericUpDown paneRows = new();
    private readonly Point? trayAnchor;
    private readonly TextBox pythonExecutable = new();
    private readonly ToolTip toolTip = new();
    private readonly Panel scrollHost = new();
    private readonly TableLayoutPanel groupsRoot = new();
    private readonly Panel footer = new();
    private string lastEnabledLogLevel = LogLevel.Information.ToString();

    public SettingsForm(Point? trayAnchor = null)
    {
        this.trayAnchor = trayAnchor;
        Text = L10n.T("WinSpliter 設定", "WinSpliter Settings");
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(600, 550);
        BackColor = ThemeColors.WindowBackground;
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10.5f, FontStyle.Regular, GraphicsUnit.Point);
        ShowInTaskbar = false;
        MinimizeBox = true;
        MaximizeBox = true;

        InitializeValues();
        BuildDialogLayout();
        Shown += (_, _) => FitToWorkingAreaAndPosition();
    }

    private void BuildDialogLayout()
    {
        var shell = new Panel { Dock = DockStyle.Fill, BackColor = ThemeColors.WindowBackground };
        scrollHost.Dock = DockStyle.Fill;
        scrollHost.AutoScroll = true;
        scrollHost.AutoScrollMargin = new Size(0, ScaleLogical(6));
        scrollHost.BackColor = ThemeColors.WindowBackground;
        scrollHost.Padding = new Padding(ScaleLogical(10), ScaleLogical(8), ScaleLogical(6), ScaleLogical(2));

        groupsRoot.Dock = DockStyle.Top;
        groupsRoot.AutoSize = true;
        groupsRoot.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        groupsRoot.ColumnCount = 1;
        groupsRoot.RowCount = 4;
        groupsRoot.Margin = Padding.Empty;
        groupsRoot.Padding = Padding.Empty;
        groupsRoot.BackColor = ThemeColors.WindowBackground;
        groupsRoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < 4; i++) groupsRoot.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        groupsRoot.Controls.Add(BuildStartupGroup(), 0, 0);
        groupsRoot.Controls.Add(BuildWindowGroup(), 0, 1);
        groupsRoot.Controls.Add(BuildPythonGroup(), 0, 2);
        groupsRoot.Controls.Add(BuildLogGroup(), 0, 3);
        scrollHost.Controls.Add(groupsRoot);

        footer.Dock = DockStyle.Bottom;
        footer.Height = ScaleLogical(44);
        footer.MinimumSize = new Size(0, ScaleLogical(42));
        footer.Padding = new Padding(ScaleLogical(8), ScaleLogical(4), ScaleLogical(6), ScaleLogical(5));
        footer.BackColor = ThemeColors.WindowBackground;
        footer.Controls.Add(BuildButtonArea());

        shell.Controls.Add(scrollHost);
        shell.Controls.Add(footer);
        ContentHost.Controls.Add(shell);
        footer.BringToFront();

        scrollHost.Resize += (_, _) => KeepGroupsWithinViewport();
        DpiChanged += (_, _) =>
        {
            footer.Height = ScaleLogical(44);
            footer.MinimumSize = new Size(0, ScaleLogical(42));
            footer.Padding = new Padding(ScaleLogical(8), ScaleLogical(4), ScaleLogical(6), ScaleLogical(5));
            KeepGroupsWithinViewport();
        };
    }

    private void InitializeValues()
    {
        level.Items.AddRange(Enum.GetNames<LogLevel>());
        level.SelectedItem = SettingsStore.Current.LogLevel.ToString();
        if (SettingsStore.Current.LogLevel != LogLevel.Off) lastEnabledLogLevel = SettingsStore.Current.LogLevel.ToString();
        StyleCombo(level);

        language.Items.AddRange(["Auto", "Japanese", "English"]);
        language.SelectedItem = SettingsStore.Current.Language;
        StyleCombo(language);

        splash.Text = L10n.T("起動時スプラッシュ", "Startup splash screen");
        splash.Checked = SettingsStore.Current.ShowSplash;
        hidden.Text = L10n.T("タスクトレイに隠して起動", "Start hidden in notification area");
        hidden.Checked = SettingsStore.Current.StartHidden;
        restoreLast.Text = L10n.T("前回保存", "Restore previous save");
        restoreLast.Checked = SettingsStore.Current.RestoreLastGeometry;
        logEnabled.Text = L10n.T("ログを出力する", "Enable logging");
        logEnabled.Checked = SettingsStore.Current.LogLevel != LogLevel.Off;
        StyleCheck(splash); StyleCheck(hidden); StyleCheck(restoreLast); StyleCheck(logEnabled);

        StyleNumber(maxWindows, 1, 8, SettingsStore.Current.MaxWorkspaceWindows, 72);
        StyleNumber(newWidth, 700, 7680, SettingsStore.Current.NewWindowWidth, 100);
        StyleNumber(newHeight, 450, 4320, SettingsStore.Current.NewWindowHeight, 100);
        StyleNumber(paneColumns, 1, 8, SettingsStore.Current.InitialPaneColumns, 66);
        StyleNumber(paneRows, 1, 8, SettingsStore.Current.InitialPaneRows, 66);
        paneColumns.ValueChanged += (_, _) => ClampPaneGrid(changedColumns: true);
        paneRows.ValueChanged += (_, _) => ClampPaneGrid(changedColumns: false);

        pythonExecutable.Text = SettingsStore.Current.PythonExecutable;
        pythonExecutable.TextChanged += (_, _) => toolTip.SetToolTip(pythonExecutable, pythonExecutable.Text);
        StyleTextBox(pythonExecutable);
        toolTip.SetToolTip(pythonExecutable, pythonExecutable.Text);

        logEnabled.CheckedChanged += (_, _) =>
        {
            if (!logEnabled.Checked)
            {
                if (level.SelectedItem?.ToString() is { } selected && selected != LogLevel.Off.ToString()) lastEnabledLogLevel = selected;
                level.SelectedItem = LogLevel.Off.ToString();
                level.Enabled = false;
            }
            else
            {
                level.Enabled = true;
                if (level.SelectedItem?.ToString() == LogLevel.Off.ToString()) level.SelectedItem = lastEnabledLogLevel;
            }
        };
        level.Enabled = logEnabled.Checked;
    }

    private void ClampPaneGrid(bool changedColumns)
    {
        var columns = (int)paneColumns.Value;
        var rows = (int)paneRows.Value;
        if (columns * rows <= 8) return;
        if (changedColumns) paneRows.Value = Math.Max(1, 8 / columns);
        else paneColumns.Value = Math.Max(1, 8 / rows);
    }

    private RoundedGroupPanel BuildStartupGroup()
    {
        var group = CreateGroup(L10n.T("起動と表示", "Startup and display"));
        var layout = NewGrid(2, 4);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleLogical(170)));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddRow(layout, 0, splash, 2); AddRow(layout, 1, hidden, 2); AddRow(layout, 2, restoreLast, 2);
        layout.Controls.Add(LabelFor(L10n.T("表示言語", "Display language")), 0, 3);
        language.Dock = DockStyle.None; language.Width = ScaleLogical(190);
        layout.Controls.Add(language, 1, 3);
        group.Controls.Add(layout); return group;
    }

    private RoundedGroupPanel BuildWindowGroup()
    {
        var group = CreateGroup(L10n.T("新規ウィンドウ", "New workspace window"));
        var layout = NewGrid(1, 3);

        var maxRow = NewInlineRow();
        maxRow.Controls.Add(LabelFor(L10n.T("マックスウィンド数：", "Maximum windows:"), true));
        maxRow.Controls.Add(maxWindows);

        var sizeRow = NewInlineRow();
        sizeRow.Controls.Add(LabelFor(L10n.T("新規ウィンドウサイズ X：", "New window size X:"), true));
        sizeRow.Controls.Add(newWidth);
        sizeRow.Controls.Add(LabelFor("Y：", true));
        sizeRow.Controls.Add(newHeight);

        var paneRow = NewInlineRow();
        paneRow.Controls.Add(LabelFor(L10n.T("Pane設定数", "Initial panes"), true));
        paneRow.Controls.Add(LabelFor(L10n.T("横：", "Columns:"), true));
        paneRow.Controls.Add(paneColumns);
        paneRow.Controls.Add(LabelFor(L10n.T("縦：", "Rows:"), true));
        paneRow.Controls.Add(paneRows);

        layout.Controls.Add(maxRow, 0, 0); layout.Controls.Add(sizeRow, 0, 1); layout.Controls.Add(paneRow, 0, 2);
        group.Controls.Add(layout); return group;
    }

    private RoundedGroupPanel BuildPythonGroup()
    {
        var group = CreateGroup(L10n.T("外部ツール", "External tools"));
        var layout = NewGrid(1, 2);

        var fileRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 4, RowCount = 1, Margin = new Padding(0, 0, 0, ScaleLogical(3)),
            Padding = Padding.Empty, BackColor = ThemeColors.GroupBackground
        };
        fileRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleLogical(120)));
        fileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleLogical(44)));
        fileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));

        var browsePython = ButtonFor("...", 42);
        browsePython.Click += (_, _) =>
        {
            using var dialog = new OpenFileDialog { Filter = "Python (python.exe)|python.exe;py.exe|Executable (*.exe)|*.exe" };
            if (dialog.ShowDialog(this) == DialogResult.OK) pythonExecutable.Text = dialog.FileName;
        };
        var pythonLabel = LabelFor(L10n.T("Python実行ファイル", "Python executable"));
        pythonLabel.AutoEllipsis = false;
        pythonLabel.AutoSize = true;
        pythonLabel.MinimumSize = Size.Empty;
        fileRow.Controls.Add(pythonLabel, 0, 0);
        pythonExecutable.Dock = DockStyle.Fill;
        pythonExecutable.MinimumSize = new Size(ScaleLogical(80), ScaleLogical(28));
        pythonExecutable.Width = ScaleLogical(120);
        fileRow.Controls.Add(pythonExecutable, 1, 0);
        fileRow.Controls.Add(browsePython, 2, 0);
        fileRow.Resize += (_, _) =>
        {
            var labelWidth = pythonLabel.PreferredSize.Width + pythonLabel.Margin.Horizontal;
            var browseWidth = ScaleLogical(44);
            var available = fileRow.ClientSize.Width - labelWidth - browseWidth;
            fileRow.ColumnStyles[1].Width = Math.Clamp(available, ScaleLogical(80), ScaleLogical(120));
        };

        var buttonRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 4, RowCount = 1, Margin = new Padding(0, ScaleLogical(2), 0, 0),
            Padding = Padding.Empty, BackColor = ThemeColors.GroupBackground
        };
        buttonRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
        buttonRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        buttonRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        buttonRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var openTools = ButtonForMeasured(L10n.T("Toolsフォルダ", "Open Tools"));
        openTools.Click += (_, _) =>
        {
            Directory.CreateDirectory(ScriptToolManager.ToolsRoot);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{ScriptToolManager.ToolsRoot}\"") { UseShellExecute = true });
        };
        var reloadTools = ButtonForMeasured(L10n.T("ツール再読込", "Reload tools"));
        reloadTools.Click += (_, _) =>
        {
            foreach (Form form in Application.OpenForms) if (form is MainForm main) main.ReloadScriptTools();
        };
        var testPython = ButtonForMeasured(L10n.T("テスト", "Test"), 72);
        testPython.Click += (_, _) => TestPython();
        buttonRow.Controls.Add(openTools, 1, 0); buttonRow.Controls.Add(reloadTools, 2, 0); buttonRow.Controls.Add(testPython, 3, 0);

        layout.Controls.Add(fileRow, 0, 0); layout.Controls.Add(buttonRow, 0, 1);
        group.Controls.Add(layout); return group;
    }

    private RoundedGroupPanel BuildLogGroup()
    {
        var group = CreateGroup(L10n.T("ログ", "Logging"));
        var layout = NewGrid(2, 2);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleLogical(170)));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddRow(layout, 0, logEnabled, 2);
        layout.Controls.Add(LabelFor(L10n.T("ログ出力レベル", "Log output level")), 0, 1);
        level.Dock = DockStyle.None; level.Width = ScaleLogical(190);
        layout.Controls.Add(level, 1, 1);
        group.Controls.Add(layout); return group;
    }

    private Control BuildButtonArea()
    {
        var area = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty, Padding = Padding.Empty, BackColor = ThemeColors.WindowBackground };
        area.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        area.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleLogical(88)));
        area.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ScaleLogical(88)));
        var cancel = ButtonFor(L10n.T("キャンセル", "Cancel"), 80);
        var ok = ButtonFor("OK", 80, true);
        cancel.Dock = DockStyle.Fill; ok.Dock = DockStyle.Fill;
        cancel.Margin = new Padding(0, 1, ScaleLogical(4), 1); ok.Margin = new Padding(ScaleLogical(4), 1, 0, 1);
        cancel.DialogResult = DialogResult.Cancel; ok.DialogResult = DialogResult.OK;
        cancel.Click += (_, _) => Close(); ok.Click += (_, _) => SaveAndClose();
        area.Controls.Add(cancel, 1, 0); area.Controls.Add(ok, 2, 0);
        AcceptButton = ok; CancelButton = cancel; return area;
    }

    private void FitToWorkingAreaAndPosition()
    {
        var anchor = trayAnchor ?? Cursor.Position;
        var screen = Screen.FromPoint(anchor);
        var area = screen.WorkingArea;
        var margin = ScaleLogical(10);
        var maximumWidth = Math.Max(1, area.Width - margin * 2);
        var maximumHeight = Math.Max(1, area.Height - margin * 2);
        var contentHeight = ContentHost.Padding.Vertical + footer.PreferredSize.Height + groupsRoot.PreferredSize.Height + scrollHost.Padding.Vertical + ScaleLogical(12);
        var desiredHeight = Math.Min(Math.Max(ScaleLogical(500), contentHeight + ScaleLogical(8)), maximumHeight);
        var desiredWidth = Math.Min(600, maximumWidth);
        var minimumWidth = Math.Min(500, maximumWidth);
        var minimumHeight = Math.Min(ScaleLogical(410), maximumHeight);
        MinimumSize = new Size(minimumWidth, minimumHeight);
        Size = new Size(Math.Max(minimumWidth, desiredWidth), Math.Max(minimumHeight, desiredHeight));
        KeepGroupsWithinViewport(); PositionAboveTray(screen, anchor, margin);
    }

    private void PositionAboveTray(Screen screen, Point anchor, int margin)
    {
        var area = screen.WorkingArea;
        var x = Math.Clamp(anchor.X - Width / 2, area.Left + margin, Math.Max(area.Left + margin, area.Right - Width - margin));
        var y = anchor.Y - Height - margin;
        if (y < area.Top + margin) y = Math.Min(area.Bottom - Height - margin, anchor.Y + margin);
        y = Math.Clamp(y, area.Top + margin, Math.Max(area.Top + margin, area.Bottom - Height - margin));
        Location = new Point(x, y);
    }

    private void KeepGroupsWithinViewport()
    {
        var available = scrollHost.ClientSize.Width - scrollHost.Padding.Horizontal;
        if (scrollHost.VerticalScroll.Visible) available -= SystemInformation.VerticalScrollBarWidth;
        groupsRoot.Width = Math.Max(1, available);
    }

    private int ScaleLogical(int value) => Math.Max(1, (int)Math.Round(value * Math.Max(96, DeviceDpi) / 96d));
    private static RoundedGroupPanel CreateGroup(string title) => new() { GroupTitle = title, ForeColor = ThemeColors.GroupTitleText, BackColor = ThemeColors.GroupBackground };

    private static TableLayoutPanel NewGrid(int columns, int rows)
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = columns, RowCount = rows, Margin = Padding.Empty, Padding = Padding.Empty, BackColor = ThemeColors.GroupBackground };
        for (var i = 0; i < rows; i++) grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        return grid;
    }

    private static FlowLayoutPanel NewInlineRow() => new()
    {
        Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.LeftToRight, WrapContents = false,
        Margin = new Padding(0, 0, 0, 3), Padding = Padding.Empty, BackColor = ThemeColors.GroupBackground
    };

    private static void AddRow(TableLayoutPanel table, int row, Control control, int span) { table.Controls.Add(control, 0, row); table.SetColumnSpan(control, span); }
    private static Label LabelFor(string text, bool autoSize = false) => new()
    {
        Text = text, Dock = autoSize ? DockStyle.None : DockStyle.Fill, AutoSize = autoSize,
        MinimumSize = new Size(0, 28), Margin = new Padding(0, 0, 6, 0), TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.White
    };

    private static void StyleCombo(ComboBox combo)
    {
        combo.BackColor = ThemeColors.InputBackground; combo.ForeColor = Color.White; combo.Dock = DockStyle.Fill;
        combo.Margin = new Padding(0, 1, 0, 1); combo.IntegralHeight = false; combo.DropDownHeight = 240; combo.MinimumSize = new Size(145, 28);
    }
    private static void StyleCheck(CheckBox check)
    {
        check.Dock = DockStyle.Fill; check.AutoSize = true; check.MinimumSize = new Size(0, 27);
        check.Margin = Padding.Empty; check.TextAlign = ContentAlignment.MiddleLeft; check.ForeColor = Color.White;
    }
    private static void StyleNumber(PaddedNumericUpDown control, int minimum, int maximum, int value, int width)
    {
        control.Minimum = minimum; control.Maximum = maximum; control.Value = Math.Clamp(value, minimum, maximum);
        control.DecimalPlaces = 0; control.ThousandsSeparator = true; control.TextAlign = HorizontalAlignment.Right; control.LogicalHorizontalPadding = 2;
        control.Width = width; control.Height = 28; control.MinimumSize = new Size(width, 28);
        control.Margin = new Padding(3, 0, 8, 0); control.BackColor = ThemeColors.InputBackground; control.ForeColor = Color.White;
    }
    private static void StyleTextBox(TextBox box)
    {
        box.Margin = new Padding(0, 1, 5, 1); box.MinimumSize = new Size(135, 28);
        box.BackColor = ThemeColors.InputBackground; box.ForeColor = Color.White; box.BorderStyle = BorderStyle.FixedSingle;
    }
    private static RoundedButton ButtonFor(string text, int width, bool primary = false) => new()
    {
        Text = text, Width = width, Height = 30, MinimumSize = new Size(width, 30),
        Margin = new Padding(6, 0, 0, 0), Font = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point), IsPrimary = primary
    };
    private static RoundedButton ButtonForMeasured(string text, int minimumWidth = 0)
    {
        using var font = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point);
        var measured = TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
        return ButtonFor(text, Math.Max(minimumWidth, measured + 24));
    }

    private void TestPython()
    {
        var candidate = pythonExecutable.Text.Trim();
        if (string.IsNullOrWhiteSpace(candidate) || !File.Exists(candidate))
        {
            MessageBox.Show(L10n.T("Python実行ファイルを選択してください。", "Select a Python executable."), Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return;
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
        SettingsStore.Current.LogLevel = logEnabled.Checked ? Enum.Parse<LogLevel>(level.SelectedItem?.ToString() ?? LogLevel.Information.ToString()) : LogLevel.Off;
        SettingsStore.Current.Language = language.SelectedItem?.ToString() ?? "Auto";
        SettingsStore.Current.ShowSplash = splash.Checked;
        SettingsStore.Current.StartHidden = hidden.Checked;
        SettingsStore.Current.RestoreLastGeometry = restoreLast.Checked;
        SettingsStore.Current.MaxWorkspaceWindows = (int)maxWindows.Value;
        SettingsStore.Current.NewWindowWidth = (int)newWidth.Value;
        SettingsStore.Current.NewWindowHeight = (int)newHeight.Value;
        SettingsStore.Current.InitialPaneColumns = (int)paneColumns.Value;
        SettingsStore.Current.InitialPaneRows = (int)paneRows.Value;
        SettingsStore.Current.PythonExecutable = pythonExecutable.Text.Trim();
        SettingsStore.Save(); L10n.Configure(SettingsStore.Current.Language);
        AppLog.Write(LogLevel.Information, $"Settings saved: max={SettingsStore.Current.MaxWorkspaceWindows}, newSize={SettingsStore.Current.NewWindowWidth}x{SettingsStore.Current.NewWindowHeight}, panes={SettingsStore.Current.InitialPaneColumns}x{SettingsStore.Current.InitialPaneRows}");
        DialogResult = DialogResult.OK; Close();
    }
}
