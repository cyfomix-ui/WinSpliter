namespace WinSpliter;

internal sealed class SplashForm : Form
{
    private readonly Image? _splashImage;

    public SplashForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        TopMost = true;
        ClientSize = new Size(1000, 560);
        BackColor = Color.Black;

        _splashImage = AppResources.LoadImage("WinSpliter.Assets.WinSpliterSplash.png");
        if (_splashImage is not null)
        {
            BackgroundImage = _splashImage;
            BackgroundImageLayout = ImageLayout.Stretch;
        }
        else
        {
            Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Text = "WinSpliter v1.03",
                Font = new Font("Segoe UI", 42, FontStyle.Bold),
                ForeColor = Color.Gold,
                BackColor = Color.FromArgb(22, 22, 24),
                TextAlign = ContentAlignment.MiddleCenter
            });
        }
    
        Controls.Add(new Label
        {
            AutoSize = true,
            Text = "v1.03",
            Font = new Font("Segoe UI", 14, FontStyle.Bold),
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            Anchor = AnchorStyles.Right | AnchorStyles.Bottom,
            Location = new Point(ClientSize.Width - 85, ClientSize.Height - 42)
        });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _splashImage?.Dispose();
        base.Dispose(disposing);
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000; return cp; }
    }
}
