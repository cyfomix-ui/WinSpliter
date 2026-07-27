# WinSpliter v1.04 implementation notes

## Pane Region safety

- Region holes are derived from `Intersect(targetRect, GetWindowRect(hwnd))`, never from the target rectangle alone.
- A DPI-scaled 1–2 physical pixel guard band remains inside every managed edge.
- Splitter rectangles are subtracted from each candidate hole before the hole is excluded from the frame Region.
- A fully built Region replaces the previous Region atomically; update code does not clear Region first.
- `Form.Region` is treated as a top-level window region and converted from `Bounds.Location`. `PointToScreen(Point.Empty)` is logged separately to detect any accidental client/window coordinate mixing.

## Pane backing windows

Each occupied pane owns a non-activating, taskbar-hidden black backing window. The intended visual order is:

1. managed pane HWNDs
2. pane backing HWNDs
3. MainForm

Backing windows follow pane bounds, workspace movement, resize, minimize, hide, restore, attach, and detach. They are disabled and use `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`.

## Cursor diagnostics

Region changes log `GetCursorPos`, `WindowFromPoint`, `GetAncestor(GA_ROOT)`, `GetForegroundWindow`, and `GetCursorInfo`. WinSpliter does not call `ShowCursor(TRUE)` as a corrective action. The existing Script Tool Host low-level mouse hook remains scoped to pointer-capture sessions and is unhooked on success, cancellation, timeout, exception cleanup, and disposal.
