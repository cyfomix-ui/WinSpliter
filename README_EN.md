# WinSpliter v1.03

[日本語README](README.md)

![WinSpliter workspace](docs/images/winspliter_Title.png)

WinSpliter is a Windows workspace tool for arranging applications such as Explorer, PowerShell, editors, and browsers inside one divided frame window.

## Features

- Divide one workspace into up to eight panes
- Add panes to the right or below; use 2–4 columns or rows and a 2×2 layout
- Place external windows by drag-and-drop or from the window list
- Resize panes freely with splitters
- Save and restore workspaces
- Manage multiple workspaces from the notification area
- Japanese and English UI, with automatic English fallback
- Dark-themed About dialog and built-in HTML Help
- Script Tool Host for extensions written in Python, PowerShell, or as executables

## Download

Download the latest `WinSpliter.exe` from [GitHub Releases](https://github.com/cyfomix-ui/WinSpliter/releases/latest). Version 1.03 is a self-contained, single-file build for 64-bit Windows.

## Basic Operation

| Action | Result |
|---|---|
| Left-click tray icon | Show the existing workspace list |
| Double-click tray icon | Create a new empty workspace |
| Hamburger icon / `Ctrl + Space` | Open or close the ribbon |
| `Tab` / `Shift + Tab` | Move pane selection |
| `Ctrl + S` | Save the current workspace |
| `Ctrl + O` | Load a saved workspace |
| `Ctrl + Shift + D` | Detach the selected window |
| `F5` | Send F5 to the selected pane |
| `Shift + F5` | Refresh the workspace display once |

More information is available from the **Help** submenu in the tray right-click menu.

## Requirements

- 64-bit Windows, primarily Windows 11
- .NET 8 Windows Forms
- win-x64 / self-contained / single-file
- Per-Monitor V2 DPI

The distributed build includes the .NET runtime, so a separate runtime installation is not required.

## Build from Source

Install the .NET 8 SDK and run this command from the repository root:

```powershell
.\Build.ps1 -Clean -Publish
```

The published executable is written to `WinSpliter\bin\Release\net8.0-windows\win-x64\publish\WinSpliter.exe`.

## Script Tools

Add a tool folder under `WinSpliter\Tools`, then place `tool.json` and an entry point in it.

```text
Tools/
  sample-tool/
    tool.json
    main.py
    icon.png
```

- [Script Tool Protocol](docs/SCRIPT_TOOL_PROTOCOL.md)
- [Script Tool Development](docs/SCRIPT_TOOL_DEVELOPMENT.md)

## Data Location

Settings, logs, geometry, sessions, and Script Tool approvals are stored in:

```text
%LOCALAPPDATA%\WinSpliter
```

## What's New in v1.03

- Redesigned the Settings dialog as a compact, DPI-aware four-group layout
- Added a custom title bar, rounded groups, and shared rounded buttons
- Set the Settings dialog initial width to 600px and minimum width to 500px
- Improved the Python path field and Tools action layout
- Added DPI-aware horizontal text margins to numeric inputs
- Organized worker notes under `_Worker`
- Aligned in-app, assembly, and file version strings to v1.03

## License

WinSpliter is released under the [MIT License](LICENSE).

As a request from the author, please preserve the **WinSpliter name and its basic visual identity** when publishing derivatives. This request does not add a condition to the MIT License.

## Author

cyfomix-ui  
https://github.com/cyfomix-ui/WinSpliter
