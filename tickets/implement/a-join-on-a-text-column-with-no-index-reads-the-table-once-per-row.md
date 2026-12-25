description: Joining Dataphor's own data to a database table on a text column that has no index can now take longer than it did, because the database reads the whole table again for every row being matched. After the first hundred such reads Dataphor should read the table once and work from that copy.
prereq: bug-a-search-for-a-shared-key-misses-rows-that-differ-only-in-case
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs, src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, src/engine/DAE/Runtime.Data/JoinTables.cs, tests/DAE.Server.Tests/DeviceSequenceProbe.cs, tests/DAE.Server.Tests/DeviceSupportedAlgorithmTest.cs, tests/libraries/TestFramework.SQLRecorder/Source/Recorder.cs, tests/libraries/TestFramework.SQLRecorder/Source/RecorderNodes.cs, tests/libraries/TestFramework.SQLRecorder/Source/RecordingConnection.cs, tests/libraries/TestFramework.SQLRecorder/Documents/Register.d4, docs/architecture/devices/whose-answer-a-device-gives.md, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md
repro: verified
----
# A join on a text column with no index reads the table once per outer row

Where the engine evaluates a join and looks one side up by a text key that several rows share, it sends the device one query for each row of the other side, `where S = <key>` (`Compiler.EnsureRunSearchableNode`, which sets `BrowseNode.RunColumnCount`; the node then executes as `BrowseRunTable`). With an index on `S` that is the fast plan. Without one, each query reads the whole table.

Below, the *outer* side is the one whose rows are stepped through, and the *inner* side is the device's table that is searched.

## Measurement

2026-12-25, one run each, Debug, one-second resolution, a 200,000-row table with ten rows to each `S`, SQL Server 2016 LocalDB and PostgreSQL 16 on the same machine. Times are SQL Server / PostgreSQL.

| Join | Whole copy | One query per outer row |
|---|---|---|
| 10,000 outer rows, table keyed on `{ S, ID }` | 6 to 7 s / 5 to 6 s | 4 s / 5 to 6 s |
| 1 outer row, table keyed on `{ ID }` | 7 s / 6 s | under 1 to 1 s / under 1 s |
| 200 outer rows, table keyed on `{ ID }` | 7 s / 6 s | 4 s / 17 s |
| `OUTERH left join BIGN`, 300 outer rows, table keyed on `{ ID }` | 10 s / 9 s | 9 s / 26 s |

The last row is the case that got slower. Its *whole copy* column was measured with the engine as it was before `bug-a-search-for-a-shared-key-misses-rows-that-differ-only-in-case`. One unindexed query took 20 to 30 ms on SQL Server and 85 ms on PostgreSQL, so the copy costs as much as about 300 queries on one and 70 to 100 on the other. Both costs grow with the table, so that number should not depend much on the table's size; that is reasoning, not a measurement.

## Design

**Search first, and change to a whole copy part way through the join.** The number of outer rows is not known when the plan is compiled, so the choice is made while the join runs. `BrowseRunTable` counts the queries it sends. When a search would send the 101st, it reads the whole source into its buffer instead, sorted by the engine, and answers that search and all later ones from it. It derives from `BrowseCopyTable`, which already serves joins that way where the device has no map for `=`, so the rows found are the same by the same reasoning: the join's own comparison decides what matches.

With up to 100 outer rows nothing changes. Past that, the cost is at most 100 queries and one read of the table, however many outer rows there are. By the figures above that is about 9 s on SQL Server and 14 s on PostgreSQL.

**It applies only where both of these hold**, decided at compile time:

