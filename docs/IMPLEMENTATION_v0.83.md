# WinSpliter v0.84 implementation notes

## Tray activation regression

The previous supplemental taskbar minimize inference was removed from `WM_ACTIVATE`.
`WM_ACTIVATE` now records diagnostics and schedules only the existing workspace Z-order checks; it never synthesizes `SC_MINIMIZE`.

## Tray click separation

A finite `SystemInformation.DoubleClickTime` timer separates left single-click and double-click behavior.
A double-click cancels the pending single-click action before restoring the selected existing workspace.

## Existing workspace activation

Tray double-click reuses a registered workspace. A new workspace is created only when no registered workspace exists.
`ShowAndActivateExistingWorkspace` routes Show, restore, and workspace activation through `MainForm.ShowRestoreAndActivateWorkspace`.

## Tray activation guard

A finite guard rejects an `SC_MINIMIZE` received during the short tray activation window. This is a safety net only; no synthetic minimize command remains.
