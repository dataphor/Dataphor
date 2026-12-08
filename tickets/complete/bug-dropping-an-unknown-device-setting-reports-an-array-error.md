description: Removing a storage device's setting by a name the device does not have now names the setting in the error instead of reporting an internal array failure, so an administrator's typo reads as a mistake in the statement rather than a server fault.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Language.D4/Language.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, tests/DAE.Server.Tests/DeviceClassAttributeNameErrorTest.cs, docs/migration-notes/d4-language.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
# A drop by an unknown attribute name names the attribute — landed

Some D4 objects are backed by a .NET class, and the statement that alters one carries a *class definition*: the class name plus named attributes that are applied to the live object as properties (an in-memory device's row limit is one). `alter device D alter class { drop "X" }` for a name the definition does not carry — which is what a typo looks like — used to read the attribute list at index `-1` and surface *Runtime error: Index was outside the bounds of the array*, naming neither the attribute nor the fact that a name was the problem. It now reports *Class attribute "X" not found.* (error code 107164), which is the error the same statement's `alter` arm already raised for the same condition.

The drop loop in `AlterNode.AlterClassDefinition` (`src/engine/DAE/Runtime.Instructions/DDLNodes.cs:1122`) reaches the attribute through `ClassAttributeDefinitions`' `this[string]` getter, which raises that error itself, and removes it by reference:

```csharp
classDefinition.Attributes.Remove(classDefinition.Attributes[attributeDefinition.AttributeName]);
```

No new error code and no changed one: the old behaviour was an unhandled `IndexOutOfRangeException` wrapped as a runtime error with no D4 code of its own, so nothing an application could be catching by code moved. Matching stays case-insensitive, because the getter and the old line use the same `IndexOf`. A statement that fails this way leaves the device exactly as it was — for a single drop because the read precedes the removal, and for a statement whose *later* drop fails because the alteration's undo instruction puts the definition back; both are now covered by tests.

The implement stage is commit `ticket(implement): bug-dropping-an-unknown-device-setting-reports-an-array-error`. The change an application can notice is on [the D4 language migration-notes page](../../docs/migration-notes/d4-language.md), with `Look for`: `alter class`, `drop`, `107164`.

## Review findings

The implement diff was read before the handoff was read, and the claims in it were re-measured rather than taken.

**Re-measured and confirmed.** `ValidatingBaseList.Remove(T)` is `RemoveAt(IndexOf(tempValue))` and its `IndexOf` compares with `Object.Equals`, which for `ClassAttributeDefinition` — no `Equals` override — is reference equality; the item comes out of the same list, so the removal can never be handed a `-1` of its own. The getter's `LanguageException.Codes.ClassAttributeNotFound` really is 107164 and really is what the `alter` arm reaches through the same getter. The parser does take several arms in one statement (`drop "A", drop "B"`), and the undo instruction really is constructed *before* `AlterNode.AlterClassDefinition` runs (`CatalogDeviceSession.cs:3013`), which is what makes a part-way failure undoable. The migration-notes entry and its `tools/docs-migration-notes/pages.tsv` key pass `check_notes.py`.

**One claim in the implement handoff was wrong and is corrected here**: it says the sibling ticket `bug-dropped-class-attribute-stays-on-the-live-object` sits in `fix/`. It sits in `tickets/blocked/` — the fix stage routed it there, because what a dropped attribute should leave the live object's property at is a judgment call a maintainer has to make. The code comment that points at it names the slug alone and so is unaffected; this is exactly why folder words do not belong in comments.

### Fixed in this pass

- **A comment claimed more than the code guarantees.** The new comment above the drop loop said "the read happens before the removal, so a bad name leaves the definition untouched". That holds for a statement with one drop; for `drop "MaxRowCount", drop "Bogus"` the first drop has already changed the definition when the second raises, and what puts it back is the implicit transaction's undo instruction, not the ordering. The comment now says why the throwing getter must stay (a tolerant removal would put the array failure back) and points at the instruction that owns part-way failure, instead of over-claiming.
- **That part-way case was unverified**, and it is the interaction between the new error and the undo instruction. `TestADropThatFailsKeepsTheAttributeItAlreadyDropped` creates the row limit, runs a statement whose second drop is a bad name, and asserts both that the catalog's emitted create statement still carries `"MaxRowCount" = "100"` and that the running device still enforces 100. It is the only test added in this pass.
- **The new fixture's summary described only half of what it now holds** ("what a class-definition statement reports") and says "and what it leaves behind" too.

### Found, and parked rather than filed

- **The engine's other name-keyed collections still report the array failure.** `grep -rn "this\[IndexOf(" --include=*.cs src/` finds eight getters that hand a `-1` straight to an indexer, so each reports *Index was outside the bounds of the array* for a name it does not hold; five more sites spell `RemoveAt(<lookup by name>)` the way the defect fixed here did. **No bad name was shown to reach any of them**: the one that looked reachable from D4 — `FileReferences.this[string]`, from `SystemSetLibraryDescriptorNode.RemoveLibraryFile` — is fed file names off the rows of the very table the delete is removing from, and the rest are either handed an item already taken from the list or guarded by a `Contains` first. A sweep of thirteen sites on unproven reachability is queue noise, and each one changes an error message, which is a compatibility surface. So this is a tripwire, not a ticket: a `NOTE:` now sits on `ClassAttributeDefinitions.this[string]` (`src/engine/DAE/Language.D4/Language.cs:5190`) — the getter that models the wanted behaviour — carrying the grep, what was checked, and the instruction to give any array error that does surface this shape.

### Checked, nothing found

- **Error paths and interactions.** The statement's implicit transaction rolls the failed drop back (measured by the new test, not only read). A name the class has a property of but no attribute recorded for — the fourth row of the implement ticket's table — still reports 107164 rather than `PropertyNotFound`, which is the error that fits a drop. `alter class { create "X" = "1", drop "X" }` in one statement still fails, because the arms run drops-then-alters-then-creates; that ordering is unchanged by this diff and the failure now at least names `X`.
- **Resource cleanup and type safety.** Nothing is allocated, opened or cast in the two changed lines.
- **Documentation.** Every file the change touches was read, including the ones it should have touched: the migration-notes entry is on the page that owns error codes, `docs/reference/d4-grammar.md` describes the syntax and says nothing about errors (so needs nothing), and no `docs/architecture/` page owns this behaviour. The comment-only edits need no note of their own.
- **Source hygiene.** The two changed engine files are pre-existing monoliths — `wc -l`: `DDLNodes.cs` 3,483 lines, `CatalogDeviceSession.cs` 4,226, `Language.cs` 5,779 (now 5,785 with the tripwire) — and this change adds two lines of code and nine of comment between them. No size ticket was filed: splitting any of the three serves no section of the modernization plan, and doing it as a drive-by on a two-line bug fix would be the wrong trade. CRLF line endings, tabs and each file's byte-order-mark state were verified unchanged byte for byte.
- **The implementer's test.** `TestDroppingAnUnknownAttributeReportsItByName` asserts by error code with the message checked for the name, which is the right layer — it pins the behaviour rather than the implementation, and the engine's wrapping is handled by `FindError` walking the chain. Kept as written; nothing was cut. The fixture derives from `DeviceClassAttributeFixture` and now uses two of its helpers, so the base class is earned.

### Not checked

- **The `alter` arm's two errors were not re-measured.** They are correct today, this change does not touch them, and the implement ticket's measured table is the record.
- **Nothing was driven by hand through a built server.** Every case runs through the in-process engine harness, which is the lowest layer that shows this behaviour.

## What was run

- `dotnet build Dataphor.slnx` — 0 errors, before and after the review's own edits.
- `dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~DeviceClassAttribute|FullyQualifiedName~CreateStatementTagRerun|FullyQualifiedName~ViewTagPrecedence|Name=LongAggregates"` — 18/18 in 27 s. One ring wider than the implement stage's set: the three class-attribute fixtures (including the new one) plus the two other fixtures over `DeviceClassAttributeFixture`, which exercise the same create-and-emit path for tags, and the coverage script whose register step alters a class attribute.
- `dotnet test tests/DAE.Server.Tests --filter "Name=Devices"` — 1/1. The device-area coverage script, because `tests/libraries/TestFramework.Coverage.Devices/Documents/Register.d4` alters a class attribute on `System.Temp` at registration (the implement handoff named `LongAggregates` as the only such script; this is a second one).
- `python tools/docs-migration-notes/check_notes.py` — 269 entries on 21 pages, 0 errors. `python tools/docs-size-check/check_size.py` — 45 files, 0 over the limit.
- `wc -w docs/migration-notes/*.md docs/migration-notes/*/*.md` — `d4-language.md` is 3,699 words against the 4,000-word cap and is the largest page in the set, 81 words ahead of the next. 301 words of room: the next entry fits, a prose section may not, and the page should be re-measured before anything longer goes on it.
- No pre-existing failure was met, so `tickets/.pre-existing-error.md` was not written.
