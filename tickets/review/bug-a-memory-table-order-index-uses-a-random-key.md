description: Fixed: when Dataphor kept a table in its own memory and was asked for the rows in the order of a column that is not part of the table's key, the rows came back in a different order every time the data was loaded, and a row in that result could not be looked up by its key at all.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/NativeTable.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Runtime.Data/NativeMap.cs, src/engine/DAE/Schema/TableVar.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/d4-language.md, docs/migration-notes/extensions-engine.md, docs/modernization-plan/known-defects.md, docs/reference/compiler-defines.md
----
## What was wrong, in one paragraph

A table on the in-memory device may declare an `order` clause. For an order whose columns two rows can share, the device kept an index keyed on those columns followed by a column of its own, `__InternalID`, holding a `Guid` drawn when the row was inserted - while the plan for `T order by { <those columns> }` advertised the declared columns alone. So the sequence of two rows sharing a value was decided by two random numbers, which is why the same query on the same data answered differently on each load; and the search key a cursor over that result was built from held the Guid column, which no row carries, so `FindKey` on a row certainly in the table answered *not found* every time. `Compiler.EnsureOrderUnique` completes a partial order with the clustering key - which is what `browse by` and both SQL devices deliver for the same expression - so the device and the engine disagreed about what the order meant.

## What the fix is

**One method decides the key of a non-unique access path, and both sides call it.** `NativeTable.AccessPathOrder(IValueManager, Schema.TableVar, Schema.Order)` returns the given order followed by the table's clustering key, where the order does not already contain it. `NativeTable.Create` keys the tree for a declared order - and for a sparse or unenforced key, the same branch of the same code - on what it returns; `MemoryDevice.ChooseAccessPath` probes the same completion when it looks for an access path and the device then advertises it. The two drifting apart is the defect, so there is one chooser rather than two agreeing implementations.

**`__InternalID` is gone**, with the file-level `USEINTERNALID` switch, the `Guid.NewGuid()` per inserted row, and the dead blocks that named it in `NativeMap.cs` (they referenced a variable that does not exist there and were already compiled out). `Schema.TableVarColumnType.InternalID` is removed with it. A row of an in-memory table now costs one fewer boxed `Guid`, in the clustered index and again in each index over a non-unique order.

**A seam guard** in `MemoryDevice.InternalExecute`: `Error.AssertWarn` that every column of the tree the scan is about to read is a column the table carries - the property whose absence made `FindKey` fail. **Read the gap below on what that guard is worth.**

Three smaller things fell out: `EnsureNonClusteredIndex` now holds the add-unless-already-present logic `Create` had three copies of; the device no longer spends a catalog object identifier per candidate order on every compile; and `order by { B, A }` on a table declaring `order { B }` with `key { A }` is now served from the index where the engine used to sort for it (measured - see *Use cases*).

## How to see it working

Everything below needs no database server. `artifacts/layout/debug/bin/dataphor.exe d4 run --in-process --instance <name> --library-directory <a copy of artifacts/layout/debug/Libraries> --instance-directory <a temp folder>`, with `Frontend`, `TestFramework` and `TestFramework.Coverage.Base` registered in that order. Write the check as **one** `begin ... end` statement ending in `raise Error('RESULT: ' + ...)`: the raise rolls the whole block back, so the same script can be run repeatedly without the tables colliding, and the error text is what reaches the console.

The reference expression in the table below is `browse by`, which the device does not offer, so the engine completes the order itself and sorts - an independent oracle. `TestNavigable`, `TestBackwardsNavigable` and `TestSearchable` (from `TestFramework.Coverage.Base`) each take two expressions as strings, walk both cursors and raise on the first disagreement.

```
create table T in System.Temp { A : Byte, B : Byte, key { A }, order { B } };
insert table { row { 1 A, 10 B }, row { 2 A, 20 B }, row { 3 A, 20 B }, row { 4 A, 30 B } } into T;
TestSearchable('T order by { B }', 'T browse by { B }');
```

| Case | Before (measured on `modernization` at 4dada84f) | After |
|---|---|---|
| `TestNavigable('T order by { B asc }', 'T order by { B asc, A asc }')` and the `desc` pair | disagreed in 2 runs of 8 | agree, 8 of 8 |
| `TestSearchable('T order by { B asc }', ...)` | `FindKey() failed.` in 6 of 6 | pass, 8 of 8 |
| the same with no two rows sharing a `B` value | `FindKey() failed.` in 4 of 4 | pass |
| the row sequence, read out: `order by { B }` / `order by { B desc }` | arbitrary | `1 2 3 4` / `4 3 2 1`, three runs |
| the same table with a sparse key or an unenforced key in place of the order | `static` - the same branch of the same code appended the same Guid; not run before the fix | pass |
| `IsSupported('System.Temp', ...)` for ten order shapes (plain, reversed, key order, mixed, sparse, unenforced) | - | all ten still served from an index |

