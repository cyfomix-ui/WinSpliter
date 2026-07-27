# WinSpliter v1.11 Explorer current-folder persistence fix

- Reworked Explorer Shell window association.
- Matching now uses exact HWND, root HWND, PID plus window bounds, overlap, and title.
- Reads LocationURL first and Document.Folder.Self.Path as fallback.
- Navigation uses the same scored Shell-window association.
- Failed path reads retain the previously stored ExplorerPath and do not replace it with Home/empty values.
- Added Explorer path resolved/unresolved and navigation diagnostic logs.
