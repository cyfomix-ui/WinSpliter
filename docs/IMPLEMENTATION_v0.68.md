# WinSpliter v0.69 implementation report

The startup failure was caused by the DefaultWorkspace/LastSession/LastGeometry fallback in `CompleteStartupAsync()` calling `LoadWorkspaceFromPathAsync()` directly. That bypassed `BeginSessionRestore()` and `CompleteSessionRestore()`, so v0.67 final bounds sync, startup Z-order establishment, and finite SessionRestoreCompletion reveal never ran.

All automatic restore sources now call `RestoreSingleWorkspaceAsync()`: SessionManifest, DefaultWorkspace, LastSession, LastGeometry, and tray geometry creation. The helper creates a hidden workspace, begins restore, shows the empty frame, loads once, completes once, and aborts/ closes on failure. Session files are saved only after completion. Manual Ctrl+O uses `MainForm.RestoreWorkspaceAsync()`, which wraps the internal data loader in the same transaction.
