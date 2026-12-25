description: Paging back and forth through a filtered list can skip rows, show some twice and change their order, when the list comes from a database table and the filter is one Dataphor has to apply itself.
prereq: engine-algorithms-assume-a-devices-order-is-their-own
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, src/engine/DAE/Runtime.Data/RowTreeScan.cs, tests/DAE.Server.Tests/DeviceBrowseProbe.cs, tests/DAE.Server.Tests/DeviceSequenceProbe.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/CursorTest.cs, docs/architecture/devices/whose-answer-a-device-gives.md, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, docs/migration-notes/d4-language/comparing-and-ordering-values.md
difficulty: hard
repro: verified
severity: wrong-result
likelihood: normal-use
----
# A browse over rows the engine filtered keeps one sequence

A *browse* (`BrowseNode`) serves a cursor that moves both ways and searches. It is a set of statements, called variants, each reading the source forward or backward from some row. Over rows a database sorted and the engine then worked on, some variants read in the database's order and others in the engine's, so paging back and forth lost, repeated and reordered rows.

## What was built

**The push-down** (`OrderNodes.cs`). Where a device sorted the source by its own comparison and the engine evaluates the rest, each variant's filter and sort are inserted beneath the engine's operators (`InsertBeneathEngine`), so the device does both. It passes `where`, `add`, `adorn`, `rename` and the left side of a left join, following the column names through each `rename`. The same `order by` stays on top and passes the rows through.

**The check.** `KeepsDeviceSequence` looks at the compiled variant, not at the expression. `IsCopied` decides once per node, under its lock, by compiling three variants: backward and forward from a full key, and the one with no starting row. A later variant that fails the check raises an internal error.

**The copy** (`BrowseCopyTable` in `OrderTables.cs`). Where a variant does not pass, the source is read once into a copy in the engine's order.

**The flag copy** in `BrowseNode.DetermineCursorBehavior` now requires the two orders to be equivalent.

## Differences from the ticket

- **Descending was not consistent before, although the ticket said it was.** `browse by { S desc }` over a source ordered by `S` gave the engine's order from the top and the database's after `Last`. It now takes the copy (`ReversesDeviceSequence`), which keeps the order such a list showed from the top. A `NOTE:` at `IsDeviceSequenceShared` says why it is not pushed down.
- **`CopyTable` alone was not enough as the fallback.** A browse leaves out rows with nil in an order column that does not say `include nil`, and `CopyTable` returned them. It also answered a search by part of the key with any row of the group, and a search past the end with the last row. `BrowseCopyTable` does what the variants do in all three cases.
- **A second defect, fixed here (K73).** Searching a browse by only the first columns of its order brought in rows with nil in the later ones. It needs no device. The fix is the loop in `EmitBrowseVariantExpression`, and it changes the statement for such a search on every device.

## Tests added

| Test | What it verifies | Before the change |
|---|---|---|
| `LiveDeviceTest` and `LivePGSQLDeviceTest`, `ABrowseOverADeviceSequenceKeepsOneSequence` | 23 questions in `DeviceBrowseProbe`: what `Next` returns from the start is exactly the expression's rows (less omitted nils), and `Prior` from the end and `Next` and `Prior` from every row found by `FindKey` agree with it. Where the first order column is an Integer, `FindNearest` by that column alone lands on the first match, and past the last value at the end. | Failed on both servers. The nil and search questions were added later and failed on both servers against the build without their fix |
| `CursorTest.ASearchByPartOfABrowsesOrderLeavesOutTheSameNils` | K73, over an in-memory table | Failed: found `3456`, expected `46` |

## What was run

`Dataphor.slnx` builds with 0 errors. All of these passed, with exit code 0, on SQL Server 2016 LocalDB and PostgreSQL 16:

- `FullyQualifiedName~.LiveDeviceTest` (26 passed, and the corpus case skipped as always) and `FullyQualifiedName~.LivePGSQLDeviceTest` (35 and 1).
- `FullyQualifiedName~.CursorTest` and `FullyQualifiedName~DeviceTranslationGoldenTests`. No golden changed.
- Coverage scripts by `Name=`: Browse, Cursors, CursorLibrary, CursorOpenFailure, Orders, Sorts, ScanTable, TableIndexer, TableLibrary, Tables, JoinKeyInference, SemiTables, NodeOptimization, TestSargabilityWithConversion, Views, ViewUpdatability, DML, NilLibrary, _3VLProofs, PlanCache, Derivation, ApplicationTransactions, KeyAffectingUpdate.
- The documentation checks: links, sizes, migration notes, D4 examples, quoted blocks, path hygiene.

**Not run:** any `UI.Tests` fixture, any client-stack or out-of-process cursor fixture, and the form derivation goldens. The derived-form path is covered only through `browse by` and `rename Main`.

**Checked by hand on SQL Server only, with no test:** insert, update and delete through a pushed-down, a copied and a descending cursor; where the cursor stands after a delete, the last row included; an application transaction; a source with both `ID` and `X.ID`. Apart from the corrected sequences, positions matched the build from before the change.

**Read from the PostgreSQL statement log, not asserted by a test:** which sources are pushed down and which are copied, and that Integer keys, and `Guid` keys on PostgreSQL, still read the plain ordered table. This was read before the nil and search fixes.

## Cost

200,000 rows, SQL Server LocalDB, Debug, one run, one-second resolution, measured before the nil and search fixes. A pushed-down list opens, steps and goes to the end in under 1 s each. A copied list (`over`) takes 7 s to open, then under 1 s a step.

## Known gaps, and where to look hardest

- **Projections, views and inner joins the engine evaluates take the copy**, so a list over one reads its whole source on opening. Projections and views could be pushed through. The `NOTE:` at `InsertBeneathEngine` says how.
- **On the copy, a search by part of the key steps back over every equal row.** `NOTE:` in `BrowseCopyTable.InternalFindNearest`.
- **The copy refuses rows that tie in its order** (error 104242). An order over a key tagged `DAE.Enforced = 'false'` whose data breaks the key would now fail when the list opens, where before it failed on the first step backward. This is by reading, not tried.
- **Pushed-down variants on PostgreSQL** have the cost that `a-postgresql-key-search-reads-the-rest-of-the-table` (`plan/`) describes.
- `InsertBeneathEngine` walks the plan node and its emitted text together and relies on the two having the same shape. A mismatch stops the descent, and the check then decides.
- Public C# surface: `CopyTable`'s constructor and `Node` property are typed `BaseOrderNode`, and the protected `EmitBrowse…Expression` methods of `BrowseNode` take the column names. The migration note says so.

## Documentation

`whose-answer-a-device-gives.md` describes the browse, and its closing `NOTE:` keeps only the shared-key search. K72 and K73 are in `known-defects.md`. There are two migration notes, with their lines in `pages.tsv`. The live fixtures' case counts in `AGENTS.md` were measured again (27 and 36).
