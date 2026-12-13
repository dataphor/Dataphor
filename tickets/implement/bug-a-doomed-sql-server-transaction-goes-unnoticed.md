description: When a SQL Server database throws away a transaction because one statement in it failed, Dataphor does not notice: it carries on, tells the application its work was saved, and the work is gone.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/Server/Connection/MSSQLConnection.cs, src/engine/DAE/Connection/ConnectionException.cs, src/engine/DAE/Connection/ConnectionException.resx, tests/DAE.Server.Tests/LiveDeviceTest.cs, docs/migration-notes/devices-and-connections.md, docs/modernization-plan/known-defects.md
difficulty: medium
repro: verified
----
## What happens

SQL Server sometimes throws a transaction away because one statement in it failed. A conversion that cannot be made is one such failure. The server rolls the transaction back and keeps answering, so nothing says what has happened unless the client asks - and Dataphor's SQL Server connection class does not ask. The engine goes on believing it has a transaction, lets the application carry on, and at the end reports the statement as successful. The work in it is not there.

Re-measured on this machine on 2026-12-12, SQL Server 2016 SP1 LocalDB (13.0.4001.0) through `Microsoft.Data.SqlClient` 7.1.2, driving the engine directly with `dataphor d4 run --in-process` over a copy of `artifacts/layout/debug/Libraries` and a device created against `(localdb)\MSSQLLocalDB`. A table on the device holds one row with the text `abc` in it. Then one statement - so one transaction - writes a second row, asks the device for `ToInteger` of that text, and catches the error the server gives:

```
insert table { row { 2 ID, 'def' S } } into DoomTable;
try
	var LBad : String := ScriptData('DoomTable add { ToInteger(S) Q }');
except on E1 : Error do
	var LSwallowed : Boolean := true;
end;
```

The command-line runner prints `Statement executed successfully`. Afterwards the table holds **one** row, the one that was there before - and both the engine's own read and a `select` straight against the database agree on that. So the row written in that statement was discarded, and nothing told the application. Add a third statement after the block and it runs too, as though nothing had happened.

What makes it ordinary rather than contrived is that the statement does not have to catch anything deliberately: D4's `try … commit;` block, which is how defensive D4 is written and which `TestFramework.Coverage.Base`'s own `NegativeTest` operator is built out of, has the same effect, and so does any operator with an error handler in it.

## Why nothing notices

Every device session asks its connection whether a failure was a *transaction* failure, and if it was, the engine rolls back every active transaction and raises `DeviceException` 114112 - which is what stops an application carrying on inside a transaction that is no longer there. `MSSQLConnection.IsTransactionFailure` (around line 162 of `src/engine/Server/Connection/MSSQLConnection.cs`) answers that question by looking the server's error number up in a list of numbers known to roll a transaction back. A conversion error is not in the list, and must not be put in it: whether a given failure dooms the transaction is not a property of the error number, which the measurement below settles.

The comment above that method says so, and says what the original authors decided to do instead: the reliable test is to ask the server `XACT_STATE()` after the failure, and *"we're already chatty enough, so I don't want to do that"*. That was a considered decision taken before there was any evidence of what it cost.

**The class already knows how to ask without a round trip.** `IsZombied` in the same file reads `SqlTransaction.IsZombied` - the client's own flag for a transaction the server has doomed - by reflection, and `InternalCommitTransaction` and `InternalRollbackTransaction` consult it before acting: a commit of a doomed transaction quietly does nothing. So the flag is already read at the end, where it is too late to tell anybody, and not at the point where the answer would matter.

## What was measured

A console program over `Microsoft.Data.SqlClient` 7.1.2 alone (no engine), against the same LocalDB. Each row: open a connection, begin a transaction, insert a row, run the failing statement, then read the client's flag, ask the server `XACT_STATE()`, attempt the commit, and finally count the rows from a fresh connection.

