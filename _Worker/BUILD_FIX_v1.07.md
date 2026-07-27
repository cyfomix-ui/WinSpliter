# WinSpliter v1.08 PaneBackingWindow startup fix

- `PaneBackingWindow` の `Enabled = false` を削除。
- 無効化された Form に対する `Show(owner)` が起動時例外の直接原因だった。
- 入力抑止は `WS_EX_NOACTIVATE | WS_EX_TRANSPARENT`、`WM_NCHITTEST = HTTRANSPARENT`、`WM_MOUSEACTIVATE = MA_NOACTIVATE` で実装。
- Backing Window は表示可能な有効 Form のまま、フォーカス・アクティブ化・入力を受けない。
- バージョンを v1.08 へ統一。