1. *The join could have been a merge*: `JoinNode.AreJoinOrdersMergeable`, evaluated before the inner node is changed. Only left and right joins reach `EnsureRunSearchableNode` with that true. In `JoinNode.DetermineJoinAlgorithm` a mergeable join searches the unique side, so passing the same expression from the inner join's two calls is harmless and keeps the four calls alike.
2. *No declared key or order of the inner source begins with the joined columns*. The joined columns are the first `RunColumnCount` columns of the `BrowseNode`'s order. A key or order counts when its first `RunColumnCount` columns are those columns, by name, in any sequence and any direction. Look at `browseNode.SourceNode.TableVar`, **not** at the browse node's own `TableVar`: `BaseOrderNode.DetermineDataType` adds the requested order to its own list, so there the answer is always yes. Leave out a key tagged `Storage.IsImposedKey` (reconciliation invents it over every column of a table or view that has no unique index, so no index is behind it) and a key or order tagged `Storage.ShouldReconcile = "false"` (the device creates no index for it).

Carry the result on the node as an internal-set integer beside `RunColumnCount`, for example `RunSearchLimit`, 0 meaning no limit, and write it as a plan attribute where it is not 0, as `RunColumnCount` is. The value 100 is one named constant with the reason beside it.

### In `BrowseRunTable`

- Count only searches that send a query. A key with a nil in it sends none (`_origin` is null).
- On the change: release `_origin`, do not push it on the stack, and populate from `BrowseCopyTable`'s source (`Node.Nodes[0]`) rather than from the run node. Later calls of `InternalFindNearest` go straight to the base class without reading anything.
- A `Reset` from outside starts over: no run, count 0, searching again. The buffer is refilled through `InternalReset`, which a search also calls, so the two uses have to be told apart. Starting over keeps a refresh cheap and shows it current data.

### Options not taken

- **Always copying where there is no index** makes such a join slow again for a few outer rows, and one page of a list is that case.
- **Deciding by elapsed time** would find indexes D4 does not know of, but a slow network looks like a missing index, and the plan would vary from run to run.
- **Applying the limit to every join of this kind.** The others searched in release 3.1 too, with several statements per outer row, so they are no slower than they were. For them the change could be a loss: a table with an index that D4 has not been told of would be read whole into memory. Record this as an accepted tradeoff in the `NOTE:` at `ShouldMerge`, to be revisited if an inner join on an unindexed column is reported slow.

### Known cost

A mergeable join of more than 100 outer rows, whose table has an index added in the database and never reconciled into D4, now reads the table once into memory where it would have used the index. Release 3.1 read the whole table there as well, though without holding it. The remedy is to declare the `order` in D4 or to reconcile, and the migration note has to say so.

## Edge cases & interactions

- **Rows on both sides of the change.** A match before the 100th query, on the 101st, and after it; rows differing only in case after it (`a`, `A`, `a`, `A` on a case-insensitive server); an outer row with no match after it. Test: the live question below.
- **Exactly 100 outer rows** never read the table whole; 101 do. Test: the recorder case below.
- **Nil keys** before and after the change match nothing and are not counted. After it, the search runs over the copy, as it does today where the device has no map for the comparison. Inspection: `EnsurePartialKeyRow` and the join's comparison.
- **Nilable columns later in the order.** `IsIncluded` leaves out the same rows from a run and from the copy. Inspection.
- **Backwards navigation.** `Prior` and `Last` search again for each outer row, so they count too, and the change can happen while moving backwards. Ask the live question under a cursor that goes to the end and back as well, if `DeviceBrowseProbe`'s walk makes that cheap; otherwise by inspection, as `FindRightKey` and `FindLeftKey` do not depend on how the buffer was filled.
- **`Reset`, `First` and the end-of-file probe** (`JoinTables.cs`, `InternalEOF`, `InternalReset`). `First` only moves the scan. `Reset` starts over. Inspection.
- **An error while the copy is read**, or an abort. The buffer is dropped by `InternalClose`. Reading on with the same cursor after a device error already gives another error today (`SortTableBase.InternalReset`); do not make it return rows from a half-filled copy. Set the state so that a later search cannot take a partial copy for a whole one.
- **Outer values on the stack.** The inner source may refer to a local variable or an enclosing row. The source node must run with the same stack as in `BrowseCopyTable`, so the origin row must not be on it.
- **The database changes while the join is read.** After the change, later outer rows see the table as it was when it was copied. A copy already behaves so, and so did a merge in part. State it in the class remarks; no test.
- **A join run again for each row of something larger** gets a new table object, so its count starts at 0 each time and it may never reach the limit. It then costs what it does today. Tripwire: a `NOTE:` at the counter. The count must not be kept on the plan node, which processes share.
- **Joins on numbers, dates and times** are still merged and get no run node. The existing `MergeLeftJoinTable` check in `DeviceSequenceProbe` covers it.

