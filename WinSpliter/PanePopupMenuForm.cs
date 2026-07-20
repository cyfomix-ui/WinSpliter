namespace WinSpliter;

internal sealed class PanePopupMenuForm : Form
{
    private readonly Action _addRight;
    private readonly Action _addBelow;
    private readonly Action _addWindow;
    private readonly Action _detach;

    public PanePopupMenuForm(Action addRight, Action addBelow, Action addWindow, Action detach)
    {
        _addRight = addRight;
        _addBelow = addBelow;
        _addWindow = addWindow;
        _detach = detach;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Color.FromArgb(42, 42, 46);
        Padding = new Padding(1);
        AutoScaleMode = AutoScaleMode.Dpi;
        Width = 190;

        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.FromArgb(42, 42, 46),
            Padding = new Padding(0),
            Margin = Padding.Empty
        };

        panel.Controls.Add(MenuButton(L10n.T("右側へ枠を追加", "Add pane to right"), _addRight));
        panel.Controls.Add(MenuButton(L10n.T("下側へ枠を追加", "Add pane below"), _addBelow));
        panel.Controls.Add(new Panel { Width = 188, Height = 1, BackColor = Color.FromArgb(82, 82, 88), Margin = new Padding(0, 3, 0, 3) });
        panel.Controls.Add(MenuButton(L10n.T("ウィンドウを追加", "Add window"), _addWindow));
        panel.Controls.Add(MenuButton(L10n.T("切り離し", "Detach"), _detach));

        Controls.Add(panel);
        ClientSize = new Size(190, 132);
        Deactivate += (_, _) => Close();
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    protected override bool ShowWithoutActivation => false;

    public void ShowAt(Point screenPoint)
    {
        var area = Screen.FromPoint(screenPoint).WorkingArea;
        var x = Math.Min(screenPoint.X, area.Right - Width);
        var y = Math.Min(screenPoint.Y, area.Bottom - Height);
        Location = new Point(Math.Max(area.Left, x), Math.Max(area.Top, y));
        Show();
        Activate();
    }

    private Button MenuButton(string text, Action action)
    {
        var button = new Button
        {
            Text = text,
            TextAlign = ContentAlignment.MiddleLeft,
            Width = 188,
            Height = 29,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(42, 42, 46),
            ForeColor = Color.White,
            Margin = Padding.Empty,
            Padding = new Padding(10, 0, 0, 0),
            TabStop = false
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(68, 68, 74);
        button.FlatAppearance.MouseDownBackColor = Color.FromArgb(84, 84, 92);
        button.Click += (_, _) =>
        {
            Close();
            action();
        };
        return button;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Color.FromArgb(100, 100, 108));
        var r = ClientRectangle;
        r.Width -= 1;
        r.Height -= 1;
        e.Graphics.DrawRectangle(pen, r);
    }
}
