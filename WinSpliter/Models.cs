using System.Text.Json.Serialization;

namespace WinSpliter;

internal enum LayoutKind
{
    Columns2, Columns3, Columns4, Columns5, Columns6, Columns7, Columns8,
    Rows2, Rows3, Rows4, Rows5, Rows6, Rows7, Rows8,
    Grid2x2,
    GridLeft2Right1
}

internal sealed class WorkspaceState
{
    public string Name { get; set; } = "Workspace";
    public LayoutKind Layout { get; set; } = LayoutKind.Grid2x2;
    public int Left { get; set; }
    public int Top { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public List<PaneState> Panes { get; set; } = [];
    public DrawerState Drawer { get; set; } = new();
    public List<float> SplitRatios { get; set; } = [];
    public int PaneCount { get; set; } = 4;
    public LayoutNodeState? LayoutTree { get; set; }
}

internal sealed class LayoutNodeState
{
    public string Kind { get; set; } = "Pane";
    public int PaneIndex { get; set; }
    public Orientation Orientation { get; set; } = Orientation.Vertical;
    public float SplitRatio { get; set; } = 0.5f;
    public LayoutNodeState? First { get; set; }
    public LayoutNodeState? Second { get; set; }
}

internal sealed class DrawerState
{
    public bool IsOpen { get; set; }
    public bool IsPinned { get; set; }
    public int Width { get; set; } = 330;
    public string Memo { get; set; } = "";
    public List<LauncherItemState> Launchers { get; set; } = [];
}

internal sealed class LauncherItemState
{
    public string Name { get; set; } = "";
    public string Target { get; set; } = "";
    public string Arguments { get; set; } = "";
    public bool IsFolder { get; set; }
    public string? IconPath { get; set; }
}

internal sealed class PaneState
{
    public int Index { get; set; }
    public int ColorArgb { get; set; }
    public string Label { get; set; } = "";
    public string WindowTitle { get; set; } = "";
    public string ProcessName { get; set; } = "";
    public string ExecutablePath { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string ExplorerPath { get; set; } = "";
    public string PowerShellWorkingDirectory { get; set; } = "";

    [JsonIgnore]
    public IntPtr Hwnd { get; set; }
}

internal sealed record WindowCandidate(IntPtr Hwnd, string Title, string ProcessName)
{
    public override string ToString() => $"{Title}  [{ProcessName}]";
}
