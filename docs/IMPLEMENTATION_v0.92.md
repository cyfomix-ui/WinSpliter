# WinSpliter v0.92 implementation

Workspace minimize/restore is now managed as a finite transaction. Managed HWNDs that were visible are hidden with `SW_HIDE`, recorded with `HiddenByWorkspace`, verified by four bounded passes, and restored without activation before pane bounds and Region holes are rebuilt. Normal reveal, sync, Region and Z-order requests are blocked while minimizing/minimized.
