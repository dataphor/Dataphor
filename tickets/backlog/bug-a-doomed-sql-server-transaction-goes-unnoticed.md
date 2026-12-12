description: When a SQL Server database throws away a transaction because one statement in it failed, Dataphor does not notice: it carries on, tells the application its work was saved, and the work is gone.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/Server/Connection/MSSQLConnection.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs
severity: corruption
likelihood: unusual
tradeoffs: It changes what error an application gets for a whole class of SQL Server errors - a server error that today arrives as itself would arrive as a transaction failure with every active transaction rolled back - and a maintainer may reasonably say that an application that catches a device error and carries on is asking for what it gets, or that the detection is only as good as the one non-public client flag it has to read.
repro: verified
----
## What happens

SQL Server sometimes throws a transaction away because one statement in it failed. A conversion that cannot be made is one such failure. The server rolls the transaction back and keeps answering, so nothing says what has happened unless the client asks - and Dataphor's SQL Server connection class does not ask. The engine goes on believing it has a transaction, lets the application carry on, and at the end reports the statement as successful. The work in it is not there.

Measured on this machine on 2026-12-12 against SQL Server 2016 LocalDB, driving the engine directly (`dataphor d4 run --in-process` over a copy of `artifacts/layout/debug/Libraries`, with a device created against `(localdb)\MSSQLLocalDB`). A table on the device holds one row with the text `abc` in it. Then one statement - so one transaction - writes a second row, asks the device for `ToInteger` of that text, and catches the error the server gives:

```
insert table { row { 2 ID, 'def' S } } into Probe5TestTable;
try
	var LBad : String := ScriptData('Probe5TestTable add { ToInteger(S) Q }');
except on E1 : Error do
	var LSwallowed : Boolean := true;
end;
```

The command-line runner prints `Statement executed successfully`. Afterwards the table holds **one** row, the one that was there before - and both the engine's own `Count` and a `select` straight against the database agree on that. So the row written in that statement was discarded, and nothing told the application.

What makes it ordinary rather than contrived is that the statement does not have to catch anything deliberately: D4's `try … commit;` block, which is how defensive D4 is written, has the same effect, and so does any operator with an error handler in it.

## Why nothing notices

Every device session asks its connection whether a failure was a *transaction* failure, and if it was, the engine rolls back every active transaction and raises `DeviceException` 114112 - which is what stops an application carrying on inside a transaction that is no longer there. `MSSQLConnection.IsTransactionFailure` (`src/engine/Server/Connection/MSSQLConnection.cs`, around line 162) answers that question by looking the server's error number up in a list of numbers known to roll a transaction back. A conversion error is not in the list, and cannot usefully be put in it: whether a severity-16 error dooms the transaction is not a property of the error number.

The comment above that method says so, and says what the original authors decided to do about it: the reliable test is to ask the server `XACT_STATE()` after the failure, and *"we're already chatty enough, so I don't want to do that"*. That was a considered decision, taken before there was any evidence of what it cost. There is evidence now, which is why this is filed rather than left at the site.

**The class already knows how to ask without a round trip.** `IsZombied` in the same file reads `SqlTransaction.IsZombied` - the client's own flag for a transaction the server has doomed - by reflection, and `InternalCommitTransaction` and `InternalRollbackTransaction` consult it before acting: a commit of a doomed transaction quietly does nothing. So the flag is already read at the end, where it is too late to tell anybody, and not at the point where the answer would matter. Whether reading it from `IsTransactionFailure` is sound for every doomed-transaction case is the measurement this ticket owes; it is a lead, not a design.

The second half is the commit. `InternalCommitTransaction` doing nothing for a doomed transaction means the engine's commit *succeeds* over a transaction the server has already rolled back, which is the same shape as the PostgreSQL defect `bug-pgsql-connection-discards-the-error-code` fixed: there, the connection reported nothing, the engine issued `COMMIT` on a doomed transaction, PostgreSQL turned it into a rollback and answered without an error, and the application was told it had committed. A commit that cannot do what it says should say so.

## What should happen instead

Stated as an application would see it: a statement whose failure made the database throw the transaction away must report a transaction failure, so that the engine rolls back and the application cannot go on writing inside a transaction that no longer exists; and a commit must never report success over a transaction the server has already discarded. Both devices would then behave the same way, which is also what makes a D4 application portable between them.

## Where it was met, and what it costs today

`1-bug-a-failed-device-query-breaks-the-next-statement` met it. That ticket fixed the engine's cursor lifetime, and 186 of the device-coverage corpus's 253 failures went with it; 12 did not, and those 12 are this. They are the `To<numeric>(String)` checks whose string cannot convert - `DeviceCase` ids 893, 894, 915, 916, 936, 937, 953, 954, 959, 960, 978 and 979 - and every one of them now records *Cannot drop the table 'ListStringTestTable', because it does not exist or you do not have permission*: the check creates its table, the conversion error dooms the transaction, SQL Server takes the create back with it, and the check's own `finally` then cannot drop a table that is no longer there. So the corpus cannot say whether a single one of its twelve negative conversion checks passes. `LiveDeviceTest.KnownFailureFamilies` records that family against this slug.

Related but not the same: `bug-a-nested-transaction-is-not-reflected-at-the-database` is about a D4 transaction *inside* another one having no existence at the database, and its answer is savepoints. This one has no nesting in it - a single statement's own transaction is doomed and nobody is told - and a savepoint would not help, because SQL Server lets a doomed transaction be rolled back and nothing else.

## What a fix owes

- The reproduction above, as a `LiveDeviceTest` case: a device statement that catches a doomed-transaction error and carries on must not report success, and the row it wrote must not silently vanish.
- A statement of which SQL Server failures this covers and how that was measured, rather than a list of error numbers.
- A migration note on `docs/migration-notes/devices-and-connections.md`: an application that catches a device error and carries on would start getting a transaction-failure error where it used to get the server's own, which is a change it can see.
