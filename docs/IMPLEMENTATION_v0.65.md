# WinSpliter v0.65 実装修正報告

## 根本原因

1. `BringManagedWindowsForwardOnce()` が `BringWindowToTop()` を呼び、コメントと異なり外部トップレベルウィンドウをアクティブ化し得た。
2. Explorerのコピー／移動UIを即座にワークスペース外と確定し、Explorerへ戻った時に全PaneのZ順再構築を行っていた。
3. `RefreshWorkspaceDisplay()` が全ウィンドウのShow・同期再描画・全Z順変更・InitialReveal再起動をまとめて実行していた。
4. 復元用タイマーから通常リフレッシュを呼び、その通常リフレッシュが別の再表示タイマーを再起動していた。
5. 通常処理でも `RDW_ALLCHILDREN | RDW_UPDATENOW` を全外部アプリへ送っていた。
6. `force:true` の全Z順変更が、実際の前景ワークスペース以外からも実行可能だった。

## 変更ファイル

- `WinSpliter/MainForm.cs`
- `WinSpliter/NativeMethods.cs`
- `WinSpliter/WinSpliter.csproj`
- `Directory.Build.props`
- `WinSpliter/TrayApplicationContext.cs`
- `WinSpliter/SplashForm.cs`
- `README.md`

## 主要変更

### MainForm.cs

- `BringManagedWindowsForwardOnce()` を削除。
- `RefreshWorkspaceDisplay()` を通常F5用の座標差分修復へ限定。
- `RefreshWorkspaceDisplayFull()` をShift+F5用の緊急復旧へ分離。
- `RunWindowStateRecoveryPass()` を追加し、最大化／復元の有限再試行を単一タイマーで処理。
- `RevealHiddenManagedWindows()` を追加し、実際に非表示だったウィンドウだけ再表示・限定再描画。
- `RepairManagedWindowZOrderDifferences()` を追加し、大枠より背面へ落ちたHWNDだけ修復。
- `UpdateForegroundWorkspaceState()` を220ms遅延確定方式へ変更。
- `TryClaimForCurrentForeground()` を、実前景ワークスペースまたは所有モーダルUIだけが成功するよう制限。
- `SelectPane()` に明示的ユーザー操作フラグを追加し、レイアウト復元・Pane作成・ドロップ時には前景を奪わないよう変更。

### NativeMethods.cs

- `BringWindowToTop()` P/Invokeを削除。
- Z順差分判定用に `GetWindow()`、`GW_HWNDPREV`、`GW_OWNER` を追加。
- 未使用になった `RDW_ALLCHILDREN` を削除。

## 前景取得処理

### 削除

- `BringManagedWindowsForwardOnce()` 内の `BringWindowToTop()`。
- 通常F5、Activated、Explorer操作復帰時の全Pane強制前面化。
- プログラムによるPane選択時の `SetForegroundWindow()`。

### 維持

- ユーザーがPaneを直接クリック、またはTabでPane移動した場合の `SetForegroundWindow()`。
- セッション復元後、明示的に選択されたワークスペースを表示する場合の `BringToFront()`、`Activate()`、`SetForegroundWindow()`。
- トレイメニューからユーザーがワークスペースを呼び出した場合の `BringToFront()`、`Activate()`。

## F5とShift+F5

- **F5**: WinSpliter本体とPaneのレイアウトを確定し、座標が変化した外部ウィンドウだけ `SetWindowPos(... SWP_NOZORDER | SWP_NOACTIVATE)` で同期。Show、外部Redraw、全Z順変更は行わない。
- **Shift+F5**: F5相当処理に加え、非表示だった外部ウィンドウだけShowし、そのウィンドウのトップレベルだけ限定再描画。大枠より背面へ落ちたHWNDだけZ順修復。

## Explorer Shell操作判定

前景が管理ExplorerからShellのコピー／移動／確認UIへ移っても、直ちにワークスペース離脱とはしない。220msの単発タイマーで確定し、その間にExplorer AまたはExplorer Bへ戻れば同一ワークスペース内の遷移として扱う。本当に別アプリが220ms以上前景である場合だけ離脱を確定する。

タイマーはセッション復元開始、最小化・非表示、フォーム破棄・終了時に停止する。

## 検証状況

### 実施

- ZIP展開検査。
- C#ソースの文字列・コメントを除外した括弧／波括弧対応検査。
- `BringWindowToTop`参照がソースから消えていることを確認。
- `RDW_ALLCHILDREN`実行参照が消えていることを確認。
- `SetForegroundWindow`、`Activate`、`BringToFront`の残存箇所を確認し、明示的ユーザー操作／選択ワークスペース表示用途だけであることを確認。
- バージョン表記を0.64へ更新。

### 未実施

この実行環境には.NET SDK、MSBuild、PowerShellがないため、`Build.ps1 -Clean -Publish` とWindows上での実動作テストは実施できていない。

## 残る制約

- 外部トップレベルウィンドウを疑似配置する方式のため、アプリ自身が独自にTopMost、Owner、Z順を変更する場合は完全には制御できない。
- 220ms未満で別アプリへ移動して戻った場合は、意図的にワークスペース離脱と確定しない。
- Shift+F5の限定再描画でも、特殊なGPU描画アプリ固有の再描画問題が残る可能性がある。ただし子ウィンドウ全体への同期再描画は廃止している。


## v0.65: session restore completion path

- Added a startup-only `EstablishManagedWindowsAfterSessionRestore` path.
- It does not depend on `GetForegroundWindow`, does not claim global ownership for passive frames, and never activates managed applications.
- Managed HWNDs are inserted as a contiguous stack immediately above their own MainForm with `SetWindowPos(..., SWP_NOACTIVATE)`.
- `RestoreSessionAsync` now loads every workspace first and calls `CompleteSessionRestore` exactly once per form.
- The selected final workspace is the only frame offered for foreground activation.
- Initial reveal retries are finite and only repair hidden/behind managed HWNDs; healthy HWNDs are untouched.
- `BringWindowToTop`, TopMost pulses, and `RDW_ALLCHILDREN` remain absent.
