description: A query that failed on a SQL Server database used to break the very next thing the session asked that database to do - and could leave a table behind in the database that Dataphor then thought it had dropped. Both are fixed, and the error that said only "Unable to open cursor." now names what the server returned.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDeviceCursor.cs, libraries/SQLDevice/Source/SQLException.cs, libraries/SQLDevice/Source/SQLException.resx, src/engine/DAE/Connection/ConnectionException.cs, src/engine/DAE/Connection/ConnectionException.resx, src/engine/Server/Connection/MSSQLServerCursor.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/devices-and-connections.md, docs/users-guide/dataphor-service.md, docs/developers-guide/devices.md
repro: verified
----
## What was wrong, measured before and after

A device query the server refuses left its cursor bound to the one connection the device session holds inside a transaction. The next statement on that session had to take that connection back, which meant closing the failed cursor first - and closing it raised, before the new statement reached the server at all. So exactly one statement was destroyed per refused query, and where that statement was the `drop table` of a `finally`, the table stayed in the database while the D4 catalog no longer held it.

Reproduced by hand on 2026-12-12 against SQL Server 2016 LocalDB, driving the engine directly (`dataphor d4 run --in-process` over a copy of `artifacts/layout/debug/Libraries`, a device against `(localdb)\MSSQLLocalDB`), with one D4 operator logging each step. Three probes, each one statement so one transaction:

| probe | before | after |
|---|---|---|
| create, insert, refused select, blameless read of the same table, drop in a `finally` | `[created][inserted][bare-select-raised:…][benign-read-raised:Unable to open cursor.][finally][dropped]` | `[created][inserted][bare-select-raised:…][benign-read-ok][finally][dropped]` |
| the corpus's own shape: the check inside `try … commit;`, the drop in the `finally` | `[created][inserted][script-returned][committed][finally][drop-failed:Unable to open cursor.]` | `[created][inserted][script-returned][committed][finally][dropped]` |
| the same with a conversion failure instead of a division by zero | `[created][inserted][bad-convert-raised:…][finally][drop-failed:A nil was encountered where a value was expected.]` | `[created][inserted][bad-convert-raised:…][finally][drop-failed:Cannot drop the table …, because it does not exist]` |

The third probe's residue is **not** this defect and is not fixed here; see *What is left* below.

## What changed, and why at three sites

The ticket named three sites and asked which carries the fix. All three were changed, and they compose so that nothing swallows an error another site should have reported:

- **`SQLDeviceCursor.FetchNext` (`libraries/SQLDevice/Source/SQLDeviceCursor.cs`) releases the cursor it could not fetch from**, in a new `ReleaseFailedCursor`, before rethrowing the fetch's own error. This is the fix: nothing is left bound to the connection, so the next statement never has to release anything. The release goes through `ReleaseConnection(connection, true)` - the disposing form - which is also what keeps it out of `EnsureStatic`'s path and so out of a re-entry loop. Anything the release itself raises is discarded, which is the one swallow in this change and the only place one belongs: the fetch's error is already being reported.
- **A new field `_failed` and a new error, `SQLException.Codes.CursorFailed` (126127)**, so that a cursor taken out of service cannot be read again. Without it, a later `Next()` would find `_connection` null, re-acquire a connection and *re-run the query*. No caller does that today; the guard is what makes the dead state safe rather than lucky, and it raises rather than quietly reporting end of data.
- **`SQLDeviceCursor.ReleaseConnection` clears its state in a `finally` and tolerates a cursor that has already gone.** This is the "a second failure is impossible" guarantee the ticket asked for, and it is device-independent: a connection class whose `Dispose` raises can now cost one error, not an error on every later statement. Releasing a cursor twice is a no-op instead of a `NullReferenceException` - which was the *Object reference not set to an instance of an object.* face of the symptom.
- **`MSSQLServerCursor` (`src/engine/Server/Connection/MSSQLServerCursor.cs`) does not report a return code it cannot make sense of while it is being torn down**, and always runs `base.Dispose` (which it used to skip, leaking the `MSSQLCommand` every time a fetch had been refused). `CloseAndProcessFetchResult` took a `reportARefusedFetch` parameter: true from `InternalNext`, where a bad return code is the only sign the fetch did not work, false from `Dispose`, where the fetch that was refused has already raised the server's own error.
- **Error 127122's message names the return code**: *Unable to open cursor: the server's cursor procedure returned {0}.* The code is unchanged. An error saying only *Unable to open cursor.* cost this corpus 125 verdicts.

