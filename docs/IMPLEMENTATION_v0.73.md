# WinSpliter v0.74 implementation report

## Modal owner activation Z-order repair

`ShowDialog(this)` activates the owner `MainForm` and may place its opaque workspace frame above the managed top-level windows. v0.74 keeps the dialog itself temporarily TopMost, then queues a frame-only demotion with `BeginInvoke` after USER32 has completed owner activation.

### Changes

- Added `ZRepairReason.ModalDialogOpened` and `ModalDialogOwnerActivated`.
- Added `_activeModalDialogHandle` and bounded pending flags.
- `Form.Shown` now positions and raises only the dialog, then queues frame demotion.
- `Activated` and `WM_ACTIVATE` queue a modal-specific demotion while a dialog is open.
- Modal-specific repairs are permitted while `_modalDepth > 0`; normal repairs remain blocked.
- Common dialogs queue the same frame-only demotion inside their nested modal message loop.
- Managed application HWNDs are never activated, raised to `HWND_TOP`, or pulsed TopMost.

### Expected Z order while a dialog is open

1. Modal dialog
2. Managed Explorer/PowerShell/application windows
3. WinSpliter frame

Information logs include `Modal shown before demotion`, `Modal shown after demotion`, and `ModalDialogOwnerActivated frame demotion` with final failure counts.
