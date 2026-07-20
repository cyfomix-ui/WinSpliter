# WinSpliter v0.77 implementation notes

## Z-order placement

Cross-process top-level windows are no longer chained with `DeferWindowPos`.
`ActivateWorkspaceVisualGroup` now applies each `SetWindowPos` relation sequentially and considers the operation successful only when a fresh desktop Z-order snapshot confirms:

- pane order matches `PaneState.Index`
- managed windows are contiguous
- no unrelated HWND is between managed windows and the frame
- the frame is behind every managed window
- `behindFailures == 0`

API return values are logged but are not treated as proof that the requested Z order was established.

## Entry points

Sequential group reconstruction is used after explicit workspace selection, foreground activation validation, interactive move/resize completion, cross-monitor moves, F5, Shift+F5, and session restore completion. Delayed work checks the active workspace generation before changing Z order.

## Logging

Information logs include sequential placement calls, final post-validation, monitor transitions, F5 before/after state, and at most eight sample interlopers. Full interloper lists are not written at Information level.
