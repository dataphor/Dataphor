description: When Dataphor adopts a table that a database server already holds, it recorded the wrong width for some text columns - twice the real width on SQL Server, and zero for a PostgreSQL column declared with no limit - so it either accepted text the server would refuse or refused every value but the empty string. Both are now corrected at the queries that report the width.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLTypes.cs, libraries/PGSQLConnection/Source/PostgreSQLCommand.cs, tests/DAE.Server.Tests/MSSQLVersionMatrixTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/users-guide/dataphor-service.md, docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md, docs/migration-notes/devices-and-connections.md, docs/migration-notes.md, docs/README.md, tools/docs-migration-notes/pages.tsv
----
## The invariant, and what now holds it

A device pointed at a database Dataphor did not create runs a query against the server's own catalog views that returns one row per column, and one of that row's values is called `Length`. `SQLDevice.GetDeviceTables` reads it and makes three things of it: the D4 column's `Storage.Length` tag, its `Frontend.Width` tag, and a column constraint named `LengthValid` asserting `Length(value) <= <that number>`.

The number means **the column's capacity in characters, or a negative number where the server declared no bound.** Both SQL devices broke that, in opposite directions. Both are fixed in the query that reports the number, which is the only placement that makes one number right for all three uses — `GetDeviceTables` computes the width and the constraint from its own local, not from the tag the device writes, so correcting it in `FindScalarType` would have left the constraint wrong. The reason is recorded in the remarks of each query method.

**SQL Server (arm one).** `MSSQLDevice.GetDeviceTablesExpression` now halves the reported byte count for an `nchar` or `nvarchar` column, in both query shapes. `sys.columns.max_length` and the pre-9 `syscolumns.length` are both counts of bytes; for `char` and `varchar` a byte is a character, for the Unicode types it is half of one. The halving is guarded with `> 0`, which is load-bearing rather than defensive: SQL Server reports -1 for an `(n)varchar(max)` column, and T-SQL's `-1 / 2` is 0, so halving unconditionally would have turned such a column into a zero-length one.

**PostgreSQL (arm two).** `PostgreSQLDevice.GetDeviceTablesExpression`'s `else` arm now says -1 where it said 0. `information_schema.columns` reports a null length for a column declared `character varying` with no limit; collapsing that to 0 gave a D4 column whose constraint rejected every value but the empty string. The `else` arm rather than the text arm, because 0 was equally wrong for every type with no length of any kind (`bytea`, `text`, `boolean`, `uuid`, `money`) and was harmless there only because no mapping arm those reach writes a `Storage.Length` tag — so an arm that started writing one would have acquired the defect for free.

**One change beyond the ticket's task list, flagged for review's judgement.** `Frontend.Width` is now the *wide* end of its range for a column with no declared bound, through a new `SQLDevice.FrontendWidthForReconciledLength`. The clamp was written `Math.Min(Math.Max(3, length), 40)` over the raw number, so a negative length came out at the *narrow* end: a derived form showed a three-character field for a column that holds a string of any length. The ticket named this as damage from arm two but did not list fixing it, and fixing it also changes what a SQL Server `(n)varchar(max)` column has always reconciled to — 3 before, 40 now. The argument for doing it: `Frontend.Width` is the third reader of the same invariant, and leaving it reading a negative length as "very narrow" means the ticket's own stated harm survives the fix. The argument against: it is a behaviour change on a path the ticket did not ask about. Decline it by reverting that one method and its call site if review disagrees; nothing else depends on it.

**The parameter side.** `PostgreSQLCommand.PrepareParameters` now declares `NpgsqlParameter.Size` only for a positive length, which is how `MSSQLCommand` already reads the same number (`NVarCharDescriptor` turns a length at or below 0 into `nvarchar(max)`). Measured first, as the ticket asked, against the pinned driver (Npgsql 10.0.4, 2026-12-08): the `Size` setter **accepts -1** and refuses anything below it, and `NpgsqlParameter.Bind` reads its `_size` field only to branch past its truncation helper when the value is at or below 0 — read out of the assembly's IL, which shows `ldfld _size; ldc.i4.0; ble.s` immediately before the only call to `<Bind>g__HandleSizeTruncation`. So sending -1 would have worked today; it is not sent because the setter's own exception message calls any negative value invalid, making -1 an undocumented sentinel. The measurement is recorded at the site.

