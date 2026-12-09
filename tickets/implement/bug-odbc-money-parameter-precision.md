description: When a Dataphor device talks to a database over ODBC, any money amount of a million or more is rejected outright, and a fixed-length binary value cannot be sent at all. Correct both descriptions and pin them with a test that runs against a real ODBC data source.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/ODBCConnection/Source/ODBCConnection.cs, tests/DAE.Server.Tests/TestEnvironment.cs, tests/DAE.Server.Tests/DAE.Server.Tests.csproj, libraries/PGSQLConnection/Source/PostgreSQLCommand.cs, .github/workflows/build.yml, AGENTS.md, docs/migration-notes/devices-and-connections.md
repro: verified
----
## What is wrong

`ODBCCommand.PrepareParameters` in `libraries/ODBCConnection/Source/ODBCConnection.cs` is the one method that tells an ODBC driver what each parameter of a statement is. Two of its arms are wrong, and both were measured against a live ODBC data source on 2026-12-08 (the recipe is below). They are one ticket because they are one method and one visit.

**Arm 1 - a money parameter is described with its precision and scale the wrong way round.** Lines 110-115 say `Scale = 28; Precision = 8`: a number of 8 digits in total, of which 28 are after the decimal point. No such number exists. The two values are transposed; the Oracle connection parked under `legacy/libraries/MSOracleConnection` has the same pair the other way round (`Precision = 28; Scale = 8`), which is what these were plainly meant to be.

Both values do reach the driver - they are not ignored, as was suspected when this was filed. What the SQL Server ODBC driver makes of them is that **precision is a hard limit on the number of digits in the value** and the impossible scale is simply clamped. So every money amount that needs more than 8 digits is refused before it reaches the database, with ODBC SQLSTATE 22003, *Numeric value out of range*. `999999.99` is sent; `1000000.00` is not. A million is not an exotic amount, and neither is a sum with eight digits before the point, so for a deployment that uses an ODBC connection this is not an edge case - it is most of the range of D4's `Money`.

**Arm 2 - there is no arm at all for a fixed-length binary parameter.** The method has no `SQLByteArrayType` branch, so such a parameter falls through to the `UnknownSQLDataType` throw at the end of the method and the statement never runs. Every other connection class in the tree has this branch: `OleDbType.Binary` plus `Size` in `libraries/Connection/Source/OLEDBConnection.cs`, `SqlDbType.Binary` plus `Size` in `src/engine/Server/Connection/MSSQLCommand.cs`, `DbType.Binary` plus `Size` in `src/engine/Store.SQLite/SQLiteCommand.cs`, and `NpgsqlDbType.Bytea` in `libraries/PGSQLConnection/Source/PostgreSQLCommand.cs`, which `device-pgsql-port` added after the same gap failed a live PostgreSQL run. This is the parameter type a column of the shared D4 type `SQLDevice.MSSQLBinary` binds (`MSSQLMSSQLBinary.GetSQLType` in `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs`, which declares the column `binary(30)` by default), so over ODBC such a column can be created and never written to - the same shape of defect that `bug-mssql-binary-column-cannot-take-a-value` is fixing one layer up for the native SQL Server path.

Neither defect is something the port introduced: both are original 3.1 code in a file that nothing compiled until `device-connection-cleanup` converted its Visual Studio 2003-format project, which is when the money one was noticed.

## The reproduction, measured

The ticket was filed saying this could not be confirmed without a machine carrying an ODBC driver and a data source. This machine has both, and so does CI:

- **The driver.** `ODBC Driver 17 for SQL Server` (also 13, `SQL Server Native Client 11.0` and the in-box `SQL Server`) is registered 64-bit. The Access, Excel, text and dBASE drivers on the machine are 32-bit only, so they are no use to a 64-bit test host.
- **The data source.** SQL Server 2016 LocalDB, instance `MSSQLLocalDB` (13.1.4001.0), started with `sqllocaldb start MSSQLLocalDB` - no elevation, no service. The machine's full SQL Server service is stopped and cannot be started without administrator rights; LocalDB needs neither. CI already starts this same instance for `DATAPHOR_TEST_MSSQL`.
- **The connection string that works**, driver named rather than a DSN: `Driver={ODBC Driver 17 for SQL Server};Server=(localdb)\MSSQLLocalDB;Trusted_Connection=Yes;`. `Database=` and extra keywords such as `APPNAME=` are accepted alongside it.

