using System.Collections.Concurrent;

namespace WinSpliter;

internal enum WorkspaceActivationReason
{
    UserSelectedWorkspace,
    ManagedWindowForeground,
    MainFrameActivated,
    SessionRestoreCompleted,
    InteractiveMoveCompleted,
    CrossMonitorMoveCompleted,
    DialogClosed,
    PaneMenuClosed,
    VerificationOnly
}

/// <summary>
/// Process-wide coordinator for all WinSpliter workspace frames and their managed
/// top-level windows. The desktop may contain arbitrary unrelated/helper HWNDs;
/// only the projection made from WinSpliter-owned frame/managed HWNDs is ordered.
/// </summary>
internal static class WorkspaceZOrderManager
{
    private sealed class WorkspaceEntry
    {
        public required Guid Id { get; init; }
        public required WeakReference<MainForm> Form { get; init; }
        public long ActivationSerial { get; set; }
    }

    private sealed record ProjectionItem(Guid WorkspaceId, IntPtr Hwnd, bool IsFrame, bool IsBacking, int PaneIndex);

    private sealed record PendingWorkspaceRequest(
        Guid Id,
        WorkspaceActivationReason Reason,
        long Generation,
        bool ActivateFrame,
        int Priority,
        long Sequence);

    private static readonly object Gate = new();
    private static readonly Dictionary<Guid, WorkspaceEntry> Entries = [];
    private static Guid? ActiveWorkspaceId;
    private static long Generation;
    private static long ActivationSerial;
    private static bool TransactionInProgress;
    private static readonly Dictionary<Guid, PendingWorkspaceRequest> PendingRequests = [];
    private static bool DispatchPending;
    private static long RequestSequence;

    public static void Register(MainForm form)
    {
        lock (Gate)
        {
            Entries[form.WorkspaceId] = new WorkspaceEntry
            {
                Id = form.WorkspaceId,
                Form = new WeakReference<MainForm>(form),
                ActivationSerial = 0
            };
            CleanupLocked();
        }
    }

    public static void Unregister(MainForm form)
    {
        lock (Gate)
        {
            Entries.Remove(form.WorkspaceId);
            if (ActiveWorkspaceId == form.WorkspaceId)
                ActiveWorkspaceId = null;
            PendingRequests.Remove(form.WorkspaceId);
        }
    }


    public static int RegisteredCount
    {
        get { lock (Gate) { CleanupLocked(); return Entries.Count; } }
    }

    public static bool IsRegistered(MainForm form)
    {
        lock (Gate)
        {
            CleanupLocked();
            return Entries.TryGetValue(form.WorkspaceId, out var entry) &&
                   entry.Form.TryGetTarget(out var target) && ReferenceEquals(target, form);
        }
    }

    public static void PruneDeadWorkspaces()
    {
        lock (Gate) CleanupLocked();
    }

    public static void CancelPending(MainForm form)
    {
        lock (Gate)
            PendingRequests.Remove(form.WorkspaceId);
    }

    public static bool IsActive(MainForm form)
    {
        lock (Gate)
            return ActiveWorkspaceId == form.WorkspaceId;
    }

    public static long CurrentGeneration(MainForm form)
    {
        lock (Gate)
            return ActiveWorkspaceId == form.WorkspaceId ? Generation : 0;
    }

