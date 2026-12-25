description: Reading the result of an outer join through a cursor that can move backwards or search leaves out the rows that had no match, although the same expression read only forwards returns them.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Compiling/Compiler.cs, src/client/DAE.Client/TableDataSet.cs, tests/DAE.Server.Tests/CursorTest.cs, tests/DAE.Server.Tests/DeviceBrowseProbe.cs, docs/developers-guide/space-between-data.md, docs/migration-notes/d4-language/comparing-and-ordering-values.md, docs/modernization-plan/known-defects.md
difficulty: medium
repro: verified
severity: wrong-result
likelihood: normal-use
----
# A cursor's capabilities, and an `order by`, must not decide which rows it returns

## What is wrong

A cursor that has to move backwards or search is given a browse (`BrowseNode`) where its source cannot do that itself. A browse leaves out every row with no value in a column of its order, unless that column says `include nil`. That is right for a `browse by` an application wrote. The engine also adds browses the application did not write (`IsAccelerator` is true on those), and they leave rows out in the same way:

- **No order asked for.** `Compiler.EmitBrowseNode(Plan, TableNode, Key, MetaData, bool)` builds the order from the key, without `include nil`. The key of an outer join contains the key of its optional side, which has no value in a row with no match.
- **An `order by`.** `EmitBrowseNode(Plan, TableNode, bool)` takes the source's order as it is. Both the columns the application named and the key columns `EnsureOrderUnique` appended lack `include nil`, so it is not only outer joins: a plain table with a nilable column in its order or its key loses rows too.

## The fix

In `BaseOrderNode.DetermineOrder` (`OrderNodes.cs`), after `EnsureOrderUnique`, set `IncludeNils` on every column of `Order`, unless the node is a `BrowseNode` that is not an accelerator (one the application wrote with `browse by`). The columns there are the node's own copies, so changing them affects nothing else. `RequestedOrder`, which is what `EmitStatement` writes, stays as the application wrote it.

Do it in that one place rather than in the two `EmitBrowseNode` overloads. It then also covers `EnsureSearchableNode`, which passes orders built without `include nil` (`RestrictNode.FindScanOrder`).

**Include the `OrderNode` and `CopyNode`, not only the accelerator browse.** A client data set takes its order from the cursor (`TableDataSet.SetOrder`), and when it is closed and opened again it writes that order out, as a `browse by` unless `UseBrowse` is off (`View.cs`). An order reported without `include nil` would then lose the rows on the second opening. That follows from reading the client; it has not been run.

**Leave `EnsureOrderUnique` alone.** It also completes the order of a `browse by` the application wrote. Whether those lists should show more rows is the owner's decision, in `a-browse-by-loses-rows-through-a-column-it-does-not-name`, so a `browse by` must return exactly what it does today.

`OrderColumn.Equivalent` ignoring `IncludeNils` causes no harm here: a source that is taken as it is returns its own rows, and leaving some out there is what its own `browse by` asked for.

## Measured

2026-12-25, `dataphor d4 run --in-process`, on `System.Temp`, SQL Server 2016 LocalDB and PostgreSQL 16.2. `LN` has three rows (`V` 1, 2, 3; `S` nil, b, c), and `LD` has two rows for the first of them. `NK { A, B { nil }, V, key { A, B } }` has five rows, three with no `B`. Every cursor was read forwards, read backwards from `Last`, and searched with `FindKey` for each of its rows.

| Cursor, moving both ways and searchable | Before | With the fix |
|---|---|---|
| `LN left join LD`, in `System.Temp` | 2 rows of 4 | 4 |
| `LN left join LD order by { V }`, on either server | 2 of 4 | 4 |
| `LN left join LD order by { S }`, on either server | **0 of 4** | 4 |
| `NK order by { A }`, on either server | 2 of 5 | 5 |
| `OM left join SGC`, and the right join, `SGC` in `System.Temp` | 1 of 3 | 3 |
| `((LN left join LD) where <an operator with no device map>) where V > 1`, all three | 0 of 2 | 2 |
| every `browse by` tried | - | unchanged |

Paging and `FindKey` were right in every fixed case. One miss remains and is not this defect: `FindKey` in `LD right join LN` on a server, which is `bug-a-condition-on-the-shared-column-of-a-right-join-finds-nothing`.

**Speed.** The longer condition costs nothing that could be measured. Over 50,000 rows, 25 repetitions each of going to both ends, a search and 20 rows forward, a search and 20 back, and a `FindKey` took the same time before and after on both servers, to within the one second D4's clock resolves. The cases were `Big order by { S }` with a third of `S` nil, and an outer join. The outer join was a `browse by` run with its appended columns including nils, which sends the same kind of condition. A column that cannot be nil gets no extra condition.

**Existing tests**, run against the changed engine from a copy of the test output, all passed: `CursorTest`, `DeviceTranslationGolden*`, `FrontendDerivationGoldenTest`, and the scripts `Orders`, `Browse`, `CursorLibrary`, `CursorOpenFailure`, `Cursors`, `JoinKeyInference` and `RowParameterColumnOrder`. No golden changed. The live device fixtures were not run.

## TODO

- Make the change in `BaseOrderNode.DetermineOrder`, with a comment saying why an application's own `browse by` is excepted.
- `CursorTest`: one case that needs no database. Over `OM left join SGC` in `System.Temp`, a `navigable, searchable` cursor returns the same rows as a `navigable` one. It fails today.
- `DeviceBrowseProbe.NilQuestions` (both live fixtures use it): add questions with no `browse by` and nothing omitted, over an `order by` naming a nilable column, an `order by` whose appended key column is nilable, and an outer join with an `order by`. Write the `order by` inside the expression. Check that they fail before the change. LocalDB and a throwaway PostgreSQL 16 cluster both work on this machine.
- Check the reopening case above through `DataView`: open over `OM left join SGC order by { W }`, close, open again, same rows. Add it as a test if an existing client fixture reaches it cheaply; otherwise report what was seen.
- Developer's Guide, `space-between-data.md`: say that only a `browse by` leaves rows out, and that an `order by`, or a cursor given no order, never does.
- Migration note in `comparing-and-ordering-values.md`: lists read with an `order by` or no order can show rows they used to leave out. Look for `order by`, `left join`, `right join`, `backwardsnavigable`, `searchable`. Run `check_notes.py` and the docs size check.
- Known-defects entry: the next free K number after K77.
- Tests to run: the fixtures and scripts listed above, `LiveDeviceTest` and `LivePGSQLDeviceTest` filtered to the browse case, and any new client case.
