using System.Text.Json;

namespace WinSpliter;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly List<MainForm> workspaces = [];
    private readonly Dictionary<MainForm, string> sessionFiles = [];
    private readonly NotifyIcon tray;
    private readonly Icon trayIcon;
    private readonly ContextMenuStrip rightMenu;
    private readonly ContextMenuStrip leftMenu;
    private readonly TrayMenuHostForm trayMenuHost = new();
    private bool trayResourcesDisposed;
    private bool exiting;
    private MainForm? activeWorkspace;
    private bool _trayCreateInProgress;
    private long _lastTrayDoubleClickTick;
    private bool _startupStarted;

    private sealed class SessionManifestState
    {
        public List<SessionWorkspaceState> Workspaces { get; set; } = [];
    }

    private sealed class SessionWorkspaceState
    {
        public string FileName { get; set; } = "";
        public bool Visible { get; set; } = true;
    }

    public TrayApplicationContext()
    {
        SettingsStore.Load();
        AppLog.Write(LogLevel.Information, "Application start");

        trayIcon = AppResources.LoadApplicationIcon();
        rightMenu = CreateTrayMenu();
        rightMenu.Opening += (_, _) => LogTrayMenu("opening", "Right", rightMenu, null);
        rightMenu.Opened += (_, _) => LogTrayMenu("opened", "Right", rightMenu, null);
        rightMenu.Closing += (_, e) => LogTrayMenu("closing", "Right", rightMenu, e.CloseReason);
        rightMenu.Closed += (_, e) =>
        {
            LogTrayMenu("closed", "Right", rightMenu, e.CloseReason);
            if (trayMenuHost.IsHandleCreated)
                NativeMethods.PostMessage(trayMenuHost.Handle, 0, IntPtr.Zero, IntPtr.Zero);
            trayMenuHost.Hide();
        };
        leftMenu = CreateTrayMenu();
        leftMenu.Opening += (_, _) => LogTrayMenu("opening", "Left", leftMenu, null);
        leftMenu.Opened += (_, _) => LogTrayMenu("opened", "Left", leftMenu, null);
        leftMenu.Closing += (_, e) => LogTrayMenu("closing", "Left", leftMenu, e.CloseReason);
        leftMenu.Closed += (_, e) =>
        {
            LogTrayMenu("closed", "Left", leftMenu, e.CloseReason);
            if (trayMenuHost.IsHandleCreated)
                NativeMethods.PostMessage(trayMenuHost.Handle, 0, IntPtr.Zero, IntPtr.Zero);
            trayMenuHost.Hide();
        };

        tray = new NotifyIcon
        {
            Icon = trayIcon,
            Text = "WinSpliter v1.16",
            Visible = true,
            ContextMenuStrip = null
        };
        tray.MouseClick += TrayMouseClick;
        tray.MouseDoubleClick += TrayMouseDoubleClick;

        Application.Idle += StartStartupOnIdle;
        Application.Idle += PrepareTrayMenuHandlesOnIdle;
    }

    private static bool IsRegisteredWorkspaceAlive(MainForm? form)
    {
        return form is not null && !form.IsDisposed && !form.Disposing &&
               !form.IsClosingForApplicationExit;
    }

    private static bool IsWorkspaceReadyForUiOperation(MainForm? form)
    {
        return IsRegisteredWorkspaceAlive(form) && form!.IsHandleCreated &&
               WorkspaceZOrderManager.IsRegistered(form);
    }

    private void UnregisterWorkspace(MainForm form)
    {
        WorkspaceZOrderManager.Unregister(form);
        workspaces.Remove(form);
        sessionFiles.Remove(form);
        if (ReferenceEquals(activeWorkspace, form))
            activeWorkspace = workspaces.LastOrDefault(IsRegisteredWorkspaceAlive);
    }

    private void PruneDeadWorkspaces(bool saveManifest = false)
    {
        var before = workspaces.Count;
        var zBefore = WorkspaceZOrderManager.RegisteredCount;
        var sessionBefore = sessionFiles.Count;
        var removed = workspaces.Where(f => !IsRegisteredWorkspaceAlive(f)).ToArray();
        foreach (var form in removed)
            UnregisterWorkspace(form);
        foreach (var stale in sessionFiles.Keys.Where(f => !workspaces.Contains(f)).ToArray())
            sessionFiles.Remove(stale);
        WorkspaceZOrderManager.PruneDeadWorkspaces();
        if (!IsRegisteredWorkspaceAlive(activeWorkspace))
            activeWorkspace = workspaces.LastOrDefault(IsRegisteredWorkspaceAlive);
        AppLog.Write(LogLevel.Information,
            $"Workspace registry cleanup: workspacesBefore={before}, workspacesAfter={workspaces.Count}, " +
            $"zEntriesBefore={zBefore}, zEntriesAfter={WorkspaceZOrderManager.RegisteredCount}, " +
            $"sessionEntriesBefore={sessionBefore}, sessionEntriesAfter={sessionFiles.Count}, " +
            $"removedWorkspaceIds=[{string.Join(",", removed.Select(f => f.WorkspaceId))}]");
        if (saveManifest && removed.Length > 0)
            SaveSessionManifest();
    }

    private MainForm? FindUsableWorkspace(bool preferActive)
    {
        PruneDeadWorkspaces();
        if (preferActive && IsRegisteredWorkspaceAlive(activeWorkspace))
            return activeWorkspace;
        return workspaces.LastOrDefault(f => IsRegisteredWorkspaceAlive(f) && f.Visible)
            ?? workspaces.LastOrDefault(IsRegisteredWorkspaceAlive);
    }

    private bool CanCreateWorkspace(bool showMessage = true)
    {
        PruneDeadWorkspaces();
        var count = workspaces.Count(IsRegisteredWorkspaceAlive);
        if (count < SettingsStore.Current.MaxWorkspaceWindows) return true;
        if (showMessage)
        {
            MessageBox.Show(
                L10n.T($"大枠ウィンドウは最大 {SettingsStore.Current.MaxWorkspaceWindows} 枚までです。",
                       $"A maximum of {SettingsStore.Current.MaxWorkspaceWindows} workspace windows is allowed."),
                "WinSpliter", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        return false;
    }

    private MainForm CreateWorkspace(bool show, string? sessionPath = null)
    {
        var form = new MainForm();
        workspaces.Add(form);
        sessionFiles[form] = sessionPath ?? NewSessionPath();
        activeWorkspace = form;

        form.HideRequested += (_, _) => HideWorkspace(form);
        form.Activated += (_, _) => activeWorkspace = form;
        form.FormClosed += (_, _) =>
        {
            UnregisterWorkspace(form);
            SaveSessionManifest();
        };

        if (show)
            ShowWorkspace(form);

        return form;
    }


    private MainForm? CreateAndShowNewEmptyWorkspace(string reason)
    {
        PruneDeadWorkspaces();
        if (_trayCreateInProgress)
            return null;

        var now = Environment.TickCount64;
        if (reason == "TrayDoubleClick" && now - _lastTrayDoubleClickTick < 180)
            return null;

        if (!CanCreateWorkspace())
            return null;

        _trayCreateInProgress = true;
        if (reason == "TrayDoubleClick")
            _lastTrayDoubleClickTick = now;

        try
        {
            var form = CreateWorkspace(show: false);
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            var width = Math.Clamp(SettingsStore.Current.NewWindowWidth, form.MinimumSize.Width, area.Width);
            var height = Math.Clamp(SettingsStore.Current.NewWindowHeight, form.MinimumSize.Height, area.Height);

            var existing = workspaces
                .Where(f => !ReferenceEquals(f, form) && IsWorkspaceReadyForUiOperation(f))
                .Select(f => f.Bounds)
                .ToArray();
            var offset = 40;
            var x = area.Left + Math.Max(0, (area.Width - width) / 2);
            var y = area.Top + Math.Max(0, (area.Height - height) / 2);
            for (var i = 0; i < Math.Min(existing.Length, 8); i++)
            {
                x += offset;
                y += offset;
                if (x + width > area.Right || y + height > area.Bottom)
                {
                    x = area.Left + Math.Max(0, (area.Width - width) / 2);
                    y = area.Top + Math.Max(0, (area.Height - height) / 2);
                    break;
                }
            }

            form.StartPosition = FormStartPosition.Manual;
            form.Bounds = new Rectangle(x, y, width, height);
            form.Show();
            form.WindowState = FormWindowState.Normal;
            activeWorkspace = form;
            form.ShowRestoreAndActivateWorkspace(
                WorkspaceActivationReason.UserSelectedWorkspace, reason);
            SaveWorkspaceSession(form);
            SaveSessionManifest();

            AppLog.Write(LogLevel.Information,
                $"New empty workspace created: workspace={form.WorkspaceId}, reason={reason}, bounds={form.Bounds}, " +
                $"workspaceCount={workspaces.Count(IsRegisteredWorkspaceAlive)}");
            return form;
        }
        finally
        {
            _trayCreateInProgress = false;
        }
    }

    private static string NewSessionPath() =>
        Path.Combine(AppPaths.Sessions, $"workspace-{Guid.NewGuid():N}.winsplit");


    private async void StartStartupOnIdle(object? sender, EventArgs e)
    {
        Application.Idle -= StartStartupOnIdle;
        if (_startupStarted || exiting || trayResourcesDisposed)
            return;

        _startupStarted = true;
        AppLog.Write(LogLevel.Information,
            $"Startup dispatch: uiThread={Environment.CurrentManagedThreadId}, syncContext={SynchronizationContext.Current?.GetType().FullName ?? "null"}");
        try
        {
            await CompleteStartupAsync();
        }
        catch (Exception ex)
        {
            AppLog.Write(LogLevel.Error, "Startup lifecycle failed", ex);
            if (!exiting && workspaces.All(f => !IsRegisteredWorkspaceAlive(f)))
            {
                var fallback = CreateWorkspace(show: !SettingsStore.Current.StartHidden);
                SaveWorkspaceSession(fallback);
                SaveSessionManifest();
            }
        }
    }

    private void PrepareTrayMenuHandlesOnIdle(object? sender, EventArgs e)
    {
        Application.Idle -= PrepareTrayMenuHandlesOnIdle;
        if (trayResourcesDisposed || exiting) return;
        EnsureTrayMenuHandlesCreated();
        AppLog.Write(LogLevel.Debug,
            $"Tray menu handles prepared: host=0x{trayMenuHost.Handle.ToInt64():X}, leftCreated={leftMenu.IsHandleCreated}, rightCreated={rightMenu.IsHandleCreated}");
    }

    private void EnsureTrayMenuHandlesCreated()
    {
        if (!trayMenuHost.IsHandleCreated) _ = trayMenuHost.Handle;
        if (!leftMenu.IsHandleCreated) _ = leftMenu.Handle;
        if (!rightMenu.IsHandleCreated) _ = rightMenu.Handle;
    }

    private async Task CompleteStartupAsync()
    {
        if (SettingsStore.Current.ShowSplash)
        {
            using var splash = new SplashForm();
            splash.Show();
            await Task.Delay(Math.Clamp(SettingsStore.Current.SplashMilliseconds, 400, 5000));
            splash.Close();
        }

        if (SettingsStore.Current.RestoreLastGeometry && await RestoreSessionAsync())
            return;

        var defaultWorkspace = SettingsStore.Current.DefaultWorkspaceFile;
        var last = !string.IsNullOrWhiteSpace(defaultWorkspace) && File.Exists(defaultWorkspace)
            ? defaultWorkspace
            : File.Exists(AppPaths.LastSession) ? AppPaths.LastSession : SettingsStore.Current.LastGeometry;
        if (SettingsStore.Current.RestoreLastGeometry &&
            !string.IsNullOrWhiteSpace(last) && File.Exists(last))
        {
            var source = string.Equals(last, defaultWorkspace, StringComparison.OrdinalIgnoreCase)
                ? "DefaultWorkspace"
                : string.Equals(last, AppPaths.LastSession, StringComparison.OrdinalIgnoreCase)
                    ? "LastSession"
                    : "LastGeometry";
            try
            {
                var form = await RestoreSingleWorkspaceAsync(last, activate: true, source);
                if (form is not null)
                {
                    SaveWorkspaceSession(form);
                    SaveSessionManifest();
                    return;
                }
            }
            catch (Exception ex)
            {
                AppLog.Write(LogLevel.Error, $"Automatic geometry restore failed: source={source}, file={last}", ex);
            }
        }

        var initial = CreateWorkspace(show: !SettingsStore.Current.StartHidden);
        SaveWorkspaceSession(initial);
        SaveSessionManifest();
    }

    private async Task<MainForm?> RestoreSingleWorkspaceAsync(string file, bool activate, string source)
    {
        AppLog.Write(LogLevel.Information,
            $"Startup workspace restore path={file}, source={source}, activate={activate}");

        var form = CreateWorkspace(show: false, sessionPath: file);
        var completed = false;
        form.BeginSessionRestore();
        AppLog.Write(LogLevel.Information,
            $"BeginSessionRestore called=True, source={source}, file={file}, frame=0x{form.Handle.ToInt64():X}");
        try
        {
            form.Show();
            await Task.Yield();
            await form.LoadWorkspaceFromPathAsync(file);
            form.CompleteSessionRestore(activate);
            completed = true;
            AppLog.Write(LogLevel.Information,
                $"CompleteSessionRestore called=True, activate={activate}, source={source}, file={file}, " +
                $"frame=0x{form.Handle.ToInt64():X}, bounds={form.Bounds}, managed={form.ManagedWindowCount}");
            AppLog.Write(LogLevel.Information,
                $"Startup workspace ready: source={source}, file={file}, frame=0x{form.Handle.ToInt64():X}, " +
                $"bounds={form.Bounds}, managed={form.ManagedWindowCount}");
            return form;
        }
        catch
        {
            if (!completed)
                form.AbortSessionRestore();
            if (!form.IsDisposed)
            {
                form.AllowCloseAndExit();
                form.Close();
            }
            throw;
        }
    }

    private async Task<bool> RestoreSessionAsync()
    {
        if (!File.Exists(AppPaths.SessionManifest))
        {
            AppLog.Write(LogLevel.Information,
                $"Session restore unavailable: reason=ManifestMissing, manifest={AppPaths.SessionManifest}");
            return false;
        }

        SessionManifestState? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<SessionManifestState>(
                File.ReadAllText(AppPaths.SessionManifest));
        }
        catch (Exception ex)
        {
            AppLog.Write(LogLevel.Warning, "Session manifest load failed", ex);
            AppLog.Write(LogLevel.Information,
                $"Session restore unavailable: reason=ManifestJsonParseFailed, manifest={AppPaths.SessionManifest}");
            QuarantineBrokenManifest();
            return false;
        }

        if (manifest?.Workspaces is null || manifest.Workspaces.Count == 0)
        {
            AppLog.Write(LogLevel.Information,
                $"Session restore unavailable: reason=ManifestEmpty, manifest={AppPaths.SessionManifest}, totalEntries=0");
            return false;
        }

        // Restore only visible frames. A frame that was already hidden in the tray
        // must not launch Explorer/Terminal processes during startup, because those
        // processes would have no visible frame to contain them and could later
        // participate in foreground/Z-order contention.
        var defaultFile = SettingsStore.Current.DefaultWorkspaceFile;
        var uniqueEntries = manifest.Workspaces
            .Where(entry => entry.Visible &&
                            !string.IsNullOrWhiteSpace(entry.FileName) &&
                            File.Exists(entry.FileName))
            .GroupBy(entry => Path.GetFullPath(entry.FileName), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();

        SessionWorkspaceState? defaultEntry = null;
        if (!string.IsNullOrWhiteSpace(defaultFile))
        {
            defaultEntry = uniqueEntries.FirstOrDefault(entry =>
                string.Equals(Path.GetFullPath(entry.FileName), Path.GetFullPath(defaultFile), StringComparison.OrdinalIgnoreCase));
        }

        var entries = uniqueEntries
            .Where(entry => !ReferenceEquals(entry, defaultEntry))
            .Take(defaultEntry is null
                ? SettingsStore.Current.MaxWorkspaceWindows
                : Math.Max(0, SettingsStore.Current.MaxWorkspaceWindows - 1))
            .ToList();
        if (defaultEntry is not null)
            entries.Add(defaultEntry); // restored last, therefore activated last


        if (entries.Count == 0)
        {
            AppLog.Write(LogLevel.Information,
                $"Session restore unavailable: reason=NoValidVisibleEntries, manifest={AppPaths.SessionManifest}, " +
                $"totalEntries={manifest.Workspaces.Count}, visibleEntries={manifest.Workspaces.Count(e => e.Visible)}, " +
                $"existingFiles={uniqueEntries.Count}, max={SettingsStore.Current.MaxWorkspaceWindows}");
            return false;
        }

        var restoredForms = new List<MainForm>();
        AppLog.Write(LogLevel.Information,
            $"Session restore start: entryCount={entries.Count}, files=[{string.Join(", ", entries.Select(e => e.FileName))}]");

        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            var activate = index == entries.Count - 1;
            AppLog.Write(LogLevel.Information,
                $"Session restore workspace begin: index={index}, activate={activate}, file={entry.FileName}");
            try
            {
                var form = await RestoreSingleWorkspaceAsync(entry.FileName, activate, "SessionManifest");
                if (form is not null)
                    restoredForms.Add(form);
            }
            catch (Exception ex)
            {
                AppLog.Write(LogLevel.Error, $"Workspace session restore failed: {entry.FileName}", ex);
            }
        }

        if (restoredForms.Count == 0)
        {
            AppLog.Write(LogLevel.Information,
                $"Session restore unavailable: reason=AllWorkspaceRestoresFailed, manifest={AppPaths.SessionManifest}, requested={entries.Count}");
            QuarantineBrokenManifest();
            return false;
        }

        activeWorkspace = restoredForms[^1];
        foreach (var form in restoredForms)
            SaveWorkspaceSession(form);
        SaveSessionManifest();
        return true;
    }

    private static void QuarantineBrokenManifest()
    {
        try
        {
            if (!File.Exists(AppPaths.SessionManifest)) return;
            var backup = AppPaths.SessionManifest + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            File.Move(AppPaths.SessionManifest, backup, overwrite: true);
        }
        catch { }
    }

    private ContextMenuStrip CreateTrayMenu()
    {
        var menu = new ContextMenuStrip
        {
            BackColor = Color.FromArgb(36, 36, 40),
            ForeColor = Color.White,
            Renderer = new DarkMenuRenderer(),
            ShowImageMargin = false,
            AutoClose = true
        };
        return menu;
    }

    private void PopulateRightMenu(ContextMenuStrip menu)
    {
        menu.SuspendLayout();
        menu.Items.Clear();

        var title = Item(L10n.T("WinSpliter 右クリックメニュー", "WinSpliter Right-click Menu"), null);
        title.Enabled = false;

        var newWorkspace = Item(L10n.T("新しい大枠ウィンドウ", "New Workspace Window"),
            (_, _) => CreateAndShowNewEmptyWorkspace("RightMenu"));
        var geometryList = Item(L10n.T("ジオメトリ一覧", "Geometry List"), (_, _) => ShowGeometryListDialog());
        var geometry = Item(L10n.T("ジオメトリ呼出", "Recall Geometry"), null);
        PopulateGeometrySubMenu(geometry);

        var saveActive = Item(L10n.T("ActiveWindow保存", "Save Active Window"), (_, _) => SaveNamed());
        var defaultActive = Item(L10n.T("ActiveWindowをデフォルト", "Set Active Window as Default"), (_, _) => SetActiveWorkspaceAsDefault());
        var settings = Item(L10n.T("設定", "Settings"), (_, _) => ShowSettings());
        var about = Item(L10n.T("このアプリについて", "About WinSpliter"), (_, _) => ShowAbout());
        var help = Item(L10n.T("Help", "Help"), null);
        help.DropDownItems.Add(Item(L10n.T("このアプリのショートカット一覧", "Keyboard Shortcuts"),
            (_, _) => ShowHelp(HelpTopic.Shortcuts)));
        help.DropDownItems.Add(Item(L10n.T("このアプリでできること", "What WinSpliter Can Do"),
            (_, _) => ShowHelp(HelpTopic.Features)));
        help.DropDownItems.Add(Item(L10n.T("このアプリの仕様", "Application Specifications"),
            (_, _) => ShowHelp(HelpTopic.Specifications)));
        var exit = Item(L10n.T("終了", "Exit"), (_, _) => ExitApp());

        menu.Items.AddRange([
            title,
            new ToolStripSeparator(),
            newWorkspace,
            new ToolStripSeparator(),
            geometryList,
            new ToolStripSeparator(),
            geometry,
            saveActive,
            defaultActive,
            new ToolStripSeparator(),
            settings,
            new ToolStripSeparator(),
            about,
            help,
            new ToolStripSeparator(),
            exit
        ]);
        menu.ResumeLayout(true);
    }

    private void PopulateGeometrySubMenu(ToolStripMenuItem parent)
    {
        parent.DropDownItems.Clear();
        var files = Directory.EnumerateFiles(AppPaths.Geometries, "*.winsplit")
            .Where(path => !string.Equals(
                Path.GetFullPath(path),
                Path.GetFullPath(AppPaths.LastSession),
                StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(File.GetLastWriteTime)
            .ToList();

        if (files.Count == 0)
        {
            var empty = Item(L10n.T("保存されたジオメトリはありません", "No saved geometries"), null);
            empty.Enabled = false;
            parent.DropDownItems.Add(empty);
            return;
        }

        for (var index = 0; index < files.Count; index++)
        {
            var file = files[index];
            var number = index + 1;
            var item = Item($"{number}. {Path.GetFileNameWithoutExtension(file)}", async (_, _) =>
            {
                if (!CanCreateWorkspace()) return;
                var form = await RestoreSingleWorkspaceAsync(file, activate: true, "TrayGeometry");
                if (form is null) return;
                SaveWorkspaceSession(form);
                SaveSessionManifest();
            });
            parent.DropDownItems.Add(item);
        }
    }

    private static ToolStripMenuItem Item(string text, EventHandler? click)
    {
        var item = new ToolStripMenuItem(text)
        {
            ForeColor = Color.White,
            BackColor = Color.FromArgb(36, 36, 40)
        };
        if (click is not null) item.Click += click;
        return item;
    }

    private void TrayMouseClick(object? sender, MouseEventArgs e)
    {
        long tick = Environment.TickCount64;
        bool visibleBefore = leftMenu.Visible || rightMenu.Visible;

        if (e.Button == MouseButtons.Left)
        {
            if (tick - _lastTrayDoubleClickTick < 180)
            {
                AppLog.Write(LogLevel.Debug,
                    $"Tray input: event=MouseClick, button=Left, tick={tick}, menuVisibleBefore={visibleBefore}, " +
                    $"action=SuppressDuplicateAfterDoubleClick, menuVisibleAfter={leftMenu.Visible || rightMenu.Visible}");
                return;
            }
            ShowWorkspaceListMenu();
            AppLog.Write(LogLevel.Information,
                $"Tray input: event=MouseClick, button=Left, tick={tick}, menuVisibleBefore={visibleBefore}, " +
                $"action=ShowList, menuVisibleAfter={leftMenu.Visible}");
            return;
        }

        if (e.Button == MouseButtons.Right)
        {
            AppLog.Write(LogLevel.Information,
                $"Tray right click received: tick={tick}, hostCreated={trayMenuHost.IsHandleCreated}, " +
                $"rightMenuHandleCreated={rightMenu.IsHandleCreated}, rightMenuVisibleBefore={rightMenu.Visible}");
            ShowTrayMenu(rightMenu, TrayMenuSide.Right);
        }
    }

    private void TrayMouseDoubleClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || exiting) return;

        long tick = Environment.TickCount64;
        bool visibleBefore = leftMenu.Visible || rightMenu.Visible;
        leftMenu.Close(ToolStripDropDownCloseReason.AppClicked);
        rightMenu.Close(ToolStripDropDownCloseReason.AppClicked);

        var countBefore = workspaces.Count(IsRegisteredWorkspaceAlive);
        var form = CreateAndShowNewEmptyWorkspace("TrayDoubleClick");
        AppLog.Write(LogLevel.Information,
            $"Tray input: event=MouseDoubleClick, button=Left, tick={tick}, menuVisibleBefore={visibleBefore}, " +
            $"action=CreateWorkspace, menuVisibleAfter={leftMenu.Visible || rightMenu.Visible}, " +
            $"workspaceCountBefore={countBefore}, created={form is not null}, " +
            $"workspace={(form is null ? "<none>" : form.WorkspaceId)}, " +
            $"workspaceCountAfter={workspaces.Count(IsRegisteredWorkspaceAlive)}");
    }

    private enum TrayMenuSide { Left, Right }

    private void ShowWorkspaceListMenu() => ShowTrayMenu(leftMenu, TrayMenuSide.Left);

    private void ShowTrayMenu(ContextMenuStrip menu, TrayMenuSide side)
    {
        if (menu.IsDisposed || exiting) return;
        EnsureTrayMenuHandlesCreated();

        var other = side == TrayMenuSide.Left ? rightMenu : leftMenu;
        other.Close(ToolStripDropDownCloseReason.AppClicked);
        menu.Close(ToolStripDropDownCloseReason.AppClicked);

        if (side == TrayMenuSide.Right)
        {
            PopulateRightMenu(menu);
            AppLog.Write(LogLevel.Information, $"Tray right menu prepared: itemCount={menu.Items.Count}");
        }
        else
        {
            PopulateLeftMenu(menu);
        }

        var anchor = Cursor.Position;
        trayMenuHost.Location = anchor;
        if (!trayMenuHost.Visible) trayMenuHost.Show();
        NativeMethods.SetForegroundWindow(trayMenuHost.Handle);
        menu.Show(trayMenuHost, Point.Empty, ToolStripDropDownDirection.AboveLeft);

        if (side == TrayMenuSide.Right)
        {
            AppLog.Write(LogLevel.Information,
                $"Tray right menu show: showCalled=True, visibleAfter={menu.Visible}, " +
                $"foregroundHwnd=0x{NativeMethods.GetForegroundWindow().ToInt64():X}, hostHwnd=0x{trayMenuHost.Handle.ToInt64():X}");
        }
        else
        {
            AppLog.Write(LogLevel.Debug,
                $"Tray menu show result: hostHandle=0x{trayMenuHost.Handle.ToInt64():X}, hostVisible={trayMenuHost.Visible}, " +
                $"leftMenuVisible={leftMenu.Visible}, anchor={anchor}");
        }
    }

    private void PopulateLeftMenu(ContextMenuStrip menu)
    {
        if (menu.IsDisposed) return;
        PruneDeadWorkspaces();

        menu.SuspendLayout();
        menu.Items.Clear();
        var title = Item("WinSpliter Left Menu", null);
        title.Enabled = false;
        menu.Items.Add(title);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item(L10n.T("ウィンド一覧", "Window List"), (_, _) => ShowWindowListDialog()));
        menu.Items.Add(new ToolStripSeparator());

        var frames = workspaces
            .Where(IsWorkspaceReadyForUiOperation)
            .ToList();

        if (frames.Count == 0)
        {
            var empty = Item(L10n.T("大枠ウィンドウはありません", "No workspace windows"), null);
            empty.Enabled = false;
            menu.Items.Add(empty);
        }
        else
        {
            for (var index = 0; index < frames.Count; index++)
            {
                var form = frames[index];
                var status = form.Visible
                    ? form.WindowState == FormWindowState.Minimized
                        ? L10n.T("最小化", "Minimized")
                        : L10n.T("表示中", "Visible")
                    : L10n.T("非表示", "Hidden");
                var label = form.GetWorkspaceMenuLabel();
                var item = Item($"{index + 1}. [{status}] {label}", (_, _) => ShowWorkspace(form));
                menu.Items.Add(item);
            }
        }

        menu.ResumeLayout(true);
    }

    private void ShowWindowListDialog()
    {
        PruneDeadWorkspaces();
        var frames = workspaces.Where(IsWorkspaceReadyForUiOperation).ToList();
        using var dialog = new TrayListDialog<MainForm>(
            L10n.T("ウィンド一覧", "Window List"), frames,
            form =>
            {
                var status = form.Visible
                    ? form.WindowState == FormWindowState.Minimized ? L10n.T("最小化", "Minimized") : L10n.T("表示中", "Visible")
                    : L10n.T("非表示", "Hidden");
                return $"[{status}] {form.GetWorkspaceMenuLabel()}";
            },
            CloseWorkspaceFrame);
        var anchor = Cursor.Position;
        dialog.Shown += (_, _) => dialog.PositionAboveTray(anchor, growLeft: true);
        var owner = CurrentWorkspace();
        if (owner is null) dialog.ShowDialog();
        else owner.ShowModal(dialog, global::WinSpliter.MainForm.DialogPlacement.PreserveDialogPosition, anchor);
    }

    private void ShowGeometryListDialog()
    {
        var files = Directory.EnumerateFiles(AppPaths.Geometries, "*.winsplit")
            .Where(path => !string.Equals(Path.GetFullPath(path), Path.GetFullPath(AppPaths.LastSession), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(File.GetLastWriteTime)
            .ToList();
        using var dialog = new TrayListDialog<string>(
            L10n.T("ジオメトリ一覧", "Geometry List"), files,
            file => Path.GetFileNameWithoutExtension(file),
            DeleteGeometry,
            RenameGeometry);
        var anchor = Cursor.Position;
        dialog.Shown += (_, _) => dialog.PositionAboveTray(anchor, growLeft: false);
        var owner = CurrentWorkspace();
        if (owner is null) dialog.ShowDialog();
        else owner.ShowModal(dialog, global::WinSpliter.MainForm.DialogPlacement.PreserveDialogPosition, anchor);
    }

    private void CloseWorkspaceFrame(MainForm form)
    {
        if (!IsWorkspaceReadyForUiOperation(form)) return;
        SaveWorkspaceSession(form);
        var workspaceId = form.WorkspaceId;
        WorkspaceZOrderManager.CancelPending(form);
        form.CloseAllManagedWindowsForApplicationExit();
        form.AllowCloseAndExit();
        AppLog.Write(LogLevel.Information, $"Workspace close requested: workspace={workspaceId}");
    }

    private string? RenameGeometry(IWin32Window owner, string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var oldName = Path.GetFileNameWithoutExtension(file);
            var requested = PromptDialog.Show(
                owner,
                L10n.T("ジオメトリ名の変更", "Rename Geometry"),
                L10n.T("新しい名前", "New name"),
                oldName);
            if (string.IsNullOrWhiteSpace(requested)) return null;

            var invalid = Path.GetInvalidFileNameChars();
            var newName = new string(requested.Trim().Where(ch => !invalid.Contains(ch)).ToArray()).Trim();
            if (string.IsNullOrWhiteSpace(newName))
            {
                MessageBox.Show(L10n.T("有効な名前を入力してください。", "Enter a valid name."),
                    L10n.T("名前変更", "Rename"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }
            if (string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase)) return file;

            var newPath = Path.Combine(Path.GetDirectoryName(file)!, newName + Path.GetExtension(file));
            if (File.Exists(newPath))
            {
                MessageBox.Show(L10n.T("同じ名前のジオメトリが既に存在します。", "A geometry with the same name already exists."),
                    L10n.T("名前変更", "Rename"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }

            WorkspaceState? state = null;
            try { state = JsonSerializer.Deserialize<WorkspaceState>(File.ReadAllText(file)); }
            catch (Exception ex) { AppLog.Write(LogLevel.Warning, "Geometry JSON name update skipped", ex); }
            if (state is not null)
            {
                state.Name = newName;
                var temp = file + ".rename.tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(temp, newPath);
                File.Delete(file);
            }
            else
            {
                File.Move(file, newPath);
            }

            if (string.Equals(SettingsStore.Current.LastGeometry, file, StringComparison.OrdinalIgnoreCase))
                SettingsStore.Current.LastGeometry = newPath;
            if (string.Equals(SettingsStore.Current.DefaultWorkspaceFile, file, StringComparison.OrdinalIgnoreCase))
                SettingsStore.Current.DefaultWorkspaceFile = newPath;
            SettingsStore.Save();

            foreach (var form in workspaces.Where(IsWorkspaceReadyForUiOperation))
                form.ApplyRenamedGeometryName(oldName, newName);

            AppLog.Write(LogLevel.Information, $"Geometry renamed: {file} -> {newPath}");
            return newPath;
        }
        catch (Exception ex)
        {
            AppLog.Write(LogLevel.Error, "Geometry rename failed", ex);
            MessageBox.Show(ex.Message, L10n.T("名前変更エラー", "Rename Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            return null;
        }
    }

    private void DeleteGeometry(string file)
    {
        try
        {
            if (File.Exists(file)) File.Delete(file);
            if (string.Equals(SettingsStore.Current.LastGeometry, file, StringComparison.OrdinalIgnoreCase))
                SettingsStore.Current.LastGeometry = null;
            if (string.Equals(SettingsStore.Current.DefaultWorkspaceFile, file, StringComparison.OrdinalIgnoreCase))
                SettingsStore.Current.DefaultWorkspaceFile = null;
            SettingsStore.Save();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, L10n.T("削除エラー", "Delete Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SetActiveWorkspaceAsDefault()
    {
        var form = CurrentWorkspace();
        if (form is null) return;
        ShowWorkspace(form);
        SaveWorkspaceSession(form);
        if (sessionFiles.TryGetValue(form, out var path))
        {
            SettingsStore.Current.DefaultWorkspaceFile = path;
            SettingsStore.Save();
            AppLog.Write(LogLevel.Information, $"Default workspace set: {path}");
        }
    }

    private MainForm? CurrentWorkspace()
    {
        PruneDeadWorkspaces();
        var foreground = NativeMethods.GetForegroundWindow();
        var matching = workspaces.FirstOrDefault(form =>
            IsWorkspaceReadyForUiOperation(form) && form.OwnsWindow(foreground));
        if (matching is not null)
        {
            activeWorkspace = matching;
            return matching;
        }

        if (IsWorkspaceReadyForUiOperation(activeWorkspace)) return activeWorkspace;
        return workspaces.LastOrDefault(f => IsWorkspaceReadyForUiOperation(f) && f.Visible)
            ?? workspaces.LastOrDefault(IsWorkspaceReadyForUiOperation);
    }

    private void SaveNamed()
    {
        var form = CurrentWorkspace();
        if (form is null)
        {
            form = CreateWorkspace(show: true);
        }
        else
        {
            ShowWorkspace(form);
        }

        var name = PromptDialog.Show(form, L10n.T("ジオメトリ保存", "Save Geometry"),
            L10n.T("名前", "Name"), DateTime.Now.ToString("yyyyMMdd_HHmm"));
        if (string.IsNullOrWhiteSpace(name)) return;
        var safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var path = Path.Combine(AppPaths.Geometries, safe + ".winsplit");
        form.SaveWorkspaceToPath(path);
        SettingsStore.Current.LastGeometry = path;
        SettingsStore.Save();
        SaveWorkspaceSession(form);
        SaveSessionManifest();
    }

    private void ShowSettings()
    {
        var owner = CurrentWorkspace();
        var anchor = Cursor.Position;
        using var form = new SettingsForm(anchor);
        var result = owner is null
            ? form.ShowDialog()
            : owner.ShowModal(form, global::WinSpliter.MainForm.DialogPlacement.AboveTrayAnchor, anchor);
        if (result == DialogResult.OK)
        {
            PopulateRightMenu(rightMenu);
            PopulateLeftMenu(leftMenu);
            foreach (var workspace in workspaces.Where(IsWorkspaceReadyForUiOperation))
                workspace.ApplyLanguage();
        }
    }

    private void ShowAbout()
    {
        var owner = CurrentWorkspace();
        using var form = new AboutForm();
        if (owner is null)
            form.ShowDialog();
        else
            owner.ShowModal(form, global::WinSpliter.MainForm.DialogPlacement.CenterOwner);
    }

    private void ShowHelp(HelpTopic topic)
    {
        var owner = CurrentWorkspace();
        using var form = new HelpForm(topic);
        if (owner is null)
            form.ShowDialog();
        else
            owner.ShowModal(form, global::WinSpliter.MainForm.DialogPlacement.CenterOwner);
    }

    private void ShowAndActivateExistingWorkspace(
        MainForm form,
        WorkspaceActivationReason reason,
        bool fromTrayDoubleClick = false)
    {
        if (!IsRegisteredWorkspaceAlive(form))
        {
            AppLog.Write(LogLevel.Debug,
                $"Delayed workspace request ignored: workspace={form?.WorkspaceId}, reason={reason}, " +
                $"disposed={form?.IsDisposed}, disposing={form?.Disposing}, handleCreated={form?.IsHandleCreated}, moveToken={form?.InteractiveMoveToken}");
            return;
        }

        if (!form.IsHandleCreated)
            form.Show();

        if (!IsWorkspaceReadyForUiOperation(form))
        {
            AppLog.Write(LogLevel.Debug,
                $"Delayed workspace request ignored after Show: workspace={form.WorkspaceId}, reason={reason}, " +
                $"disposed={form.IsDisposed}, disposing={form.Disposing}, handleCreated={form.IsHandleCreated}, moveToken={form.InteractiveMoveToken}");
            return;
        }

        activeWorkspace = form;
        if (fromTrayDoubleClick)
            form.BeginTrayActivationGuard();
        form.ShowRestoreAndActivateWorkspace(reason, fromTrayDoubleClick ? "TrayDoubleClick" : "WorkspaceSelection");
    }

    private void ShowWorkspace(MainForm form) =>
        ShowAndActivateExistingWorkspace(form, WorkspaceActivationReason.UserSelectedWorkspace);

    private void ShowAllWorkspaces()
    {
        PruneDeadWorkspaces();
        if (workspaces.Count == 0)
        {
            CreateWorkspace(show: true);
            return;
        }

        foreach (var form in workspaces.Where(IsWorkspaceReadyForUiOperation))
            ShowWorkspace(form);
    }

    private void HideWorkspace(MainForm form, bool save = true)
    {
        if (!IsWorkspaceReadyForUiOperation(form)) return;
        if (save) SaveWorkspaceSession(form);
        form.HideDockedWindows();
        form.Hide();
        SaveSessionManifest();
    }

    private void SaveWorkspaceSession(MainForm form)
    {
        if (!IsWorkspaceReadyForUiOperation(form)) return;
        try
        {
            if (!sessionFiles.TryGetValue(form, out var path))
            {
                path = NewSessionPath();
                sessionFiles[form] = path;
            }
            form.SaveWorkspaceToPath(path, updateGeometryName: false);
        }
        catch (Exception ex)
        {
            AppLog.Write(LogLevel.Warning, "Workspace session save failed", ex);
        }
    }

    private void SaveSessionManifest()
    {
        try
        {
            PruneDeadWorkspaces();
            AppPaths.Ensure();
            var state = new SessionManifestState
            {
                Workspaces = workspaces
                    .Where(f => IsRegisteredWorkspaceAlive(f) && sessionFiles.ContainsKey(f))
                    .Select(f => new SessionWorkspaceState
                    {
                        FileName = sessionFiles[f],
                        Visible = f.Visible
                    })
                    .ToList()
            };
            File.WriteAllText(AppPaths.SessionManifest,
                JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            AppLog.Write(LogLevel.Warning, "Session manifest save failed", ex);
        }
    }

    private void SaveAllSessions()
    {
        foreach (var form in workspaces.Where(IsWorkspaceReadyForUiOperation).ToArray())
            SaveWorkspaceSession(form);
        SaveSessionManifest();
    }

    private void ExitApp()
    {
        if (exiting) return;
        exiting = true;
        SaveAllSessions();

        DisposeTrayResources();

        foreach (var form in workspaces.Where(IsWorkspaceReadyForUiOperation).ToArray())
            form.CloseAllManagedWindowsForApplicationExit();

        foreach (var form in workspaces.Where(IsWorkspaceReadyForUiOperation).ToArray())
            form.AllowCloseAndExit();

        AppLog.Write(LogLevel.Information, "Application exit");
        ExitThread();
    }

    private void DisposeTrayResources()
    {
        if (trayResourcesDisposed) return;
        trayResourcesDisposed = true;

        try { leftMenu.Close(); } catch { }
        try { rightMenu.Close(); } catch { }
        try { tray.Visible = false; } catch { }
        try { tray.Dispose(); } catch { }
        try { leftMenu.Dispose(); } catch { }
        try { rightMenu.Dispose(); } catch { }
        try { trayMenuHost.Dispose(); } catch { }
        try { trayIcon.Dispose(); } catch { }
    }

    protected override void ExitThreadCore()
    {
        DisposeTrayResources();
        foreach (var form in workspaces.Where(IsWorkspaceReadyForUiOperation).ToArray())
            form.Dispose();
        base.ExitThreadCore();
    }

    private static void LogTrayMenu(
        string phase,
        string side,
        ContextMenuStrip menu,
        ToolStripDropDownCloseReason? closeReason)
    {
        AppLog.Write(LogLevel.Information,
            $"Tray menu {phase}: side={side}, foregroundHwnd=0x{NativeMethods.GetForegroundWindow().ToInt64():X}, " +
            $"hostHwnd=0x{(menu.SourceControl?.Handle ?? IntPtr.Zero).ToInt64():X}, closeReason={closeReason?.ToString() ?? "none"}");
    }

    private sealed class TrayMenuHostForm : Form
    {
        protected override CreateParams CreateParams
        {
            get
            {
                const int WS_EX_TOOLWINDOW = 0x00000080;
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        public TrayMenuHostForm()
        {
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            ControlBox = false;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(1, 1);
            Opacity = 0.01;
        }
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new TrayColors()) { }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled
                ? Color.FromArgb(155, 155, 160)
                : e.Item.Selected ? Color.Black : Color.White;
            base.OnRenderItemText(e);
        }
    }

    private sealed class TrayColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Color.FromArgb(36, 36, 40);
        public override Color MenuItemSelected => Color.FromArgb(196, 224, 255);
        public override Color MenuItemBorder => Color.FromArgb(80, 145, 210);
        public override Color ImageMarginGradientBegin => Color.FromArgb(36, 36, 40);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(36, 36, 40);
        public override Color ImageMarginGradientEnd => Color.FromArgb(36, 36, 40);
    }
}
