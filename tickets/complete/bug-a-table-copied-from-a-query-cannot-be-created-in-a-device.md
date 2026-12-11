description: Creating a table in a SQL Server or PostgreSQL database by copying the rows of a query used to fail when the query had a picture or document column in it. It now works, by identifying the new table the same way the engine already identifies one written out column by column.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL/, tests/goldens/devices/PGSQL/, docs/migration-notes/d4-language.md, tools/docs-migration-notes/pages.tsv, docs/architecture/devices.md
----
## What landed

D4 has two ways to put a table into a device. One names the columns (`create table T in MSSQLDevice { ID : Integer, Payload : Binary };`); the other takes its columns and its rows from an expression (`create table T in MSSQLDevice from (SomeQuery);`). Neither says which columns identify a row, so the engine works that out. The first form asks the device - it identifies the table by the columns the device itself can compare, which leaves a picture column out. The second form never asked: it copied the expression's own keys, which are the *engine's* inference and have included picture columns since the engine learned to order `Binary` and `Graphic`, and the device then refused to store such a key, failing the whole statement.

The `from` arm of `Compiler.CompileCreateTableStatement` now drops each copied key the device could not hold and falls back to the same device-aware inference when that leaves none, and the key it infers that way is compiled into a key constraint so the engine enforces it. `Schema.TableVar.CopyTableVar` and `Schema.Device.CheckSupported` are untouched.

Implementation commit: `ticket(implement): bug-a-table-copied-from-a-query-cannot-be-created-in-a-device`, plus this review's own commit.

- **`Compiler.NarrowCopiedKeysToWhatTheDeviceCanHold`** (new private helper beside `InferKey`, called immediately after `CopyTableVar`). Drops every copied key with a column the device answers no to from `SupportsComparison`, then adds `InferKey(plan, node.Table)` if that left none. Whole keys are dropped rather than trimmed: a key with the offending column removed is a *stronger* constraint than the source's, and where a source has two keys and the device can hold one, trimming the second would produce a key of no columns - a table of one row - beside a perfectly good `{ ID }`.
- **The inferred key is enforced**: `plan.PushGlobalContext()` / `if (!plan.IsEngine) CompileTableVarKeyConstraints(plan, node.Table)` / pop, after `CheckSupported`, mirroring `CompileCreateTableVarStatement`.
- Nothing is narrowed in a loading context, for `InferKey`'s reason: a stored table definition carries its keys explicitly.

## What a user sees

```
create table T in D from (table of { ID : Integer, Picture : Binary } { });
Script(ObjectName('T'))          -- key { .ID }, where this used to be an error
create table U in D from (table of { Picture : Binary } { });
Script(ObjectName('U'))          -- key {  }, a table of one row
```

Before the fix, both statements failed with *Table "MSSQLDevice.CreateFromKeyless" cannot be stored in device "MSSQLDevice.GoldenDevice" because the device does not support comparison for the type "System.Binary" of key column "PPayload"* - identically on both SQL devices. No database server takes part in any of this.

## Tests

Five additions, all server-free, in the shared device translation corpus so both SQL devices get them.

| Test | What it pins |
|---|---|
| `Table.CreateFromKeyless` statement case (+ its two goldens) | The statement compiles at all, and the SQL shows the create plus a unique index over `PID` alone |
| `Table.CreateFromBinaryOnly` statement case (+ its two goldens) | The same for a source of nothing but a picture column: the create, and no index, because the narrowed key has no columns |
| `Table.CreateFromKeylessWithRow` statement case (+ its two goldens) | The same statement with one row in the source. Its golden carries the engine's generated key-check select *and* the insert, which is the SQL evidence that a constraint was compiled; it is also the only case in the corpus that pins a `Binary` insert parameter |
| `DuplicateRowAgainstNarrowedKey` unsupported case | That the narrowed key is *enforced*: the recorder answers the key check with "a row is already there", so the source's single row must be refused with error 104151. Measured in the implement stage to fail with *expected error 104151, but the statement ran* when the constraint call is disabled |
| `TheKeyCopiedFromAnExpressionIsNarrowedToWhatTheDeviceCanHold` | What key each copied table actually got, read out of `Script(ObjectName(...))` - SQL that omits a column cannot say whether the key or the index lost it. This review added its fourth and fifth assertions (see findings) |

