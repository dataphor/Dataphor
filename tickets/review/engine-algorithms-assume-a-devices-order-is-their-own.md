description: When Dataphor combined a table held in SQL Server or PostgreSQL with data of its own, it could silently lose rows or return duplicates, because it assumed the database sorted the rows by Dataphor's rules. It no longer assumes that; check the change.
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Schema/TableVar.cs, src/engine/DAE/Schema/Device.cs, src/engine/DAE/Runtime.Instructions/TableNode.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs, src/engine/DAE/Runtime.Instructions/ProjectNode.cs, src/engine/DAE/Runtime.Instructions/QuotaNode.cs, src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Runtime.Instructions/RestrictNode.cs, src/engine/DAE/Runtime.Instructions/RenameNode.cs, src/engine/DAE/Runtime.Instructions/SystemNodes.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, src/engine/DAE/Compiling/Compiler.cs, libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLTypes.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs, tests/DAE.Server.Tests/DeviceSequenceProbe.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Tables.d4, docs/architecture/devices/whose-answer-a-device-gives.md, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tools/docs-migration-notes/pages.tsv, AGENTS.md
difficulty: hard
repro: verified
----
# Engine algorithms assume a device's order is their own

An order said which columns a sequence is sorted by and not whose comparison sorted it. The engine therefore ran merge joins, duplicate removal, quotas and range scans over rows a database had sorted by its own rules, deciding with its own comparison, and lost or repeated rows. Defect K69.

## What was built

- `OrderColumn.IsDeviceSorted` records that a device sorted the rows by that column with a comparison that may not be the engine's. `TableNode.DetermineAccessPath` sets it where a device supports the node, by asking the new `Schema.Device.OrdersAsEngine`. Nodes that pass their source's rows through pass it on. It is never emitted or saved and takes no part in equality.
- `Device.OrdersAsEngine` is true by default. `SQLDevice` asks the type's map, `SQLScalarType.OrdersAsEngine`, which is false by default and true for the numeric, Boolean, money, date and time maps and PostgreSQL's `uuid`. A type whose default sort an application replaced is always false.
- A merge join, `distinct`, a quota and `ScanTable` ask `Order.IsDeviceSequence(n)` about the columns they compare and take another way where it is true.

## Where this differs from the ticket

- **The flag is per column, not one boolean per order.** With one boolean, a table keyed `{ Integer, String }` would have lost its merge when joined on the `Integer`. An algorithm asks only about the columns it compares.
- **An outer join whose inner key several rows share reads that side into a sorted copy and merges.** The ticket said to search. Searching was built first and answered 2 rows of 5 on SQL Server, worse than the 3 before the change, because that search also steps through neighbours with the engine's comparison. A unique inner key is searched, as the ticket says.
- **Two of the ticket's edge cases rest on something untrue.** `APPLE` in memory does not match `apple` in a case-insensitive database, because the engine checks the found row for itself. And D4's `UserID` is case-sensitive, so the feared error 104242 over `bob` and `BOB` cannot arise from it: measured on PostgreSQL, no error and the same counts before and after. The architecture page is corrected on both, and `device-pushdown-comparison-and-order-semantics` carries a note about `UserID`.

## Cost

2026-12-25, one run each, Debug, whole-process time, 10,000 outer rows against a 200,000-row table keyed on text, both servers on one machine and running at once. A run with no join takes 4.0 to 4.6 s and about 80 MB.

| | SQL Server 2016 LocalDB | PostgreSQL 16.2 |
|---|---|---|
| Merge, before the change (wrong rows) | 7.8 s, 83 MB | 5.7 s, 82 MB |
| Search, as built for a unique key | 9.3 s, 87 MB | stopped after 150 s |
| Copy, then merge | 12.0 s, 153 MB | 11.5 s, 150 MB |
| Search, 500 outer rows | 3.4 s, 72 MB | 41.1 s, 77 MB |

