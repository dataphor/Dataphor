description: Paging back and forth through a filtered list no longer skips rows, shows some twice or changes their order, when the list comes from a database table and the filter is one Dataphor has to apply itself.
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, src/engine/DAE/Runtime.Data/RowTreeScan.cs, src/engine/DAE/Runtime.Data/TableValue.cs, tests/DAE.Server.Tests/DeviceBrowseProbe.cs, tests/DAE.Server.Tests/CursorTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/architecture/devices/whose-answer-a-device-gives.md, docs/modernization-plan/known-defects.md
----
# A browse over rows the engine filtered keeps one sequence

A *browse* (`BrowseNode`) serves a cursor that moves both ways and searches. It is a set of statements, called variants, each reading the source forward or backward from some row. Over rows a database sorted and the engine then worked on, some variants read in the database's order and others in the engine's (K72).

- **Push-down.** Each variant's filter and sort go beneath the engine's `where`, `add`, `adorn`, `rename` and the left side of a left join, so the device does both (`InsertBeneathEngine`).
- **Check.** The compiled variant is inspected, not the expression (`KeepsDeviceSequence`), once per node.
- **Copy.** Where a variant does not pass, or the browse is the reverse of the device's order, the source is read once into a copy the engine sorts (`BrowseCopyTable`).
- **K73.** A search by the first columns of a browse's order no longer brings in rows with nil in the later ones. This needs no device.

`ABrowseOverADeviceSequenceKeepsOneSequence` holds it on SQL Server and PostgreSQL, over 23 questions.

## Review findings

**Fixed in this pass.** Each search fix has a test that failed first.

- **K74, a search landed on the wrong row** (`Scan.InternalFindNearest`, `RowTreeScan.cs`). It is older than this ticket, and `BrowseCopyTable` depends on it. In a tree of more than 100 rows, searching for a key between two nodes while the cursor stood past the end answered the last row (505 found 1500). In a descending read from before the first row it answered 510 from a slot no longer in use. The begin and end flags are now cleared before the step. `CursorTest.ASearchLandsOnTheSameRowFromEitherEnd`.
- **K75, a search row's nil was looked up by position instead of by name** (`Table.EnsurePartialKeyRow`, `TableValue.cs`). Also older, and used by both kinds of browse. `CursorTest.ASearchTakesItsRowsColumnsInAnyOrder`.
- Both have a row in `known-defects.md` and share one migration note.

**Filed: `a-list-over-a-view-reads-its-whole-source-on-opening` (`plan/`).** The implementation left lists over views and projections on the copy, with a `NOTE:` saying to act if they turn out slow. That is not conditional. Over 200,000 rows on SQL Server, a list over a view opens in 7 to 8 s, and opened in under 1 s before this change (measured with both engines; stepping back went from 10 to 11 s to under 1 s). Applications list over views routinely. The fix has to keep the view owner's rights, so it needs a design. The comment at `InsertBeneathEngine` now names the ticket.

**Tripwires, already at their sites and left there.** The step back over equal rows in `BrowseCopyTable.InternalFindNearest`; the descending order that is not pushed down, at `IsDeviceSequenceShared`; the sign of a bookmark comparison, in `BrowseTable.InternalCompareBookmarks`.

**Checked by reading, nothing found.**

- *Correctness of the insertion:* column names through nested and exchanging renames; the plan node and its text having different shapes (the descent stops and the check decides); a condition on the order's columns moving beneath each operator passed.
- *The check:* an accelerator on top of a variant makes it fail, which gives the copy and not a wrong answer. A later variant that fails raises an error. No source was found where the three compiled at first pass and another fails.
- *Locking and cleanup:* `IsCopied` compiles under the same lock, and in the same global context, as `BrowseTable.CreateTable` always has. Key rows are disposed on every path.
- *The copy against the variants:* omitted nils, partial keys, a key past the end, an empty source and a search row with no usable column land in the same place.
- *Tests:* the probe states no expected order and compares each walk with the first, so it does not restate the implementation. None was cut.
- *Documentation:* the architecture page, K72, K73 and the two earlier migration notes agree with the code.

**Known and accepted.** The copy refuses rows that tie in its order (error 104242). That needs a key tagged `DAE.Enforced = 'false'` whose data breaks it. Such a list used to fail on the first step backward and now fails on opening. This is the documented meaning of the tag (`SortTableBase.InternalOpen`). By reading only.

## What was run

`Dataphor.slnx` builds with 0 errors. The set below ran once, after the fixes, with exit code 0, against SQL Server 2016 LocalDB and PostgreSQL 16:

- `DAE.Server.Tests` fixtures, 166 passed and the two corpus cases skipped as always: the two live device fixtures, the device translation goldens, `CursorTest`, `MemoryDeviceConcurrencyTest`, `HeldPlanStalenessTest`, `OutOfProcessProtocolTest`, `RemoteProposalStalenessTest`, `RemoteStreamValueTest`, `RemoteValidateTest`, `SchemaCacheInvalidationTest`, the store contracts, and `FrontendDerivationGoldenTest`. The client-stack, out-of-process and derived-form fixtures are the ones the implement stage had not run.
- 33 coverage scripts, 31 passed and two failing in their recorded way (`DerivationMaps`, `MaximumRowCount`): the implement stage's 23, and `DerivationMaps`, `DetailLookupTest`, `Explode`, `References`, `SessionTables`, `SystemCatalog`, `MaximumRowCount`, `Aggregates`, `TestProject`, `Transaction.RolledBackDrop`.
- `UI.Tests`, 78 passed: `AttachedDataViewTest`, `WindowsClientSmokeTest`, `FormActivationRoundTripTest`, `SourceSurrogateTest`.
- The documentation checks: links, sizes, migration notes, D4 examples, quoted blocks, path hygiene.
