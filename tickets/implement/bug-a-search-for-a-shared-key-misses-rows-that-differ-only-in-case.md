description: A join between data of Dataphor's own and a table in a case-insensitive SQL Server database can leave out matching rows, when several rows of that table share the joined value and some are spelled in a different case.
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Data/JoinTables.cs, tests/DAE.Server.Tests/DeviceSequenceProbe.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/architecture/devices/whose-answer-a-device-gives.md, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md
difficulty: hard
repro: verified
severity: wrong-result
likelihood: normal-use
----
# A search for a key several rows share stops at the first row the engine tells apart

Where a join looks its inner side up by a key that several rows share, the engine positions on the first match and steps to its neighbours while its **own** comparison says they are equal. A case-insensitive SQL Server returns `a, A, a, A` as one run of equal values, sorted by the rest of the key. The engine tells `a` from `A`, so it stops at the first change of case and leaves out the rest.

## Reproduction

Repeated 2026-12-25 at `37d975ea` with `dataphor d4 run --in-process`, SQL Server 2016 LocalDB and PostgreSQL 16.

```d4
create table D2 in Dev { S : String, ID : Integer, V : Integer, key { S, ID } };        // (a,1) (A,2) (a,3) (A,4) (b,1)
create table MU in System.Temp { S : String, W : Integer, key { W } };          // a 1, A 2, b 3, APPLE 4, Date 5
```

| Row count of | Algorithm | Copy in memory | SQL Server | PostgreSQL | Prototype, both servers |
|---|---|---|---|---|---|
| `(MU join D2) over { W, V }` | `NonUniqueRightSearchedJoinTable` | 5 | **2** | 5 | 5 |
| `((MU left join D2) where IsNotNil(V)) over { W, ID }` | `NonUniqueSearchedLeftJoinTable` | 5 | **2** | 5 | 5 |
| `((D2 right join MU) where IsNotNil(V)) over { W, ID }` | `NonUniqueSearchedRightJoinTable` | 5 | **2** | 5 | 5 |

`NonUniqueLeftSearchedJoinTable` has the same code. No expression was found that gives it a device's sequence: `D2 join MU` searches the right side, and so does `(D2 where S >= MU[1].S) join MU`. Correct it with the others all the same.

## Cause

`FindRightKey`/`OnRightRow` and `FindLeftKey`/`OnLeftRow` in the four `NonUnique…Searched…` tables of `JoinTables.cs` walk the run with `CompareKeys`. The table they walk is a `BrowseTable`, in the database's sequence. The engine cannot tell where the database's run ends, so no change to the walk alone fixes it.

## Decision: ask the device for the run

For each outer row, ask the device for the rows it calls equal to the key (`where S = <key>`), read those into a small copy the engine sorts, and let the existing walk run over that. The other remedy, reading the whole inner table into a sorted copy, was measured beside it.

Time for `Count((OUTERS join BIG) over { W, V })`, where `BIG` holds 200,000 rows on the device, ten to each `S`. Prototype and copy were the same Debug build, one run each, the two servers measured at the same time:

| Outer rows | Today, SQL Server / PostgreSQL | Whole copy | One restriction per outer row |
|---|---|---|---|
| 3 | 1 s / 1 s | 7 s / 4 s | under 1 s / under 1 s |
| 30 | 11 s / 13 s | 6 s / 5 s | under 1 s / under 1 s |
| 1,000 | stopped after about 30 s / not run | 6 s / 5 s | 1 s / 2 s |

Today's search is slow because each outer row opens several statements that read to one end of the table: one forward from the key, one backward to look for the start of the run, and one forward again. The restriction is one statement that returns only the run, so it also avoids, for these joins, the cost described in `a-postgresql-key-search-reads-the-rest-of-the-table`.

### Shape that worked in the prototype

The four join tables needed **no change**. The prototype changed what the searched side executes:

