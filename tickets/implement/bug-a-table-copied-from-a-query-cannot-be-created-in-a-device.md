description: Creating a table in a SQL Server or PostgreSQL database by copying the rows of a query fails when the query has a picture or document column in it, saying the database cannot compare that column. The same table written out column by column works, and the copy form should behave the same way.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL/, tests/goldens/devices/PGSQL/, docs/migration-notes/d4-language.md, tools/docs-migration-notes/pages.tsv, docs/architecture/devices.md
difficulty: medium
repro: verified
----
## What a user sees

D4 has two ways to write a table into a device. One names the columns:

```
create table T in MSSQLDevice { ID : Integer, Payload : Binary };
```

The other takes its columns, and its rows, from an expression:

```
create table T in MSSQLDevice from (SomeQuery);
```

Neither says which columns identify a row, so the engine works that out. Since `bug-a-keyless-table-of-pictures-cannot-be-created-in-a-device` the first form works: the engine identifies the table by the columns the device itself can compare, leaves the picture column out, and the table is created. The second form is refused:

```
Table "MSSQLDevice.ProbeCreateFromKeyless" cannot be stored in device "MSSQLDevice.GoldenDevice"
because the device does not support comparison for the type "System.Binary" of key column "PPayload".
```

Measured 2026-12-10 on `modernization`, by adding one temporary probe to the device translation golden fixture - no database server involved, and the probe was reverted. Both SQL devices give that error, identically, for both of

```
create table ProbeCreateFromKeyless in GoldenDevice from (table of { PID : Integer, PPayload : Binary } { });
create table ProbeCreateFromBinaryOnly in GoldenDevice from (table of { PPayload : Binary } { });
```

while the same statement over an expression with no picture column in it (`from (table of { PID : Integer } { })`, `from (NotInDevice)`) runs and gets `key { .PID }` / `key { .ID }`. Before `bug-binary-comparison-needs-the-mssql-device` taught the engine to order `Binary` and `Graphic`, both forms worked.

## Why

The two forms take different routes to a key.

The column-naming form infers one, and `Compiler.InferKey` (`src/engine/DAE/Compiling/Compiler.cs:3288`) narrows that inference to the columns the device can compare.

The `from` form never infers: `Schema.TableVar.CopyTableVar` (`src/engine/DAE/Schema/TableVar.cs:2616`) copies the expression's own keys onto the new table verbatim, and those are whatever the *engine* inferred for the expression - which, since the engine learned to order `Binary`, includes the picture column. `Schema.Device.CheckSupported` then refuses the copied key, at the `CheckSupported` call that follows `CopyTableVar` in the `from` arm of `Compiler.CompileCreateTableStatement` (`src/engine/DAE/Compiling/Compiler.cs:4421`; the column-naming form's own call is at `:4339`). That one place - a copied key reaching a device that cannot hold it - is the site to change. `CopyTableVar` itself is left alone: it also serves views and inferences that are never stored, and should keep copying faithfully.

## What to do about it, and why

**Narrow the copied keys to what the device can hold, and enforce the narrowed key.** Two arms, both in the `from` arm of `CompileCreateTableStatement`:

1. After `CopyTableVar` and before the insert node is built, drop every copied key that has a column the device cannot compare (`device.SupportsComparison`). If that leaves no keys, add `Compiler.InferKey(plan, node.Table)` - the same device-aware inference the column-naming form uses. `CheckSupported` then has nothing left to refuse from this arm and stays where it is; it still refuses a column whose *type* the device does not map, which is its other job.

2. Compile a key constraint for the key arm 1 inferred, by calling `Compiler.CompileTableVarKeyConstraints(plan, node.Table)` the way `CompileCreateTableVarStatement` does (inside `plan.PushGlobalContext()`, and only when `!plan.IsEngine`). That method skips `IsInherited` keys and every copied key is `IsInherited`, so this touches exactly the key arm 1 inferred and nothing else - it is a no-op for every `create table ... from` that arm 1 did not change.

Dropping rather than trimming is deliberate: a key with the offending column removed is a *stronger* constraint, and where the source has two keys and the device can hold one of them (measured: a source keyed `{ PID }` and `{ PPayload }` is refused today) trimming the second would produce a key of no columns beside a perfectly good `{ PID }`. Dropping keeps `{ PID }` and loses only the key the device could never have held.

### The question the fix ticket asked, and the answer

A narrowed key is a stronger constraint than the one it replaces: if the expression yields two rows with the same `PID` and different payloads, a table keyed `{ PID }` cannot hold both. **That is the right answer, and arm 2 is what makes it an honest one.** The reasoning:

