using System.Runtime.InteropServices;

namespace WinSpliter;

internal sealed class PaddedNumericUpDown : NumericUpDown
{
    private const int EmSetMargins = 0x00D3;
    private const int EcLeftMargin = 0x0001;
    private const int EcRightMargin = 0x0002;

    private int logicalHorizontalPadding = 2;

    public int LogicalHorizontalPadding
    {
        get => logicalHorizontalPadding;
        set
        {
            logicalHorizontalPadding = Math.Max(0, value);
            ApplyTextMargins();
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyTextMargins();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        ApplyTextMargins();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ApplyTextMargins();
    }

    private void ApplyTextMargins()
    {
        if (!IsHandleCreated || Controls.Count == 0)
        {
            return;
        }

        var edit = Controls.OfType<TextBox>().FirstOrDefault();
        if (edit is null || !edit.IsHandleCreated)
        {
            return;
        }

        var padding = Math.Max(0, LogicalToDeviceUnits(logicalHorizontalPadding));
        var packedMargins = (IntPtr)((padding << 16) | (padding & 0xFFFF));
        _ = SendMessage(edit.Handle, EmSetMargins, (IntPtr)(EcLeftMargin | EcRightMargin), packedMargins);
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
