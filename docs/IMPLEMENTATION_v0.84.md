# WinSpliter v0.84 implementation notes

- Tray left double-click and the right-menu New Workspace command share `CreateAndShowNewEmptyWorkspace`.
- New workspaces start empty, use the cursor monitor, and are offset from existing frames.
- Eligible top-level managed windows with no existing owner are bound to their MainForm through GWLP_HWNDPARENT.
- Original owner is restored before detach, workspace shutdown, or managed-window close.
- Pane region holes are opened only when the managed HWND is visible, non-iconic, valid, owned by the workspace when owner binding applies, and overlaps the pane rectangle.
- Existing occupied-pane no-op behavior is preserved.
