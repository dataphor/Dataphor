description: When Dataphor keeps a table in its own memory and is asked for the rows in the order of a column that is not part of the table's key, the rows come back in a different order every time the data is loaded, and a row in that result cannot be looked up by its key at all.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/NativeTable.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Runtime.Data/RowTreeScan.cs, src/engine/DAE/Compiling/Compiler.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Cursors.d4, tests/DAE.Server.Tests/coverage-manifest.json
repro: verified
difficulty: hard
----
## What is wrong

A D4 table may declare an *order* beside its key - `create table T { A : Byte, B : Byte, key { A }, order { B } }` - which asks the engine to keep an access path in the order of `B`. When that table lives in the in-memory device, `T order by { B asc }` gives two wrong answers:

- **The rows with equal `B` come back in a different sequence every time the rows are loaded**, so the same query on the same data gives a different answer from run to run.
- **No row of that result can be found by its key.** A searchable cursor over it is given `FindKey` with a row that is certainly in the table and answers "not found", every time, whether or not any two rows share a `B` value.

Both were measured on `modernization` at 4dada84f on 2026-12-08, with no database server involved, through the engine's own oracle - the `TestNavigable` and `TestSearchable` operators of `TestFramework.Coverage.Base`, which walk two cursors side by side and compare. The reference expression is the same `order by` with the key column written out, `T order by { B asc, A asc }`, which is exactly what the engine says the first one means (see *Why* below).

| What was run, four rows, two of them sharing a `B` value | Result |
|---|---|
| `TestNavigable("T order by { B asc }", "T order by { B asc, A asc }")` and the `desc` pair, 8 runs | disagreed in 2 runs of 8, agreed in 6 - and in 1 of 3 in an earlier set |
| the same, on a table with **no** `order { B }` declared, 8 runs | agreed in 8 of 8 |
| `TestSearchable("T order by { B asc }", "T order by { B asc, A asc }")`, 6 runs | failed in 6 of 6: twice with `FindKey() failed.`, four times on the row sequence first |
| the same with **no two rows sharing a `B` value**, 4 runs | failed in 4 of 4, every one with `FindKey() failed.` |
| `TestSearchable("T browse by { B asc }", "T order by { B asc, A asc }")`, 4 runs | agreed and was searchable in 4 of 4 |

The last line is the specification showing through: `browse by`, which the engine serves itself, gives the completed total order, deterministically, and is searchable. `order by`, which the memory device offers to serve from its own access path, does not.

## Why

Two pieces of the engine disagree about what the access path for a declared order is made of.

**The engine completes a partial order with the clustering key.** `Compiler.EnsureOrderUnique` (`src/engine/DAE/Compiling/Compiler.cs`) takes an order that does not already contain a key and appends the clustering key's columns to it, so that an order is always a total order. That is why `order by { B asc }` means `order by { B asc, A asc }`, and why `browse by { B }` - whose node runs that same completion - answers accordingly.

**The in-memory access path completes it with a fresh random value instead.** `NativeTable` builds one B-tree per key and per declared order. A tree needs unique keys, so for an order that is not already unique it appends a column of its own, `__InternalID`, whose value is `Guid.NewGuid()` - one new random value per row, drawn in `NativeTable.InternalInsert` (`src/engine/DAE/Runtime.Data/NativeTable.cs`; the `#define USEINTERNALID` at the top of that file turns this on). So the tie-break between two rows with the same `B` is a pair of random numbers drawn when the rows were inserted, which is the first symptom; and the last column of the access path's key is a value that exists nowhere outside the table, which is the second.

`MemoryDevice.InternalPrepare` (`src/engine/DAE/Device.Memory/MemoryDevice.cs`) is where the two meet. It offers to serve an `OrderNode` over a base table whose requested order matches a declared order of the table, and then **overwrites the node's advertised order with the declared order** - one column, `B` - so the plan stops claiming the completion. The scan is opened on the matching tree with `scan.Key` set to that one-column order (`MemoryDevice.InternalExecute`), and `NativeTable.IndexFor` resolves it to the two-column tree, `(B, __InternalID)`, because `Schema.Order.Equivalent` matches a prefix.

