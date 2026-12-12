description: A query that failed on a SQL Server database used to break the very next thing the session asked that database to do - and could leave a table behind in the database that Dataphor then thought it had dropped. Both are fixed, and the error that said only "Unable to open cursor." now names what the server returned.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDeviceCursor.cs, libraries/SQLDevice/Source/SQLException.cs, libraries/SQLDevice/Source/SQLException.resx, src/engine/DAE/Connection/ConnectionException.cs, src/engine/DAE/Connection/ConnectionException.resx, src/engine/Server/Connection/MSSQLServerCursor.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/devices-and-connections.md, docs/users-guide/dataphor-service.md, docs/developers-guide/devices.md, docs/modernization-plan/known-defects.md
repro: verified
----
## What landed

A device query the server refuses left its cursor bound to the one connection the device session holds inside a transaction. The next statement on that session had to take the connection back, which meant closing the failed cursor first - and closing it raised, before the new statement reached the server at all. So exactly one statement was destroyed per refused query, and where that statement was the `drop table` of a `finally`, the table stayed in the database while the D4 catalog no longer held it.

The implement stage is commit `ticket(implement): bug-a-failed-device-query-breaks-the-next-statement`; the defect is **K53** in [known defects](../../docs/modernization-plan/known-defects.md) (added in review - see the findings below), and the change an application can notice is on [the devices and connections migration notes](../../docs/migration-notes/devices-and-connections.md).

Three sites changed, composing so that nothing swallows an error another site should have reported:

- **`SQLDeviceCursor.FetchNext` releases the cursor it could not fetch from**, in a new `ReleaseFailedCursor`, before rethrowing the fetch's own error. Nothing is left bound to the connection, so the next statement never has to release anything. A new field `_failed` and a new error, `SQLException.Codes.CursorFailed` (126127), stop a cursor taken out of service from being read - and, more to the point, from quietly re-acquiring a connection and re-running its query.
- **`SQLDeviceCursor.ReleaseConnection` clears its state in a `finally` and tolerates a cursor that has already gone**, so releasing one twice is a no-op rather than a `NullReferenceException` - which was the *Object reference not set to an instance of an object.* face of the symptom - and the connection is always handed back whatever the teardown makes of it.
- **`MSSQLServerCursor` always runs `base.Dispose`** (which it used to skip when its teardown raised) and does not report a cursor-procedure return code it cannot make sense of while it is being torn down, the refused fetch having already raised the server's own error. Error 127122's message names that return code now rather than saying only *Unable to open cursor.*

## Measured, re-measured in review

The device-coverage corpus on SQL Server 2016 LocalDB, database emptied at the start of each run. The 2026-12-12 column was produced by the implement stage and reproduced independently in this review, case for case:

| | before (2026-12-10) | after |
|---|---|---|
| checks that apply | 962 (210 Type, 752 Operator) | 962 (210 Type, 752 Operator) |
| pass | 709 | **895** |
| fail | 253 (5 Type, 248 Operator) | **67** (5 Type, 62 Operator) |
| test tables left in the database | 29 | **0** |

PostgreSQL is unchanged and measured rather than assumed: 936 applicable, 771 pass, 165 fail, the same in review as at `7a600cc3` without the change.

Tests: `LiveDeviceTest.ARefusedQueryDoesNotBreakTheNextStatement` is the reproduction (one session, one process, one transaction - the transaction is what makes the defect visible at all, which both cases carry in their remarks); `LivePGSQLDeviceTest.ARefusedQueryLeavesTheSessionUsable` holds the shared `SQLDevice` change to the same behaviour for the other device.

## Review findings

Read the implement diff first, then the handoff. Everything below was read in the code and, where it says measured, run.

**Fixed in this pass (minor).**

