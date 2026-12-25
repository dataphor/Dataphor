description: A join between data of Dataphor's own and a table in a case-insensitive SQL Server database no longer leaves out matching rows when several rows of that table share the joined value and some are spelled in a different case.
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs, src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/DeviceSequenceProbe.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/architecture/devices/whose-answer-a-device-gives.md, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tools/docs-migration-notes/pages.tsv
difficulty: hard
repro: verified
severity: wrong-result
likelihood: normal-use
----
# A join on a key several rows share asks the device where its run of equal rows ends

A case-insensitive database returns `a`, `A`, `a`, `A` as one run of equal values. The engine tells them apart, so a join that stepped along the run stopped at the first change of case (K76). For each outer row it now sends the device `where S = <key>`, holds the answer in a small buffer the engine sorts, and lets the join's existing walk run over that.

## What changed

- `Compiler.EnsureRunSearchableNode`, beside `EnsureEngineSequenceNode`. The inner, left and right joins call it where they choose a `NonUnique…Searched…` algorithm, on whichever side is searched. It acts only where `Order.IsDeviceSequence` is true over the join's columns. It marks a `BrowseNode` over a source the device answers, and sorts anything else into a copy.
- `BrowseNode.RunColumnCount` is the mark. A marked node executes as `BrowseRunTable`, or as `BrowseCopyTable` where the compiled statement is not `DeviceSupported`. `BindToProcess` binds the statement again as it does the variants. `ShowPlan` writes the mark, as `RunColumnCount`, because no algorithm name shows it.
- `BrowseRunTable` (`OrderTables.cs`) reads nothing until `FindNearest`. A key with a nil in it sends no statement.
- The two `EnsureEngineSequenceNode` calls in the outer joins are gone, so a shared key in a device's sequence has one remedy. The four join tables are unchanged.
- `BrowseNode`'s compiling of a variant was split so that the new statement shares it (`EmitOriginNode`, `CompileNode`). The protected `EmitBrowseVariantNode` keeps its signature.

## Tests

`AnEngineAlgorithmOverADeviceSequenceAnswersWhatTheEngineAnswers`, on both live devices, through `DeviceSequenceProbe`:

- *a join*, *a left join* and *a right join on text several rows share*: the reproduction. On SQL Server each gave 2 rows of 5 before the change. PostgreSQL agreed before and after.
- *a left join, the rows with no match or no key*: a nil in the outer key and a value with no match. SQL Server gave 3 rows for 2 before.
- A join on text is marked in its plan, and one on a shared `Integer` keeps `NonUniqueRightSearchedJoinTable` and is not.

## Checked by hand, held by no test

With `dataphor d4 run --in-process` on SQL Server 2016 LocalDB and PostgreSQL 16:

- `TestNavigable` and `TestBackwardsNavigable` against an in-memory copy agree for inner, left and right joins, on `{ S }` and on `{ I, S }`, with nils in the inner column and with an empty outer table. Two joins on `S` alone, whose outer side was a projection, could only be read forward.
- PostgreSQL's statement log shows one `where "S" = $1` for each outer row that has a key, and none for the nil.
- With the device's map for `=` over `String` dropped, the joins still agree and the table is read once.

## Known gaps

- **A left or right join on a text column with no index got slower**, where the outer side is keyed on the joined column. The ticket's measurements all had an index. With 300 outer rows over 200,000, PostgreSQL went from 9 s to 26 s, and SQL Server stayed about even (10 s and 9 s). It grows with each outer row. I followed the ticket's decision and filed `a-join-on-a-text-column-with-no-index-reads-the-table-once-per-row` (`plan/`) with the figures and a candidate. If you think this should not land without it, the two removed calls are what to put back.
- With an index, 10,000 outer rows took 4 s where a copy took 6 to 7 s on SQL Server, and 5 to 6 s either way on PostgreSQL. So the copy does not win from about 3,000, as the ticket had extrapolated. These are single runs with one-second resolution. The `NOTE:` at `ShouldMerge` has them.
- No expression is known that searches the left side of an inner join in a device's sequence, so that call has never run over a device.
- A run whose rows tie in the browse's order is refused with error 104242, as `BrowseCopyTable` refuses them. It takes a key tagged `DAE.Enforced = 'false'` that the data breaks. Such a join did not fail before. By reading only.
- After a device error inside a search the buffer is left closed, so a caller that goes on reading the same cursor gets another error. By reading only.
- `having` and `without` have the same fault, hidden behind `debt-a-search-row-narrower-than-the-order-it-is-looked-up-in`. They call `FindKey`, which `BrowseRunTable` does not serve.

## What was run

`Dataphor.slnx` builds with 0 errors. All passed, against SQL Server 2016 LocalDB and PostgreSQL 16. Only comments and documentation changed afterwards, and the probe case was run again on both servers after the last build.

- `FullyQualifiedName~.LiveDeviceTest.` (26 passed, the corpus case skipped as always) and `FullyQualifiedName~LivePGSQLDeviceTest` (35 passed, the same).
- `FullyQualifiedName~CursorTest|FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~DeviceSupportedAlgorithmTest|FullyQualifiedName~HeldPlanStalenessTest`: 32 passed.
- 23 coverage scripts by `Name=`, being every script that contains `join` and the cursor, order and sort ones: 20 passed; `EntryLibrary` and `ForeignSuperKeysAndConstantReferences` are skipped as the manifest records, and `Transaction.Atomicity.SetTwo` because it is a fragment that other scripts run. The scripts that run it on a SQL Server (`Transaction.Atomicity.Test*MSSQL*`) were not run.
- The documentation checks (links, sizes, migration notes, D4 examples, quoted blocks) and path hygiene, whose one finding is the deleted implement ticket, unreadable until the deletion is committed. The migration-notes entry's opening words changed, so its key in `pages.tsv` did too.
