# WinSpliter v0.80 implementation notes

## Regression fixes

### Tray double click
Tray double click now resolves an existing usable workspace and calls the common existing-workspace activation path. A new workspace is created only when no registered live workspace exists.

### Workspace lifetime
`TrayApplicationContext` uses common liveness checks and `PruneDeadWorkspaces()` for menu lists, creation limits, session persistence and activation. Closing unregisters the frame from the process-wide Z manager and removes pending requests. `Application.DoEvents()` was removed from close/exit paths.

### Move completion
Interactive move/resize has a monotonically increasing move token. During the native move loop only bounds synchronization is allowed. `WM_EXITSIZEMOVE` performs final layout/bounds synchronization and uses a dedicated move-completion repair that cannot be overwritten by lower-priority foreground verification requests.

### Pending Z requests
The process-wide manager keeps one prioritized pending request per workspace instead of one global overwrite slot. Priority is restore completion, move completion, workspace selection, then verification. Disposed or closing forms are pruned and safe-posted callbacks recheck form lifetime before execution.

### F5
Normal F5 is forwarded only to the selected managed HWND. It is no longer a hidden dependency for workspace-wide bounds or Z-order recovery.

## Build environment
The package was structurally checked in the Linux container. The .NET SDK/MSBuild is not installed there, so Windows compilation and UI tests must be run with `Build.ps1 -Clean -Publish`.
