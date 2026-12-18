description: Dataphor's SQL Server connection fails outright when a query returns a column holding a map shape, because the database client it uses can only hand such a value over through a component Dataphor does not ship. This makes the connection read the value as the plain bytes the database stores, so the shape columns can be carried through Dataphor unchanged.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/Server/Connection/DotNetCursor.cs, src/engine/Server/Connection/MSSQLServerCursor.cs, src/engine/Server/Connection/MSSQLCommand.cs, src/engine/Server/Connection/MSSQLCursor.cs (new), tests/DAE.Server.Tests/MSSQLSpatialColumnReadTest.cs (new), tests/DAE.Server.Tests/MSSQLBinaryParameterTest.cs (model to copy), docs/migration-notes/devices-and-connections/column-types-a-device-adopts.md, tools/docs-migration-notes/pages.tsv, AGENTS.md
----
The first of two tickets that together make SQL Server `geography` and `geometry` columns usable from Dataphor; `feat-sql-server-spatial-types` is the second and depends on this one. This one is confined to the SQL Server connection class in `src/engine/Server/Connection`: it touches no device, no D4 type and no catalog.

## The problem, measured

SQL Server's `geography` and `geometry` types are implemented as .NET objects inside the server. `Microsoft.Data.SqlClient` can only turn such a column into an object through the `Microsoft.SqlServer.Types` assembly, which Dataphor does not ship and must not (the plan ticket for the pair records why: the newest package forbids production use, the older one carries distribution terms the owner would have to accept, and neither would help anyway, because the client asks for identity 10.0.0.0 and .NET has no binding redirects).

Measured 2026-12-18 on SQL Server 2016 LocalDB 13.1.4001.0 with `Microsoft.Data.SqlClient` 7.1.2 on .NET 10, against `select id, g, m from GeoProbe` where `g` is `geography` and `m` is `geometry`:

| Call on the reader | `geography` / `geometry` column |
|---|---|
| `GetDataTypeName(i)` | `tempdb.sys.geography`, `tempdb.sys.geometry` - three-part, database name first |
| `GetFieldType(i)` | returns **null** |
| `GetValue(i)` | throws `FileNotFoundException`: *Could not load file or assembly 'Microsoft.SqlServer.Types, Version=10.0.0.0'* - **also on a null value** |
| `IsDBNull(i)` | works: true for a null, false otherwise |
| `GetBytes(i, 0, null, 0, 0)` | the length: 22 for `POINT(-122.35 47.62)` SRID 4326, 48,032 for a 3,000-point line string |
| `GetBytes` into a buffer, `GetSqlBytes(i).Value` | the serialization, coordinate system id in the first four bytes |
| `GetSchemaTable()` | works; the row has `DataType` = null (DBNull), `ColumnSize` = 2147483647, `IsLong` = true, `UdtAssemblyQualifiedName` naming `Microsoft.SqlServer.Types` 11.0.0.0 |
| a column `cast(g as varbinary(max))` | `GetDataTypeName` = `varbinary`, `GetValue` = `byte[22]` - an ordinary binary column |

What Dataphor does with that today, in `DotNetCursor`:

- `InternalGetColumnValue` calls `_record.GetValue(index)` for every column, so the first row of any result holding such a column throws.
- `InternalGetSchema` calls `_cursor.GetFieldType(columnIndex)` for every column and builds `new SQLDomain(dataType, ...)` from it. The null goes into the domain and `SQLDevice.FindScalarType(Plan, SQLDomain)` then throws a `NullReferenceException` on `domain.Type.Equals(...)`. `GetSchema` is reached by `SQLQuery` (the pass-through query operator, `SQLDevice.cs` near line 5923) when it is given no result type, so `SQLQuery('select g from T')` fails that way today.

The reference serializations, for tests to hold (measured the same day):

- `geography::Point(47.62, -122.35, 4326)` = `E6100000010C8FC2F5285CCF47406666666666965EC0` (base64 `5hAAAAEMj8L1KFzPR0BmZmZmZpZewA==`)
- `geometry::Point(1, 2, 0)` = `00000000010C000000000000F03F0000000000000040` (base64 `AAAAAAEMAAAAAAAA8D8AAAAAAAAAQA==`)

## The design

**A SQL Server cursor class of its own for the client-side path, and the read rule there - not in `DotNetCursor`.** `DotNetCursor` is also the cursor of the PostgreSQL and ODBC connections (`DotNetCommand.cs` line 197 creates it), and Npgsql reports a PostGIS column's type name as plain `geometry`; a rule keyed on that name in the shared class would change what a PostgreSQL pass-through query does on a column `feat-postgis-spatial-columns` has not designed yet. So:

