description: When a statement fails against a PostgreSQL database, PostgreSQL throws the whole transaction away and Dataphor does not notice, so everything after the failure fails too - and worse, a commit after such a failure is reported as a success although the server kept nothing. Make the connection report the failure, so the engine rolls the transaction back and says so.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLConnection/Source/PostgreSQLConnection.cs, src/engine/DAE/Connection/SQLConnection.cs, src/engine/DAE/Schema/Device.cs, src/engine/Store.PGSQL/PGSQLStore.cs, src/engine/DAE/Store/SQLStoreConnection.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/devices-and-connections.md, docs/users-guide/dataphor-service.md
difficulty: medium
repro: verified
----
## What is wrong

`PostgreSQLConnection` (`libraries/PGSQLConnection/Source/PostgreSQLConnection.cs`) does two things with a driver exception, and both are wrong for PostgreSQL.

It flattens the exception into a bare `System.Exception` carrying only the message text, so `PostgresException.SqlState` - the only thing that says what kind of failure it was - is gone by the time anything can look at it. And it does not override `IsTransactionFailure`, the hook `SQLConnection.WrapException` uses to set `_transactionFailure`, which is how `SQLDeviceSession` tells the engine a transaction is gone. On PostgreSQL *any* failed statement leaves the transaction in an aborted state in which every later statement fails with `25P02: current transaction is aborted, commands ignored until end of transaction block` until the transaction ends - there is no SQL Server equivalent, which is why the port left this alone with a `NOTE:` saying nothing could see the difference until a device ran against a server.

The consequence is worse than the cascade the original ticket described. **A commit after such a failure is reported to the application as a success and the server has kept nothing.** The engine still believes it has a transaction, so it issues `COMMIT` on a doomed PostgreSQL transaction; PostgreSQL turns that into a rollback and answers without an error, and the engine reports a successful commit of work that is gone.

## What was measured, and how

All of it on 2026-12-08 against **PostgreSQL 16.2** on this machine (see *A PostgreSQL server without Docker* below), through `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`. The fix was measured in a throwaway `git worktree` at HEAD, never in the tree. The change measured was the one recommended below: an `IsTransactionFailure` override returning true for any `PostgresException`, and an `InternalWrapException` that keeps the driver exception as the inner exception of the `ConnectionException`.

**The silent commit.** A host-held transaction (`IServerProcess.BeginTransaction`), one row inserted into a device table, then a statement the server rejects, the error caught and ignored, then a commit:

| | shipped | with the override |
|---|---|---|
| the commit | **reported SUCCESS** | never reached: `process.InTransaction` is already `False` |
| rows in the table afterwards | **0** | 0 |

Shipped, the application is told its transaction committed and the row is not there. With the override the engine has already rolled the transaction back, and an application that calls `CommitTransaction` anyway gets `ServerException` 106117, *No transaction in progress for this process.*

**The error an application sees**, for one rejected statement inside a transaction (`SQLDevice.SQLExecute('TestDevice', 'select no_such_function()')`):

| | shipped | with the override |
|---|---|---|
| outermost | `RuntimeException` 104229, severity **Application**, *Exceptions occurred while executing SQL command.* | `RuntimeException` 104229, severity **Environment**, *Transaction failure on device "…". All active transactions have been rolled back.* |
| then | `ConnectionException` 127105 | `DeviceException` **114112** (`DeviceException.Codes.TransactionFailure`), Environment, same text |
| then | `System.Exception` - **flattened**, text only | `ConnectionException` 127105 |
| innermost | - | **`Npgsql.PostgresException`**, `42883: function no_such_function() does not exist` |
| the next statement in the same transaction | fails, `25P02: current transaction is aborted` | **succeeds** |
| `process.InTransaction` afterwards | `True` | `False` |

**The corpus.** `TheDeviceCoverageCorpusRunsAgainstTheServer` runs the 1,180-case device-coverage corpus. Shipped: **62** failed cases - one real server-side failure (case 786, the `42883` time/timestamp family) followed by 59 cascaded ones (5 reporting `25P02` directly, 53 reporting *An object named "…" is already defined* because the case that failed could not run its own `drop table`), plus case 70 and cases 706/707, which fail for their own unrelated reasons. With the override: **8** failed cases, 786 to 793, every one of them the real `42883` failure of its own case. Measured twice, identical.

## Two consequences of the fix that have to be handled, not discovered

