# WinSpliter Script Tool Protocol v1

WinSpliter v0.88 の外部ツール通信は、標準入力・標準出力による JSON Lines です。stdout は1行1 JSONオブジェクト専用で、通常ログは stderr に出力します。

## 起動

ホストは `host.initialize` 通知を送り、`protocolVersion`、`toolId`、`sessionId`、`workspaceId`、言語、DPIを通知します。

## API

- `workspace.getContext`, `workspace.getActive`
- `pane.list`, `pane.get`, `pane.validate`, `pane.resolvePoint`, `pane.getWindowAtPoint`
- `pointer.capture`
- `input.click`, `input.paste`, `input.key`
- `clipboard.setTemporary`, `clipboard.restore`
- `host.cancel`, `host.closeTool`

HWNDは `0x...` 形式の文字列です。Paneへのクリックは保存済み相対座標だけを受け付け、任意デスクトップ座標は受け付けません。`input.key`は Enter、Ctrl+Enter、Escape、Tab のみに限定しています。

## 制限

メッセージ最大1 MiB、JSON深さ32、entryPointはツールディレクトリ内のみです。ネットワークパスとパストラバーサルは拒否します。manifestで宣言されていないcapabilityのAPIは拒否されます。
