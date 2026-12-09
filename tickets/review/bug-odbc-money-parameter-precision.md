description: A money amount of a million or more, and a value for a fixed-length binary column, now reach a database over an ODBC connection; both used to be refused before the statement left the client. A new test runs the cases against a real ODBC data source.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/ODBCConnection/Source/ODBCConnection.cs, libraries/PGSQLConnection/Source/PostgreSQLCommand.cs, tests/DAE.Server.Tests/ODBCParameterTest.cs, tests/DAE.Server.Tests/TestEnvironment.cs, tests/DAE.Server.Tests/DAE.Server.Tests.csproj, tests/DAE.Server.Tests/LibraryLoadingTest.cs, .github/workflows/build.yml, AGENTS.md, docs/migration-notes/devices-and-connections.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
## What landed

Two arms of `ODBCCommand.PrepareParameters` in `libraries/ODBCConnection/Source/ODBCConnection.cs` - the one method that tells an ODBC driver what each parameter of a statement is.

**The money arm's precision and scale are the right way round.** It said `Scale = 28; Precision = 8` - a number of eight digits in total, of which twenty-eight are after the decimal point. It now says `Precision = 28; Scale = 8`. Both values do reach the driver: the SQL Server ODBC driver takes precision as a hard limit on the digits of the value and clamps the impossible scale, so every amount needing more than eight digits was refused before the statement left the client with ODBC SQLSTATE 22003, *numeric value out of range*. `999999.99` went through and `1000000.00` did not. After the change the largest value SQL Server's `money` type holds, `922337203685477.5807`, round-trips exactly. The comment at the site records which of the two values the driver acts on and what was measured through it.

**There is an arm for a fixed-length binary parameter.** There was none, so such a parameter fell through to the method's `UnknownSQLDataType` throw and the statement never ran. It is now `OdbcType.Binary` with `Size` from the type's declared length, as `libraries/Connection/Source/OLEDBConnection.cs` and `src/engine/Server/Connection/MSSQLCommand.cs` describe theirs. This is the parameter a column of the shared D4 type `SQLDevice.MSSQLBinary` binds, so over an ODBC connection such a column could be created and then never written to. The comment records the measured consequence: a value shorter than `Size` arrives zero-padded out to `Size`, which is harmless because the column the device declares for the type is `binary(n)` and pads to the same width however the value reaches it.

**One sentence of the PostgreSQL connection class is corrected.** The `SQLByteArrayType` comment in `libraries/PGSQLConnection/Source/PostgreSQLCommand.cs` said every other connection class in the tree had had that branch since 3.1. The ODBC one never had it either; the sentence now names the three that did (SQL Server, OLE DB, SQLite - checked against the pre-4.0 history of each file) and says where the ODBC one came from. No other change to that file.

**The gating variable and the fixture.** `DATAPHOR_TEST_ODBC` is new, in `TestEnvironment` beside the two existing database variables (`ODBCVariable`, `ODBCConnectionString`, `ODBCConfigured`, `ODBCNotConfigured`). It is shaped differently from them on purpose and the remarks say why: `DATAPHOR_TEST_MSSQL` and `DATAPHOR_TEST_PGSQL` name a *server* and the harness builds each pass's connection string around it, while an ODBC connection string has to name a driver (or a registered data source) as well, and what is behind it need not be a SQL Server at all - so this one holds the whole string and is opened as it stands. `tests/DAE.Server.Tests/ODBCParameterTest.cs` drives the connection class directly, modelled on `MSSQLTextParameterTest`, and `tests/DAE.Server.Tests/DAE.Server.Tests.csproj` gains the project reference that makes that possible.

**CI, and the two documents.** `.github/workflows/build.yml` has a new `Find an ODBC driver for SQL Server` step that reads the ODBC driver registry, prints what it finds and emits the highest-numbered `ODBC Driver NN for SQL Server`; the `Test` step then sets `DATAPHOR_TEST_ODBC` to that driver against the LocalDB instance the existing step already starts, and leaves it empty - so the cases skip with their reason - where the probe found nothing or LocalDB did not start. `AGENTS.md` has the fourth variable in its count and a block of its own for it, and the Skipped list names its 7 cases. `docs/migration-notes/devices-and-connections.md` has the entry, with `ODBCConnection.ODBCConnection` and `SQLDevice.MSSQLBinary` in its `Look for` cell and its `tools/docs-migration-notes/pages.tsv` line.

## Two edits beyond the ticket's list, both for accuracy

Adding the project reference puts `System.Data.Odbc.dll` in the test assembly's own folder, and - because the ODBC library project references `libraries/Connection` with no `PrivateAssets` - the `Connection` library and its OLE DB package too. So three arms of `LibraryLoadingTest` no longer show *where* a library's private package was loaded from, not just the PostgreSQL one its remarks already said that about. The remarks on that fixture and the comment beside the new reference now say so, and say what each arm is left proving (the library registers out of the layout, with no driver manager or database server in reach) and what still proves the layout half: the `.d4l` file check in `tools/layout/Layout.csproj` and the two `LibraryLoadingProbe` arms, whose packages are in no other folder the process can load from. Nothing was weakened in what any case *asserts*; all five arms pass.

`check_notes.py` requires a `pages.tsv` line per entry, so the migration-notes entry brought one with it. That is mechanical, not a judgement.

## How to validate

```
dotnet build Dataphor.slnx
sqllocaldb start MSSQLLocalDB
DATAPHOR_TEST_ODBC='Driver={ODBC Driver 17 for SQL Server};Server=(localdb)\MSSQLLocalDB;Trusted_Connection=Yes;' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ODBCParameterTest|FullyQualifiedName~LibraryLoadingTest"
python tools/docs-migration-notes/check_notes.py
python tools/docs-size-check/check_size.py
```