The measurement drove the real class - `Alphora.Dataphor.DAE.Connection.ODBC.dll` out of `artifacts/layout/debug`, on .NET 10 - from a throwaway console program in the scratchpad that also compiled an out-of-tree copy of `ODBCConnection.cs` with the arms patched, so that shipped and fixed could be run side by side in one process. **The repository working tree was not modified and the console program is not checked in**; the fixture below is what replaces it. Each case is a `SQLParameter` of the type named, evaluated through `SQLCommand.Evaluate`.

A money parameter, `select cast(@p as money)`:

| D4 `Money` value | as shipped (`Precision = 8`, `Scale = 28`) | transposed (`Precision = 28`, `Scale = 8`) |
| --- | --- | --- |
| `1.00` | `1.0000` | `1.0000` |
| `999999.99` | `999999.9900` | `999999.9900` |
| `1000000.00` | **22003 Numeric value out of range** | `1000000.0000` |
| `1234567.89` | **22003 Numeric value out of range** | `1234567.8900` |
| `123456789.00` | **22003 Numeric value out of range** | `123456789.0000` |
| `-1000000.00` | **22003 Numeric value out of range** | `-1000000.0000` |
| `1234.5678` | `1234.5678` | `1234.5678` |
| `0.12345678` | `0.1235` | `0.1235` |
| `922337203685477.5807` | **22003 Numeric value out of range** | `922337203685477.5807` |

Two readings worth keeping: the last row is the largest value SQL Server's `money` holds, and the transposed description carries it exactly; and `0.12345678` loses its last four digits either way, because the `money` column has four decimal places - that is the column's limit, not the parameter's, and it is the same on the native SQL Server path.

The pair really is what the driver acts on, which is why the symptom is a refusal rather than silence: described as `Precision = 1, Scale = 0` the same value fails with SQLSTATE HY104, *Invalid precision or scale value*, and as `Precision = 5, Scale = 2` with 22003.

With both arms patched, the byte-array case goes from the throw to a round trip:

| case | as shipped | both arms fixed |
| --- | --- | --- |
| `SQLByteArrayType(3)` into `binary(3)` | `ConnectionException`: *Unknown SQL data type class* | `01-02-03` |
| `SQLByteArrayType(30)` into `varbinary(30)` | `ConnectionException`: *Unknown SQL data type class* | `09-08-07` then 27 zero bytes |

The padding in the last row is what `OdbcType.Binary` with `Size` does - a fixed-length binary parameter - and it is what the siblings do too; the column a D4 `SQLDevice.MSSQLBinary` gets is `binary(30)`, which pads to the same width however the value arrives, so this matches the column rather than changing what is stored. `OdbcType.VarBinary` was measured as well and also works; mirroring the siblings is the recommendation, with a comment saying the padding was measured and why it is harmless.

After the fix the only money value that still fails is one genuinely outside SQL Server's `money` range (`1234567890123456789.1234`), and it fails with the server's own *Arithmetic overflow error converting numeric to data type money* - the right error from the right place.

**Every other arm of the method was swept at the same time** and all of them work against this driver: `SQLStringType`, `SQLBooleanType`, all four widths of `SQLIntegerType`, `SQLNumericType` (which gets the same two properties in the correct order), both widths of `SQLFloatType`, `SQLBinaryType`, `SQLTextType`, `SQLDateTimeType`, `SQLDateType` and `SQLGuidType`. One arm fails and is **deliberately not fixed here** - see below.

## What stays out, and where it went instead

