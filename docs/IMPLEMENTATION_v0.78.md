# WinSpliter v0.78 implementation notes

## Visual Z-order success

v0.78 separates strict desktop adjacency from visible correctness. `strictContiguous` and interloper counts remain diagnostic values, but no longer decide whether a workspace is broken.

A workspace is visually successful when all managed HWNDs are valid, visible, not minimized, overlap their assigned pane, and remain above their own MainForm. When `behindFailures == 0`, foreground-return and refresh paths do not rebuild the whole group merely because helper or hidden HWNDs occur between entries in the desktop Z list.

Interloper diagnostics filter invisible, DWM-cloaked, tool, owned, empty, and non-overlapping windows. Information logs contain only a short sample.

Normal F5 is forwarded only to the selected pane window. It does not activate the frame, redraw every window, or rebuild the entire workspace Z order. It performs only a final behind-frame check and a frame demotion when necessary.

## Occupied panes

An occupied pane rejects all attach requests before HWND normalization, ownership claims, style changes, movement, selection changes, persistence, or Z repair. The operation is a silent no-op. Drag/move attachment enters an occupied pane with no effect.

The replacement confirmation path and `ReplaceWindowDialog` were removed. A pane must be detached first before another window can be attached.
