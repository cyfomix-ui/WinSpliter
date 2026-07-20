namespace WinSpliter;

internal sealed class DockPane : Panel
{
    private IntPtr _contextMenuHandle;
    private readonly Label _caption;
    private readonly Button _closeButton;
    private readonly Button _menuButton;
    private readonly PictureBox _snapshot = new();
    private readonly Label _restoreStatus = new();

    internal enum RestoreDisplayState
    {
        None,
        Pending,
        Launching,
        Detecting,
        Attached,
        Placing,
        Placed,
        Failed
    }
    public PaneState State { get; }
    public bool Selected { get; set; }

    public DockPane(PaneState state)
    {
        State = state;
        DoubleBuffered = true;
        BackColor = MainForm.WorkspaceBackColor;
        Margin = new Padding(3);
        Padding = new Padding(5, 28, 5, 5);
        Cursor = Cursors.Default;

        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 24,
            BackColor = Color.FromArgb(48, 48, 52),
            Padding = new Padding(0)
        };

        _caption = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            Text = CaptionText(),
            Padding = new Padding(3, 0, 0, 0)
        };

        _closeButton = new Button
        {
            Dock = DockStyle.Right,
            Width = 27,
            Text = "×",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(48, 48, 52),
            ForeColor = Color.Gainsboro,
            TabStop = false,
            Visible = State.Hwnd == IntPtr.Zero,
            AccessibleName = L10n.T("空の枠を閉じる", "Close empty pane")
        };
        _closeButton.FlatAppearance.BorderSize = 0;
        _closeButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(170, 50, 55);
        _closeButton.Click += (_, _) => RemovePaneRequested?.Invoke(this, EventArgs.Empty);

        _menuButton = new Button
        {
            Dock = DockStyle.Right,
            Width = 31,
            Text = "三",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(48, 48, 52),
            ForeColor = Color.Gainsboro,
            TabStop = false,
            AccessibleName = L10n.T("枠メニュー", "Pane menu")
        };
        _menuButton.FlatAppearance.BorderSize = 0;
        _menuButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(72, 72, 78);
        _menuButton.FlatAppearance.MouseDownBackColor = Color.FromArgb(90, 90, 98);
        _menuButton.Click += (_, _) =>
        {
            var point = _menuButton.PointToScreen(new Point(_menuButton.Width, _menuButton.Height));
            ShowPaneMenu(point);
        };

        header.Controls.Add(_caption);
        header.Controls.Add(_menuButton);
        header.Controls.Add(_closeButton);
        _restoreStatus.Dock = DockStyle.Fill;
        _restoreStatus.TextAlign = ContentAlignment.MiddleCenter;
        _restoreStatus.ForeColor = Color.Gainsboro;
        _restoreStatus.BackColor = MainForm.WorkspaceBackColor;
        _restoreStatus.Font = new Font(Font.FontFamily, 12f, FontStyle.Bold);
        _restoreStatus.Visible = false;

        _snapshot.Dock = DockStyle.Fill;
        _snapshot.SizeMode = PictureBoxSizeMode.StretchImage;
        _snapshot.BackColor = MainForm.WorkspaceBackColor;
        _snapshot.Visible = false;
        Controls.Add(_restoreStatus);
        Controls.Add(_snapshot);
        Controls.Add(header);
        header.BringToFront();

        Click += (_, _) => SelectRequested?.Invoke(this, EventArgs.Empty);
        _caption.Click += (_, _) => SelectRequested?.Invoke(this, EventArgs.Empty);
        DoubleClick += (_, _) => MaximizeRequested?.Invoke(this, EventArgs.Empty);
        _caption.DoubleClick += (_, _) => MaximizeRequested?.Invoke(this, EventArgs.Empty);

        MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Right)
                ShowPaneMenu(PointToScreen(e.Location));
        };
        _caption.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Right)
                ShowPaneMenu(_caption.PointToScreen(e.Location));
        };
    }

    private void ShowPaneMenu(Point screenPoint)
    {
        ContextMenuOpening?.Invoke(this, EventArgs.Empty);

        var popup = new PanePopupMenuForm(
            addRight: () => AddPaneRequested?.Invoke(this, new AddPaneEventArgs(Orientation.Vertical)),
            addBelow: () => AddPaneRequested?.Invoke(this, new AddPaneEventArgs(Orientation.Horizontal)),
            addWindow: () => AddWindowRequested?.Invoke(this, EventArgs.Empty),
            detach: () => DetachRequested?.Invoke(this, EventArgs.Empty));

        popup.Shown += (_, _) =>
        {
            _contextMenuHandle = popup.Handle;
            ContextMenuOpened?.Invoke(this, EventArgs.Empty);
        };
        popup.FormClosed += (_, _) =>
        {
            var closedHandle = _contextMenuHandle;
            _contextMenuHandle = IntPtr.Zero;
            ContextMenuClosed?.Invoke(this, EventArgs.Empty);
            AppLog.Write(LogLevel.Information,
                $"Pane popup closed: pane={State.Index}, popupHwnd=0x{closedHandle.ToInt64():X}");
            popup.Dispose();
        };
        popup.ShowAt(screenPoint);
    }

    public event EventHandler? SelectRequested;
    public event EventHandler? MaximizeRequested;
    public event EventHandler<AddPaneEventArgs>? AddPaneRequested;
    public event EventHandler? AddWindowRequested;
    public event EventHandler? DetachRequested;
    public event EventHandler? RemovePaneRequested;
    public event EventHandler? ContextMenuOpening;
    public event EventHandler? ContextMenuOpened;
    public event EventHandler? ContextMenuClosed;
    public IntPtr ContextMenuHandle => _contextMenuHandle;

    public Rectangle DockRectangleScreen
    {
        get
        {
            var client = new Rectangle(Padding.Left, Padding.Top,
                Math.Max(20, ClientSize.Width - Padding.Horizontal),
                Math.Max(20, ClientSize.Height - Padding.Vertical));
            return RectangleToScreen(client);
        }
    }


    public void SetRestoreStatus(RestoreDisplayState state)
    {
        _restoreStatus.Text = state switch
        {
            RestoreDisplayState.Pending => L10n.T("起動待ち…", "Waiting to start…"),
            RestoreDisplayState.Launching => L10n.T("起動中…", "Launching…"),
            RestoreDisplayState.Detecting => L10n.T("ウィンドウ検出中…", "Detecting window…"),
            RestoreDisplayState.Attached => L10n.T("接続済み…", "Attached…"),
            RestoreDisplayState.Placing => L10n.T("配置中…", "Placing…"),
            RestoreDisplayState.Failed => L10n.T("復元失敗", "Restore failed"),
            _ => string.Empty
        };
        _restoreStatus.Visible = state is not RestoreDisplayState.None and not RestoreDisplayState.Placed;
        if (_restoreStatus.Visible) _restoreStatus.BringToFront();
        foreach (Control control in Controls)
            if (control is Panel) control.BringToFront();
    }

    public void ShowSnapshot(Bitmap? bitmap)
    {
        var old = _snapshot.Image;
        _snapshot.Image = bitmap;
        old?.Dispose();
        _snapshot.Visible = bitmap is not null;
        if (_snapshot.Visible) _snapshot.BringToFront();
        foreach (Control control in Controls)
            if (control is Panel) control.BringToFront();
    }

    public void ClearSnapshot()
    {
        _snapshot.Visible = false;
        var old = _snapshot.Image;
        _snapshot.Image = null;
        old?.Dispose();
    }

    public void RefreshCaption()
    {
        _caption.Text = CaptionText();
        _closeButton.Visible = State.Hwnd == IntPtr.Zero;
        Invalidate();
    }

    private string CaptionText()
    {
        var title = !string.IsNullOrWhiteSpace(State.Label) ? State.Label : $"Pane {State.Index + 1}";
        if (State.Hwnd != IntPtr.Zero && NativeMethods.IsWindow(State.Hwnd))
        {
            var windowTitle = NativeMethods.WindowTitle(State.Hwnd);
            if (!string.IsNullOrWhiteSpace(windowTitle)) title += $"  —  {windowTitle}";
        }
        return title;
    }


    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(MainForm.WorkspaceBackColor);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var color = Color.FromArgb(State.ColorArgb);
        using var pen = new Pen(Selected ? ControlPaint.Light(color, .35f) : color, Selected ? 4 : 2);
        var r = ClientRectangle;
        r.Width -= 1;
        r.Height -= 1;
        e.Graphics.DrawRectangle(pen, r);
    }

    internal sealed class AddPaneEventArgs(Orientation orientation) : EventArgs
    {
        public Orientation Orientation { get; } = orientation;
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkMenuColors()) { }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Color.White : Color.FromArgb(150, 150, 155);
            base.OnRenderItemText(e);
        }
    }

    private sealed class DarkMenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Color.FromArgb(42, 42, 46);
        public override Color MenuItemSelected => Color.FromArgb(75, 75, 84);
        public override Color MenuItemBorder => Color.FromArgb(110, 110, 120);
        public override Color ImageMarginGradientBegin => Color.FromArgb(42, 42, 46);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(42, 42, 46);
        public override Color ImageMarginGradientEnd => Color.FromArgb(42, 42, 46);
    }
}
