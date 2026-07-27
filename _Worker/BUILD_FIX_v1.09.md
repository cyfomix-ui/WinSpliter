# WinSpliter v1.09 Explorer folder restore fix

- Preserve the existing ExplorerPath when Shell automation temporarily returns an empty path during save or attach.
- Navigate a newly detected Explorer HWND to the saved ExplorerPath before attaching it to the Pane.
- Verify the actual Shell folder path after asynchronous navigation; do not attach a mismatched Explorer window.
- Added logs: `Explorer path save retained` and `Explorer restore navigation`.

Build was not executed in this environment.
