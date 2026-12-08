description: Removing a storage device's setting by a name the device does not have reports an internal array error instead of naming the setting, so an administrator's typo looks like a server fault rather than a mistake in the statement.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Language.D4/Language.cs, src/engine/DAE/Language/LanguageException.cs, tests/DAE.Server.Tests/DeviceClassAttributeFixture.cs, docs/migration-notes/d4-language.md
repro: verified
difficulty: easy
----
## What goes wrong

Some D4 objects are backed by a .NET class, and the statement that creates one carries a *class definition*: the class name plus named attributes that are applied to the live object as properties. A memory device's row limit is one of those, set by `alter device D alter class { create "MaxRowCount" = "100" }`, changed with `alter "MaxRowCount" = "…"` and removed with `drop "MaxRowCount"`.

Ask the `drop` form for a name the definition does not carry — which is what a typo looks like — and the server reports an internal failure instead of the mistake. Measured on 2026-12-08 against an in-process engine at commit `9b00cc8f`, driving the built command-line tool (`dataphor d4 run --in-process`) over a memory device named `RowLimitDevice`:

| Statement | What the server reports today |
|---|---|
| `alter device RowLimitDevice alter class { drop "Bogus" };` | `Runtime error: Index was outside the bounds of the array.` |
| `alter device RowLimitDevice alter class { drop "MaxRowCount" };` on a device that has no such attribute recorded | `Runtime error: Index was outside the bounds of the array.` |
| `alter device RowLimitDevice alter class { alter "Bogus" = "1" };` | `Class "MemoryDevice" does not contain a property named "Bogus".` |
| `alter device RowLimitDevice alter class { alter "IgnoreUnsupported" = "false" };` on a device that has no such attribute recorded | `Class attribute "IgnoreUnsupported" not found.` |

The first two say nothing about which name was wrong, or that a name was the problem at all. The last two are the same statement's `alter` form on the same two kinds of bad name, and both report it properly.

Nothing is corrupted. The failing read happens before the list is modified, so the stored definition is left exactly as it was, and the statement's own implicit transaction rolls back around it.

## Where it is, and which error is the right one

`AlterNode.AlterClassDefinition` (`src/engine/DAE/Runtime.Instructions/DDLNodes.cs:1119`, the `DropAttributes` loop) drops by

```csharp
classDefinition.Attributes.RemoveAt(classDefinition.Attributes.IndexOf(attributeDefinition.AttributeName));
```

`ClassAttributeDefinitions.IndexOf(string)` (`src/engine/DAE/Language.D4/Language.cs:5210`) returns `-1` for a name it does not hold, and the list's indexer turns `-1` into the array error.

The right error is **`ClassAttributeNotFound`** — `LanguageException.Codes.ClassAttributeNotFound`, number `107164`, text *Class attribute "<name>" not found.* The fourth row of the table above is where it comes from already: `ClassAttributeDefinitions`' own `this[string]` getter raises it (`Language.cs:5190-5208`), and the `alter` loop reaches its attribute through that getter.

The measurement matters here, because the two messages in the table are raised by two different things and only one of them fits a drop:

- *Class … does not contain a property named …* is `ClassLoader.SetProperty`'s `PropertyNotFound` (`src/engine/DAE/Device.Catalog/ClassLoader.cs:44`). The `alter` loop sets the live property before it touches the definition, so for a name that is not a property of the class at all, that is the error that gets there first. **A drop must not raise this one**: `drop "IgnoreUnsupported"` names a property the class really has, and there is still nothing to drop, which is the fourth row.
- *Class attribute … not found* is about the definition rather than the class, which is exactly what a drop is about: the one condition is "this definition carries no attribute of that name", whichever reason it does not.

So the fix raises an error the same statement already raises for the same condition. **No new error code**, and no change to an error code: today's behaviour is an unhandled `System.IndexOutOfRangeException` wrapped as a runtime error, with no D4 code of its own, so nothing an application can be catching by code is being moved. The matching is case-insensitive today (`IndexOf` compares with `OrdinalIgnoreCase`) and the indexer uses the same `IndexOf`, so routing the drop through the indexer keeps that.

