description: When Dataphor combined a table held in SQL Server or PostgreSQL with data of its own, it could silently lose rows or return duplicates, because it assumed the database sorted the rows by Dataphor's rules. It no longer assumes that.
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Schema/TableVar.cs, src/engine/DAE/Schema/Device.cs, src/engine/DAE/Runtime.Instructions/TableNode.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs, src/engine/DAE/Runtime.Instructions/ProjectNode.cs, src/engine/DAE/Runtime.Instructions/QuotaNode.cs, src/engine/DAE/Compiling/Compiler.cs, libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLTypes.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs, tests/DAE.Server.Tests/DeviceSequenceProbe.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, docs/architecture/devices/whose-answer-a-device-gives.md, docs/modernization-plan/known-defects.md
difficulty: hard
repro: verified
----
# Engine algorithms assume a device's order is their own

The engine ran merge joins, duplicate removal, quotas and range scans over rows a database had sorted, and compared them by its own rules. Where the two sets of rules differ, as they do for text, rows were lost or repeated (defect K69).

- `OrderColumn.IsDeviceSorted` now records that a device sorted the rows by that column with a comparison that may not be the engine's. `Schema.Device.OrdersAsEngine` answers the question for a type. SQL devices answer true for numeric, Boolean, money, date and time types, and PostgreSQL also for `uuid`.
- An algorithm that compares such a column takes another way. A join searches the inner table if its key is unique, and otherwise merges a sorted copy. `distinct` and quotas read a sorted copy. A range tests each row.
- `DeviceSequenceProbe` asks 16 questions of a device table and of a copy in memory, on both live servers.
- K70 was fixed on the way: `T as table { … }` over a table with no order did not compile.

## Review findings

### Checked

The implement diff was read before the handoff, then every node that produces, passes on or uses an order; the type maps of both SQL devices; the new tests; and the architecture page, migration note and defect record.

By hand, device against a copy in memory, on SQL Server 2016 LocalDB and PostgreSQL 16.2: which join algorithm each numeric, Boolean, money, date and time type gets (all keep the merge); `Guid` (merges on PostgreSQL, is searched on SQL Server); joins between two devices; and `rename`, `adorn`, `add`, `over`, `group by`, `return`, `minus`, `between`, `having` and `without` over device rows. Every count agreed. Two of those comparisons were 0 against 0 and so prove nothing. The one failure was K71, below.

### Fixed in this pass

- **K71: SQL Server refused to read a table in the order of a column whose type has its own default sort.** The device wrote that column twice in the `order by`. The fault is older than this ticket: the engine at `ticket(plan): device-pushdown-comparison-and-order-semantics` gives the same error. Fixed in `SQLDevice.TranslateOrder`, with the golden cases `Table.ReplacedSort` and `Query.Order.ReplacedSort`, a K71 row and a migration note. On the live server the left join that failed now returns its 3 rows.
- **The golden case `Query.Order` tested no order.** Its text lacked `select`, so the `order by` was silently dropped. It now asks for an order, and both devices' files show one.

### Filed

- **`bug-a-merge-join-compares-by-a-sort-its-rows-are-not-in`** (`fix/`, new). A merge join between tables in memory loses rows when the key's type has its own default sort: 0 of 2 rows measured, on the engine before and after this ticket. Not fixed here, because the fix also settles which rows match, which is D4 behaviour.
- **`bug-a-search-for-a-shared-key-misses-rows-that-differ-only-in-case`** gained a section: `having` and `without` search the same way. That is from reading the code; it was not run.

### The PostgreSQL slowdown

The handoff asked for a judgement. **I agree with searching a unique inner table.** Copying it would hold the whole table in memory even for a few outer rows. The cause is that the PostgreSQL search query has no row limit, and `a-postgresql-key-search-reads-the-rest-of-the-table` in `plan/` owns that. Until it lands, a large join of this shape on PostgreSQL can be very slow: the implementer stopped a 10,000-row join against 200,000 rows after 150 s, where the merge that gave wrong rows took 5.7 s. The figures are in the `NOTE:` at `ShouldMerge` and in the migration note.

### Tripwires

None added. The implementer's `NOTE:` comments cover the conditional concerns I met: `ShouldMerge`, `DetermineScanAlgorithm`, `SQLDevice.OrdersAsEngine` and `BrowseTable.InternalCompareBookmarks`.

### Nothing found

- **Resource cleanup, error handling, type safety**: the change adds a flag and a choice between existing algorithms. It opens nothing new, and the flag is only set on orders that belong to one plan.
- **Tests to cut**: none. The two live cases share one probe, and each failed on the unchanged engine.

### Still open

- No automated test holds "a type whose default sort was replaced is not ordered as the engine orders it". It was checked by hand, and the new `fix/` ticket asks for the test, because the in-memory copy it would compare with is wrong today.
- `debt-a-search-row-narrower-than-the-order-it-is-looked-up-in` is still in `backlog/`. `having` and `without` over a device table joined on the leading part of its key find no match at all, so it deserves promotion.
- A device outside this repository that sorts by other rules must override `OrdersAsEngine`; the default is true. The migration note says so.

### What was run

After the last source change, `dotnet build Dataphor.slnx`: 0 errors. Then one ring of tests in four parallel parts, each with exit code 0:

- `FullyQualifiedName~LiveDeviceTest` with SQL Server 2016 LocalDB: 25 passed; the corpus case is reported as a warning with 57 of 962 failing, as recorded.
- `FullyQualifiedName~LivePGSQLDeviceTest` with PostgreSQL 16.2: 34 passed; the corpus case with 57 of 936 failing, as recorded.
- 34 coverage scripts: the implementer's nineteen, and as neighbours `Views`, `ViewUpdatability`, `ViewDependencies`, `Exists`, `DML`, `TableIndexer`, `Devices`, `Derivation`, `ApplicationTransactions`, `TestSargabilityWithConversion`, `BinaryComparison`, `TestAdornedConstraints`, `SessionTables`, `Types.CompoundEquality` and `MaximumRowCount`. 32 passed; `MaximumRowCount` and `ViewDependencies` failed in their recorded way (`test-pre-3-1-scripts-policy`).
- Fixtures `DeviceTranslationGoldenTests`, `ParserRoundTripCorpusTest`, `MetadataTagNameTest`, `CursorTest`, `HeldPlanStalenessTest`, `PreparedPlanRecompileTest`, `DeviceSupportedAlgorithmTest`, `QuotaDeleteCostTest`, `MemoryDeviceConcurrencyTest`, `DeviceColumnTypeMappingTests`, `DeviceOperatorMapDefaultClassTest`, `ViewTagPrecedenceTest` and `RemoteValidateTest`: 786 passed, 19 skipped. The 19 are parked documents under `legacy/` that do not parse, which are probably the 19 the handoff did not list.

The documentation checks (links, sizes, migration notes, D4 examples, quoted blocks) and the path-hygiene check report no errors.
