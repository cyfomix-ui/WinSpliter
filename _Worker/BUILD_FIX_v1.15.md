# WinSpliter v1.15 PowerShell current-directory save/restore

## Changed files

- `WinSpliter/PowerShellWorkingDirectoryHelper.cs` (new)
- `WinSpliter/MainForm.cs`
- version display and project metadata files
- `README.md`
- `README_EN.md`

## Implementation

- Reads the x64 PowerShell process current directory from `RTL_USER_PROCESS_PARAMETERS.CurrentDirectory` at save time.
- When the managed top-level window belongs to Windows Terminal/OpenConsole, performs a finite process-tree scan and selects the newest descendant `pwsh` or `powershell` process.
- Keeps the previous valid directory when detection fails.
- Existing restore handling starts `pwsh`/`powershell` with `Set-Location -LiteralPath`; Windows Terminal uses a new window with a PowerShell command.
- No timer, keyboard hook, or persistent monitor was added.

## Verification limits

The Linux work environment does not contain the .NET SDK or Windows Terminal, so Windows build and interactive restore testing were not run here.
