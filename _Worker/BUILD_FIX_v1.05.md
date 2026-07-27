# WinSpliter v1.06 build fix

- NativeMethods.cs の StructLayout 属性で、プロジェクト独自の WinSpliter.LayoutKind が解決される名前衝突を回避。
- System.Runtime.InteropServices.LayoutKind.Sequential / Explicit を完全修飾。
- バージョン表示・Assembly/FileVersion・README を v1.06 へ統一。
- 機能変更なし。
