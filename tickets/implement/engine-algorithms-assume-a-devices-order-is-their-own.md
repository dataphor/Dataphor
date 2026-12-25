description: When Dataphor combines a table held in SQL Server or PostgreSQL with data of its own, it can silently lose rows or return duplicates, because it assumes the database sorted the rows by Dataphor's rules when the database used its own. Make Dataphor stop assuming that.
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Schema/TableVar.cs, src/engine/DAE/Schema/Device.cs, src/engine/DAE/Runtime.Instructions/TableNode.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs, src/engine/DAE/Runtime.Instructions/ProjectNode.cs, src/engine/DAE/Runtime.Instructions/QuotaNode.cs, src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Runtime.Instructions/RestrictNode.cs, src/engine/DAE/Runtime.Instructions/RenameNode.cs, src/engine/DAE/Compiling/Compiler.cs, libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLTypes.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, libraries/PGSQLDevice/Source/Device.PGSQL, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md
difficulty: hard
repro: verified
----
# Engine algorithms assume a device's order is their own

Found while planning `device-pushdown-comparison-and-order-semantics`, which settled that a device answers a comparison or an order by its database's rules. That ruling does not cover this. Here the engine takes rows the database sorted and runs an algorithm that compares neighbouring rows with the *engine's* comparison. The answer is neither the database's nor D4's.

## Reproduction

Measured 2026-12-24 on the build at `40ecfaa5`, with `dataphor d4 run --in-process`, against SQL Server 2016 LocalDB (`SQL_Latin1_General_CP1_CI_AS`) and PostgreSQL 16.2 (`English_United States.1252`). "Device" reads the table named `D…` on the device; "engine" is the same expression over an in-memory copy.

```d4
create table DS in Dev { S : String, V : Integer, key { S } };          // apple 1, Banana 2, cherry 3, Date 4
create table MS in System.Temp { S : String, W : Integer, key { S } };  // the same four keys
create table DG in Dev { G : Guid, V : Integer, key { G } };            // 1d00f663-1111-2222-3333-444455556666, 38166b83-…65, 68def521-…63, d5fca099-…64
create table MG in System.Temp { G : Guid, W : Integer, key { G } };
create table D2 in Dev { S : String, ID : Integer, V : Integer, key { S, ID } };  // (a,1) (A,2) (a,3) (A,4) (b,1)
create operator Unsupp(const AV : Integer) : Boolean begin result := true; end;   // no device map, so the engine evaluates it
```

| Row count of | Algorithm | Engine | SQL Server device | PostgreSQL device |
|---|---|---|---|---|
| `((MS left join DS) where IsNotNil(V)) over { W }` | `MergeLeftJoinTable` | 4 | **2** | **2** |
| `((DS right join MS) where IsNotNil(V)) over { W }` | `MergeRightJoinTable` | 4 | **2** | **2** |
| the same two over `MG` and `DG` | the same | 4 | **2** | 4 |
| `(D2 where Unsupp(V)) over { S }` | engine `distinct` | 3 | **5** | 3 |
| `(D2 where Unsupp(V)) group by { S } add { Count() C }` | the same | 3 | **5** | 3 |
| `(D2 where Unsupp(V)) return 2 by { S }` | quota | 4 | **2** | 4 |
| `(D2 where Unsupp(V)) return 1 by { S }` | quota | 2 | **1** | 2 |

Not affected, measured the same way: an inner join (it searches), `having`, `without`, `union`, `minus`, and a left join on an `Integer` key.

No unusual setting is needed. The merge is chosen whenever an outer join's outer side is an in-memory table keyed on the join column.

## Cause

`Schema.Order` says which columns a sequence is sorted by and not by whose comparison. A device-supported node's order is copied up through `CopyOrder` and compared with `Order.Equivalent`, and nothing downstream can tell it from an order the engine produced. Three consumers then rely on it:

- the merge joins, in the three `DetermineJoinAlgorithm` methods of `JoinNodes.cs`: `CompareKeys` decides which side to step;
- `ProjectNodeBase` with `DistinctRequired`, and `QuotaNode`: each expects equal rows to be adjacent. Their input is an `OrderNode` that passes its source straight through when the source's order looks equivalent (`OrderNode.ShouldExecute`);
- `ScanTable` in `RestrictTables.cs`, which finds its start in the device and tests its end with the engine's comparison. This one is read from the code and was not reproduced.

## Design

**Record whose sequence it is.** Add a boolean to `Schema.Order`, `IsDeviceSequence`: true where the rows arrive in this order by a comparison that may not be the engine's. It is a fact about a plan, so it is never emitted, never saved, and takes no part in `Equivalent`, `Equals` or `GetHashCode`.

**Set it in one place.** `TableNode.DetermineAccessPath`, when `DeviceSupported`: true if the node has an order and any of its columns is of a type the device does not order as the engine does. Setting it there rather than in `SQLDevice.DetermineCursorBehavior` matters: that method also runs for a node the device goes on to refuse, whose order would keep a stale flag.