`FindKey` then cannot work, and the code says so plainly: `Scan.EnsureKeyRow` (`src/engine/DAE/Runtime.Data/RowTreeScan.cs`) sees that the row it was handed is not already a key row of the access path, builds a row of the access path's key type - `(B, __InternalID)` - and copies by name. `B` copies; `__InternalID` has no source and stays nil; the search is for `(B = 42, __InternalID = nil)`, which no entry has. Hence "not found" for a row that is present.

Bookmarks are unaffected, because `TableScan.InternalGetBookmark` returns the access path's own key row, random column included, and hands it straight back to `FindKey`.

## What is affected, and what is not

- A table **in the in-memory device** (including a `System.Temp` table, and any library table whose device is the memory device) that declares an order **not containing a key**, read with `order by` those same columns. The second branch of the same code in `NativeTable.Create` treats a *sparse* or unenforced key the same way, so an order derived from one of those is in scope too and wants checking with the fix.
- Not `browse by`: its node is served by the engine, which completes the order (measured above).
- Not a SQL Server or PostgreSQL device table: those devices translate the completed order into the `order by` of a `select` statement, which is why the device-coverage corpus shows this defect as a *disagreement* rather than as an obviously random answer (below).
- Not a declared order that already contains a key, which is what every declared order read in the shipped libraries looks like - `order { Name, ID }` and the like in `libraries/Frontend` and `libraries/System.Internet`, where `ID` is the key. Measured 2026-12-08: 34 declared orders in `libraries/`, `samples/` and `src/`.

## What this explains elsewhere

`bug-mssql-device-live-coverage-failures` recorded that 8 to 12 of the 1,180 cases of the device-coverage corpus fail against a real SQL Server and that *which* cases fail changes between identical runs, with the same instability reported against four versions of PostgreSQL. That is this defect. Each of the corpus's ordering cases puts the same four rows in a memory table and in a device table and walks both cursors with `TestNavigable`; where two of those rows share a value in the ordered column, the memory side breaks the tie at random and the device side breaks it with the key, so the case is an independent coin toss. Measured here against SQL Server 2016 LocalDB, four runs of the same build: of the eight ordering cases whose data contains a tie (`Byte`, `Integer`, `Long` and `Short`, ascending and descending), 5, 5, 4 and 3 failed - about half each time, a different half.

So the question that ticket left open - whether the corpus's recorded test data is at fault for containing a tie - is answered: it is not. The engine specifies the tie-break, one side of the comparison does not honour it, and once that is fixed those cases are deterministic and pass with the recorded data unchanged.

The ordering cases that fail for a different reason, and still will after this ticket, are `System.Guid` on SQL Server and `System.UserID` on PostgreSQL. Both are arms of `bug-mssql-device-text-columns-lose-characters`, which owns the question of a comparison pushed into a database that compares differently; the Guid instance was appended there by this ticket's fix stage, with the measurement (D4 orders those four corpus values `1d00f663, 38166b83, 68def521, d5fca099`; SQL Server orders the same `uniqueidentifier` values `68def521, d5fca099, 1d00f663, 38166b83`).

## The fix

Make the in-memory access path for a non-unique order be keyed on the **completed** order - the order's own columns followed by the clustering key's - so that it is the access path the engine already says it is. One change removes both symptoms: the tie-break becomes the clustering key, so the sequence is deterministic and is the one `browse by` and the SQL devices give; and every column of the access path's key is a column of the row, so `FindKey` can be built from a row. `NativeTable.Create` already asks the right question in the right place - `if (!manager.OrderIncludesOrder(key, clusteringKey))` - it just appends the wrong thing inside it.

The completion has to be made in one place and seen by both sides, because `MemoryDevice` picks the access path by comparing against `TableVar.Orders` and then advertises what it picked. Two shapes:

- **Complete the order where the access path is built, and have the device complete it the same way when it probes and when it advertises.** No catalog surface moves: `TableVar.Orders` still holds the order as it was declared, which is what `ScriptCatalog` emits and what a `.d4` file contains. A shared helper that both call keeps the two from drifting again.
- **Complete declared orders at compile time**, in `Compiler.CompileTableVarOrders`, so that `TableVar.Orders` carries completed orders and everything downstream sees one answer. Cleaner, but it changes what the catalog records for a declared order and therefore what a scripted catalog says, which is a compatibility surface; do not take this one without raising it.

