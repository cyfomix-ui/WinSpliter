# WinSpliter v1.10 Explorer current-folder save fix

- Match Shell.Application windows by both HWND and GA_ROOT.
- Read file-system path from LocationURL, then Document.Folder.Self.Path as fallback.
- Reject virtual Home/Quick Access namespace values.
- Retry current-folder capture six times at 50 ms during workspace/session save.
- Preserve the previous valid path only when all capture attempts fail.
- Log `Explorer path saved` with pane, HWND, and the persisted path.
