# WinSpliter v0.74 implementation report

## Changes

- Added per-pane restore progress and immediate no-Z-order placement after Attach.
- Removed dialog/popup external-anchor Z-order manipulation.
- Added overlay modes: non-modal overlays do not freeze managed windows; modal dialogs disable input without hiding; destructive capture/hide remains opt-in only.
- Dialog HWND alone is temporarily topmost and is returned to non-topmost on close.
- Modal close performs one frame-demotion repair with `ZRepairReason.ModalDialogClosed`.
- Tray settings and list dialogs preserve placement above the cursor/tray anchor, including secondary monitors and non-bottom taskbars.

## Preserved constraints

No `BringWindowToTop`, no managed-window `SetForegroundWindow`, no managed TopMost pulse, no `RDW_ALLCHILDREN`, no unbounded polling, and no external-anchor ordering of managed windows.