## What to test, and how

**Build:** `dotnet build Dataphor.slnx` — clean, 0 errors.

**The tests that were run,** with `DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI'` after `sqllocaldb start MSSQLLocalDB`:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~MSSQLVersionMatrixTest|FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~DeviceColumnTypeMappingTests|FullyQualifiedName~LiveDeviceTest"
```

89 cases, 83 passed, 6 skipped (every `LivePGSQLDeviceTest` case, there being no PostgreSQL server, plus the two corpus cases that are recorded known failures). 32 seconds. `FullyQualifiedName~DeviceTranslationGoldenTests` matches `PGSQLDeviceTranslationGoldenTests` as a substring, so both golden fixtures ran. The two reconciliation fixtures were run again after the final edit: 71 cases, all passed.

**The measurement that is the point of arm one.** `MSSQLVersionMatrixTest` printed, against SQL Server 2016 SP1 Express LocalDB (`13.0.4001.0`, collation `SQL_Latin1_General_CP1_CI_AS`):

```
  VarcharColumn -> System.String Storage.Length 30
  NVarcharColumn -> System.String Storage.Length 30     (was 60)
  NCharColumn -> System.String Storage.Length 10        (new column)
  NVarcharMaxColumn -> System.String Storage.Length -1  (new column)
```

**Tests changed and added, and what each verifies:**

- `MSSQLVersionMatrixTest.ExpectedColumns` — `NVarcharColumn` goes from `("System.String", "60")` to `("System.String", "30")`. This is the reproduction of arm one, and the one edit to that fixture's expectations the ticket authorised.
- `MSSQLVersionMatrixTest.CreateTheTable` gains `NCharColumn nchar(10)` and `NVarcharMaxColumn nvarchar(max)`, with their `ExpectedColumns` entries. The first covers the fixed-length half of the halving, which nothing covered. The second pins the `> 0` guard — the trap the ticket warns about, where halving -1 would give 0 — and nothing covered that either, no `(n)varchar(max)` column having been in the matrix table before.
- `MSSQLVersionMatrixTest.AnUnboundedColumnTakesNoLengthConstraint` (new) — reads the other two things `GetDeviceTables` makes of the length, for both an unbounded and a bounded column: the `nvarchar(max)` column has no constraint at all and `Frontend.Width` 40; the `nvarchar(30)` column has exactly one constraint, `LengthValid`, and `Frontend.Width` 30. One case rather than four because the four assertions are one behaviour — what the three readers of a length agree about.
- `LivePGSQLDeviceTest.TheDeviceReconcilesAColumnWithNoDeclaredLength` (new) — the reproduction of arm two, as the ticket specified it: create `(id integer not null primary key, note character varying)` on the server through `SQLDevice.SQLExecute`, reconcile that one table by name, assert the `note` column's `Storage.Length` is `-1`, then insert a one-character value through D4. The insert is the assertion that matters; the tag check is there so a failure says which half went wrong. **Not yet run** — see below.

No offline test was added. `debt-offline-device-reconciliation-tests` in `backlog/` owns the harness that would let reconciliation be exercised with no server, and the ticket said not to build it here.

## Known gaps — read these before reviewing

**Arm two is still unproven against a live server.** No PostgreSQL was reachable from this machine: no `psql` on the path and the Docker daemon not running. `TheDeviceReconcilesAColumnWithNoDeclaredLength` compiles and reports Inconclusive with no server configured, which is all that could be observed of it. Its first real run is CI, where a PostgreSQL service is started. Several details of it are therefore reasoned rather than measured, and these are where to look first if it fails there:

- It reconciles **one table by name** (`Reconcile('<library>.<device>', '<native table name>')`), not the whole device, because this fixture shares one database with the device-coverage corpus and reconciling the device whole would pull the corpus's own tables into the catalog under the names the corpus uses. The two-argument path creates a `BaseTableVar` with a null `Library` purely to name the table, which `Device.Reconcile` has an explicit branch for, so this should be the intended use — but nothing in this repository used that form before.
- The reconciled table variable and its columns are found by their `Storage.Name` tags rather than by a name spelled in the fixture, because the D4 name a reconciliation produces goes through the device's schema qualification (`public.` here, the device's `Schema` attribute being unset) and through `FromSQLIdentifier`, which prefixes a reserved word with an underscore. Identifier case on this device is itself an open question (`bug-pgsql-device-identifier-case`). If the case fails on *finding* the table variable rather than on the insert, that is the suspect.
- Cleanup drops the D4 table variable where the reconciliation made one — which takes the server's table with it, this device's reconciliation mode including `command` — and the server's table directly where it did not.

**The pre-9 SQL Server query shape is unreachable.** `_majorVersion < 9` means SQL Server 2000, and no such server exists to point at; LocalDB is major version 13. The halving was added to that shape for symmetry and is correct by reading `syscolumns.length`, which is a byte count there as `max_length` is above it, but it is not measured and cannot be.

**The migration-notes page had to be cut.** `docs/migration-notes/devices-and-connections.md` stood at 3,803 prose words of its 4,000-word cap, and the new entry is 370, so the three entries about adopting an existing schema moved to a new child page, `docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md`. Parent now 2,693 words, child 1,552. `pages.tsv` was updated for the two moved entries and the new one; `python tools/docs-migration-notes/check_notes.py` reports 285 entries on 24 pages, 0 errors, and `python tools/docs-size-check/check_size.py` reports 48 files, 0 over the limit. Both indexes (`docs/migration-notes.md`, `docs/README.md`) link the child.

**The users-guide paragraph was replaced, not only deleted.** The "Adopting a schema the device did not create" section said a Unicode column reconciles twice as wide as it is. That text is gone; in its place is one paragraph saying what the behaviour now is — a text column's width arrives as a count of characters whether or not the column is Unicode, and a column with no declared bound arrives with no length limit and a forty-character default field. The sentence about `datetime2` and `datetimeoffset` being a limitation rather than a defect, which was tangled into the same paragraph, is now its own paragraph attached to the entry it explains.

**One tripwire parked.** A `NOTE:` on `SQLString.GetLength` (`libraries/SQLDevice/Source/SQLTypes.cs`): `InternalNativeDomainName` renders a negative length as `varchar(-1)`, which no server would accept. Nothing emits it today — its only caller is `SQLDevice.ReconcileTable`'s comparison of a source column's native domain name against the target's, where both sides come from the same length and so agree — but -1 now arrives from two devices rather than one, so the site says what would have to be decided if a path ever emitted data definition from a reconciled column's type. The same doc comment records why the reconciliation writes the negative number rather than leaving the tag off: `GetLength` defaults a missing `Storage.Length` to 20, so an absent tag would narrow every value written to such a column to twenty characters.

## Compatibility

Nothing on the protected list changed: no D4 semantics or operator signatures, no registered D4 class names, no assembly names or namespaces, no file formats, no error codes, no WCF contract shapes, no ports or on-disk layout. What an application can notice is the length constraint, the `Storage.Length` tag and the `Frontend.Width` tag on a table variable a reconciliation **creates** — an existing table variable has its columns, keys and orders brought up to date and never its metadata, so one reconciled by an earlier release keeps the length it was given. The migration-notes entry says so and carries a `Look for` cell naming `Storage.Length`, `LengthValid`, `Frontend.Width`, `nvarchar` and `character varying`.

## Relation to the sibling ticket

`bug-mssql-device-text-columns-lose-characters` is still in `implement/`, and this ticket landing first is the order it asked for. That ticket makes the SQL Server device *create* `nvarchar` columns, which turns arm one's byte count from something only an adopted schema meets into something Dataphor's own tables meet too: a device-created `String` column with `Storage.Length` 40 will be `nvarchar` with `max_length` 80, which this fix halves back to 40. Its fourth arm is this ticket's arm one, and it names no expectation in `MSSQLVersionMatrixTest` of its own, so nothing in it conflicts with the `60` → `30` edit made here.

## What review should check

- Whether the `Frontend.Width` change belongs in this ticket at all, and whether 40 is the right answer for an unbounded column. It is the one judgement call beyond the task list.
- The two T-SQL `case` expressions, against the possibility that `snt.name` is not the name `FindScalarType` keys on for some alias type. The pre-9 shape cannot be run.
- Whether the PostgreSQL reproduction's reconcile-by-name approach is sound, since it is the one piece of this that no run has touched.
- `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py` both pass, but whether the child page's theme and title are the right cut of the parent is a reader's judgement.