**The corpus roll-up loses what was recorded before the first failure.** The corpus records each case's outcome as a row in `DeviceCaseResults`, a table of the corpus library stored on a PostgreSQL device, and the engine's stop-error rollback discards every row written in the transaction it rolls back. So cases 70, 706 and 707 - which fail before case 786 and are not fixed by anything here - vanish from the roll-up: the shipped run reports them, the fixed run does not. After the first failure the corpus is no longer inside one transaction, so each later case's result row commits for real, which is also why the cascade disappears. Three of the fixture's four `KnownFailureFamilies` entries therefore stop matching, and only one of the three is actually fixed. See *The fixture* below for what to write.

**The catalog store goes through this same class.** `src/engine/Store.PGSQL` (`PGSQLStore.cs`, `PGSQLStoreConnection.cs`) references `libraries/PGSQLConnection/Source/DAE.Connection.PGSQL.csproj` and constructs this very `PostgreSQLConnection`, so a PostgreSQL *catalog store* sees the change too. Nothing in the store layer reads `SQLConnection.TransactionFailure`, so the `IsTransactionFailure` override changes nothing there; what the store sees change is the inner exception of the `ConnectionException` it already gets. `SQLStoreConnection.ExecuteWriteStatement` catches `ConnectionException` to re-raise it with the statement's values rendered in, and its remarks say a constraint violation is expected to come back as *another* exception type - which is the reason the severity mapping below is not wanted.

## The change to make

In `libraries/PGSQLConnection/Source/PostgreSQLConnection.cs`:

```csharp
protected override bool IsTransactionFailure(Exception exception)
{
    return exception is PostgresException;
}

protected override Exception InternalWrapException(Exception exception, string statement)
{
    return new ConnectionException(ConnectionException.Codes.SQLException, ErrorSeverity.Application, exception, statement);
}
```

That second method is then the base class's body (`SQLConnection.InternalWrapException`), so **delete the override rather than writing it out**, and move what the current `NOTE:` says into the remarks of the `IsTransactionFailure` override.

Three things to say at the site, because each is a measured decision and not an obvious one:

- **Why any `PostgresException` and not a table of SQLSTATE classes.** The original ticket offered a table - class `25` invalid transaction state, `40` rollback, `08` connection exception. It does not work: the failure that starts the cascade in the corpus is `42883`, class 42, which no such table would list. PostgreSQL aborts the transaction on *any* error unless a savepoint is in play, and no savepoint ever is (see the follow-up ticket), so the honest predicate is the broad one. `SQLConnection.WrapException` already asks `IsTransactionFailure` only when `InTransaction`, so the override must not re-check that.
- **Why `PostgresException` rather than every exception.** A `PostgresException` is an error the *server* reported. A client-side failure from the driver or the connection class - an unknown SQL data type, a cast, a socket error - has not aborted a server transaction, and a dead connection is already handled one layer up: `WrapException` sets `_transactionFailure` whenever `IsConnectionValid()` is false, before it asks this.
- **Why the SQL Server sibling's severity mapping is not mirrored.** `MSSQLConnection` answers a second question from the error code, `IsUserCorrectableError`, and returns a `DataphorException` of severity `User` for a constraint violation. The equivalent here (`SqlState` beginning `23`, plus `22001`) was written and measured: it works - a duplicate insert produced `DataphorException` 500000, severity `User`, carrying `23505: duplicate key value violates unique constraint "…"` - and **nothing can see it**. The device wraps any transaction failure in `DeviceException` 114112 of severity `Environment` (`src/engine/DAE/Schema/Device.cs`), which every server error now is, so the outer severity an application reads is `Environment` either way; the engine wraps every statement in an implicit transaction, so this holds even outside an explicit D4 transaction. It is not free, either: returning something other than a `ConnectionException` costs the catalog store the rendered statement in `SQLStoreConnection.ExecuteWriteStatement`. The one configuration where the mapping would show is a device defined with `UseTransactions = "False"` (`SQLDevice.UseTransactions`), where no transaction is ever begun. Leave the mapping out and record this, so the next reader does not re-derive it; if a later ticket wants user severity on this device, that paragraph is where it starts.

## The reproduction

A case in `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`, gated on `TestEnvironment.PGSQLConfigured` as the fixture's others are. The live fixture is the lowest layer that shows this: it needs a real PostgreSQL server, and the corpus roll-up is a summary rather than an assertion.

What it has to do, and what to assert - every value below is measured, not guessed:

