# WinSpliter v0.84 implementation

- MainForm Regionから有効なmanaged Paneのコンテンツ矩形を除外。
- SyncWindowsは実際のSetWindowPos結果と前後Boundsを返す。
- LastAppliedBounds一致だけで省略せず、GetWindowRect・Visible・Iconicも検証。
- WM_ENTERSIZEMOVEとWM_EXITSIZEMOVEでRegionと最終Boundsを検証。
- Runtime identityをInformationログへ記録。
