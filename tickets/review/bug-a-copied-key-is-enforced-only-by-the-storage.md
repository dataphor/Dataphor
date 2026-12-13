description: A table created by copying a query is now checked against its own uniqueness rule by the database engine, so it can no longer end up holding two rows where it claims to hold one - and such a table can be used again after the server restarts, where before the first statement that mentioned it killed the server process outright.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/CopiedKeyEnforcementTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/d4-language.md, docs/architecture/catalog-and-store.md, tools/docs-migration-notes/pages.tsv
----
## What landed

D4 has two ways to put a table into a device: naming its columns, or taking its columns and rows from an expression (`create table B in SomeDevice from (SomeQuery);`). The second form copies the expression's keys through `Schema.TableVar.CopyTableVar`, which marks every copied key **inherited**; `Compiler.CompileTableVarKeyConstraints` skips an inherited key, so no key constraint was compiled for any copied key. Two failures came out of that one omission - a table that claimed to hold one row holding two, and a table that killed the server process on the first statement that mentioned it after a restart, because compiling that constraint is also what *records* the schema objects the constraint needs as dependencies of the table.

Three changes in `src/engine/DAE/Compiling/Compiler.cs`, all inside the `from` arm of `CompileCreateTableStatement` or beside it; nothing else in the tree changed behaviour.

- **`MakeCopiedKeysTheTablesOwn`** (new private helper beside `NarrowCopiedKeysToWhatTheDeviceCanHold`, called immediately after it). Sets `IsInherited = false` on every surviving key, so the existing `CompileTableVarKeyConstraints` call compiles a constraint for each. It also sets `Enforced` from the copied metadata, the way `CompileKeyDefinition` does for a declared key - **this is the one thing the ticket did not ask for, and it is here for a reason** (see *Where the implementation went beyond the ticket* below). It is not excepted in a loading context, because a declared table has its key constraints compiled whether or not a catalog is loading.
- **`AttachCopiedOrderSortDependencies`** (new private helper, called where the creation object is pushed, beside the loop that attaches the column scalar types). Records each copied order column's sort, mirroring both branches of `CompileOrderColumnDefinitions`: the sort itself for a default sort, the sort's own dependencies for one the writer defined (which is what the stored definition carries, per `Schema.OrderColumn.EmitStatement`). This is the ticket's second arm.
- **The `NOTE:` above the `CompileTableVarKeyConstraints` call was replaced**, because this change removes its premise, and the last paragraph of `NarrowCopiedKeysToWhatTheDeviceCanHold`'s remark was corrected for the same reason. The new `NOTE:` carries the measured per-row cost and the escape hatch, and says why the escape may not be applied to an inferred key.

## What a user sees

```
create table A { PID : Integer, key { PID } };
insert row { 1 PID } into A;
create table B from (A);
insert row { 1 PID } into B;
```

The last statement is now refused with *The table B already has a row with PID (1).* - the engine's own key violation - where before it was refused by the in-memory device's index with *Internal Index Error: "Duplicate key violation."*, and in a SQL device holding a table identified by no columns it was not refused at all. Restart the server and `B` is usable, where before the first statement mentioning it printed `Stack overflow.` and the process died. `Keys(B)` reports the key as not inherited and `alter table B { drop key { PID } }` is allowed, both of which previously only became true after a restart.

## Where the implementation went beyond the ticket

One addition, and it is the thing to review hardest: **`Enforced` is read from the copied key's metadata.** Without it, a source key tagged `DAE.Enforced = "false"` - the "let the storage do it" shape, which `SystemCatalog.d4` itself uses - would gain a key constraint in the session that copied it and lose it again on the next server start, because the stored definition carries the tag and `CompileKeyDefinition` reads it. That is the same kind of before/after-restart divergence this ticket exists to remove, pointing the other way, and it would also have broken the ticket's own acceptance invariant for that shape. Measured (by hand, 2026-12-12): `create table AE { PID : Integer, key { PID } tags { DAE.Enforced = 'false' } }; create table BE from (AE);` and the declared equivalent `CE` all record the same 2 dependencies, and `Keys(BE)` reports `Enforced false, IsInherited false`. Without the `GetEnforced` call `BE` would have recorded 11.

