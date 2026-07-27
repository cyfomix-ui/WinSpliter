# WinSpliter v0.88

## Build fix

`NativeMethods.cs` に追加された Win32 入力構造体の `StructLayout` 属性で、WinSpliter 独自の `LayoutKind` 列挙型が `System.Runtime.InteropServices.LayoutKind` を隠していました。

以下の型では完全修飾名を使用するよう修正しました。

- `MSLLHOOKSTRUCT`
- `INPUT`
- `InputUnion`
- `MOUSEINPUT`
- `KEYBDINPUT`

これにより CS0117、CS0636 の原因となった型解決の衝突を除去しています。
