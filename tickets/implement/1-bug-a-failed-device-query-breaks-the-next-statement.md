description: When a query against a table held in a SQL Server database fails on the server, the very next thing the session asks that database to do also fails - with an error that names nothing at all - and if that next thing was dropping a table, the table is left behind in the database while Dataphor forgets it exists.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDeviceCursor.cs, libraries/SQLDevice/Source/SQLDevice.cs, src/engine/Server/Connection/MSSQLServerCursor.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs
difficulty: hard
repro: verified
----
## What happens

A table that lives in a SQL Server database is read through a device. When the server refuses the query - a divide by zero, a conversion that cannot be made, a value out of range - the engine reports the server's own error, which is right. What is wrong is what happens next: **the next statement that touches that device fails too, with an error that carries no cause.** The statement after that works again. So exactly one innocent statement is destroyed per refused query.

Measured on this machine on 2026-12-11 against SQL Server 2016 LocalDB, driving the engine directly (`dataphor d4 run --in-process` over a copy of `artifacts/layout/debug/Libraries`, with a device created against `(localdb)\MSSQLLocalDB`). One D4 operator did all of it and logged each step; the two runs below differ only in the query that fails.

A divide by zero:

```
[created][inserted][bare-select-raised:Divide by zero error encountered.][benign-read-raised:Unable to open cursor.][finally][dropped]
```

Reading as: the table was created on the device and a row inserted; the select the server refuses raised the server's own message (good); **the next read of the same table - a plain `ScriptData('ListByteByteIntegerTestTable')` with nothing wrong with it - raised `Unable to open cursor.` and nothing else**; and the `drop table` after that succeeded.

A conversion failure, same shape, and the opaque error has a second face:

```
[created][inserted][bad-convert-raised:Conversion failed when converting the nvarchar value 'abc' to data type int.][finally][drop-failed:Object reference not set to an instance of an object.]
```

So the second symptom, `Object reference not set to an instance of an object.`, is the same defect met at a slightly different point.

## Why a table is left in the database

The device-coverage corpus puts the two together, and that is how this was found. Its `CheckDeviceItemFromTable` (`tests/libraries/TestFramework.Coverage.Devices/Documents/Logic.d4`) creates a test table, runs the check inside `try … commit`, and drops the table in a `finally`. For a check whose query the server refuses, **the `finally`'s `drop table` is the one statement the refusal destroys.** Measured, with the corpus's own shape reproduced by hand:

```
[created][inserted][script-returned][committed][finally][drop-failed:Unable to open cursor.]
```

and afterwards the database holds `ListByteByteIntegerTestTable` while the D4 catalog does not - the create survived in the database and was rolled back in the catalog. That is the exact state the cascade needs: the next check that wants that table gets SQL Server's *There is already an object named 'X' in the database*, and every check after that gets the engine's *An object named "…" is already defined*.

## How much of the corpus this is

Measured 2026-12-11 against SQL Server 2016 LocalDB on a database emptied at the start: **962 checks apply, 709 pass, 253 fail, and 29 test tables are left in the database** - the same numbers `LiveDeviceTest` reports.

The 253 were then re-measured by re-running the failures on a clean database with the poisoned checks held back, repeatedly, until no failure was a collision any more (31 passes; the procedure is written out at the end of this ticket). The result:

| | checks |
|---|---|
| fail only because an earlier check left its table behind - **pass on a clean database** | 73 |
| are themselves the poisoned statement: `Unable to open cursor.` (113) or `Object reference not set to an instance of an object.` (12) | 125 |
| fail for some other reason | 55 |

So **198 of the 253 failures are this one defect** and 55 are everything else. The 125 poisoned checks have no verdict at all until this lands: each one's own query may or may not have done the right thing, and what was recorded is the error of the statement that followed it.

## Where the defect is

`SQLDeviceCursor` (`libraries/SQLDevice/Source/SQLDeviceCursor.cs`) holds the device's open cursor and the connection it runs on, and the connection header in the device session points back at it (`SQLConnectionHeader.DeviceCursor`). Three sites, and the first is the root cause:

- **`FetchNext` (around line 580) does not release the cursor when the fetch fails.** Its `catch` records `TransactionFailure` and rethrows the wrapped exception, leaving `_cursor`, `_command` and `connectionHeader.DeviceCursor` as they were. The failed cursor therefore stays bound to the only connection in the execute pool.
- **`SQLDeviceSession.RequestConnection` (`SQLDevice.cs`, around line 3905) then has to take that connection back.** Finding no free header it performs a cursor switch: `connectionHeader.DeviceCursor.ReleaseConnection(connectionHeader)`. That is the statement that fails - and it fails before the statement it was serving reaches the server at all, which is why the `drop table` never ran.
- **`ReleaseConnection` (around line 162) is not written to survive a throw.** It calls `EnsureStatic()` and then `_cursor.Dispose(); _cursor = null; _command.Dispose(); _command = null; _connection = null; connectionHeader.DeviceCursor = null;` in a straight line, so a throw from `_cursor.Dispose()` leaves every one of those set, and a `_cursor` that is already null is dereferenced - which is the `Object reference not set to an instance of an object.` face of the symptom. `InternalCommitTransaction` and `InternalRollbackTransaction` call the same method, so the same throw can come out of a commit.

The opaque message itself comes from `MSSQLServerCursor.CloseAndProcessFetchResult` (`src/engine/Server/Connection/MSSQLServerCursor.cs`, line 87): this device reads through `sp_cursoropen`/`sp_cursorfetch`, and when the procedure's `@retval` is neither 0 nor 16 it throws `new ConnectionException(ConnectionException.Codes.UnableToOpenCursor)` - no inner exception, no retval, no mention of the server's own error. It is called from `Dispose`, and when it throws there `base.Dispose(disposing)` is skipped, so the `MSSQLCommand` is left undisposed too.