## Tests

- **What is sent, with no database server.** A fixture over the recording connection (`TestFramework.SQLRecorder`), set up as `DeviceSupportedAlgorithmTest` does. The outer table is in `System.Temp`, keyed on `S : String`; the inner table is in the device. The recorder has no way to answer an empty result (`SQLRecorderArmRefusingCursor` with 0 rows raises), so add an arming operator for one, and do not let an unarmed cursor come back empty. Expected, for a left join, from the recorded statements:
  - inner table keyed `{ ID }`, 100 outer rows: 100 queries with the comparison and no read of the whole table;
  - the same, 101 outer rows or more: 100 queries and exactly one read of the whole table;
  - inner table keyed `{ S, ID }`, and one keyed `{ ID }` with `order { S }`, more than 100 outer rows: one query for each outer row and no whole read.

  Run one of these as a right join, which has code of its own. If the device's cursor cannot be satisfied by an empty one-column answer, extend the canned cursor's column list rather than moving the case to a live server.
- **The rows returned, on both live devices.** One left and one right question added to `DeviceSequenceProbe.Questions`: a new device table keyed `{ ID }` with `S` spelled `a`, `A` and `b`, and an outer table keyed on `S` with well over 100 rows, most of them matching nothing. The outer rows come in the engine's order, capitals first, so fillers beginning with `K` put `A` before the change and `a` and `b` after it. Adding a table there also adds it to `DeviceBrowseProbe`, which shares the creation script; `Removal` has to drop it.

Never change an expected value of an existing test.

## Documentation

- The `NOTE:` at `ShouldMerge` in `JoinNodes.cs`: replace the last measured sentence with the rule, the new figures and the accepted tradeoff, and remove the reference to this ticket.
- `EnsureRunSearchableNode`, `RunColumnCount` and `BrowseRunTable`: their comments say the device is asked at every search.
- `whose-answer-a-device-gives.md`, the bullet on a key several rows can share. The page has 1,339 words of 1,500.
- The migration note in `operators-pushed-into-a-device.md` ("Without one each of those queries reads the whole table..."). **That page has 3,975 words of 4,000**, so replace text rather than adding it. It should say that where no key or `order` declared in D4 begins with the joined column, Dataphor reads the whole table once after the first 100 queries, and the remedy should become an index in the database *and* an `order` on the column in D4.

## TODO

- Add the compile-time decision: `Compiler.EnsureRunSearchableNode` takes whether the join is mergeable, sets the limit, and its four callers in `JoinNodes.cs` pass `AreJoinOrdersMergeable(plan)`.
- Add the limit and its plan attribute to `BrowseNode`.
- Add the count, the change to a whole copy and the start-over on `Reset` to `BrowseRunTable`.
- Add the recorder's empty cursor and the recorder fixture; confirm that the 101-row case fails without the change.
- Add the two live questions; run `AnEngineAlgorithmOverADeviceSequenceAnswersWhatTheEngineAnswers` and `ABrowseOverADeviceSequenceKeepsOneSequence` against SQL Server and PostgreSQL.
- Measure on both servers with a 200,000-row table keyed `{ ID }`, as above: a left join with 1, 100, 101, 300 and 10,000 outer rows, and 10,000 outer rows over a table keyed `{ S, ID }`. If the figures put the break-even far from 100, change the constant and say why.
- Update the documentation listed above and run `python tools/docs-size-check/check_size.py`, `python tools/docs-migration-notes/check_notes.py` and the link check.
- Build `Dataphor.slnx` and run the targeted tests only: the new fixture, the two live cases above, `DeviceSupportedAlgorithmTest`, and the join coverage scripts.