**Ask the device.** A new virtual on `Schema.Device`, `OrdersAsEngine(Plan, IDataType)`, true by default because the in-memory devices compare with the engine's own nodes. `SQLDevice` overrides it to ask the mapped `SQLScalarType`, through a virtual there that is **false** by default, so a type map written outside this repository is safe without being changed. It is true for the numeric, `Boolean`, date and time maps and for PostgreSQL's `uuid`; false for every text map and for `MSSQLGuid`. A type whose default sort an application has replaced (`ScalarType.Sort` is not its `UniqueSort`) is false whatever its map says, because the device orders by the native value.

**Carry it.** Copy it in `TableNode.CopyOrder`, in the two copying constructors of `Schema.Order`, and in `RenameNode.DetermineOrder`. An `OrderNode` that does not execute takes its source's. A `BrowseNode` takes true when its source is device-supported and disagrees, or when its source's order is flagged: its variants are statements for the device. A node that sorts for itself starts from false.

**Stop relying on it**, three ways:

- *Merge joins.* Choose a merge only where neither input's order is flagged. The existing `else` branches then pick a searched join, which is already what the engine uses for these joins when the outer side is not an ordered in-memory table.
- *`distinct` and quota.* When the engine evaluates the node and its source's order is flagged, wrap the source in a `CopyNode` over the same order, from `DetermineAccessPath`. One compiler helper serves both. No SQL device maps `iCopy`, so the engine does the sort.
- *`ScanTable`.* Leave the `FilterTable` the method starts with where the source's order is flagged.

**Tradeoff taken.** A searched join issues one query per outer row, where the merge read the inner table once. Copying the inner table into memory and keeping the merge was the alternative; it was rejected because it holds the whole device table in memory. Neither cost has been measured. Measure both on 10,000 outer rows against a 200,000-row table and put the figures in the handoff and in a `NOTE:` at the merge condition.

## Edge cases & interactions

- **Integer, date and number keys keep their merge.** Check with `System.Diagnostics.GetJoinAlgorithm`; an integer left join must still report `MergeLeftJoinTable`. Losing it is the regression to look for.
- **Both sides on devices**, the same one or two. The merge compares with the engine either way, so either side's flag is enough.
- **`Unique` and `Boolean` flags through `like` types.** `Frontend.Width` and the like are mapped by their native type. Confirm by inspection that a `like Integer` type is true and a `like String` type is false.
- **Equality in the searched join is the searched side's.** On a case-insensitive database, `APPLE` in memory matches `apple` in the device when the device is searched. That is the ruling's behaviour, not a defect.
- **A device column whose values the engine cannot tell apart**: `UserID` on PostgreSQL holding `bob` and `BOB`. A `CopyNode` over an order ending in that key can raise error 104242 where a pass-through did not. By reading, any engine sort of such a table already does. Confirm, and record what happens in the handoff.
- **A nilable order column.** Both devices put an absent value first when ascending, which is where the engine puts it. By inspection of `TranslateOrder`.
- **Descending orders**, and `JoinOrdersAscendingCompatible`: the flag does not depend on direction. By inspection.
- **`order by` the application wrote**, evaluated by the engine over a device's equivalent sequence, still passes the device's sequence through. That is the ruling; do not force a sort.
- **Updating through the joins.** The searched algorithms already support it; the in-memory copy keeps `Updateable` from its source. By inspection.
- **Bookmark comparison** (`BrowseTable.InternalCompareBookmarks`) gives the engine's sign over a device's sequence. Out of scope; leave a `NOTE:` there.
- **Performance of ordinary reads must not move.** A device-supported plan gains one check while compiling and nothing at run time.

## Tests

One case in `LiveDeviceTest` and one in `LivePGSQLDeviceTest`, over one shared probe class in the manner of `DeviceNilTruthMapProbe`: every row of the table above, asserting the engine's count, plus the integer join's algorithm. The PostgreSQL cases that agree today stay in the probe, as the guard on over-correcting. Show the SQL Server and PostgreSQL cases failing before the change.

Also run `Cursors`, `NodeOptimization`, `Orders` and `JoinKeyInference`, which pin the algorithms over in-memory tables and must not change, and the device-coverage corpus and translation goldens of both devices.

`AGENTS.md` (`LiveDeviceTest`, `LivePGSQLDeviceTest`) and the skip counts quoted there state how many cases each live fixture has. Re-measure them.

## TODO

- Add `Order.IsDeviceSequence`, `Device.OrdersAsEngine` and the `SQLScalarType` virtual with its overrides; set and carry the flag
- Change the three merge conditions, `distinct`, quota and `ScanTable`
- Write the probe and the two live cases; show them failing first
- Measure the searched join against the copied merge and record it
- Add defect K69 to `docs/modernization-plan/known-defects.md`
- Add a migration note to `operators-pushed-into-a-device.md`: such a join or projection can return rows it used to lose, or stop repeating rows. Name `OrdersAsEngine` for a custom device
- Replace the closing `NOTE:` of `docs/architecture/devices/whose-answer-a-device-gives.md` with how the engine keeps the rule
