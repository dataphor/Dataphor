description: A table created by copying a query never gets its uniqueness rule checked, so a database table that claims to hold one row can end up holding two; worse, once the server is restarted such a table cannot be used at all - the first statement that mentions it kills the server process outright.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Schema/TableVar.cs, tests/DAE.Server.Tests/StoreRebuildWorkflowTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/d4-language.md
repro: verified
----
## One cause, two failures

D4 has two ways to put a table into a device: naming its columns, or taking its columns and rows from an expression (`create table B in SomeDevice from (SomeQuery);`). The second form copies the expression's keys through `Schema.TableVar.CopyTableVar`, which marks every copied key **inherited** (`src/engine/DAE/Schema/TableVar.cs:2663`). `Compiler.CompileTableVarKeyConstraints` skips an inherited key (`src/engine/DAE/Compiling/Compiler.cs:3951`), so the `from` arm of `Compiler.CompileCreateTableStatement` compiles no key constraint for any copied key - the call it makes at `Compiler.cs:4490` is a deliberate no-op for them, which the comment above it says in so many words.

That single omission produces two separate failures, both verified on 2026-12-12 against `modernization` at `9a454288`.

**Failure 1 - the table's own definition becomes false of its data.** A table whose every column is a picture or a document is identified by *no columns at all* in a SQL device, because the device cannot compare those types; such a table is supposed to hold exactly one row. The engine compiles no constraint for the copied key, and `SQLDevice.TranslateCreateTable` builds a unique index only for a key that has columns (`libraries/SQLDevice/Source/SQLDevice.cs:1474`), so nothing anywhere holds the table to one row.

**Failure 2 - the table cannot be used after a restart, and the process dies.** Compiling a key constraint is also what *records* the schema objects the constraint needs as dependencies of the table. With no constraint compiled, the table is written into the catalog store with its dependency list almost empty - but its stored definition still carries the key, and a later server start recompiles that definition in a loading context where the key is no longer marked inherited, so the constraint *is* compiled then, against operators that were never recorded and so are not there. `Compiler.EmitEqualNode` responds to an unresolvable `=` by emitting `Compare(...) = 0` through `EmitBinaryNode`, which comes straight back to `EmitEqualNode` (`Compiler.cs:11517` and `Compiler.cs:11540`), and the pair never terminates: the server dies with a .NET stack overflow, which no `catch` can intercept. In a server that is every session, not one statement.

Failure 2 needs no device, no picture column and no database server. It is three statements and a restart, on the default device, with one `Integer` column.

## What was measured

All of it through `artifacts/layout/debug/bin/dataphor.exe d4 run --in-process` over a copied `Libraries` folder, with no edits to the tree except a one-line probe described below and since reverted.

**Failure 1, end to end against a live PostgreSQL server** (a throwaway PostgreSQL 16 cluster on a spare port, `initdb --auth=trust`, as `local-postgresql-without-docker` describes). After registering `PGSQLDevice`, `SetLibrary('PGSQLDevice')` and creating a `PostgreSQLDevice.PostgreSQLDevice` device against it:

```
create table PA in PGProbe { P : Binary };
create table PB in PGProbe from (PA);
insert row { Binary('AAEC') P } into PB;
insert row { Binary('AAEC') P } into PB;
```

Both inserts reported *Statement executed successfully*. `Count(PB)` answered **2**, `Script(ObjectName('PGSQLDevice.PB'))` still said `key {  }`, and the database agreed: `select count(*) from "PB"` gave 2, `pg_indexes` for the schema gave **0 rows** - no index on either table. The declared form is enforced: the second `insert row { Binary('AAEC') P } into PA;` was refused with *Violation of insert transition for constraint "Key" defined on table "PGSQLDevice.PA".*, and `PA` held 1 row. So the only thing separating the safe table from the corrupt one is which form created it.

**Failure 2, server-free, on the default device.** With

```
create table A { PID : Integer, key { PID } };
insert row { 1 PID } into A;
create table B from (A);
```

committed in one process, a *second* process over the same instance directory dies on the first statement that mentions `B` - both `insert row { 3 PID } into B;` and `raise Error(ScriptData('Keys(General.B) over { Name, IsInherited }'));` printed `Stack overflow.` and a 6,787-line trace whose repeating pair is `Compiler.EmitEqualNode` / `Compiler.EmitBinaryNode`, 3,358 times each, under `ServerCatalogDeviceSession.LoadCatalogObject`. A statement mentioning `A` in the same second process is fine, and so is a catalog holding two column-form tables, so the trigger is the `from`-created table and nothing else.

**The dependency record is the mechanism.** Read straight out of the catalog store (`DAEObjectDependencies`, SQLite): `General.A` records 11 dependencies - `System.Temp`, `System.Integer`, `AsString`, `System.iRetrieve`, `System.IsNil`, `System.iAddition`, `System.iEqual`, `System.iNot`, `System.iExists`, `System.iRestrict`, `System.IntegerUniqueSort`. `General.B`, the copy, records **2**: `System.Temp` and `System.Integer`. The nine missing names are exactly what a key constraint's expression is built from.

