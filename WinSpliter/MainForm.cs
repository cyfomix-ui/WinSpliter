using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;

namespace WinSpliter;

internal sealed class MainForm : Form
{
    internal Guid WorkspaceId { get; } = Guid.NewGuid();
    internal bool IsClosingForApplicationExit => _closingForApplicationExit || _allowClose;
    internal bool IsReadyForUiOperation => !IsDisposed && !Disposing && !_closingForApplicationExit && IsHandleCreated;
    internal bool IsInteractiveMoveOrResize => _interactiveFrameMoveOrResize;
    internal long InteractiveMoveToken => _interactiveMoveToken;
    internal bool CanAcceptWorkspaceActivation => _workspaceVisibilityState is WorkspaceVisibilityState.Normal or WorkspaceVisibilityState.Restoring;

    internal IntPtr[] GetWorkspaceManagedHandles() => GetManagedWindowHandlesInPaneOrder();

    internal IntPtr[] GetWorkspaceBackingHandles() => GetBackingWindowHandlesInPaneOrder();

    internal IntPtr[] GetWorkspaceMajorHandlesInVisualOrder() =>
        [.. GetManagedWindowHandlesInPaneOrder(), Handle, .. GetBackingWindowHandlesInPaneOrder()];

    internal bool OwnsWorkspaceMajorWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        var root = NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT);
        if (root == IntPtr.Zero) root = hwnd;
        if (root == Handle) return true;
        if (GetBackingWindowHandlesInPaneOrder().Any(backing => backing == root)) return true;
        return GetManagedWindowHandlesInPaneOrder().Any(managed =>
            NativeMethods.GetAncestor(managed, NativeMethods.GA_ROOT) == root);
    }

    internal int CountWorkspaceInternalBehindFailures()
    {
        var failures = 0;
        foreach (var entry in GetManagedEntriesInPaneOrder())
        {
            var hwnd = entry.Hwnd;
            if (!NativeMethods.IsWindow(hwnd) || !NativeMethods.IsWindowVisible(hwnd) ||
                NativeMethods.IsIconic(hwnd) || IsWindowBehindFrame(hwnd))
            {
                failures++;
                continue;
            }

            if (_paneBackings.TryGetValue(entry.Pane.State.Index, out var backing) &&
                backing.IsHandleCreated && backing.Visible &&
                (!IsWindowAbove(hwnd, Handle) || !IsWindowAbove(Handle, backing.Handle)))
                failures++;
        }
        return failures;
    }

    internal void PrepareFrameForWorkspaceActivation()
    {
        if (IsDisposed || Disposing || _closingForApplicationExit || !IsHandleCreated) return;
        BeginWorkspaceRestore(WorkspaceRestoreReason.UserSelection);
        if (_workspaceVisibilityState == WorkspaceVisibilityState.Normal)
            Activate();
    }

    // Z-order coordination is process-wide because one tray process can own
    // multiple independent workspace frames. Only the workspace that owns the
    // current foreground window may perform a temporary TopMost pulse.
    private static readonly object GlobalZOrderGate = new();
    // A top-level external window may belong to exactly one workspace frame.
    // This prevents restored frames from attaching the same Explorer/Terminal HWND
    // and then moving it back and forth on every synchronization tick.
    private static readonly Dictionary<IntPtr, WeakReference<MainForm>> GlobalWindowOwners = [];

    internal static readonly Color WorkspaceBackColor = Color.FromArgb(8, 8, 10);
    private readonly Panel _ribbonRail = new();
    private readonly RibbonOverlayForm _ribbonOverlay = new();
    private readonly Panel _ribbonContent = new();
    private readonly Button _ribbonToggle = new();
    private readonly System.Windows.Forms.Timer _ribbonAnimation = new() { Interval = 16 };
    private enum RibbonVisualState
    {
        Closed,
        Opening,
        Open,
        Closing
    }

    private enum WorkspaceVisibilityState { Normal, Minimizing, Minimized, Restoring, Hidden, Closing }
    private enum WorkspaceMinimizeReason { CaptionButton, Taskbar, WinDown, NativeSize, Other }
    private enum WorkspaceRestoreReason { Taskbar, Tray, WindowList, UserSelection, NativeSize, Other }

    private sealed class ManagedWindowMinimizeState
    {
        public IntPtr Hwnd { get; init; }
        public int PaneId { get; init; }
        public bool WasVisible { get; init; }
        public bool WasIconic { get; init; }
        public bool WasZoomed { get; init; }
        public Rectangle Bounds { get; init; }
        public IntPtr Owner { get; init; }
        public bool OwnerBindingApplied { get; init; }
        public bool HiddenByWorkspace { get; set; }
        public bool ShowWindowReturn { get; set; }
        public int LastError { get; set; }
        public long MinimizeToken { get; init; }
    }

    private enum RibbonPositionReason
    {
        Build,
        Open,
        Animation,
        MainFormMove,
        MainFormResize,
        WindowPosChanged,
        EnterSizeMove,
        Moving,
        ExitSizeMove,
        DpiChanged,
        Restore
    }

    private RibbonVisualState _ribbonVisualState = RibbonVisualState.Closed;
    private bool _ribbonExpanded;
    private int _ribbonTargetWidth;
    private int _ribbonDesiredWidth = 720;
    private readonly Stopwatch _ribbonTransitionWatch = new();
    private int _ribbonAnimationStartWidth;
    private int _ribbonAnimationTargetWidth;
    private int _ribbonAnimationDurationMs;
    private long _lastRibbonInputTick;
    private const int RibbonRailWidth = 64;
    private const int RibbonOverlayHeight = 78;
    private readonly Panel _layoutHost = new() { Dock = DockStyle.Fill, BackColor = WorkspaceBackColor };
    private readonly List<ProportionalSplitContainer> _splitters = [];
    private readonly Dictionary<int, PaneBackingWindow> _paneBackings = [];
    private readonly System.Windows.Forms.Timer _initialRevealTimer = new() { Interval = 80 };

    private enum InitialRevealReason
    {
        None,
        Normal,
        SessionRestoreCompletion
    }

    private enum ZRepairReason
    {
        ForegroundReturn,
        InteractiveFrameMoveCompleted,
        InteractiveFrameMoveVerification,
        SessionRestoreCompletion,
        ModalDialogOpened,
        ModalDialogOwnerActivated,
        ModalDialogClosed,
        PaneContextMenuOpening,
        PaneContextMenuOpened,
        PaneContextMenuClosed
    }

    private enum WorkspaceZOrderReason
    {
        UserSelectedWorkspace,
        SessionRestoreCompleted,
        ForegroundReturned,
        PaneMenuOpened,
        InteractiveMoveCompleted,
        CrossMonitorMoveCompleted,
        ManualRefresh,
        EmergencyRefresh
    }

    private sealed class WorkspaceZOrderState
    {
        public bool FrameBehindAllManaged { get; init; }
        public bool ManagedWindowsContiguous { get; init; }
        public int InterloperCount => Interlopers.Length;
        public int RelevantInterloperCount => RelevantInterlopers.Length;
        public IntPtr[] Interlopers { get; init; } = [];
        public IntPtr[] RelevantInterlopers { get; init; } = [];
        public int FrameRank { get; init; }
        public Dictionary<IntPtr, int> ManagedRanks { get; init; } = [];
        public int InvalidManagedCount { get; init; }
        public int BoundsFailures { get; init; }
        public int BehindFailures { get; init; }
        public bool VisualSuccess => InvalidManagedCount == 0 && BoundsFailures == 0 && BehindFailures == 0;
    }

    public enum DialogPlacement
    {
        PreserveDialogPosition,
        AboveTrayAnchor,
        NearOwner,
        CenterOwner
    }

    private enum OverlayInteractionMode
    {
        NonModalOverlay,
        ModalDialog,
        DestructiveModal
    }

    private InitialRevealReason _initialRevealReason;
    private readonly System.Windows.Forms.Timer _windowStateRefreshTimer = new() { Interval = 90 };
    private readonly System.Windows.Forms.Timer _foregroundLeaveTimer = new() { Interval = 220 };
    private readonly System.Windows.Forms.Timer _workspaceMinimizeVerifyTimer = new() { Interval = 80 };
    private WorkspaceVisibilityState _workspaceVisibilityState = WorkspaceVisibilityState.Normal;
    private readonly Dictionary<IntPtr, ManagedWindowMinimizeState> _workspaceMinimizeStates = [];
    private readonly int[] _workspaceMinimizeVerifyDelays = [0, 80, 200, 450, 900];
    private int _workspaceMinimizeVerifyPass;
    private long _workspaceMinimizeToken;
    private long _workspaceMinimizeFinalizedToken;
    private bool _pendingWorkspaceMinimize;
    private int _lateAttachedDuringMinimize;
    private int _attachInProgress;
    private int _windowStateRefreshPasses;
    private int _initialRevealPasses;
    private int _previousRestoreFailureCount = -1;
    private string _previousRestoreZSignature = string.Empty;
    private int _unchangedRestoreFailurePasses;
        private IntPtr _lastForegroundRoot;
    private IntPtr _pendingOutsideForegroundRoot;
    private bool _sessionRestoreInProgress;
    private Rectangle _lastNormalBounds;
    private bool _interactiveFrameMoveOrResize;
    private bool _interactiveMoveFinalizePending;
    private readonly System.Windows.Forms.Timer _interactiveMoveVerifyTimer = new() { Interval = 60 };
    private string _interactiveMoveStartMonitor = string.Empty;

    private enum SavedBoundsSource
    {
        LastNormalBounds,
        RestoreBounds,
        CurrentBounds,
        Fallback
    }

    private readonly List<DockPane> _panes = [];
    private readonly Label _railClock = new();
    private readonly FlowLayoutPanel _toolLauncherPanel = new();
    private readonly TableLayoutPanel _railStack = new();
    private readonly ToolTip _toolTip = new();
    private readonly System.Windows.Forms.Timer _railClockTimer = new() { Interval = 1000 };
    private readonly List<LauncherItemState> _toolLaunchers = [];
    private ScriptToolManager? _scriptTools;
    private LayoutKind _layoutKind = LayoutKind.Grid2x2;
    private DockPane? _selected;
    private DockPane? _maximizedPane;
    private NativeMethods.WinEventDelegate? _moveEndDelegate;
    private NativeMethods.WinEventDelegate? _foregroundDelegate;
    private IntPtr _moveEndHook;
    private IntPtr _foregroundHook;
    private IntPtr _mainWindowHandle;
    private const int WM_APP_MOVESIZEEND = 0x8001;
    private const int WM_APP_FOREGROUND_CHANGED = 0x8002;
    private readonly ConcurrentQueue<IntPtr> _moveEndQueue = new();
    private bool _internalMove;
    private bool _allowClose;
    private bool _closingForApplicationExit;
    private long _interactiveMoveToken;
    private FormWindowState _lastWindowState = FormWindowState.Normal;
    private bool _trayActivationInProgress;
    private long _trayActivationUntilTick;
    private readonly System.Windows.Forms.Timer _trayActivationGuardTimer = new();
    private int _modalDepth;
    private IntPtr _activeModalDialogHandle;
    private bool _modalFrameDemotionPending;
    private bool _activatedRepairPending;
    private long _activationGeneration;
    private readonly Dictionary<IntPtr, bool> _modalManagedEnabledStates = [];
    private bool _mainEnabledBeforeModal;
    private IDisposable? _paneMenuVisualFreeze;
    private int _contextMenuDepth;
    private IntPtr _activeContextMenuHandle;
    private long _contextMenuActivationGeneration;
    private readonly Dictionary<IntPtr, DockedWindowRuntime> _dockedRuntime = [];
    private bool _managedRegionUpdatePending;
    private string _lastManagedRegionSignature = string.Empty;

    private sealed class ManagedWindowSyncResult
    {
        public int PaneIndex { get; init; }
        public IntPtr Hwnd { get; init; }
        public Rectangle TargetBounds { get; init; }
        public Rectangle ActualBefore { get; init; }
        public Rectangle ActualAfter { get; init; }
        public bool ApiCalled { get; init; }
        public bool ApiResult { get; init; }
        public int LastError { get; init; }
        public bool Visible { get; init; }
        public bool Iconic { get; init; }
        public bool BehindFrame { get; init; }
    }
    public event EventHandler? HideRequested;

    private string _geometryName = "";
    public string GeometryName => _geometryName;

    private static readonly int[] PaneColors =
    [
        Color.DeepSkyBlue.ToArgb(), Color.Gold.ToArgb(), Color.MediumSpringGreen.ToArgb(), Color.Orchid.ToArgb(),
        Color.OrangeRed.ToArgb(), Color.CornflowerBlue.ToArgb(), Color.HotPink.ToArgb(), Color.YellowGreen.ToArgb()
    ];

    private sealed class ModalOwnerProxyForm : Form
    {
        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                const int WS_EX_TOOLWINDOW = 0x00000080;
                const int WS_EX_NOACTIVATE = 0x08000000;
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                return cp;
            }
        }

        public ModalOwnerProxyForm()
        {
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            ControlBox = false;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(1, 1);
            Location = new Point(-32000, -32000);
            Opacity = 0.0;
        }
    }

    private sealed class DockedWindowRuntime
    {
        public NativeMethods.RECT OriginalRect { get; init; }
        public bool LaunchedByWinSpliter { get; set; }
        public Rectangle? LastAppliedBounds { get; set; }
        public IntPtr OriginalExStyle { get; init; }
        public IntPtr OriginalOwner { get; init; }
        public bool OwnerBindingApplied { get; set; }
        public bool TaskbarStyleChanged { get; set; }
    }

    public MainForm()
    {
        _geometryName = L10n.T("デフォルトウィンド", "Default Window");
        UpdateWindowTitle();
        Icon = LoadAppIcon();
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(700, 450);
        var initialArea = Screen.FromPoint(Cursor.Position).WorkingArea;
        Width = Math.Clamp(SettingsStore.Current.NewWindowWidth, MinimumSize.Width, initialArea.Width);
        Height = Math.Clamp(SettingsStore.Current.NewWindowHeight, MinimumSize.Height, initialArea.Height);
        _lastNormalBounds = new Rectangle(
            initialArea.Left + Math.Max(0, (initialArea.Width - Width) / 2),
            initialArea.Top + Math.Max(0, (initialArea.Height - Height) / 2),
            Width, Height);
        BackColor = WorkspaceBackColor;
        ForeColor = Color.White;
        KeyPreview = true;

        // Keep the launcher rail and workspace as two explicit, non-overlapping
        // client regions. Relying on Fill + Left dock order allowed the Fill host to
        // temporarily include the rail after move/restore/layout passes.
        _layoutHost.Dock = DockStyle.None;
        Controls.Add(_layoutHost);
        BuildRibbon();
        Controls.Add(_ribbonRail);
        _layoutHost.Padding = Padding.Empty;
        EnsureWorkspaceHostBounds();
        Layout += (_, _) =>
        {
            EnsureWorkspaceHostBounds();
            ScheduleManagedPaneRegionUpdate("Layout");
        };

        InitializeToolRail();

        ApplyConfiguredInitialPaneLayout();

        _initialRevealTimer.Tick += (_, _) =>
        {
            if (IsDisposed || !Visible || !CanShowOrArrangeManagedWindows)
            {
                StopInitialReveal();
                return;
            }

            // Session restore has a dedicated, finite repair path. It is allowed to
            // repair only HWNDs owned by this frame without consulting the current
            // OS foreground window. Normal reveal keeps the foreground guard.
            if (_initialRevealReason == InitialRevealReason.SessionRestoreCompletion)
            {
                ForceSessionRestoreBoundsSync();
                RepairManagedWindowsAfterSessionRestore(establishFullStack: false);
            }
            else if (_initialRevealReason == InitialRevealReason.Normal)
            {
                if (_sessionRestoreInProgress)
                {
                    StopInitialReveal();
                    return;
                }

                SyncWindows();
                RevealHiddenManagedWindows(redraw: false);
                RepairManagedWindowZOrderDifferences();
            }
            else
            {
                StopInitialReveal();
                return;
            }

            _initialRevealPasses--;
            AppLog.Write(_initialRevealReason == InitialRevealReason.SessionRestoreCompletion ? LogLevel.Information : LogLevel.Debug,
                $"InitialReveal reason={_initialRevealReason}, remaining={Math.Max(0, _initialRevealPasses)}, frame=0x{Handle.ToInt64():X}");
            if (_initialRevealPasses <= 0)
                StopInitialReveal();
        };

        // WindowState transitions (restore/maximize/normal) can report their new
        // state before WinForms and DWM finish laying out the client area.  A
        // single F5-equivalent refresh at that moment is occasionally too early.
        // Run a few short-lived passes and then stop completely.
        _windowStateRefreshTimer.Tick += (_, _) =>
        {
            if (IsDisposed || !IsHandleCreated || _sessionRestoreInProgress ||
                !Visible || !CanShowOrArrangeManagedWindows)
            {
                _windowStateRefreshTimer.Stop();
                return;
            }

            RunWindowStateRecoveryPass();
            _windowStateRefreshPasses--;
            if (_windowStateRefreshPasses <= 0)
                _windowStateRefreshTimer.Stop();
        };

        _workspaceMinimizeVerifyTimer.Tick += (_, _) =>
        {
            _workspaceMinimizeVerifyTimer.Stop();
            VerifyWorkspaceMinimized(_workspaceMinimizeToken);
        };

        _foregroundLeaveTimer.Tick += (_, _) =>
        {
            _foregroundLeaveTimer.Stop();
            if (IsDisposed || Disposing || _sessionRestoreInProgress ||
                !Visible || WindowState == FormWindowState.Minimized)
                return;

            var current = NativeMethods.GetAncestor(NativeMethods.GetForegroundWindow(), NativeMethods.GA_ROOT);
            if (IsWorkspaceMemberWindow(current))
            {
                _pendingOutsideForegroundRoot = IntPtr.Zero;
                return;
            }

            _lastForegroundRoot = current != IntPtr.Zero ? current : _pendingOutsideForegroundRoot;
            _pendingOutsideForegroundRoot = IntPtr.Zero;
        };

        _interactiveMoveVerifyTimer.Tick += (_, _) =>
        {
            _interactiveMoveVerifyTimer.Stop();
            if (IsDisposed || Disposing || _sessionRestoreInProgress || !Visible ||
                WindowState == FormWindowState.Minimized || _modalDepth > 0)
                return;

            var success = IsGlobalZOrderOwner() &&
                          ActivateWorkspaceVisualGroup(
                              WorkspaceZOrderReason.InteractiveMoveCompleted,
                              activateFrame: false);
            AppLog.Write(LogLevel.Information,
                $"Interactive move verification retry complete: frame=0x{Handle.ToInt64():X}, success={success}");
        };

        // Native WinEvent hooks replace the former 120 ms polling loop.
        // Callbacks only enqueue/post a private window message; all UI work remains
        // on the WinForms thread.
        _moveEndDelegate = OnMoveSizeEnd;
        _foregroundDelegate = OnForegroundChanged;

        Move += (_, _) =>
        {
            CaptureNormalBounds();
            UpdateRibbonPosition(RibbonPositionReason.MainFormMove);
            if (!_sessionRestoreInProgress)
                SyncWindows();
        };
        LocationChanged += (_, _) => UpdateRibbonPosition(RibbonPositionReason.MainFormMove);
        SizeChanged += (_, _) => UpdateRibbonPosition(RibbonPositionReason.MainFormResize);
        DpiChanged += (_, _) => UpdateRibbonPosition(RibbonPositionReason.DpiChanged, force: true);
        VisibleChanged += (_, _) =>
        {
            if (!Visible) HideRibbonImmediately();
            else UpdateRibbonPosition(RibbonPositionReason.Restore, force: true);
        };
        // WM_EXITSIZEMOVE is the single authoritative completion path for
        // interactive title-bar moves and resizes. ResizeEnd only records the safe
        // normal bounds so the Z-order repair cannot run twice.
        ResizeEnd += (_, _) => CaptureNormalBounds();
        Resize += (_, _) =>
        {
            EnsureWorkspaceHostBounds();
            PositionRibbon();
            if (_sessionRestoreInProgress) return;

            var previousState = _lastWindowState;
            _lastWindowState = WindowState;
            if (WindowState == FormWindowState.Minimized)
            {
                BeginWorkspaceMinimize(WorkspaceMinimizeReason.Other);
                FinalizeWorkspaceMinimize();
                return;
            }
            if (_workspaceVisibilityState is WorkspaceVisibilityState.Minimized or WorkspaceVisibilityState.Minimizing)
            {
                BeginWorkspaceRestore(WorkspaceRestoreReason.Other);
                return;
            }
            CaptureNormalBounds();
            ScheduleManagedPaneRegionUpdate("Resize");
            if (previousState != WindowState) ScheduleWindowStateRefresh();
            else SyncWindows();
        };
        Activated += (_, _) =>
        {
            AppLog.Write(LogLevel.Information,
                $"Activated: frame=0x{Handle.ToInt64():X}, workspace={WorkspaceId}, restoring={_sessionRestoreInProgress}");
            if (_sessionRestoreInProgress || _interactiveFrameMoveOrResize || _closingForApplicationExit) return;
            WorkspaceZOrderManager.RequestActivate(
                this, WorkspaceActivationReason.MainFrameActivated, activateFrame: false);
        };
        FormClosing += OnFormClosing;
        FormClosed += (_, _) =>
        {
            WorkspaceZOrderManager.Unregister(this);
            DisposePaneBackingWindows();
            lock (GlobalZOrderGate)
            {
                foreach (var hwnd in GlobalWindowOwners
                    .Where(pair => pair.Value.TryGetTarget(out var owner) && ReferenceEquals(owner, this))
                    .Select(pair => pair.Key).ToArray())
                    GlobalWindowOwners.Remove(hwnd);
            }
            var oldRegion = Region;
            Region = null;
            oldRegion?.Dispose();
            _windowStateRefreshTimer.Stop();
            _windowStateRefreshTimer.Dispose();
            StopInitialReveal();
            _initialRevealTimer.Dispose();
            _foregroundLeaveTimer.Stop();
            _foregroundLeaveTimer.Dispose();
            _interactiveMoveVerifyTimer.Stop();
            _interactiveMoveVerifyTimer.Dispose();
            _trayActivationGuardTimer.Stop();
            _trayActivationGuardTimer.Dispose();
            _ribbonOverlay.Dispose();
        };
        KeyDown += OnKeyDown;
        Shown += (_, _) =>
        {
            ScheduleManagedPaneRegionUpdate("Shown");
            PositionRibbon();
            CaptureNormalBounds();
            if (!_sessionRestoreInProgress)
            {
                SyncWindows();
                ScheduleInitialReveal();
            }
        };

        _ribbonAnimation.Tick += (_, _) => AnimateRibbonStep();
    }

    private static Icon LoadAppIcon() => AppResources.LoadApplicationIcon();

    private void UpdateWindowTitle()
    {
        var name = string.IsNullOrWhiteSpace(_geometryName)
            ? L10n.T("デフォルトウィンド", "Default Window")
            : _geometryName.Trim();
        Text = $"WinSpliter v1.16 - {name}";
    }

    public void ApplyRenamedGeometryName(string oldName, string newName)
    {
        if (string.Equals(_geometryName, oldName, StringComparison.OrdinalIgnoreCase))
            SetGeometryName(newName);
    }

    private void SetGeometryName(string? name)
    {
        _geometryName = string.IsNullOrWhiteSpace(name)
            ? L10n.T("デフォルトウィンド", "Default Window")
            : name.Trim();
        UpdateWindowTitle();
    }
    private static bool IsInternalSessionGeometry(string fileName, string? geometryName)
    {
        var baseName = Path.GetFileNameWithoutExtension(fileName);
        var name = string.IsNullOrWhiteSpace(geometryName) ? baseName : geometryName.Trim();
        var isWorkspaceGuid = name.StartsWith("workspace-", StringComparison.OrdinalIgnoreCase) &&
                              Guid.TryParseExact(name["workspace-".Length..], "N", out _);
        if (!isWorkspaceGuid) return false;

        try
        {
            var sessionRoot = Path.GetFullPath(AppPaths.Sessions)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(fileName).StartsWith(sessionRoot, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return true;
        }
    }
    public void ApplyLanguage(){UpdateWindowTitle();BuildRibbon();}
    public bool OwnsWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        var root = NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT);
        if (root == Handle) return true;
        return _panes.Any(pane =>
            pane.State.Hwnd != IntPtr.Zero &&
            NativeMethods.GetAncestor(pane.State.Hwnd, NativeMethods.GA_ROOT) == root);
    }

    public string GetWorkspaceMenuLabel()
    {
        var labels = _panes
            .Select(pane => !string.IsNullOrWhiteSpace(pane.State.Label)
                ? pane.State.Label
                : pane.State.WindowTitle)
            .Where(label => !string.IsNullOrWhiteSpace(label))
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .Take(2)
            .ToList();

        if (labels.Count == 0)
            return L10n.T("空のワークスペース", "Empty workspace");

        return string.Join(" / ", labels);
    }

    private void ScheduleWindowStateRefresh(int passes = 4)
    {
        if (IsDisposed || !IsHandleCreated || !CanShowOrArrangeManagedWindows)
            return;

        _windowStateRefreshPasses = Math.Max(_windowStateRefreshPasses, Math.Clamp(passes, 1, 8));
        _windowStateRefreshTimer.Stop();

        BeginInvoke((Action)(() =>
        {
            if (IsDisposed || !IsHandleCreated || !Visible || WindowState == FormWindowState.Minimized)
                return;

            EnsureWorkspaceHostBounds();
            PerformLayout();
            _layoutHost.PerformLayout();
            RunWindowStateRecoveryPass();
            _windowStateRefreshTimer.Start();
        }));
    }

    public void RealignWindows() => RefreshWorkspaceDisplay();

    public void ActivateWorkspaceFromUserSelection()
    {
        if (IsDisposed || Disposing) return;
        WorkspaceZOrderManager.RequestActivate(
            this, WorkspaceActivationReason.UserSelectedWorkspace, activateFrame: true);
    }

    /// <summary>
    /// Normal F5: repair layout/bounds only. It deliberately does not activate,
    /// show, redraw or reorder every external application.
    /// </summary>
    public void RefreshWorkspaceDisplay()
    {
        if (IsDisposed || !IsHandleCreated || !Visible || WindowState == FormWindowState.Minimized)
            return;

        AppLog.Write(LogLevel.Information,
            $"Manual refresh begin: frame=0x{Handle.ToInt64():X}, generation={_activationGeneration}");

        EnsureWorkspaceHostBounds();
        PerformLayout();
        _layoutHost.PerformLayout();
        SyncWindows();

        if (IsGlobalZOrderOwner())
        {
            var before = InspectWorkspaceZOrder();
            AppLog.Write(LogLevel.Information,
                $"Manual refresh Z before: frameRank={before.FrameRank}, managedRanks=[{FormatManagedRanks(before)}], " +
                $"contiguous={before.ManagedWindowsContiguous}, interloperCount={before.InterloperCount}");

            if (before.BehindFailures > 0)
                DemoteFrameBelowManagedWindows(ZRepairReason.ForegroundReturn, logInformation: false);

            var after = InspectWorkspaceZOrder();
            AppLog.Write(LogLevel.Information,
                $"Manual refresh Z after: frameRank={after.FrameRank}, managedRanks=[{FormatManagedRanks(after)}], " +
                $"strictContiguous={after.ManagedWindowsContiguous}, interloperCount={after.InterloperCount}, " +
                $"relevantInterloperCount={after.RelevantInterloperCount}, visualSuccess={after.VisualSuccess}");
        }

        Invalidate();
    }

    /// <summary>
    /// Emergency Shift+F5: restore hidden managed windows, perform a limited
    /// top-level redraw, then repair only windows that fell behind the frame.
    /// </summary>
    public void RefreshWorkspaceDisplayFull()
    {
        if (IsDisposed || !IsHandleCreated || !Visible || WindowState == FormWindowState.Minimized)
            return;

        EnsureWorkspaceHostBounds();
        SuspendLayout();
        try
        {
            PerformLayout();
            _layoutHost.PerformLayout();
            foreach (var splitter in _splitters)
                splitter.PerformLayout();
            SyncWindows();
        }
        finally
        {
            ResumeLayout(true);
        }

        RevealHiddenManagedWindows(redraw: true);
        if (IsGlobalZOrderOwner())
            ActivateWorkspaceVisualGroup(WorkspaceZOrderReason.EmergencyRefresh, activateFrame: false);
        else
            RepairManagedWindowZOrderDifferences();
        Invalidate(true);
        Update();
        AppLog.Write(LogLevel.Information, "Full workspace recovery (Shift+F5)");
    }

    private void RunWindowStateRecoveryPass()
    {
        if (IsDisposed || !IsHandleCreated || !Visible || WindowState == FormWindowState.Minimized)
            return;

        EnsureWorkspaceHostBounds();
        PerformLayout();
        _layoutHost.PerformLayout();
        SyncWindows();
        RevealHiddenManagedWindows(redraw: true);
        RepairManagedWindowZOrderDifferences();
    }

    private int RevealHiddenManagedWindows(bool redraw)
    {
        var restored = 0;
        foreach (var pane in _panes)
        {
            var hwnd = pane.State.Hwnd;
            if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd) || !pane.Visible)
                continue;

            var wasVisible = NativeMethods.IsWindowVisible(hwnd);
            if (!wasVisible)
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOW);
                restored++;
            }

            if (redraw && !wasVisible)
            {
                // Do not recurse through every child HWND. Some GPU/WebView/
                // terminal windows react badly to RDW_ALLCHILDREN.
                NativeMethods.RedrawWindow(hwnd, IntPtr.Zero, IntPtr.Zero,
                    NativeMethods.RDW_INVALIDATE | NativeMethods.RDW_UPDATENOW);
            }
        }
        return restored;
    }

    public int ManagedWindowCount => _panes.Count(p => p.State.Hwnd != IntPtr.Zero && NativeMethods.IsWindow(p.State.Hwnd));

    public void BeginSessionRestore()
    {
        StopInitialReveal();
        _windowStateRefreshTimer.Stop();
        _foregroundLeaveTimer.Stop();
        _pendingOutsideForegroundRoot = IntPtr.Zero;
        _sessionRestoreInProgress = true;
        AppLog.Write(LogLevel.Information,
            $"Session restore mode entered: frame=0x{Handle.ToInt64():X}, currentBounds={Bounds}, lastNormal={_lastNormalBounds}");
    }

    public void AbortSessionRestore()
    {
        _sessionRestoreInProgress = false;
        StopInitialReveal();
        _windowStateRefreshTimer.Stop();
        _foregroundLeaveTimer.Stop();
        _pendingOutsideForegroundRoot = IntPtr.Zero;
        AppLog.Write(LogLevel.Information,
            $"Session restore aborted: frame=0x{Handle.ToInt64():X}, bounds={Bounds}, managed={ManagedWindowCount}");
    }

    /// <summary>
    /// Completes one restored workspace exactly once. Normal foreground repair is
    /// intentionally not used here: startup can be denied foreground activation by
    /// Windows, while each managed top-level HWND must still be placed immediately
    /// above its own opaque frame.
    /// </summary>
    public void CompleteSessionRestore(bool activate)
    {
        _lastForegroundRoot = IntPtr.Zero;

        if (!Visible || WindowState == FormWindowState.Minimized)
        {
            AppLog.Write(LogLevel.Information,
                $"Session restore completion skipped: frame=0x{Handle.ToInt64():X}, visible={Visible}, state={WindowState}");
            _sessionRestoreInProgress = false;
            StopInitialReveal();
            return;
        }

        // Only the selected workspace is offered to Windows as the foreground
        // candidate. WorkspaceZOrderManager performs the group ordering after
        // USER32 has completed the frame activation.
        if (activate)
        {
            PrepareFrameForWorkspaceActivation();
            WorkspaceZOrderManager.RequestActivate(
                this, WorkspaceActivationReason.SessionRestoreCompleted, activateFrame: false);
            _activationGeneration = WorkspaceZOrderManager.CurrentGeneration(this);
        }

        // Activation is intentionally completed before the final internal ordering.
        // No BringToFront/Activate/SetForegroundWindow call is allowed after this point.
        EstablishManagedWindowsAfterSessionRestore(activate);
        ScheduleInitialReveal(InitialRevealReason.SessionRestoreCompletion);
    }

    private void EstablishManagedWindowsAfterSessionRestore(bool activateWorkspace)
    {
        EnsureWorkspaceHostBounds();
        PerformLayout();
        _layoutHost.PerformLayout();
        CaptureNormalBounds();

        AppLog.Write(LogLevel.Information,
            $"Session restore frame after layout: frame=0x{Handle.ToInt64():X}, bounds={Bounds}, " +
            $"restoreBounds={RestoreBounds}, lastNormal={_lastNormalBounds}");
        foreach (var pane in _panes.Where(p => p.Visible))
            AppLog.Write(LogLevel.Information,
                $"Session restore final pane bounds: pane={pane.State.Index}, dock={pane.DockRectangleScreen}");

        // The final layout can differ from the rectangles used immediately after
        // AttachWindow. Force one coordinate-only synchronization here. It neither
        // activates nor changes Z order. Do not create/show backing windows or cut
        // Region holes while session restore is still in progress: an owned backing
        // window can otherwise temporarily remain above a managed application until
        // the first frame move triggers the normal SyncWindows path.
        ForceSessionRestoreBoundsSync();
        HidePaneBackingWindows();

        // Normal Move/Resize/Attach synchronization remained suppressed until the
        // safe frame bounds and final pane rectangles were applied. Enable ordinary
        // ordering first, then establish the managed/frame stack, and only afterwards
        // reveal each backing surface below its corresponding managed HWND.
        _sessionRestoreInProgress = false;

        AppLog.Write(LogLevel.Information,
            $"Session restore completion begin: frame=0x{Handle.ToInt64():X}, active={activateWorkspace}, " +
            $"paneCount={_panes.Count}, managedCount={_panes.Count(p => p.State.Hwnd != IntPtr.Zero)}");
        if (activateWorkspace)
        {
            WorkspaceZOrderManager.RequestActivate(
                this, WorkspaceActivationReason.SessionRestoreCompleted, activateFrame: false);
            RepairManagedWindowsAfterSessionRestore(establishFullStack: true);
        }
        else
        {
            // Passive workspaces must keep their managed windows above their own
            // frame, but they must not claim process-wide foreground ownership.
            RepairManagedWindowsAfterSessionRestore(establishFullStack: true);
        }

        // This is the ordering pass that previously happened only after the user moved
        // the frame. It places every managed HWND at its final pane rectangle, then
        // places every managed HWND above the opaque MainForm, then places each
        // PaneBackingWindow below MainForm. Region holes are applied only after this
        // pass has completed, so the backing remains visible through a hole without
        // ever being able to cover the managed application.
        var restoreSync = SyncWindows(forceBoundsValidation: true);
        UpdateManagedPaneWindowRegion("SessionRestoreVisualFinalize");
        AppLog.Write(LogLevel.Information,
            $"Session restore visual finalize: frame=0x{Handle.ToInt64():X}, managed={restoreSync.Count}, " +
            $"backingsVisible={_paneBackings.Values.Count(b => !b.IsDisposed && b.Visible)}, " +
            $"z={DescribeFullZOrder(GetManagedWindowHandlesInPaneOrder())}");
    }

    /// <summary>
    /// Startup-only Z-order path. It does not claim GlobalActiveWorkspace, consult
    /// GetForegroundWindow, activate a managed application, use TopMost, or redraw
    /// child HWNDs. Only windows owned by this MainForm are inserted into the gap
    /// immediately above this frame.
    /// </summary>
    private void RepairManagedWindowsAfterSessionRestore(bool establishFullStack)
    {
        if (_sessionRestoreInProgress || IsDisposed || !IsHandleCreated || !Visible ||
            WindowState == FormWindowState.Minimized)
        {
            AppLog.Write(LogLevel.Information,
                $"Session restore Z repair skipped: frame=0x{Handle.ToInt64():X}, restoring={_sessionRestoreInProgress}, " +
                $"disposed={IsDisposed}, handle={IsHandleCreated}, visible={Visible}, state={WindowState}, " +
                $"initialRemaining={_initialRevealPasses}");
            return;
        }

        var managedEntries = GetManagedEntriesInPaneOrder();
        var managed = managedEntries.Select(x => x.Hwnd).ToArray();

        AppLog.Write(LogLevel.Information,
            $"Session restore managed inventory: frame=0x{Handle.ToInt64():X}, count={managed.Length}, " +
            $"hwnds=[{string.Join(", ", managed.Select(h => $"0x{h.ToInt64():X}"))}], " +
            $"initialZ={DescribeFullZOrder(managed)}");

        if (managed.Length == 0)
        {
            AppLog.Write(LogLevel.Information,
                $"Session restore classification A: managed.Length == 0 for frame=0x{Handle.ToInt64():X}. " +
                "Launch/Attach diagnostics above determine the failing pane.");
            return;
        }

        const uint flags = NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE |
                           NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW;

        lock (GlobalZOrderGate)
        {
            foreach (var entry in managedEntries)
            {
                if (!NativeMethods.IsWindowVisible(entry.Hwnd) || NativeMethods.IsIconic(entry.Hwnd))
                    NativeMethods.ShowWindow(entry.Hwnd, NativeMethods.SW_SHOWNOACTIVATE);
            }

            var before = CaptureZOrderSnapshot(managed);
            LogManagedRanks("Session restore frame demotion before", before, managedEntries);

            var lowestManaged = FindLowestManagedWindow(before, managed);
            var frameRankBefore = GetRank(before, Handle);
            var lowestRankBefore = GetRank(before, lowestManaged);
            var demotionResult = true;
            var demotionError = 0;

            if (lowestManaged != IntPtr.Zero &&
                (establishFullStack || managed.Any(IsWindowBehindFrame)))
            {
                // Keep every application in its existing normal Z band and move only
                // the opaque WinSpliter frame immediately behind the lowest managed
                // HWND. No unrelated external anchor and no managed activation is used.
                demotionResult = NativeMethods.SetWindowPos(
                    Handle, lowestManaged, 0, 0, 0, 0, flags);
                demotionError = demotionResult
                    ? 0
                    : System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            }

            var after = CaptureZOrderSnapshot(managed);
            var frameRankAfter = GetRank(after, Handle);
            var lowestRankAfter = GetRank(after, lowestManaged);
            AppLog.Write(LogLevel.Information,
                $"Session restore frame demotion: frame=0x{Handle.ToInt64():X}, " +
                $"lowestManaged=0x{lowestManaged.ToInt64():X}, frameRankBefore={frameRankBefore}, " +
                $"lowestManagedRankBefore={lowestRankBefore}, SetWindowPosResult={demotionResult}, " +
                $"error={demotionError}, frameRankAfter={frameRankAfter}, " +
                $"lowestManagedRankAfter={lowestRankAfter}");
            LogManagedRanks("Session restore frame demotion after", after, managedEntries);

            var failures = 0;
            foreach (var entry in managedEntries)
            {
                var hwnd = entry.Hwnd;
                var valid = NativeMethods.IsWindow(hwnd);
                var visible = valid && NativeMethods.IsWindowVisible(hwnd);
                var iconic = valid && NativeMethods.IsIconic(hwnd);
                NativeMethods.RECT rect = default;
                var rectOk = valid && NativeMethods.GetWindowRect(hwnd, out rect);
                var actual = rectOk ? RectToRectangle(rect) : Rectangle.Empty;
                var target = entry.Pane.DockRectangleScreen;
                var intersection = rectOk ? Rectangle.Intersect(actual, target) : Rectangle.Empty;
                var overlaps = intersection.Width > 0 && intersection.Height > 0;
                var behind = valid && IsWindowBehindFrame(hwnd);
                var frameReachedAbove = valid &&
                    DoesZWalkReach(hwnd, Handle, NativeMethods.GW_HWNDPREV);
                if (!valid || !visible || iconic || behind || !overlaps)
                    failures++;

                AppLog.Write(LogLevel.Information,
                    $"Session restore final verify: pane={entry.Pane.State.Index}, hwnd=0x{hwnd.ToInt64():X}, " +
                    $"rank={GetRank(after, hwnd)}, valid={valid}, visible={visible}, iconic={iconic}, " +
                    $"actual={actual}, target={target}, overlaps={overlaps}, behindFrame={behind}, " +
                    $"frameReachedViaPrev={frameReachedAbove}");
            }

            var signature = BuildRestoreZSignature(after, managed, failures);
            if (failures > 0 &&
                failures == _previousRestoreFailureCount &&
                string.Equals(signature, _previousRestoreZSignature, StringComparison.Ordinal))
            {
                _unchangedRestoreFailurePasses++;
            }
            else
            {
                _unchangedRestoreFailurePasses = 0;
            }

            _previousRestoreFailureCount = failures;
            _previousRestoreZSignature = signature;

            AppLog.Write(LogLevel.Information,
                $"Session restore final Z: frame=0x{Handle.ToInt64():X}, failures={failures}, " +
                $"unchangedFailurePasses={_unchangedRestoreFailurePasses}, sequence={DescribeFullZOrder(managed)}");

            if (failures == 0)
            {
                _initialRevealPasses = Math.Min(_initialRevealPasses, 1);
            }
            else if (_unchangedRestoreFailurePasses >= 2)
            {
                AppLog.Write(LogLevel.Information,
                    $"Session restore InitialReveal stopped: reason=UnchangedFailureSignature, " +
                    $"failures={failures}, signature={signature}");
                _initialRevealPasses = 0;
            }
        }
    }

    private (DockPane Pane, IntPtr Hwnd)[] GetManagedEntriesInPaneOrder() =>
        _panes
            .Where(p => p.Visible && p.State.Hwnd != IntPtr.Zero)
            .OrderBy(p => p.State.Index)
            .Select(p => (Pane: p, Hwnd: p.State.Hwnd))
            .Where(x => NativeMethods.IsWindow(x.Hwnd))
            .GroupBy(x => x.Hwnd)
            .Select(g => g.First())
            .OrderBy(x => x.Pane.State.Index)
            .ToArray();

    private IntPtr[] GetManagedWindowHandlesInPaneOrder() =>
        GetManagedEntriesInPaneOrder().Select(x => x.Hwnd).ToArray();

    private IntPtr[] GetBackingWindowHandlesInPaneOrder() =>
        _panes.Where(p => p.Visible && p.State.Hwnd != IntPtr.Zero && NativeMethods.IsWindow(p.State.Hwnd))
            .OrderBy(p => p.State.Index)
            .Select(p => _paneBackings.TryGetValue(p.State.Index, out var backing) &&
                         backing.IsHandleCreated && !backing.IsDisposed && backing.Visible ? backing.Handle : IntPtr.Zero)
            .Where(hwnd => hwnd != IntPtr.Zero && NativeMethods.IsWindow(hwnd))
            .ToArray();

    private PaneBackingWindow EnsurePaneBackingWindow(DockPane pane)
    {
        if (InvokeRequired)
        {
            AppLog.Write(LogLevel.Warning,
                $"Pane backing marshaled to UI thread: pane={pane.State.Index}, callerThread={Environment.CurrentManagedThreadId}");
            return (PaneBackingWindow)Invoke(new Func<PaneBackingWindow>(() => EnsurePaneBackingWindow(pane)));
        }

        if (_paneBackings.TryGetValue(pane.State.Index, out var existing) && !existing.IsDisposed)
            return existing;

        var backing = new PaneBackingWindow(pane.State.Index);
        _paneBackings[pane.State.Index] = backing;
        // Do not make the backing surface an owned window of MainForm. USER32 can
        // regroup owned windows when several panes finish restoring. The backing is a
        // non-activating tool window and its Z position is controlled only by
        // SetWindowPos below MainForm. The MainForm Region hole reveals it only where
        // a managed application is expected.
        backing.Show();
        backing.Hide();
        AppLog.Write(LogLevel.Information,
            $"Pane backing created: pane={pane.State.Index}, backing=0x{backing.Handle.ToInt64():X}, uiThread={Environment.CurrentManagedThreadId}");
        return backing;
    }

    private void DisposePaneBackingWindows()
    {
        if (InvokeRequired)
        {
            try { Invoke((Action)DisposePaneBackingWindows); } catch (InvalidOperationException) { }
            return;
        }

        foreach (var backing in _paneBackings.Values.ToArray())
        {
            try { backing.Close(); } catch { }
            backing.Dispose();
        }
        _paneBackings.Clear();
    }

    private void HidePaneBackingWindows()
    {
        if (InvokeRequired)
        {
            try { BeginInvoke((Action)HidePaneBackingWindows); } catch (InvalidOperationException) { }
            return;
        }

        foreach (var backing in _paneBackings.Values)
            if (!backing.IsDisposed) backing.Hide();
    }

    private static bool IsWindowAbove(IntPtr upper, IntPtr lower)
    {
        if (upper == IntPtr.Zero || lower == IntPtr.Zero || upper == lower) return false;
        var cursor = NativeMethods.GetWindow(IntPtr.Zero, NativeMethods.GW_HWNDFIRST);
        var guard = 0;
        while (cursor != IntPtr.Zero && guard++ < 4096)
        {
            if (cursor == upper) return true;
            if (cursor == lower) return false;
            cursor = NativeMethods.GetWindow(cursor, NativeMethods.GW_HWNDNEXT);
        }
        return false;
    }

    private List<IntPtr> CaptureZOrderSnapshot(IEnumerable<IntPtr> managedWindows)
    {
        var result = new List<IntPtr>();
        var cursor = NativeMethods.GetWindow(Handle, NativeMethods.GW_HWNDFIRST);
        var guard = 0;
        while (cursor != IntPtr.Zero && guard++ < 4096)
        {
            result.Add(cursor);
            cursor = NativeMethods.GetWindow(cursor, NativeMethods.GW_HWNDNEXT);
        }

        AppLog.Write(LogLevel.Information,
            $"Full Z order snapshot: frame=0x{Handle.ToInt64():X}, entries={result.Count}, " +
            $"relevant={DescribeSnapshot(result, managedWindows)}");
        return result;
    }

    private static IntPtr FindLowestManagedWindow(IReadOnlyList<IntPtr> snapshot, IEnumerable<IntPtr> managedWindows)
    {
        var managedSet = managedWindows.ToHashSet();
        for (var i = snapshot.Count - 1; i >= 0; i--)
        {
            if (managedSet.Contains(snapshot[i]))
                return snapshot[i];
        }
        return IntPtr.Zero;
    }

    private static int GetRank(IReadOnlyList<IntPtr> snapshot, IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return -1;
        for (var i = 0; i < snapshot.Count; i++)
        {
            if (snapshot[i] == hwnd)
                return i;
        }
        return -1;
    }

    private void LogManagedRanks(
        string prefix,
        IReadOnlyList<IntPtr> snapshot,
        IEnumerable<(DockPane Pane, IntPtr Hwnd)> managedEntries)
    {
        AppLog.Write(LogLevel.Information,
            $"{prefix}: frame=0x{Handle.ToInt64():X}, frameRank={GetRank(snapshot, Handle)}, " +
            $"managed=[{string.Join(", ", managedEntries.Select(entry =>
                $"pane={entry.Pane.State.Index}:0x{entry.Hwnd.ToInt64():X}:rank={GetRank(snapshot, entry.Hwnd)}"))}]");
    }

    private string DescribeSnapshot(IReadOnlyList<IntPtr> snapshot, IEnumerable<IntPtr> managedWindows)
    {
        var managedSet = managedWindows.ToHashSet();
        return string.Join(" > ", snapshot
            .Select((hwnd, rank) => (hwnd, rank))
            .Where(x => x.hwnd == Handle || managedSet.Contains(x.hwnd))
            .Select(x => x.hwnd == Handle
                ? $"FRAME:0x{x.hwnd.ToInt64():X}:rank={x.rank}"
                : $"MANAGED:0x{x.hwnd.ToInt64():X}:rank={x.rank}"));
    }

    private string DescribeFullZOrder(IEnumerable<IntPtr> managedWindows)
    {
        var snapshot = new List<IntPtr>();
        var cursor = NativeMethods.GetWindow(Handle, NativeMethods.GW_HWNDFIRST);
        var guard = 0;
        while (cursor != IntPtr.Zero && guard++ < 4096)
        {
            snapshot.Add(cursor);
            cursor = NativeMethods.GetWindow(cursor, NativeMethods.GW_HWNDNEXT);
        }
        return DescribeSnapshot(snapshot, managedWindows);
    }

    private string BuildRestoreZSignature(
        IReadOnlyList<IntPtr> snapshot,
        IEnumerable<IntPtr> managedWindows,
        int failures) =>
        $"failures={failures};frame={GetRank(snapshot, Handle)};" +
        string.Join(",", managedWindows.Select(hwnd => $"0x{hwnd.ToInt64():X}:{GetRank(snapshot, hwnd)}"));

    private void ForceSessionRestoreBoundsSync()
    {
        foreach (var pane in _panes)
        {
            var hwnd = pane.State.Hwnd;
            if (!pane.Visible || hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
                continue;

            var target = pane.DockRectangleScreen;
            var targetBounds = new Rectangle(target.Left, target.Top,
                Math.Max(100, target.Width), Math.Max(80, target.Height));
            NativeMethods.GetWindowRect(hwnd, out var beforeRect);
            var before = RectToRectangle(beforeRect);
            _dockedRuntime.TryGetValue(hwnd, out var runtime);
            var remembered = runtime?.LastAppliedBounds;

            var result = NativeMethods.SetWindowPos(hwnd, IntPtr.Zero,
                targetBounds.Left, targetBounds.Top, targetBounds.Width, targetBounds.Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_SHOWWINDOW);
            var error = result ? 0 : System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            if (result && runtime is not null)
                runtime.LastAppliedBounds = targetBounds;

            AppLog.Write(LogLevel.Information,
                $"Session restore bounds sync: pane={pane.State.Index}, hwnd=0x{hwnd.ToInt64():X}, " +
                $"dock={targetBounds}, actualBefore={before}, lastApplied={remembered?.ToString() ?? "<null>"}, " +
                $"SetWindowPosResult={result}, error={error}");
        }
    }

    private static Rectangle RectToRectangle(NativeMethods.RECT rect) =>
        Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);

    private static bool DoesZWalkReach(IntPtr start, IntPtr target, uint direction)
    {
        var cursor = NativeMethods.GetWindow(start, direction);
        var guard = 0;
        while (cursor != IntPtr.Zero && guard++ < 1024)
        {
            if (cursor == target)
                return true;
            cursor = NativeMethods.GetWindow(cursor, direction);
        }
        return false;
    }

    private string DescribeZOrderAroundFrame(IEnumerable<IntPtr> managedWindows)
    {
        var managedSet = managedWindows.ToHashSet();
        var cursor = Handle;
        var guard = 0;
        while (guard++ < 512)
        {
            var previous = NativeMethods.GetWindow(cursor, NativeMethods.GW_HWNDPREV);
            if (previous == IntPtr.Zero)
                break;
            cursor = previous;
        }

        var entries = new List<string>();
        guard = 0;
        while (cursor != IntPtr.Zero && guard++ < 96)
        {
            var tag = cursor == Handle ? "FRAME" : managedSet.Contains(cursor) ? "MANAGED" : "OTHER";
            if (cursor == Handle || managedSet.Contains(cursor))
                entries.Add($"{tag}:0x{cursor.ToInt64():X}");
            cursor = NativeMethods.GetWindow(cursor, NativeMethods.GW_HWNDNEXT);
        }
        return string.Join(" > ", entries);
    }
    public void BeginTrayActivationGuard(int milliseconds = 1400)
    {
        var duration = Math.Clamp(milliseconds, 500, 2500);
        _trayActivationInProgress = true;
        _trayActivationUntilTick = Environment.TickCount64 + duration;
        _trayActivationGuardTimer.Stop();
        _trayActivationGuardTimer.Interval = duration;
        _trayActivationGuardTimer.Tick -= TrayActivationGuardTimerTick;
        _trayActivationGuardTimer.Tick += TrayActivationGuardTimerTick;
        _trayActivationGuardTimer.Start();
    }

    private void TrayActivationGuardTimerTick(object? sender, EventArgs e)
    {
        _trayActivationGuardTimer.Stop();
        if (Environment.TickCount64 >= _trayActivationUntilTick)
            _trayActivationInProgress = false;
    }

    public void ShowRestoreAndActivateWorkspace(WorkspaceActivationReason reason, string source)
    {
        if (IsDisposed || Disposing || !IsHandleCreated || _closingForApplicationExit)
            return;

        var stateBefore = WindowState;
        var visibleBefore = Visible;
        if (!Visible)
            Show();

        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
            RevealHiddenManagedWindows(redraw: false);
            ScheduleWindowStateRefresh();
        }

        AppLog.Write(LogLevel.Information,
            $"Workspace restored: workspace={WorkspaceId}, source={source}, stateBefore={stateBefore}, " +
            $"stateAfter={WindowState}, managedVisibleFailures={CountManagedVisibleFailures()}, success=True");

        WorkspaceZOrderManager.RequestActivate(this, reason, activateFrame: true);
    }

    private int CountManagedVisibleFailures()
    {
        var failures = 0;
        foreach (var pane in _panes)
        {
            var hwnd = pane.State.Hwnd;
            if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) continue;
            if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd)) failures++;
        }
        return failures;
    }

    private void EnsureWorkspaceHostBounds()
    {
        if (IsDisposed) return;

        var railWidth = Math.Min(RibbonRailWidth, Math.Max(0, ClientSize.Width));
        _ribbonRail.Dock = DockStyle.None;
        _ribbonRail.SetBounds(0, 0, railWidth, Math.Max(0, ClientSize.Height));
        _layoutHost.SetBounds(
            railWidth,
            0,
            Math.Max(0, ClientSize.Width - railWidth),
            Math.Max(0, ClientSize.Height));

        _ribbonRail.BringToFront();
    }

    private void ScheduleInitialReveal(InitialRevealReason reason = InitialRevealReason.Normal)
    {
        if (IsDisposed || !IsHandleCreated || !Visible || WindowState == FormWindowState.Minimized)
            return;

        _initialRevealReason = reason;
        _initialRevealPasses = 5;
        if (reason == InitialRevealReason.SessionRestoreCompletion)
        {
            _previousRestoreFailureCount = -1;
            _previousRestoreZSignature = string.Empty;
            _unchangedRestoreFailurePasses = 0;
        }
        _initialRevealTimer.Stop();
        _initialRevealTimer.Start();
    }

    private void StopInitialReveal()
    {
        _initialRevealTimer.Stop();
        _initialRevealPasses = 0;
        _initialRevealReason = InitialRevealReason.None;
    }

    public void CloseAllManagedWindowsForApplicationExit()
    {
        foreach (var pair in _dockedRuntime.ToArray())
        {
            var hwnd = pair.Key;
            if (!NativeMethods.IsWindow(hwnd))
                continue;

            try
            {
                RestoreManagedWindowOwner(hwnd, pair.Value);
                NativeMethods.PostMessage(hwnd, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                AppLog.Write(LogLevel.Information, $"Requested close for managed window: 0x{hwnd.ToInt64():X}");
            }
            catch (Exception ex)
            {
                AppLog.Write(LogLevel.Warning, $"Failed to close managed window: 0x{hwnd.ToInt64():X}", ex);
            }
        }
    }

    public void CreateEmptyWorkspace()
    {
        ReleaseAllDockedWindows();
        foreach (var pane in _panes) pane.State.Hwnd = IntPtr.Zero;
        ApplyConfiguredInitialPaneLayout();
        Show();
        WindowState = FormWindowState.Normal;
        BringToFront();
        Activate();
    }
    private bool CanShowOrArrangeManagedWindows => CanShowManagedWindows();

    private bool CanShowManagedWindows() =>
        (_workspaceVisibilityState is WorkspaceVisibilityState.Normal or WorkspaceVisibilityState.Restoring) &&
        !_pendingWorkspaceMinimize;

    private bool ShouldKeepManagedWindowsHidden() =>
        _pendingWorkspaceMinimize ||
        _workspaceVisibilityState is WorkspaceVisibilityState.Minimizing or WorkspaceVisibilityState.Minimized or WorkspaceVisibilityState.Hidden;

    public void HideDockedWindows()
    {
        BeginWorkspaceHide();
    }

    private void BeginWorkspaceHide()
    {
        if (_workspaceVisibilityState == WorkspaceVisibilityState.Closing) return;
        _pendingWorkspaceMinimize = false;
        _workspaceVisibilityState = WorkspaceVisibilityState.Hidden;
        CancelManagedDisplayWork();
        HideRibbonImmediately();
        DisableManagedPaneRegion();
        var token = ++_workspaceMinimizeToken;
        HideManagedWindowsForWorkspaceMinimize(token);
    }

    private void BeginWorkspaceMinimize(WorkspaceMinimizeReason reason)
    {
        var stateBefore = _workspaceVisibilityState;
        if (_workspaceVisibilityState == WorkspaceVisibilityState.Closing) return;

        // A minimize request is authoritative even while attach/session initialization is still running.
        // Never discard it merely because another lifecycle operation has not completed yet.
        _pendingWorkspaceMinimize = true;
        if (_workspaceVisibilityState is WorkspaceVisibilityState.Minimizing or WorkspaceVisibilityState.Minimized)
        {
            AppLog.Write(LogLevel.Information,
                $"Workspace minimize requested: frame=0x{Handle.ToInt64():X}, token={_workspaceMinimizeToken}, stateBefore={stateBefore}, " +
                $"sessionRestoreInProgress={_sessionRestoreInProgress}, attachInProgress={_attachInProgress}, " +
                $"managedCount={GetManagedWindowHandlesInPaneOrder().Length}, pendingMinimize={_pendingWorkspaceMinimize}");
            HideNewOrVisibleManagedWindowsForPendingMinimize(_workspaceMinimizeToken);
            return;
        }

        _workspaceVisibilityState = WorkspaceVisibilityState.Minimizing;
        var token = ++_workspaceMinimizeToken;
        _workspaceMinimizeFinalizedToken = 0;
        _workspaceMinimizeVerifyPass = 0;
        _lateAttachedDuringMinimize = 0;
        CancelManagedDisplayWork();
        HideRibbonImmediately();
        DisableManagedPaneRegion();
        AppLog.Write(LogLevel.Information,
            $"Workspace minimize requested: frame=0x{Handle.ToInt64():X}, token={token}, stateBefore={stateBefore}, " +
            $"sessionRestoreInProgress={_sessionRestoreInProgress}, attachInProgress={_attachInProgress}, " +
            $"managedCount={GetManagedWindowHandlesInPaneOrder().Length}, pendingMinimize={_pendingWorkspaceMinimize}");
        AppLog.Write(LogLevel.Information,
            $"Workspace minimize begin: workspace={WorkspaceId}, token={token}, reason={reason}, frameState={WindowState}, " +
            $"managedCount={GetManagedWindowHandlesInPaneOrder().Length}, pendingReveal={_initialRevealPasses}, " +
            $"pendingRefresh={_windowStateRefreshPasses}, pendingZRepair={_activatedRepairPending}");
        HideManagedWindowsForWorkspaceMinimize(token);
    }

    private void FinalizeWorkspaceMinimize()
    {
        if (!_pendingWorkspaceMinimize && _workspaceVisibilityState is not (WorkspaceVisibilityState.Minimizing or WorkspaceVisibilityState.Minimized))
            return;

        var token = _workspaceMinimizeToken;
        if (_workspaceMinimizeFinalizedToken == token)
        {
            HideNewOrVisibleManagedWindowsForPendingMinimize(token);
            return;
        }

        _workspaceMinimizeFinalizedToken = token;
        _workspaceVisibilityState = WorkspaceVisibilityState.Minimized;
        HideNewOrVisibleManagedWindowsForPendingMinimize(token);
        ScheduleWorkspaceMinimizeVerification();
    }

    private void CancelManagedDisplayWork()
    {
        StopInitialReveal();
        _windowStateRefreshTimer.Stop();
        _interactiveMoveVerifyTimer.Stop();
        _ribbonAnimation.Stop();
        _managedRegionUpdatePending = false;
        _activatedRepairPending = false;
        WorkspaceZOrderManager.CancelPending(this);
    }

    private void DisableManagedPaneRegion()
    {
        if (IsDisposed || Disposing) return;
        var replacement = new Region(new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height)));
        var old = Region;
        Region = replacement;
        old?.Dispose();
        _lastManagedRegionSignature = string.Empty;
        HidePaneBackingWindows();
    }

    private void HideManagedWindowsForWorkspaceMinimize(long token)
    {
        _workspaceMinimizeStates.Clear();
        foreach (var pane in _panes)
        {
            var hwnd = pane.State.Hwnd;
            if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) continue;
            NativeMethods.GetWindowRect(hwnd, out var rect);
            var visibleBefore = NativeMethods.IsWindowVisible(hwnd);
            var state = new ManagedWindowMinimizeState
            {
                Hwnd = hwnd, PaneId = pane.State.Index, WasVisible = visibleBefore,
                WasIconic = NativeMethods.IsIconic(hwnd), WasZoomed = NativeMethods.IsZoomed(hwnd),
                Bounds = RectToRectangle(rect), Owner = NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER),
                OwnerBindingApplied = _dockedRuntime.TryGetValue(hwnd, out var rt) && rt.OwnerBindingApplied,
                MinimizeToken = token
            };
            if (visibleBefore)
            {
                System.Runtime.InteropServices.Marshal.SetLastPInvokeError(0);
                state.ShowWindowReturn = NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);
                state.LastError = System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
                state.HiddenByWorkspace = !NativeMethods.IsWindowVisible(hwnd);
            }
            _workspaceMinimizeStates[hwnd] = state;
            AppLog.Write(LogLevel.Information,
                $"Managed minimize hide: workspace={WorkspaceId}, token={token}, pane={state.PaneId}, hwnd=0x{hwnd.ToInt64():X}, " +
                $"process={pane.State.ProcessName}, visibleBefore={state.WasVisible}, iconicBefore={state.WasIconic}, " +
                $"owner=0x{state.Owner.ToInt64():X}, ownerBindingApplied={state.OwnerBindingApplied}, " +
                $"showWindowReturn={state.ShowWindowReturn}, visibleAfter={NativeMethods.IsWindowVisible(hwnd)}, hiddenByWorkspace={state.HiddenByWorkspace}, error={state.LastError}");
        }
    }

    private void HideNewOrVisibleManagedWindowsForPendingMinimize(long token)
    {
        if (!ShouldKeepManagedWindowsHidden()) return;
        foreach (var pane in _panes)
        {
            var hwnd = pane.State.Hwnd;
            if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) continue;
            if (!_workspaceMinimizeStates.TryGetValue(hwnd, out var state))
            {
                NativeMethods.GetWindowRect(hwnd, out var rect);
                var visibleBefore = NativeMethods.IsWindowVisible(hwnd);
                state = new ManagedWindowMinimizeState
                {
                    Hwnd = hwnd, PaneId = pane.State.Index, WasVisible = visibleBefore,
                    WasIconic = NativeMethods.IsIconic(hwnd), WasZoomed = NativeMethods.IsZoomed(hwnd),
                    Bounds = RectToRectangle(rect), Owner = NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER),
                    OwnerBindingApplied = _dockedRuntime.TryGetValue(hwnd, out var rt) && rt.OwnerBindingApplied,
                    MinimizeToken = token
                };
                _workspaceMinimizeStates[hwnd] = state;
                _lateAttachedDuringMinimize++;
            }
            if (NativeMethods.IsWindowVisible(hwnd))
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);
                state.HiddenByWorkspace = !NativeMethods.IsWindowVisible(hwnd) && state.WasVisible;
            }
        }
    }

    private void ScheduleWorkspaceMinimizeVerification()
    {
        if (_workspaceMinimizeVerifyPass >= _workspaceMinimizeVerifyDelays.Length) return;
        var delay = _workspaceMinimizeVerifyDelays[_workspaceMinimizeVerifyPass];
        if (delay == 0) { VerifyWorkspaceMinimized(_workspaceMinimizeToken); return; }
        _workspaceMinimizeVerifyTimer.Interval = delay;
        _workspaceMinimizeVerifyTimer.Start();
    }

    private void VerifyWorkspaceMinimized(long token)
    {
        if (token != _workspaceMinimizeToken || !_pendingWorkspaceMinimize ||
            _workspaceVisibilityState is not (WorkspaceVisibilityState.Minimized or WorkspaceVisibilityState.Minimizing) ||
            WindowState != FormWindowState.Minimized) return;

        HideNewOrVisibleManagedWindowsForPendingMinimize(token);
        var pass = ++_workspaceMinimizeVerifyPass;
        var visible = 0; var rehidden = 0;
        foreach (var state in _workspaceMinimizeStates.Values.Where(x => x.MinimizeToken == token && x.HiddenByWorkspace))
        {
            if (!NativeMethods.IsWindow(state.Hwnd) || !NativeMethods.IsWindowVisible(state.Hwnd)) continue;
            visible++;
            NativeMethods.ShowWindow(state.Hwnd, NativeMethods.SW_HIDE);
            if (!NativeMethods.IsWindowVisible(state.Hwnd)) rehidden++;
        }
        var remaining = _panes.Count(p => p.State.Hwnd != IntPtr.Zero && NativeMethods.IsWindow(p.State.Hwnd) && NativeMethods.IsWindowVisible(p.State.Hwnd));
        var complete = remaining == 0 && _attachInProgress == 0;
        AppLog.Write(LogLevel.Information,
            $"Workspace minimize verify: workspace={WorkspaceId}, token={token}, pass={pass}, frameState={WindowState}, " +
            $"managedVisibleCount={remaining}, lateAttachedCount={_lateAttachedDuringMinimize}, rehiddenCount={rehidden}, complete={complete}");
        if (pass >= _workspaceMinimizeVerifyDelays.Length)
        {
            AppLog.Write(LogLevel.Information,
                $"Workspace minimize complete: workspace={WorkspaceId}, token={token}, managedCount={_workspaceMinimizeStates.Count}, visibleFailures={remaining}");
            return;
        }
        ScheduleWorkspaceMinimizeVerification();
    }

    private void BeginWorkspaceRestore(WorkspaceRestoreReason reason)
    {
        if (_workspaceVisibilityState == WorkspaceVisibilityState.Restoring) return;
        var restoreStates = _workspaceMinimizeStates.Values.Where(x => x.HiddenByWorkspace).ToArray();
        _pendingWorkspaceMinimize = false;
        _workspaceVisibilityState = WorkspaceVisibilityState.Restoring;
        _workspaceMinimizeVerifyTimer.Stop();
        var token = ++_workspaceMinimizeToken;
        AppLog.Write(LogLevel.Information,
            $"Workspace restore begin: workspace={WorkspaceId}, token={token}, source={reason}, hiddenByWorkspaceCount={restoreStates.Length}");
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        EnsureWorkspaceHostBounds(); PerformLayout(); _layoutHost.PerformLayout();
        foreach (var state in restoreStates)
        {
            if (!NativeMethods.IsWindow(state.Hwnd)) continue;
            var pane = _panes.FirstOrDefault(x => x.State.Hwnd == state.Hwnd);
            if (pane is null || !pane.Visible) continue;
            var target = GetManagedContentRectangleScreen(pane);
            NativeMethods.ShowWindow(state.Hwnd, NativeMethods.SW_SHOWNOACTIVATE);
            NativeMethods.SetWindowPos(state.Hwnd, IntPtr.Zero, target.X, target.Y, target.Width, target.Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_SHOWWINDOW);
            NativeMethods.GetWindowRect(state.Hwnd, out var actual);
            AppLog.Write(LogLevel.Information,
                $"Managed restore: pane={state.PaneId}, hwnd=0x{state.Hwnd.ToInt64():X}, showCalled=True, targetBounds={target}, " +
                $"actualBounds={RectToRectangle(actual)}, visible={NativeMethods.IsWindowVisible(state.Hwnd)}, iconic={NativeMethods.IsIconic(state.Hwnd)}, behindFrame={IsWindowBehindFrame(state.Hwnd)}");
        }
        DemoteFrameBelowManagedWindows(ZRepairReason.ForegroundReturn, logInformation: true);
        UpdateManagedPaneWindowRegion("WorkspaceRestore");
        _workspaceVisibilityState = WorkspaceVisibilityState.Normal;
        _workspaceMinimizeStates.Clear();
        var visibleFailures = restoreStates.Count(x => NativeMethods.IsWindow(x.Hwnd) && !NativeMethods.IsWindowVisible(x.Hwnd));
        var behindFailures = CountWorkspaceInternalBehindFailures();
        AppLog.Write(LogLevel.Information,
            $"Workspace restore complete: workspace={WorkspaceId}, managedVisibleFailures={visibleFailures}, boundsFailures=0, behindFailures={behindFailures}, regionHoles={restoreStates.Length}, success={visibleFailures == 0}");
        _workspaceMinimizeStates.Clear();
    }
    public void AllowCloseAndExit()
    {
        if (IsDisposed || Disposing) return;
        _allowClose = true;
        _closingForApplicationExit = true;
        _workspaceVisibilityState = WorkspaceVisibilityState.Closing;
        WorkspaceZOrderManager.CancelPending(this);
        Close();
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_ENTERSIZEMOVE = 0x0231;
        const int WM_EXITSIZEMOVE = 0x0232;
        const int WM_MOVING = 0x0216;
        const int WM_WINDOWPOSCHANGED = 0x0047;
        const int WM_DPICHANGED = 0x02E0;

        if (m.Msg == WM_ENTERSIZEMOVE)
        {
            _interactiveFrameMoveOrResize = true;
            _interactiveMoveToken++;
            _interactiveMoveStartMonitor = Screen.FromControl(this).DeviceName;
            _interactiveMoveVerifyTimer.Stop();
            UpdateManagedPaneWindowRegion("EnterSizeMove");
            UpdateRibbonPosition(RibbonPositionReason.EnterSizeMove, force: true);
            var managed = GetManagedEntriesInPaneOrder();
            var snapshot = CaptureZOrderSnapshot(managed.Select(x => x.Hwnd));
            LogManagedRanks("WM_ENTERSIZEMOVE", snapshot, managed);
            AppLog.Write(LogLevel.Information,
                $"Interactive move begin: workspace={WorkspaceId}, moveToken={_interactiveMoveToken}, " +
                $"managedCount={managed.Length}, frameRank={GetRank(snapshot, Handle)}, " +
                $"behindFailures={CountWorkspaceInternalBehindFailures()}, bounds={Bounds}");
            base.WndProc(ref m);
            return;
        }

        if (m.Msg == WM_EXITSIZEMOVE)
        {
            var wasInteractive = _interactiveFrameMoveOrResize;
            _interactiveFrameMoveOrResize = false;

            // Let USER32 finish its final move/resize and activation-related Z-order
            // work before placing the opaque frame below the managed windows.
            base.WndProc(ref m);

            UpdateRibbonPosition(RibbonPositionReason.ExitSizeMove, force: true);

            if (wasInteractive && !_interactiveMoveFinalizePending && !IsDisposed)
            {
                _interactiveMoveFinalizePending = true;
                BeginInvoke((Action)(() =>
                {
                    _interactiveMoveFinalizePending = false;
                    FinalizeInteractiveFrameMoveOrResize();
                }));
            }
            return;
        }


        if (m.Msg == WM_MOVING || m.Msg == WM_WINDOWPOSCHANGED || m.Msg == WM_DPICHANGED)
        {
            base.WndProc(ref m);
            var reason = m.Msg == WM_MOVING ? RibbonPositionReason.Moving :
                m.Msg == WM_DPICHANGED ? RibbonPositionReason.DpiChanged : RibbonPositionReason.WindowPosChanged;
            UpdateRibbonPosition(reason, force: m.Msg == WM_DPICHANGED);
            return;
        }

        if (m.Msg == WM_APP_MOVESIZEEND)
        {
            DrainMoveEndQueue();
            return;
        }

        if (m.Msg == WM_APP_FOREGROUND_CHANGED)
        {
            // Process the exact HWND that raised the WinEvent notification.
            // Querying GetForegroundWindow here loses short intermediate transitions
            // (for example Explorer -> shell file-operation UI -> Explorer), which
            // previously left the other managed panes behind the opaque frame.
            UpdateForegroundWorkspaceState(m.WParam);
            return;
        }

        const int WM_SYSCOMMAND = 0x0112;
        const int WM_ACTIVATE = 0x0006;
        const int WM_SIZE = 0x0005;
        const int SC_MINIMIZE = 0xF020;
        const int SC_RESTORE = 0xF120;
        const int SIZE_RESTORED = 0;
        const int SIZE_MINIMIZED = 1;
        const int SIZE_MAXIMIZED = 2;
        const int WA_INACTIVE = 0;

        if (m.Msg == WM_SIZE)
        {
            var sizeState = m.WParam.ToInt32();
            if (sizeState == SIZE_MINIMIZED)
                BeginWorkspaceMinimize(WorkspaceMinimizeReason.NativeSize);
            base.WndProc(ref m);
            if (sizeState == SIZE_MINIMIZED) FinalizeWorkspaceMinimize();
            else if (_workspaceVisibilityState is WorkspaceVisibilityState.Minimized or WorkspaceVisibilityState.Minimizing)
                BeginWorkspaceRestore(WorkspaceRestoreReason.NativeSize);
            else if (sizeState == SIZE_RESTORED || sizeState == SIZE_MAXIMIZED)
                ScheduleWindowStateRefresh(sizeState == SIZE_MAXIMIZED ? 5 : 4);
            return;
        }

        if (m.Msg == WM_SYSCOMMAND)
        {
            var command = m.WParam.ToInt32() & 0xFFF0;
            if (command == SC_MINIMIZE)
            {
                var accepted = !_trayActivationInProgress || Environment.TickCount64 >= _trayActivationUntilTick;
                if (!accepted) return;
                BeginWorkspaceMinimize(WorkspaceMinimizeReason.CaptionButton);
                base.WndProc(ref m);
                return;
            }
            if (command == SC_RESTORE && _workspaceVisibilityState is WorkspaceVisibilityState.Minimized or WorkspaceVisibilityState.Minimizing)
            {
                base.WndProc(ref m);
                BeginWorkspaceRestore(WorkspaceRestoreReason.Taskbar);
                return;
            }
            base.WndProc(ref m);
            return;
        }

        if (m.Msg == WM_ACTIVATE)
        {
            var activationState = m.WParam.ToInt32() & 0xFFFF;
            var logActivationZ = _sessionRestoreInProgress ||
                                 _initialRevealReason == InitialRevealReason.SessionRestoreCompletion;
            if (logActivationZ)
            {
                AppLog.Write(LogLevel.Information,
                    $"WM_ACTIVATE begin: frame=0x{Handle.ToInt64():X}, state={activationState}, " +
                    $"z={DescribeZOrderAroundFrame(GetManagedWindowHandlesInPaneOrder())}");
            }
            base.WndProc(ref m);

            if (logActivationZ)
            {
                AppLog.Write(LogLevel.Information,
                    $"WM_ACTIVATE end: frame=0x{Handle.ToInt64():X}, state={activationState}, " +
                    $"z={DescribeZOrderAroundFrame(GetManagedWindowHandlesInPaneOrder())}");
            }

            AppLog.Write(LogLevel.Information,
                $"WM_ACTIVATE diagnostic: workspace={WorkspaceId}, state={activationState}, " +
                $"trayActivationInProgress={_trayActivationInProgress}, windowState={WindowState}");

            if (activationState != WA_INACTIVE)
            {
                if (_modalDepth > 0 && _activeModalDialogHandle != IntPtr.Zero)
                    ScheduleModalFrameDemotion(ZRepairReason.ModalDialogOwnerActivated);
                else
                    ScheduleActivatedZOrderRepair();
            }

            return;
        }

        base.WndProc(ref m);
    }

    internal ScriptWorkspaceContext GetScriptWorkspaceContext()
    {
        var panes = new List<ScriptPaneContext>();
        foreach (var pane in _panes.OrderBy(x => x.State.Index))
        {
            var hwnd = pane.State.Hwnd;
            uint pid = 0;
            if (hwnd != IntPtr.Zero) NativeMethods.GetWindowThreadProcessId(hwnd, out pid);
            string processName = string.Empty;
            try { if (pid != 0) processName = Process.GetProcessById((int)pid).ProcessName; } catch { }
            panes.Add(new ScriptPaneContext(
                $"{WorkspaceId:N}:{pane.State.Index}", pane.State.Index, pane.State.Label,
                $"0x{hwnd.ToInt64():X}", (int)pid, processName, NativeMethods.WindowClassName(hwnd),
                NativeMethods.WindowTitle(hwnd), hwnd != IntPtr.Zero && NativeMethods.IsWindowVisible(hwnd),
                hwnd != IntPtr.Zero && NativeMethods.IsIconic(hwnd), pane.DockRectangleScreen));
        }
        return new ScriptWorkspaceContext(WorkspaceId.ToString("N"), $"0x{Handle.ToInt64():X}",
            NativeMethods.GetForegroundWindow() == Handle || OwnsWorkspaceMajorWindow(NativeMethods.GetForegroundWindow()),
            Bounds, panes);
    }

    internal void ReloadScriptTools() => _scriptTools?.Reload();

    private void InitializeToolRail()
    {
        _ribbonRail.AllowDrop = true;
        _ribbonRail.DragEnter += (_, e) =>
        {
            if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
                e.Effect = DragDropEffects.Copy;
        };
        _ribbonRail.DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is not string[] paths) return;
            foreach (var path in paths)
                RegisterTool(path);
        };

        _railClockTimer.Tick += (_, _) => UpdateRailClock();
        _railClockTimer.Start();
        EnsureDefaultTools();
        NormalizeDefaultToolMetadata();
        _scriptTools ??= new ScriptToolManager(this);
        _scriptTools.ToolsChanged += (_, _) => { if (!IsDisposed) BeginInvoke(RebuildToolRail); };
        FormClosed += (_, _) => _scriptTools?.Dispose();
        RebuildToolRail();
    }

    private void EnsureDefaultTools()
    {
        if (_toolLaunchers.Count > 0) return;
        var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        _toolLaunchers.AddRange([
            new LauncherItemState { Name = L10n.T("電卓", "Calculator"), Target = "calc.exe", IconPath = Path.Combine(system32, "calc.exe") },
            new LauncherItemState { Name = L10n.T("ペイント", "Paint"), Target = "mspaint.exe", IconPath = "embedded:paint" },
            new LauncherItemState { Name = "Notepad", Target = "notepad.exe", IconPath = Path.Combine(system32, "notepad.exe") },
            new LauncherItemState { Name = L10n.T("システム設定", "System Settings"), Target = "ms-settings:", IconPath = "embedded:settings" }
        ]);
        NormalizeDefaultToolMetadata();
    }

    private void NormalizeDefaultToolMetadata()
    {
        // v0.63: Snipping Tool is no longer a built-in default launcher.
        // Remove only the old URI-based default entry; a user-dropped executable
        // remains registered normally.
        _toolLaunchers.RemoveAll(item =>
            item.Target.Equals("ms-screenclip:", StringComparison.OrdinalIgnoreCase));

        foreach (var item in _toolLaunchers)
        {
            if (item.Target.Equals("mspaint.exe", StringComparison.OrdinalIgnoreCase))
                item.IconPath = "embedded:paint";
            else if (item.Target.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
                item.IconPath = "embedded:settings";
        }
    }

    private void RebuildToolRail()
    {
        _toolLauncherPanel.SuspendLayout();
        _toolLauncherPanel.Controls.Clear();
        foreach (var state in _toolLaunchers)
            _toolLauncherPanel.Controls.Add(CreateToolButton(state));
        if (_scriptTools is not null)
            foreach (var tool in _scriptTools.Tools.OrderBy(x => x.Manifest.DisplayName))
                _toolLauncherPanel.Controls.Add(CreateScriptToolButton(tool));
        _toolLauncherPanel.ResumeLayout(true);
        UpdateRailClock();
    }

    private void BuildToolRailControls()
    {
        _railClock.AutoSize = false;
        _railClock.Dock = DockStyle.Fill;
        _railClock.TextAlign = ContentAlignment.MiddleCenter;
        _railClock.Font = new Font("Segoe UI", 8.0f, FontStyle.Bold);
        _railClock.ForeColor = Color.Gold;
        _railClock.BackColor = Color.FromArgb(25, 25, 28);
        _railClock.Cursor = Cursors.Hand;
        _railClock.Click -= RailClockClick;
        _railClock.Click += RailClockClick;
        _toolTip.SetToolTip(_railClock, L10n.T("時計を開く", "Open Clock"));

        _toolLauncherPanel.FlowDirection = FlowDirection.TopDown;
        _toolLauncherPanel.WrapContents = false;
        _toolLauncherPanel.AutoScroll = true;
        _toolLauncherPanel.Dock = DockStyle.Fill;
        _toolLauncherPanel.BackColor = Color.FromArgb(25, 25, 28);
        _toolLauncherPanel.Padding = new Padding(3, 3, 3, 3);
        _toolLauncherPanel.Margin = Padding.Empty;

        _railStack.SuspendLayout();
        _railStack.Controls.Clear();
        _railStack.Dock = DockStyle.Fill;
        _railStack.ColumnCount = 1;
        _railStack.RowCount = 3;
        _railStack.Margin = Padding.Empty;
        _railStack.Padding = Padding.Empty;
        _railStack.BackColor = Color.FromArgb(25, 25, 28);
        _railStack.ColumnStyles.Clear();
        _railStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _railStack.RowStyles.Clear();
        _railStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        _railStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        _railStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _ribbonToggle.Dock = DockStyle.Fill;
        _ribbonToggle.Margin = Padding.Empty;
        _railClock.Margin = Padding.Empty;
        _railStack.Controls.Add(_ribbonToggle, 0, 0);
        _railStack.Controls.Add(_railClock, 0, 1);
        _railStack.Controls.Add(_toolLauncherPanel, 0, 2);
        _railStack.ResumeLayout(true);
        _ribbonRail.Controls.Add(_railStack);
        RebuildToolRail();
    }

    private void RailClockClick(object? sender, EventArgs e) => LaunchTarget("ms-clock:", "");

    private Button CreateScriptToolButton(ScriptToolDefinition tool)
    {
        var button = new Button
        {
            Width = 44, Height = 44, Margin = new Padding(2), FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(35, 35, 39), ForeColor = Color.White, Text = string.Empty,
            Image = _scriptTools?.GetIcon(tool), ImageAlign = ContentAlignment.MiddleCenter,
            Tag = tool.Manifest.Id, TabStop = false
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(65, 65, 72);
        button.Click += (_, _) => _scriptTools?.ShowTool(tool.Manifest.Id);
        _toolTip.SetToolTip(button, $"{tool.Manifest.DisplayName}\n{tool.Manifest.DisplayDescription}");
        return button;
    }

    private Button CreateToolButton(LauncherItemState state)
    {
        var button = new Button
        {
            Width = 44,
            Height = 44,
            Margin = new Padding(2, 2, 2, 2),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(35, 35, 39),
            ForeColor = Color.White,
            Text = string.Empty,
            Image = GetToolImage(state),
            ImageAlign = ContentAlignment.MiddleCenter,
            Tag = state,
            AllowDrop = false,
            TabStop = false
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(65, 65, 72);
        button.Click += (_, _) => LaunchTarget(state.Target, state.Arguments);
        button.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Right) return;

            // Freeze the panes before showing an overlay menu. This prevents the
            // opaque workspace frame from temporarily covering managed windows.
            var visualFreeze = BeginVisualFreeze(OverlayInteractionMode.NonModalOverlay);
            var menu = new ContextMenuStrip
            {
                BackColor = Color.FromArgb(36, 36, 40),
                ForeColor = Color.White,
                ShowImageMargin = false
            };
            var remove = new ToolStripMenuItem(L10n.T("ツール一覧より削除", "Remove from tool list"));
            remove.Click += (_, _) =>
            {
                _toolLaunchers.Remove(state);
                RebuildToolRail();
            };
            menu.Items.Add(remove);
            menu.Closed += (_, _) =>
            {
                // ContextMenuStrip may still be referenced by the WinForms message loop
                // immediately after Closed. Do not dispose it here; releasing the visual
                // freeze is sufficient and avoids ObjectDisposedException on outside click.
                visualFreeze.Dispose();
            };
            menu.Show(button, e.Location);
        };
        _toolTip.SetToolTip(button, state.Name);
        return button;
    }

    private static Image GetToolImage(LauncherItemState state)
    {
        try
        {
            if (state.IconPath?.StartsWith("embedded:", StringComparison.OrdinalIgnoreCase) == true)
            {
                var resourceName = state.IconPath.EndsWith("paint", StringComparison.OrdinalIgnoreCase)
                    ? "WinSpliter.Assets.PaintTool.png"
                    : state.IconPath.EndsWith("settings", StringComparison.OrdinalIgnoreCase)
                        ? "WinSpliter.Assets.SettingsTool.png"
                        : "WinSpliter.Assets.SnippingTool.png";
                using var stream = typeof(MainForm).Assembly.GetManifestResourceStream(resourceName);
                if (stream is not null)
                {
                    using var sourceImage = Image.FromStream(stream);
                    return new Bitmap(sourceImage, new Size(34, 34));
                }
            }

            var source = state.IconPath;
            if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
            {
                if (File.Exists(state.Target)) source = state.Target;
                else
                {
                    var system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
                    var candidate = Path.Combine(system32, state.Target);
                    if (File.Exists(candidate)) source = candidate;
                }
            }
            if (!string.IsNullOrWhiteSpace(source) && File.Exists(source))
            {
                using var icon = Icon.ExtractAssociatedIcon(source);
                if (icon is not null)
                    return new Bitmap(icon.ToBitmap(), new Size(34, 34));
            }
        }
        catch { }

        using var fallbackBitmap = SystemIcons.Application.ToBitmap();
        return new Bitmap(fallbackBitmap, new Size(34, 34));
    }

    private static string ToolGlyph(LauncherItemState state)
    {
        var target = state.Target.ToLowerInvariant();
        if (target.Contains("calc")) return "＋";
        if (target.Contains("notepad")) return "▤";
        if (target.Contains("paint")) return "✎";
        if (target.StartsWith("ms-settings")) return "⚙";
        if (state.IsFolder) return "▣";
        return "◆";
    }

    private void RegisterTool(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        var full = Path.GetFullPath(path);
        if (_toolLaunchers.Any(x => string.Equals(x.Target, full, StringComparison.OrdinalIgnoreCase))) return;
        _toolLaunchers.Add(new LauncherItemState
        {
            Name = Directory.Exists(full) ? new DirectoryInfo(full).Name : Path.GetFileNameWithoutExtension(full),
            Target = full,
            IsFolder = Directory.Exists(full),
            IconPath = File.Exists(full) ? full : null
        });
        RebuildToolRail();
    }

    private void SetToolLaunchers(IEnumerable<LauncherItemState>? states)
    {
        _toolLaunchers.Clear();
        if (states is not null)
        {
            foreach (var state in states.Where(x => !string.IsNullOrWhiteSpace(x.Target)))
                _toolLaunchers.Add(new LauncherItemState { Name = state.Name, Target = state.Target, Arguments = state.Arguments, IsFolder = state.IsFolder, IconPath = state.IconPath });
        }
        EnsureDefaultTools();
        NormalizeDefaultToolMetadata();
        RebuildToolRail();
    }

    private static void LaunchTarget(string target, string? arguments)
    {
        try
        {
            if (Directory.Exists(target))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{target}\"") { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo(target, arguments ?? string.Empty) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, L10n.T("起動エラー", "Launch Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void UpdateRailClock() => _railClock.Text = DateTime.Now.ToString("HH:mm");

    private void RibbonToggleClick(object? sender, EventArgs e) => ToggleRibbon();

    private void NewWorkspace()
    {
        var result = ShowModalMessage(
            L10n.T("現在の配置を解除して新しいワークスペースを作成しますか？", "Detach the current layout and create a new workspace?"),
            "WinSpliter", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (result != DialogResult.Yes) return;
        ReleaseAllDockedWindows();
        foreach (var pane in _panes) pane.State.Hwnd = IntPtr.Zero;
        ApplyLayout(LayoutKind.Grid2x2);
        AppLog.Write(LogLevel.Information, "New workspace created");
    }

    private void ShowSettings()
    {
        using var settings = new SettingsForm(null);
        if (ShowModal(settings, DialogPlacement.CenterOwner) == DialogResult.OK) ApplyLanguage();
    }

    private void BuildRibbon()
    {
        _ribbonRail.SuspendLayout();
        _ribbonRail.Controls.Clear();
        _ribbonRail.Dock = DockStyle.None;
        _ribbonRail.Width = RibbonRailWidth;
        _ribbonRail.BackColor = Color.FromArgb(25, 25, 28);

        _ribbonToggle.Text = "☰";
        _ribbonToggle.Dock = DockStyle.Fill;
        _ribbonToggle.Height = 58;
        _ribbonToggle.FlatStyle = FlatStyle.Flat;
        _ribbonToggle.FlatAppearance.BorderSize = 0;
        _ribbonToggle.BackColor = Color.FromArgb(25, 25, 28);
        _ribbonToggle.ForeColor = ThemeColors.HamburgerAccent;
        _ribbonToggle.Font = new Font("Segoe UI Symbol", 18, FontStyle.Bold);
        _ribbonToggle.AccessibleName = L10n.T("リボンを開閉", "Expand or collapse ribbon");
        _ribbonToggle.Click -= RibbonToggleClick;
        _ribbonToggle.Click += RibbonToggleClick;
        BuildToolRailControls();
        _ribbonRail.ResumeLayout(true);

        _ribbonOverlay.SuspendLayout();
        _ribbonOverlay.Controls.Clear();
        _ribbonOverlay.BackColor = Color.FromArgb(31, 31, 35);
        _ribbonOverlay.Height = RibbonOverlayHeight;
        _ribbonOverlay.Visible = _ribbonVisualState != RibbonVisualState.Closed;
        _ribbonOverlay.BackgroundImage = null;

        _ribbonContent.Dock = DockStyle.Fill;
        _ribbonContent.BackColor = Color.FromArgb(54, 54, 62);
        _ribbonContent.Padding = new Padding(1);
        _ribbonContent.Controls.Clear();

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoScroll = false,
            BackColor = Color.FromArgb(31, 31, 35),
            Padding = new Padding(4, 4, 4, 4)
        };

        flow.Controls.Add(RibbonButton("＋", L10n.T("新規", "New"), (_, _) => NewWorkspace()));
        flow.Controls.Add(RibbonButton("▣", L10n.T("保存", "Save"), (_, _) => SaveWorkspace()));
        flow.Controls.Add(RibbonMenuButton("▦", L10n.T("レイアウト", "Layout")));
        flow.Controls.Add(RibbonButton("⚙", L10n.T("設定", "Settings"), (_, _) => ShowSettings()));
        flow.Controls.Add(RibbonButton("＋□", L10n.T("追加", "Add Window"), (_, _) => AddWindowToSelected()));
        flow.Controls.Add(RibbonButton("↗", L10n.T("切離し", "Detach"), (_, _) => DetachSelected()));
        flow.Controls.Add(RibbonButton("◉", L10n.T("枠色", "Frame Color"), (_, _) => ChangeSelectedColor()));
        flow.Controls.Add(RibbonButton("↻", L10n.T("再整列", "Realign"), (_, _) => SyncWindows()));

        flow.PerformLayout();
        _ribbonDesiredWidth = Math.Max(360, flow.PreferredSize.Width + _ribbonContent.Padding.Horizontal + 2);
        _ribbonContent.Controls.Add(flow);
        _ribbonOverlay.Controls.Add(_ribbonContent);
        _ribbonOverlay.ResumeLayout(true);
        _ribbonRail.BringToFront();
        UpdateRibbonPosition(RibbonPositionReason.Build, force: true);
    }

    private Rectangle CalculateRibbonBoundsScreen()
    {
        int width = _ribbonOverlay.Width;
        if (_ribbonVisualState == RibbonVisualState.Open)
            width = _ribbonTargetWidth;
        width = Math.Max(0, width);

        Rectangle anchor = RectangleToScreen(new Rectangle(RibbonRailWidth, 0, 1, RibbonOverlayHeight));
        Rectangle workingArea = Screen.FromControl(this).WorkingArea;
        int x = anchor.Left;
        int y = anchor.Top;
        if (width > 0)
        {
            x = Math.Clamp(x, workingArea.Left, Math.Max(workingArea.Left, workingArea.Right - width));
            y = Math.Clamp(y, workingArea.Top, Math.Max(workingArea.Top, workingArea.Bottom - RibbonOverlayHeight));
        }
        return new Rectangle(x, y, width, width > 0 ? RibbonOverlayHeight : 0);
    }

    private void UpdateRibbonPosition(RibbonPositionReason reason, bool force = false)
    {
        if (IsDisposed || Disposing || !IsHandleCreated) return;
        if (_ribbonVisualState == RibbonVisualState.Closed && !_ribbonOverlay.Visible) return;
        if (!Visible || WindowState == FormWindowState.Minimized)
        {
            HideRibbonImmediately();
            return;
        }

        _ribbonTargetWidth = Math.Min(Math.Max(360, _ribbonDesiredWidth), Math.Max(360, ClientSize.Width - RibbonRailWidth));
        Rectangle target = CalculateRibbonBoundsScreen();
        Rectangle before = _ribbonOverlay.Bounds;
        bool apiCalled = force || before != target;
        bool apiResult = true;
        int error = 0;
        if (apiCalled)
        {
            apiResult = NativeMethods.SetWindowPos(
                _ribbonOverlay.Handle, IntPtr.Zero, target.X, target.Y, target.Width, target.Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOZORDER |
                (target.Width > 0 ? NativeMethods.SWP_SHOWWINDOW : 0));
            if (!apiResult) error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
        }
        AppLog.Write(LogLevel.Debug,
            $"Ribbon position: workspace={WorkspaceId}, reason={reason}, frameBounds={Bounds}, " +
            $"targetBounds={target}, actualBefore={before}, apiCalled={apiCalled}, apiResult={apiResult}, error={error}");
    }

    private void SetRibbonVisualState(RibbonVisualState newState, string reason)
    {
        var oldState = _ribbonVisualState;
        _ribbonVisualState = newState;
        bool showBorder = newState == RibbonVisualState.Open;
        _ribbonOverlay.ShowExpandedBorder = showBorder;
        AppLog.Write(LogLevel.Debug,
            $"Ribbon state: workspace={WorkspaceId}, oldState={oldState}, newState={newState}, " +
            $"reason={reason}, borderVisible={showBorder}");
    }

    private void LogRibbonVisibility(string action)
    {
        AppLog.Write(LogLevel.Debug,
            $"Ribbon visibility: workspace={WorkspaceId}, frameVisible={Visible}, frameState={WindowState}, " +
            $"ribbonVisible={_ribbonOverlay.Visible}, visualState={_ribbonVisualState}, action={action}");
    }

    private void PositionRibbon()
    {
        UpdateRibbonPosition(RibbonPositionReason.MainFormResize);
    }

    private static double EaseOutCubic(double progress)
    {
        var remaining = 1.0 - Math.Clamp(progress, 0.0, 1.0);
        return 1.0 - (remaining * remaining * remaining);
    }

    private void BeginRibbonTransition(RibbonVisualState targetState, int targetWidth, int durationMs, string reason)
    {
        var previousState = _ribbonVisualState;
        int currentWidth = Math.Max(0, _ribbonOverlay.Width);
        _ribbonAnimationStartWidth = currentWidth;
        _ribbonAnimationTargetWidth = Math.Max(0, targetWidth);
        _ribbonAnimationDurationMs = Math.Max(1, durationMs);
        _ribbonTransitionWatch.Restart();
        SetRibbonVisualState(targetState, reason);

        AppLog.Write(LogLevel.Debug,
            $"Ribbon transition: workspace={WorkspaceId}, from={previousState}, " +
            $"to={targetState}, startWidth={_ribbonAnimationStartWidth}, targetWidth={_ribbonAnimationTargetWidth}, " +
            $"durationMs={_ribbonAnimationDurationMs}, bitmapAnimation=False");

        if (!_ribbonAnimation.Enabled)
            _ribbonAnimation.Start();
    }

    private void AnimateRibbonStep()
    {
        if (_ribbonVisualState is not (RibbonVisualState.Opening or RibbonVisualState.Closing))
        {
            _ribbonAnimation.Stop();
            return;
        }

        double elapsed = _ribbonTransitionWatch.Elapsed.TotalMilliseconds;
        double progress = Math.Clamp(elapsed / _ribbonAnimationDurationMs, 0.0, 1.0);
        double eased = EaseOutCubic(progress);
        int next = (int)Math.Round(_ribbonAnimationStartWidth +
            ((_ribbonAnimationTargetWidth - _ribbonAnimationStartWidth) * eased));
        next = Math.Clamp(next, 0, Math.Max(_ribbonTargetWidth, _ribbonAnimationStartWidth));

        if (next > 0 && !_ribbonOverlay.Visible)
        {
            _ribbonOverlay.Show(this);
            LogRibbonVisibility("Show");
        }

        _ribbonOverlay.SetBounds(_ribbonOverlay.Left, _ribbonOverlay.Top,
            next, next > 0 ? RibbonOverlayHeight : 0);
        UpdateRibbonPosition(RibbonPositionReason.Animation);
        _ribbonRail.BringToFront();

        AppLog.Write(LogLevel.Debug,
            $"Ribbon frame: state={_ribbonVisualState}, elapsedMs={(int)elapsed}, progress={progress:F3}, " +
            $"width={next}, visible={_ribbonOverlay.Visible}, borderVisible={_ribbonOverlay.ShowExpandedBorder}");

        if (progress < 1.0)
            return;

        _ribbonAnimation.Stop();
        _ribbonTransitionWatch.Stop();

        if (_ribbonVisualState == RibbonVisualState.Opening)
        {
            _ribbonOverlay.SetBounds(_ribbonOverlay.Left, _ribbonOverlay.Top,
                _ribbonTargetWidth, RibbonOverlayHeight);
            UpdateRibbonPosition(RibbonPositionReason.Animation, force: true);
            SetRibbonVisualState(RibbonVisualState.Open, "OpenCompleted");
            _ribbonOverlay.Invalidate();
            AppLog.Write(LogLevel.Debug,
                $"Ribbon transition complete: state=Open, durationActualMs={(int)elapsed}, " +
                $"overlayVisible={_ribbonOverlay.Visible}, overlayBounds={_ribbonOverlay.Bounds}, " +
                $"backgroundImageIsNull={_ribbonOverlay.BackgroundImage is null}");
        }
        else
        {
            _ribbonContent.Visible = false;
            _ribbonOverlay.ShowExpandedBorder = false;
            _ribbonOverlay.Hide();
            _ribbonOverlay.SetBounds(_ribbonOverlay.Left, _ribbonOverlay.Top, 0, 0);
            SetRibbonVisualState(RibbonVisualState.Closed, "CloseCompleted");
            LogRibbonVisibility("Hide");
            _ribbonRail.BringToFront();
            _ribbonRail.Invalidate();
            AppLog.Write(LogLevel.Debug,
                $"Ribbon transition complete: state=Closed, durationActualMs={(int)elapsed}, " +
                $"overlayVisible={_ribbonOverlay.Visible}, overlayBounds={_ribbonOverlay.Bounds}, " +
                $"backgroundImageIsNull={_ribbonOverlay.BackgroundImage is null}");
        }
    }

    private void HideRibbonImmediately()
    {
        _ribbonAnimation.Stop();
        _ribbonTransitionWatch.Reset();
        _ribbonExpanded = false;
        _ribbonOverlay.ShowExpandedBorder = false;
        _ribbonOverlay.BackgroundImage = null;
        _ribbonContent.Visible = false;
        _ribbonOverlay.Hide();
        if (IsHandleCreated)
        {
            Point screen = PointToScreen(new Point(RibbonRailWidth, 0));
            _ribbonOverlay.SetBounds(screen.X, screen.Y, 0, 0);
        }
        SetRibbonVisualState(RibbonVisualState.Closed, "CloseCompleted");
        LogRibbonVisibility("Hide");
        _ribbonRail.BringToFront();
    }

    private Control RibbonButton(string symbol, string caption, EventHandler click)
    {
        var button = new Button
        {
            Width = 82,
            Height = 62,
            Margin = new Padding(4, 1, 4, 1),
            FlatStyle = FlatStyle.Flat,
            FlatAppearance =
            {
                BorderSize = 1,
                BorderColor = Color.FromArgb(92, 92, 104),
                MouseOverBackColor = Color.FromArgb(66, 66, 74),
                MouseDownBackColor = Color.FromArgb(78, 78, 88)
            },
            BackColor = Color.FromArgb(35, 35, 40),
            ForeColor = Color.White,
            Text = $"{symbol}\r\n{caption}",
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 9f)
        };
        button.Click += click;
        return button;
    }

    private Control RibbonMenuButton(string symbol, string caption)
    {
        var button = (Button)RibbonButton(symbol, caption, (_, _) => { });
        var menu = new ContextMenuStrip
        {
            BackColor = Color.FromArgb(42, 42, 46),
            ForeColor = Color.White,
            Renderer = new DarkMenuRenderer()
        };
        AddLayoutMenuItem(menu, L10n.T("横2分割", "2 Columns"), LayoutKind.Columns2);
        AddLayoutMenuItem(menu, L10n.T("横3分割", "3 Columns"), LayoutKind.Columns3);
        AddLayoutMenuItem(menu, L10n.T("横4分割", "4 Columns"), LayoutKind.Columns4);
        menu.Items.Add(new ToolStripSeparator());
        AddLayoutMenuItem(menu, L10n.T("縦2分割", "2 Rows"), LayoutKind.Rows2);
        AddLayoutMenuItem(menu, L10n.T("縦3分割", "3 Rows"), LayoutKind.Rows3);
        AddLayoutMenuItem(menu, L10n.T("縦4分割", "4 Rows"), LayoutKind.Rows4);
        menu.Items.Add(new ToolStripSeparator());
        AddLayoutMenuItem(menu, "2 × 2", LayoutKind.Grid2x2);
        button.Click += (_, _) => menu.Show(button, new Point(0, button.Height));
        return button;
    }

    private void AddLayoutMenuItem(ContextMenuStrip menu, string text, LayoutKind kind)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) => ApplyLayout(kind);
        menu.Items.Add(item);
    }

    private void ToggleRibbon()
    {
        long tick = Environment.TickCount64;
        Point buttonCenter = _ribbonToggle.PointToScreen(
            new Point(Math.Max(0, _ribbonToggle.Width / 2), Math.Max(0, _ribbonToggle.Height / 2)));
        IntPtr windowAtButton = NativeMethods.WindowFromPoint(
            new NativeMethods.POINT { X = buttonCenter.X, Y = buttonCenter.Y });

        AppLog.Write(LogLevel.Debug,
            $"Ribbon input: workspace={WorkspaceId}, event=Click, tick={tick}, stateBefore={_ribbonVisualState}, " +
            $"overlayVisible={_ribbonOverlay.Visible}, overlayBounds={_ribbonOverlay.Bounds}, " +
            $"buttonEnabled={_ribbonToggle.Enabled}, windowAtButtonPoint=0x{windowAtButton.ToInt64():X}, handlerCountExpected=1");

        // Only suppress an accidental duplicate event generated within the same
        // native click sequence. Normal rapid user reversals remain responsive.
        if (tick - _lastRibbonInputTick < 35)
            return;
        _lastRibbonInputTick = tick;

        bool openRequested = _ribbonVisualState is RibbonVisualState.Closed or RibbonVisualState.Closing;
        _ribbonExpanded = openRequested;
        _ribbonTargetWidth = Math.Min(Math.Max(360, _ribbonDesiredWidth),
            Math.Max(360, ClientSize.Width - RibbonRailWidth));
        _ribbonOverlay.BackgroundImage = null;
        _ribbonOverlay.ShowExpandedBorder = false;

        if (openRequested)
        {
            _ribbonContent.Visible = true;
            if (_ribbonVisualState == RibbonVisualState.Closed)
            {
                Point screen = PointToScreen(new Point(RibbonRailWidth, 0));
                _ribbonOverlay.SetBounds(screen.X, screen.Y, 1, RibbonOverlayHeight);
            }
            if (!_ribbonOverlay.Visible)
            {
                _ribbonOverlay.Show(this);
                LogRibbonVisibility("Show");
            }
            UpdateRibbonPosition(RibbonPositionReason.Open, force: true);
            _ribbonOverlay.KeepAboveManagedWindows();
            BeginRibbonTransition(RibbonVisualState.Opening, _ribbonTargetWidth, 190, "Hamburger");
        }
        else
        {
            _ribbonOverlay.ShowExpandedBorder = false;
            _ribbonOverlay.Invalidate();
            BeginRibbonTransition(RibbonVisualState.Closing, 0, 150, "CloseRequested");
        }

        _ribbonRail.BringToFront();
    }

    private void AddLayoutItem(ToolStripDropDownButton menu, string text, LayoutKind kind)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) => ApplyLayout(kind);
        menu.DropDownItems.Add(item);
    }


    private void ApplyConfiguredInitialPaneLayout()
    {
        var columns = Math.Clamp(SettingsStore.Current.InitialPaneColumns, 1, 8);
        var rows = Math.Clamp(SettingsStore.Current.InitialPaneRows, 1, 8);
        while (columns * rows > 8 && rows > 1) rows--;
        while (columns * rows > 8 && columns > 1) columns--;
        ApplyPaneGrid(columns, rows);
    }

    private void ApplyPaneGrid(int columns, int rows, IReadOnlyList<PaneState>? stateOverride = null)
    {
        columns = Math.Clamp(columns, 1, 8);
        rows = Math.Clamp(rows, 1, 8);
        var count = Math.Clamp(columns * rows, 1, 8);
        var oldStates = stateOverride?.ToList() ?? _panes.Select(p => p.State).ToList();
        _layoutKind = columns == 2 && rows == 2
            ? LayoutKind.Grid2x2
            : rows == 1 ? ColumnsKind(Math.Max(2, columns))
            : columns == 1 ? RowsKind(Math.Max(2, rows))
            : LayoutKind.Grid2x2;
        _maximizedPane = null;

        _layoutHost.SuspendLayout();
        _layoutHost.Controls.Clear();
        _panes.Clear();
        _splitters.Clear();

        for (var i = 0; i < count; i++)
        {
            var state = i < oldStates.Count
                ? oldStates[i]
                : new PaneState { Index = i, ColorArgb = PaneColors[i % PaneColors.Length], Label = $"Pane {i + 1}" };
            state.Index = i;
            _panes.Add(CreatePane(state));
        }

        Control root = count == 1
            ? _panes[0]
            : BuildConfiguredGrid(_panes, columns, rows);
        _layoutHost.Controls.Add(root);
        root.Dock = DockStyle.Fill;
        _layoutHost.ResumeLayout(true);
        SelectPane(_panes[0]);
        SyncWindows();
        AppLog.Write(LogLevel.Information, $"Initial pane layout applied: columns={columns}, rows={rows}, panes={count}");
    }

    private Control BuildConfiguredGrid(IReadOnlyList<DockPane> panes, int columns, int rows)
    {
        if (columns <= 1) return BuildLinearLayout(panes, Orientation.Horizontal);
        if (rows <= 1) return BuildLinearLayout(panes, Orientation.Vertical);

        var columnControls = new List<Control>();
        for (var column = 0; column < columns; column++)
        {
            var columnPanes = new List<DockPane>();
            for (var row = 0; row < rows; row++)
            {
                var index = row * columns + column;
                if (index < panes.Count) columnPanes.Add(panes[index]);
            }
            if (columnPanes.Count > 0)
                columnControls.Add(columnPanes.Count == 1
                    ? columnPanes[0]
                    : BuildLinearLayout(columnPanes, Orientation.Horizontal));
        }
        return columnControls.Count == 1
            ? columnControls[0]
            : BuildLinearControls(columnControls, Orientation.Vertical);
    }

    private Control BuildLinearControls(IReadOnlyList<Control> controls, Orientation orientation)
    {
        if (controls.Count == 1) return controls[0];
        var split = NewSplitter(orientation);
        split.SplitRatio = 1f / controls.Count;
        split.Panel1.Controls.Add(controls[0]);
        split.Panel2.Controls.Add(BuildLinearControls(controls.Skip(1).ToList(), orientation));
        return split;
    }

    private void ApplyLayout(LayoutKind kind, IReadOnlyList<float>? savedRatios = null, IReadOnlyList<PaneState>? stateOverride = null)
    {
        var oldStates = stateOverride?.ToList() ?? _panes.Select(p => p.State).ToList();
        _layoutKind = kind;
        _maximizedPane = null;

        _layoutHost.SuspendLayout();
        _layoutHost.Controls.Clear();
        _panes.Clear();
        _splitters.Clear();

        int count = kind switch
        {
            LayoutKind.Columns2 or LayoutKind.Rows2 => 2,
            LayoutKind.Columns3 or LayoutKind.Rows3 => 3,
            LayoutKind.Columns4 or LayoutKind.Rows4 or LayoutKind.Grid2x2 => 4,
            LayoutKind.GridLeft2Right1 => 3,
            LayoutKind.Columns5 or LayoutKind.Rows5 => 5,
            LayoutKind.Columns6 or LayoutKind.Rows6 => 6,
            LayoutKind.Columns7 or LayoutKind.Rows7 => 7,
            LayoutKind.Columns8 or LayoutKind.Rows8 => 8,
            _ => 4
        };

        for (int i = 0; i < count; i++)
        {
            var state = i < oldStates.Count
                ? oldStates[i]
                : new PaneState { Index = i, ColorArgb = PaneColors[i % PaneColors.Length], Label = $"Pane {i + 1}" };
            state.Index = i;
            var pane = CreatePane(state);
            _panes.Add(pane);
        }

        Control root = kind switch
        {
            LayoutKind.Columns2 => BuildLinearLayout(_panes, Orientation.Vertical),
            LayoutKind.Columns3 => BuildLinearLayout(_panes, Orientation.Vertical),
            LayoutKind.Columns4 or LayoutKind.Columns5 or LayoutKind.Columns6 or LayoutKind.Columns7 or LayoutKind.Columns8 => BuildLinearLayout(_panes, Orientation.Vertical),
            LayoutKind.Rows2 => BuildLinearLayout(_panes, Orientation.Horizontal),
            LayoutKind.Rows3 => BuildLinearLayout(_panes, Orientation.Horizontal),
            LayoutKind.Rows4 or LayoutKind.Rows5 or LayoutKind.Rows6 or LayoutKind.Rows7 or LayoutKind.Rows8 => BuildLinearLayout(_panes, Orientation.Horizontal),
            LayoutKind.GridLeft2Right1 => BuildGridLeft2Right1(_panes),
            _ => BuildGrid2x2(_panes)
        };

        _layoutHost.Controls.Add(root);
        root.Dock = DockStyle.Fill;
        _layoutHost.ResumeLayout(true);

        if (savedRatios is not null)
        {
            for (int i = 0; i < Math.Min(savedRatios.Count, _splitters.Count); i++)
                _splitters[i].SplitRatio = savedRatios[i];
        }

        SelectPane(_panes[0]);
        SyncWindows();
    }


    private DockPane CreatePane(PaneState state)
    {
        var pane = new DockPane(state) { Dock = DockStyle.Fill };
        pane.SelectRequested += (_, _) => SelectPane(pane, activateManagedWindow: true);
        pane.MaximizeRequested += (_, _) => TogglePaneMaximize(pane);
        pane.AddPaneRequested += (_, e) => AddPane(pane, e.Orientation);
        pane.AddWindowRequested += (_, _) => { if (IsPaneOccupied(pane)) return; SelectPane(pane); AddWindowToSelected(); };
        pane.DetachRequested += (_, _) => { SelectPane(pane); DetachSelected(); };
        pane.RemovePaneRequested += (_, _) => RemovePane(pane);
        pane.ContextMenuOpening += (_, _) => BeginPaneContextMenu(pane);
        pane.ContextMenuOpened += (_, _) => PaneContextMenuOpened(pane);
        pane.ContextMenuClosed += (_, _) => EndPaneContextMenu();
        return pane;
    }

    private void AddPane(DockPane targetPane, Orientation orientation)
    {
        if (_panes.Count >= 8)
        {
            ShowModalMessage(L10n.T("枠は最大8個です。", "A maximum of 8 panes is supported."), "WinSpliter");
            return;
        }

        var parent = targetPane.Parent;
        if (parent is null) return;

        var state = new PaneState
        {
            Index = _panes.Count,
            ColorArgb = PaneColors[_panes.Count % PaneColors.Length],
            Label = $"Pane {_panes.Count + 1}"
        };
        var newPane = CreatePane(state);
        _panes.Add(newPane);

        parent.SuspendLayout();
        parent.Controls.Remove(targetPane);

        var split = NewSplitter(orientation);
        split.SplitRatio = 0.5f;
        split.Panel1.Controls.Add(targetPane);
        split.Panel2.Controls.Add(newPane);
        parent.Controls.Add(split);
        split.Dock = DockStyle.Fill;
        parent.ResumeLayout(true);

        ReindexPanes();
        SelectPane(newPane);
        SyncWindows();
        ArrangeWorkspaceZOrderNormal();
        AppLog.Write(LogLevel.Information, $"Pane split locally: {orientation}");
    }

    private void RemovePane(DockPane pane)
    {
        if (pane.State.Hwnd != IntPtr.Zero && NativeMethods.IsWindow(pane.State.Hwnd)) return;
        if (_panes.Count <= 1)
        {
            ShowModalMessage(L10n.T("最後の枠は閉じられません。", "The last pane cannot be closed."), "WinSpliter");
            return;
        }

        if (pane.Parent is not SplitterPanel ownPanel || ownPanel.Parent is not ProportionalSplitContainer owner)
        {
            // Compatibility fallback for old flat layouts.
            var remaining = _panes.Where(p => p != pane).Select(p => p.State).ToList();
            ApplyLayout(remaining.Count == 3 ? LayoutKind.GridLeft2Right1 : ColumnsKind(remaining.Count), stateOverride: remaining);
            return;
        }

        var siblingPanel = ReferenceEquals(ownPanel, owner.Panel1) ? owner.Panel2 : owner.Panel1;
        var sibling = siblingPanel.Controls.Count > 0 ? siblingPanel.Controls[0] : null;
        var grandParent = owner.Parent;
        if (sibling is null || grandParent is null) return;

        grandParent.SuspendLayout();
        siblingPanel.Controls.Remove(sibling);
        grandParent.Controls.Remove(owner);
        grandParent.Controls.Add(sibling);
        sibling.Dock = DockStyle.Fill;
        grandParent.ResumeLayout(true);

        _splitters.Remove(owner);
        owner.Dispose();
        _panes.Remove(pane);
        pane.Dispose();
        ReindexPanes();
        SelectPane(_panes[0]);
        SyncWindows();
        ArrangeWorkspaceZOrderNormal();
        AppLog.Write(LogLevel.Information, "Empty pane removed locally");
    }

    private void ReindexPanes()
    {
        for (int i = 0; i < _panes.Count; i++)
        {
            _panes[i].State.Index = i;
            if (string.IsNullOrWhiteSpace(_panes[i].State.Label) || _panes[i].State.Label.StartsWith("Pane ", StringComparison.Ordinal))
                _panes[i].State.Label = $"Pane {i + 1}";
            _panes[i].RefreshCaption();
        }
    }

    private void BeginPaneContextMenu(DockPane pane)
    {
        _contextMenuActivationGeneration = ClaimAsActiveWorkspaceFromUserSelection();
        _contextMenuDepth++;
        _activeContextMenuHandle = IntPtr.Zero;
        _paneMenuVisualFreeze ??= BeginVisualFreeze(OverlayInteractionMode.NonModalOverlay);

        var entries = GetManagedEntriesInPaneOrder();
        AppLog.Write(LogLevel.Information,
            $"Pane menu opening: pane={pane.State.Index}, frame=0x{Handle.ToInt64():X}, popup=not-created, " +
            $"contextDepth={_contextMenuDepth}, frameRank={GetRank(CaptureZOrderSnapshot(entries.Select(x => x.Hwnd)), Handle)}, " +
            $"managedRanks=[{string.Join(", ", entries.Select(x => $"pane={x.Pane.State.Index}:0x{x.Hwnd.ToInt64():X}"))}], " +
            $"behind=[{string.Join(", ", entries.Select(x => $"pane={x.Pane.State.Index}:{IsWindowBehindFrame(x.Hwnd)}"))}]");

        // The click that opens the popup can activate the opaque frame before the
        // popup HWND exists. Repair only the frame, once, before showing it.
        DemoteFrameBelowManagedWindows(ZRepairReason.PaneContextMenuOpening, logInformation: true);
    }

    private void PaneContextMenuOpened(DockPane pane)
    {
        _activeContextMenuHandle = pane.ContextMenuHandle;
        var popupHandle = _activeContextMenuHandle;

        AppLog.Write(LogLevel.Information,
            $"Pane menu shown: pane={pane.State.Index}, popupHwnd=0x{popupHandle.ToInt64():X}, " +
            $"foregroundHwnd=0x{NativeMethods.GetForegroundWindow().ToInt64():X}, contextDepth={_contextMenuDepth}");

        if (!IsHandleCreated || IsDisposed || Disposing)
            return;

        BeginInvoke((Action)(() =>
        {
            if (_contextMenuDepth <= 0 || popupHandle == IntPtr.Zero ||
                popupHandle != _activeContextMenuHandle || !NativeMethods.IsWindow(popupHandle))
                return;

            if (!IsCurrentActivationGeneration(_contextMenuActivationGeneration))
            {
                AppLog.Write(LogLevel.Information,
                    $"Z repair skipped: reason=StaleWorkspaceGeneration, frame=0x{Handle.ToInt64():X}, " +
                    $"generation={_contextMenuActivationGeneration}");
                return;
            }

            ActivateWorkspaceVisualGroup(WorkspaceZOrderReason.PaneMenuOpened, activateFrame: false);
            MaintainContextMenuZOrder();

            var entries = GetManagedEntriesInPaneOrder();
            var snapshot = CaptureZOrderSnapshot(entries.Select(x => x.Hwnd).Append(popupHandle));
            AppLog.Write(LogLevel.Information,
                $"Pane menu repair: pane={pane.State.Index}, popupHwnd=0x{popupHandle.ToInt64():X}, " +
                $"foregroundHwnd=0x{NativeMethods.GetForegroundWindow().ToInt64():X}, " +
                $"frameRankAfter={GetRank(snapshot, Handle)}, popupRank={GetRank(snapshot, popupHandle)}, " +
                $"behindFailures={entries.Count(x => IsWindowBehindFrame(x.Hwnd))}");
        }));
    }

    private void EndPaneContextMenu()
    {
        var closedHandle = _activeContextMenuHandle;
        if (_contextMenuDepth > 0) _contextMenuDepth--;
        if (_contextMenuDepth != 0)
            return;

        _activeContextMenuHandle = IntPtr.Zero;
        _paneMenuVisualFreeze?.Dispose();
        _paneMenuVisualFreeze = null;

        if (!IsHandleCreated || IsDisposed || Disposing)
            return;

        BeginInvoke((Action)(() =>
        {
            if (_sessionRestoreInProgress || !Visible || WindowState == FormWindowState.Minimized)
                return;

            if (!IsCurrentActivationGeneration(_contextMenuActivationGeneration))
            {
                AppLog.Write(LogLevel.Information,
                    $"Z repair skipped: reason=StaleWorkspaceGeneration, frame=0x{Handle.ToInt64():X}, " +
                    $"generation={_contextMenuActivationGeneration}");
                return;
            }

            SyncWindows();
            var failures = DemoteFrameBelowManagedWindows(
                ZRepairReason.PaneContextMenuClosed, logInformation: true);
            AppLog.Write(LogLevel.Information,
                $"Pane menu closed: popupHwnd=0x{closedHandle.ToInt64():X}, contextDepth={_contextMenuDepth}, " +
                $"behindFailures={failures}");
        }));
    }

    private static LayoutKind ColumnsKind(int count) => count switch
    {
        2 => LayoutKind.Columns2, 3 => LayoutKind.Columns3, 4 => LayoutKind.Columns4,
        5 => LayoutKind.Columns5, 6 => LayoutKind.Columns6, 7 => LayoutKind.Columns7, _ => LayoutKind.Columns8
    };

    private static LayoutKind RowsKind(int count) => count switch
    {
        2 => LayoutKind.Rows2, 3 => LayoutKind.Rows3, 4 => LayoutKind.Rows4,
        5 => LayoutKind.Rows5, 6 => LayoutKind.Rows6, 7 => LayoutKind.Rows7, _ => LayoutKind.Rows8
    };

    private Control BuildLinearLayout(IReadOnlyList<DockPane> panes, Orientation orientation)
    {
        if (panes.Count == 1) return panes[0];

        var split = NewSplitter(orientation);
        split.SplitRatio = 1f / panes.Count;
        split.Panel1.Controls.Add(panes[0]);
        split.Panel2.Controls.Add(BuildLinearLayout(panes.Skip(1).ToList(), orientation));
        return split;
    }

    private Control BuildGrid2x2(IReadOnlyList<DockPane> panes)
    {
        var outer = NewSplitter(Orientation.Vertical);
        var left = NewSplitter(Orientation.Horizontal);
        var right = NewSplitter(Orientation.Horizontal);

        left.Panel1.Controls.Add(panes[0]);
        left.Panel2.Controls.Add(panes[2]);
        right.Panel1.Controls.Add(panes[1]);
        right.Panel2.Controls.Add(panes[3]);
        outer.Panel1.Controls.Add(left);
        outer.Panel2.Controls.Add(right);
        return outer;
    }

    private Control BuildGridLeft2Right1(IReadOnlyList<DockPane> panes)
    {
        if (panes.Count < 3) return BuildLinearLayout(panes, Orientation.Vertical);

        var outer = NewSplitter(Orientation.Vertical);
        var left = NewSplitter(Orientation.Horizontal);
        outer.SplitRatio = 0.5f;
        left.SplitRatio = 0.5f;

        left.Panel1.Controls.Add(panes[0]);
        left.Panel2.Controls.Add(panes[1]);
        outer.Panel1.Controls.Add(left);
        outer.Panel2.Controls.Add(panes[2]);
        return outer;
    }

    private ProportionalSplitContainer NewSplitter(Orientation orientation)
    {
        var split = new ProportionalSplitContainer { Orientation = orientation, SplitRatio = 0.5f };
        split.SplitterMoved += (_, _) =>
        {
            SyncWindows(forceBoundsValidation: true);
            ScheduleManagedPaneRegionUpdate("SplitterMoved");
        };
        _splitters.Add(split);
        return split;
    }

    private List<float> CaptureSplitRatios() => _splitters.Select(s => s.SplitRatio).ToList();

    private LayoutNodeState? CaptureLayoutTree()
    {
        if (_layoutHost.Controls.Count == 0) return null;
        return CaptureLayoutNode(_layoutHost.Controls[0]);
    }

    private LayoutNodeState? CaptureLayoutNode(Control control)
    {
        if (control is DockPane pane)
        {
            return new LayoutNodeState
            {
                Kind = "Pane",
                PaneIndex = Math.Max(0, _panes.IndexOf(pane))
            };
        }

        if (control is ProportionalSplitContainer split)
        {
            var first = split.Panel1.Controls.Count > 0 ? CaptureLayoutNode(split.Panel1.Controls[0]) : null;
            var second = split.Panel2.Controls.Count > 0 ? CaptureLayoutNode(split.Panel2.Controls[0]) : null;
            return new LayoutNodeState
            {
                Kind = "Split",
                Orientation = split.Orientation,
                SplitRatio = split.SplitRatio,
                First = first,
                Second = second
            };
        }

        return null;
    }

    private void ApplyLayoutTree(LayoutNodeState tree, IReadOnlyList<PaneState> states)
    {
        _maximizedPane = null;
        _layoutHost.SuspendLayout();
        _layoutHost.Controls.Clear();
        _panes.Clear();
        _splitters.Clear();

        Control root = BuildLayoutNode(tree, states);
        _layoutHost.Controls.Add(root);
        root.Dock = DockStyle.Fill;
        _layoutHost.ResumeLayout(true);
        ReindexPanes();
        if (_panes.Count > 0) SelectPane(_panes[0]);
        SyncWindows();
    }

    private Control BuildLayoutNode(LayoutNodeState node, IReadOnlyList<PaneState> states)
    {
        if (!node.Kind.Equals("Split", StringComparison.OrdinalIgnoreCase))
        {
            int index = Math.Clamp(node.PaneIndex, 0, Math.Max(0, states.Count - 1));
            PaneState state = states.Count > 0
                ? states[index]
                : new PaneState { Index = _panes.Count, ColorArgb = PaneColors[_panes.Count % PaneColors.Length], Label = $"Pane {_panes.Count + 1}" };
            var pane = CreatePane(state);
            _panes.Add(pane);
            return pane;
        }

        var split = NewSplitter(node.Orientation);
        split.SplitRatio = Math.Clamp(node.SplitRatio, 0.08f, 0.92f);
        split.Panel1.Controls.Add(node.First is not null
            ? BuildLayoutNode(node.First, states)
            : BuildLayoutNode(new LayoutNodeState { PaneIndex = 0 }, states));
        split.Panel2.Controls.Add(node.Second is not null
            ? BuildLayoutNode(node.Second, states)
            : BuildLayoutNode(new LayoutNodeState { PaneIndex = Math.Min(1, Math.Max(0, states.Count - 1)) }, states));
        return split;
    }

    private void SelectPane(DockPane pane, bool activateManagedWindow = false)
    {
        foreach (var p in _panes) { p.Selected = false; p.Invalidate(); }
        _selected = pane;
        pane.Selected = true;
        pane.Invalidate();

        // Programmatic selection is used during layout restore, pane creation and
        // attachment. It must not steal foreground. Only a direct pane click or
        // keyboard pane navigation requests activation.
        if (activateManagedWindow && pane.State.Hwnd != IntPtr.Zero && NativeMethods.IsWindow(pane.State.Hwnd))
        {
            WorkspaceZOrderManager.RequestActivate(
                this, WorkspaceActivationReason.UserSelectedWorkspace, activateFrame: false);
        }
    }

    private void TogglePaneMaximize(DockPane pane)
    {
        if (_maximizedPane == pane)
        {
            _maximizedPane = null;
            foreach (var p in _panes) p.Visible = true;
        }
        else
        {
            _maximizedPane = pane;
            foreach (var p in _panes) p.Visible = p == pane;
            pane.Parent?.Controls.SetChildIndex(pane, 0);
        }
        SyncWindows();
    }

    private static bool IsPaneOccupied(DockPane pane)
    {
        var hwnd = pane.State.Hwnd;
        return hwnd != IntPtr.Zero && NativeMethods.IsWindow(hwnd);
    }

    private void AddWindowToSelected()
    {
        if (_selected is null || IsPaneOccupied(_selected)) return;
        using var dlg = new WindowPickerDialog(Handle, _panes.Select(p => p.State.Hwnd));
        if (ShowModal(dlg) == DialogResult.OK && dlg.SelectedHwnd != IntPtr.Zero)
            AttachWindow(_selected, dlg.SelectedHwnd);
    }

    private bool AttachWindow(DockPane pane, IntPtr hwnd, bool launchedByWinSpliter = false)
    {
        _attachInProgress++;
        try { return AttachWindowCore(pane, hwnd, launchedByWinSpliter); }
        finally
        {
            _attachInProgress--;
            if (ShouldKeepManagedWindowsHidden())
                HideNewOrVisibleManagedWindowsForPendingMinimize(_workspaceMinimizeToken);
        }
    }

    private bool AttachWindowCore(DockPane pane, IntPtr hwnd, bool launchedByWinSpliter = false)
    {
        if (IsPaneOccupied(pane))
        {
            AppLog.Write(LogLevel.Debug,
                $"Attach ignored: reason=PaneOccupied, pane={pane.State.Index}, existing=0x{pane.State.Hwnd.ToInt64():X}");
            return false;
        }

        var requested = hwnd;
        hwnd = NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT);
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            AppLog.Write(LogLevel.Information,
                $"Attach failed: pane={pane.State.Index}, requested=0x{requested.ToInt64():X}, reason=invalid HWND");
            return false;
        }
        if (!IsDockableExternalWindow(hwnd))
        {
            AppLog.Write(LogLevel.Information,
                $"Attach failed: pane={pane.State.Index}, hwnd=0x{hwnd.ToInt64():X}, reason=not dockable external window");
            return false;
        }

        var existing = _panes.FirstOrDefault(p => p.State.Hwnd == hwnd);
        if (existing is not null && existing != pane)
        {
            AppLog.Write(LogLevel.Debug,
                $"Attach ignored: pane={pane.State.Index}, hwnd=0x{hwnd.ToInt64():X}, " +
                $"reason=claimed by pane {existing.State.Index} in same workspace");
            return false;
        }

        if (!TryClaimExternalWindow(hwnd))
        {
            AppLog.Write(LogLevel.Debug,
                $"Attach ignored: pane={pane.State.Index}, hwnd=0x{hwnd.ToInt64():X}, reason=claimed by another workspace");
            return false;
        }

        if (!_dockedRuntime.ContainsKey(hwnd))
        {
            NativeMethods.GetWindowRect(hwnd, out var originalRect);
            var originalExStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
            var originalOwner = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWLP_HWNDPARENT);
            _dockedRuntime[hwnd] = new DockedWindowRuntime
            {
                OriginalRect = originalRect,
                LaunchedByWinSpliter = launchedByWinSpliter,
                OriginalExStyle = originalExStyle,
                OriginalOwner = originalOwner
            };
        }
        else if (launchedByWinSpliter)
        {
            _dockedRuntime[hwnd].LaunchedByWinSpliter = true;
        }

        TryApplyManagedWindowOwnerBinding(hwnd);
        HideManagedWindowFromTaskbar(hwnd);

        pane.State.Hwnd = hwnd;
        pane.State.WindowTitle = NativeMethods.WindowTitle(hwnd);
        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        try
        {
            using var process = Process.GetProcessById((int)pid);
            pane.State.ProcessName = process.ProcessName;
            try { pane.State.ExecutablePath = process.MainModule?.FileName ?? ""; } catch { pane.State.ExecutablePath = ""; }
            if (process.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase))
            {
                var detectedExplorerPath = ExplorerHelper.TryGetFolderPath(hwnd);
                if (!string.IsNullOrWhiteSpace(detectedExplorerPath))
                    pane.State.ExplorerPath = detectedExplorerPath;
            }
            else if (IsPowerShellLikeProcess(process.ProcessName))
                pane.State.PowerShellWorkingDirectory = TryDetectPowerShellWorkingDirectory(hwnd, pane.State.PowerShellWorkingDirectory);
        }
        catch { }

        pane.RefreshCaption();
        SelectPane(pane);
        var keepHidden = ShouldKeepManagedWindowsHidden();
        if (keepHidden)
        {
            var visibleBeforeLateAttach = NativeMethods.IsWindowVisible(hwnd);
            NativeMethods.GetWindowRect(hwnd, out var lateRect);
            var lateState = new ManagedWindowMinimizeState
            {
                Hwnd = hwnd, PaneId = pane.State.Index, WasVisible = visibleBeforeLateAttach,
                WasIconic = NativeMethods.IsIconic(hwnd), WasZoomed = NativeMethods.IsZoomed(hwnd),
                Bounds = RectToRectangle(lateRect), Owner = NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER),
                OwnerBindingApplied = _dockedRuntime.TryGetValue(hwnd, out var lateRt) && lateRt.OwnerBindingApplied,
                MinimizeToken = _workspaceMinimizeToken
            };
            if (visibleBeforeLateAttach)
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);
                lateState.HiddenByWorkspace = !NativeMethods.IsWindowVisible(hwnd);
            }
            _workspaceMinimizeStates[hwnd] = lateState;
            _lateAttachedDuringMinimize++;
            AppLog.Write(LogLevel.Information,
                $"Late attach visibility decision: pane={pane.State.Index}, hwnd=0x{hwnd.ToInt64():X}, " +
                $"workspaceState={_workspaceVisibilityState}, token={_workspaceMinimizeToken}, action=Hide");
        }
        else
        {
            SyncWindows();
            if (!_sessionRestoreInProgress)
                RepairManagedWindowZOrderDifferences();
            AppLog.Write(LogLevel.Information,
                $"Late attach visibility decision: pane={pane.State.Index}, hwnd=0x{hwnd.ToInt64():X}, " +
                $"workspaceState={_workspaceVisibilityState}, token={_workspaceMinimizeToken}, action=Show");
        }

        var survived = NativeMethods.IsWindow(hwnd) && pane.State.Hwnd == hwnd;
        AppLog.Write(LogLevel.Information,
            $"Attach {(survived ? "succeeded" : "failed after assignment")}: pane={pane.State.Index}, " +
            $"hwnd=0x{hwnd.ToInt64():X}, finalPaneHwnd=0x{pane.State.Hwnd.ToInt64():X}, " +
            $"launchedByWinSpliter={launchedByWinSpliter}, " +
            $"owner=0x{NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWLP_HWNDPARENT).ToInt64():X}, " +
            $"ownerBindingApplied={(_dockedRuntime.TryGetValue(hwnd, out var attachedRuntime) && attachedRuntime.OwnerBindingApplied)}");
        if (!survived)
            ReleaseExternalWindowClaim(hwnd);
        else if (!ShouldKeepManagedWindowsHidden())
            ScheduleManagedPaneRegionUpdate("Attach");
        return survived;
    }


    private void TryApplyManagedWindowOwnerBinding(IntPtr hwnd)
    {
        if (!SettingsStore.Current.EnableOwnerBinding ||
            !_dockedRuntime.TryGetValue(hwnd, out var runtime) ||
            runtime.OwnerBindingApplied ||
            runtime.OriginalOwner != IntPtr.Zero ||
            !NativeMethods.IsWindow(hwnd) ||
            NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT) != hwnd)
            return;

        var style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_STYLE).ToInt64();
        if ((style & NativeMethods.WS_CHILD) != 0)
            return;

        System.Runtime.InteropServices.Marshal.SetLastPInvokeError(0);
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWLP_HWNDPARENT, Handle);
        var error = System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
        var actualOwner = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWLP_HWNDPARENT);
        runtime.OwnerBindingApplied = actualOwner == Handle;

        AppLog.Write(LogLevel.Information,
            $"Managed owner binding: workspace={WorkspaceId}, hwnd=0x{hwnd.ToInt64():X}, " +
            $"originalOwner=0x{runtime.OriginalOwner.ToInt64():X}, requestedOwner=0x{Handle.ToInt64():X}, " +
            $"actualOwner=0x{actualOwner.ToInt64():X}, applied={runtime.OwnerBindingApplied}, error={error}");
    }

    private static void RestoreManagedWindowOwner(IntPtr hwnd, DockedWindowRuntime runtime)
    {
        if (!runtime.OwnerBindingApplied || !NativeMethods.IsWindow(hwnd))
            return;

        System.Runtime.InteropServices.Marshal.SetLastPInvokeError(0);
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWLP_HWNDPARENT, runtime.OriginalOwner);
        var error = System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
        var actualOwner = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWLP_HWNDPARENT);
        AppLog.Write(LogLevel.Information,
            $"Managed owner restore: hwnd=0x{hwnd.ToInt64():X}, requestedOwner=0x{runtime.OriginalOwner.ToInt64():X}, " +
            $"actualOwner=0x{actualOwner.ToInt64():X}, restored={actualOwner == runtime.OriginalOwner}, error={error}");
        runtime.OwnerBindingApplied = actualOwner != runtime.OriginalOwner;
    }

    private void HideManagedWindowFromTaskbar(IntPtr hwnd)
    {
        if (!_dockedRuntime.TryGetValue(hwnd, out var runtime) || runtime.TaskbarStyleChanged || !NativeMethods.IsWindow(hwnd))
            return;

        var current = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        var next = (current & ~NativeMethods.WS_EX_APPWINDOW) | NativeMethods.WS_EX_TOOLWINDOW;
        if (next == current)
            return;

        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(next));
        NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE |
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE |
            NativeMethods.SWP_FRAMECHANGED);
        runtime.TaskbarStyleChanged = true;
    }

    private static void RestoreManagedWindowTaskbarStyle(IntPtr hwnd, DockedWindowRuntime runtime)
    {
        if (!runtime.TaskbarStyleChanged || !NativeMethods.IsWindow(hwnd))
            return;

        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, runtime.OriginalExStyle);
        NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE |
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE |
            NativeMethods.SWP_FRAMECHANGED | NativeMethods.SWP_SHOWWINDOW);
    }

    private static bool IsPowerShellLikeProcess(string processName)
    {
        return processName.Equals("powershell", StringComparison.OrdinalIgnoreCase) ||
               processName.Equals("pwsh", StringComparison.OrdinalIgnoreCase) ||
               processName.Equals("WindowsTerminal", StringComparison.OrdinalIgnoreCase) ||
               processName.Equals("wt", StringComparison.OrdinalIgnoreCase);
    }

    private static string TryDetectPowerShellWorkingDirectory(IntPtr hwnd, string fallback)
    {
        var detected = PowerShellWorkingDirectoryHelper.TryGetForWindow(hwnd, fallback, out var reason);
        AppLog.Write(string.IsNullOrWhiteSpace(detected) ? LogLevel.Warning : LogLevel.Information,
            $"PowerShell working directory detection: hwnd=0x{hwnd.ToInt64():X}, " +
            $"directory={detected}, reason={reason}, fallback={fallback}");
        return detected;
    }

    private static void PositionDialogOverPane(Form dialog, DockPane pane)
    {
        var paneRect = pane.DockRectangleScreen;
        var screen = Screen.FromRectangle(paneRect).WorkingArea;
        var x = paneRect.Left + (paneRect.Width - dialog.Width) / 2;
        var y = paneRect.Top + (paneRect.Height - dialog.Height) / 2;
        x = Math.Clamp(x, screen.Left, Math.Max(screen.Left, screen.Right - dialog.Width));
        y = Math.Clamp(y, screen.Top, Math.Max(screen.Top, screen.Bottom - dialog.Height));
        dialog.Location = new Point(x, y);
    }

    private void ReleaseDockedWindow(IntPtr hwnd, bool leaveAtCurrentPosition)
    {
        if (hwnd == IntPtr.Zero) return;
        ReleaseExternalWindowClaim(hwnd);

        if (_dockedRuntime.Remove(hwnd, out var runtime) && NativeMethods.IsWindow(hwnd))
        {
            RestoreManagedWindowOwner(hwnd, runtime);
            RestoreManagedWindowTaskbarStyle(hwnd, runtime);
            if (!leaveAtCurrentPosition)
            {
                var rect = runtime.OriginalRect;
                NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOP,
                    rect.Left, rect.Top, Math.Max(100, rect.Right - rect.Left), Math.Max(80, rect.Bottom - rect.Top),
                    NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
            }
        }

        foreach (var pane in _panes.Where(p => p.State.Hwnd == hwnd))
        {
            pane.State.Hwnd = IntPtr.Zero;
            pane.RefreshCaption();
            if (_paneBackings.TryGetValue(pane.State.Index, out var backing) && !backing.IsDisposed)
                backing.Hide();
        }
        ScheduleManagedPaneRegionUpdate("Detach");
    }

    private void ReleaseAllDockedWindows()
    {
        foreach (var hwnd in _dockedRuntime.Keys.ToArray())
            ReleaseDockedWindow(hwnd, leaveAtCurrentPosition: true);
    }

    private void DetachSelected()
    {
        if (_selected is null) return;
        var hwnd = _selected.State.Hwnd;
        if (hwnd != IntPtr.Zero)
            ReleaseDockedWindow(hwnd, leaveAtCurrentPosition: true);
        else
            _selected.RefreshCaption();
    }

    private void ChangeSelectedColor()
    {
        if (_selected is null) return;
        using var dlg = new ColorDialog { Color = Color.FromArgb(_selected.State.ColorArgb), FullOpen = true };
        if (ShowModal(dlg) == DialogResult.OK)
        {
            _selected.State.ColorArgb = dlg.Color.ToArgb();
            _selected.Invalidate();
        }
    }

    private IReadOnlyList<ManagedWindowSyncResult> SyncWindows(bool forceBoundsValidation = false)
    {
        if (InvokeRequired)
        {
            AppLog.Write(LogLevel.Warning,
                $"SyncWindows marshaled to UI thread: callerThread={Environment.CurrentManagedThreadId}");
            return (IReadOnlyList<ManagedWindowSyncResult>)Invoke(
                new Func<IReadOnlyList<ManagedWindowSyncResult>>(() => SyncWindows(forceBoundsValidation)));
        }

        var results = new List<ManagedWindowSyncResult>();
        if (!CanShowOrArrangeManagedWindows || _sessionRestoreInProgress || _internalMove || _modalDepth > 0 ||
            WindowState == FormWindowState.Minimized || !Visible || !IsHandleCreated)
            return results;

        EnsureWorkspaceHostBounds();
        _internalMove = true;
        var regionChanged = false;
        try
        {
            foreach (var pane in _panes)
            {
                var hwnd = pane.State.Hwnd;
                if (hwnd != IntPtr.Zero && !NativeMethods.IsWindow(hwnd))
                {
                    ReleaseExternalWindowClaim(hwnd);
                    _dockedRuntime.Remove(hwnd);
                    pane.State.Hwnd = IntPtr.Zero;
                    pane.State.WindowTitle = string.Empty;
                    pane.RefreshCaption();
                    if (_paneBackings.TryGetValue(pane.State.Index, out var invalidBacking) && !invalidBacking.IsDisposed)
                        invalidBacking.Hide();
                    regionChanged = true;
                    continue;
                }
                if (hwnd == IntPtr.Zero || !pane.Visible)
                    continue;

                if (NativeMethods.IsIconic(hwnd) || NativeMethods.IsZoomed(hwnd))
                    NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);

                var targetBounds = GetManagedContentRectangleScreen(pane);
                var backing = EnsurePaneBackingWindow(pane);
                backing.Bounds = targetBounds;
                if (!backing.Visible) backing.Show();
                NativeMethods.SetWindowPos(backing.Handle, Handle,
                    targetBounds.Left, targetBounds.Top, targetBounds.Width, targetBounds.Height,
                    NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
                NativeMethods.GetWindowRect(hwnd, out var beforeRect);
                var actualBefore = RectToRectangle(beforeRect);
                var visibleBefore = NativeMethods.IsWindowVisible(hwnd);
                var iconicBefore = NativeMethods.IsIconic(hwnd);
                _dockedRuntime.TryGetValue(hwnd, out var runtime);

                var cacheMatches = runtime?.LastAppliedBounds == targetBounds;
                var actualMatches = RectanglesNearlyEqual(actualBefore, targetBounds, 2);
                var apiCalled = forceBoundsValidation || !cacheMatches || !actualMatches || !visibleBefore || iconicBefore;
                var apiResult = true;
                var error = 0;
                if (apiCalled)
                {
                    apiResult = NativeMethods.SetWindowPos(hwnd, IntPtr.Zero,
                        targetBounds.Left, targetBounds.Top,
                        targetBounds.Width, targetBounds.Height,
                        NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_SHOWWINDOW);
                    if (!apiResult)
                        error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                    if (apiResult && runtime is not null)
                        runtime.LastAppliedBounds = targetBounds;
                }

                NativeMethods.SetWindowPos(backing.Handle, Handle,
                    targetBounds.Left, targetBounds.Top, targetBounds.Width, targetBounds.Height,
                    NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);

                NativeMethods.GetWindowRect(hwnd, out var afterRect);
                var actualAfter = RectToRectangle(afterRect);
                results.Add(new ManagedWindowSyncResult
                {
                    PaneIndex = pane.State.Index,
                    Hwnd = hwnd,
                    TargetBounds = targetBounds,
                    ActualBefore = actualBefore,
                    ActualAfter = actualAfter,
                    ApiCalled = apiCalled,
                    ApiResult = apiResult,
                    LastError = error,
                    Visible = NativeMethods.IsWindowVisible(hwnd),
                    Iconic = NativeMethods.IsIconic(hwnd),
                    BehindFrame = IsWindowBehindFrame(hwnd)
                });
                pane.RefreshCaption();
            }
        }
        finally
        {
            _internalMove = false;
        }

        if (regionChanged)
            ScheduleManagedPaneRegionUpdate("ManagedWindowLost");
        else if (results.Count > 0)
            ScheduleManagedPaneRegionUpdate("SyncWindowsCompleted");
        return results;
    }

    private static bool RectanglesNearlyEqual(Rectangle a, Rectangle b, int tolerance) =>
        Math.Abs(a.Left - b.Left) <= tolerance &&
        Math.Abs(a.Top - b.Top) <= tolerance &&
        Math.Abs(a.Width - b.Width) <= tolerance &&
        Math.Abs(a.Height - b.Height) <= tolerance;

    private Rectangle GetManagedContentRectangleScreen(DockPane pane)
    {
        var r = pane.DockRectangleScreen;
        return new Rectangle(r.Left, r.Top, Math.Max(100, r.Width), Math.Max(80, r.Height));
    }

    private void ScheduleManagedPaneRegionUpdate(string reason)
    {
        if (IsDisposed || Disposing || !IsHandleCreated || _managedRegionUpdatePending || !CanShowOrArrangeManagedWindows)
            return;
        _managedRegionUpdatePending = true;
        try
        {
            BeginInvoke((Action)(() =>
            {
                _managedRegionUpdatePending = false;
                if (!IsDisposed && !Disposing && IsHandleCreated && CanShowOrArrangeManagedWindows)
                    UpdateManagedPaneWindowRegion(reason);
            }));
        }
        catch (InvalidOperationException)
        {
            _managedRegionUpdatePending = false;
        }
    }

    private void UpdateManagedPaneWindowRegion(string reason)
    {
        if (InvokeRequired)
        {
            AppLog.Write(LogLevel.Warning,
                $"Managed pane region marshaled to UI thread: reason={reason}, callerThread={Environment.CurrentManagedThreadId}");
            try { BeginInvoke((Action)(() => UpdateManagedPaneWindowRegion(reason))); }
            catch (InvalidOperationException) { }
            return;
        }

        if (IsDisposed || Disposing || !IsHandleCreated || !CanShowOrArrangeManagedWindows)
            return;

        if (_sessionRestoreInProgress)
        {
            AppLog.Write(LogLevel.Debug,
                $"Managed pane region deferred during session restore: reason={reason}, frame=0x{Handle.ToInt64():X}");
            return;
        }

        // Form.Region is a top-level window region, so screen rectangles are converted
        // from the physical window origin (Bounds.Location). Log the client origin as a
        // separate diagnostic and never mix it into the Region conversion.
        var windowBounds = Bounds;
        var clientOrigin = PointToScreen(Point.Empty);
        var regionBounds = new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height));
        var fullRegion = new Region(regionBounds);
        var excluded = new List<string>();
        var splitterScreens = GetSplitterRectanglesScreen();
        var activeBackingPanes = new HashSet<int>();
        var count = 0;
        var guard = Math.Max(1, DeviceDpi / 96);

        foreach (var pane in _panes.Where(p => p.Visible))
        {
            var hwnd = pane.State.Hwnd;
            if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
                continue;

            if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd) ||
                !_dockedRuntime.TryGetValue(hwnd, out var runtime))
                continue;

            var targetRect = GetManagedContentRectangleScreen(pane);
            if (!NativeMethods.GetWindowRect(hwnd, out var actualRectNative))
                continue;
            var actualRect = RectToRectangle(actualRectNative);
            var visibleIntersection = Rectangle.Intersect(targetRect, actualRect);
            if (visibleIntersection.Width <= guard * 2 || visibleIntersection.Height <= guard * 2)
                continue;
            if (runtime.OwnerBindingApplied &&
                NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWLP_HWNDPARENT) != Handle)
                continue;

            // Leave a DPI-scaled black guard band inside every managed edge. The backing
            // HWND fills the hole below the managed app, while this band protects rounding
            // differences and DWM/non-client edge variations.
            visibleIntersection.Inflate(-guard, -guard);
            if (visibleIntersection.Width <= 0 || visibleIntersection.Height <= 0)
                continue;

            var regionRect = new Rectangle(
                visibleIntersection.Left - windowBounds.Left,
                visibleIntersection.Top - windowBounds.Top,
                visibleIntersection.Width,
                visibleIntersection.Height);
            regionRect.Intersect(regionBounds);
            if (regionRect.Width <= 0 || regionRect.Height <= 0)
                continue;

            using var paneHole = new Region(regionRect);
            var splitterOverlap = false;
            foreach (var splitterScreen in splitterScreens)
            {
                var overlapScreen = Rectangle.Intersect(visibleIntersection, splitterScreen);
                if (overlapScreen.Width <= 0 || overlapScreen.Height <= 0) continue;
                splitterOverlap = true;
                var overlapRegion = new Rectangle(
                    overlapScreen.Left - windowBounds.Left,
                    overlapScreen.Top - windowBounds.Top,
                    overlapScreen.Width,
                    overlapScreen.Height);
                paneHole.Exclude(overlapRegion);
            }
            fullRegion.Exclude(paneHole);

            var backing = EnsurePaneBackingWindow(pane);
            activeBackingPanes.Add(pane.State.Index);
            backing.Bounds = targetRect;
            if (!backing.Visible) backing.Show();
            NativeMethods.SetWindowPos(backing.Handle, Handle,
                targetRect.Left, targetRect.Top, targetRect.Width, targetRect.Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);

            var center = new NativeMethods.POINT
            {
                X = visibleIntersection.Left + visibleIntersection.Width / 2,
                Y = visibleIntersection.Top + visibleIntersection.Height / 2
            };
            var centerHit = NativeMethods.WindowFromPoint(center);
            var managedAboveBacking = IsWindowAbove(hwnd, backing.Handle);
            var frameAboveBacking = IsWindowAbove(Handle, backing.Handle);
            var managedBehindFrame = IsWindowBehindFrame(hwnd);

            count++;
            excluded.Add($"pane={pane.State.Index}:target={targetRect}:actual={actualRect}:intersection={visibleIntersection}:" +
                         $"region={regionRect}:guard={guard}:splitterOverlap={splitterOverlap}:hwnd=0x{hwnd.ToInt64():X}:" +
                         $"backing=0x{backing.Handle.ToInt64():X}:centerHit=0x{centerHit.ToInt64():X}:" +
                         $"managedAboveBacking={managedAboveBacking}:frameAboveBacking={frameAboveBacking}:managedBehindFrame={managedBehindFrame}");

            AppLog.Write(LogLevel.Information,
                $"Pane visual verify: pane={pane.State.Index}, managedHwnd=0x{hwnd.ToInt64():X}, targetRect={targetRect}, " +
                $"actualRect={actualRect}, visibleIntersection={visibleIntersection}, regionHoleRect={regionRect}, " +
                $"guardPixels={guard}, splitterOverlap={splitterOverlap}, windowFromPointAtCenter=0x{centerHit.ToInt64():X}, " +
                $"managedAboveBacking={managedAboveBacking}, frameAboveBacking={frameAboveBacking}, " +
                $"managedBehindFrame={managedBehindFrame}, dpi={DeviceDpi}");
        }

        foreach (var pair in _paneBackings)
            if (!activeBackingPanes.Contains(pair.Key) && !pair.Value.IsDisposed)
                pair.Value.Hide();

        var signature = $"{Width}x{Height}@{DeviceDpi}|{string.Join("|", excluded)}";
        if (signature == _lastManagedRegionSignature)
        {
            fullRegion.Dispose();
            return;
        }

        // Atomically replace a completely built Region; never clear Region first.
        var previous = Region;
        Region = fullRegion;
        previous?.Dispose();
        _lastManagedRegionSignature = signature;

        LogCursorAndRegionDiagnostics(reason, windowBounds, clientOrigin, splitterScreens);
        AppLog.Write(LogLevel.Information,
            $"Managed pane region: workspace={WorkspaceId}, reason={reason}, bounds={windowBounds}, " +
            $"clientBounds={ClientRectangle}, clientOriginScreen={clientOrigin}, dpi={DeviceDpi}, " +
            $"excludedPaneCount={count}, regionApplied=True, panes=[{string.Join("; ", excluded)}]");
    }

    private Rectangle[] GetSplitterRectanglesScreen() =>
        _splitters.Where(split => split.Visible && split.IsHandleCreated)
            .Select(split => split.RectangleToScreen(split.SplitterRectangle))
            .ToArray();

    private void LogCursorAndRegionDiagnostics(
        string reason,
        Rectangle windowBounds,
        Point clientOrigin,
        IReadOnlyList<Rectangle> splitterScreens)
    {
        if (!NativeMethods.GetCursorPos(out var cursorPoint)) return;
        var hit = NativeMethods.WindowFromPoint(cursorPoint);
        var root = hit == IntPtr.Zero ? IntPtr.Zero : NativeMethods.GetAncestor(hit, NativeMethods.GA_ROOT);
        var cursorInfo = new NativeMethods.CURSORINFO
        {
            cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.CURSORINFO>()
        };
        var cursorInfoOk = NativeMethods.GetCursorInfo(ref cursorInfo);
        AppLog.Write(LogLevel.Information,
            $"Pane cursor diagnostic: reason={reason}, cursor=({cursorPoint.X},{cursorPoint.Y}), " +
            $"windowFromPoint=0x{hit.ToInt64():X}, root=0x{root.ToInt64():X}, " +
            $"foreground=0x{NativeMethods.GetForegroundWindow().ToInt64():X}, cursorInfoOk={cursorInfoOk}, " +
            $"flags={cursorInfo.flags}, showing={(cursorInfo.flags & NativeMethods.CURSOR_SHOWING) != 0}, " +
            $"hCursor=0x{cursorInfo.hCursor.ToInt64():X}, cursorInfoPoint=({cursorInfo.ptScreenPos.X},{cursorInfo.ptScreenPos.Y}), " +
            $"formBounds={windowBounds}, clientRectangle={ClientRectangle}, clientOriginScreen={clientOrigin}, " +
            $"splitters=[{string.Join(";", splitterScreens)}], dpi={DeviceDpi}");
    }

    private bool TryClaimExternalWindow(IntPtr hwnd)
    {
        lock (GlobalZOrderGate)
        {
            if (GlobalWindowOwners.TryGetValue(hwnd, out var reference) &&
                reference.TryGetTarget(out var owner) && !owner.IsDisposed &&
                !ReferenceEquals(owner, this))
                return false;

            GlobalWindowOwners[hwnd] = new WeakReference<MainForm>(this);
            return true;
        }
    }

    private void ReleaseExternalWindowClaim(IntPtr hwnd)
    {
        lock (GlobalZOrderGate)
        {
            if (!GlobalWindowOwners.TryGetValue(hwnd, out var reference)) return;
            if (!reference.TryGetTarget(out var owner) || owner.IsDisposed || ReferenceEquals(owner, this))
                GlobalWindowOwners.Remove(hwnd);
        }
    }

    private static bool IsClaimedByAnyWorkspace(IntPtr hwnd)
    {
        lock (GlobalZOrderGate)
        {
            if (!GlobalWindowOwners.TryGetValue(hwnd, out var reference)) return false;
            if (reference.TryGetTarget(out var owner) && !owner.IsDisposed) return true;
            GlobalWindowOwners.Remove(hwnd);
            return false;
        }
    }

    private void ClaimGlobalZOrderOwnership()
    {
        WorkspaceZOrderManager.RequestActivate(
            this, WorkspaceActivationReason.ManagedWindowForeground, activateFrame: false);
        _activationGeneration = WorkspaceZOrderManager.CurrentGeneration(this);
    }

    private long ClaimAsActiveWorkspaceFromUserSelection()
    {
        WorkspaceZOrderManager.RequestActivate(
            this, WorkspaceActivationReason.UserSelectedWorkspace, activateFrame: false);
        _activationGeneration = WorkspaceZOrderManager.CurrentGeneration(this);
        return _activationGeneration;
    }

    private bool IsCurrentActivationGeneration(long generation) =>
        generation != 0 && WorkspaceZOrderManager.IsActive(this) &&
        WorkspaceZOrderManager.CurrentGeneration(this) == generation;

    private bool IsGlobalZOrderOwner() => WorkspaceZOrderManager.IsActive(this);

    private bool TryClaimForCurrentForeground(bool force)
    {
        var foregroundOwned = IsWorkspaceForeground();
        var ownedModalUi = force && IsOwnedModalOrPopupForeground();
        if (!foregroundOwned && !ownedModalUi)
            return false;
        WorkspaceZOrderManager.RequestActivate(
            this, foregroundOwned ? WorkspaceActivationReason.ManagedWindowForeground : WorkspaceActivationReason.VerificationOnly,
            activateFrame: false);
        _activationGeneration = WorkspaceZOrderManager.CurrentGeneration(this);
        return true;
    }

    private bool IsOwnedModalOrPopupForeground()
    {
        if (_modalDepth <= 0 && _contextMenuDepth <= 0)
            return false;

        var foreground = NativeMethods.GetAncestor(NativeMethods.GetForegroundWindow(), NativeMethods.GA_ROOT);
        if (foreground == IntPtr.Zero) return false;
        if (_activeContextMenuHandle != IntPtr.Zero && foreground == _activeContextMenuHandle)
            return true;

        var owner = NativeMethods.GetWindow(foreground, NativeMethods.GW_OWNER);
        return owner == Handle;
    }

    private void UpdateForegroundWorkspaceState(IntPtr eventWindow)
    {
        if (_sessionRestoreInProgress) return;
        if (!Visible || WindowState == FormWindowState.Minimized || !IsHandleCreated)
        {
            _foregroundLeaveTimer.Stop();
            _pendingOutsideForegroundRoot = IntPtr.Zero;
            _lastForegroundRoot = IntPtr.Zero;
            return;
        }

        var foregroundRoot = eventWindow == IntPtr.Zero
            ? IntPtr.Zero
            : NativeMethods.GetAncestor(eventWindow, NativeMethods.GA_ROOT);
        if (foregroundRoot == IntPtr.Zero)
            foregroundRoot = eventWindow;

        if (IsWorkspaceMemberWindow(foregroundRoot))
        {
            _foregroundLeaveTimer.Stop();
            _pendingOutsideForegroundRoot = IntPtr.Zero;
            WorkspaceZOrderManager.RequestActivate(
                this, WorkspaceActivationReason.ManagedWindowForeground, activateFrame: false);
            _activationGeneration = WorkspaceZOrderManager.CurrentGeneration(this);
            _lastForegroundRoot = foregroundRoot;
            return;
        }

        // Do not immediately mark the workspace as left. Explorer file operations
        // create short-lived shell-owned dialogs/progress windows between panes.
        // A genuine switch to another application is confirmed after 220 ms.
        _pendingOutsideForegroundRoot = foregroundRoot;
        _foregroundLeaveTimer.Stop();
        _foregroundLeaveTimer.Start();
    }

    private bool IsWorkspaceMemberWindow(IntPtr root)
    {
        if (root == IntPtr.Zero) return false;
        if (root == Handle) return true;
        return _panes.Any(p => p.State.Hwnd != IntPtr.Zero &&
                               NativeMethods.GetAncestor(p.State.Hwnd, NativeMethods.GA_ROOT) == root);
    }

    private bool IsWorkspaceForeground()
    {
        var foreground = NativeMethods.GetAncestor(NativeMethods.GetForegroundWindow(), NativeMethods.GA_ROOT);
        return IsWorkspaceMemberWindow(foreground);
    }

    private void FinalizeInteractiveFrameMoveOrResize()
    {
        if (_sessionRestoreInProgress || IsDisposed || Disposing || _closingForApplicationExit ||
            !IsHandleCreated || !Visible || WindowState == FormWindowState.Minimized || _modalDepth > 0)
            return;

        var moveToken = _interactiveMoveToken;
        CaptureNormalBounds();
        EnsureWorkspaceHostBounds();
        PerformLayout();
        _layoutHost.PerformLayout();
        UpdateManagedPaneWindowRegion("InteractiveMoveExitLayout");
        var syncResults = SyncWindows(forceBoundsValidation: true);

        var endScreen = Screen.FromControl(this).DeviceName;
        var reason = string.Equals(_interactiveMoveStartMonitor, endScreen, StringComparison.OrdinalIgnoreCase)
            ? WorkspaceActivationReason.InteractiveMoveCompleted
            : WorkspaceActivationReason.CrossMonitorMoveCompleted;

        var before = CountWorkspaceInternalBehindFailures();
        var visibleFailures = 0;
        foreach (var result in syncResults)
        {
            if (!result.Visible || result.Iconic)
                visibleFailures++;
            AppLog.Write(LogLevel.Information,
                $"Managed bounds sync: workspace={WorkspaceId}, moveToken={moveToken}, pane={result.PaneIndex}, " +
                $"hwnd=0x{result.Hwnd.ToInt64():X}, target={result.TargetBounds}, actualBefore={result.ActualBefore}, " +
                $"actualAfter={result.ActualAfter}, apiCalled={result.ApiCalled}, apiResult={result.ApiResult}, " +
                $"error={result.LastError}, visible={result.Visible}, iconic={result.Iconic}, behindFrame={result.BehindFrame}");
        }

        var repairExecuted = false;
        if (WorkspaceZOrderManager.IsActive(this) && before > 0)
        {
            repairExecuted = WorkspaceZOrderManager.CompleteInteractiveMove(this, moveToken, reason);
        }

        var after = CountWorkspaceInternalBehindFailures();
        AppLog.Write(LogLevel.Information,
            $"Interactive move complete: workspace={WorkspaceId}, moveToken={moveToken}, " +
            $"requestGeneration={_activationGeneration}, currentGeneration={WorkspaceZOrderManager.CurrentGeneration(this)}, " +
            $"pendingReason={reason}, internalBehindBefore={before}, repairExecuted={repairExecuted}, " +
            $"internalBehindAfter={after}, visibleFailures={visibleFailures}, success={after == 0 && visibleFailures == 0}");
        Invalidate();
    }

    private WorkspaceZOrderState InspectWorkspaceZOrder()
    {
        var entries = GetManagedEntriesInPaneOrder();
        var managed = entries.Select(x => x.Hwnd).ToArray();
        var snapshot = CaptureZOrderSnapshot(managed);
        var ranks = managed.ToDictionary(hwnd => hwnd, hwnd => GetRank(snapshot, hwnd));
        var frameRank = GetRank(snapshot, Handle);
        var expected = managed.Append(Handle).ToArray();
        var expectedSet = expected.ToHashSet();
        var presentRanks = expected.Select(hwnd => GetRank(snapshot, hwnd)).Where(rank => rank >= 0).ToArray();
        var interlopers = Array.Empty<IntPtr>();
        if (presentRanks.Length == expected.Length && presentRanks.Length > 0)
        {
            var first = presentRanks.Min();
            var last = presentRanks.Max();
            interlopers = snapshot.Skip(first).Take(last - first + 1)
                .Where(hwnd => !expectedSet.Contains(hwnd)).ToArray();
        }

        var relevantInterlopers = interlopers
            .Where(IsRelevantTopLevelWindowForVisualZ)
            .Take(64)
            .ToArray();
        var ordered = expected.Select(hwnd => GetRank(snapshot, hwnd)).ToArray();
        var contiguous = ordered.All(rank => rank >= 0) && interlopers.Length == 0 &&
                         ordered.Zip(ordered.Skip(1), (left, right) => right == left + 1).All(x => x);

        var invalidManaged = 0;
        var boundsFailures = 0;
        var behindFailures = 0;
        foreach (var entry in entries)
        {
            var hwnd = entry.Hwnd;
            if (!NativeMethods.IsWindow(hwnd) || !NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
            {
                invalidManaged++;
                continue;
            }

            if (!NativeMethods.GetWindowRect(hwnd, out var rect) ||
                !RectToRectangle(rect).IntersectsWith(entry.Pane.DockRectangleScreen))
                boundsFailures++;
            if (IsWindowBehindFrame(hwnd))
                behindFailures++;
        }

        return new WorkspaceZOrderState
        {
            FrameBehindAllManaged = behindFailures == 0,
            ManagedWindowsContiguous = contiguous,
            Interlopers = interlopers,
            RelevantInterlopers = relevantInterlopers,
            FrameRank = frameRank,
            ManagedRanks = ranks,
            InvalidManagedCount = invalidManaged,
            BoundsFailures = boundsFailures,
            BehindFailures = behindFailures
        };
    }

    private bool IsRelevantTopLevelWindowForVisualZ(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || hwnd == Handle || !NativeMethods.IsWindow(hwnd) || !NativeMethods.IsWindowVisible(hwnd))
            return false;
        if (NativeMethods.IsWindowCloaked(hwnd))
            return false;
        var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0)
            return false;
        if (!NativeMethods.GetWindowRect(hwnd, out var rect))
            return false;
        var bounds = RectToRectangle(rect);
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return false;
        var owner = NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER);
        if (owner != IntPtr.Zero && owner != hwnd)
            return false;
        var workspaceArea = Bounds;
        workspaceArea.Inflate(64, 64);
        return bounds.IntersectsWith(workspaceArea);
    }

    private bool ActivateWorkspaceVisualGroup(WorkspaceZOrderReason reason, bool activateFrame)
    {
        if (!CanShowOrArrangeManagedWindows) return false;
        var mapped = reason switch
        {
            WorkspaceZOrderReason.UserSelectedWorkspace => WorkspaceActivationReason.UserSelectedWorkspace,
            WorkspaceZOrderReason.SessionRestoreCompleted => WorkspaceActivationReason.SessionRestoreCompleted,
            WorkspaceZOrderReason.ForegroundReturned => WorkspaceActivationReason.ManagedWindowForeground,
            WorkspaceZOrderReason.InteractiveMoveCompleted => WorkspaceActivationReason.InteractiveMoveCompleted,
            WorkspaceZOrderReason.CrossMonitorMoveCompleted => WorkspaceActivationReason.CrossMonitorMoveCompleted,
            _ => WorkspaceActivationReason.VerificationOnly
        };
        WorkspaceZOrderManager.RequestActivate(this, mapped, activateFrame);
        _activationGeneration = WorkspaceZOrderManager.CurrentGeneration(this);
        return true;
    }

    private static string FormatInterloperSample(WorkspaceZOrderState state) =>
        string.Join(",", state.Interlopers.Take(8).Select(x => $"0x{x.ToInt64():X}"));

    private string FormatManagedRanks(WorkspaceZOrderState state) => string.Join(",",
        GetManagedEntriesInPaneOrder().Select(entry =>
            $"pane={entry.Pane.State.Index}:0x{entry.Hwnd.ToInt64():X}:{state.ManagedRanks.GetValueOrDefault(entry.Hwnd, -1)}"));

    private int DemoteFrameBelowManagedWindows(ZRepairReason reason, bool logInformation)
    {
        var modalRepairAllowed = reason is ZRepairReason.ModalDialogOpened or
            ZRepairReason.ModalDialogOwnerActivated or ZRepairReason.ModalDialogClosed;
        var paneMenuRepairAllowed = reason is ZRepairReason.PaneContextMenuOpening or
            ZRepairReason.PaneContextMenuOpened or ZRepairReason.PaneContextMenuClosed;
        if (!CanShowOrArrangeManagedWindows || _sessionRestoreInProgress || IsDisposed || Disposing || !IsHandleCreated ||
            !Visible || WindowState == FormWindowState.Minimized ||
            (_modalDepth > 0 && !modalRepairAllowed) ||
            (_contextMenuDepth > 0 && !paneMenuRepairAllowed))
            return 0;

        if (reason is ZRepairReason.ModalDialogOpened or ZRepairReason.ModalDialogOwnerActivated)
        {
            if (_modalDepth <= 0 || _activeModalDialogHandle == IntPtr.Zero ||
                !NativeMethods.IsWindow(_activeModalDialogHandle) ||
                !NativeMethods.IsWindowVisible(_activeModalDialogHandle))
                return 0;
        }

        var entries = GetManagedEntriesInPaneOrder();
        var managed = entries.Select(x => x.Hwnd).ToArray();
        if (managed.Length == 0)
            return 0;

        const uint flags = NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE |
                           NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW;

        lock (GlobalZOrderGate)
        {
            var before = CaptureZOrderSnapshot(managed);
            var lowestManaged = FindLowestManagedWindow(before, managed);
            var frameRankBefore = GetRank(before, Handle);
            var result = lowestManaged != IntPtr.Zero && NativeMethods.SetWindowPos(
                Handle, lowestManaged, 0, 0, 0, 0, flags);
            var error = result ? 0 : System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            var after = CaptureZOrderSnapshot(managed);
            var failures = entries.Count(x => IsWindowBehindFrame(x.Hwnd));

            AppLog.Write(logInformation ? LogLevel.Information : LogLevel.Debug,
                $"{reason} frame demotion: frame=0x{Handle.ToInt64():X}, " +
                $"lowestManaged=0x{lowestManaged.ToInt64():X}, frameRankBefore={frameRankBefore}, " +
                $"frameRankAfter={GetRank(after, Handle)}, SetWindowPosResult={result}, error={error}");
            LogManagedRanks($"{reason} frame demotion after", after, entries);
            var verificationLabel = reason is ZRepairReason.InteractiveFrameMoveCompleted or
                ZRepairReason.InteractiveFrameMoveVerification
                ? "Interactive move final verify"
                : $"{reason} final verify";
            AppLog.Write(logInformation ? LogLevel.Information : LogLevel.Debug,
                $"{verificationLabel}: frame=0x{Handle.ToInt64():X}, failures={failures}, " +
                $"behind=[{string.Join(", ", entries.Select(x => $"pane={x.Pane.State.Index}:{IsWindowBehindFrame(x.Hwnd)}"))}]");
            return failures;
        }
    }

    private void ScheduleActivatedZOrderRepair()
    {
        if (_activatedRepairPending || IsDisposed || Disposing || !IsHandleCreated)
            return;
        _activatedRepairPending = true;
        BeginInvoke((Action)(() =>
        {
            _activatedRepairPending = false;
            if (IsDisposed || Disposing || !IsHandleCreated || !Visible ||
                WindowState == FormWindowState.Minimized || _sessionRestoreInProgress)
                return;
            WorkspaceZOrderManager.RequestActivate(
                this, WorkspaceActivationReason.MainFrameActivated, activateFrame: false);
        }));
    }

    private void ScheduleModalFrameDemotion(ZRepairReason reason)
    {
        if (_modalFrameDemotionPending || IsDisposed || Disposing || !IsHandleCreated)
            return;

        _modalFrameDemotionPending = true;
        BeginInvoke((Action)(() =>
        {
            _modalFrameDemotionPending = false;
            if (_modalDepth <= 0 || IsDisposed || Disposing || !IsHandleCreated ||
                _activeModalDialogHandle == IntPtr.Zero ||
                !NativeMethods.IsWindow(_activeModalDialogHandle) ||
                !NativeMethods.IsWindowVisible(_activeModalDialogHandle))
                return;

            var before = DescribeZOrderAroundFrame(GetManagedWindowHandlesInPaneOrder());
            var failures = DemoteFrameBelowManagedWindows(reason, logInformation: true);
            var entries = GetManagedEntriesInPaneOrder();
            AppLog.Write(LogLevel.Information,
                $"Modal shown after demotion: dialog=0x{_activeModalDialogHandle.ToInt64():X}, " +
                $"reason={reason}, before={before}, after={DescribeZOrderAroundFrame(entries.Select(x => x.Hwnd).ToArray())}, " +
                $"failures={failures}, behind=[{string.Join(", ", entries.Select(x => $"pane={x.Pane.State.Index}:{IsWindowBehindFrame(x.Hwnd)}"))}]");
        }));
    }

    private void RepairManagedWindowZOrderDifferences()
    {
        if (ShouldKeepManagedWindowsHidden() || _sessionRestoreInProgress || !Visible || WindowState == FormWindowState.Minimized ||
            !IsHandleCreated || !IsWorkspaceForeground())
            return;
        WorkspaceZOrderManager.VerifyAfterLocalOperation(
            this, WorkspaceActivationReason.VerificationOnly);
    }

    private bool IsWindowBehindFrame(IntPtr hwnd)
    {
        var cursor = NativeMethods.GetWindow(hwnd, NativeMethods.GW_HWNDPREV);
        var guard = 0;
        while (cursor != IntPtr.Zero && guard++ < 512)
        {
            if (cursor == Handle)
                return true;
            cursor = NativeMethods.GetWindow(cursor, NativeMethods.GW_HWNDPREV);
        }
        return false;
    }

    /// <summary>
    /// Raises one workspace as a single visual group entirely within the normal
    /// (non-TopMost) Z-band. Instead of pulsing HWND_TOPMOST/HWND_NOTOPMOST - which
    /// briefly ranks the whole group above every other window on the desktop and
    /// can race with anything else touching TopMost at that instant (another
    /// WinSpliter frame, an always-on-top utility, or the managed application
    /// itself reasserting its own foreground state) - this threads the frame and
    /// its managed windows into one contiguous stack using explicit
    /// hWndInsertAfter references. The stack, top to bottom, ends up as:
    /// [last pane .. first pane, frame]. Because nothing ever enters the TopMost
    /// band, there is no instant where the group can appear above, or vanish
    /// below, an unrelated application.
    /// </summary>
    private void ArrangeWorkspaceZOrderNormal(bool force = false)
    {
        if (_sessionRestoreInProgress) return;
        if (_modalDepth > 0 || (!force && _contextMenuDepth > 0) || !Visible ||
            WindowState == FormWindowState.Minimized || !IsHandleCreated)
            return;

        if (!force && !IsWorkspaceForeground())
            return;

        if (!TryClaimForCurrentForeground(force))
            return;

        ActivateWorkspaceVisualGroup(WorkspaceZOrderReason.ForegroundReturned, activateFrame: false);
    }

    private void MaintainContextMenuZOrder()
    {
        if (_contextMenuDepth <= 0 || !Visible || WindowState == FormWindowState.Minimized ||
            !IsHandleCreated || _activeContextMenuHandle == IntPtr.Zero ||
            !NativeMethods.IsWindow(_activeContextMenuHandle))
            return;

        // Do not rearrange managed applications. The popup is the only window
        // placed above the workspace; the frame-only demotion is handled by the
        // explicit PaneContextMenuOpened reason.
        const uint flags = NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE |
                           NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW;
        NativeMethods.SetWindowPos(_activeContextMenuHandle, NativeMethods.HWND_TOP, 0, 0, 0, 0, flags);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _mainWindowHandle = Handle;
        WorkspaceZOrderManager.Register(this);

        if (_moveEndHook == IntPtr.Zero && _moveEndDelegate is not null)
        {
            _moveEndHook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_SYSTEM_MOVESIZEEND,
                NativeMethods.EVENT_SYSTEM_MOVESIZEEND,
                IntPtr.Zero, _moveEndDelegate, 0, 0,
                NativeMethods.WINEVENT_OUTOFCONTEXT);
        }

        if (_foregroundHook == IntPtr.Zero && _foregroundDelegate is not null)
        {
            _foregroundHook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_SYSTEM_FOREGROUND,
                NativeMethods.EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero, _foregroundDelegate, 0, 0,
                NativeMethods.WINEVENT_OUTOFCONTEXT);
        }
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        WorkspaceZOrderManager.Unregister(this);
        _mainWindowHandle = IntPtr.Zero;
        if (_moveEndHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_moveEndHook);
            _moveEndHook = IntPtr.Zero;
        }
        if (_foregroundHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_foregroundHook);
            _foregroundHook = IntPtr.Zero;
        }
        base.OnHandleDestroyed(e);
    }

    private void OnMoveSizeEnd(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (_internalMove || hwnd == IntPtr.Zero || idObject != NativeMethods.OBJID_WINDOW ||
            idChild != 0 || IsDisposed || Disposing)
            return;

        _moveEndQueue.Enqueue(hwnd);
        var target = _mainWindowHandle;
        if (target != IntPtr.Zero)
            NativeMethods.PostMessage(target, WM_APP_MOVESIZEEND, IntPtr.Zero, IntPtr.Zero);
    }

    private void OnForegroundChanged(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (IsDisposed || Disposing || hwnd == IntPtr.Zero) return;

        // Preserve every foreground transition in message-queue order. Posting zero
        // and calling GetForegroundWindow later coalesced rapid Explorer transitions
        // and could leave all non-active panes behind the WinSpliter frame.
        var root = NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT);
        if (root == IntPtr.Zero) root = hwnd;

        var target = _mainWindowHandle;
        if (target != IntPtr.Zero)
            NativeMethods.PostMessage(target, WM_APP_FOREGROUND_CHANGED, root, IntPtr.Zero);
    }

    private void DrainMoveEndQueue()
    {
        if (IsDisposed || Disposing || !IsHandleCreated) return;

        var processed = new HashSet<IntPtr>();
        while (_moveEndQueue.TryDequeue(out var eventHwnd))
        {
            if (_internalMove || eventHwnd == IntPtr.Zero) continue;

            var hwnd = NativeMethods.GetAncestor(eventHwnd, NativeMethods.GA_ROOT);
            if (hwnd == IntPtr.Zero || !processed.Add(hwnd) || !IsDockableExternalWindow(hwnd)) continue;
            var foreground = NativeMethods.GetAncestor(NativeMethods.GetForegroundWindow(), NativeMethods.GA_ROOT);
            if (foreground != hwnd) continue;

            if (_panes.Any(p => p.State.Hwnd == hwnd))
            {
                if (_dockedRuntime.TryGetValue(hwnd, out var runtime))
                    runtime.LastAppliedBounds = null;
                SyncWindows();
                continue;
            }

            NativeMethods.GetCursorPos(out var pt);
            var point = new Point(pt.X, pt.Y);
            var pane = _panes.FirstOrDefault(p => p.Visible && p.DockRectangleScreen.Contains(point));
            if (pane is not null && !IsPaneOccupied(pane))
            {
                SelectPane(pane);
                AttachWindow(pane, hwnd);
            }
        }
    }

    private bool IsDockableExternalWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || hwnd == Handle || !NativeMethods.IsWindow(hwnd) || !NativeMethods.IsWindowVisible(hwnd))
            return false;

        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0 || pid == (uint)Environment.ProcessId) return false;

        var title = NativeMethods.WindowTitle(hwnd);
        if (string.IsNullOrWhiteSpace(title)) return false;

        return true;
    }

    private void SendF5ToSelectedPane()
    {
        var hwnd = _selected?.State.Hwnd ?? IntPtr.Zero;
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            return;

        const uint WM_KEYDOWN = 0x0100;
        const uint WM_KEYUP = 0x0101;
        const int VK_F5 = 0x74;
        NativeMethods.PostMessage(hwnd, WM_KEYDOWN, new IntPtr(VK_F5), IntPtr.Zero);
        NativeMethods.PostMessage(hwnd, WM_KEYUP, new IntPtr(VK_F5), IntPtr.Zero);
        AppLog.Write(LogLevel.Debug,
            $"F5 forwarded only to selected pane: workspace={WorkspaceId}, hwnd=0x{hwnd.ToInt64():X}");
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Shift && e.KeyCode == Keys.F5)
        {
            RefreshWorkspaceDisplayFull();
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.F5)
        {
            SendF5ToSelectedPane();
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.Tab)
        {
            CyclePane(e.Shift ? -1 : 1);
            e.SuppressKeyPress = true;
        }
        else if (e.Control && e.KeyCode == Keys.S)
        {
            SaveWorkspace(); e.SuppressKeyPress = true;
        }
        else if (e.Control && e.KeyCode == Keys.O)
        {
            _ = LoadWorkspaceAsync(); e.SuppressKeyPress = true;
        }
        else if (e.Control && e.Shift && e.KeyCode == Keys.D)
        {
            DetachSelected(); e.SuppressKeyPress = true;
        }
    }

    private void CyclePane(int direction)
    {
        if (_panes.Count == 0) return;
        int current = _selected is null ? 0 : _panes.IndexOf(_selected);
        for (int i = 1; i <= _panes.Count; i++)
        {
            int idx = (current + direction * i + _panes.Count * 2) % _panes.Count;
            if (!_panes[idx].Visible) continue;
            SelectPane(_panes[idx], activateManagedWindow: true);
            return;
        }
    }


    public DialogResult ShowModal(
        Form dialog,
        DialogPlacement placement = DialogPlacement.NearOwner,
        Point? anchor = null)
    {
        AppLog.Write(LogLevel.Information,
            $"Modal opening before: type={dialog.GetType().Name}, modalDepth={_modalDepth}, " +
            $"z={DescribeZOrderAroundFrame(GetManagedWindowHandlesInPaneOrder())}");

        var visualFreeze = BeginVisualFreeze(OverlayInteractionMode.ModalDialog);
        using var proxyOwner = new ModalOwnerProxyForm();
        dialog.StartPosition = FormStartPosition.Manual;
        _mainEnabledBeforeModal = NativeMethods.IsWindowEnabled(Handle);

        EventHandler shown = (_, _) =>
        {
            PositionDialog(dialog, placement, anchor);
            _activeModalDialogHandle = dialog.Handle;
            if (dialog.IsHandleCreated)
            {
                NativeMethods.SetWindowPos(
                    dialog.Handle,
                    NativeMethods.HWND_TOPMOST,
                    0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE |
                    NativeMethods.SWP_NOSIZE |
                    NativeMethods.SWP_NOACTIVATE);
            }

            BeginInvoke((Action)(() =>
            {
                if (_modalDepth <= 0 || !dialog.IsHandleCreated || !NativeMethods.IsWindow(dialog.Handle)) return;
                var failures = DemoteFrameBelowManagedWindows(
                    ZRepairReason.ModalDialogOpened, logInformation: true);
                AppLog.Write(LogLevel.Information,
                    $"Modal proxy shown: proxyHwnd=0x{proxyOwner.Handle.ToInt64():X}, mainHwnd=0x{Handle.ToInt64():X}, " +
                    $"proxyOwnedByMain=False, dialogHwnd=0x{dialog.Handle.ToInt64():X}, mainOwner=False, " +
                    $"mainEnabled={NativeMethods.IsWindowEnabled(Handle)}, managedVisible={GetManagedWindowHandlesInPaneOrder().Count(NativeMethods.IsWindowVisible)}, " +
                    $"failures={failures}, z={DescribeZOrderAroundFrame(GetManagedWindowHandlesInPaneOrder())}");
            }));
        };

        dialog.Shown += shown;
        try
        {
            proxyOwner.Show();
            proxyOwner.CreateControl();
            AppLog.Write(LogLevel.Information,
                $"Modal proxy created: proxyHwnd=0x{proxyOwner.Handle.ToInt64():X}, mainHwnd=0x{Handle.ToInt64():X}, proxyOwnedByMain=False");
            NativeMethods.EnableWindow(Handle, false);
            return dialog.ShowDialog(proxyOwner);
        }
        finally
        {
            dialog.Shown -= shown;
            if (dialog.IsHandleCreated)
            {
                NativeMethods.SetWindowPos(
                    dialog.Handle,
                    NativeMethods.HWND_NOTOPMOST,
                    0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE |
                    NativeMethods.SWP_NOSIZE |
                    NativeMethods.SWP_NOACTIVATE);
            }
            _activeModalDialogHandle = IntPtr.Zero;
            _modalFrameDemotionPending = false;
            try { proxyOwner.Hide(); } catch { }
            visualFreeze.Dispose();
            if (_mainEnabledBeforeModal && IsHandleCreated)
                NativeMethods.EnableWindow(Handle, true);
            var failures = DemoteFrameBelowManagedWindows(
                ZRepairReason.ModalDialogClosed, logInformation: true);
            AppLog.Write(LogLevel.Information,
                $"Modal proxy closed: mainEnabled={NativeMethods.IsWindowEnabled(Handle)}, " +
                $"managedEnabled={GetManagedWindowHandlesInPaneOrder().Count(NativeMethods.IsWindowEnabled)}, behindFailures={failures}");
        }
    }

    public DialogResult ShowModal(Form dialog, bool positionNearTray)
        => ShowModal(dialog,
            positionNearTray ? DialogPlacement.NearOwner : DialogPlacement.PreserveDialogPosition,
            null);

    public DialogResult ShowModal(CommonDialog dialog)
    {
        AppLog.Write(LogLevel.Information,
            $"Modal opening before: type={dialog.GetType().Name}, modalDepth={_modalDepth}, " +
            $"z={DescribeZOrderAroundFrame(GetManagedWindowHandlesInPaneOrder())}");

        var visualFreeze = BeginVisualFreeze(OverlayInteractionMode.ModalDialog);
        using var proxyOwner = new ModalOwnerProxyForm();
        _mainEnabledBeforeModal = NativeMethods.IsWindowEnabled(Handle);
        try
        {
            proxyOwner.Show();
            proxyOwner.CreateControl();
            AppLog.Write(LogLevel.Information,
                $"Modal proxy created: proxyHwnd=0x{proxyOwner.Handle.ToInt64():X}, mainHwnd=0x{Handle.ToInt64():X}, proxyOwnedByMain=False, type={dialog.GetType().Name}");
            NativeMethods.EnableWindow(Handle, false);

            BeginInvoke((Action)(() =>
            {
                if (_modalDepth <= 0) return;
                var failures = DemoteFrameBelowManagedWindows(
                    ZRepairReason.ModalDialogOpened, logInformation: true);
                AppLog.Write(LogLevel.Information,
                    $"CommonDialog proxy shown: proxyHwnd=0x{proxyOwner.Handle.ToInt64():X}, mainEnabled={NativeMethods.IsWindowEnabled(Handle)}, " +
                    $"managedVisible={GetManagedWindowHandlesInPaneOrder().Count(NativeMethods.IsWindowVisible)}, failures={failures}");
            }));

            return dialog.ShowDialog(proxyOwner);
        }
        finally
        {
            _activeModalDialogHandle = IntPtr.Zero;
            _modalFrameDemotionPending = false;
            try { proxyOwner.Hide(); } catch { }
            visualFreeze.Dispose();
            if (_mainEnabledBeforeModal && IsHandleCreated)
                NativeMethods.EnableWindow(Handle, true);
            var failures = DemoteFrameBelowManagedWindows(
                ZRepairReason.ModalDialogClosed, logInformation: true);
            AppLog.Write(LogLevel.Information,
                $"CommonDialog proxy closed: mainEnabled={NativeMethods.IsWindowEnabled(Handle)}, behindFailures={failures}");
        }
    }

    public IDisposable BeginVisualFreeze()
        => BeginVisualFreeze(OverlayInteractionMode.ModalDialog);

    private IDisposable BeginVisualFreeze(OverlayInteractionMode mode)
    {
        if (mode == OverlayInteractionMode.NonModalOverlay)
        {
            AppLog.Write(LogLevel.Information,
                "Overlay open: freezeMode=NonModalOverlay, managed hidden count=0, managed disabled count=0");
            return new NoopScope();
        }

        _modalDepth++;
        if (_modalDepth == 1)
        {
            _modalManagedEnabledStates.Clear();
            DisableDockedWindowsInput(allowHideFallback: mode == OverlayInteractionMode.DestructiveModal);
            Update();
        }

        return new VisualFreezeScope(this);
    }

    private void EndVisualFreeze()
    {
        if (_modalDepth <= 0) return;
        _modalDepth--;
        if (_modalDepth != 0) return;

        ClearPaneSnapshots();
        RestoreDockedWindowsInput();
        SyncWindows();
        var failures = DemoteFrameBelowManagedWindows(ZRepairReason.ModalDialogClosed, logInformation: true);
        AppLog.Write(LogLevel.Information,
            $"Overlay close: managed hidden count=0, managed enabled count={GetManagedWindowHandlesInPaneOrder().Length}, behindFailures={failures}");
        Invalidate();
    }

    private void DisableDockedWindowsInput(bool allowHideFallback)
    {
        var disabled = 0;
        var hidden = 0;
        foreach (var pane in _panes)
        {
            var hwnd = pane.State.Hwnd;
            if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) continue;

            var visibleBefore = NativeMethods.IsWindowVisible(hwnd);
            var behindBefore = IsWindowBehindFrame(hwnd);
            _modalManagedEnabledStates[hwnd] = NativeMethods.IsWindowEnabled(hwnd);
            var rankBefore = GetTopLevelWindowRank(hwnd);
            NativeMethods.EnableWindow(hwnd, false);
            var enabledAfter = NativeMethods.IsWindowEnabled(hwnd);
            if (!enabledAfter) disabled++;

            var captureAttempted = false;
            var captureSucceeded = false;
            var hideCalled = false;
            if (enabledAfter && allowHideFallback)
            {
                captureAttempted = true;
                var bitmap = NativeMethods.CaptureWindowBitmap(hwnd);
                captureSucceeded = bitmap is not null;
                pane.ShowSnapshot(bitmap);
                pane.Update();
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);
                hideCalled = true;
                hidden++;
            }

            AppLog.Write(LogLevel.Information,
                $"Modal freeze: pane={pane.State.Index}, hwnd=0x{hwnd.ToInt64():X}, EnableWindow(false)=true, " +
                $"enabledAfter={enabledAfter}, captureAttempted={captureAttempted}, captureSucceeded={captureSucceeded}, " +
                $"hideCalled={hideCalled}, visibleBefore={visibleBefore}, visibleAfter={NativeMethods.IsWindowVisible(hwnd)}, " +
                $"rankBefore={rankBefore}, rankAfter={GetTopLevelWindowRank(hwnd)}, " +
                $"behindBefore={behindBefore}, behindAfter={IsWindowBehindFrame(hwnd)}");
        }
        AppLog.Write(LogLevel.Information,
            $"Overlay open managed state: disabled={disabled}, hidden={hidden}");
    }

    private void RestoreDockedWindowsInput()
    {
        foreach (var pane in _panes)
        {
            var hwnd = pane.State.Hwnd;
            if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) continue;
            if (!_modalManagedEnabledStates.TryGetValue(hwnd, out var wasEnabled) || wasEnabled)
                NativeMethods.EnableWindow(hwnd, true);
        }
        _modalManagedEnabledStates.Clear();
    }

    private DialogResult ShowModalMessage(
        string text,
        string caption,
        MessageBoxButtons buttons = MessageBoxButtons.OK,
        MessageBoxIcon icon = MessageBoxIcon.None)
    {
        var visualFreeze = BeginVisualFreeze(OverlayInteractionMode.ModalDialog);
        using var proxyOwner = new ModalOwnerProxyForm();
        _mainEnabledBeforeModal = NativeMethods.IsWindowEnabled(Handle);
        try
        {
            proxyOwner.Show();
            proxyOwner.CreateControl();
            NativeMethods.EnableWindow(Handle, false);
            return MessageBox.Show(proxyOwner, text, caption, buttons, icon);
        }
        finally
        {
            try { proxyOwner.Hide(); } catch { }
            visualFreeze.Dispose();
            if (_mainEnabledBeforeModal && IsHandleCreated)
                NativeMethods.EnableWindow(Handle, true);
            DemoteFrameBelowManagedWindows(ZRepairReason.ModalDialogClosed, logInformation: true);
        }
    }

    private void PositionDialog(Form dialog, DialogPlacement placement, Point? anchor)
    {
        var effectiveAnchor = anchor ?? Cursor.Position;
        switch (placement)
        {
            case DialogPlacement.PreserveDialogPosition:
                break;
            case DialogPlacement.AboveTrayAnchor:
                PositionDialogAboveAnchor(dialog, effectiveAnchor);
                break;
            case DialogPlacement.CenterOwner:
                var ownerArea = Bounds;
                dialog.Location = new Point(
                    ownerArea.Left + Math.Max(0, (ownerArea.Width - dialog.Width) / 2),
                    ownerArea.Top + Math.Max(0, (ownerArea.Height - dialog.Height) / 2));
                break;
            default:
                var screen = Screen.FromHandle(Handle);
                var area = screen.WorkingArea;
                dialog.Location = new Point(
                    Math.Max(area.Left, area.Right - dialog.Width - 18),
                    Math.Max(area.Top, area.Bottom - dialog.Height - 18));
                break;
        }
    }

    private static void PositionDialogAboveAnchor(Form dialog, Point anchor)
    {
        var screen = Screen.FromPoint(anchor);
        var area = screen.WorkingArea;
        var bounds = screen.Bounds;
        const int margin = 8;
        var x = Math.Clamp(anchor.X - dialog.Width / 2, area.Left, Math.Max(area.Left, area.Right - dialog.Width));
        var y = anchor.Y - dialog.Height - margin;
        if (y < area.Top)
            y = Math.Min(area.Bottom - dialog.Height, anchor.Y + margin);
        y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - dialog.Height));
        dialog.Location = new Point(x, y);

        var edge = area.Bottom < bounds.Bottom ? "Bottom" :
                   area.Top > bounds.Top ? "Top" :
                   area.Left > bounds.Left ? "Left" :
                   area.Right < bounds.Right ? "Right" : "Unknown";
        AppLog.Write(LogLevel.Information,
            $"Tray dialog placement: anchor={anchor}, screen={bounds}, workingArea={area}, taskbarEdge={edge}, dialogBounds={dialog.Bounds}");
    }

    private sealed class NoopScope : IDisposable
    {
        public void Dispose() { }
    }

    private sealed class VisualFreezeScope(MainForm owner) : IDisposable
    {
        private MainForm? _owner = owner;

        public void Dispose()
        {
            var current = Interlocked.Exchange(ref _owner, null);
            current?.EndVisualFreeze();
        }
    }


    private int GetTopLevelWindowRank(IntPtr hwnd)
    {
        var cursor = NativeMethods.GetWindow(Handle, NativeMethods.GW_HWNDFIRST);
        var rank = 0;
        while (cursor != IntPtr.Zero && rank < 2048)
        {
            if (cursor == hwnd) return rank;
            cursor = NativeMethods.GetWindow(cursor, NativeMethods.GW_HWNDNEXT);
            rank++;
        }
        return -1;
    }

    private void ClearPaneSnapshots()
    {
        foreach (var pane in _panes)
            pane.ClearSnapshot();
    }

    private void CaptureNormalBounds()
    {
        if (_sessionRestoreInProgress || WindowState != FormWindowState.Normal)
            return;

        var candidate = Bounds;
        if (!GeometryUtil.IsValidStoredBounds(candidate, MinimumSize))
            return;

        _lastNormalBounds = candidate;
    }

    private Rectangle GetSafeBoundsForSave(out SavedBoundsSource source)
    {
        CaptureNormalBounds();

        if (GeometryUtil.IsValidStoredBounds(_lastNormalBounds, MinimumSize))
        {
            source = SavedBoundsSource.LastNormalBounds;
            return _lastNormalBounds;
        }

        if (GeometryUtil.IsValidStoredBounds(RestoreBounds, MinimumSize))
        {
            source = SavedBoundsSource.RestoreBounds;
            return RestoreBounds;
        }

        if (GeometryUtil.IsValidStoredBounds(Bounds, MinimumSize))
        {
            source = SavedBoundsSource.CurrentBounds;
            return Bounds;
        }

        source = SavedBoundsSource.Fallback;
        return GeometryUtil.CreateFallbackBounds(MinimumSize);
    }

    private void SaveWorkspace()
    {
        using var dlg = new SaveFileDialog { Filter = "WinSpliter Workspace (*.winsplit)|*.winsplit|JSON (*.json)|*.json", FileName = "workspace.winsplit" };
        if (ShowModal(dlg) != DialogResult.OK) return;
        SaveWorkspaceToPath(dlg.FileName);
    }

    public void SaveWorkspaceToPath(string fileName, bool updateGeometryName = true)
    {
        try {
        if (updateGeometryName)
            SetGeometryName(Path.GetFileNameWithoutExtension(fileName));
        foreach (var pane in _panes)
        {
            if (pane.State.Hwnd != IntPtr.Zero && NativeMethods.IsWindow(pane.State.Hwnd))
            {
                pane.State.WindowTitle = NativeMethods.WindowTitle(pane.State.Hwnd);
                if (pane.State.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase))
                {
                    var detectedExplorerPath = ExplorerHelper.TryGetFolderPath(
                        pane.State.Hwnd, attempts: 6, delayMilliseconds: 50);
                    if (!string.IsNullOrWhiteSpace(detectedExplorerPath))
                    {
                        pane.State.ExplorerPath = detectedExplorerPath;
                        AppLog.Write(LogLevel.Information,
                            $"Explorer path saved: pane={pane.State.Index}, hwnd=0x{pane.State.Hwnd.ToInt64():X}, path={pane.State.ExplorerPath}");
                    }
                    else
                    {
                        AppLog.Write(LogLevel.Warning,
                            $"Explorer path save retained: pane={pane.State.Index}, hwnd=0x{pane.State.Hwnd.ToInt64():X}, retained={pane.State.ExplorerPath}");
                    }
                }
                else if (IsPowerShellLikeProcess(pane.State.ProcessName))
                    pane.State.PowerShellWorkingDirectory = TryDetectPowerShellWorkingDirectory(
                        pane.State.Hwnd, pane.State.PowerShellWorkingDirectory);
            }
        }
        var safeBounds = GetSafeBoundsForSave(out var boundsSource);
        AppLog.Write(LogLevel.Information,
            $"Saved bounds source={boundsSource}, value={safeBounds}, current={Bounds}, " +
            $"restore={RestoreBounds}, lastNormal={_lastNormalBounds}, state={WindowState}");

        var state = new WorkspaceState
        {
            Name = _geometryName, Layout = _layoutKind,
            Left = safeBounds.Left, Top = safeBounds.Top, Width = safeBounds.Width, Height = safeBounds.Height,
            Panes = _panes.Select(p => p.State).ToList(),
            SplitRatios = CaptureSplitRatios(),
            PaneCount = _panes.Count,
            LayoutTree = CaptureLayoutTree(),
            Drawer = new DrawerState
            {
                IsOpen = false,
                IsPinned = false,
                Width = RibbonRailWidth,
                Memo = string.Empty,
                Launchers = _toolLaunchers.Select(x => new LauncherItemState
                {
                    Name = x.Name, Target = x.Target, Arguments = x.Arguments, IsFolder = x.IsFolder, IconPath = x.IconPath
                }).ToList()
            }
        };
        AppPaths.Ensure(); File.WriteAllText(fileName, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
        if (updateGeometryName)
            SettingsStore.Current.LastGeometry = fileName;
        SettingsStore.Save();
        AppLog.Write(LogLevel.Information, $"Geometry saved: {fileName}");
        } catch(Exception ex){AppLog.Write(LogLevel.Error,"Geometry save failed",ex);ShowModalMessage(ex.Message,L10n.T("保存エラー","Save Error"));}
    }

    private async Task LoadWorkspaceAsync()
    {
        using var dlg = new OpenFileDialog { Filter = "WinSpliter Workspace (*.winsplit;*.json)|*.winsplit;*.json" };
        if (ShowModal(dlg) != DialogResult.OK) return;
        await RestoreWorkspaceAsync(dlg.FileName, activate: true, source: "ManualOpen");
    }

    public async Task RestoreWorkspaceAsync(string fileName, bool activate, string source)
    {
        BeginSessionRestore();
        try
        {
            AppLog.Write(LogLevel.Information,
                $"Workspace restore transaction begin: source={source}, file={fileName}, frame=0x{Handle.ToInt64():X}");
            await LoadWorkspaceFromPathAsync(fileName);
            CompleteSessionRestore(activate);
            AppLog.Write(LogLevel.Information,
                $"Workspace restore transaction complete: source={source}, file={fileName}, frame=0x{Handle.ToInt64():X}, " +
                $"bounds={Bounds}, managed={ManagedWindowCount}");
        }
        catch
        {
            AbortSessionRestore();
            throw;
        }
    }

    public async Task LoadWorkspaceFromPathAsync(string fileName)
    {
        AppLog.Write(LogLevel.Information, $"Workspace restore start: file={fileName}, frame=0x{Handle.ToInt64():X}");
        WorkspaceState? state;
        try { state = JsonSerializer.Deserialize<WorkspaceState>(File.ReadAllText(fileName)); }
        catch (Exception ex)
        {
            AppLog.Write(LogLevel.Error, $"Workspace restore JSON failed: {fileName}", ex);
            ShowModalMessage(ex.Message, L10n.T("復元エラー","Restore Error"));
            return;
        }
        if (state is null)
        {
            AppLog.Write(LogLevel.Information, $"Workspace restore failed: deserialized state is null, file={fileName}");
            return;
        }

        AppLog.Write(LogLevel.Information,
            $"Workspace restore state: file={fileName}, savedPaneCount={state.Panes.Count}, layout={state.Layout}, " +
            $"bounds=({state.Left},{state.Top},{state.Width},{state.Height})");

        var loadedName = !string.IsNullOrWhiteSpace(state.Name)
            ? state.Name
            : Path.GetFileNameWithoutExtension(fileName);
        if (IsInternalSessionGeometry(fileName, loadedName))
            loadedName = L10n.T("デフォルトウィンド", "Default Window");
        SetGeometryName(loadedName);

        ReleaseAllDockedWindows();
        foreach (var pane in _panes) pane.State.Hwnd = IntPtr.Zero;

        var rawBounds = new Rectangle(state.Left, state.Top, state.Width, state.Height);
        var loadedBoundsValid = GeometryUtil.IsValidStoredBounds(rawBounds, MinimumSize);
        var normalizedBounds = GeometryUtil.NormalizeForRestore(
            rawBounds, MinimumSize, out var usedFallback, out var boundsReason);
        Bounds = normalizedBounds;
        _lastNormalBounds = normalizedBounds;
        AppLog.Write(LogLevel.Information,
            $"Loaded raw bounds={rawBounds}, valid={loadedBoundsValid}, normalized={normalizedBounds}, " +
            $"fallback={usedFallback}, reason={boundsReason}");
        if (usedFallback)
            AppLog.Write(LogLevel.Information,
                $"Invalid saved bounds detected: original={rawBounds}, fallback={normalizedBounds}, reason={boundsReason}");

        EnsureWorkspaceHostBounds();
        PerformLayout();
        _layoutHost.PerformLayout();
        AppLog.Write(LogLevel.Information,
            $"MainForm bounds after saved bounds apply: frame=0x{Handle.ToInt64():X}, bounds={Bounds}");

        var drawerState = state.Drawer ?? new DrawerState();
        SetToolLaunchers(drawerState.Launchers);
        if (state.LayoutTree is not null)
            ApplyLayoutTree(state.LayoutTree, state.Panes);
        else
            ApplyLayout(state.Layout, state.SplitRatios, state.Panes);

        EnsureWorkspaceHostBounds();
        PerformLayout();
        _layoutHost.PerformLayout();
        await Task.Yield();
        EnsureWorkspaceHostBounds();
        PerformLayout();
        _layoutHost.PerformLayout();
        AppLog.Write(LogLevel.Information,
            $"MainForm bounds after layout: frame=0x{Handle.ToInt64():X}, bounds={Bounds}");
        foreach (var pane in _panes.Where(p => p.Visible))
            AppLog.Write(LogLevel.Information,
                $"Workspace pane dock after final layout: pane={pane.State.Index}, dock={pane.DockRectangleScreen}");

        for (int i = 0; i < Math.Min(_panes.Count, state.Panes.Count); i++)
        {
            var src = state.Panes[i];
            var dst = _panes[i].State;
            dst.ColorArgb = src.ColorArgb;
            dst.Label = src.Label;
            dst.WindowTitle = src.WindowTitle;
            dst.ProcessName = src.ProcessName;
            dst.ExecutablePath = src.ExecutablePath;
            dst.Arguments = src.Arguments;
            dst.ExplorerPath = src.ExplorerPath;
            dst.PowerShellWorkingDirectory = src.PowerShellWorkingDirectory;
            _panes[i].RefreshCaption();
        }

        for (int i = 0; i < Math.Min(_panes.Count, state.Panes.Count); i++)
        {
            var saved = state.Panes[i];
            if (string.IsNullOrWhiteSpace(saved.ProcessName) && string.IsNullOrWhiteSpace(saved.ExplorerPath))
            {
                AppLog.Write(LogLevel.Information, $"Workspace pane restore skipped: pane={i}, reason=no saved process/path");
                continue;
            }

            _panes[i].SetRestoreStatus(DockPane.RestoreDisplayState.Launching);
            AppLog.Write(LogLevel.Information,
                $"Workspace pane launch begin: pane={i}, process={saved.ProcessName}, explorerPath={saved.ExplorerPath}, " +
                $"exe={saved.ExecutablePath}, title={saved.WindowTitle}");
            _panes[i].SetRestoreStatus(DockPane.RestoreDisplayState.Detecting);
            var launched = await LaunchAndFindWindowAsync(saved);
            AppLog.Write(LogLevel.Information,
                $"Workspace pane launch result: pane={i}, hwnd=0x{launched.Hwnd.ToInt64():X}, " +
                $"launchedByWinSpliter={launched.LaunchedByWinSpliter}");

            if (launched.Hwnd == IntPtr.Zero)
            {
                _panes[i].SetRestoreStatus(DockPane.RestoreDisplayState.Failed);
                AppLog.Write(LogLevel.Information,
                    $"Workspace pane attach not called: pane={i}, reason=LaunchAndFindWindowAsync timeout/no matching HWND");
                AppLog.Write(LogLevel.Information,
                    $"Workspace pane restore result: pane={i}, launchSuccess=False, discoverySuccess=False, " +
                    $"attachSuccess=False, hwnd=0x0, zOnlyFailure=False, failureDisplayShown=True");
                continue;
            }

            var attached = AttachWindow(_panes[i], launched.Hwnd, launched.LaunchedByWinSpliter);
            AppLog.Write(LogLevel.Information,
                $"Workspace pane attach result: pane={i}, called=true, success={attached}, " +
                $"detectedHwnd=0x{launched.Hwnd.ToInt64():X}, finalPaneHwnd=0x{_panes[i].State.Hwnd.ToInt64():X}");
            if (!attached)
            {
                _panes[i].SetRestoreStatus(DockPane.RestoreDisplayState.Failed);
                AppLog.Write(LogLevel.Information,
                    $"Workspace pane restore result: pane={i}, launchSuccess=True, discoverySuccess=True, " +
                    $"attachSuccess=False, hwnd=0x{launched.Hwnd.ToInt64():X}, zOnlyFailure=False, failureDisplayShown=True");
            }
            else
            {
                _panes[i].SetRestoreStatus(DockPane.RestoreDisplayState.Placing);
                var placed = PlaceRestoringWindowInPane(_panes[i], launched.Hwnd);
                _panes[i].SetRestoreStatus(DockPane.RestoreDisplayState.Placed);
                ScheduleManagedPaneRegionUpdate("SessionRestoreAttach");
                AppLog.Write(LogLevel.Information,
                    $"Workspace pane restore result: pane={i}, launchSuccess=True, discoverySuccess=True, " +
                    $"attachSuccess=True, hwnd=0x{launched.Hwnd.ToInt64():X}, zOnlyFailure={!placed}, failureDisplayShown=False");
            }
        }

        // During session restore, Resize/Move and Attach callbacks are intentionally
        // prevented from applying intermediate pane rectangles. The final coordinate
        // pass runs only from CompleteSessionRestore after layout is stable.
        if (!_sessionRestoreInProgress)
            SyncWindows();
        AppLog.Write(LogLevel.Information,
            $"Geometry loaded: {fileName}, attachedManagedCount={_panes.Count(p => p.State.Hwnd != IntPtr.Zero)}");
    }

    private bool PlaceRestoringWindowInPane(DockPane pane, IntPtr hwnd)
    {
        if (!_sessionRestoreInProgress || hwnd == IntPtr.Zero ||
            !NativeMethods.IsWindow(hwnd) || !pane.Visible)
            return false;

        EnsureWorkspaceHostBounds();
        PerformLayout();
        _layoutHost.PerformLayout();
        var target = pane.DockRectangleScreen;
        var result = NativeMethods.SetWindowPos(
            hwnd,
            IntPtr.Zero,
            target.Left,
            target.Top,
            Math.Max(100, target.Width),
            Math.Max(80, target.Height),
            NativeMethods.SWP_NOACTIVATE |
            NativeMethods.SWP_NOZORDER |
            NativeMethods.SWP_SHOWWINDOW);
        NativeMethods.GetWindowRect(hwnd, out var actual);
        AppLog.Write(LogLevel.Information,
            $"Restore pane placement: pane={pane.State.Index}, hwnd=0x{hwnd.ToInt64():X}, target={target}, " +
            $"actualAfter={RectToRectangle(actual)}, result={result}");
        return result;
    }

    private async Task<(IntPtr Hwnd, bool LaunchedByWinSpliter)> LaunchAndFindWindowAsync(PaneState saved)
    {
        var before = EnumerateTopWindows().ToHashSet();
        int launchedProcessId = 0;
        var explorerNavigationAttempted = new HashSet<IntPtr>();
        try
        {
            Process? launchedProcess = null;
            if (!string.IsNullOrWhiteSpace(saved.ExplorerPath))
            {
                launchedProcess = Process.Start(new ProcessStartInfo("explorer.exe", $"/n,\"{saved.ExplorerPath}\"")
                {
                    UseShellExecute = true
                });
            }
            else if (!string.IsNullOrWhiteSpace(saved.ExecutablePath) && File.Exists(saved.ExecutablePath))
            {
                var arguments = saved.Arguments ?? "";
                var executableName = Path.GetFileNameWithoutExtension(saved.ExecutablePath);
                if ((executableName.Equals("WindowsTerminal", StringComparison.OrdinalIgnoreCase) ||
                     executableName.Equals("wt", StringComparison.OrdinalIgnoreCase)) &&
                    !arguments.Contains("-w ", StringComparison.OrdinalIgnoreCase) &&
                    !arguments.Contains("--window", StringComparison.OrdinalIgnoreCase))
                {
                    arguments = "-w new " + arguments;
                }
                var workingDirectory = Directory.Exists(saved.PowerShellWorkingDirectory)
                    ? saved.PowerShellWorkingDirectory
                    : Path.GetDirectoryName(saved.ExecutablePath) ?? "";

                if (IsPowerShellLikeProcess(executableName) &&
                    Directory.Exists(saved.PowerShellWorkingDirectory))
                {
                    var escapedDirectory = saved.PowerShellWorkingDirectory.Replace("'", "''");
                    if (executableName.Equals("WindowsTerminal", StringComparison.OrdinalIgnoreCase) ||
                        executableName.Equals("wt", StringComparison.OrdinalIgnoreCase))
                    {
                        arguments = $"-w new pwsh.exe -NoExit -Command \"Set-Location -LiteralPath '{escapedDirectory}'\"";
                    }
                    else
                    {
                        arguments = $"-NoExit -Command \"Set-Location -LiteralPath '{escapedDirectory}'\"";
                    }
                }

                launchedProcess = Process.Start(new ProcessStartInfo(saved.ExecutablePath, arguments)
                {
                    UseShellExecute = true,
                    WorkingDirectory = workingDirectory
                });
            }
            else
            {
                var existing = FindMatchingWindow(saved, beforeOnly: false);
                if (existing != IntPtr.Zero && !IsClaimedByAnyWorkspace(existing)) return (existing, false);
                return (IntPtr.Zero, false);
            }

            if (launchedProcess is not null)
            {
                try { launchedProcessId = launchedProcess.Id; } catch { launchedProcessId = 0; }
                launchedProcess.Dispose();
            }
        }
        catch (Exception ex)
        {
            AppLog.Write(LogLevel.Information,
                $"LaunchAndFind launch exception: process={saved.ProcessName}, path={saved.ExplorerPath}, exe={saved.ExecutablePath}, error={ex.Message}");
            var existing = FindMatchingWindow(saved, beforeOnly: false);
            return existing != IntPtr.Zero && !IsClaimedByAnyWorkspace(existing) ? (existing, false) : (IntPtr.Zero, false);
        }

        for (int attempt = 0; attempt < 40; attempt++)
        {
            await Task.Delay(attempt < 20 ? 100 : 250);
            var candidates = EnumerateTopWindows()
                .Where(h => !IsClaimedByAnyWorkspace(h))
                .Select(h => BuildRestoreCandidate(h, saved, before.Contains(h), launchedProcessId, attempt))
                .Where(c => c.Score > 0)
                .OrderByDescending(c => c.Score)
                .ThenBy(c => c.WasPresentBefore)
                .ToArray();

            var selected = candidates.FirstOrDefault();
            if (selected.Hwnd != IntPtr.Zero)
            {
                if (string.Equals(saved.ProcessName, "explorer", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(saved.ExplorerPath))
                {
                    var currentPath = ExplorerHelper.TryGetFolderPath(selected.Hwnd);
                    if (!ExplorerHelper.PathsEqual(currentPath, saved.ExplorerPath))
                    {
                        var navigateCalled = false;
                        if (explorerNavigationAttempted.Add(selected.Hwnd))
                            navigateCalled = ExplorerHelper.TryNavigateToFolder(selected.Hwnd, saved.ExplorerPath);

                        AppLog.Write(LogLevel.Information,
                            $"Explorer restore navigation: attempt={attempt + 1}, hwnd=0x{selected.Hwnd.ToInt64():X}, " +
                            $"saved={saved.ExplorerPath}, current={currentPath}, navigateCalled={navigateCalled}, reason={selected.Reason}");

                        // Shell navigation is asynchronous. Do not attach a window until
                        // its actual folder matches the saved folder.
                        await Task.Delay(120);
                        currentPath = ExplorerHelper.TryGetFolderPath(selected.Hwnd);
                        if (!ExplorerHelper.PathsEqual(currentPath, saved.ExplorerPath))
                            continue;
                    }
                }

                AppLog.Write(LogLevel.Information,
                    $"LaunchAndFind selected: attempt={attempt + 1}, hwnd=0x{selected.Hwnd.ToInt64():X}, " +
                    $"score={selected.Score}, reason={selected.Reason}, before={selected.WasPresentBefore}, " +
                    $"pid={selected.ProcessId}, launchedPid={launchedProcessId}, title={selected.Title}, " +
                    $"explorerPath={ExplorerHelper.TryGetFolderPath(selected.Hwnd)}");
                return (selected.Hwnd, !selected.WasPresentBefore);
            }

            if (attempt is 4 or 9 or 19 or 39)
            {
                AppLog.Write(LogLevel.Information,
                    $"LaunchAndFind waiting: attempt={attempt + 1}, process={saved.ProcessName}, " +
                    $"explorerPath={saved.ExplorerPath}, launchedPid={launchedProcessId}, candidates={candidates.Length}");
            }
        }
        AppLog.Write(LogLevel.Information,
            $"LaunchAndFind timeout: process={saved.ProcessName}, explorerPath={saved.ExplorerPath}, " +
            $"exe={saved.ExecutablePath}, launchedPid={launchedProcessId}, attempts=40, intervalMs=250");
        return (IntPtr.Zero, false);
    }

    private readonly record struct RestoreWindowCandidate(
        IntPtr Hwnd,
        int Score,
        string Reason,
        bool WasPresentBefore,
        int ProcessId,
        string Title);

    private RestoreWindowCandidate BuildRestoreCandidate(
        IntPtr hwnd,
        PaneState saved,
        bool wasPresentBefore,
        int launchedProcessId,
        int attempt)
    {
        NativeMethods.GetWindowThreadProcessId(hwnd, out var rawPid);
        var pid = unchecked((int)rawPid);
        try
        {
            using var process = Process.GetProcessById(pid);
            if (!string.Equals(process.ProcessName, saved.ProcessName, StringComparison.OrdinalIgnoreCase))
                return default;

            var title = NativeMethods.WindowTitle(hwnd);
            var fresh = !wasPresentBefore;
            var pidMatch = launchedProcessId != 0 && pid == launchedProcessId;
            var titleMatch = string.IsNullOrWhiteSpace(saved.WindowTitle) ||
                             (!string.IsNullOrWhiteSpace(title) &&
                              (title.Contains(saved.WindowTitle, StringComparison.OrdinalIgnoreCase) ||
                               saved.WindowTitle.Contains(title, StringComparison.OrdinalIgnoreCase)));

            if (process.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(saved.ExplorerPath))
            {
                var path = ExplorerHelper.TryGetFolderPath(hwnd);
                var pathMatch = false;
                if (!string.IsNullOrWhiteSpace(path))
                {
                    try
                    {
                        pathMatch = string.Equals(
                            Path.GetFullPath(path).TrimEnd('\\'),
                            Path.GetFullPath(saved.ExplorerPath).TrimEnd('\\'),
                            StringComparison.OrdinalIgnoreCase);
                    }
                    catch { pathMatch = false; }
                }

                if (pathMatch)
                    return new RestoreWindowCandidate(hwnd, fresh ? 120 : 110, "ExplorerPath", wasPresentBefore, pid, title);

                // Explorer can create the top-level HWND before Shell automation exposes
                // its folder path. After a bounded settling period, a newly-created,
                // unclaimed Explorer HWND is safer than leaving the launched window loose.
                if (fresh && attempt >= 5)
                    return new RestoreWindowCandidate(hwnd, 70, string.IsNullOrWhiteSpace(path) ? "FreshExplorerPathPending" : "FreshExplorerPathDelayed", wasPresentBefore, pid, title);

                return default;
            }

            if (pidMatch)
                return new RestoreWindowCandidate(hwnd, 130, "LaunchedProcessId", wasPresentBefore, pid, title);
            if (fresh && titleMatch)
                return new RestoreWindowCandidate(hwnd, 110, "FreshTitle", wasPresentBefore, pid, title);
            if (fresh && attempt >= 5)
                return new RestoreWindowCandidate(hwnd, 75, "FreshProcessFallback", wasPresentBefore, pid, title);
            if (!fresh && titleMatch && attempt >= 10)
                return new RestoreWindowCandidate(hwnd, 45, "ExistingExactTitleFallback", wasPresentBefore, pid, title);
        }
        catch { }

        return default;
    }

    private IntPtr FindMatchingWindow(PaneState saved, bool beforeOnly) => EnumerateTopWindows().FirstOrDefault(h => !IsClaimedByAnyWorkspace(h) && Matches(h, saved));

    private static bool Matches(IntPtr hwnd, PaneState saved)
    {
        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        try
        {
            using var p = Process.GetProcessById((int)pid);
            if (!string.Equals(p.ProcessName, saved.ProcessName, StringComparison.OrdinalIgnoreCase)) return false;
            if (p.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(saved.ExplorerPath))
            {
                var path = ExplorerHelper.TryGetFolderPath(hwnd);
                if (!string.IsNullOrWhiteSpace(path)) return string.Equals(Path.GetFullPath(path).TrimEnd('\\'), Path.GetFullPath(saved.ExplorerPath).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            }
            var title = NativeMethods.WindowTitle(hwnd);
            return string.IsNullOrWhiteSpace(saved.WindowTitle) || title.Contains(saved.WindowTitle, StringComparison.OrdinalIgnoreCase) || saved.WindowTitle.Contains(title, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private List<IntPtr> EnumerateTopWindows()
    {
        var result = new List<IntPtr>();
        NativeMethods.EnumWindows((h, _) =>
        {
            if (IsDockableExternalWindow(h)) result.Add(h);
            return true;
        }, IntPtr.Zero);
        return result;
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        _closingForApplicationExit = true;
        WorkspaceZOrderManager.CancelPending(this);
        StopInitialReveal();
        _windowStateRefreshTimer.Stop();
        _foregroundLeaveTimer.Stop();
        if (_moveEndHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_moveEndHook);
            _moveEndHook = IntPtr.Zero;
        }
        if (_foregroundHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_foregroundHook);
            _foregroundHook = IntPtr.Zero;
        }
        ReleaseAllDockedWindows();
        foreach (var pane in _panes) pane.State.Hwnd = IntPtr.Zero;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.Space))
        {
            ToggleRibbon();
            return true;
        }
        if (keyData == Keys.Tab || keyData == (Keys.Shift | Keys.Tab))
        {
            CyclePane((keyData & Keys.Shift) == Keys.Shift ? -1 : 1);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable()) { }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Color.White : Color.FromArgb(150,150,155);
            base.OnRenderItemText(e);
        }
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripGradientBegin => Color.FromArgb(42,42,46);
        public override Color ToolStripGradientMiddle => Color.FromArgb(42,42,46);
        public override Color ToolStripGradientEnd => Color.FromArgb(42,42,46);
        public override Color MenuItemSelected => Color.FromArgb(68,68,74);
        public override Color MenuItemBorder => Color.FromArgb(90,90,98);
        public override Color ToolStripDropDownBackground => Color.FromArgb(42,42,46);
        public override Color ImageMarginGradientBegin => Color.FromArgb(42,42,46);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(42,42,46);
        public override Color ImageMarginGradientEnd => Color.FromArgb(42,42,46);
    }
}
