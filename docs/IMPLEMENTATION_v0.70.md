# WinSpliter v0.74 implementation report

## Purpose

Repair the internal Z order after an interactive move or resize of the WinSpliter frame. USER32 can raise the active frame above its managed top-level windows while the title bar is being dragged. v0.69 synchronized only coordinates at completion, leaving the opaque frame above Explorer and Terminal windows.

## Changes

- `WM_ENTERSIZEMOVE` marks the beginning of a native interactive move/resize and records Information-level Z-order diagnostics.
- `WM_EXITSIZEMOVE` is the single authoritative completion event. Processing runs with `BeginInvoke` after `base.WndProc`, allowing USER32 to finish its final position and activation changes first.
- `ResizeEnd` now records normal bounds only, preventing duplicate finalization.
- `FinalizeInteractiveFrameMoveOrResize()` performs final layout, coordinate synchronization, and one frame-demotion repair.
- `DemoteFrameBelowManagedWindows()` is shared by foreground-return repair and interactive move completion. It moves only the WinSpliter frame directly behind the lowest managed top-level window using `SetWindowPos + SWP_NOACTIVATE`.
- If final verification still finds a managed window behind the frame, one 60 ms verification/retry is allowed. It never repeats indefinitely.
- The verification timer is stopped and disposed when the form closes.

## Preserved constraints

No `BringWindowToTop`, managed-window `SetForegroundWindow`, TopMost pulse, `RDW_ALLCHILDREN`, external-anchor insertion, or unconditional per-Move Z-order enumeration was introduced.
