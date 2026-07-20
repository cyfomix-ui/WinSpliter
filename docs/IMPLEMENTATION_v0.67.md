# WinSpliter v0.67 implementation report

## Confirmed v0.66 measurements

The supplied Information log showed:

- saved frame bounds: `(-32000,-32000,237,39)`
- all four external windows launched, were detected, and attached
- `attachedManagedCount=4`
- three Explorer windows ended with `behindFrame=True`
- PowerShell ended with `behindFrame=False`
- final startup validation reported `failures=3`

Therefore process launch, HWND discovery, AttachWindow, and global ownership claims were not the direct failure.

## Direct causes

1. The minimized sentinel rectangle was persisted and then restored as if it were a normal frame rectangle.
2. v0.66 used the same stable external `hWndInsertAfter` for every managed HWND. Each insertion replaced the previous window at that same position instead of building a contiguous chain.
3. The tiny restored frame generated panes smaller than Explorer's practical minimum tracking size.
4. Normal Resize/Move synchronization could run while session restoration was still constructing its final layout.

## MainForm.cs changes

- Added `_lastNormalBounds`.
- Added `CaptureNormalBounds()`.
- Added `GetSafeBoundsForSave()` and `SavedBoundsSource`.
- `SaveWorkspaceToPath()` persists safe bounds and logs their source.
- `LoadWorkspaceFromPathAsync()` validates raw bounds and applies a configured-size fallback before launching external programs.
- Normal Move, Resize, ResizeEnd, Shown, SyncWindows, and Attach synchronization are suppressed while `_sessionRestoreInProgress` is true.
- Final layout is established before launching/attaching windows.
- `ForceSessionRestoreBoundsSync()` runs once after the final layout.
- `RepairManagedWindowsAfterSessionRestore()` orders panes by `PaneState.Index`, skips managed HWNDs when selecting the external anchor, and advances `insertAfter` only after each successful placement.
- Final verification occurs only after every placement is complete.

## AppInfrastructure.cs changes

`GeometryUtil` now provides:

- `IsMinimizedSentinel()`
- `IsValidStoredBounds()`
- `CreateFallbackBounds()`
- `NormalizeForRestore()`

The fallback uses `NewWindowWidth` / `NewWindowHeight` when they fit the cursor monitor, otherwise 85% of that monitor's working area, never merely the minimum size derived from a corrupt rectangle.

## Preserved v0.64–v0.66 behavior

- no `BringWindowToTop`
- no managed-application foreground activation during startup repair
- no TopMost / NotTopMost pulse
- no `RDW_ALLCHILDREN`
- 220 ms Explorer Shell-transition deferral retained
- ordinary F5 remains coordinate-difference repair
- background workspaces cannot claim normal global Z-order ownership
- startup repair remains finite

## Expected successful log shape

A repaired startup should include lines equivalent to:

```text
Loaded raw bounds={X=-32000,Y=-32000,Width=237,Height=39}, valid=False,
normalized={... configured safe size ...}, fallback=True,
reason=MinimizedSentinelAndTooSmall

Session restore Z placement: pane=0 ... insertAfter=0x<external>
Session restore Z placement: pane=1 ... insertAfter=0x<pane0>
Session restore Z placement: pane=2 ... insertAfter=0x<pane1>
Session restore Z placement: pane=3 ... insertAfter=0x<pane2>

Session restore final verify: ... behindFrame=False ...
Session restore final Z: ... failures=0
```

These are runtime expectations; they require verification on Windows after building.
