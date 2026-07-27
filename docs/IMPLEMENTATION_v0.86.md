# WinSpliter v0.88 Ribbon rendering and input response fix

- Removed the ribbon Bitmap/DrawToBitmap/BackgroundImage animation path.
- RibbonOverlayForm now clips the live RibbonContent while its width animates.
- Opening uses a 190 ms time-based EaseOutCubic transition; closing uses 150 ms.
- Opening/Closing clicks reverse from the current width.
- Closed overlays are hidden and reset to 0 x 0, preventing hit-test interception.
- Tray left-click opens the workspace list immediately; DoubleClickTime waiting was removed.
- Tray double-click closes menus and creates one empty workspace with a 180 ms duplicate-event guard.
- Expanded yellow border remains tied to ThemeColors.HamburgerAccent.
