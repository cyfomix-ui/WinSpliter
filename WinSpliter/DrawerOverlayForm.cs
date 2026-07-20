namespace WinSpliter;

/// <summary>
/// Hosts the tool drawer in its own top-level overlay window.
/// A child control inside MainForm cannot be placed above the Explorer,
/// Terminal, or editor windows managed by WinSpliter, so the drawer must
/// live in a separate window just like the ribbon overlay.
/// </summary>
internal sealed class DrawerOverlayForm : Form
{
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    public DrawerOverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(31, 31, 35);
        TopMost = true;
        KeyPreview = true;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOOLWINDOW;
            return cp;
        }
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        Deactivated?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? Deactivated;

    public void KeepAboveManagedWindows()
    {
        if (!IsHandleCreated || IsDisposed) return;

        NativeMethods.SetWindowPos(
            Handle,
            NativeMethods.HWND_TOPMOST,
            Left,
            Top,
            Width,
            Height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }
}
