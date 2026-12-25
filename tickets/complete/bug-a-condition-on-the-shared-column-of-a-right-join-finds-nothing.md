description: Filtering a right join by the column it joins on lost the rows that had no match, when the join was run by SQL Server or PostgreSQL. That, other uses of the column, and right joins nested inside one another now give the answers the engine gives.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: libraries/SQLDevice/Source/SQLOperators.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/MSSQL/Query.Join.Right.Nested.sql, tests/goldens/devices/PGSQL/Query.Join.Right.Nested.sql, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections/operators-pushed-into-a-device.md, tools/docs-migration-notes/pages.tsv, AGENTS.md
----
# A SQL device read the joined column of a right join from the wrong table

A natural right join has one column for the value both tables share, and its value comes from the right table. Two changes in `SQLJoin.Translate`, shared by the SQL Server and PostgreSQL devices, make every operator over the join read it from there:

- When the two sides' query contexts are merged, the left side's copy of a shared column is left out (the implement stage).
- A right operand that holds joins of its own is nested in a select, as a left join's already was (this review).

Goldens `Query.Join.Right.Restrict`, `Query.Join.Right.Join` and `Query.Join.Right.Nested` hold the statements, and K80 in the known-defects record describes the defect.

## Review findings

**Found and fixed: a regression in `A right join (B right join C)`.** With the implement stage's change alone, both servers refused this expression, with no condition on top of it. The device appends the right operand's joins after the outer join, whose `on` clause then named `C` before `C` was joined. Before the ticket the statement ran and matched on `B` instead, giving wrong rows. The same flattening had always made a `by` condition over the operand's second table fail, for example `E right join (N join E) by EW = W`. Nesting the operand corrects both. It also nests operands such as `A right join (B join C)` that were correct when flattened; one rule matching the left join's was preferred to a test of which table the condition reads. No existing golden changed.

**Checked on live servers.** The known gaps in the handoff were measured with the built code: 30 expressions, each asked of device tables and of in-memory copies, on SQL Server 2016 LocalDB and PostgreSQL 16.2.

- All 30 agree on both servers. With the code from before the ticket, 20 of the 30 disagree on both.
- They cover conditions, projection, rename, extension, aggregates, `having`, `without`, `include rowexists`, a nested left operand, a right join on either side of another, and inner and left joins as controls.
- Key search (`FindKey`): `TestSearchable` over a right join browsed by the shared column passes on both servers, and fails on both with the earlier code.

**Checked by reading.** The left range variables are copied, so the join condition and the `rowexists` column still find the left column through `leftContext`. The left `AddedColumns` need no filter, because a natural right join nests a left operand that has any. Line endings are preserved. The implement stage's two tests each pin a different shape and were kept; one was added for the regression.

**Documentation.** K80 and the migration note said nothing of nested right joins, and the note claimed `by` conditions were never affected; both are corrected, with the note's `pages.tsv` key. The golden corpus count in `AGENTS.md` is 49. No page under `docs/architecture/` describes this translation, so none needed a change.

**Major findings, new tickets, tripwires:** none. The one serious defect had a local fix at the site this ticket already changes, and nothing conditional was noticed.

## What was run

- `dotnet build Dataphor.slnx` (Debug): 0 errors.
- `LiveDeviceTest` against LocalDB: 26 passed, 1 skipped. `LivePGSQLDeviceTest` against a throwaway PostgreSQL 16 cluster: 35 passed, 1 skipped. The skipped case in each is the device-coverage corpus, which reports its recorded expected failures as a warning. Both were run before and after the review's fix, because it changes the translation they cover.
- `DeviceTranslationGoldenTests`, both devices: 16 passed.
- `check_notes.py`, `check_size.py`, `check_paths.py` and the documentation link check: no findings.

The coverage scripts were not run: they use the in-memory device, and the change is only in the SQL devices' translation.