## Review findings

### Read first, then checked

The implement diff was read in full before the handoff summary: the 82-line compiler change in context (`CompileCreateTableStatement`'s whole `from` arm), all six new goldens, the test additions, and both edited documentation pages. Then these questions were put to the code.

- **Does the narrowing's placement leave a dependency unattached?** The handoff asked for this. `SQLDevice.SupportsComparison` calls `plan.AttachDependency` on the device's compare operator map when it answers yes (`libraries/SQLDevice/Source/SQLDevice.cs:1738`), and `Plan.AttachDependency` returns without doing anything when no creation object is pushed (`src/engine/DAE/Compiling/Plan.cs:772`) - which is the state the `from` arm is in at the call site. So the narrowing attaches nothing, and the `CheckSupported` a few lines later re-asks for every surviving key column *inside* the pushed region and does attach. The handoff's reasoning holds. One divergence it did not mention: `InferKey` asks the device about *every* column, not only key columns, so the column-naming form (which runs it inside the pushed region) attaches compare-map dependencies for non-key columns where the `from` form now does not. That is a difference with no failure behind it - a non-key column's compare map is not what the table's key rests on, and a query that sorts or restricts on such a column attaches its own dependencies - so it is recorded here and nowhere else.
- **Is the new key-constraint call safe for statements that already worked?** It is a strict no-op for all of them, which is the strongest safety property of this change and was not stated in the handoff. `CompileTableVarKeyConstraints` skips an `IsInherited` key, `CopyTableVar` marks every key it copies inherited (`src/engine/DAE/Schema/TableVar.cs:2663`), so the only key it can compile a constraint for is the one the narrowing inferred - and the narrowing infers one only when a copied key named a column the device could not compare, which is exactly what `CheckSupported` used to throw on. No `create table ... from` that compiled before gains a constraint, a per-row read, or a change in remotability.
- **Does the key-collection mutation hold?** Yes: a reverse index loop with `break` after `RemoveAt`, and `Keys.Removing` clears the dropped key's table-var back-reference. Nothing else in the arm holds those keys.
- **Does it survive the catalog?** `TableVar.EmitStatement` emits inherited keys as well as the rest when the statement is a `CreateTableStatement` (`src/engine/DAE/Schema/TableVar.cs:2818`), so the inferred key and the surviving copied keys are all written; a `from`-created table is scripted as the column-naming form, so a rebuild replays through that arm and compiles constraints for all of them. The `key {  }` shape replays too, and `TranslateCreateTable` still builds no index for it.
- **Does anything change for a non-SQL device?** No. `Schema.Device.SupportsComparison` is `true` for a device that stores D4 values natively, so for the in-memory, simple, temp and catalog devices nothing is dropped and nothing is inferred. The only visible change for them is `EnsureDeviceStarted` running a few lines earlier, and every statement that reaches the helper would have started the device moments later anyway.
- **Is the plan's state restored if the helper throws?** Yes - the creation object and the symbol window are both restored by the `finally` blocks the arm already had.
- **Documentation.** Both edited pages were read in full and the migration note's new claim checked against the code: a SQL device table keeps the key it had before this release whichever form created it, because the device-aware inference and the narrowing arrive at the same columns for every shape an existing application could have written. Sizes re-measured rather than taken from the handoff: `docs/migration-notes/d4-language.md` is 3,977 of its 4,000 words (23 of headroom - the next ticket with an entry for that page still has to cut a child first) and `docs/architecture/devices.md` 1,172 of 1,500.

### Fixed in this pass

- **The drop-versus-trim contract was unverified.** The helper's remark argues at length that a whole key is dropped rather than the offending column trimmed out of it, and no test distinguished the two: trimming would have given `Table.CreateFromKeyless` the same `key { .PID }`, `Table.CreateFromBinaryOnly` the same `key {  }`, and the enforcement case the same error. So the most interesting branch of the narrowing - a surviving sibling key keeping the table from collapsing to one row - was unheld. The fixture's set-up now creates a source outside the golden device keyed both over an Integer column and over a picture column, and the table copied from it; `TheKeyCopiedFromAnExpressionIsNarrowedToWhatTheDeviceCanHold` asserts the copy kept `key { .TID }` and gained no `key {  }`. Measured by patching the helper to trim: both devices then report `key { .TID }, key {  }` and the new assertion fails, so it pins the decision rather than passing either way. No golden was added - a trimmed key has no columns and so gets no index, which makes the SQL identical and a golden of it a restatement of `Table.CreateFromKeyless`.

### Filed

- **`bug-a-device-table-can-declare-a-sort-order-the-database-refuses`** (`tickets/backlog/`). `CheckSupported` walks a table's keys and refuses a column the device cannot compare, and never looks at the table's orders - but `SQLDevice.TranslateCreateTable` emits a `create index` per order exactly as it does per key. Verified on 2026-12-11 with a probe through the golden fixture, since removed: `create table P in MSSQLDevice { ID : Integer, Payload : Binary, key { ID }, order { Payload } };` compiles and the device emits `create index "IDX_P_Payload" on "P"("Payload")` over an `image` column, which no SQL Server will build. Pre-existing and independent of this change - no `from` is involved - but worth filing from here for two reasons: the second arm of that ticket is that `CopyTableVar` copies orders with no narrowing at all, so now that this ticket makes the `from` form succeed, a source carrying such an order reaches the database where the statement used to fail at compile. Filed at the boundary-invariant rung rather than as a point bug: the invariant is that a device table's orders, like its keys, are over columns the device can compare. The three tables this ticket's tests create carry no orders (probed in the implement stage), so nothing in the corpus reaches it. Site-claim grep over the open board found no ticket on `CheckSupported`; the nearest, `feat-let-a-sql-device-key-a-binary-column`, is a capability that would remove the case, not the missing check.

### Considered and not filed

- **A copied key of no columns survives the narrowing unenforced.** Such a key has no columns to check, so it is kept and stays inherited, no constraint is compiled, and `TranslateCreateTable` builds no index for it - nothing holds the table to one row. This is not new and is already the documented subject of `bug-a-copied-key-is-enforced-only-by-the-storage`, whose own reproduction sequence (`create table A in MSSQLDevice { P : Binary }; create table B in MSSQLDevice from (A);`) is exactly this shape. Checked that it still reproduces after this change, which it does; that ticket already names this one as its prerequisite and says to read its commit first, so no arm was appended.
- **`src/engine/DAE/Compiling/Compiler.cs` is 15,880 lines** (`wc -l`, 2026-12-11). Size debt far beyond this ticket's 82-line diff and not its to split; no ticket filed.
- **The new remarks are long** - about 40 lines of XML documentation for a 15-line helper, plus a 9-line comment at the call site. Kept: every paragraph states a why, a constraint or a non-obvious consequence rather than narrating a statement, and the length matches `InferKey`'s own remark beside it and the corpus comments in the fixture.
- **Trailing tabs on blank lines in the new helper.** The file already carries 1,343 such lines, so matching it is what the source-hygiene rule asks for.

### Nothing found

No correctness defect in the change itself. Every arm tried against it held: the key-collection mutation, the dropped keys' leftovers, the loading context, persistence and catalog rebuild, non-SQL devices, state restoration on a throw, and whether `CheckSupported` can still refuse a key the narrowing left behind (it cannot - the narrowing removes exactly the keys it would refuse). No test was cut: each of the five additions pins a distinct observable - three SQL shapes, the key shape, and the enforcement - and none restates the implementation or verifies a mock. No tripwire of this review's own was parked; the implement stage's `NOTE:` above the `CompileTableVarKeyConstraints` call stands, and its premise was verified at `src/engine/DAE/Schema/TableVar.cs:2663`.

## Known gaps, carried forward

- **The engine's key-violation message for a *narrowed* key is not pinned by any automated test.** `DuplicateRowAgainstNarrowedKey` asserts the error *code* 104151, the key-of-no-columns shape. The custom-message shape (*The table T already has a row with PID (1).*) was measured by hand in the fix stage and has no server-free home: the recorder answers one integer column and cannot answer "present" for the second row and "absent" for the first.
- **Copied keys that survive the narrowing are still enforced by the storage alone.** `bug-a-copied-key-is-enforced-only-by-the-storage`, same site, names this ticket as its prerequisite.
- **Nothing was run against a real database server.** What is pinned is the SQL the devices generate and the engine's own behaviour, not that SQL Server or PostgreSQL accepts the text; that is `test-device-live` and `LivePGSQLDeviceTest`'s job.
- **`feat-let-a-sql-device-key-a-binary-column` still owns "a device table of nothing but pictures holds one row".** This change makes the `from` form reach that state instead of failing; it does not improve the state itself.
- **Orders in a device table are not checked against the device at all** - the new backlog ticket above.

## Build and tests

- `dotnet build Dataphor.slnx` - 0 errors, 203 warnings, the same count as `HEAD` before the change.
- **One ring wider than implement, run once** (5.8 minutes, 204 tests, 201 passed, 0 failed): the implement stage's targeted set plus the neighbours a key-inference regression would show up in - `DeviceTranslationGoldenTests`, `DeviceColumnTypeMappingTests`, `CompiledScalarExpressionTest`, `D4EmitterRoundTripTest`, `StateScriptRoundTripTest`, `CatalogStoreTest`, `StoreRebuildWorkflowTest`, `CreateStatementTagRerunTest` and `ReferenceSignatureGoldenTest`, with the coverage scripts `CreateTableFrom`, `BinaryComparison`, `Tables`, `Views`, `Constraints`, `DeferredConstraintsWithKeys`, `DeferredConstraintChecking`, `JoinKeyInference`, `KeyAffectingUpdate`, `Orders`, `Sorts`, `References`, `ForeignSuperKeysAndConstantReferences`, `TransitionConstraints`, `TransitionConstraintWithNamedRowVariables`, `RowInsert`, `DML`, `Devices`, `SerializationTables`, `SerializationDevices`, `SerializationConstraints`, `SerializationReferences`, `SessionTables`, `SemiTables`, `TableIndexer`, `SystemCatalog` and `ViewUpdatability`. The catalog-store and rebuild fixtures are in because a key compiled into a constraint is written into the catalog store and replayed by a rebuild. No part commands - the diff changes one arm of one statement, not the lexer, parser or anything every script goes through.
- After this review's own test addition, the fixtures covering it were rerun: 20 tests, 20 passed.
- The 3 skips in the wide run (`Exceptions`, `ForeignSuperKeysAndConstantReferences`, `SerializationReferences`) are declared known-failures in `tests/DAE.Server.Tests/coverage-manifest.json` under `test-pre-3-1-scripts-policy`. No pre-existing failure surfaced, so no `tickets/.pre-existing-error.md` was written.
- `python tools/docs-migration-notes/check_notes.py` - 306 entries on 26 pages, 0 errors. `python tools/docs-size-check/check_size.py` - 52 files, 0 over the limit.
- No existing golden changed: `git status tests/goldens` is empty, and only the six new files were added by the implement commit.