- **The string arm.** `SQLStringType` is described as `OdbcType.VarChar`, which loses every character the database's code page cannot hold - the defect `device-mssql-string-parameters` fixed for the native SQL Server path. That ticket's own text says to mention the ODBC case and file nothing for it, because it is a different driver and a different device, and it is a known class with an owner. Leave this arm alone; do not quietly fix it in passing, and do not add a case for it.
- **The time arm.** `SQLTimeType` is described as `OdbcType.Time`, and the provider then insists on a `TimeSpan` while every shipped device hands over a `DateTime`, so the parameter fails inside the provider with *Invalid cast from 'System.DateTime' to 'System.TimeSpan'* before the statement is sent. Measured, and measured further: a `TimeSpan` through `OdbcType.Time` does work against the `datetime` column the SQL Server device creates for a D4 `Time`, and switching the arm to `OdbcType.DateTime` does **not** work, because the engine's time-only values carry the year 1 and the driver then sends a `datetime2` that SQL Server cannot convert to `datetime`. So the fix is a real choice about which side of the device/connection contract converts - the same question `device-pgsql-port` answered for PostgreSQL by changing the *device's* scalar type - and that is a different site and a different decision from this one. Filed as `bug-odbc-time-parameter-is-rejected` in `backlog/`, with this measurement in it.
- **The error message that cannot name its type.** The `ConnectionException` that arm 2 raises prints the literal text `{0}` where the type name should be. That is not this file's fault: `ConnectionException` has both a `(Codes, params object[])` constructor and a `(Codes, string statement)` one, and a call passing a single string binds to the second, so the message parameter is dropped. Seven call sites in six files are affected today, and the same field makes every connection error claim that a SQL command was executing. Filed as `bug-connection-errors-misreport-what-failed` in `backlog/`. **Do not fix it here**, and do not write the new fixture's assertions against that message text.

## The test

Project rules say a bug fix owes its reproduction at the lowest layer that shows the behaviour. That layer is the connection class itself, driven against a real ODBC data source, and the template to follow is already in the suite: `tests/DAE.Server.Tests/MSSQLTextParameterTest.cs`, which drives `MSSQLConnection` directly, is gated on `DATAPHOR_TEST_MSSQL`, and calls `Assert.Ignore` from `[OneTimeSetUp]` with a sentence naming what would have run. Mirror it as `ODBCParameterTest`, gated on a new variable.

Two things decided by measurement, so that the implement stage does not have to rediscover them:

- **A D4-level test through an ODBC-connected device is not available.** The MSSQL device can name `ODBCConnection.ODBCConnection` as its connection class (its own comment lists it), but the builder it pairs with, `MSSQLODBCConnectionStringBuilder`, maps the device's `ServerName` onto the ODBC keyword `DSN` - a data source registered on the machine. A connection string carrying both `DSN=` and `Driver=` fails with IM002, *Data source name not found and no default driver specified*: the driver manager takes the DSN and ignores the driver. So the D4 route needs a DSN registered in the registry, which no CI runner has and which a test should not be writing. Hence the direct route, and hence no new D4 script.
- **The test project can reach a `libraries/` assembly, and there is precedent.** `tests/DAE.Server.Tests` compiles against `Alphora.Dataphor.DAE.Connection.PGSQL` today, because `src/engine/Store.PGSQL/DAE.PGSQL.csproj` references that library project and the test project references the store; the remarks on `TestEnvironment.PGSQLSetting` record exactly that, and record that it puts the driver assembly in the test assembly's own folder. There is no ODBC store, so this needs a direct `ProjectReference` to `libraries/ODBCConnection/Source/DAE.Connection.ODBC.csproj` - the first `libraries/` reference that project declares itself - which brings `System.Data.Odbc.dll` into the test output folder. Say why in a comment beside it, and say what still proves the *layout* half: `LibraryLoadingTest.ODBCConnectionLibraryRegistersWithoutADriverManager` and the `.d4l` file check in `tools/layout/Layout.csproj`, neither of which this reference weakens.

The gating variable is **not** shaped like the other two. `DATAPHOR_TEST_MSSQL` and `DATAPHOR_TEST_PGSQL` name a server; an ODBC connection string must name a driver as well, and the data source behind it need not be SQL Server at all. So `DATAPHOR_TEST_ODBC` holds a complete ODBC connection string, opened exactly as it is set, and the fixture's "not configured" sentence should give the working example from this ticket. Add the member beside the other two in `TestEnvironment` so that nothing else reads the variable.

