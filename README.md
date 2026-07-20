# WinSpliter v0.93

[English README](README_EN.md)

![WinSpliterのワークスペース画面](docs/images/winspliter_Title.png)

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

## v0.93

- 新規Workspaceの初回最小化とAttach完了処理を同一ライフサイクルトークンで管理。
- 最小化中に遅れて登録されたmanaged HWNDを即時非表示にし、復元対象を`HiddenByWorkspace`に限定。
- トレイ右クリックメニューをhidden host経由の明示表示へ統一し、初回クリックを捨てない構成へ変更。