- Create a table on the device under test (`TestDevice`), as `TheDeviceRoundTripsAByteArrayColumn` does, and drop it in a `finally`; this fixture's database is emptied only at the start of a run.
- On a process of its own, `process.BeginTransaction(IsolationLevel.CursorStability)`, insert one row, then run a statement the server rejects - `SQLDevice.SQLExecute('TestDevice', 'select no_such_function()')` is deterministic and names nothing else's bug - and catch it.
- Assert the caught exception's chain reaches a `DeviceException` whose `Code` is `DeviceException.Codes.TransactionFailure` (114112). That is the whole point of the fix and it is one assertion.
- Assert `process.InTransaction` is false afterwards: the engine rolled the transaction back rather than leaving the application holding a dead one.
- Assert the table is empty afterwards (read it from another session with `_instance.Evaluate`), and say in a comment that shipped, this is where the commit *reported success* and the row was gone anyway.

Do not assert on the `42883` text or on `Npgsql.PostgresException` by type: the test project cannot reference the driver, which arrives with the library. If the inner exception is to be checked at all, check that some exception in the chain's message contains `42883`, and say why that is as deep as it goes.

One case, not three. The three measurements above are one behaviour - the transaction is gone and the engine now says so - and the project's rule buys a reproduction, not a suite.

## The fixture

`LivePGSQLDeviceTest.KnownFailureFamilies` has four entries. After this fix the roll-up contains exactly one family, the `42883` time/timestamp one (`bug-pgsql-device-time-is-timestamp`, open in `fix/`). So:

- Remove the `25P02` entry. That family is genuinely fixed, and this ticket is the one that drains it.
- Remove the other two - `bug-mssql-device-text-columns-lose-characters` (*Next() returned an unexpected row*, cases 706/707) and the binary one (case 70) - and say plainly in the remarks **why**: they are not fixed, they are no longer *reported*, because they fail before the first server-side failure and the stop-error rollback discards their recorded rows. Name where each is still observed: the text/ordering family against SQL Server in `LiveDeviceTest` (re-measured there 2026-12-08), and case 70 in `bug-a-keyless-table-of-pictures-cannot-be-created-in-a-device`, which already owns that entry's move. Add that once `bug-pgsql-device-time-is-timestamp` lands, the first failure moves later in the corpus and the earlier families come back into view - whoever lands that ticket re-measures this list.
- Re-measure rather than trusting this list: run the corpus and pin what it actually says.

**A pre-existing failure to know about before you run it.** At HEAD, with a server configured, `TheDeviceCoverageCorpusRunsAgainstTheServer` already **fails** - not warns - because the binary family's message has changed to *the device does not support comparison for the type "System.Binary" of key column "Binary1"*, exactly as the `NOTE:` above that entry predicted after `bug-binary-comparison-needs-the-mssql-device` landed. That is owned by `bug-a-keyless-table-of-pictures-cannot-be-created-in-a-device` (open in `fix/`, and its body names this entry as the one that has to move to it). It is not this ticket's doing and no `tickets/.pre-existing-error.md` was written for it: the root cause is already on the board, and the fixture's own comment predicts the message. Removing that entry here resolves the failure as a side effect; say so in the handoff so the other ticket's author is not left looking for an entry that has gone.

## The documentation

Two pages say today that Dataphor does not notice this, and both have to change in the same commit:

- `docs/migration-notes/devices-and-connections.md` - the **Errors:** sentences at the end of the Npgsql entry ("the error the device raises … carries the server's message and SQLSTATE in its text but no error code of its own" and "a PostgreSQL transaction is unusable after any failed statement, which Dataphor does not notice"), and that entry's `Look for` and advice cells, whose advice is currently *Let a transaction end after a device error rather than catching it and carrying on*. **Edit that entry in place rather than adding a row**: the page is at 3,729 words of its 4,000-word cap (measured 2026-12-08), so there is room for a few sentences and not for an entry. What an application can now see, and what the new text owes: the error for a failed statement is `DeviceException` 114112 of severity `Environment` saying the transaction was rolled back, where it was an application-severity SQL-command error; the driver's exception, with its SQLSTATE, survives as an inner exception; the engine rolls back every open transaction level on the process, so an application holding a transaction across statements finds it gone and a later `CommitTransaction` raises *No transaction in progress for this process*; and the thing that is fixed, which is that such a commit used to be reported as a success with nothing kept. Run `python tools/docs-migration-notes/check_notes.py` afterwards.
- `docs/users-guide/dataphor-service.md`, the paragraph at line 257 ("Dataphor does not currently notice …"), which should now say what happens instead and that the transaction is ended for you.

