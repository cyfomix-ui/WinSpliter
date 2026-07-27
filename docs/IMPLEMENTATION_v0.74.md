# WinSpliter v0.74 implementation

- Modal dialogs use an independent invisible proxy owner instead of MainForm.
- MainForm and managed HWNDs are disabled manually and restored in finally blocks.
- No managed window is hidden or foregrounded for modal display.
- Right tray menu uses NotifyIcon.ContextMenuStrip.
- Left tray menu uses a dedicated foreground TrayMenuHost and opens on the first click.
