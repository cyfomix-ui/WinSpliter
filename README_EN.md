# WinSpliter v1.16

[日本語README](README.md)

WinSpliter is a Windows workspace tool that arranges applications such as Explorer, PowerShell, editors, and browsers inside one divided frame window.

## Features

- Divide one workspace frame into up to eight panes
- Add panes to the right or below; use 2–4 columns or rows and a 2×2 layout
- Place external windows by drag-and-drop or from the window list
- Freely resize panes with splitters
- Save and restore workspace geometry
- Manage multiple workspace frames from the notification area
- Japanese and English UI; English is selected automatically when Japanese UI is unavailable
- Dark-themed About dialog and built-in HTML Help
- Script Tool Host for extending WinSpliter with Python, PowerShell, or executable tools

## Basic Operation

| Action | Result |
|---|---|
| Left-click tray icon | Show the existing workspace list |
| Double-click tray icon | Create one new empty workspace |
| Hamburger icon / `Ctrl + Space` | Open or close the ribbon |
| `Tab` / `Shift + Tab` | Move pane selection |
| `Ctrl + S` | Save the current workspace |
| `Ctrl + O` | Load a saved workspace |
| `Ctrl + Shift + D` | Detach the selected window |
| `F5` | Send F5 to the selected pane |
| `Shift + F5` | Perform one finite workspace display refresh |

More information is available from the **Help** submenu in the tray right-click menu.

## Requirements

- 64-bit Windows, primarily Windows 11
- .NET 8 Windows Forms
- win-x64 / self-contained / single-file publish
- Per-Monitor V2 DPI

## Build

```powershell
.\Build.ps1 -Clean -Publish
```

The published application is normally written to `publish\WinSpliter.exe`.

## Script Tools

Add a folder under `Tools`, then place `tool.json` and an entry point in it.

```text
Tools/
  sample-tool/
    tool.json
    main.py
    icon.png
```

See:

- [Script Tool Protocol](docs/SCRIPT_TOOL_PROTOCOL.md)
- [Script Tool Development](docs/SCRIPT_TOOL_DEVELOPMENT.md)

## Data Location

```text
%LOCALAPPDATA%\WinSpliter
```

Settings, logs, geometry, sessions, and Script Tool approvals are stored there.

## License

WinSpliter is released under the MIT License. See [LICENSE](LICENSE).

As a request from the author, please preserve the **WinSpliter name and its basic visual identity** when publishing derivatives. This request does not add a condition to the MIT License.

## Author

cyfomix-ui  
GitHub: https://github.com/cyfomix-ui/WinSpliter

## v1.08

- Rebalanced the Settings dialog to a compact WinPicker-like density.
- Reduced typography, control heights, spacing, and footer size.
- Refined the four settings groups to subtle DPI-aware rounded borders.
- Unified normal Settings buttons with the shared `RoundedButton` control.
- Moved worker-generated change and verification notes under `_Worker`.

## v0.95

- Reorganized the Settings dialog into four DPI-aware layout groups.
- Added a custom title bar with active and inactive visual states.
- Existing setting keys, storage format, and load/save behavior remain unchanged.

## v0.93

- Unifies first-minimize and attach completion under one workspace lifecycle token.
- Immediately hides managed HWNDs attached while minimized and restores only `HiddenByWorkspace` entries.
- Uses one explicit hidden-host display path for the right-click tray menu so the first click is not discarded.

## v1.08

- Changed the settings dialog initial width from 500px to 600px.
- The minimum width remains 500px so the dialog can still be narrowed manually.

## v1.08 pane-hole and boundary fix

Region holes are now limited to the intersection with each managed HWND's actual rectangle. DPI-scaled guard bands and per-pane black backing HWNDs prevent unrelated windows from showing through. Splitters, pane padding, and headers remain part of the frame, with cursor/hit-test and Z-order diagnostics added.
## v1.16

- Saves the current working directory of PowerShell 7 / Windows PowerShell at workspace save and shutdown.
- For Windows Terminal, performs a finite descendant search for `pwsh.exe` / `powershell.exe` and reads that shell directory.
- Restore starts the shell with the saved working directory and `Set-Location -LiteralPath`.
- Failed detection retains the previous valid value instead of overwriting it with an empty path.

## v1.14

- Fixed pane backing windows covering managed windows after session restore.
- Backing windows are now non-owned, non-activating tool windows.
- Their Z position is controlled only with SetWindowPos below the corresponding managed HWND.

## v1.12

- Explorer session restore now preserves the last saved folder path.
- Empty transient Shell path reads no longer overwrite a previously saved path.
- A newly launched Explorer window is navigated to the saved folder and verified before it is attached to a Pane.

## v1.16 PowerShell working-directory restore fix

Workspace saving now queries the live PowerShell runspace with a finite `Get-Location` capture command because `Set-Location` does not reliably update the operating-system process current directory.
