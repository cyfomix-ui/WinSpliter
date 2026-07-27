# WinSpliter v1.16 PowerShell current-directory capture fix

- Base: WinSpliter v1.15
- Cause: PowerShell `Set-Location` changes the runspace provider location, but does not reliably update the process RTL current-directory field. v1.15 therefore saved `C:\Users\<user>` even while the prompt showed another directory.
- Fix: On explicit workspace save/exit-save, temporarily foreground the managed PowerShell/Windows Terminal window, paste a finite `Get-Location` capture command, read the resulting temporary UTF-8 file, then restore the previous foreground window and text clipboard content.
- Fallback: Existing process-memory detection remains only as a fallback. A failed capture never overwrites a previously valid saved directory.
- No continuous hook/timer was added.
- Build was not run in this Linux environment because `dotnet` is not installed.