- It is what the pre-regression engine did, and what the column-naming form does today. The engine's key for a keyless table expression was always a guess ("every column I can compare"); the regression widened the guess, and this narrows it back for the one case where the storage has the final say. Neither guess was ever sound, so the strengthening is inherent to key inference and not something this change introduces.
- Refusing the statement up front instead would re-break the very statement this ticket exists to fix: the narrowing is not detectable as "safe" or "unsafe" before the rows are seen, so an up-front refusal would have to refuse every `create table ... from` over an expression with a picture column in it - which is where we started.
- With arm 2 the failure is the engine's own key violation, measured on an equivalent table: *The table T already has a row with PID (1).* for a key with columns, and *Violation of insert transition for constraint "Key" defined on table "T"* for a key of no columns. Both name the key, which is what the fix ticket asked for.

**Arm 2 is not optional, because without it the narrowing creates a table that contradicts its own definition.** The keys a `from` form copies are not enforced by the engine at all - `CompileTableVarKeyConstraints` only compiles a constraint for a key that is not `IsInherited`, and the `from` arm never calls `CompileCreateTableVarStatement` in the first place. Measured 2026-12-10: inserting a duplicate into a table whose key was *declared* fails with the engine's message above, while inserting one into a table whose key was *copied* fails only with the storage's - `Internal Index Error: "Duplicate key violation."` from the in-memory device's index. For a SQL device the storage is the unique index the device creates per key, and a key of no columns gets **no index** (`SQLDevice.TranslateCreateTable` creates an index only for a key with `key.Columns.Count > 0`; measured in the recorded DDL: `create table "ProbeDeviceFromEmptyKey" ( "Payload" image not null );` and nothing else). So without arm 2, `create table T in MSSQLDevice from (<two rows of nothing but pictures>)` would create a table declared `key {  }`, insert both rows, and leave a stored table whose own catalog definition is false of its data.

That gap is wider than this ticket and survives it for *copied* keys; it is filed separately as `bug-a-copied-key-is-enforced-only-by-the-storage`, which resolves at this same site. Read this ticket's commit before taking that one.

### Already settled, so do not spend time on it

- **`create table ... from` cannot carry a `key` clause of its own.** The grammar is `create table <name> [in <device>] from <expression> <metadata>`, with the definition list and the `from` clause mutually exclusive (`Parser.CreateTableStatement`, `src/engine/DAE/Language.D4/Parser.cs:4276`). Verified: the statement with a trailing `{ key { PID } }` is a syntax error. So there is no writer-named key for this form to preserve, which is the other half of why substituting the engine's own is within the engine's remit - and why the migration note's current advice is impossible to follow (below).
- **A view over the same expression is unaffected, and needs no change.** Verified: `create view V (table of { PID : Integer, PPayload : Binary } { });` runs today. The view arm of `CompileCreateTableStatement`'s sibling never calls `CheckSupported` - a view has no device and is not stored.
- **A table selector carries no orders**, so the orders `CopyTableVar` also copies are empty for the reproduction. Still worth one look once the fix is in: read `Script(ObjectName(...))` of the two new corpus tables and confirm no `order` clause over a picture column appears. If one does, say so in the handoff rather than widening this ticket - `CheckSupported` does not look at orders, so it is a separate question.
- **A compiler warning on the narrowing was considered and rejected.** `plan.Messages` would carry one, but the column-naming form narrows silently and the two forms should behave the same; it would also mean a new error code, which is a compatibility surface.

## Records to update

- **`docs/migration-notes/d4-language.md`** - the `Binary`/`Graphic` entry (the one whose `Look for` cell is `` `Binary`, `Graphic`, `create table`, `MSSQLBinary` ``). Its *What to do* cell says a `create table ... from` "still needs an explicit clause", which is both out of date once this lands and impossible to follow even now, since that form takes no `key` clause - the workaround today is to write the columns out and insert. Its *Change* cell's sentence "A table held in a SQL device infers its key from the columns *that device* can compare" should say that this is now true of both forms, the second by narrowing what it copies. Editing the *Change* cell changes the `pages.tsv` key, so copy the new key out of `python tools/docs-migration-notes/check_notes.py` into `tools/docs-migration-notes/pages.tsv`. No new entry: the entry that exists is the one whose claim changes, and this page had 3,961 of its 4,000 words on 2026-12-10 (re-measure), so the edit should come out net shorter.
- **`docs/architecture/devices.md`** - the paragraph *The key a device table infers is over what the device can compare* says it of "a declaration with no `key` clause", which reads as covering both forms. It should say which form infers and which copies, and that a copied key the device cannot hold is dropped so the inference takes over. The page measured 1,082 of its 1,500 words on 2026-12-10, so the sentence fits and no split is needed.
- **`Compiler.InferKey`'s remark** carries a sentence ending "- bug-a-table-copied-from-a-query-cannot-be-created-in-a-device", pointing at this gap. Replace it with what is true after the fix.

