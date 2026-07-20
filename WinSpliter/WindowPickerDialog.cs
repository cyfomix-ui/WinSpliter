using System.Diagnostics;

namespace WinSpliter;

internal sealed class WindowPickerDialog : Form
{
    private readonly ListBox _list = new() { Dock = DockStyle.Fill };
    public IntPtr SelectedHwnd => (_list.SelectedItem as WindowCandidate)?.Hwnd ?? IntPtr.Zero;

    public WindowPickerDialog(IntPtr ownHandle, IEnumerable<IntPtr> excluded)
    {
        Text = L10n.T("ウィンドウ追加", "Add Window");
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10.5f);
        Width = 760;
        Height = 520;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(30, 30, 33);
        ForeColor = Color.White;

        var excludedSet = excluded.ToHashSet();
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (hwnd == ownHandle || excludedSet.Contains(hwnd) || !NativeMethods.IsWindowVisible(hwnd)) return true;
            var title = NativeMethods.WindowTitle(hwnd);
            if (string.IsNullOrWhiteSpace(title)) return true;
            NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
            try
            {
                var process = Process.GetProcessById((int)pid);
                if (pid == (uint)Environment.ProcessId) return true;
                if (process.ProcessName.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase)) return true;
                _list.Items.Add(new WindowCandidate(hwnd, title, process.ProcessName));
            }
            catch { }
            return true;
        }, IntPtr.Zero);

        _list.BackColor = Color.FromArgb(36, 36, 40);
        _list.ForeColor = Color.White;
        _list.DoubleClick += (_, _) => { if (_list.SelectedItem is not null) DialogResult = DialogResult.OK; };

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 60, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8, 10, 8, 8) };
        var ok = new Button { Text = L10n.T("追加", "Add"), DialogResult = DialogResult.OK, Width = 110, Height = 38 };
        var cancel = new Button { Text = L10n.T("キャンセル", "Cancel"), DialogResult = DialogResult.Cancel, Width = 110, Height = 38 };
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);
        Controls.Add(_list);
        Controls.Add(buttons);
        AcceptButton = ok;
        CancelButton = cancel;
    }
}
