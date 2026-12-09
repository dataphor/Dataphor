description: When a statement failed against a PostgreSQL database, PostgreSQL threw the whole transaction away and Dataphor did not notice, so a commit afterwards was reported to the application as a success although the server had kept nothing. The connection class now reports the failure, the engine rolls the transaction back and says so.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLConnection/Source/PostgreSQLConnection.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/devices-and-connections.md, docs/users-guide/dataphor-service.md, tools/docs-migration-notes/pages.tsv
difficulty: medium
----
## What landed

Five files. The change itself is six lines of code; everything else is the record of it.

**`libraries/PGSQLConnection/Source/PostgreSQLConnection.cs`.** The `InternalWrapException` override is gone - it wrapped the driver's exception in a bare `System.Exception` carrying only its message, so `PostgresException.SqlState` never reached anything - and the base class's wrapping, which keeps the driver's exception as the inner exception of the `ConnectionException`, is what runs now. In its place is an `IsTransactionFailure` override returning true for any `Npgsql.PostgresException`. That is the hook `SQLConnection.WrapException` uses to raise `_transactionFailure`, which `SQLDeviceSession` reads and the device turns into `DeviceException` 114112 of severity `Environment` with the engine's stop-error rollback behind it.

The override carries the three measured decisions the ticket asked for in its remarks - why any `PostgresException` rather than a table of SQLSTATE classes, why a `PostgresException` rather than every exception, and why the SQL Server sibling's user-severity mapping for a constraint violation is deliberately not mirrored - plus what the deleted override used to do and why its loss matters. The declined severity mapping also has a one-line `NOTE: accepted tradeoff` in the method body, so the declined finding is greppable with the rest of that set rather than only readable in prose.

**`tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`.** One new case, `ADeviceErrorInsideATransactionRollsItBack`, and `KnownFailureFamilies` rewritten from four entries to one. A private `FindError` walk was added because this fixture derives from no test base (`InProcessTestFixture.FindError` is protected on a base that starts its own server); the copy says so.

**The two documents**, in the same commit as the code, as the project's rules require: the `Errors:` sentences, the `Look for` cell and the advice of the Npgsql entry in `docs/migration-notes/devices-and-connections.md`, edited in place rather than added as an entry because that page had 271 words of headroom; and the paragraph in `docs/users-guide/dataphor-service.md` that said Dataphor does not notice. `tools/docs-migration-notes/pages.tsv` carries the edited entry's new hash key - `check_notes.py` reports an edited entry as an error until it does.

## What was measured, and how to re-measure it

All of it on 2026-12-08 against **PostgreSQL 16.2** started from the installed binaries at `C:\Program Files\PostgreSQL\16` - Docker still does not answer on this machine. Docker is not needed:

```bash
SCR=<your scratchpad>
"/c/Program Files/PostgreSQL/16/bin/initdb.exe" -D "$SCR/pgdata" -U postgres --auth=trust -E UTF8
# pg_ctl start never returns to an agent shell although the server is up in a second: start it detached
# (PowerShell: Start-Process pg_ctl.exe -ArgumentList "-D","$SCR\pgdata","-o",'"-p 15432 -c listen_addresses=127.0.0.1"',"-l","$SCR\pg.log","start" -WindowStyle Hidden)
# then check "$SCR/pg.log" and psql in a separate command.
dotnet build Dataphor.slnx
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~PGSQL" --logger "console;verbosity=normal"
"/c/Program Files/PostgreSQL/16/bin/pg_ctl.exe" -D "$SCR/pgdata" -m fast stop
```

**The filter actually run** was `FullyQualifiedName~PGSQL`, which is wider than the two the ticket asked for and runs them both: the changed fixture `LivePGSQLDeviceTest` (6 cases), the catalog store's `PGSQLStoreContractTests` and `PGSQLStoreEnsureDatabaseTest` (16), `PGSQLDeviceTranslationGoldenTests`, the device's D4 script cases and the no-server registration case. **30 cases: 29 passed, 1 skipped** - the skip is the corpus case, whose recorded-known-failure state is `Assert.Warn`, which VSTest reports as Skipped. Build green (`dotnet build Dataphor.slnx`, 0 errors) before each run. No regression part commands were run; that is review's ring, and the diff touches one connection class, one fixture and two documents.

**The corpus.** `TheDeviceCoverageCorpusRunsAgainstTheServer` runs 1,180 device cases:

| | shipped (HEAD) | with the fix |
|---|---|---|
| failed cases | **62** | **8** |
| which | 70, 706, 707, 786-796, 813-825, 1009-1046 | 786-793, every one the real `42883` time/timestamp failure |
| `25P02: current transaction is aborted` lines | 5 | 0 |
| *An object named "..." is already defined* lines | 106 | 0 |
| the fixture's verdict | **Failed** (see the pre-existing failure below) | Skipped, the recorded known-failure state |

Measured twice with the fix, identical both times.

**The silent commit**, measured by hand in a throwaway `git worktree` at HEAD (removed afterwards) rather than in the tree: a host-held transaction, one row inserted into a device table, a statement the server rejects caught and ignored, then `CommitTransaction`. Shipped, `InTransaction` was still `True`, **the commit reported success**, and the table held **0 rows**. With the fix the engine has already rolled the transaction back and there is nothing to commit.

