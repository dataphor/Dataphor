description: Joining Dataphor's own data to a database table on a text column that has no index made the database read the whole table again for every row being matched. After the first hundred such reads Dataphor now reads the table once and works from that copy.
prereq: bug-a-search-for-a-shared-key-misses-rows-that-differ-only-in-case
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs, src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, tests/DAE.Server.Tests/UnindexedJoinTest.cs, tests/DAE.Server.Tests/DeviceSequenceProbe.cs, tests/libraries/TestFramework.SQLRecorder/Source/Recorder.cs, tests/libraries/TestFramework.SQLRecorder/Source/RecorderNodes.cs, tests/libraries/TestFramework.SQLRecorder/Source/RecordingConnection.cs, tests/libraries/TestFramework.SQLRecorder/Documents/Register.d4, tests/goldens/registered-classes.txt, docs/architecture/devices/whose-answer-a-device-gives.md, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
# A join on a text column with no index read the table once per outer row

Where the engine evaluates a join and looks one side up by a text key that several rows share, it sends the device one query for each row of the other side. Without an index each of those reads the whole table. The *outer* side is the one whose rows are stepped through; the *inner* side is the device's table that is searched.

## What changed

- **At compile time**, `Compiler.EnsureRunSearchableNode` takes a fourth argument, whether the join could have been a merge (`JoinNode.AreJoinOrdersMergeable`), which its four callers in `JoinNodes.cs` pass. Where it could, and the inner source declares no key or order that begins with the joined columns (`BrowseNode.HasRunIndex`), it sets `BrowseNode.RunSearchLimit` to `UnindexedRunSearchLimit`, 100. A key tagged `Storage.IsImposedKey` and a key or order tagged `Storage.ShouldReconcile = "false"` do not count. `ShowPlan` writes the limit as the attribute `RunSearchLimit`.
- **At run time**, `BrowseRunTable` counts the queries it sends. The search that would send the 101st reads the whole source into the buffer instead, sorted by the engine, and that search and all later ones are answered from it. A key with a nil in it sends no query and is not counted. A `Reset` or a close starts over with single queries.
- In practice only left and right joins are limited. The inner join's two calls pass the same expression for likeness, and it is false there.

## Measurements

2026-12-25, SQL Server 2016 LocalDB and PostgreSQL 16 on one machine, 200,000 rows, ten to each `S`, one-second resolution, times SQL Server / PostgreSQL, Debug, one run each.

| Left join | Before | After |
|---|---|---|
| 1 outer row, table keyed `{ ID }` | 0 / 0 s | 0 / 0 s |
| 100 outer rows, keyed `{ ID }` | 1 / 3 s | 1 / 3 s |
| 101 outer rows, keyed `{ ID }` | not measured | 7 / 7 s |
| 300 outer rows, keyed `{ ID }` | 4 / 9 s | 7 / 7 s |
| 10,000 outer rows, keyed `{ ID }` | not measured | 6 / 7 s |
| 10,000 outer rows, keyed `{ S, ID }` | 4 / 6 s | 5 / 5 s |

What one whole read costs, in single queries, worked out from longer runs (500 to 5,000 queries, and 3 to 20 whole reads):

| | SQL Server | PostgreSQL |
|---|---|---|
| Debug, 200,000 rows | about 500 | about 130 |
| Debug, 20,000 rows | about 370 | about 110 |
| Release, 200,000 rows | about 230 | about 55 |

**100 was kept** because it lies between the two Release figures, and Release is what ships. The Release run used the Debug build of the device and connection libraries, with the engine in Release.

## Known gaps

- **On SQL Server some joins are slower than before this ticket**: those with more than 100 outer rows and fewer than the break-even, about 230 in Release. The table shows 300 rows in Debug going from 4 s to 7 s. The loss is at most one read of the table. The ticket accepted this; the figures here are larger for SQL Server than the ones it was written with.
- **`Prior` inside the join was not exercised.** A left or right join offers backward reading only if both of its inputs did before the search node was added (`DetermineCursorCapabilities`), and a device's table offers forward reading only. So a list that moves backwards has a browse above the join, which runs the join forwards again for each direction. `FindRightKey(false)` and `FindLeftKey(false)` do not depend on how the buffer was filled, by inspection only.
- **That browse opens the join again for each of its statements**, and each opening counts from 0. One run of `Last` followed by `Prior` to the start sent 200 single queries and two whole reads. This is the tripwire recorded at `_runCount`.
- A static tag (`static tags { ... }`) is not inherited from a table to the plan node over it, so a key whose `Storage.ShouldReconcile = "false"` is static would be taken as indexed, which keeps the behaviour from before this ticket. Read from `Schema.Object.InheritMetaData` and `Tag.Inherit`, not tested.

## Tests

- `UnindexedJoinTest` (new, 8 cases, no database server) counts the statements a left or right join sends through the recording connection. Five cases failed on the engine before the change and three passed:
  - 100 outer rows, no index: 100 queries and no whole read;
  - 101 and 250 outer rows, and a right join of 250: 100 queries and one whole read;
  - a table keyed `{ S, ID }`, and one keyed `{ ID }` with `order { S desc }`: one query for each of 250 rows;
  - an imposed key, and an order not reconciled: 100 queries and one whole read.
- Two questions added to `DeviceSequenceProbe`, a left and a right join, ask real servers whether the rows are right with a match on the first query, on the 101st search, which reads the table whole, and after it, among `a`, `A`, `a`, `A`. They passed before the change too: they guard the rows, not the number of queries.
- `SQLRecorderArmEmptyCursor` is new in the recorder. An unarmed cursor is still refused.

