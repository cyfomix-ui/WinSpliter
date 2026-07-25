# WinSpliter v1.03

[English README](README_EN.md)

![WinSpliterのワークスペース画面](docs/images/winspliter_Title.png)

WinSpliterは、Explorer、PowerShell、エディター、ブラウザーなどのWindowsアプリを、1つの大枠ウィンドウ内へ分割配置して管理するワークスペースツールです。

## 主な機能

- 1つのワークスペースを最大8個のPaneへ分割
- 右／下へのPane追加、2～4列・行、2×2レイアウト
- 外部ウィンドウをドラッグ＆ドロップまたは一覧から配置
- SplitterによるPane比率の調整
- ワークスペースの保存・復元
- 複数ワークスペースをタスクトレイから管理
- 日本語／英語UI（日本語を利用できない環境では英語を自動選択）
- ダークテーマのAbout画面と内蔵HTML Help
- Python、PowerShell、EXEで機能を追加できるScript Tool Host

## ダウンロード

[GitHub Releases](https://github.com/cyfomix-ui/WinSpliter/releases/latest)から最新の`WinSpliter.exe`をダウンロードしてください。v1.03は64bit Windows向けのself-contained／single-file版です。

## 基本操作

| 操作 | 内容 |
|---|---|
| トレイ左クリック | 既存ワークスペース一覧を表示 |
| トレイ左ダブルクリック | 新しい空のワークスペースを作成 |
| バーガーアイコン / `Ctrl + Space` | リボンを開閉 |
| `Tab` / `Shift + Tab` | Pane選択を移動 |
| `Ctrl + S` | 現在のワークスペースを保存 |
| `Ctrl + O` | 保存したワークスペースを読み込み |
| `Ctrl + Shift + D` | 選択中ウィンドウを切り離す |
| `F5` | 選択中PaneへF5を送る |
| `Shift + F5` | ワークスペース表示を1回再同期 |

詳しい説明は、トレイ右クリックの **Help** サブメニューから表示できます。

## 動作環境

- Windows 11を主対象とする64bit Windows
- .NET 8 Windows Forms
- win-x64 / self-contained / single-file
- Per-Monitor V2 DPI

配布版は.NETランタイムを内包するため、別途インストールは不要です。

## ソースからビルド

.NET 8 SDKをインストールし、リポジトリのルートで実行します。

```powershell
.\Build.ps1 -Clean -Publish
```

公開EXEは`WinSpliter\bin\Release\net8.0-windows\win-x64\publish\WinSpliter.exe`へ出力されます。

## Script Tool

`WinSpliter\Tools`直下にツール用フォルダーを追加し、`tool.json`とエントリーポイントを配置します。

```text
Tools/
  sample-tool/
    tool.json
    main.py
    icon.png
```

- [Script Tool Protocol](docs/SCRIPT_TOOL_PROTOCOL.md)
- [Script Tool Development](docs/SCRIPT_TOOL_DEVELOPMENT.md)

## データ保存場所

設定、ログ、ジオメトリ、セッション、Script Toolの許可情報は次の場所へ保存されます。

```text
%LOCALAPPDATA%\WinSpliter
```

## v1.03の変更点

- 設定画面をコンパクトでDPI対応の4区画レイアウトへ刷新
- カスタムタイトルバー、角丸グループ、共通角丸ボタンを追加
- 設定画面の初期幅を600px、最小幅を500pxに調整
- Pythonパス欄とTools操作部のレイアウトを改善
- 数値入力欄へDPI対応の左右テキスト余白を追加
- 作業記録ファイルを`_Worker`へ整理
- アプリ内表示、アセンブリ、ファイルのバージョンをv1.03へ統一

## ライセンス

[MIT License](LICENSE)です。

作者からのお願いとして、派生版を公開する場合も **WinSpliterの名称と基本的な画面イメージをできるだけ維持**してください。このお願いはMIT Licenseの利用条件を追加するものではありません。

## 作者

cyfomix-ui  
https://github.com/cyfomix-ui/WinSpliter
