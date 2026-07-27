# WinSpliter v0.93 implementation

## Direct causes found in v0.92

### First minimize after attach
`AttachWindow()` always continued through `SyncWindows()` and local Z-order repair after assigning the pane HWND. The attach completion path was not enrolled in the workspace minimize token and did not test the workspace visibility transaction. Therefore an attach/launch continuation that completed after `BeginWorkspaceMinimize()` could issue `SWP_SHOWWINDOW` again. In addition, `FinalizeWorkspaceMinimize()` accepted only the exact `Minimizing` state, so duplicate native/WinForms notifications did not actively re-check newly attached HWNDs.

### First tray right-click
The right menu used `NotifyIcon.ContextMenuStrip` automatic display while rebuilding all items from `Opening` using `Items.Clear()`. The left menu used a hidden foreground host and explicit `Show()`. The first right-click therefore mixed shell-driven popup activation, first handle creation and destructive menu rebuilding in the opening notification.

## v0.93 lifecycle

- A minimize request sets `_pendingWorkspaceMinimize` before any other display work.
- `Minimizing`/`Minimized` plus the pending flag is authoritative until restore starts.
- Attach operations are counted by `_attachInProgress` and complete through a visibility decision.
- A late HWND is registered in `_workspaceMinimizeStates`, hidden without `SWP_SHOWWINDOW`, and restored only when it was visible and actually hidden by this workspace transaction.
- `FinalizeWorkspaceMinimize()` is idempotent per token.
- Verification runs a finite sequence at 0, 80, 200, 450 and 900 ms and checks the current pane HWND set on every pass.
- Restore clears the pending flag first, restores only `HiddenByWorkspace` entries with `SW_SHOWNOACTIVATE`, then rebuilds pane regions.

## Tray lifecycle

- `NotifyIcon.ContextMenuStrip` is always null.
- Both menus use `ShowTrayMenu()`.
- Items are populated before `Show()`; `Opening` only logs.
- Handles are prepared on the first `Application.Idle` after the message loop starts.
- An earlier click synchronously creates the handles and is not discarded.
- The hidden host alone is foregrounded; workspace and managed HWNDs are not activated.