    public static MainForm? FindWorkspaceForWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;
        lock (Gate)
        {
            CleanupLocked();
            foreach (var entry in Entries.Values)
            {
                if (!entry.Form.TryGetTarget(out var form) || !IsUsable(form))
                    continue;
                if (form.OwnsWorkspaceMajorWindow(hwnd))
                    return form;
            }
        }
        return null;
    }

    private static int PriorityFor(WorkspaceActivationReason reason) => reason switch
    {
        WorkspaceActivationReason.SessionRestoreCompleted => 400,
        WorkspaceActivationReason.InteractiveMoveCompleted or WorkspaceActivationReason.CrossMonitorMoveCompleted => 300,
        WorkspaceActivationReason.UserSelectedWorkspace => 250,
        WorkspaceActivationReason.ManagedWindowForeground or WorkspaceActivationReason.MainFrameActivated => 200,
        _ => 100
    };

    private static bool IsUsable(MainForm? form) =>
        form is not null && !form.IsDisposed && !form.Disposing &&
        !form.IsClosingForApplicationExit && form.IsHandleCreated;

    public static void RequestActivate(MainForm form, WorkspaceActivationReason reason, bool activateFrame)
    {
        if (!IsUsable(form) || !form.CanAcceptWorkspaceActivation)
        {
            AppLog.Write(LogLevel.Debug,
                $"Delayed workspace request ignored: workspace={form?.WorkspaceId}, reason={reason}, " +
                $"disposed={form?.IsDisposed}, disposing={form?.Disposing}, handleCreated={form?.IsHandleCreated}, moveToken={form?.InteractiveMoveToken}");
            return;
        }

        if (form.IsInteractiveMoveOrResize && reason is not WorkspaceActivationReason.InteractiveMoveCompleted
            and not WorkspaceActivationReason.CrossMonitorMoveCompleted)
            return;

        long requestGeneration;
        bool coalesced;
        lock (Gate)
        {
            CleanupLocked();
            if (!Entries.ContainsKey(form.WorkspaceId))
                Register(form);

            var changingWorkspace = ActiveWorkspaceId != form.WorkspaceId;
            if (changingWorkspace)
            {
                ActiveWorkspaceId = form.WorkspaceId;
                Generation++;
                Entries[form.WorkspaceId].ActivationSerial = ++ActivationSerial;
            }
            requestGeneration = Generation;
            var request = new PendingWorkspaceRequest(
                form.WorkspaceId, reason, requestGeneration, activateFrame,
                PriorityFor(reason), ++RequestSequence);
            coalesced = PendingRequests.TryGetValue(form.WorkspaceId, out var existing);
            if (!coalesced || request.Priority > existing!.Priority ||
                (request.Priority == existing.Priority && request.Sequence > existing.Sequence))
                PendingRequests[form.WorkspaceId] = request;

            if (DispatchPending)
            {
                AppLog.Write(LogLevel.Information,
                    $"Workspace activation request: workspace={form.WorkspaceId}, reason={reason}, " +
                    $"currentActive={ActiveWorkspaceId}, generation={requestGeneration}, coalesced=True");
                return;
            }
            DispatchPending = true;
        }

        AppLog.Write(LogLevel.Information,
            $"Workspace activation request: workspace={form.WorkspaceId}, reason={reason}, " +
            $"currentActive={ActiveWorkspaceId}, generation={requestGeneration}, coalesced={coalesced}");

        if (activateFrame)
            form.PrepareFrameForWorkspaceActivation();

        SafePost(form, ProcessPendingRequest, reason);
    }

    public static bool CompleteInteractiveMove(
        MainForm form,
        long moveToken,
        WorkspaceActivationReason reason)
    {
        if (!IsUsable(form) || form.InteractiveMoveToken != moveToken || !IsActive(form))
        {
            AppLog.Write(LogLevel.Debug,
                $"Delayed workspace request ignored: workspace={form.WorkspaceId}, reason={reason}, " +
                $"disposed={form.IsDisposed}, disposing={form.Disposing}, handleCreated={form.IsHandleCreated}, moveToken={moveToken}");
            return false;
        }

        lock (Gate)
        {
            if (TransactionInProgress)
            {
                RequestActivate(form, reason, activateFrame: false);
                return false;
            }
            TransactionInProgress = true;
        }
        try
        {
            return ActivateGroupTransaction(form, reason, CurrentGeneration(form));
        }
        finally
        {
            lock (Gate) TransactionInProgress = false;
            ScheduleNextPending();
        }
    }

    public static void VerifyAfterLocalOperation(MainForm form, WorkspaceActivationReason reason)
    {
        if (!IsActive(form) || !IsUsable(form))
            return;
        var internalFailures = form.CountWorkspaceInternalBehindFailures();
        if (internalFailures == 0)
            return;
        RequestActivate(form, reason, activateFrame: false);
    }

    private static void SafePost(MainForm form, Action action, WorkspaceActivationReason reason)
    {
        if (!IsUsable(form)) return;
        try
        {
            form.BeginInvoke((Action)(() =>
            {
                if (!IsUsable(form))
                {
                    AppLog.Write(LogLevel.Debug,
                        $"Delayed workspace request ignored: workspace={form.WorkspaceId}, reason={reason}, " +
                        $"disposed={form.IsDisposed}, disposing={form.Disposing}, handleCreated={form.IsHandleCreated}, moveToken={form.InteractiveMoveToken}");
                    return;
                }
                action();
            }));
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    private static PendingWorkspaceRequest? TakeNextPendingLocked()
    {
        CleanupLocked();
        if (PendingRequests.Count == 0) return null;
        var request = PendingRequests.Values
            .OrderByDescending(r => r.Priority)
            .ThenBy(r => r.Sequence)
            .First();
        PendingRequests.Remove(request.Id);
        return request;
    }

    private static void ProcessPendingRequest()
    {
        PendingWorkspaceRequest? request;
        lock (Gate)
        {
            DispatchPending = false;
            if (TransactionInProgress) return;
            request = TakeNextPendingLocked();
            if (request is null) return;
            TransactionInProgress = true;
        }

        try
        {
            if (!TryGetForm(request.Id, out var activeForm) || !IsUsable(activeForm))
                return;

            lock (Gate)
            {
                var isMoveCompletion = request.Reason is WorkspaceActivationReason.InteractiveMoveCompleted
                    or WorkspaceActivationReason.CrossMonitorMoveCompleted;
                if (!isMoveCompletion &&
                    (ActiveWorkspaceId != request.Id || Generation != request.Generation))
                {
                    AppLog.Write(LogLevel.Information,
                        $"Z repair skipped: reason=StaleWorkspaceGeneration, workspace={request.Id}, " +
                        $"generation={request.Generation}, current={Generation}");
                    return;
                }
                if (isMoveCompletion && ActiveWorkspaceId != request.Id)
                    return;
            }

            ActivateGroupTransaction(activeForm, request.Reason, request.Generation);
        }
        finally
        {
            lock (Gate) TransactionInProgress = false;
            ScheduleNextPending();
        }
    }

    private static void ScheduleNextPending()
    {
        MainForm? target = null;
        WorkspaceActivationReason reason = WorkspaceActivationReason.VerificationOnly;
        lock (Gate)
        {
            if (DispatchPending || TransactionInProgress || PendingRequests.Count == 0) return;
            var next = PendingRequests.Values
                .OrderByDescending(r => r.Priority)
                .ThenBy(r => r.Sequence)
                .First();
            if (!TryGetFormLocked(next.Id, out target))
            {
                PendingRequests.Remove(next.Id);
                return;
            }
            reason = next.Reason;
            DispatchPending = true;
        }
        SafePost(target!, ProcessPendingRequest, reason);
    }

    private static bool ActivateGroupTransaction(MainForm activeForm, WorkspaceActivationReason reason, long generation)
    {
        var before = BuildProjectionSnapshot();
        AppLog.Write(LogLevel.Information,
            $"Workspace projection before: projection={FormatProjection(before.Projection)}, " +
            $"mixed={IsProjectionMixed(before.Projection)}, transitions={CountTransitions(before.Projection)}");

        var activeHandles = activeForm.GetWorkspaceMajorHandlesInVisualOrder();
        if (activeHandles.Length == 0)
            return false;

        const uint flags = NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE |
                           NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW;
        var results = new List<string>();
        var apiSuccess = true;

        // Place the selected workspace as one logical block. Reverse HWND_TOP
        // insertion yields the final projection: pane0,pane1,...,frame,backing0,backing1,... .
        for (var i = activeHandles.Length - 1; i >= 0; i--)
        {
            var hwnd = activeHandles[i];
            var result = NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOP, 0, 0, 0, 0, flags);
            var error = result ? 0 : System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            apiSuccess &= result;
            results.Add($"0x{hwnd.ToInt64():X}:{result}:{error}");
        }

        var after = BuildProjectionSnapshot();
        var activeBlock = IsWorkspaceBlockAtFront(after.Projection, activeForm.WorkspaceId, activeHandles.Length);
        var mixed = IsProjectionMixed(after.Projection);
        var internalFailures = activeForm.CountWorkspaceInternalBehindFailures();
        var success = apiSuccess && activeBlock && !mixed && internalFailures == 0;

        AppLog.Write(LogLevel.Information,
            $"Workspace group placement: workspace={activeForm.WorkspaceId}, frame=0x{activeForm.Handle.ToInt64():X}, " +
            $"managed=[{string.Join(",", activeForm.GetWorkspaceManagedHandles().Select(x => $"0x{x.ToInt64():X}"))}], " +
            $"backing=[{string.Join(",", activeForm.GetWorkspaceBackingHandles().Select(x => $"0x{x.ToInt64():X}"))}], " +
            $"anchor=HWND_TOP, SetWindowPosResults=[{string.Join(";", results)}]");
        AppLog.Write(LogLevel.Information,
            $"Workspace projection after: projection={FormatProjection(after.Projection)}, mixed={mixed}, " +
            $"transitions={CountTransitions(after.Projection)}, success={success}");
        AppLog.Write(LogLevel.Information,
            $"Workspace activation complete: workspace={activeForm.WorkspaceId}, generation={generation}, " +
            $"foreground=0x{NativeMethods.GetForegroundWindow().ToInt64():X}, " +
            $"internalBehindFailures={internalFailures}, mixedWorkspaceOrder={mixed}, success={success}");

        return success;
    }

    private sealed record ProjectionSnapshot(ProjectionItem[] Projection);

    private static ProjectionSnapshot BuildProjectionSnapshot()
    {
        Dictionary<IntPtr, ProjectionItem> known = [];
        lock (Gate)
        {
            CleanupLocked();
            foreach (var entry in Entries.Values)
            {
                if (!entry.Form.TryGetTarget(out var form) || !IsUsable(form))
                    continue;
                var paneIndex = 0;
                foreach (var hwnd in form.GetWorkspaceManagedHandles())
                    known[hwnd] = new ProjectionItem(entry.Id, hwnd, false, false, paneIndex++);
                paneIndex = 0;
                foreach (var hwnd in form.GetWorkspaceBackingHandles())
                    known[hwnd] = new ProjectionItem(entry.Id, hwnd, false, true, paneIndex++);
                known[form.Handle] = new ProjectionItem(entry.Id, form.Handle, true, false, int.MaxValue);
            }
        }

        var projection = new List<ProjectionItem>();
        var cursor = NativeMethods.GetWindow(IntPtr.Zero, NativeMethods.GW_HWNDFIRST);
        var guard = 0;
        while (cursor != IntPtr.Zero && guard++ < 4096)
        {
            if (known.TryGetValue(cursor, out var item) &&
                NativeMethods.IsWindow(cursor) && NativeMethods.IsWindowVisible(cursor))
                projection.Add(item);
            cursor = NativeMethods.GetWindow(cursor, NativeMethods.GW_HWNDNEXT);
        }
        return new ProjectionSnapshot([.. projection]);
    }

    private static bool IsProjectionMixed(IReadOnlyList<ProjectionItem> projection)
    {
        var closed = new HashSet<Guid>();
        Guid? current = null;
        foreach (var item in projection)
        {
            if (current == item.WorkspaceId) continue;
            if (current is Guid previous) closed.Add(previous);
            if (closed.Contains(item.WorkspaceId)) return true;
            current = item.WorkspaceId;
        }
        return false;
    }

    private static int CountTransitions(IReadOnlyList<ProjectionItem> projection)
    {
        if (projection.Count == 0) return 0;
        var transitions = 0;
        var current = projection[0].WorkspaceId;
        for (var i = 1; i < projection.Count; i++)
        {
            if (projection[i].WorkspaceId == current) continue;
            transitions++;
            current = projection[i].WorkspaceId;
        }
        return transitions;
    }

    private static bool IsWorkspaceBlockAtFront(IReadOnlyList<ProjectionItem> projection, Guid id, int expectedCount)
    {
        if (projection.Count < expectedCount) return false;
        for (var i = 0; i < expectedCount; i++)
            if (projection[i].WorkspaceId != id)
                return false;
        return projection.Count == expectedCount || projection[expectedCount].WorkspaceId != id;
    }

    private static string FormatProjection(IEnumerable<ProjectionItem> projection) =>
        string.Join(",", projection.Select(item =>
            $"{item.WorkspaceId.ToString("N")[..6]}{(item.IsFrame ? "F" : item.IsBacking ? $"B{item.PaneIndex}" : $"P{item.PaneIndex}")}"));

    private static bool TryGetForm(Guid id, out MainForm form)
    {
        lock (Gate) return TryGetFormLocked(id, out form);
    }

    private static bool TryGetFormLocked(Guid id, out MainForm form)
    {
        form = null!;
        if (!Entries.TryGetValue(id, out var entry) ||
            !entry.Form.TryGetTarget(out var target) ||
            target is null ||
            !IsUsable(target))
            return false;

        form = target;
        return true;
    }

    private static void CleanupLocked()
    {
        foreach (var id in Entries.Where(pair =>
                     !pair.Value.Form.TryGetTarget(out var form) || !IsUsable(form))
                 .Select(pair => pair.Key).ToArray())
        {
            Entries.Remove(id);
            PendingRequests.Remove(id);
            if (ActiveWorkspaceId == id) ActiveWorkspaceId = null;
        }
    }
}
