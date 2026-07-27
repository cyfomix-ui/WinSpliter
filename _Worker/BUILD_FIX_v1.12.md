# WinSpliter v1.12 session-restore backing/Region ordering fix

- Deferred PaneBackingWindow display and MainForm.Region hole creation until session restore leaves its protected state.
- Hid any provisional backing windows before final Z-order establishment.
- Runs the startup Z repair for both active and passive restored workspaces.
- Runs one explicit force SyncWindows pass immediately after restore Z establishment; this places each backing HWND directly below its managed HWND.
- Applies Region holes only after the managed/backing placement pass completes.
- Added `Session restore visual finalize` diagnostics.

Direct cause: backing windows and Region holes were created before the final restore Z stack was established. In some panes the owned black backing surface remained above the managed Explorer until a later frame move invoked SyncWindows and corrected the order.
