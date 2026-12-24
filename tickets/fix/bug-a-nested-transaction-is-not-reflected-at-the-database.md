description: A transaction inside another transaction is not a real transaction at the database: Dataphor starts one transaction at the outermost level only, so rolling back an inner transaction either rolls back nothing or, on PostgreSQL, destroys the outer one as well. Reflect inner levels at the database so that rolling one back means what it says.
prereq: bug-pgsql-connection-discards-the-error-code
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, src/engine/DAE/Connection/SQLConnection.cs, src/engine/Server/Connection/MSSQLConnection.cs, libraries/PGSQLConnection/Source/PostgreSQLConnection.cs, src/engine/DAE/Store/SQLStore.cs
severity: wrong-result
likelihood: normal-use
tradeoffs: It is shared code that every SQL device and every SQL-backed catalog store goes through, to fix something that costs nothing visible on SQL Server - a maintainer may reasonably say that the honest failure the prerequisite ticket delivers is enough, that nesting against a SQL device is simply not supported, and that the misleading "No transaction in progress" of the second arm could be answered far more cheaply by reporting the failure that took the level away.
----
**Gardener, 2026-12-24:** In the 4.0 release cut. Required: the second arm (an error handled inside `try ... commit;` on a PostgreSQL device must not be replaced by *No transaction in progress*). Do the savepoint design if it stays contained; if it does not, deliver the honest error, document nesting over a SQL device as unsupported, and put savepoints back in `backlog/`.

## What a reader needs to know first

D4 lets a transaction be started inside another one, and the language says what that means: rolling the inner one back undoes the inner one's work and leaves the outer transaction running. A SQL device does not keep that promise, because it starts a transaction on the database only for the *outermost* level: `SQLDeviceSession.InternalBeginTransaction`, `InternalCommitTransaction` and `InternalRollbackTransaction` in `libraries/SQLDevice/Source/SQLDevice.cs` each act only when `Transactions.Count == 1`. An inner level exists in the engine and nowhere in the database.

On SQL Server that mostly costs nothing an application notices: a statement that fails usually leaves the transaction usable, so an application that catches the error and carries on inside the outer transaction gets away with it. On PostgreSQL it is the opposite: any failed statement leaves the transaction unusable, so there is no inner level to retreat to and the only honest answer is to abandon everything. Once `bug-pgsql-connection-discards-the-error-code` lands, that is exactly what happens - an error inside an inner transaction on a PostgreSQL device rolls back every level the process holds, including the outer transaction the application expected to keep.

## What should happen instead

An inner D4 transaction over a SQL device should be reflected at the database, so that rolling it back undoes the inner work and the outer transaction survives. Both SQL databases in question have the mechanism: a named savepoint, set when the inner level begins, released when it commits, rolled back to when it rolls back. PostgreSQL is the case that needs it, because a `rollback to savepoint` is also what makes an aborted transaction usable again; SQL Server has the same statement and the same semantics.

Expected behaviour, stated as an application would see it: a D4 program that begins a transaction, writes a row, begins a second transaction, writes a second row, provokes an error, rolls the inner transaction back and then commits the outer one should find the first row stored and the second not - on either device, including after the inner failure was a server error.

## Why it is not just the device's problem

The device layer has nowhere to send a savepoint today: `SQLConnection` (`src/engine/DAE/Connection/SQLConnection.cs`) exposes `BeginTransaction`, `CommitTransaction` and `RollbackTransaction` and nothing else, and each connection class implements them with its driver's transaction object. So the capability has to exist on the connection abstraction before the device can use it, which makes this a change in code that every SQL device and every SQL-backed catalog store goes through - and a connection class that cannot support savepoints has to be able to say so rather than silently ignore them.

The same gap is already recognised one layer over: `src/engine/DAE/Store/SQLStore.cs` opens with a note saying the *store* layer logs and replays nested transactions itself "to make up for the lack of savepoint support in the target DBMS". Whoever takes this should read that first and decide whether the two layers should share one answer or stay separate - that decision is part of the work, not a detail of it.

