namespace WinSpliter;

internal sealed class ProportionalSplitContainer : SplitContainer
{
    private const int LogicalPanelMinSize = 80;
    private bool _applying;
    private float _splitRatio = 0.5f;

    public float SplitRatio
    {
        get => _splitRatio;
        set
        {
            _splitRatio = Math.Clamp(value, 0.08f, 0.92f);
            ApplyRatioWhenPossible();
        }
    }

    public ProportionalSplitContainer()
    {
        Dock = DockStyle.Fill;
        IsSplitterFixed = false;
        SplitterWidth = 7;

        // Do not set Panel1MinSize/Panel2MinSize here. During construction a
        // nested SplitContainer can be only a few pixels wide/high and WinForms
        // validates those properties immediately against SplitterDistance.
        // That validation caused the startup crash before the form was shown.
        Panel1MinSize = 0;
        Panel2MinSize = 0;

        BackColor = Color.FromArgb(70, 70, 76);
        Panel1.BackColor = MainForm.WorkspaceBackColor;
        Panel2.BackColor = MainForm.WorkspaceBackColor;
        TabStop = false;

        SplitterMoved += HandleSplitterMoved;
        Layout += (_, _) => ApplyRatioWhenPossible();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyRatioWhenPossible();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        ApplyRatioWhenPossible();
    }

    private void HandleSplitterMoved(object? sender, SplitterEventArgs e)
    {
        if (_applying || !IsHandleCreated || IsDisposed)
            return;

        var available = AvailableLength();
        if (available <= 0)
            return;

        _splitRatio = Math.Clamp(
            (float)SplitterDistance / available,
            0.02f,
            0.98f);
    }

    private int AvailableLength()
        => Math.Max(
            0,
            (Orientation == Orientation.Vertical ? ClientSize.Width : ClientSize.Height)
            - SplitterWidth);

    private void ApplyRatioWhenPossible()
    {
        if (_applying || IsDisposed || !IsHandleCreated)
            return;

        var available = AvailableLength();
        if (available <= 1)
            return;

        // Enforce a useful minimum only when enough space exists. For very
        // small transient sizes, allow the splitter to occupy any valid pixel
        // rather than asking WinForms to satisfy impossible Panel MinSizes.
        var minimum = available >= LogicalPanelMinSize * 2
            ? LogicalPanelMinSize
            : 0;
        var maximum = available >= LogicalPanelMinSize * 2
            ? available - LogicalPanelMinSize
            : available;

        if (maximum < minimum)
            return;

        var desired = Math.Clamp(
            (int)Math.Round(available * _splitRatio),
            minimum,
            maximum);

        try
        {
            _applying = true;
            if (SplitterDistance != desired)
                SplitterDistance = desired;
        }
        catch (InvalidOperationException)
        {
            // A later Layout/SizeChanged event retries after parent layout.
        }
        catch (ArgumentOutOfRangeException)
        {
            // Defensive guard for transient native layout states.
        }
        finally
        {
            _applying = false;
        }
    }
}
