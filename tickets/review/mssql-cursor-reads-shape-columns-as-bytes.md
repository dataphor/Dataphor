description: Dataphor's SQL Server connection failed outright when a query returned a column holding a map shape, because the database client can only hand such a value over through a component Dataphor does not ship. The connection now reads the value as the plain bytes the database stores; this is the review of that change.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/Server/Connection/MSSQLCursor.cs (new), src/engine/Server/Connection/DotNetCursor.cs, src/engine/Server/Connection/MSSQLServerCursor.cs, src/engine/Server/Connection/MSSQLCommand.cs, tests/DAE.Server.Tests/MSSQLSpatialColumnReadTest.cs (new), docs/migration-notes/devices-and-connections/column-types-a-device-adopts.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md, AGENTS.md
----
The first of two tickets that make SQL Server `geography` and `geometry` columns usable from Dataphor; `feat-sql-server-spatial-types` (in `plan/`) is the second and depends on this one. This one touches only the SQL Server connection class in `src/engine/Server/Connection`: no device, no D4 type, no catalog.

## What was wrong

`Microsoft.Data.SqlClient` can turn a `geography` or `geometry` column into an object only through `Microsoft.SqlServer.Types`, which Dataphor does not ship. Without it `GetValue` throws `FileNotFoundException` (also on a null) and `GetFieldType` returns null. `DotNetCursor` called both for every column, so any SQL Server result holding such a column failed on its first row, and `SQLQuery` given no result type failed earlier, with a `NullReferenceException` in `SQLDevice.FindScalarType(Plan, SQLDomain)`.

## What changed

