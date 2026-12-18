description: Dataphor's SQL Server connection failed outright when a query returned a column holding a map shape, because the database client can only hand such a value over through a component Dataphor does not ship. The connection now reads the value as the plain bytes the database stores.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/Server/Connection/MSSQLCursor.cs (new), src/engine/Server/Connection/DotNetCursor.cs, src/engine/Server/Connection/MSSQLServerCursor.cs, src/engine/Server/Connection/MSSQLCommand.cs, tests/DAE.Server.Tests/MSSQLSpatialColumnReadTest.cs (new), docs/migration-notes/devices-and-connections/column-types-a-device-adopts.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md, AGENTS.md
----
The first of two tickets that make SQL Server `geography` and `geometry` columns usable from Dataphor; `feat-sql-server-spatial-types` (now in `implement/`) is the second and depends on this one. This one touches only the SQL Server connection class in `src/engine/Server/Connection`: no device, no D4 type, no catalog.

## What was wrong

`Microsoft.Data.SqlClient` can turn a `geography` or `geometry` column into an object only through `Microsoft.SqlServer.Types`, which Dataphor does not ship. Without it `GetValue` throws `FileNotFoundException` (on a null value too) and `GetFieldType` returns null. `DotNetCursor` called both for every column, so any SQL Server result holding such a column failed on its first row, and `SQLQuery` given no result type failed earlier, with a `NullReferenceException` in `SQLDevice.FindScalarType`.

## What changed

- `DotNetCursor` gained `protected virtual Type GetColumnFieldType(int index)` (default `_cursor.GetFieldType(index)`), called from both branches of `InternalGetSchema`, and (in review) `protected byte[] ReadAllBytes(int index)`, the length-check-then-read that its `image` deferred stream already did. The PostgreSQL and ODBC connections still create a plain `DotNetCursor` and behave as before.
- New `MSSQLCursor : DotNetCursor`: a column whose `GetDataTypeName`, after its last `.`, is `geography` or `geometry` (case-insensitive) reads as `DBNull.Value` when null, otherwise as `ReadAllBytes`, and its schema type is `byte[]`. The decision is a `bool[]` worked out once per cursor from the first reader. `hierarchyid` is deliberately excluded, with a `NOTE:` at the rule.
- `MSSQLServerCursor` derives from `MSSQLCursor`, and `MSSQLCommand.InternalOpen`'s client-side branch creates `MSSQLCursor`, so both cursor locations read these columns the same way.
- Migration-note entry on `column-types-a-device-adopts.md`; AGENTS.md's SQL Server fixture list, Docker filter line and skip count name the new fixture.

## Tests

`tests/DAE.Server.Tests/MSSQLSpatialColumnReadTest.cs` (gated on `DATAPHOR_TEST_MSSQL`, 3 cases): both cursor locations read the two shapes as SQL Server's serialization and a null one as `DBNull`; the schema describes both columns as `byte[]`. The implementer ran all three against the unchanged code and saw them fail as predicted (`FileNotFoundException`; `Expected: System.Byte[] But was: null`).

## Review findings

**Read first:** the `ticket(implement): mssql-cursor-reads-shape-columns-as-bytes` diff, then `DotNetCursor`, `MSSQLServerCursor` (how it swaps `_cursor`/`_record` on every fetch, and the hidden `ROWSTAT` field), `MSSQLCommand.InternalOpen`/`DetectCursorLocation`, and every `new DotNetCursor` / `: DotNetCursor` in `src`, `libraries` and `tests`.

