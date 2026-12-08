description: The code that reads an existing database's shape and turns it into Dataphor tables can only be tested when a real database server happens to be configured, so most of it is never exercised by an ordinary test run. Extend the test harness that already fakes a database connection so this code can be tested without one.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/libraries/TestFramework.SQLRecorder/Source/RecordingConnection.cs, tests/libraries/TestFramework.SQLRecorder/Source/Register.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/MSSQLVersionMatrixTest.cs
tradeoffs: It is test infrastructure that fakes a database server's answers, so every case written on it asserts what the code does with a row the test wrote rather than with a row a server produced - a fake that drifts from the real catalog views would give confident green runs about nothing - and the live fixtures it would complement already cover the SQL Server device where a server is configured, so a maintainer may reasonably prefer to spend the effort on getting a PostgreSQL server into CI instead.
----
## What is untested, and why

Pointing a device at a database Dataphor did not create - *reconciliation* with the device as master - is how a deployment adopts an existing schema. The device runs three queries against the server's own catalog views, one each for columns, indexes and foreign keys, and from the rows builds a D4 table variable per table: column names and types, the storage tags that remember the SQL names, the length constraints, the deferred-access flag, an imposed key where the table declares none. All of that lives in `SQLDevice.GetDeviceTables` and its two siblings in `libraries/SQLDevice/Source/SQLDevice.cs`.

Almost none of it is tested. The one fixture that exercises it, `MSSQLVersionMatrixTest`, needs a SQL Server: it is ignored unless `DATAPHOR_TEST_MSSQL` names one, and it reconciles a single seven-column table. The PostgreSQL device has no reconciliation test at all - its whole coverage is the translation goldens, which only check the SQL it *writes*. So a change to how a reconciled column is built is reviewed by reading, and a defect in it is found by a deployment.

That gap is why two defects sat in this code since 2008: columns of an unrecognised type were dropped with nothing said (`bug-mssql-device-drops-datetime2-columns`) and the PostgreSQL device's type list was missing the names of types it creates itself (`bug-pgsql-device-drops-its-own-column-types`). Both were found by reading the code, not by a test.

## What already exists, and what it is missing

The suite has a fake SQL connection: `TestFramework.SQLRecorder`'s `RecordingConnection`, named by a device's `ConnectionClass` attribute. A device configured with it starts, creates its tables and generates its statements with no server anywhere, and each statement is recorded - that is how both SQL devices' translation goldens run in CI today.

It can record what a device asks, and it can barely answer. A cursor the device opens is answered only from an *armed canned row*, and that row is one integer column, which is as much as the engine's key check before an insert needs. Everything else the device reads is refused with an explicit message rather than being answered with a pretend empty result - a good decision, and the note at that site says plainly where a multi-column, typed canned row would be added if one were ever needed.

A reconciliation needs exactly that: the three catalog queries return eleven columns of mixed types, and nothing can answer them today.

## What this would make possible

With a canned result that can carry several typed columns and several rows, a test could hand a device the rows a server's catalog views would have returned and then assert the table variable the device built - in an ordinary test run, on any machine, for both SQL devices:

- which columns reach the table variable and as which D4 types, for every SQL type each device's list names and for several it does not
- the storage tags each column carries, and the report of the columns the device excluded
- the length constraint compiled for a sized column, and the deferred flag for a large-object one
- the key imposed on a table that declares none, and the columns left out of it
- the per-table form of the queries as well as the whole-device form, which is the half `bug-pgsql-device-identifier-case` is about and which no test reaches

The honest limit is the one the recorder's own note makes: a test like this asserts what the device does with rows the test wrote. It cannot tell anyone that a given SQL Server version's `sys.columns` really reports what the test claims - that is what the live fixtures are for, and they stay. The two are complements: the live fixture says the query is right about the server, and these cases say the device is right about the rows.

## What to be careful about

One neighbour, so the two are not confused: `debt-sql-translation-coverage` in `plan/` is about the other direction - the base SQL emitter, which turns a syntax tree into the text sent to a server - and names the same recorder library as context. It does not touch the canned cursor, and nothing here overlaps its cases. The devices' reading of a schema is this ticket; their writing of SQL is that one and the translation goldens.

Whoever takes this should decide how the rows are armed before writing any of it. Arming is D4 today - an operator the recorder library registers, called from the test's script - and a whole catalog result expressed as D4 arguments will be unreadable. A table of rows the fixture passes from C#, or a small file the arming operator reads, are both likelier shapes. Whatever is chosen, the refusal behaviour must survive: a cursor nobody armed has to fail loudly, never come back empty, or the tests built on it will assert that a device reconciled nothing and call it a pass.
