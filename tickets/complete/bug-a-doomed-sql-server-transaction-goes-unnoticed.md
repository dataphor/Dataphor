description: When a SQL Server database threw away a transaction because one statement in it failed, Dataphor did not notice: it carried on, told the application its work was saved, and the work was gone. It now notices, rolls the transaction back and says so.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/Server/Connection/MSSQLConnection.cs, src/engine/DAE/Connection/ConnectionException.cs, src/engine/DAE/Connection/ConnectionException.resx, tests/DAE.Server.Tests/LiveDeviceTest.cs, AGENTS.md, docs/users-guide/dataphor-service.md, docs/migration-notes/devices-and-connections.md, docs/modernization-plan/known-defects.md, tickets/blocked/device-corpus-expectations-the-engine-contradicts.md
----
## What landed

SQL Server discards a transaction outright when one statement in it fails in certain ways - a string that will not convert to a number is one - and then keeps answering, so nothing says what has happened unless the client asks. `MSSQLConnection` asked only at the commit and the rollback, where nothing can be told any more, and the commit of a discarded transaction quietly did nothing. An application therefore caught the statement's error, carried on inside a transaction that no longer existed, and was told at the end that its work had been kept.

Two arms at the one site, in `ticket(implement): bug-a-doomed-sql-server-transaction-goes-unnoticed`:

- `IsTransactionFailure(Exception)` now asks the client's own flag for the transaction the failure happened in, after the error-number loop that cannot answer the question. The device then reports a transaction failure at the point of failure, which rolls every open level back and fails the statement.
- `InternalCommitTransaction` raises the new `ConnectionException.Codes.TransactionDoomed` (error 127125) instead of skipping the commit in silence.

One live case is the reproduction - `LiveDeviceTest.ADoomedTransactionIsNotReportedAsSuccessful` - and the change carries a migration-notes entry, defect K54 in the plan's known-defects table, and the counts in `AGENTS.md` and the fixture's own remarks re-measured.

Review added three things: a guard that stops the failure path replacing a real error with a reflection complaint, and two corrections to text the change had made wrong (one in the fixture's remarks, two paragraphs in the user's guide). Everything else below was checked and left alone.

## Review findings

**Read first:** the implement diff, then the handoff. Then the surrounding machinery the handoff reasons about rather than measures - `SQLConnection.WrapException`/`CommitTransaction`/`RollbackTransaction`, `DotNetConnection`'s transaction field, `Schema.Device.WrapException`, `SQLDeviceSession`'s commit and rollback loops and its statement-failure sites, `ServerProcess.InternalCommitTransaction` and the half-commit protocol, `SQLStoreConnection` and `ServerCatalogDeviceSession`'s store-connection release. Build clean (0 errors). Tests below.

### Fixed in this pass

**A failure inside a `catch` block could replace the caller's real error with a complaint about reflection.** `IsZombied` raises a `DataphorException` when it cannot read the flag - the member renamed or dropped by a client release, or a transaction from another client - and that raise is correct at the commit and the rollback, where it *is* the error being reported. It is not correct in `IsTransactionFailure(Exception)`, which `WrapException` calls from inside a `catch`: there, anything it raises replaces the statement failure the caller was reporting. On a client whose flag could not be read, every statement failure made inside a transaction would come back as *The SQL Server device cannot tell whether a transaction has been doomed by the server* with the real SQL error gone - all of them, since the condition is a property of the client assembly rather than of a run. The handoff flags the widening ("worth a reviewer's second look") and keeps the behaviour; this is the second look. The one question - can the flag be read at all? - is now a named predicate, `CanReadIsZombied`, which `IsZombied` uses for its own guard and the failure path uses to answer "not a transaction failure" rather than raise. Nothing is lost by answering so: the next commit or rollback on the connection reads the same flag where its raise is the primary error, every transaction ends in one of the two, and a commit is the common case, so a broken client is still discovered loudly and at once. The predicate also subsumes the implementer's separate `_transaction != null` guard - `null is SqlTransaction` is false - so the two expressions of the same question became one.