**The PostgreSQL figure is a real slowdown and deserves the reviewer's judgement.** The PostgreSQL search query has no row limit, so each lookup sends every row after the key. Every join that already searched a PostgreSQL table pays the same. I kept the ticket's choice and filed `a-postgresql-key-search-reads-the-rest-of-the-table` in `plan/`. Copying a unique side too would avoid it, for one table's memory; `ShouldMerge` in `JoinNodes.cs` is where, and its `NOTE:` has the figures.

## Tests added

- `AnEngineAlgorithmOverADeviceSequenceAnswersWhatTheEngineAnswers`, in `LiveDeviceTest` and in `LivePGSQLDeviceTest`, over the shared `DeviceSequenceProbe`: 16 questions, each asked of a device table and of a copy in memory, and that an `Integer` left join still reports `MergeLeftJoinTable` and an `Integer` range `ScanTable`. Both failed on the unchanged engine: at least 10 disagreements on SQL Server and 8 on PostgreSQL.
- A block in the coverage script `Tables`: a plain table read `as` its own type. It reproduces K70, below.

## Also fixed

**K70.** `T as table { … }` over a table with no order did not compile (a null reference in `TableAsNode`). Found because that node has to carry the flag.

## What was run

All passed, after the last source change:

- `dotnet build Dataphor.slnx`: 0 errors.
- `FullyQualifiedName~LiveDeviceTest` with SQL Server 2016 LocalDB: 25 passed, and the corpus case reported as a warning with 57 of 962 failing, as before.
- `FullyQualifiedName~LivePGSQLDeviceTest` with PostgreSQL 16.2: 34 passed, and the corpus case with 57 of 936 failing, as before.
- `Name=Cursors|Name=NodeOptimization|Name=Orders|Name=JoinKeyInference|Name=Tables|Name=ScanTable|Name=SemiTables|FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~ParserRoundTripCorpusTest`: 693 passed, 19 skipped. I did not list the 19.
- `Name=Aggregates|Name=AggregateOperators|Name=AggregateOperatorRecompile|Name=LongAggregates|Name=Browse|Name=Explode|Name=Sorts|Name=TestProject|Name=PlanCache|Name=CursorLibrary|Name=KeyAffectingUpdate|Name=TableLibrary|FullyQualifiedName~.CursorTest|FullyQualifiedName~HeldPlanStalenessTest|FullyQualifiedName~PreparedPlanRecompileTest`: 26 passed.
- The documentation checks: links, sizes, migration notes, D4 examples, quoted blocks and path hygiene.

By hand on both servers, old code against new: absent values in the ordered column and a descending quota agree with the engine; an update through the searched join changes the 3 rows it should, where it used to change 1; an update and a delete through a copied quota work; a written `order by` still gives the device's sequence; `like Integer`, `DateTime`, `Money`, `Decimal`, `Boolean`, renamed and `Integer`-led keys keep their merge.

## Known gaps

- **Two shapes of the same fault remain**, both verified, both in `fix/`: `bug-a-search-for-a-shared-key-misses-rows-that-differ-only-in-case` and `bug-a-browse-over-rows-the-engine-filtered-changes-its-sequence`.
- **`debt-a-search-row-narrower-than-the-order-it-is-looked-up-in` is worse than it said** and deserves promotion. `having` and `without` over a device table joined on the leading part of its key find no match at all, even on an `Integer`. I added the measurement and changed its `repro:` and `likelihood:`, and left it in `backlog/`.
- **A range over text that the engine evaluates now reads the whole source.** The cost was not measured. `DetermineScanAlgorithm` has a `NOTE:`.
- **A column whose own tag overrides its stored type is not looked at**: a number kept in a text column would be taken as sorted by number. By reading; the `NOTE:` is at `SQLDevice.OrdersAsEngine`.
- **Not covered by a test**: both sides of a join on devices, a replaced default sort, and a device outside this repository.
- **Bookmark comparison** over a device's sequence has the engine's sign. Out of scope, `NOTE:` in `BrowseTable.InternalCompareBookmarks`.