**The fix was probed.** One line after the narrowing call in the `from` arm - `foreach (Schema.Key probeKey in node.Table.Keys) probeKey.IsInherited = false;` - built and measured, then removed and the file byte-compared against its backup:

- The in-session duplicate insert into `B` now fails with the engine's own message, *The table B already has a row with PID (2).*, where at `HEAD` it fails only with the memory device's *Internal Index Error: "Duplicate key violation."* - a different error from a different layer, which is what "the engine compiled no constraint" looks like.
- The second process no longer dies: it reports *The table B already has a row with PID (3).* and the table is usable.
- `General.B`'s recorded dependencies become the same 11 as `General.A`'s, name for name.

**What it costs.** Timed as total wall-clock of a script that fills a 20,000-row source and then copies it five times (100,000 rows copied), against the same script without the five copies, three runs each, Debug, on the in-memory device:

| | copy script | baseline | difference |
|---|---|---|---|
| `HEAD` | 7.21 / 7.15 / 7.75 s | 5.89 / 5.33 / 5.14 s | ~1.9 s for 100,000 rows |
| probe | 9.58 / 9.77 / 9.07 s | 5.81 / 5.60 / 5.15 s | ~4.0 s for 100,000 rows |

So the check roughly **doubles** the per-row cost of the copy, from about 19 to about 40 microseconds a row. On a SQL device each check is a round-trip to the database instead of a memory-index probe, which this measurement does not reach, so the real factor there is larger and unmeasured. Note what is *not* new: every insert into such a table after a restart already pays this check today, because the loaded key is not inherited. The change makes the creating session behave like every session after it, rather than adding a cost nobody was paying.

## Why this is the honest fix, not the alternative

`tickets/backlog/feat-let-a-sql-device-key-a-binary-column.md` argues that skipping an index a SQL device cannot build is safe *because the engine checks the identifying columns itself before every insert*. For a copied key it does not, so that premise fails and the original ticket raised a second route: refuse, in a SQL device, to store a table identified by no columns at all. That route is now clearly insufficient - it addresses Failure 1 only, and Failure 2 is reachable on the default device with an `Integer` column and no device question in sight.

Treating the copied keys as the table's own also removes three inconsistencies between the creating session and every later one, all of which exist today because the stored definition is replayed with its keys *not* inherited: `Keys(B)` reports `IsInherited` as `true` before a restart and `false` after it (measured both ways); `alter table B drop key { PID }` is refused as an inherited object before a restart and allowed after it; and the engine checks the key after a restart and not before. A copied key has nothing to inherit *from* - the table is a base table, not a view - so marking it inherited was only ever `CopyTableVar` serving its other caller, view inference.

The alternative shape - leave the keys inherited and teach `CompileTableVarKeyConstraints` to compile them anyway for this one caller - closes the enforcement hole and the crash but leaves the catalog view and `alter ... drop key` saying different things in the creating session than in the next one. Prefer `IsInherited = false`.

## The second arm: a copied order's sort is not recorded either

The same omission applies to orders, and the keys fix does not cover it. `CopyTableVar` copies the source's orders as it copies its keys (`TableVar.cs:2680`), and nothing re-runs the path that attaches each order column's sort as a dependency - `OrderFromKey` and `CompileOrderColumnDefinitions` both call `plan.AttachDependency(orderColumn.Sort)`, and the `from` arm calls neither. Measured: for

```
create table AO { PID : Integer, Payload : String, key { PID }, order { Payload } };
create table BO from (AO);
```

`AO` records 13 dependencies and `BO` records 3; with the keys probe applied `BO` records 12, and the one still missing is `System.StringUniqueSort` - the sort the copied `order { Payload }` needs. **No failure was reproduced from that one**: `BO` loaded and was usable in a second process with the keys probe in place, because that sort happened to resolve without having been recorded. So this arm is a hole in the record rather than a demonstrated crash - but it is the same hole that produced Failure 2, it is two lines to close, and closing it makes the acceptance check below a clean equality instead of an exception list.

(Separately, `tickets/backlog/bug-a-device-table-can-declare-a-sort-order-the-database-refuses` owns a different problem with the same copied orders - that they are never checked against what the device can compare. Nothing here changes that, and nothing there changes this.)

## The invariant to hold

**A table created by `create table ... from` must record the same dependencies as the same table written out column by column.** That is what both failures reduce to, it is checkable in D4 through the `System.ObjectDependencies` catalog table, and it is the thing a future change in this arm would break again. State it as the acceptance criterion rather than listing the nine operator names.

## Tests

The reproduction, at the lowest layer that shows each behaviour. Note that a regression of Failure 2 takes out the whole test process rather than failing one case, so a test can only assert the positive - that the table is usable and the key is enforced after a restart. Say so where the test is written, so the next reader does not mistake it for a weak assertion.

