namespace WinSpliter;

internal sealed class RibbonOverlayForm : Form
{
    private bool _showExpandedBorder;

    internal bool ShowExpandedBorder
    {
        get => _showExpandedBorder;
        set
        {
            if (_showExpandedBorder == value) return;
            _showExpandedBorder = value;
            UpdateBorderPadding();
            Invalidate(true);
        }
    }
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    public RibbonOverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(31, 31, 35);
        TopMost = true;
        AutoScroll = false;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
    }

    protected override bool ShowWithoutActivation => true;

    private void UpdateBorderPadding()
    {
        int thickness = _showExpandedBorder ? Math.Max(1, (int)Math.Ceiling(2f * DeviceDpi / 96f)) : 0;
        Padding = new Padding(thickness);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        UpdateBorderPadding();
        Invalidate(true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        float thickness = Math.Max(1f, 2f * DeviceDpi / 96f);
        if (!_showExpandedBorder ||
            ClientSize.Width < thickness * 2f ||
            ClientSize.Height < thickness * 2f)
            return;
        using var pen = new Pen(ThemeColors.HamburgerAccent, thickness)
        {
            Alignment = System.Drawing.Drawing2D.PenAlignment.Inset
        };
        float inset = thickness / 2f;
        var rect = new RectangleF(
            inset,
            inset,
            Math.Max(0, ClientSize.Width - thickness),
            Math.Max(0, ClientSize.Height - thickness));
        e.Graphics.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            return cp;
        }
    }

    public void KeepAboveManagedWindows()
    {
        if (!IsHandleCreated) return;
        NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST,
            Left, Top, Width, Height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }
}