## What it is worth

The case for doing it: a D4 promise the engine makes and a SQL device quietly does not keep, and on PostgreSQL the gap turns an inner failure into the loss of the outer transaction's work.

The case against, honestly: nesting transactions over a SQL device is not something most applications do, the prerequisite ticket already turns silence into a named, diagnosable failure, and the change touches shared code that every device and store rests on. If the answer is "not supported", that is a legitimate answer - but it should be written down where an application developer will meet it (`docs/migration-notes/d4-transactions.md`), not left as a difference between what D4 says and what a device does.

## Second arm (added 2026-12-10 by debt-the-device-corpus-loses-the-results-before-its-first-failure): the application does not even learn what failed

Measured against PostgreSQL 16.2 on a trust-authentication `initdb` cluster. The loss this ticket describes has a second half that is worse than losing the outer transaction's work: the program is told something that is not true about *why*. When the stop-error rollback takes the levels away, the enclosing `try ... commit;` is still running, and its own `commit` then raises **"No transaction in progress for this process."** - so the real error, which the program had already handled, is replaced by a bogus one about the program's own transaction block.

A reproduction in plain D4, no corpus and no test fixture, through `dataphor d4 run --in-process` against a PostgreSQL device named `TestDevice`:

```
SetLibrary('TestFramework.Coverage.Base');
begin
	var LLog : String := '';
	Execute('create table W10Table in TestDevice { I : Integer, key { I } };');
	try
		try
			Execute('insert table { row { -2147483648 I } } into W10Table;');
			Execute('if Count(W10Table where Abs(I) > 0) < 0 then raise Error(''unreachable'');');
			LLog := 'no error';
		except
			on E : Error do
				LLog := 'handled: ' + GetErrorDescription(E).SubString(0, 90);
		end;
	commit;
	raise Error(LLog + ' || enclosing commit succeeded');
end;
```

The statement fails with *No transaction in progress for this process.* and never reaches its own `raise`. With the `try ... commit;` removed and the same error allowed to propagate, the chain the program would have seen is visible: *22003: integer out of range* → *Exceptions occurred while executing SQL command.* → *Transaction failure on device "...". All active transactions have been rolled back.* So the diagnosis exists; what the `try ... commit;` form does is throw it away and substitute a complaint about transaction nesting.

The same experiment with `SQLDevice.SQLExecute` in place of the device query does **not** reproduce it: that route does not go through the device's exception wrapping, so no stop error is set and the `commit` succeeds. The failure has to arrive from a statement the device itself ran, which is why the reproduction creates a table on the device and queries it.

**Where this was met, and how much it costs.** The device-coverage corpus of `TestFramework.Coverage.Devices` holds 145 switched-on checks whose `BeforeScript` calls `NegativeTest` - the corpus's helper for "the server must refuse this statement". Of the 726 operator checks that apply to a PostgreSQL device, **104 record *No transaction in progress for this process.* instead of their real verdict**, every one of them a `NegativeTest` check, measured 2026-12-10 by driving all 936 applicable checks one per statement. `NegativeTest` itself handles the error and returns normally; what raises is the corpus's own enclosing `try ... commit;`. So on a PostgreSQL device the corpus cannot currently say whether a single one of its 104 negative operator checks passes. A savepoint for the inner level, which is what this ticket proposes, makes all 104 report their real outcome.

**`likelihood:` changed here from `unusual` to `normal-use`**, on this evidence. The header was written for a program that deliberately nests transactions and expects the outer one to survive. This arm shows the reachable shape is narrower than that: one `try ... commit;` block - which the D4 parser desugars to `BeginTransaction()`/`CommitTransaction()`, so it is an inner level inside the statement's own implicit transaction - around work that touches a PostgreSQL device, with the error handled. That is ordinary defensive D4, not transaction nesting by design, and every such block on a PostgreSQL device reports the wrong error today.
