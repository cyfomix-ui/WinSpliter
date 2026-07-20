# WinSpliter v0.76 implementation

Explicit workspace selection is now distinct from lightweight frame repair. `ActivateWorkspaceFromUserSelection()` claims a process-wide activation generation, synchronizes pane bounds, builds a contiguous managed-window/frame stack, activates only the frame, and queues one final generation-checked rebuild.

`ActivateWorkspaceVisualGroup()` orders valid managed HWNDs by `PaneState.Index` and places them followed by the MainForm in one deferred-window-position transaction. Managed applications are never foregrounded or made TopMost. A bounded individual `SetWindowPos` chain is used only if the deferred transaction cannot be created or completed.

`InspectWorkspaceZOrder()` enumerates the desktop top-level Z order and reports managed ranks, frame rank, continuity, and unrelated interlopers. Foreground repair uses frame-only demotion when the group is already contiguous and performs a group rebuild only when an interloper or ordering split is detected.

Tray selection calls only `ActivateWorkspaceFromUserSelection()`. Delayed activation and Pane-popup work validates the process-wide activation generation; stale work logs `StaleWorkspaceGeneration` and exits without moving windows.