**Why the PostgreSQL device shows none of this.** Every server error there fails the whole database transaction, so the check's own `create table` is rolled back with it and nothing is left behind; and that device has no server-cursor handshake with a return code to misread. The fix belongs in `SQLDevice`, which both devices share, so the PostgreSQL device has to be held to the same behaviour rather than assumed safe - hence the sibling test below.

## What a fix has to achieve

Three things, and the first is what clears the cascade:

1. **A failed device query leaves no cursor bound to its connection.** Whichever site is chosen, after `FetchNext` (or `AcquireConnection`) has failed, the next device operation on that session must reach the server normally.
2. **Cleanup cannot be destroyed by a throw inside it.** `ReleaseConnection` must clear `_cursor`, `_command`, `_connection` and `connectionHeader.DeviceCursor` whether or not `_cursor.Dispose()` raises, and must not dereference a null `_cursor`. That is what makes a second failure impossible even if the first is somehow unavoidable.
3. **The opaque error must name its cause.** `UnableToOpenCursor` should carry what the server returned - at minimum the `@retval` value, and the server's own exception as the inner exception where one is available. An error that says only *Unable to open cursor.* cost this corpus 125 verdicts.

Keep this to the cursor lifetime. Whether a device's `create table` ought to be taken back when the engine rolls the statement back is a wider question about device data definition and transactions, close to `tickets/backlog/bug-a-nested-transaction-is-not-reflected-at-the-database`; it is not needed here, because once the `drop table` runs there is nothing to take back.

## Tests owed

One live case per SQL device, at the lowest layer that shows it - a coverage script cannot, because every script the coverage runner finds must run on a server that needs no database:

- **`LiveDeviceTest`: a device query the server refuses does not break the next statement.** Create a table on the device, insert a row the server will choke on, run the query and assert it raises carrying the server's own text (`Divide by zero` or the conversion message - assert that the message is not merely *Unable to open cursor.*), then run a second, blameless read of the same table and assert it succeeds, then drop the table in a `finally` and assert the table is gone from `sys.tables`. That last assertion is the cascade's own reproduction and the one that fails today.
- **`LivePGSQLDeviceTest`: the same case.** It passes today; the point is that the shared `SQLDevice` change cannot regress it.

## TODO

- Reproduce by hand first, so the fix is measured rather than reasoned: copy `artifacts/layout/debug/Libraries`, create an empty database, register `Frontend`, `TestFramework`, `MSSQLDevice` and `TestFramework.Coverage.Base`, create a device against `(localdb)\MSSQLLocalDB`, and run the three-step probe above (failed select, blameless read, drop) as one operator returning its log. The driving-the-engine route is in the project memory and in `AGENTS.md`.
- Decide which of the three sites carries the fix, and make the other two safe anyway: `FetchNext` releasing the cursor it could not fetch from, `ReleaseConnection` clearing its state in a `finally` and tolerating a null `_cursor`, `MSSQLServerCursor.Dispose` not skipping `base.Dispose` when it throws.
- Give `ConnectionException.Codes.UnableToOpenCursor` the `@retval` it misread and the server's exception as its inner exception.
- Add the `LiveDeviceTest` case and its `LivePGSQLDeviceTest` sibling.
- Re-measure the corpus against SQL Server and record the new counts in the handoff: `sqllocaldb start MSSQLLocalDB`, then `DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LiveDeviceTest" --logger "console;verbosity=normal"`. Expect the 73 cascade victims to pass and the 125 poisoned checks to report a verdict of their own for the first time; some of those verdicts will be new failures, which is information for `5-bug-mssql-device-operator-coverage-failures` and not a regression.
- Update `LiveDeviceTest.KnownFailureFamilies` to what the run now reports: the three cascade patterns should be gone, and whatever the 125 now say needs a family or a ticket. Say plainly in the handoff which families you added, and leave the final tidy-up of that list to `5-bug-mssql-device-operator-coverage-failures`.
- Add a migration note. A device query that failed used to poison the next statement, and an application may have code written around that; the page for the kind of thing this changes is under `docs/migration-notes/`, and `Look for` has nothing literal to name - say how to tell instead (an application that retries a device statement after a failure, or that treats *Unable to open cursor.* as expected).
- Targeted tests only: `LiveDeviceTest`, `LivePGSQLDeviceTest`, `DeviceTranslationGoldenTests`, `MSSQLDeviceTranslationGoldenTests`, `PGSQLDeviceTranslationGoldenTests` and the `Transaction.*` coverage scripts, by `--filter`. Name the filters in the handoff.

## How the 253 were re-measured, in case it has to be done again

The corpus cannot simply be re-run, because the cascade regenerates: the poisoned checks leave their tables again and the same victims collide again. What works is to hold the poisoned checks back. Each round: create an empty database and a fresh instance directory, register the libraries and create the devices, `PrepareApplicableDeviceCases(ObjectName('TestDevice'));`, then one statement `TestDevice(ObjectName('TestDevice'), <id>);` per check still to be judged - one statement per check is what makes each result survive. Read the verdicts straight out of `DeviceCaseResults` with `sqlcmd`, since the corpus's own tables live in the database. Any check that reported `Unable to open cursor.` or `Object reference not set to an instance of an object.` is poisoned: record that and drop it from the next round. Any check that reported a collision goes into the next round. It took 31 rounds to drain, about a minute each, because each round uncovers poisoned checks that the previous rounds' leftovers had been hiding.