- **`DotNetCursor`** gained `protected virtual Type GetColumnFieldType(int index)` (default `_cursor.GetFieldType(index)`); `InternalGetSchema` calls it in both branches. Nothing else in that class changed, so the PostgreSQL and ODBC connections behave exactly as before: `DotNetCommand.cs:197` still creates `DotNetCursor`, and `PostgreSQLCommand` and `ODBCCommand` both derive from `DotNetCommand` without overriding the open.
- **New `MSSQLCursor : DotNetCursor`** (`src/engine/Server/Connection/MSSQLCursor.cs`, BOM + tabs + CRLF like its neighbours). A column whose `GetDataTypeName`, after its last `.`, is `geography` or `geometry` (case-insensitive) is read as bytes: `DBNull.Value` where `IsDBNull`, otherwise `GetBytes` for the length, `DeferredOverflow` past `Int32.MaxValue`, then one `GetBytes` into a `byte[]` - the same read `InternalOpenDeferredStream` does for `image`. `GetColumnFieldType` answers `typeof(byte[])` for those columns. The decision is a `bool[]` computed once per cursor from the first reader, sized by `FieldCount`. `hierarchyid` is deliberately excluded, with a `NOTE:` at the rule.
- **`MSSQLServerCursor`** now derives from `MSSQLCursor`, and **`MSSQLCommand.InternalOpen`**'s client-side branch creates `MSSQLCursor` instead of `DotNetCursor`. Both cursor locations therefore read these columns the same way.
- No change to parameter binding (the ticket's measurement says the write half needs none).

## Tests added

`tests/DAE.Server.Tests/MSSQLSpatialColumnReadTest.cs`, gated on `DATAPHOR_TEST_MSSQL` like `MSSQLBinaryParameterTest`, no database of its own, selecting `geography::Point(47.62, -122.35, 4326)`, `geometry::Point(1, 2, 0)` and `cast(null as geography)` from the same dummy derived table the binary fixture uses (a server-side cursor wants something to range over):

- `AShapeColumnReadsAsItsSerialization_ClientSideCursor` / `_ServerSideCursor` - the two values equal the reference serializations (`E6100000010C8FC2F5285CCF47406666666666965EC0`, `00000000010C000000000000F03F0000000000000040`), and the null one reports `IsNull` and reads as `DBNull.Value`.
- `AShapeColumnIsDescribedAsBytes` - the cursor's schema gives `typeof(byte[])` for both columns (client side; the server cursor inherits `GetSchema`).

All three were run against the unchanged code first and failed as the ticket predicted: the two value cases with `FileNotFoundException` for `Microsoft.SqlServer.Types, Version=10.0.0.0`, the schema case with `Expected: System.Byte[] But was: null`.

## What was run (LocalDB 13.1.4001.0, `DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI'`)

- `dotnet build Dataphor.slnx` - 0 errors.
- `--filter "FullyQualifiedName~MSSQLSpatialColumnReadTest|FullyQualifiedName~MSSQLBinaryParameterTest|FullyQualifiedName~MSSQLTextParameterTest"` - 18 passed.
- `--filter "FullyQualifiedName~LiveDeviceTest"` - 13 cases, 12 passed and the corpus case Skipped as always; its roll-up is unchanged from the recorded figure: 962 applicable, 899 succeeded, 63 failed.
- `--filter "FullyQualifiedName~MSSQLStoreContractTests|FullyQualifiedName~MSSQLVersionMatrixTest"` - 24 passed. The SQL Server catalog store shares this connection class, so its reads now go through `MSSQLCursor` too.
- `python tools/docs-migration-notes/check_notes.py` (0 errors), `tools/docs-size-check/check_size.py` (0 over), `tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt --index-coverage` (0 errors), `tools/path-hygiene-check/check_paths.py` (0 findings; note it scans tracked files only, and the two new files were untracked at the time).

## Measured by hand, not kept as tests

- **Multiple fetches of a server-side cursor** (temporary fixture, deleted): `FetchCount = 1`, three rows, server side. The `sp_cursoropen` reader and every `sp_cursorfetch` reader had the same four fields (`id`, `G`, `h`, then a hidden `ROWSTAT`), a different reader object per fetch, and `G` read correctly on every row; `Schema` taken on the second fetch's reader (flags computed on the first) gave `G` as `byte[]`. The `hierarchyid` column `h` threw `FileNotFoundException` on every row, null included, as designed. This is what the comment on `_readAsBytes` rests on.
- **`SQLQuery` through a real device** (`dataphor d4 run --in-process` over a copied `Libraries`, a `MSSQLDevice.MSSQLDevice` named `ProbeDevice` on LocalDB `tempdb` with reconciliation mode `none` and `ShouldEnsureDatabase`/`ShouldEnsureOperators` off): `SQLQuery(Name('ProbeDevice'), '<shapes, a null, and the two varbinary casts>')` given no result type compiled with `G` and `M` assignable to `Binary`, and `G = GB`, `M = MB` (the `cast(... as varbinary(max))` of each) both true, `N` nil. This path opens the schema with `SQLCommandBehavior.SchemaOnly`, which the fixture does not exercise. Before the change this is where the `NullReferenceException` was; that before-state was the ticket author's measurement, not re-run here.

## Known gaps and judgement calls for the reviewer

- **ODBC route unmeasured.** A SQL Server device configured with `ODBCConnection.ODBCConnection` goes through `DotNetCursor` and behaves as before; the ODBC driver reports these columns differently and there is no D4-level ODBC pass to measure it with (root `AGENTS.md`). Out of scope by the ticket's design.
- **No guard on the flag array's bounds.** `IsReadAsBytes(index)` indexes the array built from the first reader. The fetch measurement above shows every reader of one statement has the same fields, so no guard was added; a reader with more fields than the first would throw `IndexOutOfRangeException` rather than misread.
- **`GetDataTypeName` returning null is not guarded.** SqlClient always returns a name; a null would throw in `Substring`.
- **Value past 2 GB, `IsDeferred`** - by inspection only, as the ticket says: these columns are never deferred and the overflow check mirrors `image`'s.
- **Migration-note placement.** The entry is on `column-types-a-device-adopts.md`, as the ticket specifies; that page's opening line describes what a device *adopts*, which a `SQLQuery` result is adjacent to rather than an instance of. The page and both index lines were left as they are; the second ticket adds its reconciliation entry beside this one. The entry's `Look for` names `SQLQuery`, `geography`, `geometry`, and `DotNetCursor` (a custom C# extension only), because an extension comparing a SQL Server cursor's exact type with `DotNetCursor` now sees `MSSQLCursor`.
- **Two documentation counts touched outside the ticket's list:** `tools/docs-migration-notes/README.md` said 391 entries over 42 pages; the checker now reports 396 over 43 (395 and 43 before this entry, so most of that drift predates this ticket). And AGENTS.md's sentence listing the server-gated skips gained this fixture's 3 cases, beside the bullet and the Docker filter line the ticket asked for.

## Review should widen to

The other SQL Server-gated fixtures (`MSSQLStoreContractTests`, `MSSQLVersionMatrixTest`, `LiveDeviceTest` were already run here), the three `Transaction.Atomicity.Test*MSSQL*` coverage scripts (`Name~Transaction.Atomicity`, needs `DATAPHOR_TEST_MSSQL`) since every SQL Server device read now goes through `MSSQLCursor`, and the PostgreSQL device fixtures only if the reviewer wants proof that `DotNetCursor`'s default hook is inert (`DATAPHOR_TEST_PGSQL`; see the local-PostgreSQL note in the agents' memory if Docker is unavailable).
