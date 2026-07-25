namespace WinSpliter;

internal static class PromptDialog
{
    public static string? Show(IWin32Window owner, string title, string label, string initial)
    {
        using var f = new Form
        {
            Text = title,
            StartPosition = FormStartPosition.Manual,
            AutoScaleMode = AutoScaleMode.Dpi,
            ClientSize = new Size(480, 190),
            MinimumSize = new Size(450, 180),
            BackColor = Color.FromArgb(30, 30, 34),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 10.5f),
            ShowInTaskbar = false
        };
        var l = new Label
        {
            Text = label,
            Left = 18,
            Top = 18,
            Width = 430,
            Height = 32,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var t = new TextBox
        {
            Text = initial,
            Left = 18,
            Top = 58,
            Width = 442,
            Height = 34,
            BackColor = Color.FromArgb(50, 50, 55),
            ForeColor = Color.White
        };
        var ok = new Button
        {
            Text = "OK",
            Left = 268,
            Top = 126,
            Width = 92,
            Height = 38,
            DialogResult = DialogResult.OK,
            FlatStyle = FlatStyle.Flat
        };
        var c = new Button
        {
            Text = L10n.T("キャンセル", "Cancel"),
            Left = 368,
            Top = 126,
            Width = 92,
            Height = 38,
            DialogResult = DialogResult.Cancel,
            FlatStyle = FlatStyle.Flat
        };
        f.Controls.AddRange([l, t, ok, c]);
        f.AcceptButton = ok;
        f.CancelButton = c;
        f.Shown += (_, _) =>
        {
            var ownerRect = owner is Control control && control.IsHandleCreated
                ? control.RectangleToScreen(control.ClientRectangle)
                : Screen.FromPoint(Cursor.Position).WorkingArea;
            var screen = Screen.FromRectangle(ownerRect).WorkingArea;
            var x = ownerRect.Left + (ownerRect.Width - f.Width) / 2;
            var y = ownerRect.Top + Math.Max(8, (ownerRect.Height - f.Height) / 2);
            x = Math.Clamp(x, screen.Left, screen.Right - f.Width);
            y = Math.Clamp(y, screen.Top, screen.Bottom - f.Height);
            f.Location = new Point(x, y);
            t.SelectAll();
            t.Focus();
        };
        var result = owner is MainForm main ? main.ShowModal(f) : f.ShowDialog(owner);
        return result == DialogResult.OK ? t.Text.Trim() : null;
    }
}
