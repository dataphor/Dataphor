description: A join between data of Dataphor's own and a table in a case-insensitive SQL Server database no longer leaves out matching rows when several rows of that table share the joined value and some are spelled in a different case.
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs, src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/DeviceSequenceProbe.cs, docs/architecture/devices/whose-answer-a-device-gives.md, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md
repro: verified
severity: wrong-result
likelihood: normal-use
----
# A join on a key several rows share asks the device where its run of equal rows ends

A case-insensitive database returns `a`, `A`, `a`, `A` as one run of equal values. The engine tells them apart, so a join that stepped along the run stopped at the first change of case (K76). For each outer row the engine now sends the device `where S = <key>`, holds the answer in a small buffer it sorts itself, and runs the join's existing walk over that.

- `Compiler.EnsureRunSearchableNode` marks the searched side (`BrowseNode.RunColumnCount`) in the inner, left and right joins, only where the device's sequence may differ from the engine's over the joined columns.
- A marked node executes as `BrowseRunTable`, or as one sorted copy (`BrowseCopyTable`) where the device has no map for the comparison.
- Joins on numbers, dates and times keep their plans.

## Review findings

**No defect found in the change, and no code changed in this pass.**

**Filed: `bug-a-cursor-over-an-outer-join-leaves-out-the-rows-with-no-match` (`fix/`).** Found by comparing device and in-memory joins under different cursor capabilities. A cursor that can move backwards or search leaves out an outer join's unmatched rows, because the engine adds a key column to the order without `include nil`. It is older than this ticket: the engine from before it does the same, on both servers, and with no database at all for a searchable cursor.

**Left as filed: `a-join-on-a-text-column-with-no-index-reads-the-table-once-per-row` (`plan/`).** A left or right join on an unindexed text column is slower than before. That is a real cost, and by the implement stage's figures it grows with each outer row. The old plan was fast and gave wrong rows, so I did not hold this change for it.

**Checked by running**, SQL Server 2016 LocalDB and PostgreSQL 16, device table against an in-memory copy:

- *Joins whose database side uses outer values.* The statement now runs at each search and not when the join opens, so a wrong stack position would show here. A local variable of an operator, with more variables declared after the cursor, and a column of an enclosing row both gave the in-memory answer, for left, right and inner joins.
- *Cursor capabilities*, forwards and backwards from the end. Inner joins agree throughout. Outer joins agree in every matched row, and differ only by the older defect filed above. The old engine, run on the same script, lost the K76 rows on SQL Server.

**Checked by reading, nothing found.**

- *Navigation:* `First`, `Last`, `Reset` and the end-of-file probe leave the join before its first row or past its last, so each run begins with a new search. No algorithm that receives a marked node calls `FindKey`.
- *Nil keys:* no statement is sent, and the join's comparison never matches a nil.
- *Locking, rebinding and cleanup:* the statement is compiled under the node's lock in the global context, as the browse variants are, and is rebound with them. The key row is disposed on close and before each search.
- *Tests:* the questions compare two answers and state no count. The plan checks hold a real choice, that a join on an `Integer` is not marked. None was cut and none was added.
- *Documentation:* the architecture page, K69, K76, the migration note and the `NOTE:` at `ShouldMerge` agree with the code.

**Known and accepted, from the implement stage, by reading only.**

- Rows that tie in the order are refused with error 104242. That needs a key tagged `DAE.Enforced = 'false'` that the data breaks, and is the tag's documented meaning (`SortTableBase.InternalOpen`).
- After a device error inside a search, reading on with the same cursor gives another error. `SortTableBase.InternalReset` already behaved so.
- No expression is known that searches the left side of an inner join in a device's sequence, so that call has not run over a device.
- `having` and `without` belong to `debt-a-search-row-narrower-than-the-order-it-is-looked-up-in`.

**Tripwires:** none new.

## What was run

`Dataphor.slnx` builds with 0 errors. The set below ran once, as parallel parts, and every part exited 0:

- `LiveDeviceTest`: 26 passed. `LivePGSQLDeviceTest`: 35 passed. The corpus case of each reports as skipped, as always.
- 46 passed: `CursorTest`, `DeviceTranslationGoldenTests`, `DeviceSupportedAlgorithmTest`, `HeldPlanStalenessTest`, and as neighbours `PreparedPlanRecompileTest`, `RemoteProposalStalenessTest`, `RemoteStreamValueTest`, `RemoteValidateTest` and `FrontendDerivationGoldenTest`.
- 38 coverage scripts for joins, cursors, orders, views, constraints and transactions: 31 passed and 7 reported as skipped, which is how the runner shows scripts the manifest does not mark `pass`. They include the three `Transaction.Atomicity.Test*MSSQL*` scripts, two of which the implement stage had not run.
- The documentation checks: links, sizes, migration notes, D4 examples, quoted blocks.
