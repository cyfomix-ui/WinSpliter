# WinSpliter v1.04 build fix

- Fixed `CS0117` in `NativeMethods.cs`.
- The project defines its own `WinSpliter.LayoutKind` enum in `Models.cs`, which shadowed `System.Runtime.InteropServices.LayoutKind`.
- Qualified the `CURSORINFO` attribute as `System.Runtime.InteropServices.LayoutKind.Sequential`, matching the other native structures in the same file.
- No runtime behavior, settings, or version number was changed.
