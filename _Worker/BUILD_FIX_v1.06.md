# WinSpliter v1.06 startup lifecycle fix

- 起動非同期処理を ApplicationContext コンストラクタから最初の Application.Idle へ移動。
- WinFormsSynchronizationContext 確立前にセッション復元がワーカースレッドへ継続する競合を解消。
- PaneBackingWindow の生成・表示・非表示・破棄を MainForm UI スレッドへ強制。
- SyncWindows と Region 更新にも UI スレッド境界ガードを追加。
- 復元失敗時のフォールバックWorkspace生成は、生存Workspaceが0件の場合だけ実行。
- バージョンを v1.06 へ統一。