| Failing statement | Error the client reported | `IsZombied` | `XACT_STATE()` | `Commit()` | The row written in the transaction |
|---|---|---|---|---|---|
| `select convert(int, S)` over `'abc'` | 245, severity 16 | **True** | **0** | **threw** `InvalidOperationException`, *This SqlTransaction has completed; it is no longer usable.* | **discarded** |
| `select 1/0` | 8134, severity 16 | False | 1 | returned | kept |
| `select * from NoSuchTable` | 208, severity 16 | False | 1 | returned | kept |
| `insert` a duplicate key | 2627 severity 14, then 3621 | False | 1 | returned | kept |
| `insert` a string too long for the column | 8152 severity 16, then 3621 | False | 1 | returned | kept |
| `select NoSuchFunction(1)` | 195, severity 15 | False | 1 | returned | kept |
| `select from where` | 156, severity 15 | False | 1 | returned | kept |
| `raiserror('nope', 16, 1)` | 50000, severity 16 | False | 1 | returned | kept |
| `select convert(tinyint, 300)` | 220, severity 16 | False | 1 | returned | kept |
| `drop table NoSuchTable` | 3701, severity 11 | False | 1 | returned | kept |

So: **the client's flag is true exactly for the doomed case, and agrees with the server's own `XACT_STATE()` in every one of the ten.** Severity does not decide it - four of the nine that did not doom are severity 16, including a second conversion (`convert(tinyint, 300)`, which overflows rather than failing to parse). Neither does the error number family: 245 dooms and 220 does not. That is the statement this ticket owed, and it is what rules out extending the error-number list.

Five more measurements from the same program that bear on the change:

- `transaction.Connection` is **null** exactly when `IsZombied` is true. That is a public member and a second reading of the same fact, and it is the fallback the existing comment in the file already names.
- The same conversion driven through `sp_cursoropen` (what a server-side device cursor uses) came back as 16955 then 16945, *Could not create an acceptable cursor. The cursor was not declared.*, and did **not** doom the transaction. So whether a statement dooms depends on the path it takes as well as on the failure; a fix that reads the flag covers both, where a fix that reads error numbers would have to enumerate both.
- `Rollback()` on a doomed transaction **returned without throwing**, so the `IsZombied` guard in `InternalRollbackTransaction` is not load-bearing on this client and server. It is measured on one client and one server only; see *Out of scope* below.
- A further `insert` **inside** the already-doomed transaction *succeeded* and was then discarded with the rest. SQL Server has no equivalent of PostgreSQL's *current transaction is aborted, commands ignored* - so nothing later in the transaction will report the problem, which is why the failure has to be caught at the point it happens.
- `ExecuteReader()` followed by `Dispose()` with no `Read()` left the transaction doomed while **never surfacing the 245 to the client at all**. That is a path on which `IsTransactionFailure` is never asked, which is why the commit also has to check.

## The change

One code site, two arms.

**Arm one: `IsTransactionFailure(Exception)` must ask the flag.** After the existing error-number loop, which stays exactly as it is:

```csharp
// The error-number list cannot answer this on its own - 245 dooms a transaction and 220 does not, and both
// are severity 16 - so ask the client's own flag for the transaction the failure happened in.
return (_transaction != null) && IsZombied(_transaction);
```

The null guard is required, not defensive clutter. `SQLConnection.WrapException` asks this whenever `InTransaction` is true, and there is one window where `InTransaction` is true and `_transaction` is already null: `DotNetConnection.InternalRollbackTransaction` nulls the field in a `finally`, so a `Rollback()` that throws reaches `WrapException` with the field cleared and `_inTransaction` not yet false. Without the guard, `IsZombied`'s own check would then raise its "cannot tell whether a transaction has been doomed" message over a perfectly ordinary rollback failure.

**Arm two: the commit must not report success over a transaction the server has already discarded.** `InternalCommitTransaction` today skips `base.InternalCommitTransaction()` when the transaction is zombied, which is the same shape as the PostgreSQL defect `bug-pgsql-connection-discards-the-error-code` fixed: there the connection reported nothing, the engine issued `COMMIT` on a doomed transaction, PostgreSQL turned it into a rollback and answered without an error, and the application was told it had committed. Raise instead. Two ways, and the second is preferred:

