# Script Tool Development

`WinSpliter/Tools/<tool-id>/` に `tool.json` とentryPointを置き、設定画面の「ツール再読込」を押します。MainForm.csの変更は不要です。

対応typeは `python`、`powershell`、`executable`、protocolは `jsonl-stdio-v1` です。Python検索順は、設定値、`Tools/python/python.exe`、`py.exe`、`python.exe`です。

初回起動時にはmanifestのcapability一覧を表示します。許可はtool IDとmanifest SHA-256に関連付けて保存され、manifest変更時は再確認されます。

外部スクリプトは通常ユーザー権限で動作します。これは完全なサンドボックスではないため、信頼できるツールだけを配置してください。

同梱サンプル:

- `unified-input`: tkinter製の複数Pane統一入力
- `workspace-info`: 現在のPane情報を表示する読み取り専用ツール
