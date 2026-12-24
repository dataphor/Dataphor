description: When a database throws a transaction away partway through a program and the program handles the error, whatever it writes next is saved permanently by itself, even though the program is told that everything was rolled back. Refuse that work, or give it a defined meaning.
prereq: bug-a-nested-transaction-is-not-reflected-at-the-database
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Schema/Device.cs, src/engine/DAE/Connection/SQLConnection.cs, src/engine/DAE/Connection/SQLCommand.cs, src/engine/Server/Connection/MSSQLConnection.cs
severity: wrong-result
likelihood: unusual
repro: verified
----
Found while researching `bug-a-nested-transaction-is-not-reflected-at-the-database`. Measured on 2026-12-24 against SQL Server LocalDB, on the unmodified build and again with that ticket's prototype and its prerequisite's: neither changes it.

## Reproduction

`A` and `C` are tables on a SQL Server device, and `C` holds one row whose `S` is `'abc'`. SQL Server discards the whole transaction when that conversion fails.

```
begin
	insert table { row { 1 ID } } into A;
	try
		Execute('if Count(MSSQLDevice.C where ToInteger(S) > 0) < 0 then raise Error("unreachable");');
	except on E : Error do var LX : Integer := 1; end;
	insert table { row { 2 ID } } into A;
end;
```

The statement fails with *Transaction failure on device "...". All active transactions have been rolled back.*, and `A` then holds row 2. Half of a transaction the application was told had been rolled back is stored, permanently. The same happens when the failing query is written directly in the block rather than through `Execute`.

## Two causes, one rule missing

- **The engine.** After a device reports a lost transaction, `ServerProcess.EndTransactionalCall` rolls back every level the process holds, including the levels of statements still running. The rest of those statements then runs with no transaction open.
- **The connection.** A SQL Server connection whose transaction has been discarded still accepts statements and commits each by itself. The `NOTE:` on `MSSQLConnection.InternalCommitTransaction` records that a command given the completed transaction object still executes. This should be the path the direct form takes, before any level is rolled back; that attribution is from reading the code.

What is missing is the rule that no more work may be done in a transaction that is already lost. The engine has it for a neighbouring case: `ServerProcess.CheckNotHalfCommitted` refuses all device work, reads included, after a commit that failed partway (error 106213).

## Expected behaviour

Once the transaction a statement runs in has been lost, further device work in that statement is refused with an error naming the failure that lost it, and nothing written after the loss is stored.

A program with implicit transactions off that catches a deadlock, begins a new transaction of its own and tries again must still be able to: nothing outside its own transaction was lost. The prerequisite `bug-a-lost-transaction-is-reported-as-no-transaction` already makes that distinction when deciding what to report.

An error handler that logs to a device table after such a failure will be refused where its write used to be stored, so this needs a migration note, as 106213 did.

## The device corpus depends on this today

Found while implementing `bug-a-lost-transaction-is-reported-as-no-transaction`. The device-coverage corpus's `TestDevice` operator handles a device error and then writes its result row in the same statement. Where the error lost the transaction, that row is stored only because work after a loss is stored by itself. Once such work is refused, those checks will record nothing, and `DeviceCoverageCorpus.RunEachCheck` fails a run that has an unrecorded check. The runner will have to take the verdict from the error the statement raises instead; the corpus itself is not to be edited.

## A second commit by the client is the same rule

Found while reviewing `bug-a-lost-transaction-is-reported-as-no-transaction`, by reading the code (not reproduced; a live PostgreSQL device would confirm it). A client's own `CommitTransaction()` runs the deferred event handlers. Where a handler's device statement loses the transaction directly (not through `Execute`), the commit now fails with 114112, but the client's transaction levels stay open on the process. `ServerProcess.RunAsTransactionalCall` forgets the pending failure when the client's next commit begins, so a client that ignores the error and commits again commits a transaction the server has already given up, and PostgreSQL answers that by quietly rolling back. A statement does not have this problem, because its end rolls the levels back. Whatever refuses work in a lost transaction should refuse this commit too, and leave the client's rollback working.