The first is recommended. Either way the `__InternalID` column should then have no remaining purpose: it exists only as this uniquifier, it is carried in the clustered index's data row so that an update or a delete can find an entry in the other trees, and the completed order's columns come out of the clustered key and data rows in `GetIndexData` just as well. `NativeMap.cs` has the same `USEINTERNALID` blocks already compiled out, so removing it finishes something that was half backed out. If you remove it, say what it saved: it is one fewer 16-byte column in every non-unique index entry.

Worth a guard at the seam, since this went unnoticed for years: `MemoryDevice` can assert that the order it advertises is the key of the tree it is about to scan.

Not to be confused with `debt-memory-device-transaction-isolation`, which names the same two files for an unrelated and deliberately deferred concern (locking and isolation).

## The test

The reproduction belongs in a D4 coverage script, which needs no database server, with an entry in `tests/DAE.Server.Tests/coverage-manifest.json`. `Cursors.d4` is the script that already drives `TestSearchable` over cursor shapes, but it does so with `browse by` only; a new `Orders.d4` beside it keeps the pre-3.1 corpus untouched and gives the manifest a named entry for this behaviour. Either is fine; say which you chose.

One block per behaviour, each asserting the memory device against the engine's own statement of what the order means:

- `T order by { B asc }` against `T order by { B asc, A asc }`, and the `desc` pair against `{ B desc, A desc }`, on a table with two rows sharing a `B` value, through `TestNavigable`.
- the same through `TestSearchable`, which is the deterministic half: `FindKey` fails on every run before the fix.
- the same on a table with no two rows sharing a value, which is where the `FindKey` failure shows on its own.
- an order that already contains the key, which passes today and must keep passing.

Do not write a test that only fails sometimes: the searchable arm is what makes this test honest in both directions.

## TODO

- Reproduce first - `TestNavigable` and `TestSearchable` over a four-row memory table, run through `artifacts/layout/debug/bin/dataphor.exe d4 run --in-process` over a copy of `artifacts/layout/debug/Libraries`, with `Frontend`, `TestFramework` and `TestFramework.Coverage.Base` registered in that order - or go straight to the coverage script at the end of this list and watch it fail.
- Decide where the completion of a non-unique order happens, preferring the first shape above, and write the choice into the code at the site.
- Change `NativeTable.Create` so that a non-unique order's tree, and a sparse or unenforced key's tree, is keyed on the completed order rather than on `__InternalID`.
- Make `MemoryDevice.InternalPrepare` probe with, and advertise, the completed order, so that the node's order and the tree's key are the same thing; keep the backward-scan arm giving the reversed completion, which is what the SQL devices emit for a descending order.
- Check the update and delete paths in `NativeTable` (`InternalUpdate`, `InternalDelete`, `GetIndexData`) against the new key shape, and remove the `__InternalID` column if nothing else needs it.
- Add the seam assertion in `MemoryDevice`.
- Add the coverage script blocks and the manifest entry.
- Build, then run the new script and the existing cursor, order and browse scripts by name, plus the fixtures that cover the memory device, with `--filter`; name the filters in the handoff.
- Move the known-failure pointers that name the ticket this one was split out of, on the family whose message is `Next() returned an unexpected row`: the `KnownFailureFamilies` entry in `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs` and the remark naming the old slug in `tests/DAE.Server.Tests/LiveDeviceTest.cs`. Note while you are there that the family does not vanish with this fix - `System.UserID` on PostgreSQL and `System.Guid` on SQL Server still fail with that same message, and that half of it belongs to `bug-mssql-device-text-columns-lose-characters` - so the entry moves owner rather than being deleted. Both fixtures are gated on a live server, so run each with its variable set if you can and say so if you could not.
- Add a migration-note entry: the row sequence of an `order by` on a memory-device table changes, from arbitrary to the specified one, and a `FindKey` that used to fail now succeeds. Put it on the page that owns the artifact it changes under `docs/migration-notes/`, with a `Look for` cell naming what an application would contain - an `order {` clause on a table whose device is the memory device - and run `python tools/docs-migration-notes/check_notes.py` afterwards.
