# WinSpliter v0.84 implementation

## Build correction

- Fixed `managed.Count` method-group compilation error by using the array `Length` property.
- Removed the unused `_wasWorkspaceForeground` field and its assignments.
- Reworked `TryGetFormLocked` to assign the nullable weak-reference target to a validated local before assigning the non-null `out MainForm` result.
- No functional changes were made to the v0.84 pane-region behavior inherited from v0.81.