**Two pieces of prose the change had made wrong.** The new test's own remarks said the corpus "meets the same defect twelve times over", which contradicts the failure-family comment thirty lines above it that calls those twelve nobody's defect; corrected to say the corpus meets the same *server behaviour*, and what it costs the twelve is their own cleanup. And `docs/users-guide/dataphor-service.md`, which the implement stage did not open, carried two claims this fix falsified: the SQL Server coverage section said SQL Server throws the transaction away "which Dataphor does not notice" (it does now, and that paragraph is also the only place a reader of that section learns the new behaviour), and the PostgreSQL section opened a paragraph with "because it has no equivalent on SQL Server" (SQL Server now has half of it - it loses the transaction on some failures and not others). Both rewritten. The counts in that file (899 pass, 63 fail) were already current.

### Checked and found sound - the handoff's three reasoned gaps

**"Arm two's effect on the catalog store is reasoned, not measured."** Read instead of measured here too, but the gap closes: `SQLStoreConnection.CommitTransaction` decrements its nesting count *before* the commit that can now fail, so a doomed store commit leaves the count at 0 with the database transaction still open - which is exactly the state `ServerCatalogDeviceSession.ReleaseIdleCatalogStoreConnection` was built for, and its comment says so in those words. It disposes such a connection rather than returning it to the pool, so the count never goes negative and no connection is pooled holding the write lock. `StoreHasEndingLevel` then answers false for the level the failed commit already counted down, so the store is not asked to roll back a level it no longer holds. Nothing to change.

**"Raising at the commit is enough to recover."** It is, but not by the route the handoff describes. `SQLDeviceSession.InternalCommitTransaction` rethrows from its catch, so the connection is *not* disposed out of the execute pool there - the loop never reaches the dispose. What cleans up is the rollback: the exception reaches `Device.WrapException`, which sets the process's stop error, and the process rolls back; `SQLDeviceSession.InternalRollbackTransaction` then rolls back each pooled connection (a no-op on the doomed one, which is why that arm's guard is worth keeping) and disposes it. The outcome the handoff claims is the outcome; only the paragraph's mechanism is off, and that paragraph is a comment rather than a contract, so it is left as it stands.

**The engine's half-commit protocol covers arm two's new refusal.** Arm two makes a device refuse a commit, which is new from this cause: where another device session had already committed, the level is now half-committed. That path is already hardened - `ServerProcess.InternalCommitTransaction` records `CommitBegun` in its catch and the three refusals that read it exempt a rollback, so the level can still be rolled back and no device session is left holding it. Nothing leaks.

### Checked and found nothing

**The flag cannot report a transaction that is merely finished.** The risk worth chasing was arm one marking an ordinary failure as a transaction failure because `_transaction` pointed at a completed transaction. It cannot: a successful commit clears the field, `WrapException` asks the question only while `InTransaction`, and the two paths that leave the field stale (the commit arm's raise, the rollback arm's skip) both leave it pointing at a transaction that really is gone, with the next `BeginTransaction` overwriting it. Every device statement-failure site propagates the connection's flag into the device session, so arm one reaches `Device.WrapException` from a statement as well as from a commit.

**No other connection class has this shape.** `OLEDBConnection` carries the same error-number list but no commit guard, so a doomed transaction's `Commit()` raises at the provider - the silence was introduced by the skip this ticket removed, not inherited. PostgreSQL's instance of the same class of defect is `bug-pgsql-connection-discards-the-error-code`, already complete. So there is no class-level invariant left to file for: both members of the class are accounted for, which is why nothing was filed at rungs 1 to 3 of the ladder.

**Documentation.** Every file the change touches was read, and the ones it should have touched were looked for: `docs/reference/error-codes.md` lists prefixes only and 127 is there, so error 127125 owes it nothing; no page under `docs/architecture/` describes device transaction handling (`devices.md` does not mention transactions at all), so none is stale; the migration-notes entry is on the right page and its `Look for` cell is honestly the `nothing literal` form. The only gap was the user's guide, fixed above. All three documentation gates pass: 327 entries on 30 pages and 0 errors; 0 files over the size limit; 4,271 links and 0 errors.

**Tests.** No test cut and none added. The one case the implementer wrote is the reproduction at the lowest layer that shows the behaviour - it needs a real server, which the coverage runner may not require - and its remarks record the trap that makes it worth having: a case asserting on a D4 variable set inside the D4 handler passes on both builds, because the handler catches the error either way, so the assertion has to be in C# on the statement. It asserts what an application sees (the statement raises, the error is the device's transaction failure, the table holds exactly the row that preceded the doomed statement) rather than which arm raised first, which is right: the arms compose, and pinning error 127125 would couple the case to an order the handoff itself did not predict correctly.