Two cases, one per behaviour: a money parameter round-trips the values in the table above (the pre-fix failures are the reproduction; a handful of values parameterized on one test, not one test each), and a `SQLByteArrayType` parameter round-trips. Assert on the value that comes back, not on error text. `ODBCCommand` has only this one parameter description - there is no second server-side descriptor as `MSSQLCommand` has - so there is nothing to parameterize on cursor location.

A fixture named `ODBCParameterTest` falls in the `[^A-N]` part of the agent test-suite partition described in `AGENTS.md`, which needs no change to the part commands or to the part counts in `docs/coverage-report.md`.

## TODO

- Transpose the two lines in the `SQLMoneyType` arm of `ODBCCommand.PrepareParameters` to `Precision = 28; Scale = 8`, with a short comment recording that both values reach the driver, that precision bounds the digits of the value, and that `922337203685477.5807` was measured through it.
- Add the `SQLByteArrayType` arm beside the `SQLBinaryType` one - `OdbcType.Binary` with `Size` from the type's `Length`, mirroring `OLEDBConnection` and `MSSQLCommand` - with a comment recording the measured padding and that the column is `binary(n)` anyway.
- Correct the sentence in the `SQLByteArrayType` arm of `libraries/PGSQLConnection/Source/PostgreSQLCommand.cs` that says every other connection class in the tree has had this branch since 3.1: the ODBC class never had it either, and now has it from this ticket. One sentence, no other change to that file.
- Add `ODBCVariable`, `ODBCConnectionString`, `ODBCConfigured` and `ODBCNotConfigured` to `tests/DAE.Server.Tests/TestEnvironment.cs`, beside the MSSQL and PostgreSQL members, documenting that this one holds a whole ODBC connection string rather than a server.
- Add `tests/DAE.Server.Tests/ODBCParameterTest.cs` with the two cases, modelled on `MSSQLTextParameterTest`, and the `ProjectReference` plus comment in `tests/DAE.Server.Tests/DAE.Server.Tests.csproj`.
- Set `DATAPHOR_TEST_ODBC` in the `Test` step of `.github/workflows/build.yml`, beside the other two, where the existing `Start SQL Server LocalDB` step succeeded. **The driver version on the runner image has not been verified from here** - only that this machine has 17 - so either probe for the highest installed `ODBC Driver NN for SQL Server` and leave the variable empty when none is found, keeping the Inconclusive-rather-than-red behaviour the two neighbouring steps have, or leave CI unset and say so in the workflow comment. Do not hard-code a version without checking a run.
- Update `AGENTS.md`: the sentence that says three variables gate tests rather than diagnose them, and the list of what is Skipped when no database server is configured, both of which now have a fourth back end and two more cases.
- Add the entry to `docs/migration-notes/devices-and-connections.md` beside the existing `ODBCConnection.ODBCConnection` row - a money amount of a million or more, and a fixed-length binary value, now reach a database over an ODBC connection where they previously failed - with `ODBCConnection.ODBCConnection` in its `Look for` cell, and run `python tools/docs-migration-notes/check_notes.py`.
- Preserve each file's tabs, line endings and byte-order-mark state, measured here on 2026-12-08 so that nothing has to be guessed: `ODBCConnection.cs` is CRLF, tab-indented, **no** byte-order mark; `PostgreSQLCommand.cs` is CRLF with spaces and no mark; `DAE.Server.Tests.csproj` (spaces), `TestEnvironment.cs` (tabs) and `MSSQLTextParameterTest.cs` (tabs) are all CRLF **with** a mark, so the new fixture beside them gets one too; `AGENTS.md` and the migration-note page are CRLF; `.github/workflows/build.yml` is the one file in the set with plain LF endings.
- `dotnet build Dataphor.slnx`, then the targeted tests only: `sqllocaldb start MSSQLLocalDB`, then `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ODBCParameterTest|FullyQualifiedName~LibraryLoadingTest"` with `DATAPHOR_TEST_ODBC` set to the string in this ticket. `LibraryLoadingTest` because its ODBC case is the one that proves the library still registers with no driver manager, which the new project reference must not change. Name the filters you ran in the handoff.