**Checked, no defect found:**
- *Correctness, both cursor locations.* `GetSchema` walks the schema table's rows with a column index that counts hidden rows too, and the flag array is sized by `FieldCount`, which includes the hidden `ROWSTAT`; the two agree. Server-side fetches replace the reader but keep the statement's fields, which the implementer measured by hand; flags from the first reader therefore hold. `InternalIsDeferred` answers false for these columns (`tempdb.sys.geography` is not `image`), so the value path, not the stream path, is the one used. `IsDBNull` on a shape column does not need the missing assembly (the test proves it). No `SequentialAccess` behaviour is used anywhere, so the two `GetBytes` calls are safe.
- *Regressions / interactions.* The only `DotNetCursor` creation left is `DotNetCommand.cs:197` (PostgreSQL, ODBC); the default hook returns exactly what was called before. The SQL Server catalog store goes through `MSSQLCursor` now; its contract fixture passes.
- *Scope of the type-name rule.* A user CLR type named `geometry` in a user database would also be read as bytes, which is better than the failure it gets otherwise; not worth a guard.
- *Error handling.* The two unguarded cases the handoff names (a null `GetDataTypeName`, a later reader with more fields than the first) cannot happen with SqlClient as measured; each would throw rather than misread. Left as they are.
- *Resource cleanup / performance.* No new disposable; one `GetDataTypeName` per column per cursor, once.
- *Source hygiene.* New files have a byte-order mark, tabs and CRLF in the working tree; git's `core.autocrlf=true` on this machine stores them LF in the index, which is how most of `tests/DAE.Server.Tests` is stored as well, so nothing was changed. Comments state reasons, not steps. Files are 77 and 109 lines.
- *Tests.* All three are reproductions of the defect, which the project's testing rule asks for; none restates the implementation or uses a mock. Nothing cut, nothing added (the review's one change is a refactor covered by the existing cases).
- *Docs.* AGENTS.md's three mentions are correct; `.github/` has no SQL Server filter that needed the fixture's name; no architecture page describes the cursor classes (the second ticket's plan adds one, `docs/architecture/devices/sql-server-shape-columns.md`, and already names `MSSQLCursor`). The migration-note entry is accurate. I checked `docs/modernization-plan/known-defects.md` too and added no row: this is capability the plan adds under WS7 rather than a regression from 3.1, and that page's own `NOTE:` leaves the line between it and the migration notes unruled.

**Found and fixed in this pass (minor):**
- *DRY.* `MSSQLCursor.InternalGetColumnValue` copied `DotNetCursor.InternalOpenDeferredStream`'s `image` read line for line (length, overflow check, allocate, read). Extracted as `DotNetCursor.ReadAllBytes(int)`, used by both.

**Major findings / tickets filed:** none, because nothing reached the filing bar.

**Tripwires added:** none. The `hierarchyid` exclusion already carries its `NOTE:` at the rule.

**Considered and not pursued:** the ODBC route (a SQL Server device configured with `ODBCConnection`) is unmeasured and unchanged, out of scope by the ticket's design; there is no D4-level ODBC pass to measure it with (root AGENTS.md). PostgreSQL fixtures were not run: the hook's default is the call it replaced, and `ReadAllBytes` is reached only for an `image` column, which no PostgreSQL type name matches.

**What was run** (LocalDB 13.1, `DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI'`, `DATAPHOR_TEST_ODBC` pointed at the same instance through ODBC Driver 17), after the review's fix:
- `dotnet build Dataphor.slnx`: 0 errors.
- One run, `--filter "FullyQualifiedName~MSSQLStoreContractTests|FullyQualifiedName~MSSQLTextParameterTest|FullyQualifiedName~MSSQLBinaryParameterTest|FullyQualifiedName~MSSQLSpatialColumnReadTest|FullyQualifiedName~MSSQLVersionMatrixTest|FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~ODBCParameterTest|Name~Transaction.Atomicity"`: 75 passed, 0 failed, 4 skipped (the three `Transaction.Atomicity` fragments and the device corpus case, which reports its roll-up as a warning and is Skipped on every run), 2 m 30 s. Why this set: every fixture that reaches `MSSQLCommand`'s cursors (the store, both parameter fixtures, the live device, the version matrix, the coverage scripts that run on a SQL Server device), plus the ODBC fixture, the one live pass over a `DotNetCommand` subclass that still uses the shared `DotNetCursor` code.
- `tools/path-hygiene-check/check_paths.py` (0 findings, now that the new files are tracked) and `tools/docs-migration-notes/check_notes.py` (396 entries on 43 pages, 0 errors).
