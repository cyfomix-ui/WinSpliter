# WinSpliter v0.75 implementation

## Pane popup Z-order repair

- Registers the actual `PanePopupMenuForm` HWND in `DockPane.ContextMenuHandle`.
- Repairs the opaque MainForm frame before popup creation, after popup `Shown` via `BeginInvoke`, and once after popup close.
- Adds `PaneContextMenuOpening`, `PaneContextMenuOpened`, and `PaneContextMenuClosed` repair reasons.
- Keeps managed Explorer/PowerShell HWNDs untouched; only the MainForm frame is demoted.
- `MaintainContextMenuZOrder` no longer calls the full workspace arranger. It only keeps the popup itself above the workspace.
- Adds Information logs for opening, shown, repair, and closed states.

The dialog proxy-owner and tray menu changes from v0.74 are preserved.