Checked by hand and not kept as tests:

- On both live servers, a left and a right join with a nil outer key and an inner source that uses a local variable, read through a cursor to the end, back, from `Last` back and from `First` again, gave the same rows in the same order as over an in-memory copy of the table.
- With the whole read refused by the recorder, the first 100 rows came back and every later read raised an error; none was answered from a partial copy.

## What was run in the implement stage

`dotnet build Dataphor.slnx` in Debug and Release, no errors. Then, in `tests/DAE.Server.Tests`, all passing:

- `FullyQualifiedName~UnindexedJoinTest|FullyQualifiedName~DeviceSupportedAlgorithmTest|FullyQualifiedName~RegisteredClassInventoryTest|FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~MetadataTagNameTest`
- `AnEngineAlgorithmOverADeviceSequenceAnswersWhatTheEngineAnswers` and `ABrowseOverADeviceSequenceKeepsOneSequence`, in `LiveDeviceTest` with `DATAPHOR_TEST_MSSQL` and in `LivePGSQLDeviceTest` with `DATAPHOR_TEST_PGSQL`
- the coverage scripts `Cursors`, `CursorLibrary`, `JoinKeyInference`, `NodeOptimization`, `Browse`, `DML`, `Exists`, `Sorts`, `ViewUpdatability`, `ApplicationTransactions`
- `ParserRoundTripCorpusTest` for the recorder's `Register.d4`

The documentation size, migration-notes, link, quoted-source and path-hygiene checks pass. The migration-notes page is at 3,985 of 4,000 words, so the next entry there needs a split.

## Review findings

**Outcome:** no correctness defect found. Two comments were changed in `OrderNodes.cs`; no code or test changed. No ticket was filed.

### What was checked, by reading the diff and the code around it

- **Rows after the switch to the whole copy.** A nil key matches nothing there either: `ConditionedTable.CompareKeys` answers non-zero as soon as either side has no value, so a nil outer key over a nil inner row does not match. The origin row is released and is not on the stack while the source is read.
- **A read that fails part way.** `_isWhole` is cleared and the count stays at the limit, so the next search tries the whole read again rather than using a partial copy. By reading; the implement stage saw it by hand.
- **`Reset`, close and refresh.** A search calls the base class's `InternalReset`, and every outside caller reaches the override, which starts over. `BrowseCopyTable.InternalRefresh` goes through the override too and then searches again.
- **The compile-time decision.** `AreJoinOrdersMergeable` is evaluated before the inner node is replaced. It is always false at the inner join's two calls, because a mergeable inner join searches its unique side, so only left and right joins are limited, as the documents say.
- **`HasRunIndex`** reads the source's keys and orders and not the browse node's, compares names in any sequence, and leaves out imposed and unreconciled ones.
- **Tests.** The eight recorder cases each differ in what they count or in the index rule, and the two live questions cover the rows, so none was cut and none was needed.
- **Documents.** The architecture page, the migration note and the comments at the four sites agree with the code.

### Found and fixed here

- The comment on `UnindexedRunSearchLimit` said the figures for the smaller table were lower "by a quarter or less". Measured, 500 to 370 is 26 %. It says "about a quarter at most" now.

### Tripwires

- An index that begins with only some of the joined columns does not count as an index, so a join on several columns over one is read whole after 100 queries. `NOTE:` in `BrowseNode.HasRunIndex`.
- A join run again for each row of something larger counts from 0 each time. Already recorded by the implement stage as a `NOTE:` at `BrowseRunTable._runCount`.

### Weighed and left

- **Joins of about 100 to 230 outer rows on SQL Server are slower than before.** The plan accepted this. The loss is at most one read of the table, and one limit has to serve both servers.
- **Only joins that would have been merges are limited.** An accepted tradeoff, recorded at `JoinNode.ShouldMerge`.
- **A caller that asks for end of file before the first row** makes the join search for its first outer row twice (`ConditionedTable.InternalEOF`), so the switch can come one outer row early. The rows are the same. By reading, not run.
- **The migration-notes page has 3,985 of 4,000 words**, so the next entry there has to split it. The size check enforces that, so there is nothing to file.

### What was run

`dotnet build Dataphor.slnx` in Debug, no errors. Then one set in `tests/DAE.Server.Tests`, once, in four processes side by side, about two minutes, no failures:

- **Fixtures:** `UnindexedJoinTest`, `DeviceSupportedAlgorithmTest`, `RegisteredClassInventoryTest`, `DeviceTranslationGoldenTests`, `MetadataTagNameTest`, and as neighbours `CursorTest`, `HeldPlanStalenessTest`, `PreparedPlanRecompileTest`, `DeviceColumnTypeMappingTests`, `ParserRoundTripCorpusTest`: 795 passed, 19 skipped, all of them `legacy/` files in the parser corpus.
- **Coverage scripts:** the implement stage's ten, and `CursorOpenFailure`, `Orders`, `ScanTable`, `SemiTables`, `TableLibrary`, `TableCallsWithStackReferences`, `LookupSourceNames`, `ForeignSuperKeysAndConstantReferences`: 17 passed, and the last one failed in its recorded way, a known failure owned by `test-pre-3-1-scripts-policy`, which is reported as skipped.
- **`LiveDeviceTest`, whole**, on SQL Server 2016 LocalDB: 29 passed. **`LivePGSQLDeviceTest`, whole**, on PostgreSQL 16.2: 38 passed. The corpus case of each is reported as skipped, as it always is.

The documentation size, migration-notes, link, quoted-source and path-hygiene checks pass. Release was not built or tested in this stage; CI does both. The timings were not measured again.