- Delete the guard and let the client's own exception through - measured above, `InvalidOperationException`, *This SqlTransaction has completed; it is no longer usable.* `SQLConnection.CommitTransaction` wraps it through `WrapException`, where arm one then also raises the transaction-failure flag, so the two arms compose. The cost is a message that does not say why.
- Keep the check and raise a `ConnectionException` whose message says that the server discarded this transaction before the commit reached it. That needs a new code: 127125 is the next free one in `ConnectionException.Codes`, with its message in `src/engine/DAE/Connection/ConnectionException.resx`. `docs/reference/error-codes.md` lists prefixes only, and 127 is already there, so no documentation change is owed for the code itself.

Either way the recovery path is already sound and was traced rather than assumed: the device session rethrows and records the failure (`SQLDeviceSession.InternalCommitTransaction` in `libraries/SQLDevice/Source/SQLDevice.cs`), `SQLConnection.CommitTransaction` leaves `_inTransaction` true because `WrapException` throws before it is cleared, and the engine's rollback then finds `InTransaction` true, rolls back (which on a doomed transaction is a no-op that returns) and disposes the connection out of the execute pool.

**What the error-number list is not.** Do not add 245, or any other number, to `IsTransactionFailure(int)`. The measurement above is the argument, and it belongs in a comment at the site so the next reader does not re-derive it.

## What this fix was measured to do

The same two arms were patched into a copy of the connection class, built in a detached worktree at `3e758c68`, and the single assembly swapped into a copy of the runtime layout. The reproduction above then prints, for the block statement:

```
Transaction failure on device ""MSSQLDevice.DoomDevice"". All active transactions have been rolled back.
  caused by: Exceptions occurred while executing SQL command.
```

The statement fails, and the statement after it does not run. Arm one is what fires; arm two did not need to on this path.

**One thing the implementer must know before writing the test.** The D4 `except on E : Error` handler **does** catch the `DeviceException`, before the fix and after it - measured both ways with a handler that sets a flag and a trailing `raise` that reports it, and the flag was set on both builds. What the fix changes is that `Device.WrapException` sets `ServerProcess.StopError`, so `ServerProcess.EndTransactionalCall` rolls every transaction level back and the statement as a whole fails. So a test that wraps the statement in D4 `try … except` and asserts on a D4 variable will see no difference between the two builds. The assertion has to be on the statement: execute the whole thing from C# and assert that it throws.

## What a fix owes

**The reproduction, as a `LiveDeviceTest` case.** The fixture already has the live SQL Server device and the shape to copy from (`ARefusedQueryDoesNotBreakTheNextStatement`). Assert the two things an application sees: the statement that doomed the transaction **must not report success** - it raises, and the error is the device's transaction failure rather than the server's own - and the row it wrote is not in the table afterwards. One case; the error-class table above is a measurement for the ticket, not a case per row.

**The corpus family has to be re-measured, and will change.** `LiveDeviceTest.KnownFailureFamilies` records 12 checks against this slug with the pattern `Cannot drop the table '[^']*TestTable', because it does not exist` - the `To<numeric>(String)` checks whose string cannot convert (`DeviceCase` ids 893, 894, 915, 916, 936, 937, 953, 954, 959, 960, 978 and 979; those are the generator-assigned ids, which run two ahead of the `/*<n>ID, */` comments in `InsertDeviceCase.d4`, where the same twelve are the `Alphora` and `12Test`/`1.2Test` rows of ToByte, ToDecimal, ToInteger, ToLong, ToMoney and ToShort). Each creates its table, the conversion error dooms the transaction, SQL Server takes the create back with it, and the check's own `finally` then cannot drop a table that is no longer there. With the fix they can no longer record that error, because the create is no longer silently rolled back under them - but whether each then **passes** or records the transaction failure instead was not measured here, and a hand-built replica of the check's shape was not faithful enough to settle it. So: run the fixture, read the roll-up, and either delete that family entry (if the twelve now pass) or replace its pattern and its comment with what they now say. A family that stops happening fails the run, so this cannot be left alone.

**A migration note**, on `docs/migration-notes/devices-and-connections.md` (2,623 words of a 4,000-word cap, measured 2026-12-12), in the same commit. An application that catches a device error and carries on would start getting a transaction-failure error where it used to get the server's own, and every active transaction rolled back with it - a change it can see. There is no literal to search for, so the `Look for` cell takes the `nothing literal - <how to tell instead>` form: what to go on is whether the application catches an error from a device statement and then carries on inside the same transaction. Run `python tools/docs-migration-notes/check_notes.py` afterwards.