`docs/architecture/devices.md` is at 1,336 words of its 1,500-word cap, so add nothing there unless a sentence is genuinely owed; the decisions belong at the code site. Run `python tools/docs-size-check/check_size.py` if any page under `docs/architecture/` or `docs/migration-notes/` is touched.

## A PostgreSQL server without Docker

Docker does not answer on this machine (`docker version` hangs past two minutes, as it did for every earlier PostgreSQL ticket), but **PostgreSQL 16 is installed** under `C:\Program Files\PostgreSQL\16`, and its own binaries will start a throwaway cluster with no password and no elevation - this is how everything above was measured:

```bash
SCR=<your scratchpad>
"/c/Program Files/PostgreSQL/16/bin/initdb.exe" -D "$SCR/pgdata" -U postgres --auth=trust -E UTF8
"/c/Program Files/PostgreSQL/16/bin/pg_ctl.exe" -D "$SCR/pgdata" -o "-p 15432 -c listen_addresses=127.0.0.1" -l "$SCR/pg.log" start
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest"
"/c/Program Files/PostgreSQL/16/bin/pg_ctl.exe" -D "$SCR/pgdata" -m fast stop
```

Two things that cost time: `pg_ctl start` does not return to the agent shell even though the server is up, so run it and then check `pg.log` and `psql` in a *separate* command rather than waiting on it; and the machine's installed services (PostgreSQL 13 on 5433, PostgreSQL 16 on 5432) use `scram-sha-256` and no password is recorded anywhere, so use your own cluster on another port rather than trying to reach those. Stop the cluster when you are done - a stray server process is litter.

The device's database (`dataphordevicecoverage`) is created by the device and nothing drops it; the corpus's own tables are dropped at the start of each run, so repeated runs on one cluster are fine.

## Out of scope, deliberately

**The engine's half.** Telling the engine the transaction is gone makes the failure honest; it does not make a nested D4 transaction recoverable. `SQLDeviceSession.InternalBeginTransaction`, `InternalCommitTransaction` and `InternalRollbackTransaction` all act only at `Transactions.Count == 1`, so a nested D4 transaction is not reflected at the database at all and there is nothing to roll back to; making it work means emitting `savepoint` and `rollback to savepoint` from `libraries/SQLDevice`, which both devices go through, and savepoint support on `SQLConnection`. Filed as `bug-a-nested-transaction-is-not-reflected-at-the-database` in `backlog/`. Do not start it here, and do not widen this ticket into `libraries/SQLDevice`.

**The corpus's result recording.** That the roll-up loses rows to the rollback is a property of the corpus library (`DeviceCaseResults` living on a device), not of this fix. Do not move that table or edit `TestPGSQLDevice.d4` to work around it; record the effect in the fixture's remarks as described.

**The redacted detail.** PostgreSQL's `DETAIL` line comes back as *Detail redacted as it may contain sensitive data. Specify 'Include Error Detail' in the connection string to include this information.* - measured on a constraint violation. The default is the right one for a public repository's default and the message says how to change it; mention it nowhere but a `NOTE:` if you think a reader needs it.

## TODO

- Add the `IsTransactionFailure` override to `libraries/PGSQLConnection/Source/PostgreSQLConnection.cs` and delete the `InternalWrapException` override, with the three measured decisions recorded in its remarks. Preserve the file's tabs and CRLF line endings; it has **no** byte-order mark.
- Add the one reproduction case to `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`, asserting the `DeviceException.Codes.TransactionFailure` code in the chain, `InTransaction` false, and the table empty.
- Rewrite `KnownFailureFamilies` to what the corpus actually reports, with the remarks saying which families went out of view rather than being fixed, and why.
- Edit the **Errors:** text of the Npgsql entry in `docs/migration-notes/devices-and-connections.md` in place (word cap: 3,729 of 4,000) and run `python tools/docs-migration-notes/check_notes.py`.
- Update `docs/users-guide/dataphor-service.md` line 257.
- `dotnet build Dataphor.slnx`, then the targeted tests with a cluster of your own: `--filter "FullyQualifiedName~LivePGSQLDeviceTest"` (the fixture this changes and the corpus), and `--filter "FullyQualifiedName~PGSQLStore"` because the catalog store goes through the same connection class. Name the filters and the server version in the handoff, and say whether the corpus reported the eight `42883` cases and nothing else.
