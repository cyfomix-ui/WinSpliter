using System.Drawing.Drawing2D;

namespace WinSpliter;

internal sealed class RoundedButton : Button
{
    private bool _mouseOver;
    private bool _mouseDown;

    internal bool IsPrimary { get; set; }

    internal RoundedButton()
    {
        DoubleBuffered = true;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
        TextAlign = ContentAlignment.MiddleCenter;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _mouseOver = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _mouseOver = false;
        _mouseDown = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        if (mevent.Button == MouseButtons.Left)
            _mouseDown = true;
        Invalidate();
        base.OnMouseDown(mevent);
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        _mouseDown = false;
        Invalidate();
        base.OnMouseUp(mevent);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        pevent.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        pevent.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

        var scale = Math.Max(1f, DeviceDpi / 96f);
        var radius = Math.Max(5f, 6f * scale);
        var borderWidth = Math.Max(1f, scale);
        var bounds = new RectangleF(borderWidth / 2f, borderWidth / 2f,
            Math.Max(1f, ClientSize.Width - borderWidth),
            Math.Max(1f, ClientSize.Height - borderWidth));

        var background = ResolveBackground();
        var border = IsPrimary ? ThemeColors.PrimaryButtonBorder : ThemeColors.ButtonBorder;
        var foreground = Enabled ? ThemeColors.ButtonText : ThemeColors.ButtonDisabledText;

        using var path = CreateRoundedRectangle(bounds, radius);
        using var fill = new SolidBrush(background);
        using var pen = new Pen(border, borderWidth);
        pevent.Graphics.FillPath(fill, path);
        pevent.Graphics.DrawPath(pen, path);

        if (Focused && ShowFocusCues)
        {
            var focusBounds = Rectangle.Inflate(ClientRectangle, -ScaleLogical(4), -ScaleLogical(4));
            ControlPaint.DrawFocusRectangle(pevent.Graphics, focusBounds, foreground, background);
        }

        TextRenderer.DrawText(pevent.Graphics, Text, Font, ClientRectangle, foreground,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine);
    }

    private Color ResolveBackground()
    {
        if (!Enabled)
            return ThemeColors.ButtonDisabledBackground;
        if (_mouseDown)
            return IsPrimary ? ThemeColors.PrimaryButtonPressed : ThemeColors.ButtonPressed;
        if (_mouseOver)
            return IsPrimary ? ThemeColors.PrimaryButtonHover : ThemeColors.ButtonHover;
        return IsPrimary ? ThemeColors.PrimaryButtonBackground : ThemeColors.ButtonBackground;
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
