# WinSpliter v1.14 backing-under-frame Z-order fix

## Direct cause

The pane backing surface was placed immediately below each managed HWND. During the final multi-pane restore/Z-order transaction, a backing could be promoted above an Explorer HWND. Moving the frame ran SyncWindows again and restored the intended order, which is why the image returned only after movement.

## Fix

- Workspace visual order: managed HWNDs, MainForm, pane backing HWNDs.
- Every backing is positioned immediately below MainForm, not below a managed HWND.
- MainForm Region holes reveal the black backing where needed.
- Because MainForm remains between managed windows and backing windows, backing surfaces cannot cover Explorer/Chrome/PowerShell.
- Validation now requires managed HWND above MainForm and MainForm above backing.

## Changed files

- WinSpliter/MainForm.cs
- WinSpliter/WorkspaceZOrderManager.cs
- WinSpliter/PaneBackingWindow.cs
- version/display files
- README.md / README_EN.md
