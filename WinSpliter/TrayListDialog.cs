namespace WinSpliter;

internal sealed class TrayListDialog<T> : Form where T : class
{
    private readonly ListBox _list = new();
    private readonly Panel _listBorder = new();
    private readonly Panel _listPadding = new();
    private readonly Button _rename = new();
    private readonly Button _delete = new();
    private readonly Button _close = new();
    private readonly List<T> _items;
    private readonly Func<T, string> _text;
    private readonly Action<T> _deleteAction;
    private readonly Func<IWin32Window, T, T?>? _renameAction;

    public TrayListDialog(string title, IReadOnlyList<T> items, Func<T, string> text, Action<T> deleteAction, Func<IWin32Window, T, T?>? renameAction = null)
    {
        _items = items.ToList();
        _text = text;
        _deleteAction = deleteAction;
        _renameAction = renameAction;
        Text = title;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(520, 360);
        MinimumSize = new Size(420, 280);
        BackColor = Color.FromArgb(28, 28, 31);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10.5f);

        _list.Dock = DockStyle.Fill;
        _list.BackColor = Color.FromArgb(20, 20, 23);
        _list.ForeColor = Color.White;
        _list.BorderStyle = BorderStyle.None;
        _list.IntegralHeight = false;
        _list.ItemHeight = 28;

        _listBorder.Dock = DockStyle.Fill;
        _listBorder.Padding = new Padding(1);
        _listBorder.Margin = Padding.Empty;
        _listBorder.BackColor = Color.FromArgb(104, 104, 118);

        _listPadding.Dock = DockStyle.Fill;
        _listPadding.Padding = new Padding(8);
        _listPadding.Margin = Padding.Empty;
        _listPadding.BackColor = Color.FromArgb(28, 28, 31);
        _listPadding.Controls.Add(_list);
        _listBorder.Controls.Add(_listPadding);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = 58, FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(8, 10, 8, 8), WrapContents = false
        };
        _rename.Text = L10n.T("名前変更", "Rename");
        _delete.Text = L10n.T("削除", "Delete");
        _close.Text = L10n.T("閉じる", "Close");
        foreach (var b in new[] { _rename, _delete, _close })
        {
            b.Width = 110; b.Height = 36; b.Margin = new Padding(8, 0, 0, 0);
            b.FlatStyle = FlatStyle.Flat; b.BackColor = Color.FromArgb(65,65,72); b.ForeColor = Color.White;
        }
        _rename.Visible = _renameAction is not null;
        _rename.Click += (_, _) => RenameSelected();
        _delete.Click += (_, _) => DeleteSelected();
        _close.Click += (_, _) => Close();
        buttons.Controls.Add(_close); buttons.Controls.Add(_delete); buttons.Controls.Add(_rename);
        Controls.Add(_listBorder); Controls.Add(buttons);
        Deactivate += (_, _) => BeginInvoke((Action)CloseWhenFocusLeaves);
        RefreshItems();
    }


    private void CloseWhenFocusLeaves()
    {
        if (IsDisposed || Disposing || !Visible) return;

        // A rename/prompt dialog owned by this list may temporarily take focus.
        // Keep the list alive until that child dialog is closed.
        if (OwnedForms.Any(form => form.Visible)) return;

        var active = Form.ActiveForm;
        if (ReferenceEquals(active, this)) return;
        if (active is not null && ReferenceEquals(active.Owner, this)) return;

        Close();
    }

    private void RefreshItems()
    {
        _list.Items.Clear();
        foreach (var item in _items) _list.Items.Add(new Row(item, _text(item)));
        _delete.Enabled = _list.Items.Count > 0;
        _rename.Enabled = _renameAction is not null && _list.Items.Count > 0;
        if (_list.Items.Count > 0 && _list.SelectedIndex < 0) _list.SelectedIndex = 0;
    }

    private void RenameSelected()
    {
        if (_renameAction is null || _list.SelectedItem is not Row row) return;
        var index = _items.IndexOf(row.Value);
        var renamed = _renameAction(this, row.Value);
        if (renamed is null) return;
        if (index >= 0) _items[index] = renamed;
        RefreshItems();
        if (index >= 0 && index < _list.Items.Count) _list.SelectedIndex = index;
    }

    private void DeleteSelected()
    {
        if (_list.SelectedItem is not Row row) return;
        _deleteAction(row.Value);
        _items.Remove(row.Value);
        RefreshItems();
    }

    public void PositionAboveTray(Point anchor, bool growLeft)
    {
        var screen = Screen.FromPoint(anchor).WorkingArea;
        var x = growLeft ? anchor.X - Width : anchor.X;
        x = Math.Clamp(x, screen.Left, screen.Right - Width);
        const int margin = 8;
        var y = anchor.Y - Height - margin;
        if (y < screen.Top)
            y = Math.Min(screen.Bottom - Height, anchor.Y + margin);
        y = Math.Clamp(y, screen.Top, Math.Max(screen.Top, screen.Bottom - Height));
        Location = new Point(x, y);
    }

    private sealed record Row(T Value, string Label)
    {
        public override string ToString() => Label;
    }
}