- **The comment on `MSSQLServerCursor.Dispose` named the wrong cost.** It said the skipped `base.Dispose` "left an `MSSQLCommand` undisposed", which is not what `base.Dispose` does: `SQLCursor.Dispose` detaches the cursor from its command and from the connection (`SetActiveCursor(null)`) and closes the command, and the `MSSQLCommand` itself is disposed by the device cursor. What skipping it actually cost is a connection left believing it was still reading a cursor that was gone - enough to refuse the next command opened on it with `ConnectionBusy` (127107), since the device's connection string does not turn on multiple active result sets. Corrected at the site; the same wrong description was in the handoff and is corrected here.
- **`ReleaseConnection`'s remark claimed more than the method delivers.** "Every step runs and every piece of state is cleared even when a step raises, which is what makes a second failure impossible" reads as *this method cannot raise*. It can: `EnsureStatic` buffers the rest of a static cursor here and its own fetch can fail. The remark now says which half is guaranteed (the connection always comes back) and names the ticket that owns the other half.
- **`docs/modernization-plan/known-defects.md` had no row for this defect, and by this project's settled practice it owed one.** K49, K50, K51 and K52 were all added by the bug ticket that fixed them, and the review of `bug-a-device-write-with-no-transaction-is-silently-discarded` ruled explicitly that an engine defect found by a bug ticket during the port gets a row - "the preceding ticket's omission of a row is the deviation, not this one". This is the same kind: present in the 3.x source, application-visible, with a migration note. Added as **K53**, with the before and after measurements, the three sites, both reproduction tests and the two things it does not close.
- **Two ticket references carried a sequence prefix** (`1-bug-a-failed-…`), in `LiveDeviceTest`'s remarks and in the new backlog ticket. Sequence numbers are not part of ticket identity and this one disappears when the ticket is archived; both now name the slug.

**Filed (major).** One, and it is the other half of the invariant this ticket set out to establish.

- **`tickets/backlog/bug-freeing-a-connection-destroys-the-statement-that-needed-it.md`** (`severity: corruption`, `likelihood: unusual`, `repro: static`). Taking a connection back from a query that is still reading must never fail the statement that wanted it. That is now true for a *refused* cursor; it is not true for a **static** cursor, which promises resumability and so buffers the rest of its result before the connection goes - and that buffering goes to the database and can fail. The failure comes out of `SQLDeviceSession.RequestConnection`'s cursor switch, which has no handling of its own, and lands on the arriving statement before it has reached the server. Read from the code rather than run, hence `repro: static`; the ticket names the live case that would confirm it. Not fixed here deliberately: the change is a few lines but it moves which statement an error reaches, on a path with no reproduction yet, and this project holds a behaviour change to a test rather than to an argument. The site carries a pointer to it in `ReleaseConnection`'s remark. No open ticket claimed `SQLDeviceCursor`, `RequestConnection` or `EnsureStatic` (checked by grep over every working stage).

**Checked and judged sound, with the reason, rather than filed.**

- **The one deliberate swallow, in `ReleaseFailedCursor`.** Sound: the fetch's own error is already being reported, and `ReleaseConnection`'s own `finally` gives the connection back whatever the release makes of it, so nothing is stuck. The one residue is a browse-pool connection whose commit raises during such a release, which is then left in the pool undisposed until the device session ends - strictly better than before the change, where nothing was released at all, and bounded by the session's own teardown. Not filed.
- **`ReleaseConnection`'s block ordering**, which the handoff asked review to check: if `EnsureStatic` raises, the cursor and command are still disposed and all four pieces of state are still cleared, and `EnsureStatic`'s error propagates - unless a dispose raises too, in which case the teardown's error replaces the more informative one. A double failure inside an already-rare path; not worth a comment in a method that already carries a ten-line remark.
- **Error 126127 earns its line.** It guards a state no caller reaches today, and that is the point: without it a `Next()` after a refused fetch would find `_connection` null, re-acquire a connection and **re-run the query**. The alternative the handoff weighed - setting `_eOF` - would answer end of data, a wrong answer rather than an error.
- **The broad `catch` in `FetchNext` now also marks a cursor failed on a process abort** (`CheckAborted`), which is new. Better, not worse: nothing in the tree catches `ProcessAborted` (106186), so the cursor was abandoned either way, and it is now abandoned without holding the connection.
- **127122 taking a parameter is safe.** One raise site in the whole tree, and it passes the return code; no test or document asserted the old text.
- **The ticket asked for the server's own exception as 127122's inner exception and did not get one.** Confirmed correct: the server's error arrives from `_cursor.Read()` and is raised by the fetch itself, so at the one site that still raises 127122 there is no server exception in hand - an inner exception there would be absent or a copy.
- **Keeping `LivePGSQLDeviceTest.ARefusedQueryLeavesTheSessionUsable`, which passes with and without the fix.** It does not restate the implementation or verify a mock: it pins a contract on the other device that shares the changed code, which is what the fix ticket asked for. Its own remarks are honest that PostgreSQL throws the transaction away and so does not exercise connection reuse inside one.
- **The 12 remaining corpus failures were filed to `backlog/`, not `fix/`.** Left there. `fix/` is the stage the runner drains first, so putting a ticket in it preempts the four `implement/` tickets already queued; that is a human's call, and the ticket carries the `severity`, `likelihood` and `tradeoffs` a human needs to make it.
- **Duplication between the two live device fixtures.** The new case's six script constants and its assertion shape are near-copies across `LiveDeviceTest` and `LivePGSQLDeviceTest`. Declined: these two fixtures are deliberately parallel and already duplicate their library, device and database constants, with only genuinely shared machinery factored out (`DeviceCoverageCorpus`, `CorpusLibrary`); a shared helper would save about thirty lines at the cost of making two fixtures that read standalone stop doing so. `LivePGSQLDeviceTest` is 2,050 lines, which is worth watching, but it was 1,916 before this ticket and splitting it is not this ticket's work.