## Why it is a ticket rather than a fix in the pass that found it

It changes what error a D4 statement raises, which this project's rules treat as a compatibility surface needing a ticket that says so explicitly. This ticket says so. The practical risk is small: nothing in this repository's libraries, samples or coverage scripts uses `alter class { drop … }` at all — a `grep` for `alter class` across `libraries/`, `samples/` and `tests/libraries/` finds three lines, all of them `alter "MaxRowCount" = "-1"` on `System.Temp` in test-library register steps.

## The other arm of the same loop

The same two lines have a second defect, which is **not** this ticket's: a *successful* drop takes the attribute out of the stored definition and leaves the live object's property at the value the dropped attribute gave it, so the running server goes on enforcing a setting its own catalog no longer holds. What a dropped attribute should leave the property at is an open question with three defensible answers, so it is parked for a maintainer as `blocked/bug-dropped-class-attribute-stays-on-the-live-object`, which keeps the original slug and carries the proposal.

The two arms are independent — this one does not depend on how that one is decided, and it is filed separately rather than waiting behind a decision it does not need. They do sit two lines apart, so whichever lands second rebases onto the other. There is a `NOTE:` immediately above the loop that points at the other arm; it still says `backlog/`, where the ticket used to live, and the folder word should come off it (keep the slug — that is what a reader greps).

## TODO

- Make the `DropAttributes` loop raise `ClassAttributeNotFound` for a name the definition does not carry, reusing `ClassAttributeDefinitions`' `this[string]` getter rather than restating the error — `classDefinition.Attributes.Remove(classDefinition.Attributes[attributeDefinition.AttributeName]);` reads the attribute through the throwing getter and removes it by reference (`ValidatingBaseList.Remove(T)` is `src/engine/Base/ValidatingBaseList.cs:128`). Keep the read before the removal, so a bad name still leaves the definition untouched.
- Take the stale `backlog/` folder word off the `NOTE:` above the loop, leaving the slug.
- Add the reproduction: one case in a new fixture over `DeviceClassAttributeFixture` (suggested `tests/DAE.Server.Tests/DeviceClassAttributeNameErrorTest.cs`, following the one-theme-per-fixture pattern of the two siblings `DeviceClassAttributeRollbackTest` and `DeviceClassAttributeRerunTest`). A memory device created, `alter class { drop "Bogus" }` executed, and the error asserted by code — `FindError(exception, 107164)` is `protected static` on `InProcessTestFixture` — plus that the message carries the name. No server needed. Add the file to `tests/DAE.Server.Tests/DAE.Server.Tests.csproj` only if that project does not glob its sources.
- Check the comment above `AlterClassDefinitionInstruction.RecordProperties` (`src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs:663`) while you are here: it justifies skipping an unreadable attribute name with "the alteration raises PropertyNotFound for such a name itself", which stays true of the create and alter arms and is now not the error the drop arm raises. One clause, or a word, is all it needs; the skip itself stays correct for a drop, because a drop that raises has changed nothing to undo.
- Do **not** add a case for the `alter` form's two errors: they are correct today and this change does not touch them. The table above is the record, so review need not re-measure them.
- Add one migration-notes entry under *D4 language* (`docs/migration-notes/d4-language.md`), which is the page that owns error codes. `Look for`: `alter class`, `drop`. Keep it short — the page measured 3,601 words with `wc -w` on 2026-12-08 against a 4,000-word cap, so there is room for one entry and not much more; splitting that page is not this ticket's business. Run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py` afterwards.
- Build (`dotnet build Dataphor.slnx`), then run the targeted tests only: `dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~DeviceClassAttribute"` (the new fixture and the two siblings over the same loop) and the one coverage script whose register step alters a class attribute, `dotnet test tests/DAE.Server.Tests --filter "Name=LongAggregates"`. Name the filters in the handoff.