`IsSparse` was deliberately **not** given the same treatment, and that is parked as a `NOTE:` tripwire on the helper: the flag is copied but is not part of what the catalog stores, so a copied key that is sparse without a `DAE.IsSparse` tag would be enforced sparsely in the creating session and strictly afterwards. No shape probed produced one (an outer join's inferred key came through non-sparse), so it is recorded rather than handled.

## Tests

| Test | What it verifies |
|---|---|
| `CopiedKeyEnforcementTest.TheEngineRefusesADuplicateRowInTheSessionThatCopiedTheTable` | Failure 1's engine half: the duplicate is refused by a constraint the engine compiled (error code 104232, `GeneralConstraintViolation`) and with the key's own message, not by the storage. At HEAD it fails with the in-memory device's *Internal Index Error: "Duplicate key violation."* |
| `CopiedKeyEnforcementTest.ACopiedTableIsUsableAndItsKeyEnforcedAfterARestart` | Failure 2: `Server.Stop()`/`Start()` over one instance directory, then an insert (which is the first mention of the copied table and so where its stored definition is recompiled), then the duplicate refused. At HEAD the whole test host dies - measured: `Test Run Aborted` with an `EmitEqualNode`/`EmitBinaryNode` trace |
| `CopiedKeyEnforcementTest.ACopiedTableRecordsTheSameDependenciesAsADeclaredOne` | The invariant both failures reduce to, read out of the `System.ObjectDependencies` catalog table in both directions. One case covers both arms: at HEAD it names all ten missing dependencies, `System.StringUniqueSort` - the copied order's sort, the second arm - among them |
| `LivePGSQLDeviceTest.ACopiedKeyOfNoColumnsStillHoldsTheTableToOneRow` | Failure 1 end to end: a table of one `Binary` column copied from a query, the second identical insert refused with error 104151, and one row in the database afterwards. **Run against a live PostgreSQL 16.2 server** (see below): passes with the fix, fails at HEAD with *a second identical row was accepted into a table that can hold only one* |

Four cases, one per behaviour, each measured to fail (or kill the process) at HEAD by restoring `HEAD:src/engine/DAE/Compiling/Compiler.cs`, rebuilding the test project and running them - then restoring the fix and rebuilding. No existing test was changed and no expected value was edited.

The prereq's guard cases on the *inferred*-key path still pass unchanged: `Table.CreateFromKeylessWithRow` and `DuplicateRowAgainstNarrowedKey` in both `MSSQLDeviceTranslationGoldenTests` and `PGSQLDeviceTranslationGoldenTests`, which between them rule out buying the new per-row cost back by skipping validation during the copy.

## How to validate by hand

Server-free, through `artifacts/layout/debug/bin/dataphor.exe d4 run --in-process` over a copied `Libraries` folder and a scratch instance directory (two runs over the *same* instance directory are the cheap restart):

```
create table A { PID : Integer, key { PID } };
insert row { 1 PID } into A;
create table B from (A);
create table AO { PID : Integer, Payload : String, key { PID }, order { Payload } };
create table BO from (AO);
```

Then, in a second process over the same instance directory, `insert row { 3 PID } into B;` twice: the first succeeds (the in-memory device starts empty), the second reports *The table B already has a row with PID (3).* The dependency halves are readable straight out of the store with python's `sqlite3` over `<instance>/Catalog/DAECatalog.sqlite`: `General.A` and `General.B` both record 11 dependencies, name for name, and `General.AO` and `General.BO` both record 13 - at `HEAD` the copies record 2 and 3.

## Known gaps, carried forward

- **The per-row cost figure is the fix stage's, not re-measured here.** "Roughly doubles, ~19 to ~40 microseconds a row on the in-memory device over 100,000 rows, Debug" is quoted in the new `NOTE:` from the ticket's own measurement of the same one-line probe this implements. The SQL-device factor - a database round-trip per row instead of a memory-index probe - is unmeasured and said to be unmeasured.
- **A copied *order* is still marked inherited.** Only keys were made the table's own. So `Orders(B)` still reports `IsInherited` as true before a restart and false after it, and `alter table B { drop order { ... } }` is still refused until a restart. That asymmetry is pre-existing and unchanged by this diff - the restart's behaviour is identical either way - and no failure follows from it, since the orders are emitted into the stored definition regardless. Deliberately out of scope: flipping it would change what `alter table` accepts for no demonstrated defect.
- **The unbounded `EmitEqualNode`/`EmitBinaryNode` recursion is untouched**, and it is what turns a missing dependency into a dead process rather than an error. It is already owned by `tickets/backlog/debt-a-keyless-table-variable-crashes-the-engine`, whose "second trigger" arm is this ticket's own reproduction and already says that closing this route returns the hazard to latent. No new ticket filed, and nothing appended - that arm already predicts exactly what landed here.
- **`docs/migration-notes/d4-language.md` is now at exactly 4,000 of its 4,000 words.** The entry was cut twice to fit the 155 words that were free. The next ticket owing an entry on that page has to split a child out of it first, by the method in `tools/docs-migration-notes/README.md`; `docs/migration-notes/d4-language/` already holds four child pages. `docs/architecture/catalog-and-store.md` went from 1,451 to 1,487 of 1,500 - one sentence, the dependency invariant.
- **Only PostgreSQL was exercised live.** The SQL Server side of Failure 1 is covered by the server-free golden corpus and by inference from the shared `SQLDevice` code, not by a run against SQL Server.
- **No test pins the engine's key-violation *message* for a key of no columns**, because that shape gets no custom message at all: the live case asserts error code 104151, as the prereq's golden case does.

## Build and tests

- `dotnet build Dataphor.slnx` - 0 errors, 203 warnings, the same count as `HEAD` before the change.
- **Targeted only**, as the stage's rule asks; the wider regression run is review's. `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CopiedKeyEnforcementTest|FullyQualifiedName~StoreRebuildWorkflowTest|FullyQualifiedName~CatalogStoreTest|FullyQualifiedName~DeviceTranslationGoldenTests|Name=CreateTableFrom|Name=Tables|Name=Constraints|Name=Orders"` - 50 tests, 50 passed, 2.2 minutes. (`DeviceTranslationGoldenTests` matches both device subclasses; the four coverage scripts were confirmed to be picked up by that filter, 5 cases including a second `Tables`.)
- The live PostgreSQL case: `DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15437;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest.ACopiedKeyOfNoColumnsStillHoldsTheTableToOneRow"` against a throwaway PostgreSQL 16.2 cluster started with the installed binaries (`initdb --auth=trust` on a spare port; the recipe is in the agent's own notes) - 1 test, passed with the fix and failed at HEAD. The cluster was stopped afterwards.
- `python tools/docs-migration-notes/check_notes.py` - 325 entries on 30 pages, 0 errors (the new entry's `pages.tsv` line was added). `python tools/docs-size-check/check_size.py` - 58 files, 0 over the limit.
- No pre-existing failure surfaced, so no `tickets/.pre-existing-error.md` was written.

## What review should go at

- **The `Enforced` addition above** - whether reading the tag here is right, or whether it belongs in `CopyTableVar` (where it would also change what a view's inferred key reports), or whether it should not be here at all.
- **Whether `MakeCopiedKeysTheTablesOwn` is safe in a loading context.** It is called unconditionally, unlike the narrowing beside it. The argument is parity with the declared form; the thing to check is whether any path replays a `create table ... from` while a catalog is loading (the prereq's review concluded such a table is scripted as the column-naming form, so it should not arise, and the measured restarts behave).
- **Whether the sort-dependency helper's two branches really match `CompileOrderColumnDefinitions`** for a copied order carrying a sort the writer defined. That branch is not exercised by any test: every order in the new cases takes the default sort.
- **The `IsSparse` tripwire** - whether a shape exists that produces a sparse copied key with no `DAE.IsSparse` tag, which would make it a defect rather than a tripwire. One outer-join shape was probed and did not.