**Verified rather than taken on trust.**

- Every number in the handoff and in the fixture's rewritten remarks: 962 applicable, 895 pass, 67 fail (5 Type, 62 Operator); the `KnownFailureFamilies` patterns match 12, 14, 3, 6, 2, 1 and 2 of those 67, which is the 40 the fixture claims; the 12 `Cannot drop the table` cases are exactly the `DeviceCase` ids the new backlog ticket lists; and all 27 remaining failures appear in `bug-mssql-device-operator-coverage-failures`' own table.
- Documentation, by reading every page the change touched and the ones it should have: `docs/developers-guide/devices.md`'s connection-multiplexing section is where a reader meets the claim a released cursor is resumed, and the exception is now stated there; `docs/users-guide/dataphor-service.md` carries the new measurement; `docs/architecture/devices.md` does not describe the connection pool, so it owed nothing. `python tools/docs-migration-notes/check_notes.py` (313 entries, 0 errors), `tools/docs-size-check/check_size.py` (0 over) and `tools/docs-link-check/check_links.py` (0 errors) all clean, re-run after the K53 row.
- `docs/reference/error-codes.md` allocates prefixes, not individual codes, so 126127 owes it nothing.

**Nothing parked as a tripwire.** Everything noticed is either fixed above, in the new backlog ticket, in `bug-a-doomed-sql-server-transaction-goes-unnoticed`, or already owned by `bug-mssql-device-operator-coverage-failures`. No accepted-tradeoff `NOTE:` was found at any site the findings touch.

**No test was added or cut in review.** The implementer's two cases are the reproduction and its sibling, at the lowest layer that can show the defect (no coverage script may need a database server), and no defect found in this pass is reproducible without the live case the new ticket asks for.

## Tests run in review

Build: `dotnet build Dataphor.slnx`, 0 errors, before the review's edits and again after them (all three source edits are comments, so nothing was re-run beyond the build).

One ring wider than the implement stage's set, run once, in two commands so neither could reach the runner's idle timeout - about 7 m 25 s in total, **258 tests, 252 passed, 6 skipped, 0 failed**:

```
DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI' \
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' \
dotnet test tests/DAE.Server.Tests --no-build --logger "console;verbosity=normal" --filter \
  "FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~DeviceTranslationGoldenTests"

... --filter "FullyQualifiedName~CursorTest|FullyQualifiedName~DeviceColumnTypeMappingTests|\
FullyQualifiedName~ConnectionTransactionLevelTest|FullyQualifiedName~MemoryDeviceConcurrencyTest|\
FullyQualifiedName~DeferredDeviceStopTest|Name~Transaction|Name~Cursors|Name~CursorLibrary|Name~Browse|Name~Devices"
```

The first is the implement stage's live set (both device corpora and the three translation-golden fixtures); the second is the ring: the engine's own cursor fixture, the device column-type and connection-transaction fixtures, the deferred-device-stop and memory-device-concurrency fixtures, and every coverage script for an engine area the diff touches - `Cursors`, `CursorLibrary`, `Browse`, `Devices`, `SerializationDevices`, `DistributedTransactions`, `ApplicationTransactions` and all four `Transaction.Atomicity.*` including the three that need the SQL Server.

The six skips are all accounted for: the two corpus roll-ups (which report their known failures as warnings), three `Transaction.Atomicity` fragments that only run inside other scripts, and `Transaction.Isolation.Run`, a recorded known failure owned by `debt-memory-device-transaction-isolation`. **No pre-existing failure was met, so `tickets/.pre-existing-error.md` was not written.**

The part commands were deliberately not run: the change touches no build, test-infrastructure, lexer, parser or compiler code, and CI runs the whole suite in Debug and Release on every push.

Servers: `(localdb)\MSSQLLocalDB` for SQL Server, and for PostgreSQL a throwaway `initdb` trust-auth cluster on port 15432 from the installed PostgreSQL 16 binaries, stopped again afterwards. `DataphorDeviceCoverage` holds this review's run, the fixture emptying it at the start rather than the end.
