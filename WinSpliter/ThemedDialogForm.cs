using System.Runtime.InteropServices;

namespace WinSpliter;

/// <summary>
/// DPI-aware borderless dialog shell with an application-drawn title bar.
/// Keeps normal window move, resize, maximize/restore, keyboard and close behavior.
/// </summary>
internal class ThemedDialogForm : Form
{
    private const int WmNchittest = 0x0084;
    private const int WmSyscommand = 0x0112;
    private const int ScKeymenu = 0xF100;
    private const int Htclient = 1;
    private const int Htcaption = 2;
    private const int Htleft = 10;
    private const int Htright = 11;
    private const int Httop = 12;
    private const int Httopleft = 13;
    private const int Httopright = 14;
    private const int Htbottom = 15;
    private const int Htbottomleft = 16;
    private const int Htbottomright = 17;
    private const int WmNclbuttondown = 0x00A1;

    private readonly Panel _titleBar = new();
    private readonly Label _titleLabel = new();
    private readonly Button _minimizeButton = new();
    private readonly Button _maximizeButton = new();
    private readonly Button _closeButton = new();
    private readonly Panel _contentHost = new();

    protected Panel ContentHost => _contentHost;

    protected ThemedDialogForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        DoubleBuffered = true;
        KeyPreview = true;
        Padding = new Padding(1);

        _titleBar.Dock = DockStyle.Top;
        _titleBar.Height = 42;
        _titleBar.Padding = new Padding(12, 0, 0, 0);

        _titleLabel.Dock = DockStyle.Fill;
        _titleLabel.AutoEllipsis = true;
        _titleLabel.TextAlign = ContentAlignment.MiddleLeft;
        _titleLabel.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold, GraphicsUnit.Point);

        ConfigureCaptionButton(_minimizeButton, "—");
        ConfigureCaptionButton(_maximizeButton, "□");
        ConfigureCaptionButton(_closeButton, "×");
        _closeButton.Font = new Font("Segoe UI", 15f, FontStyle.Regular, GraphicsUnit.Point);

        _minimizeButton.Click += (_, _) => WindowState = FormWindowState.Minimized;
        _maximizeButton.Click += (_, _) => ToggleMaximizeRestore();
        _closeButton.Click += (_, _) => Close();

        _titleBar.Controls.Add(_titleLabel);
        _titleBar.Controls.Add(_minimizeButton);
        _titleBar.Controls.Add(_maximizeButton);
        _titleBar.Controls.Add(_closeButton);

        _contentHost.Dock = DockStyle.Fill;
        _contentHost.BackColor = ThemeColors.WindowBackground;

        Controls.Add(_contentHost);
        Controls.Add(_titleBar);

        _titleBar.MouseDown += TitleBarMouseDown;
        _titleLabel.MouseDown += TitleBarMouseDown;
        _titleBar.DoubleClick += (_, _) => ToggleMaximizeRestore();
        _titleLabel.DoubleClick += (_, _) => ToggleMaximizeRestore();

        Activated += (_, _) => ApplyCaptionState(true);
        Deactivate += (_, _) => ApplyCaptionState(false);
        TextChanged += (_, _) => _titleLabel.Text = Text;
        Resize += (_, _) => UpdateMaximizeGlyph();
        Shown += (_, _) => ApplyCaptionState(Focused || ContainsFocus);

        ApplyCaptionState(false);
    }

    private static void ConfigureCaptionButton(Button button, string text)
    {
        button.Text = text;
        button.Dock = DockStyle.Right;
        button.Width = 46;
        button.Margin = Padding.Empty;
        button.TabStop = false;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.Font = new Font("Segoe UI", 11f, FontStyle.Regular, GraphicsUnit.Point);
        button.TextAlign = ContentAlignment.MiddleCenter;
        button.UseVisualStyleBackColor = false;
    }

    private void ApplyCaptionState(bool active)
    {
        var background = active ? ThemeColors.TitleActive : ThemeColors.TitleInactive;
        var foreground = active ? ThemeColors.TitleActiveText : ThemeColors.TitleInactiveText;
        _titleBar.BackColor = background;
        _titleLabel.BackColor = background;
        _titleLabel.ForeColor = foreground;
        foreach (var button in new[] { _minimizeButton, _maximizeButton, _closeButton })
        {
            button.BackColor = background;
            button.ForeColor = foreground;
            button.FlatAppearance.MouseOverBackColor = active
                ? ThemeColors.TitleButtonHover
                : ThemeColors.TitleInactiveButtonHover;
            button.FlatAppearance.MouseDownBackColor = ThemeColors.TitleButtonPressed;
        }
        Invalidate();
    }

    private void TitleBarMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
            return;
        ReleaseCapture();
        SendMessage(Handle, WmNclbuttondown, (IntPtr)Htcaption, IntPtr.Zero);
    }

    private void ToggleMaximizeRestore()
    {
        if (!MaximizeBox)
            return;
        WindowState = WindowState == FormWindowState.Maximized
            ? FormWindowState.Normal
            : FormWindowState.Maximized;
    }

    private void UpdateMaximizeGlyph() =>
        _maximizeButton.Text = WindowState == FormWindowState.Maximized ? "❐" : "□";

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmNchittest && WindowState == FormWindowState.Normal)
        {
            base.WndProc(ref m);
            if ((int)m.Result != Htclient)
                return;

            var point = PointToClient(new Point(
                unchecked((short)(long)m.LParam),
                unchecked((short)((long)m.LParam >> 16))));
            var grip = Math.Max(6, (int)Math.Round(8 * DeviceDpi / 96d));
            var left = point.X <= grip;
            var right = point.X >= ClientSize.Width - grip;
            var top = point.Y <= grip;
            var bottom = point.Y >= ClientSize.Height - grip;

            if (left && top) m.Result = (IntPtr)Httopleft;
            else if (right && top) m.Result = (IntPtr)Httopright;
            else if (left && bottom) m.Result = (IntPtr)Htbottomleft;
            else if (right && bottom) m.Result = (IntPtr)Htbottomright;
            else if (left) m.Result = (IntPtr)Htleft;
            else if (right) m.Result = (IntPtr)Htright;
            else if (top) m.Result = (IntPtr)Httop;
            else if (bottom) m.Result = (IntPtr)Htbottom;
            return;
        }

        // Preserve Alt+Space access to the system menu on a borderless form.
        if (m.Msg == WmSyscommand && ((int)m.WParam & 0xFFF0) == ScKeymenu)
        {
            base.WndProc(ref m);
            return;
        }

        base.WndProc(ref m);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(ThemeColors.WindowBorder);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