### Parked as tripwires

**None new, and that is not for want of looking.** The two conditional concerns here were already parked at their sites by the implement stage and are still accurate: the `NOTE:` paragraph on the commit arm about `_transaction` being left set on the paths that skip the base method (with what was measured about it and what to do if that stops being true), and the `NOTE:` on `_isZombiedProperty` about CI reaching the reflection only while the runner image still has LocalDB. The state where `InTransaction` is true and `_transaction` is already null is named at the call site that has to handle it, and it is unreachable at the commit and the rollback - the device's rollback loop disowns each connection after one attempt, and the store disposes one whose database transaction is still open - so it earns no comment of its own.

### Not filed, and why

Nothing met the filing bar. The one finding worth more than a sentence was fixed in this pass rather than filed; the re-attribution of the twelve-check family, which the handoff honestly flags as its one judgement call, was checked against `CheckDeviceItemFromTable` in `tests/libraries/TestFramework.Coverage.Devices/Documents/Logic.d4` and stands: the operator does run the create, the check and the `finally` drop in one D4 statement, so one transaction, and no device or engine change makes that drop find its table on a server that discards transactions. The ruling ticket is the right owner and the arm appended there carries the measurement.

## What was run

Build first: `dotnet build Dataphor.slnx`, clean, 0 errors.

One ring wider than the implement stage's set, run once, with `sqllocaldb start MSSQLLocalDB` and `DATAPHOR_TEST_MSSQL` set:

```
dotnet test tests/DAE.Server.Tests --no-build --logger "console;verbosity=normal" --filter "FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~MSSQLStoreContractTests|FullyQualifiedName~MSSQLTextParameterTest|FullyQualifiedName~MSSQLVersionMatrixTest|FullyQualifiedName~EngineResourceTest|Name~Transaction.|Name=ApplicationTransactions|Name=DistributedTransactions"
```

**75 tests, 70 passed, 5 skipped, 0 failed, 2 minutes 51 seconds.** That is the implement stage's two sets together with the SQL Server fixtures' neighbours (`MSSQLVersionMatrixTest`, which the implement stage left out) and every transaction coverage script rather than only the three MSSQL ones, because the diff changes when a transaction is reported lost. The five skips are all expected and none is a failure: three `Transaction.Atomicity` fragments, `Transaction.Isolation.Run` (manifest status `known-failure`), and the corpus case, whose roll-up NUnit reports as a warning. The three `Transaction.Atomicity.Test*MSSQL*` scripts, which drive a device transaction end to end, ran and passed.

The corpus re-measured independently in review: **962 applicable device cases, 899 succeeded, 63 failed (5 Type, 58 Operator)**, which is the handoff's figure case for case.

`LivePGSQLDeviceTest` was not run and is not owed: no file in the diff is PostgreSQL's, and the shared base classes are unchanged. The part commands are not owed either - nothing here touches the lexer, parser, compiler or build infrastructure.

Documentation gates after the review's own edits: `check_notes.py` (327 entries, 30 pages, 0 errors), `check_size.py` (0 over the limit), `check_links.py` (4,271 links, 0 errors).

Log: `tickets/.logs/bug-a-doomed-sql-server-transaction-goes-unnoticed.review.test.log`.

## What is still true, and known

- **One client and one server.** Everything measured, in both stages, is `Microsoft.Data.SqlClient` 7.1.2 against SQL Server 2016 LocalDB. The supported minimum is SQL Server 2022 and CI's LocalDB is at most 2019, so nothing here has been exercised against 2022 or 2025.
- **The flag is still read by reflection**, with the caveat its own comment carries. The review's guard means a client release that renamed or dropped the member now fails loudly at the first commit or rollback instead of quietly hiding every statement failure, which is the right place for it to fail, but it is still a run-time discovery rather than a build-time one.
- **Twelve corpus checks still fail**, and will until a human rules on the shape of `CheckDeviceItemFromTable`; that question is the third arm of `tickets/blocked/device-corpus-expectations-the-engine-contradicts`, which now owns 52 of the 63 failures.
- Nested transactions and savepoints (`bug-a-nested-transaction-is-not-reflected-at-the-database`) and the static-cursor half of the connection defect (`bug-freeing-a-connection-destroys-the-statement-that-needed-it`) remain out of scope and unchanged.
