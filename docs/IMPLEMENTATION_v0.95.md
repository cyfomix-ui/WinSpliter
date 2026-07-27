# WinSpliter v0.95 settings dialog layout correction

- Separated the fixed Cancel/OK footer from the vertically scrolling settings content.
- Clamps the dialog size and position to the selected monitor WorkingArea with DPI-scaled margins.
- Keeps only the four settings groups in the scrollable region.
- Added DPI-aware RoundedGroupPanel with anti-aliased rounded borders and themed caption rendering.
- Preserved all existing setting keys, load/save logic, validation, Python browse/test, tool reload, localization, AcceptButton and CancelButton behavior.
