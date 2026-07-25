using System.Diagnostics;

namespace WinSpliter;

internal sealed class AboutForm : Form
{
    private const string GitHubUrl = "https://github.com/cyfomix-ui/WinSpliter";

    public AboutForm()
    {
        Text = L10n.T("WinSpliterについて", "About WinSpliter");
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Color.FromArgb(24, 24, 27);
        ForeColor = Color.WhiteSmoke;
        ClientSize = new Size(860, 520);
        Font = new Font("Segoe UI", 10.5f);
        Icon = AppResources.LoadApplicationIcon();

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(22),
            ColumnCount = 2,
            RowCount = 2,
            BackColor = BackColor
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 205));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));

        var imagePanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 205,
            BackColor = Color.FromArgb(12, 12, 14),
            Padding = new Padding(10),
            Margin = new Padding(0, 6, 22, 0)
        };
        var image = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            Image = AppResources.LoadImage("WinSpliter.Assets.WinSpliterIcon.png")
        };
        imagePanel.Controls.Add(image);
        root.Controls.Add(imagePanel, 0, 0);

        var content = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = false,
            Padding = new Padding(0, 4, 0, 0),
            BackColor = BackColor
        };

        content.Controls.Add(NewLabel("WinSpliter v1.03", 17f, FontStyle.Regular, 560, 42));
        content.Controls.Add(NewLabel(
            L10n.T(
                "複数のアプリケーションウィンドウを、一つの大枠内へ分割配置して管理するWindows用ワークスペースツールです。",
                "A Windows workspace tool that arranges and manages multiple application windows inside one divided frame."),
            11.5f, FontStyle.Regular, 560, 88));
        content.Controls.Add(NewLabel(
            L10n.T(
                "Explorer、PowerShell、エディター、ブラウザーなどをPaneへ配置し、ジオメトリ保存・復元や外部Script Toolを利用できます。",
                "Place Explorer, PowerShell, editors, browsers, and other apps into panes, then save and restore geometry or use external Script Tools."),
            10.5f, FontStyle.Regular, 560, 88));
        content.Controls.Add(NewLabel("GitHub:", 10.5f, FontStyle.Bold, 560, 28));

        var link = new LinkLabel
        {
            Text = GitHubUrl,
            AutoSize = true,
            LinkColor = Color.FromArgb(110, 175, 255),
            ActiveLinkColor = ThemeColors.HamburgerAccent,
            VisitedLinkColor = Color.FromArgb(160, 135, 230),
            Margin = new Padding(0, 0, 0, 18)
        };
        link.LinkClicked += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(GitHubUrl) { UseShellExecute = true }); }
            catch (Exception ex) { AppLog.Write(LogLevel.Warning, "GitHub link open failed", ex); }
        };
        content.Controls.Add(link);
        content.Controls.Add(NewLabel("© 2026 cyfomix-ui", 10f, FontStyle.Regular, 560, 28));
        content.Controls.Add(NewLabel(L10n.T("ライセンス: MIT License", "License: MIT License"), 10f, FontStyle.Regular, 560, 28));
        root.Controls.Add(content, 1, 0);

        var ok = new Button
        {
            Text = "OK",
            DialogResult = DialogResult.OK,
            Anchor = AnchorStyles.Right | AnchorStyles.Bottom,
            Width = 112,
            Height = 36,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(46, 46, 52),
            ForeColor = Color.WhiteSmoke
        };
        ok.FlatAppearance.BorderColor = Color.FromArgb(100, 100, 110);
        var buttonPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(0, 8, 0, 0)
        };
        buttonPanel.Controls.Add(ok);
        root.SetColumnSpan(buttonPanel, 2);
        root.Controls.Add(buttonPanel, 0, 1);

        Controls.Add(root);
        AcceptButton = ok;
        CancelButton = ok;
    }

    private Label NewLabel(string text, float size, FontStyle style, int width, int height) => new()
    {
        Text = text,
        Font = new Font("Segoe UI", size, style),
        ForeColor = Color.WhiteSmoke,
        BackColor = Color.Transparent,
        Width = width,
        Height = height,
        AutoSize = false,
        Margin = new Padding(0, 0, 0, 7)
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (Control control in Controls)
                DisposeImages(control);
        }
        base.Dispose(disposing);
    }

    private static void DisposeImages(Control control)
    {
        if (control is PictureBox picture)
        {
            picture.Image?.Dispose();
            picture.Image = null;
        }
        foreach (Control child in control.Controls)
            DisposeImages(child);
    }
}