**The real proof is downstream.** The 1,180-case device-coverage corpus of `TestFramework.Coverage.Devices`, against SQL Server 2016 LocalDB: it used to fail 8 to 12 cases and *which* ones changed between identical runs, because each ordering case compares the memory side against the device side and the memory side was a coin toss. Re-measured 2026-12-08 on three runs from a clean database: **the same six cases every time**, and every tie-bearing ordering case passes. The six are `System.DateTime/100` (current time, `bug-device-current-time-comes-from-the-database-clock`), `System.Guid/300` and `/301` and `System.String/108` and `/109` (`bug-mssql-device-text-columns-lose-characters`), and `System.Binary/200` (an arm of `bug-binary-comparison-needs-the-mssql-device`). The recipe for that run is in the handoff of `bug-mssql-device-live-coverage-failures` and in the project memory; what it needs beyond that recipe is `SetLibrary('TestFramework.Coverage.Devices')` before `ExecuteScript`, or the list-table cases fail on a library reference rather than on the device.

## The test

One new coverage script, `tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4`, with a `pass` entry in `tests/DAE.Server.Tests/coverage-manifest.json`. `Cursors.d4` was left alone, so the pre-3.1 corpus is untouched and the manifest has a named entry for this behaviour.

| Block | What it pins |
|---|---|
| `TestOrder`, four rows, two sharing a `B` value | `CheckSupported` for the ascending and descending shapes (so a device that simply stopped offering the access path could not pass by having the engine answer both sides), then `TestSearchable` against `browse by { B }` - sequence forwards, sequence backwards, `FindKey`, `FindNearest`, bookmarks |
| the same table, sequence read out of a cursor | the tie-break itself: `1234` ascending and `4321` descending, stated outright rather than only against another expression |
| `TestOrderDistinct`, no two rows sharing a value | that the key lookup failed on its own, with no tie to break |
| `TestOrderWithKey`, `order { B, A }` | an order that already contains the key needs no completion and still works - the shape every declared order in the shipped libraries has |
| `TestSparseKey` (nils, so two rows legitimately share a value) and `TestUnenforcedKey` | the other branch of `NativeTable.Create` and of `ChooseAccessPath` |

**It reproduces the bug.** Built at HEAD (77baf0d0) in a throwaway worktree with this script and manifest entry copied in, the case failed 3 of 3 runs with `FindKey() failed.` at the first `TestSearchable`; against the fix it passes. The searchable arm is what makes the test honest in both directions - the navigable arm alone only failed 2 runs in 8.

Two details of the script worth knowing before changing it. The oracle must be `browse by` and not `T order by { B, A }`: the fix makes the written-out order *also* device-served, so using it would compare one tree with itself. And the sparse-key block's oracle is `browse by { S include nil }`, because a browse leaves out the rows whose ordered column is nil where a scan of the tree does not (measured: `12` against `3412`).

## What I ran

