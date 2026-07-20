# WinSpliter v0.93

[日本語README](README.md)

![WinSpliter workspace](docs/images/winspliter_Title.png)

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

## v0.93

- Unifies first-minimize and attach completion under one workspace lifecycle token.
- Immediately hides managed HWNDs attached while minimized and restores only `HiddenByWorkspace` entries.
- Uses one explicit hidden-host display path for the right-click tray menu so the first click is not discarded.
