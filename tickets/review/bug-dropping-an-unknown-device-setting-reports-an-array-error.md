description: Removing a storage device's setting by a name the device does not have now reports the setting by name instead of an internal array error, so an administrator's typo reads as a mistake in the statement rather than a server fault.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, tests/DAE.Server.Tests/DeviceClassAttributeNameErrorTest.cs, docs/migration-notes/d4-language.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
## What changed

Some D4 objects are backed by a .NET class, and the statement that alters one carries a class definition: the class name plus named attributes applied to the live object as properties. `alter device D alter class { drop "X" }` for a name the definition does not carry used to read the attribute list at index `-1` and surface *Runtime error: Index was outside the bounds of the array*, naming neither the attribute nor the fact that a name was the problem.

The drop loop in `AlterNode.AlterClassDefinition` (`src/engine/DAE/Runtime.Instructions/DDLNodes.cs:1122`) now reads the attribute through `ClassAttributeDefinitions`' `this[string]` getter and removes it by reference:

```csharp
classDefinition.Attributes.Remove(classDefinition.Attributes[attributeDefinition.AttributeName]);
```

That getter already raises `LanguageException.Codes.ClassAttributeNotFound` (107164, *Class attribute "<name>" not found.*) — the same error the statement's `alter` arm raises for the same condition, reached through the same getter. No new error code and no changed code: the old behaviour was an unhandled `IndexOutOfRangeException` wrapped as a runtime error, with no D4 code of its own. Matching stays case-insensitive, because the getter uses the same `IndexOf`. The read still precedes the removal, so a bad name leaves the stored definition untouched.

Two comments were corrected alongside it: the `NOTE:` above the loop lost the stale `backlog/` folder word before the sibling ticket's slug (that ticket now sits in `fix/`), and the comment above `AlterClassDefinitionInstruction.RecordProperties` (`src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs:663`) no longer claims the alteration raises `PropertyNotFound` for every unreadable name — it now names both errors and says why the skip is still right for a drop (a drop that raises has changed nothing to undo).

## Testing

| Test | What it verifies |
|---|---|
| `tests/DAE.Server.Tests/DeviceClassAttributeNameErrorTest.TestDroppingAnUnknownAttributeReportsItByName` | The reproduction: `alter class { drop "Bogus" }` on a memory device raises error code 107164 and the message carries the name. Measured both ways: red with the old `RemoveAt(IndexOf(...))` line restored (no 107164 anywhere in the chain), green with the fix. |

Nothing else was added. The `alter` arm's two errors were already correct and are untouched; the implement ticket's table is the record of them, so there is no need to re-measure.

Build: `dotnet build Dataphor.slnx` — 0 errors. Targeted runs, both green:

- `dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~DeviceClassAttribute"` — 9 passed (the new fixture plus the two siblings over the same loop, `DeviceClassAttributeRollbackTest` and `DeviceClassAttributeRerunTest`).
- `dotnet test tests/DAE.Server.Tests --filter "Name=LongAggregates"` — 1 passed (the one coverage script whose register step alters a class attribute).

Documentation checks: `python tools/docs-migration-notes/check_notes.py` — 269 entries, 0 errors; `python tools/docs-size-check/check_size.py` — 45 files, 0 over the limit.

## Known gaps and what to look at

- The migration-notes entry on *D4 language* carries `Look for`: `alter class`, `drop`, `107164`. That page was 3,601 words before the entry against a 4,000-word cap; it is still under after it (`check_size.py` green), but it is the page nearest its cap and a reviewer adding prose there should re-measure.
- A new `pages.tsv` line (key `a3ab67ab3341`) assigns the entry to `d4-language.md`, as the record's rules require; the key is the hash of the `Change` cell, so any reword of that cell needs the key updated.
- The second defect two lines away — a *successful* drop leaves the live object's property at the dropped value — is deliberately not touched here. It is `fix/bug-dropped-class-attribute-stays-on-the-live-object`, which carries the proposal; the `NOTE:` above the loop points at it.
- No new tests for the `alter` arm, by the implement ticket's instruction.