**A known-defects row.** `docs/modernization-plan/known-defects.md` already names this slug in K53's row as one of two things that fix did not close; this is present in the 3.x source rather than a port consequence, so it earns a row of its own in the same table.

## Out of scope, and why

- **The rollback guard.** `InternalRollbackTransaction`'s `IsZombied` check was measured to be unnecessary on this client and server - `Rollback()` on a doomed transaction returns - but it is one client and one server, the guard costs nothing, and removing it would turn a recovery path into a possible error. Leave it. If it is touched at all, note at the site that it is belt-and-braces rather than measured necessity.
- **The stale `_transaction` field.** Both zombied arms skip `base`, which is where `_transaction` is set to null, so the field keeps a completed transaction object until the next `BeginTransaction` overwrites it. Measured: a command given that completed object still executes, and a fresh `BeginTransaction` on the same connection succeeds - so nothing is broken by it today. If arm two is written as the explicit raise, the field is left set on that path too. A `NOTE:` at the site is the right weight for this, not work.
- **The catalog store.** `src/engine/Store.MSSQL` uses this same connection class, and nothing in the store ever reads `TransactionFailure` - so arm one is invisible there, while arm two is not: a doomed catalog-store transaction commits silently today and would raise after the change. That is the better behaviour for the catalog of all things, but it is a behaviour change, so `MSSQLStoreContractTests` belongs in the targeted test set.
- **Nested transactions.** `bug-a-nested-transaction-is-not-reflected-at-the-database` is about a D4 transaction *inside* another one having no existence at the database, and its answer is savepoints. This one has no nesting in it - a single statement's own transaction is doomed and nobody is told - and a savepoint would not help, because SQL Server lets a doomed transaction be rolled back and nothing else. The two tickets name the same file and change different methods in it.

## TODO

- [ ] Add the flag check to `MSSQLConnection.IsTransactionFailure(Exception)`, with the `_transaction != null` guard and a comment at the site carrying the measurement that rules out extending the error-number list (245 dooms, 220 does not, both severity 16).
- [ ] Make `MSSQLConnection.InternalCommitTransaction` raise rather than quietly do nothing for a doomed transaction. Prefer the explicit `ConnectionException` with new code 127125 and its message in `ConnectionException.resx`; letting the client's own `InvalidOperationException` through is the acceptable alternative.
- [ ] Add a `NOTE:` at the site for the stale `_transaction` field left behind by the zombied arms, saying what was measured about it.
- [ ] Add the reproduction as one case in `tests/DAE.Server.Tests/LiveDeviceTest.cs`: the statement must raise rather than report success, and the row it wrote must not be in the table. Assert from C# on the statement, not on a D4 variable inside a D4 handler - the handler catches the error either way.
- [ ] Re-measure the corpus roll-up and update `LiveDeviceTest.KnownFailureFamilies`: delete the family if the twelve checks now pass, otherwise replace its pattern and its comment with what they now record. Update the counts and the attribution arithmetic in the fixture's remarks, and the matching figures in the `DATAPHOR_TEST_MSSQL` section of the root `AGENTS.md`, which quotes them.
- [ ] Add the migration-note entry to `docs/migration-notes/devices-and-connections.md` with a `nothing literal - …` `Look for` cell, and run `python tools/docs-migration-notes/check_notes.py`.
- [ ] Add a row to `docs/modernization-plan/known-defects.md` for this defect, and mention it where K53's row already names this slug.
- [ ] Build (`dotnet build Dataphor.slnx`), then run the targeted set with `DATAPHOR_TEST_MSSQL` set and `sqllocaldb start MSSQLLocalDB` done first: `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~MSSQLStoreContractTests|FullyQualifiedName~MSSQLTextParameterTest|Name~Transaction.Atomicity"`. Name the filters used in the handoff. The three `Transaction.Atomicity.Test*MSSQL*` coverage scripts are the `needs-database-server` entries that exercise a device transaction end to end; `MSSQLStoreContractTests` is there for arm two's effect on the catalog store.
