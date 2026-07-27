namespace WinSpliter;

/// <summary>
/// Non-activating black backing surface kept below MainForm. MainForm's pane Region
/// hole reveals this surface as a fallback, while the managed pane HWND remains above
/// MainForm and therefore cannot be covered by the backing.
/// It prevents unrelated desktop windows from becoming visible through the frame Region hole.
/// </summary>
internal sealed class PaneBackingWindow : Form
{
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExTransparent = 0x00000020;
    private const int WmNcHitTest = 0x0084;
    private const int WmMouseActivate = 0x0021;
    private const int HtTransparent = -1;
    private const int MaNoActivate = 3;

    internal int PaneIndex { get; }

    internal PaneBackingWindow(int paneIndex)
    {
        PaneIndex = paneIndex;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = MainForm.WorkspaceBackColor;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        ControlBox = false;
        TabStop = false;
        Text = string.Empty;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WsExToolWindow | WsExNoActivate | WsExTransparent;
            return cp;
        }
    }


    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmNcHitTest)
        {
            m.Result = (IntPtr)HtTransparent;
            return;
        }

        if (m.Msg == WmMouseActivate)
        {
            m.Result = (IntPtr)MaNoActivate;
            return;
        }

        base.WndProc(ref m);
    }

    protected override void OnPaintBackground(PaintEventArgs e) =>
        e.Graphics.Clear(MainForm.WorkspaceBackColor);
}