- **`DotNetCursor`** gains one protected virtual, `protected virtual Type GetColumnFieldType(int index)`, defaulting to `_cursor.GetFieldType(index)`, and `InternalGetSchema` calls it in both of the two places it now calls `_cursor.GetFieldType` (the schema-table branch uses `columnIndex`, the fallback branch `index`; both are ordinal positions in the reader, so the hook takes the ordinal). Nothing else in that file changes.
- **New `MSSQLCursor : DotNetCursor`** in `src/engine/Server/Connection/MSSQLCursor.cs` (same namespace, `Alphora.Dataphor.DAE.Connection`; give the new file the BOM, tabs and CRLF its neighbours `DotNetCursor.cs` and `MSSQLServerCursor.cs` both have). It overrides:
  - `InternalGetColumnValue(index)`: for a column read as bytes (below), `DBNull.Value` where `_record.IsDBNull(index)` - `GetValue` would have thrown even for a null, and `DBNull.Value` is what `GetValue` answers for a null of any other type, so callers see the same shape - and otherwise the bytes, read the way `DotNetCursor.InternalOpenDeferredStream` already reads an `image` column: `GetBytes(index, 0, null, 0, 0)` for the length, refuse a length over `Int32.MaxValue` with the same `ConnectionException.Codes.DeferredOverflow`, then one `GetBytes` into a `byte[]` of that length. Every other column goes to `base`.
  - `GetColumnFieldType(index)`: `typeof(byte[])` for a column read as bytes, `base` otherwise. `SQLDevice.FindScalarType(Plan, SQLDomain)` maps `byte[]` to `System.Binary`, so `SQLQuery` over such a column then returns a `System.Binary` column holding the serialization - see *Edge cases* for why that, and not a shape type, is the right answer on that path.
