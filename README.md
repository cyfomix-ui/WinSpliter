# WinSpliter v1.16

[English README](README_EN.md)

WinSpliterは、Explorer、PowerShell、エディター、ブラウザーなどのWindowsアプリを、一つの大枠ウィンドウ内へ分割配置して管理するワークスペースツールです。

## 主な機能

- 1つの大枠を最大8個のPaneへ分割
- Paneの右側・下側への追加、2～4列／行、2×2レイアウト
- Explorerなどの外部ウィンドウをドラッグ＆ドロップまたは一覧から配置
- SplitterによるPane比率の自由調整
- ワークスペースの保存・復元
- 複数の大枠ウィンドウをタスクトレイから管理
- 日本語／英語表示。日本語UIを使用できない環境では英語を自動選択
- ダークテーマのAbout画面と内部HTML Help
- Python、PowerShell、EXEで機能を追加できるScript Tool Host

## 基本操作

| 操作 | 内容 |
|---|---|
| トレイ左クリック | 既存ワークスペース一覧を表示 |
| トレイ左ダブルクリック | 新しい空のワークスペースを1枚作成 |
| バーガーアイコン / `Ctrl + Space` | リボンを開閉 |
| `Tab` / `Shift + Tab` | Pane選択を移動 |
| `Ctrl + S` | 現在のワークスペースを保存 |
| `Ctrl + O` | 保存したワークスペースを読み込み |
| `Ctrl + Shift + D` | 選択中ウィンドウを切り離す |
| `F5` | 選択中PaneへF5を送る |
| `Shift + F5` | ワークスペース表示を有限1回再同期 |

詳しい説明は、トレイ右クリックの **Help** サブメニューから表示できます。

## 動作環境

- Windows 11を主対象とする64bit Windows
- .NET 8 Windows Forms
- win-x64 / Self-contained / Single-file publish
- Per-Monitor V2 DPI

## ビルド

```powershell
.\Build.ps1 -Clean -Publish
```

公開EXEは通常、`publish\WinSpliter.exe`へ出力されます。

## Script Tool

`Tools`直下にツール用フォルダーを追加し、`tool.json`とエントリーポイントを配置します。

```text
Tools/
  sample-tool/
    tool.json
    main.py
    icon.png
```

詳しくは以下を参照してください。

- [Script Tool Protocol](docs/SCRIPT_TOOL_PROTOCOL.md)
- [Script Tool Development](docs/SCRIPT_TOOL_DEVELOPMENT.md)

## データ保存場所

```text
%LOCALAPPDATA%\WinSpliter
```

設定、ログ、ジオメトリ、セッション、Script Toolの許可情報が保存されます。

## ライセンス

MIT Licenseです。詳細は[LICENSE](LICENSE)を参照してください。

作者からのお願いとして、派生版を公開する場合も **WinSpliterの名称と基本的な画面イメージをできるだけ維持**してください。このお願いはMIT Licenseの利用条件を追加するものではありません。

## 作者

cyfomix-ui  
GitHub: https://github.com/cyfomix-ui/WinSpliter

## v1.08

- 設定画面をWinPickerに近い密度へ再調整
- 通常文字、入力欄、余白、フッターをコンパクト化
- 4つの設定枠を控えめな角丸（6～8px相当）へ調整
- 設定画面内の通常ボタンを共通 `RoundedButton` へ統一
- 作業記録ファイルをプロジェクトルートから `_Worker` へ移動

## v0.95

- 設定ダイアログを4区画のDPI対応レイアウトへ再構成しました。
- アクティブ／非アクティブ表示に対応したカスタムタイトルバーを追加しました。
- 設定キー、保存形式、読み込み・保存処理は変更していません。

## v0.93

- 新規Workspaceの初回最小化とAttach完了処理を同一ライフサイクルトークンで管理。
- 最小化中に遅れて登録されたmanaged HWNDを即時非表示にし、復元対象を`HiddenByWorkspace`に限定。
- トレイ右クリックメニューをhidden host経由の明示表示へ統一し、初回クリックを捨てない構成へ変更。

## v1.08

- 設定ダイアログの初期幅を500pxから600pxへ変更しました。
- 最小幅は500pxのまま維持し、手動で狭められます。

## v1.08 描画穴・Pane境界修正

Region穴をmanaged HWNDの実矩形との共通部分に限定し、DPI対応の安全帯とPaneごとの黒いBacking HWNDを追加しました。仕切り、Pane余白、ヘッダーをRegion穴へ含めず、カーソル／ヒットテストとZ順の診断ログも追加しています。
## v1.16

- PowerShell 7 / Windows PowerShell の終了時カレントフォルダをプロセス情報から保存します。
- Windows Terminal では配下の `pwsh.exe` / `powershell.exe` を有限探索してカレントフォルダを取得します。
- 次回復元時は保存フォルダを作業フォルダに設定し、`Set-Location -LiteralPath` 付きで起動します。
- 取得失敗時は以前の有効な保存値を維持し、空値で上書きしません。

## v1.14

- 復元完了時にPaneBackingWindowがmanaged HWNDへ被さる問題を修正。
- Backing WindowをMainFormの所有ウィンドウにせず、非アクティブToolWindowとして表示。
- managed HWND直下へのZ配置をSetWindowPosだけで管理し、大枠移動前から正しく表示。

## v1.12

- Explorerのセッション復元で、終了時に保存したフォルダパスを確実に復元します。
- Shellから一時的に空のパスが返っても、直前の保存パスを空文字で上書きしません。
- 起動したExplorerを保存フォルダへ明示的に移動し、パス一致を確認してからPaneへ組み込みます。

## v1.16 PowerShellカレントフォルダ復元修正

PowerShellの`Set-Location`とOSプロセスのCurrentDirectoryが一致しない場合があるため、保存時に管理中PowerShellへ有限回の`Get-Location`取得コマンドを送り、Runspaceの実フォルダを保存する方式へ変更しました。