**The new case fails at HEAD**, which is what makes it a reproduction: the same fixture file compiled into a worktree at HEAD fails it with *the device did not report the transaction as failed*, the chain being `RuntimeException` -> *Exceptions occurred while executing SQL command.* -> `System.Exception` carrying `42883: function no_such_function() does not exist`, and no `DeviceException` 114112 anywhere in it.

## The one test, and what each assertion buys

`ADeviceErrorInsideATransactionRollsItBack` - one case, not three, because the three things measured are one behaviour.

- It creates a table on `TestDevice`, opens a process of its own, begins a transaction at `CursorStability`, inserts one row, then sends `SQLDevice.SQLExecute('TestFramework.Coverage.Base.TestDevice', 'select no_such_function()')` and catches it. That statement is deterministic and names nothing else's bug.
- **`DeviceException.Codes.TransactionFailure` (114112) is in the exception chain** - the assertion that fails without the fix, and the whole point of it.
- **`42883` is somewhere in the chain's text.** Worth knowing what this does *not* buy: the flattening it replaced copied the driver's message, SQLSTATE and all, so the code was in the text before as well. The check guards that the server's own code still reaches an application through the longer chain, which a wrapper could quietly drop; it cannot distinguish the flattened exception from the driver's own, because the test project cannot reference Npgsql (it arrives with the library) and so cannot name `PostgresException` by type. The remarks on the case say this.
- **`process.InTransaction` is false**, so an application is not left holding a transaction the server has thrown away.
- **the table is empty**, read from another session. This is the data-loss claim stated as a fact rather than as a commit's return value; the case commits nothing itself, because after the fix there is nothing left to commit.

Gated on `TestEnvironment.PGSQLConfigured` like the fixture's others, so it is Inconclusive with a reason where no server is configured - including on CI, which starts the `windows-latest` image's PostgreSQL 14 service and sets the variable, so it does run there.

## Things to weigh, and the gaps

**The `KnownFailureFamilies` rewrite is the part most worth a second reader.** Three entries went and only one was fixed. The 25P02 one was this ticket's own and is genuinely drained. The other two - cases 706/707 (*Next() returned an unexpected row*) and case 70 (the keyless table of Binary) - are **no longer reported rather than fixed**: the corpus records each case's outcome as a row of `DeviceCaseResults`, a table of the corpus library stored on a device, the whole corpus is one D4 statement so one transaction, and the rollback the fix now performs discards every row written in it - so a case that fails *before* the first server-side failure vanishes from the roll-up. The fixture's remarks say this at length and name where each is still observed. If you think the remarks overclaim or underclaim, that is the paragraph to argue with.

**A pre-existing failure this resolves as a side effect, and the ticket it belongs to.** At HEAD with a server configured, the corpus case already *failed* - not warned - because the binary family's message had changed to *the device does not support comparison for the type "System.Binary" of key column "Binary1"*, exactly as the `NOTE:` above that entry predicted after `bug-binary-comparison-needs-the-mssql-device` landed. That is owned by `bug-a-keyless-table-of-pictures-cannot-be-created-in-a-device` (open in `fix/`), whose body names that entry as the one that has to move to it. Removing the entry here makes the fixture green, so **that ticket's author will find no entry to move** - the fixture's remarks point at the ticket and say why. No `tickets/.pre-existing-error.md` was written: the root cause is already on the board and the fixture's own comment predicted the message.

**A family that did not reproduce on this server.** "System.UserID compared sensitively" (two cases) was recorded against PostgreSQL 18.7 in a container on 2026-11-26 and failed in neither run here. This cluster's `initdb` locale is `English_United States.1252`; a collation difference between the two clusters is the obvious candidate and **was not measured**. The remarks call the family real and server-dependent rather than fixed, and pin nothing. A reviewer with a different server could settle it.

**One version only.** Everything here is PostgreSQL 16.2. The device is recorded as behaving identically on 13 through 18, and nothing in this change is version-dependent in any way that was reasoned about, but it was not re-measured on another version.

**Out of scope, as the ticket directed.** The engine's half - a nested D4 transaction is not reflected at the database at all, so there is nothing to roll back to and no savepoint is ever emitted - is `bug-a-nested-transaction-is-not-reflected-at-the-database` in `backlog/`, and nothing here touches `libraries/SQLDevice`. The corpus's result recording was not moved or worked around. PostgreSQL's redacted `DETAIL` line is mentioned nowhere, by the ticket's instruction.

## Validation checklist for this review

- `dotnet build Dataphor.slnx` - green.
- `--filter "FullyQualifiedName~PGSQL"` with a cluster of your own: 30 cases, 29 passed, 1 skipped (the corpus). The roll-up should name cases 786 to 793 and nothing else.
- `python tools/docs-migration-notes/check_notes.py` - 287 entries on 24 pages, 0 errors.
- `python tools/docs-size-check/check_size.py` - 48 files, 0 over the limit (the Npgsql page is 3,860 of 4,000 words now, up from 3,729).
- `python tools/docs-link-check/check_links.py docs` - 0 errors.
- Source hygiene: `PostgreSQLConnection.cs` keeps tabs, CRLF and no byte-order mark; `LivePGSQLDeviceTest.cs` keeps tabs, CRLF and its byte-order mark. Both were patched through Python with explicit newline handling for that reason.