- **Failure 2, server-free, needs a restart in one process.** `TestServerInstance` supports exactly this: `instance.Server.Stop()` then `instance.Server.Start()` over the same instance directory, as `StoreRebuildWorkflowTest.RebuildRegistersLibrariesAndSurvivesRestart` does. Create a table from an expression, restart, insert two identical rows, expect the engine's key violation on the second. On `HEAD` this kills the run at the first statement after the restart.
- **Failure 1's engine half, server-free, no restart.** In the creating session, the second insert must be refused by the engine with its own key-violation message (*The table ... already has a row with ...*, or error 104151 where the key has no columns), not by the device's index. Distinguishing the two is the whole point of the case, so assert on the engine's error rather than merely on failure.
- **The dependency invariant.** Compare the `System.ObjectDependencies` rows of a `from`-created table against those of the equivalent declared table and assert the two sets are equal. One case covers both arms and would have caught either failure.
- **Failure 1 end to end**, in `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`, which is where this shape belongs: a table of one `Binary` column copied from a query, two inserts of the same row, the second refused, and one row in the database afterwards. Gated on `DATAPHOR_TEST_PGSQL` like its neighbours. The by-hand run above is the script to port.
- The prereq's two existing cases are the guard that the *inferred*-key path is unchanged: `Table.CreateFromKeylessWithRow` pins the key-check select in the copy's SQL and `DuplicateRowAgainstNarrowedKey` pins error 104151 on the copy itself. Both must still pass - which also rules out any attempt to skip validation during the copy to buy the performance back, because that path has to keep validating.

## Documentation

- **A migration note is required** - this changes what an application can observe. In `docs/migration-notes/d4-language.md`, beside the existing `Binary`/`Graphic` ordering entry, which already discusses this statement's key handling. Say: a table created by `create table ... from` now has its identifying columns checked by the engine before every insert, so an insert that used to be accepted into such a table can now be refused with a key violation; the copy itself is about twice as expensive per row; the keys are reported as not inherited and can be dropped with `alter table`, where they previously could not until the server had been restarted; and a table of this kind created before this release and already holding rows that break its key will start refusing inserts rather than silently accepting more. `Look for` cell: `create table`, `from`, `alter table`, `drop key`. Measure the page before writing - it is at 3,845 of its 4,000 words (`wc -w`, 2026-12-12), so there is room, but `python tools/docs-migration-notes/check_notes.py` is the check that matters and `docs/migration-notes/d4-language/` already holds four child pages if a split is needed.
- **Architecture text is optional here and both candidate pages are nearly full**: `docs/architecture/catalog-and-store.md` is at 1,451 of 1,500 words and `docs/architecture/devices.md` at 1,452 (`wc -w`, 2026-12-12). If the dependency invariant above is worth writing down - and it probably is, since it is the thing that keeps a table loadable - put one sentence on the catalog page and run `python tools/docs-size-check/check_size.py`; split rather than raise a cap.

## TODO

- Read `ticket(implement)`/`ticket(review)` for `bug-a-table-copied-from-a-query-cannot-be-created-in-a-device` first: it owns the narrowing helper and the `CompileTableVarKeyConstraints` call this ticket changes the meaning of, and its `NOTE:` above that call predicts this change by name.
- In the `from` arm of `Compiler.CompileCreateTableStatement`, after `NarrowCopiedKeysToWhatTheDeviceCanHold`, make the surviving copied keys the table's own (`IsInherited = false`) so the existing `CompileTableVarKeyConstraints` call compiles a constraint for each. Replace the `NOTE:` above that call, whose premise this removes, rather than leaving it to contradict the code.
- Attach each copied order column's sort as a dependency, the way `OrderFromKey` and `CompileOrderColumnDefinitions` do, so a `from`-created table's dependency record matches a declared table's exactly.
- Record the measured copy cost as a `NOTE:` tripwire at the call site: the check roughly doubles the per-row cost of `create table ... from` on the in-memory device and is a database round-trip per row on a SQL device; if that ever matters, the escape is to give the copy's own `InsertNode` the `Unchecked` modifier (`DMLNode` reads it from `Modifiers` in `DetermineModifiers`, and `TableNodes.cs:1974` is an existing example) *only* when the narrowing inferred no key - the inferred-key case must keep validating, which is what the prereq's two cases pin.
- Write the four test cases above.
- Add the migration-note entry and run `python tools/docs-migration-notes/check_notes.py`; run `python tools/docs-size-check/check_size.py` if any `docs/` page is touched.
- Preserve each file's tabs, CRLF endings and byte-order-mark state (`Compiler.cs` is CRLF with no BOM, 15,880 lines at `9a454288`).
- Build (`dotnet build Dataphor.slnx`), then run the targeted tests only: the new fixture, `StoreRebuildWorkflowTest`, `CatalogStoreTest`, `DeviceTranslationGoldenTests` (the prereq's five cases live there), and the `CreateTableFrom`, `Tables`, `Constraints` and `Orders` coverage scripts, with `--filter`. Name the filters in the handoff. Leave the wider regression run to review.
- The live PostgreSQL case needs a server: either `DATAPHOR_TEST_PGSQL` against a cluster started for the run (`local-postgresql-without-docker` has the recipe, about a minute end to end) or an honest note in the handoff that it was written and not run.
