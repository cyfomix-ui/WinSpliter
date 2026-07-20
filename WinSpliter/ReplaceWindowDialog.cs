namespace WinSpliter;

internal sealed class ReplaceWindowDialog : Form
{
    private readonly System.Windows.Forms.Timer _autoCloseTimer = new() { Interval = 1000 };
    private readonly Label _countdown = new();
    private int _secondsRemaining = 5;

    public ReplaceWindowDialog(string currentTitle, string newTitle)
    {
        Text = L10n.T("ウィンドウの入れ替え", "Replace window");
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(500, 244);
        MinimumSize = new Size(470, 234);
        BackColor = Color.FromArgb(30, 30, 34);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10.5f);
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;

        var question = new Label
        {
            Text = L10n.T("この枠には既にウィンドウがあります。入れ替えますか？", "This pane already contains a window. Replace it?"),
            Left = 20,
            Top = 18,
            Width = 460,
            Height = 34,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var current = new Label
        {
            Text = L10n.T($"現在: {currentTitle}", $"Current: {currentTitle}"),
            Left = 20,
            Top = 62,
            Width = 460,
            Height = 30,
            ForeColor = Color.Gainsboro,
            AutoEllipsis = true
        };
        var incoming = new Label
        {
            Text = L10n.T($"新規: {newTitle}", $"New: {newTitle}"),
            Left = 20,
            Top = 96,
            Width = 460,
            Height = 30,
            ForeColor = Color.Gainsboro,
            AutoEllipsis = true
        };

        _countdown.Left = 20;
        _countdown.Top = 132;
        _countdown.Width = 460;
        _countdown.Height = 24;
        _countdown.ForeColor = Color.FromArgb(205, 205, 210);
        _countdown.TextAlign = ContentAlignment.MiddleLeft;
        UpdateCountdownText();

        var yes = new Button
        {
            Text = L10n.T("はい", "Yes"),
            Left = 286,
            Top = 182,
            Width = 92,
            Height = 38,
            DialogResult = DialogResult.Yes,
            FlatStyle = FlatStyle.Flat
        };
        var no = new Button
        {
            Text = L10n.T("いいえ", "No"),
            Left = 388,
            Top = 182,
            Width = 92,
            Height = 38,
            DialogResult = DialogResult.No,
            FlatStyle = FlatStyle.Flat
        };

        Controls.AddRange([question, current, incoming, _countdown, yes, no]);
        AcceptButton = yes;
        CancelButton = no;

        _autoCloseTimer.Tick += AutoCloseTimerTick;
        Shown += (_, _) =>
        {
            _secondsRemaining = 5;
            UpdateCountdownText();
            _autoCloseTimer.Start();
        };
        FormClosed += (_, _) => _autoCloseTimer.Stop();
    }

    private void AutoCloseTimerTick(object? sender, EventArgs e)
    {
        _secondsRemaining--;
        if (_secondsRemaining <= 0)
        {
            _autoCloseTimer.Stop();
            DialogResult = DialogResult.No;
            Close();
            return;
        }
        UpdateCountdownText();
    }

    private void UpdateCountdownText()
    {
        _countdown.Text = L10n.T(
            $"{_secondsRemaining}秒以内に操作がない場合はキャンセルします。",
            $"Cancels automatically in {_secondsRemaining} seconds.");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _autoCloseTimer.Stop();
            _autoCloseTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