Build (`dotnet build Dataphor.slnx`, 0 errors) and then one command:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Orders|Name=Cursors|Name=Browse|Name=ScanTable|Name=NodeOptimization|Name=Tables|Name=Sorts|Name=TableIndexer|Name=SessionTables|Name=SessionAndProcessScopedTables|Name=MaximumRowCount|Name=Devices|Name=DML|Name=Explode|Name=Aggregates|Name=SemiTables|Name=CursorLibrary|Name=TableLibrary|FullyQualifiedName~MemoryDeviceConcurrencyTest|FullyQualifiedName~QuotaDeleteCostTest|FullyQualifiedName~TableAssignmentEvaluationTest|FullyQualifiedName~DeferredDeviceStopTest|FullyQualifiedName~PartialCommitTest"
```

40 cases, 39 passed, 1 skipped (one recorded known failure, matched). 1 m 37 s. Plus `LiveDeviceTest` with `DATAPHOR_TEST_MSSQL` set against LocalDB: passes with its recorded known failure. `python tools/docs-size-check/check_size.py`, `python tools/docs-migration-notes/check_notes.py` (0 errors), `python tools/docs-link-check/check_links.py` (0 errors) and `python -m unittest discover -s tools/docs-migration-notes` all clean.

## Decisions a reviewer should weigh, not just check

**The probe matches the columns the expression names, not the engine's completion of them.** `TakeAccessPath` compares `node.RequestedOrder` against the completed candidate, as the old code compared it against the declared order. The alternative - compare `node.Order`, which by then is `Compiler.EnsureOrderUnique`'s completion of the request - is stricter and was tried: it declines one shape the device serves today, `order by { X desc, Y }` on a table declaring `order { X asc, Y desc }`, because a backwards read of that tree gives the clustering key descending where `EnsureOrderUnique` completes with it ascending. `NodeOptimization.d4` asserts that shape *is* device-supported (`CheckSupported('System.Temp', 'select A order by { X desc, Y }')`), and editing that assertion to make a change pass is not allowed - so the requested-order probe stayed. The consequence is deliberate and recorded in `ChooseAccessPath`'s remarks: for a mixed declared order read in a direction that is not a pure reversal, the memory device's tie-break direction differs from the same expression's on a SQL device. Both are total orders consistent with what the expression says, D4 leaves the tie-break unspecified, and the device advertises exactly what it delivers. No corpus case reaches it. If the reviewer thinks the two devices must agree even there, the change is at `EnsureOrderUnique` (complete a reversed order by reversing the completion) and it is not local.

**`AccessPathOrder` returns null for one shape rather than building a tree.** Where the order already sorts by a clustering-key column under a *different* comparison - `order { Name sort CompareText(...) }` on a table keyed by `Name` - appending that column would give the access path two columns of one name, which `Schema.RowType(OrderColumns)` silently collapses into one, leaving the tree's key shorter than the order it claims; and leaving it out would give a key two rows can still share. So no tree is built and the engine sorts. Nothing in `libraries/`, `samples/` or `src/` has such an order (the 34 declared orders there are `order { Name, ID }` and the like, with the default comparison). The old code could not reach this because it appended a Guid, which never collides with a column name. Read it as the one place the fix narrows what the device offers.

**The completion uses the clustering order, not the clustering key.** `manager.FindClusteringOrder` is what this table's own clustered tree is keyed on, where `EnsureOrderUnique` uses `Compiler.FindClusteringKey`. They are the same unless a declared order carries `DAE.IsClustered`, which makes `FindClusteringOrder` return that order instead of a key's. Recorded as a `NOTE:` tripwire at the site: in that configuration the clustered tree is *already* keyed on a possibly non-unique order, so such a table cannot hold two rows sharing its values today either, and I did not test it.

## Gaps, honestly

- **The seam guard is weak.** `Error.AssertWarn` is `[Conditional("DEBUG")]` and writes to `System.Diagnostics.Trace`; nothing in the suite attaches a listener, so a violation would be invisible rather than a failed run. It matches the idiom already in that file (`Error.AssertWarn(newOrderColumn.Sort != null, "Sort is null")`), which is why it is what it is. If the reviewer wants a guard that bites, `Error.DebugAssertFail` throws in a Debug build - the invariant it checks is true by construction now, and the one shape that could make it false (two declared orders where one's completion is a strict prefix of the other's, which `EnsureNonClusteredIndex`'s prefix dedup lets share a tree) does not violate *this* assertion, only a stricter "the tree's key is exactly the order advertised" one.
- **`LivePGSQLDeviceTest` was not run**: no PostgreSQL server is reachable on this machine (`psql` is not installed, no container). Its `Next() returned an unexpected row` family's owner moved from the retired `bug-mssql-device-live-coverage-failures` to `bug-mssql-device-text-columns-lose-characters` on reasoning plus the SQL Server measurement, and the fixture's remarks now say plainly that the PostgreSQL side has not been re-measured. Whoever has a PostgreSQL server should re-run it; if the family is now the two `System.UserID` cases alone, the remarks can say so.
- **The sparse-key and unenforced-key arms were not measured before the fix**, only after. They are the same branch of the same code - `NativeTable.Create` appended the same Guid, `MemoryDevice` probed the uncompleted key order - so the FindKey half is certain from the code; I did not build a pre-fix tree to watch it fail. Marked `static` in the table above.
- **The unenforced-key block of `Orders.d4` uses distinct values on purpose**, and the reason is a *separate* defect found while writing it: with two rows sharing a value in an unenforced key, an engine-side sort by that column fails with `Internal Index Error: "Duplicate key violation."`, because `Compiler.IsOrderUnique` trusts an unenforced key and so leaves the order partial, and `SortTableBase` then keys its buffer on a non-unique order. Verified on a path this fix does not touch (`(T where A > 0) order by { U }`, which involves no device access path), so it is pre-existing. Filed as `tickets/backlog/bug-sorting-by-an-unenforced-key-column-fails.md` rather than fixed here: the fix either changes what every partial order completes to on a table with an unenforced key - a surface a SQL device's `order by` carries - or adds a guard at the sort seam, and that is a call for a human.
- **No architecture page changed.** None of the pages under `docs/architecture/` describes the in-memory device's access paths, and the invariant this fix restores is stated at the code site, in `AccessPathOrder`'s remarks, where a reader meets it. Say so if you disagree.

## What else moved

- Migration notes: a `d4-language.md` entry for the behaviour an application can notice (row sequence, and `FindKey` now succeeding) and an `extensions-engine.md` entry for the removed public members (`NativeTable.InternalIDColumnName`, `Schema.TableVarColumnType.InternalID`) and the new `NativeTable.AccessPathOrder`. Both have `tools/docs-migration-notes/pages.tsv` lines.
- `docs/modernization-plan/known-defects.md`: K50. `docs/modernization-plan.md`: the `test-device-live` row now says the ordering family is fixed and carries the re-measurement. `docs/reference/compiler-defines.md`: `USEINTERNALID` moved to *not in the tree*, and the paragraph above the table that called it live was corrected.
- `tests/DAE.Server.Tests/LiveDeviceTest.cs` and `LivePGSQLDeviceTest.cs`: the known-failure pointers that named the retired slug now name live owners, and `LiveDeviceTest`'s remarks carry the 2026-12-08 six-case measurement in place of the old "8 to 12, varying" one - including that `System.Binary/200` now fails with *the device does not support comparison for the type "System.Binary" of key column "Binary1"*, which is the message `bug-binary-comparison-needs-the-mssql-device`'s landing predicted and which nobody had yet seen.
