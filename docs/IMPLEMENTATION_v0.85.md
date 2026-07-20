# WinSpliter v0.85 Ribbon Overlay follow / expanded border

- RibbonOverlayForm follows MainForm move, resize, native WINDOWPOS, DPI and restore changes.
- Ribbon position calculation is centralized and clamped to the active monitor WorkingArea.
- Added Closed / Opening / Open / Closing visual state machine.
- The expanded ribbon draws an inward DPI-scaled border using the same ThemeColors.HamburgerAccent as the hamburger icon.
- Closing removes the border before animation and hides the overlay at completion without workspace Z-order repair.
- Minimize/hide immediately clears and hides the ribbon overlay.