**What the ticket asked for and this does not do**: it asked for the server's own exception as 127122's inner exception "where one is available", and at the one site that still raises it there is none - the server's error, when there is one, has already been raised by the fetch itself, so an inner exception there would either be absent or a copy. The return code is in the message; nothing else was in hand.

## The corpus, re-measured

`LiveDeviceTest`, SQL Server 2016 LocalDB, database emptied at the start, 2026-12-12:

| | before (2026-12-10) | after |
|---|---|---|
| checks that apply | 962 (210 Type, 752 Operator) | 962 (210 Type, 752 Operator) |
| pass | 709 | **895** |
| fail | 253 (5 Type, 248 Operator) | **67** (5 Type, 62 Operator) |
| test tables left in the database | 29 | **0** (verified by `select … from sys.tables`) |

So 186 of the 253 now pass, which matches the ticket's own prediction almost exactly: 73 checks that failed only because an earlier check had left its table behind, and 113 of the 125 whose own statement was destroyed.

**`LiveDeviceTest.KnownFailureFamilies`:** the three cascade patterns are gone (*There is already an object named …*, *An object named … is already defined*, *Unable to open cursor.*). One family was added, `Cannot drop the table '…TestTable', because it does not exist`, 12 checks, pointing at the new backlog ticket below. The kept families still match, with two counts corrected in their comments: *failed to throw on* now matches 14 checks (was 10) and the comparison family 6 (was 5) - checks that were previously poisoned and now report their own verdict. The families match 40 of the 67; the other 27 are the cases `5-bug-mssql-device-operator-coverage-failures` already attributes one by one in its own table, and every one of them is in that table. The fixture's measured paragraphs were rewritten to the new run; **the final tidy-up of that list is still that ticket's**, as its arm two says.

**PostgreSQL is unchanged, measured rather than assumed.** `LivePGSQLDeviceTest`'s corpus reports 936 applicable, 771 pass, 165 fail both with this change and at `7a600cc3` without it, and the failing `DeviceCase` ids are the same 165 in both runs (compared by hand from a worktree built at HEAD). Note that AGENTS.md records 166 for the 2026-12-11 measurement; the difference is not this change - it is 165 at HEAD too.

## Tests added

| test | what it verifies |
|---|---|
| `LiveDeviceTest.ARefusedQueryDoesNotBreakTheNextStatement` | The reproduction. One session, one process, one transaction: a division by zero the server refuses reports the server's own error ("Divide by zero", so not merely *Unable to open cursor.*), the next statement - a plain `Count` of the same table - succeeds, the `drop table` after it succeeds, and `sys.tables` no longer holds the table. Fails on the shipped code at the second step with *Unable to open cursor.* (measured). |
| `LivePGSQLDeviceTest.ARefusedQueryLeavesTheSessionUsable` | The sibling, so that the change to the shared `SQLDevice` cannot regress the PostgreSQL device. Passes with and without the fix - verified by running it in a worktree built at HEAD, not assumed. |

**Why the transaction is load-bearing, and a trap for anyone extending these cases:** with no explicit transaction each statement is its own, and the device session disposes its execute-pool connection at the end of each one - so the statement after a refused query gets a connection with nothing wrong with it and the defect cannot show. The first version of the MSSQL case had no transaction and passed on the shipped code. Both cases carry that in their remarks.

Nothing else was added. The change is not a translation change, so no device golden moved (`MSSQLDeviceTranslationGoldenTests` and `PGSQLDeviceTranslationGoldenTests` pass unchanged), and no coverage script can reach this - every script the coverage runner finds must run on a server that needs no database.

## What is left - and a new ticket

**`tickets/backlog/bug-a-doomed-sql-server-transaction-goes-unnoticed.md`** (new, `severity: corruption`, `repro: verified`). The 12 checks that still fail, and the third probe's residue above, are a different defect that this fix uncovered: SQL Server throws a whole transaction away when a conversion fails, `MSSQLConnection.IsTransactionFailure` cannot tell from the error number and so reports nothing, and the engine carries on inside a transaction that no longer exists. Measured: a statement that writes a row, provokes a conversion error through the device and catches it is reported as *Statement executed successfully*, and the row is not there afterwards - the engine and the database agree it is gone. The site already reads the client's `IsZombied` flag at commit and rollback, where it is too late to tell anyone; the ticket says so. Out of scope here on the ticket's own instruction to keep this to the cursor lifetime.

