# WinSpliter v1.08 Restore Detection Fix

- Fixed session restore leaving Explorer and PowerShell/Windows Terminal windows outside panes.
- Root cause: LaunchAndFindWindowAsync required strict title/path matching while new windows were still initializing.
- Added bounded candidate scoring using fresh HWND, launched PID, process name, title and delayed Explorer path.
- Attach/placement logic and settings format remain unchanged.
