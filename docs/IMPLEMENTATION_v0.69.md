# WinSpliter v0.69 implementation report

## Direct cause

v0.68 successfully restored and attached all managed HWNDs, but startup Z repair inserted non-TopMost managed windows relative to an unrelated external anchor. `SetWindowPos` returned success while Windows' Z-band rules left every managed HWND behind the opaque WinSpliter frame.

## Change

Startup and normal difference repair no longer use an external window as an insertion anchor. The code enumerates the desktop top-level Z order, finds the lowest managed HWND, and moves only the WinSpliter frame directly behind that HWND using `SetWindowPos(frame, lowestManaged, ..., SWP_NOACTIVATE)`. Managed applications are not activated or raised to `HWND_TOP`.

Activation of the selected frame occurs before the final internal ordering. No `BringToFront`, `Activate`, or `SetForegroundWindow` call follows the final frame demotion.

## Diagnostics

Information logging now records full relevant Z-order snapshots, frame and pane ranks before and after demotion, the selected lowest managed HWND, `SetWindowPos` result/error, and final per-pane `behindFrame` state. InitialReveal stops when the same failure count and Z signature repeat.

## Preserved behavior

- Unified restore transaction from v0.68
- Safe normal Bounds persistence and repair
- Restore-time normal Sync suppression
- 220 ms Explorer Shell transition grace period
- No `BringWindowToTop`
- No managed-window `SetForegroundWindow`
- No TopMost pulse
- No `RDW_ALLCHILDREN`