- **Which columns are read as bytes:** those whose `GetDataTypeName(index)`, taken after its last `.` and compared case-insensitively, is `geography` or `geometry`. The last segment because the name is three-part and its first part is the database's name. Exactly those two: `hierarchyid` is the third assembly-implemented built-in type and `GetValue` fails on it the same way, but it is deliberately not taken - it has an ordering and a comparison of its own, so carrying it as opaque bytes is the wrong design for it, and the plan ticket for the pair excludes it (put a one-line `NOTE:` at the rule saying so, and that a pass-through query over a `hierarchyid` column therefore still fails until someone designs that type; the remedy a deployment has is `cast(col as varbinary(max))` or `col.ToString()` in its query text).
- **Decide once per cursor, not per value.** `InternalGetColumnValue` is on the read path of every column of every row the SQL Server device reads, and `GetDataTypeName` builds a string. Compute a `bool[]` (one flag per field, sized by `FieldCount` of the reader in hand) the first time either override needs it and answer from the array afterwards. `MSSQLServerCursor` replaces `_cursor`/`_record` with a fresh reader for each fetch of a server-side cursor; the columns of every fetch are the same statement's, so the array computed from the first reader stays right - say so in a comment, because a reader of the code will otherwise wonder.
- **`MSSQLServerCursor` derives from `MSSQLCursor`** instead of `DotNetCursor` (its constructor already takes an `MSSQLCommand`; `MSSQLCursor`'s constructor should take one too), and **`MSSQLCommand` line 481** (`return new DotNetCursor(this, cursor);`, the client-side branch of opening a cursor) returns `new MSSQLCursor(this, cursor)`. Both cursor locations then read these columns the same way, which matters because `MSSQLCommand.DetectCursorLocation` picks the location from the statement's text.

**No change to parameter binding.** The write half was measured for the second ticket and needs nothing here: a byte array bound the way `MSSQLCommand` already binds a `SQLByteArrayType` of declared length 0 - `SqlDbType.Binary` grown to the value's length on the client-side path, `binary(n)` of exactly the value's length or `varbinary(max)` past 8,000 bytes on the server-side path - inserts into a `geography` column and reads back with the same text, coordinate system id and length (22 and 48,032 bytes both measured, and null). `feat-sql-server-spatial-types` records that measurement where the type that relies on it lives.

## Edge cases & interactions

- **A null shape value**, both cursor locations: `DBNull.Value`, never an exception. Verified by the test.
- **`IsNull` before the value**: `DotNetCursor.InternalIsNull` uses `IsDBNull`, which works on these columns as it is; nothing to change. By inspection.
- **Deferred reads**: `InternalIsDeferred` answers true only for `image`, so these columns are read whole, as a `byte[]`, never as a stream. Leave it so: the device decides deferral from its catalog, and the second ticket reconciles these columns as not deferred. By inspection.
- **A value past 2 GB**: refused with `DeferredOverflow`, the same as an `image` column; SQL Server's own limit for these types is 2 GB, so this is the boundary only in name. By inspection.
- **Hidden columns of a server-side cursor** (`rowstat`): `InternalGetColumnCount` uses `VisibleFieldCount`, and the flag array is sized by `FieldCount`, which includes them; index by ordinal and both agree. By inspection.
- **A column cast to `varbinary` in the query text**: reported as `varbinary`, so not flagged and read through `GetValue` as it is today. By inspection.
- **The PostgreSQL and ODBC connections**: untouched, because they never construct `MSSQLCursor`. The only shared edit is the virtual in `DotNetCursor`, whose default is the call it replaces. By inspection; the reviewer should confirm `DotNetCommand.cs` and the PostgreSQL connection still create `DotNetCursor`.
- **A SQL Server device configured with the ODBC connection class** (`ODBCConnection.ODBCConnection`): goes through `DotNetCursor`, not this class, so a shape column through ODBC behaves as it does today. Unmeasured and out of scope - the ODBC driver reports these columns differently - and the root `AGENTS.md` records that there is no D4-level ODBC pass to measure it with. Say so in the handoff, not in code.
- **`SQLQuery` with an explicit result type**: does not call `GetSchema`; it reads values, and the value is now bytes. Covered by the second ticket's live test through the device.

## Tests

A new fixture, `tests/DAE.Server.Tests/MSSQLSpatialColumnReadTest.cs`, modelled on `MSSQLBinaryParameterTest` (same gating on `TestEnvironment.MSSQLConfigured` / `DATAPHOR_TEST_MSSQL`, same use of `MSSQLConnection` directly with the variable's connection string, no database of its own). It needs no table: a select of expressions is enough, e.g. `select geography::Point(47.62, -122.35, 4326) as G, geometry::Point(1, 2, 0) as M, cast(null as geography) as N`. This is the reproduction - each case fails before the change with the `FileNotFoundException` or the `NullReferenceException` above.

- `AShapeColumnReadsAsItsSerialization`, one `TestCase` per `SQLCursorLocation` (`Client`, `Server`), the way `MSSQLBinaryParameterTest` names its pairs: `G` and `M` equal the two reference byte strings above, and `N` reads as null.
- `AShapeColumnIsDescribedAsBytes`: the cursor's `Schema` reports `typeof(byte[])` as the domain type of `G` and `M`. One location is enough - `GetSchema` is the same method for both, and the server-side cursor inherits it.

Run that fixture and `MSSQLBinaryParameterTest|MSSQLTextParameterTest` (the neighbours on the same connection class) with `DATAPHOR_TEST_MSSQL` set to LocalDB (`sqllocaldb start MSSQLLocalDB` first); `LiveDeviceTest` is worth one run too, since every SQL Server device read now goes through `MSSQLCursor`. Name the filters in the handoff.

## Documentation

- **`AGENTS.md`**, the `DATAPHOR_TEST_MSSQL` list: add `MSSQLSpatialColumnReadTest` as its own bullet (what it pins, case count, "No database of its own"), and add `FullyQualifiedName~MSSQLSpatialColumnReadTest` to the Docker filter line beneath that list.
- **Migration note**, on `docs/migration-notes/devices-and-connections/column-types-a-device-adopts.md`, with its `tools/docs-migration-notes/pages.tsv` row: `SQLQuery` (the pass-through query operator) over a SQL Server `geography` or `geometry` column now returns a `System.Binary` column holding SQL Server's own serialization of the value, where it failed before. `Look for`: `SQLQuery`, `geography`, `geometry`. Run `python tools/docs-migration-notes/check_notes.py`. The second ticket adds the reconciliation entry beside it.
- No architecture page here; the second ticket writes the one page for the pair.

## TODO

- Add `GetColumnFieldType` to `DotNetCursor` and call it from both branches of `InternalGetSchema`.
- Write `MSSQLCursor` (value and field-type overrides, per-cursor flag array, `hierarchyid` `NOTE:`), rebase `MSSQLServerCursor` onto it, and construct it in `MSSQLCommand`'s client-side branch.
- Write `MSSQLSpatialColumnReadTest`; confirm it fails on the unchanged code, then passes.
- `dotnet build Dataphor.slnx`; run the filters above with LocalDB.
- AGENTS.md list and filter line; migration-note entry and `pages.tsv`; `check_notes.py`.
