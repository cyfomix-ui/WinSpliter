using System.Drawing.Drawing2D;

namespace WinSpliter;

internal sealed class RoundedGroupPanel : Panel
{
    private string _groupTitle = string.Empty;
    private int _lastDpi;

    internal string GroupTitle
    {
        get => _groupTitle;
        set
        {
            if (_groupTitle == value) return;
            _groupTitle = value ?? string.Empty;
            Invalidate();
        }
    }

    internal RoundedGroupPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = ThemeColors.GroupBackground;
        ForeColor = ThemeColors.GroupTitleText;
        Dock = DockStyle.Top;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        UpdateScaledMetrics();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateScaledMetrics();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        UpdateScaledMetrics();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        if (_lastDpi != DeviceDpi) UpdateScaledMetrics();
        base.OnLayout(levent);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

        var scale = Math.Max(1f, DeviceDpi / 96f);
        var radius = Math.Max(6f, 7f * scale);
        var lineWidth = Math.Max(1f, scale);
        var captionOffset = Math.Max(5f, 6f * scale);
        var inset = lineWidth / 2f + 1f;
        var bounds = new RectangleF(inset, inset + captionOffset,
            Math.Max(1f, ClientSize.Width - inset * 2f),
            Math.Max(1f, ClientSize.Height - inset * 2f - captionOffset));

        using var path = CreateRoundedRectangle(bounds, radius);
        using var background = new SolidBrush(ThemeColors.GroupBackground);
        using var pen = new Pen(ThemeColors.GroupBorder, lineWidth);
        e.Graphics.FillPath(background, path);
        e.Graphics.DrawPath(pen, path);

        if (string.IsNullOrWhiteSpace(GroupTitle)) return;

        using var titleFont = new Font(Font.FontFamily, Font.Size + 0.5f, FontStyle.Bold, GraphicsUnit.Point);
        var titleSize = TextRenderer.MeasureText(GroupTitle, titleFont, Size.Empty,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        var titleLeft = ScaleLogical(14);
        var titleTop = 0;
        var titleBackground = new Rectangle(titleLeft - ScaleLogical(4), titleTop,
            titleSize.Width + ScaleLogical(8), titleSize.Height + ScaleLogical(1));
        using var titleBrush = new SolidBrush(ThemeColors.GroupBackground);
        e.Graphics.FillRectangle(titleBrush, titleBackground);
        TextRenderer.DrawText(e.Graphics, GroupTitle, titleFont, new Point(titleLeft, titleTop),
            ThemeColors.GroupTitleText, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
    }

    private void UpdateScaledMetrics()
    {
        _lastDpi = DeviceDpi;
        Padding = new Padding(ScaleLogical(12), ScaleLogical(24), ScaleLogical(12), ScaleLogical(7));
        Margin = new Padding(0, 0, 0, ScaleLogical(6));
        Invalidate();
        PerformLayout();
    }

    private int ScaleLogical(int value) =>
        Math.Max(1, (int)Math.Round(value * Math.Max(96, DeviceDpi) / 96d));

    private static GraphicsPath CreateRoundedRectangle(RectangleF bounds, float radius)
    {
        var diameter = Math.Min(radius * 2f, Math.Min(bounds.Width, bounds.Height));
        var path = new GraphicsPath();
        if (diameter <= 1f)
        {
            path.AddRectangle(bounds);
            path.CloseFigure();
            return path;
        }
        var arc = new RectangleF(bounds.X, bounds.Y, diameter, diameter);
        path.AddArc(arc, 180, 90);
        arc.X = bounds.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = bounds.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = bounds.X;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }
}