This machine has `ODBC Driver 17 for SQL Server` (also 13, `SQL Server Native Client 11.0` and the in-box `SQL Server`) registered 64-bit, and SQL Server 2016 LocalDB needs no elevation. A `DSN=` and a `Driver=` in one string do not mix: the driver manager takes the data source name and fails with `IM002` when no such data source is registered, which is why there is no D4-level pass and no new D4 script.

## What was run, and what it showed

- `dotnet build Dataphor.slnx` - 0 errors. `dotnet build tests/DAE.Server.Tests` on its own - 0 warnings, so the new reference brought no version-conflict or `NU1605` warning with it.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ODBCParameterTest|FullyQualifiedName~LibraryLoadingTest"` with the variable set - **12 passed, 0 failed** (7 ODBC cases, 5 library-loading arms). `LibraryLoadingTest` is in the set because its ODBC arm is what proves the library still registers with no driver manager, which the new project reference must not change.
- The same filter with the variable unset - 7 Skipped, exit code 0, each carrying the sentence `ODBCNotConfigured` builds. This is the CI-without-a-driver path.
- **The reproduction, measured as a reproduction.** The two arms were put back to their shipped state in a temporary build and the fixture run against it: 4 of the 7 cases failed - `AMillion`, `MinusAMillion` and `TheLargestMoneyValue` with SQLSTATE 22003, and the byte-array case with *Unknown SQL data type class* - and the three amounts inside eight digits passed. The working tree was restored from a scratchpad copy and re-verified byte for byte (tabs, CRLF, no byte-order mark) before the final build.
- `check_notes.py` - 0 errors over 287 entries. `check_size.py` - 48 files checked, 0 over the limit.

Targeted only, per the project's stage rule; no part command and no whole test project.

## The tests, and what each pins

| Case | What it pins |
| --- | --- |
| `ODBCParameterTest.AMoneyParameterReachesTheDataSourceIntact` (6 cases: `1.00`, `999999.99`, `1000000.00`, `-1000000.00`, `1234.5678`, `922337203685477.5807`) | A money parameter reaches the data source with the amount it was given. The three over eight digits are the reproduction; `999999.99` is the largest that used to work, `1234.5678` is the four decimal places `money` has, and the last is the largest value the type holds. |
| `ODBCParameterTest.AByteArrayParameterReachesTheDataSourceIntact` | A fixed-length binary parameter can be described at all, and carries its bytes. Before, the statement never ran. |

Values are passed as strings and parsed, because an attribute argument cannot be a `decimal`. Each case opens its own connection and selects its parameter straight back out, so what the assertion reads is what the data source received; the assertions are on the value, never on error text.

## Known gaps - deliberate, and where each one lives

- **The string arm is untouched.** `SQLStringType` is still described as `OdbcType.VarChar`, which loses every character the database's code page cannot hold - the defect `device-mssql-string-parameters` fixed for the native SQL Server path, whose own text says to mention the ODBC case and file nothing for it. Not quietly fixed in passing, as that ticket asks. The new migration-notes entry's `What to do` cell warns a reader about it in plain terms.
- **The time arm is untouched and has a ticket.** `SQLTimeType` is `OdbcType.Time`, and the provider then wants a `TimeSpan` while every shipped device hands over a `DateTime`, so the parameter fails inside the provider. The fix is a choice about which side of the device/connection contract converts - a different site and a different decision - and is `bug-odbc-time-parameter-is-rejected` in `backlog/`, with the measurement in it.
- **The `ConnectionException` that the unknown-type throw raises still prints `{0}` where the type name should be**, because a call passing a single string binds to the `(Codes, string statement)` overload. Seven call sites in six files; `bug-connection-errors-misreport-what-failed` in `backlog/` owns it. Nothing here asserts against that message text.
- **The padding behaviour is recorded in a comment, not in an assertion.** A byte array shorter than the parameter's `Size` arrives zero-padded; the single byte-array case uses a full-width value, so the test says nothing about it. The comment at the site records the measurement and why it is harmless (the column is `binary(n)` either way). A case for it would pin the driver's behaviour rather than this method's.
- **The CI step has not been seen running.** The driver registry probe was exercised on this machine (it picks 17 over 13) but no runner image has been read from here, which is why nothing hard-codes a version. The first CI run after this lands shows which driver the image has, in the step's own output; with none, the seven cases are Skipped there and nothing goes red.

## For review

One ring wider than the above, in one run. The suggested set: the two fixtures run here, plus `MSSQLTextParameterTest` (the fixture this one is modelled on, and the other direct connection-class pass) and the store-contract fixtures, which are the rest of what the test project's output folder now feeds. The test project's reference list is the part of this diff whose blast radius is widest - it changed which assemblies sit beside the test assembly - so a regression from this change would show up as a load or version problem in a fixture that starts a server, not in the ODBC cases.

Worth a second pair of eyes:

- whether `OdbcType.Binary` with `Size` is the right mirror of the siblings, or whether `OdbcType.VarBinary` (also measured working) would be kinder to a data source whose column is variable-length. The siblings and the device's own `binary(n)` column are the argument for `Binary`.
- whether the `Connection` library arriving in the test output folder deserves anything beyond the two comments - for example `PrivateAssets="all"` on the ODBC library's own reference to it, the way `libraries/PGSQLConnection` has it. That was left alone deliberately: it is that library's reference, not this ticket's, and changing it changes what reaches every consumer of the ODBC library, including the runtime layout.
- the `AGENTS.md` case counts (7 for this fixture, and the "fourth variable" phrasing), which are the kind of figure that goes stale.
