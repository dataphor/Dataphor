description: Reading the result of an outer join through a cursor that can move backwards or search leaves out the rows that had no match, although the same expression read only forwards returns them.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Runtime.Instructions/RestrictNode.cs, src/engine/DAE/Runtime.Data/RestrictTables.cs, tests/DAE.Server.Tests/CursorTest.cs, tests/DAE.Server.Tests/DeviceBrowseProbe.cs, tests/DAE.Server.Tests/DeviceSequenceProbe.cs, tests/DAE.Server.Tests/OutOfProcessClientTest.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/ScanTable.d4, docs/developers-guide/space-between-data.md, docs/migration-notes/d4-language/comparing-and-ordering-values.md, docs/modernization-plan/known-defects.md
difficulty: medium
repro: verified
severity: wrong-result
likelihood: normal-use
----
# Only a `browse by` an application wrote leaves out rows with no value

## What was wrong, and the rule now

A browse (`BrowseNode`) leaves out every row with no value in a column of its order, unless the column says `include nil`. The engine adds browses of its own where a source cannot go backwards or search, and those left rows out too. Now every order the engine makes includes such rows, and only a `browse by` that an application wrote leaves them out.

## What changed

- **`BaseOrderNode.DetermineOrder`** sets `IncludeNils` on every column of the order, unless the node returns the rows of a written `browse by`. `EnsureOrderUnique` and `RequestedOrder` are untouched.
- **One departure from the ticket.** It said to except only the written `BrowseNode`. A static or countable cursor puts a `CopyNode` over that browse, and marking the copy's order `include nil` made a client view show extra rows when it was opened a second time. `HasRowsOfWrittenBrowse` therefore excepts the copy as well.
- **`RestrictNode` and `ScanTable`**, which the ticket did not foresee. A range the engine evaluates reads along an order. With nils now in the browse beneath it, `I < K[5].I` over a nilable column went from right to wrong on both servers. The same fault was already there for tables in memory. The scan now starts after the rows with no value. The browse added for a scan still leaves out nils in the columns that have a condition, because reading them made a range over 50,000 rows, a third of them nil, about ten times slower.
- **A second fault at the same site.** A range over a table with a declared descending order read the bounds the wrong way round (`I > 1` returned the wrong rows, `I < 5` returned none). `IsValidScanOrder` now refuses a descending scan column.

Joins improved as well: a join of data in memory with a device table whose key has a nilable column used to miss the rows with a nil there (0 of 3 matches found, now 3).

## Tests added, and what each verifies

| Test | Verifies |
|---|---|
| `CursorTest.ACursorThatGoesBothWaysOverAnOuterJoinKeepsTheRowsWithNoMatch` | The reproduction, in `System.Temp`: forwards then backwards over a left join |
| Three questions in `DeviceBrowseProbe.NilQuestions` (both live fixtures) | `order by` a nilable column, `order by` completed with a nilable key column, `order by` over an outer join |
| Three questions in `DeviceSequenceProbe` (both live fixtures) | A join on the first column of a key that is nil in its second; a range above a value in an order that is nil in its second column; a range below a value over a column that is nil in some rows |
| `OutOfProcessClientTest.AViewOpenedAgainShowsTheSameRows` | A `DataView` closed and reopened shows the same rows: outer join, outer join with `order by`, and a static `browse by` |
| `TestScanNil` block at the end of the coverage script `ScanTable` | Ranges over a nilable column, and over a descending order, in memory |

All of them fail on the engine as it was before the change. For the view test, the outer join fails on both openings and the `order by` case on the second only, as the ticket predicted. Its `browse by` case passes on the old engine; it guards the departure described above and failed on the first version of this fix.

## What was run

`dotnet build Dataphor.slnx`: 0 errors. All of the following passed on the final code, exit code 0, with SQL Server 2016 LocalDB and PostgreSQL 16.2 for the live cases:

- `LiveDeviceTest.ABrowseOver*`, `LiveDeviceTest.AnEngineAlgorithm*`, and the same two of `LivePGSQLDeviceTest`
- `OutOfProcessClientTest`, `CursorTest`, `DeviceSupportedAlgorithmTest`, both `*DeviceTranslationGoldenTests`, `FrontendDerivationGoldenTest`; no golden changed
- Scripts `ScanTable`, `Orders`, `Browse`, `CursorLibrary`, `CursorOpenFailure`, `Cursors`, `JoinKeyInference`, `RowParameterColumnOrder`, `NodeOptimization`, `Sorts`, `Tables`, `SemiTables`, `Views`, `TableIndexer`, `NilLibrary`, `TableLibrary`, `ViewUpdatability`, `SessionTables`, `TableCallsWithStackReferences`, `KeyAffectingUpdate`. `ForeignSuperKeysAndConstantReferences` was in the filter too and reported Skipped
- The migration-notes, docs size, docs link and path hygiene checks

By hand, 31 range expressions and 20 cursor and join expressions were compared before and after on `System.Temp` and both servers. The ranges now agree on all three. Every `browse by` returned what it did before, except two over a range (`NE where I < K[9].I browse by { I }` and `{ I desc }`) that had been losing a row to the engine's own browse beneath them.

## Where to look

- **Speed.** Ranges above and below a value over 50,000 rows took the same time before and after on both servers, over 11 repetitions and two rounds. That was measured before the `CopyNode` refinement, which does not touch those plans. Joins and `order by` lists were not timed with this code; the ticket's own figures, from before the work, found no difference for `order by`.
- **Tripwire.** `ScanTable.ResolveKeys` steps over rows with no value one at a time. That is fine unless a column of a large in-memory table is mostly nil; a `NOTE:` is at the site.
- **A descending scan column** is refused, so such a range uses another order or one the engine adds. The cost over a large table in memory was not measured.
- **`MayScanNils`** is a new public property on `RestrictNode`. Nothing was removed or renamed.
- The device corpus and the rest of the live fixtures were not run.

## Documents

Developer's Guide: only a `browse by` leaves rows out. Migration notes: three entries (lists, joins, ranges). Known defects: K78 and K79.

## Filed

`bug-a-change-to-a-device-row-whose-key-has-a-nil-does-nothing` in `fix/`: on both SQL devices, updating or deleting a row with a nil in its key silently changes nothing. It was there before this work and is separate from it.

`a-browse-by-loses-rows-through-a-column-it-does-not-name` stays in `blocked/`, and nothing here decides it.
