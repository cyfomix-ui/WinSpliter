# WinSpliter v1.13 initial restore backing Z-order fix

- Direct cause: PaneBackingWindow was shown with Show(this), making it owned by MainForm.
- When several panes completed restore, USER32 owner regrouping could move the black backing above managed HWNDs.
- Replaced backing.Show(this) with backing.Show().
- PaneBackingWindow remains WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT.
- Backing Z-order is controlled only by SetWindowPos(backing, managedHwnd, ...).
- No changes to settings or session format.
