# WinSpliter v0.67 実装修正報告

## 直接原因
v0.65の初期スタック構築は、フレーム直前のHWNDをアンカーにしましたが、そのHWNDが今回移動するmanaged配列自身である場合がありました。その管理HWNDをアンカーとして他を配置した後、ループ後半でアンカー自身も移動し、構築済みの相対順序を壊していました。

## 修正
- フレームからGW_HWNDPREV方向へ探索し、managedセットに含まれるHWNDを全て飛ばして安定した非managedアンカーを選択。
- 全管理HWNDを同じ安定アンカー直後へ `SetWindowPos + SWP_NOACTIVATE` で配置。
- 配置直後ではなく、全配置完了後に別ループで全HWNDを検証。
- CompleteSessionRestore最終段で確定済みDockRectangleScreenへ座標だけを強制同期。
- AttachWindowをbool化し、無効HWND、非対象、別ワークスペースclaim、同一フォーム別Pane、成功、Attach後消滅をInformationログで区別。

## 維持事項
BringWindowToTop、管理アプリへのSetForegroundWindow、TopMostパルス、RDW_ALLCHILDRENは使用していません。通常時の前景条件とExplorer Shell遷移220ms保留も維持しています。