## Tests

The reproduction belongs in the device translation golden corpus beside `Table.KeylessWithBinary` and `Table.KeylessBinaryOnly`: it needs no database server, and the corpus is shared so both SQL devices get it. Two statement cases, each with a zero-row source so that nothing asks the recorder to answer a read:

- `Table.CreateFromKeyless` - `create table CreateFromKeyless in GoldenDevice from (table of { PID : Integer, PPayload : Binary } { });` whose golden should show the create and a unique index over `PID` alone.
- `Table.CreateFromBinaryOnly` - `create table CreateFromBinaryOnly in GoldenDevice from (table of { PPayload : Binary } { });` whose golden should show the create and no index.

Both fail to compile today, which is what they are there for. Write the goldens with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1` and read every line of the diff before committing it; no existing golden should change.

What key was inferred is not visible in SQL that omits a column, so extend `TheInferredKeyIsOverWhatTheDeviceCanCompare` (or add one sibling test - one test per behaviour, your call) to assert `key { .PID }` and `key {  }` in `Script(ObjectName(...))` of the two new tables, the way it already does for the column-naming pair.

Arm 2 - that the narrowed key is enforced - has no server-free home as cheap as those. Two options, in order of preference: arm the recorder the way the `DML.Insert` case does (`SQLRecorderArmCursor('case when not(exists(', ...)`) so that a one-row source's golden *shows* the engine's key check being issued, which is the evidence; or add a case to `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`, which runs against a real PostgreSQL server and skips without one. Do not leave the arm with no test at all, and say in the handoff which route you took.

Nothing is owed for the view or for the absent `key` clause on the `from` form: the first is unchanged behaviour and the second is the parser's, which the parser's own tests cover.

## TODO

### Phase 1 - the fix

- Add the narrowing to the `from` arm of `Compiler.CompileCreateTableStatement`, immediately after `node.Table.CopyTableVar(plan, (TableNode)fromNode)`: drop each key with a column `node.Table.Device.SupportsComparison` says no to, and add `InferKey(plan, node.Table)` if none is left. A named private helper beside `InferKey` rather than an inline loop, with a remark saying why dropping and not trimming.
- Compile the key constraint for the inferred key after the existing `CheckSupported` call, mirroring `CompileCreateTableVarStatement`: `plan.PushGlobalContext()`, `if (!plan.IsEngine) CompileTableVarKeyConstraints(plan, node.Table);`, pop. Check whether the surrounding code already provides a global context before adding one.
- Leave `CopyTableVar` and `CheckSupported` themselves untouched.
- Update `Compiler.InferKey`'s remark - the sentence naming this ticket is now wrong.

### Phase 2 - the tests

- Add the two statement cases to `StatementCases` in `tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs`, with a comment saying what they hold and that both failed to compile before this ticket.
- Write the four goldens (two cases x two devices) with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1`; UTF-8 with no byte-order mark and newline endings, like their siblings. Read the diff; confirm no existing golden moved.
- Assert the inferred key of each new table through `Script(ObjectName(...))`.
- Pin the enforcement of the narrowed key by one of the two routes above.

### Phase 3 - the records

- Correct the `Binary`/`Graphic` entry on `docs/migration-notes/d4-language.md` (both cells), then update `tools/docs-migration-notes/pages.tsv` from `check_notes.py`'s reported key and re-run it to 0 errors.
- Add the two-forms distinction to `docs/architecture/devices.md`.
- `python tools/docs-size-check/check_size.py` and `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` clean.

### Phase 4 - build and the targeted tests

- `dotnet build Dataphor.slnx` - 0 errors, no new warning.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~DeviceTranslationGoldenTests"` - the fixture that holds the reproduction.
- The existing tests over the files changed: `dotnet test tests/DAE.Server.Tests --no-build --filter "Name=CreateTableFrom|Name=BinaryComparison|Name=Tables|Name=Views|Name=Constraints|Name=DeferredConstraintsWithKeys|Name=JoinKeyInference|Name=KeyAffectingUpdate"`, plus `FullyQualifiedName~LivePGSQLDeviceTest` if you took the live-test route. `CreateTableFrom.d4` is the coverage script for this very statement in the in-memory device, where nothing narrows - it is the net under "a `from` form whose key the device can hold is untouched".
- Name the filters you used in the handoff. No part commands and no whole test project: this is an implement stage, and the wider ring is review's.