The other 27 failures are `5-bug-mssql-device-operator-coverage-failures`' and its blocked tickets', unchanged by this.

No tripwires were parked: everything noticed is either fixed here, in that new ticket, or already owned.

## Documentation

- `docs/migration-notes/devices-and-connections.md`: one entry, `Look for` `` `127122`, `Unable to open cursor`, `126127` `` - an application that retried a device statement after a failure can drop the retry (and should: the retry now reaches the server, which for an insert is a second write), and one that matches on the *text* of 127122 has to allow for the return code. `tools/docs-migration-notes/pages.tsv` has its line; `python tools/docs-migration-notes/check_notes.py` reports 313 entries, 0 errors.
- `docs/users-guide/dataphor-service.md`: the "What the device-coverage checks now say" section said 708 pass / 254 fail and that 201 checks reported nothing about the device. This change falsifies that, so it carries the new measurement and the one problem of that kind that is left.
- `docs/developers-guide/devices.md`: one sentence in the connection-multiplexing section, where a reader meets the claim that a released cursor is resumed - a cursor whose fetch was refused is the exception.
- `python tools/docs-size-check/check_size.py` and `python tools/docs-link-check/check_links.py`: clean.

## What review should look at

- **The one deliberate swallow**, in `ReleaseFailedCursor`. The argument is that the fetch's own error is already being reported and the cursor is being abandoned either way. If that argument is wrong, the alternative is to let the release's error replace the server's, which is what the defect did.
- **`ReleaseConnection`'s three nested blocks.** `EnsureStatic` first (it may still buffer the rest of a static cursor), then the cursor and command disposed each in their own `finally`, then the state cleared. The ordering question a reviewer should check: if `EnsureStatic` raises, the cursor and command are still disposed and the state is still cleared, and `EnsureStatic`'s error is what propagates unless a dispose raises too.
- **The new error 126127 and whether it is worth its line.** It guards a state no caller reaches today. The alternative considered was setting `_eOF`, which would make a `Next()` after a refused fetch report end of data - a wrong answer rather than an error.
- **Whether the 12 remaining checks should have been a `fix/` ticket rather than `backlog/`.** They are a verified corruption-class defect and they block 12 corpus verdicts that `5-bug-mssql-device-operator-coverage-failures` has to reconcile; filing them to `backlog/` leaves the queue order to a human, which is the reason for the choice, not a judgement that they can wait.

## Tests run

Build: `dotnet build Dataphor.slnx`, 0 errors, both before and after the last documentation-comment change.

Targeted set, one command, 116 tests, 110 passed and 6 skipped (the two corpus roll-ups, which report as warnings, and the coverage-script fragments), 6 minutes:

```
DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI' \
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' \
dotnet test tests/DAE.Server.Tests --no-build \
  --filter "FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~DeviceTranslationGoldenTests|Name~Transaction" \
  --logger "console;verbosity=normal"
```

That covers `LiveDeviceTest`, `LivePGSQLDeviceTest`, both device-translation golden fixtures and their shared corpus, all four `Transaction.Atomicity.*` coverage scripts (including the three that need the SQL Server) and the engine's own transaction fixtures. No pre-existing failure was met, so `tickets/.pre-existing-error.md` was not written.

The PostgreSQL server was a throwaway `initdb` cluster on port 15432 from the installed PostgreSQL 16 binaries, stopped again afterwards; the SQL Server was `(localdb)\MSSQLLocalDB`. The two probe databases the by-hand reproduction made were dropped; `DataphorDeviceCoverage`, which `LiveDeviceTest` empties at the *start* of a run, was deliberately left as the run's evidence.

**Not run, deliberately:** the whole suite. CI runs it in Debug and Release on every push, and this change touches no build, test-infrastructure, lexer, parser or compiler code. Review runs one ring wider; the obvious neighbours are the rest of `DAE.Server.Tests`' cursor and device fixtures.