- `BrowseNode` gets a flag, set by the join at compile time, saying it is searched for runs. `InternalExecute` then returns a new table class over `BrowseCopyTable` instead of a `BrowseTable`.
- That table opens empty and sends nothing. `InternalFindNearest(key)` truncates its buffer, fills it with the device's run for that key, then calls `base.InternalFindNearest(key)`. Everything else (`Prior`, `Next`, `First`, `Last`, `Select`, `GetKey`) works over the buffer, which is in the engine's sequence, so the existing walk is right.
- The run statement is compiled once per node through the same path as a browse variant (`CompileBrowseVariantNode`: `PushATCreationContext`, the symbol snapshot, the global context, the origin row type, the node lock). Its expression is the source restricted by `column = origin.column` for each join column, with no order.
- `CopyTable.PopulateTable` needs its `Node.Nodes[0].Execute(Program)` behind a virtual method, so the new table can supply the run.
- `Compiler` gets one method beside `EnsureEngineSequenceNode`, which the join nodes call where they choose a `NonUnique…Searched…` algorithm.

### Rules the prototype did not settle

- **When it applies.** Only where `Order.IsDeviceSequence(<join column count>)` is true and the key is not unique. Every other join keeps its plan.
- **What it applies to.** A `BrowseNode` whose source is `DeviceSupported`, which is what `EnsureSearchableNode` produces. If the searched side is anything else in a device's sequence, use `EnsureEngineSequenceNode`.
- **If the compiled run statement is not `DeviceSupported`** (a type whose `=` the device does not map), one restriction per outer row would read the whole table each time. Load the whole source once and keep it.
- **`BindToProcess`** must bind the run node too, as it does the variants. The prototype left this out.
- **A nil in the key** matches nothing (`CompareKeys`), so the run is empty and no statement is sent.
- **Rows the browse leaves out**, those with nil in a later order column without `include nil`, stay left out. `BrowseCopyTable.IsIncluded` does this.
- **Key row ownership**: `EnsurePartialKeyRow` can return a new row. Dispose it as `BrowseCopyTable` does.

### Outer joins that already copy

`LeftOuterJoinNode` and `RightOuterJoinNode` call `EnsureEngineSequenceNode` where the inner key is shared and the inputs could have been merged. Replace both calls, so that a shared key in a device's sequence always has one remedy. `ShouldMerge` is already false there, so the join falls through to the searched algorithm. At 1,000 outer rows the restriction is faster and holds one run in memory instead of the table.

With many outer rows the copy will win: by extrapolation from the table above, somewhere past 3,000. That was not measured, because `System.Temp` stops at 1,000 rows unless `MaxRowCount` is raised. Measure 10,000 outer rows once and put the figures in the `NOTE:` at `ShouldMerge`, which already records the same trade for unique keys.

## Related tickets

- `bug-a-merge-join-compares-by-a-sort-its-rows-are-not-in` (`fix/`) changes the same methods of `JoinNodes.cs`: which sort `CompareKeys` uses. Neither needs the other. With this change, a type whose default sort ignores case is matched on a device by `=`, which is what that ticket proposes everywhere.
- `having` and `without` have the same fault, hidden behind `debt-a-search-row-narrower-than-the-order-it-is-looked-up-in` (`backlog/`), which now says so. Leave both operators alone here.

## TODO

- Add the three shapes above to `DeviceSequenceProbe.Questions`, with an outer table keyed on something other than `S`. See them fail on SQL Server first. Add a question with a nil in the outer key.
- Add a check there that a join on a shared `Integer` key keeps its algorithm and does not take the new path.
- Implement the run-searching table and node flag, and call it from the inner, left and right joins.
- Replace the two `EnsureEngineSequenceNode` calls in the outer joins, and correct the comments above them and at `ShouldMerge`.
- Update the architecture page: the bullet on shared keys, and delete the closing `NOTE:` about this ticket.
- Known defects: add a row, and correct the end of K69, which names this ticket and the finished browse ticket as not covered.
- Add a migration note, or extend the one on outer joins in `operators-pushed-into-a-device.md` (3,646 words of 4,000 today).
- Update the remarks on the two `AnEngineAlgorithmOverADeviceSequenceAnswersWhatTheEngineAnswers` cases if they no longer describe what is asked.
- Run the two live device fixtures against real servers, and the coverage scripts for joins and cursors (`Cursors` and `NodeOptimization` name these algorithms). Run the documentation checks.
