description: When a database throws a transaction away and the program handles the error, Dataphor then either complains that no transaction was ever in progress or reports success although nothing was stored. Make it report the failure that actually lost the transaction.
prereq:
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Schema/Device.cs, tests/DAE.Server.Tests/TransactionBeginTest.cs, docs/migration-notes/devices-and-connections/when-a-device-statement-fails.md
difficulty: medium
repro: verified
----
Split out of `bug-a-nested-transaction-is-not-reflected-at-the-database`, whose required part is that an error handled inside `try ... commit;` on a PostgreSQL device must not be replaced by *No transaction in progress*. That ticket stops PostgreSQL losing the transaction in the first place. This one is about what is said when a transaction really is lost, on any device: a deadlock, a dropped connection, a conversion SQL Server dooms the transaction for. It lands first because without it the savepoint change makes twelve SQL Server corpus checks start printing *No transaction in progress*.

## How it goes wrong

`DeviceSession.WrapException` (`src/engine/DAE/Schema/Device.cs`) recognises a lost transaction and sets `ServerProcess.StopError`. `EndTransactionalCall` (`src/engine/DAE/Server/ServerProcess.cs`) sees the flag and rolls back every level the process holds. A "transactional call" is one statement or expression crossing the engine's interface; they nest, because `Execute('...')` inside a D4 block is one inside another. Three things then go wrong, all measured on 2026-12-24 through `dataphor d4 run --in-process`:

- **The real error is replaced.** `try <work> commit;` is parsed into `BeginTransaction()`, the work, `CommitTransaction()` and a handler that calls `RollbackTransaction()`. With the levels gone, that commit or rollback fails `CheckInTransaction` and raises 106117, *No transaction in progress for this process.*
- **The statement reports success with nothing stored.** One statement inserts a row, runs a device query the server refuses, and handles the error. The levels are rolled back at the end of the statement, but its own `exception` is null, so nothing is raised.
- **The flag is wiped.** `BeginTransactionalCall` clears `_stopError` at every nesting depth. If the handler goes on to call `Execute('...')`, the flag is gone before anybody acts on it, and the outer commit goes to a transaction the server has already discarded.

## The change

Prototyped and measured in a scratch copy. With only this change, over the unmodified device libraries, the ticket's reproduction and both silent cases report *Transaction failure on device "...". All active transactions have been rolled back.* → *Exceptions occurred while executing SQL command.* → *22003: integer out of range*.

- Remember the cause. `WrapException` hands the `DeviceException` it builds to the process along with the flag (an internal `SetStopError(Exception)`). Keep the public `StopError` property: extensions can set it.
- In `EndTransactionalCall`, when the stop error rolls back at least one level, record that exception as the reason the transaction was lost. Then clear `_stopError`, before the commit loop.
- In `BeginTransactionalCall`, clear the flag, its cause and the recorded reason only when `_transactionalCallDepth` is 0.
- `CheckInTransaction` raises the recorded reason where there is one, and 106117 otherwise.
- At the end of the outermost call, if the call itself did not fail, a reason is recorded, and the call had a transaction when it began (its own implicit one or the client's), raise the reason.
- `InternalBeginTransaction` at level 0 clears the recorded reason, except inside an outermost call that had a transaction when it began. That exception matters: a nested call begins a new implicit transaction once the levels are gone, and clearing there makes the outer statement report success again. The clearing itself matters for a program with implicit transactions off that catches a deadlock and retries its own `BeginTransaction()`: the retry must be able to succeed.

No error code is new. An application that saw 106117 here sees 114112, the device's transaction failure, with the server's error under it. A commit or rollback with no transaction behind it still raises 106117.

## Out of scope

Work a statement does *after* the loss is still stored on its own, outside any transaction. That is `bug-work-after-a-lost-transaction-is-stored-on-its-own`.

## TODO

- Make the change in `ServerProcess.cs` and `Device.cs` (both CRLF, tabs, no byte-order mark).
- Add a fixture needing no database server, on the pattern of `TransactionBeginTest`: a memory device whose session can fail a statement and answer true from `IsTransactionFailure`. Cases: handled inside `try ... commit;` reports 114112 and not 106117; handled in a plain statement raises rather than succeeding; the same with an `Execute` after the handler; a retry of the program's own `BeginTransaction()` with implicit transactions off succeeds; a commit with nothing begun still raises 106117.
- Add the migration note to `when-a-device-statement-fails.md`, with `106117` and `114112` in its `Look for` cell. `d4-transactions.md` measured 3,956 words of its 4,000 limit, so it has no room. Run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Run the new fixture with `TransactionBeginTest`, `PartialCommitTest`, `ConnectionTransactionLevelTest`, `ImplicitTransactionSwitchTest` and `ApplicationTransactionTest`, by name in one `--filter`.
