# WinSpliter v0.79 implementation notes

## WorkspaceZOrderManager

`WorkspaceZOrderManager` is a process-wide coordinator. Each `MainForm` registers one Workspace ID and exposes its frame and valid managed HWNDs. Foreground hooks, MainForm activation, tray selection, and move completion submit activation requests instead of independently rebuilding desktop Z order.

Requests are coalesced through `BeginInvoke`. A generation check rejects stale work from a previously active Workspace. Only the selected MainForm is activated; managed applications are moved with `SetWindowPos(..., SWP_NOACTIVATE)`.

## Managed projection

The manager enumerates physical desktop Z order and projects only these HWNDs:

- registered WinSpliter MainForm frames
- valid/visible managed top-level HWNDs

Unrelated Shell, IME, helper, tool, cloaked, and application windows are not part of the logical Workspace ordering test. A mixed sequence such as `A,A,B,A,B` is invalid; `A,A,A,B,B` is valid.

## Activation

For a selected Workspace, handles are placed in reverse order at `HWND_TOP`, producing the logical order `pane0,pane1,...,frame`. The final Managed projection, not the Win32 return values alone, decides success.

## Restore status

Pane restore failure is displayed only when no HWND is discovered or Attach fails. An attached HWND whose early placement/Z order is still pending remains in the Placed state and is handled by final restore synchronization.
