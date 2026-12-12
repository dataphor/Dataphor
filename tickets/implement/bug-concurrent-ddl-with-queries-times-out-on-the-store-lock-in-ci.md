description: A test that has eight sessions create and drop catalog objects at once failed in CI because one session waited more than thirty seconds for its turn at the catalog file and gave up; give it the same longer wait its sister test was already given, for the same recorded reason.
architecture: docs/modernization-plan.md#ws4-catalog-store
files: tests/DAE.Server.Tests/CatalogStoreConcurrencyTest.cs, src/engine/Store.SQLite/SQLiteStore.cs, docs/architecture/catalog-and-store.md, tests/DAE.Server.Tests/ConcurrentDDLTest.cs
repro: verified
difficulty: easy
----
## What failed, and where

`CatalogStoreConcurrencyTest.ConcurrentDDLWithQueriesAndDrops` — 8 sessions x 15 cycles of create table / insert / create view / create operator / evaluate / drop — failed in CI run 48952838685 ("Build and test", **Debug** job only; the Release job of the same run passed), on commit `4dc5d7a5`, 2026-12-12. Confirmed against the run's own log, not only the ticket that reported it:

```
Failed ConcurrentDDLWithQueriesAndDrops [1 m 16 s]
session 7 cycle 3: SQLiteException: database is locked
First failure in full:
RuntimeException: Runtime error: The catalog store is locked by another session's open transaction and did not become available within 30 seconds.
 ---> StoreException: ... (130103)
  ... ServerCatalogDeviceSession.BeginStoreWriteTransaction() at src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs:191
```

Exactly one of the 120 cycles failed — one unlucky session, once. The rest of `DAE.Server.Tests` passed in that run (1,750 passed, 77 skipped). The last green Debug run on the branch was `b32037e8` (run 48941889950).

## Why this is the test's configuration and not a defect in the commit or the engine

Two things to establish: that the failing commit is innocent, and that nothing is actually holding the store's write lock too long.

`4dc5d7a5` touches the SQL Server cursor (`src/engine/Server/Connection/MSSQLServerCursor.cs`), two device/connection exception classes and the live-device tests. The stack above runs through the SQLite catalog store, which that commit does not touch.

The wait itself is the starvation tail that `bug-concurrent-ddl-test-times-out-on-the-store-lock-in-ci` (complete) measured for the sister test `ConcurrentDDLTest.ConcurrentSessionsStoreTheirOwnScripts`: SQLite's busy wait is a sleep-and-retry loop rather than a queue, so under sustained concurrent schema changes one session can be passed over repeatedly and see 130103 with no transaction held long — one 3.8-second wait there was measured to span 100 other acquisitions of the same lock against 15 competitors. That knowledge is already written down in two places this ticket should point at rather than restate: the `NOTE:` at `SQLiteStore.DefaultBusyTimeout` (`src/engine/Store.SQLite/SQLiteStore.cs`) and the 130103 bullet of `docs/architecture/catalog-and-store.md`. The earlier ticket fixed only its own test, by appending `;BusyTimeout=120000` to that instance's catalog store connection string (`ConcurrentDDLTest.cs` line 67); this test still runs on `SQLiteStore.DefaultBusyTimeout` (30 s) and is exposed to the same tail.

The speed difference is what decides whether the tail crosses 30 s, which is why this is a CI-only failure: run on the development machine today, the whole test — server instance, concurrent phase and teardown — takes **9 s** (`dotnet test tests/DAE.Server.Tests --no-build --filter "Name=ConcurrentDDLWithQueriesAndDrops"`, passed), so no single wait here can come near 30 s locally. In CI the same test ran 1 m 16 s, and about 30 s of that is the failing session sitting in the busy wait, putting the work at roughly 5x the local wall time — the same order of slowdown (about 6x) measured for the sister test. Do not expect to reproduce the failure locally; the confirmation that the fix holds is CI's Debug job staying green, as it was for the sister test.

## The change

In `ConcurrentDDLWithQueriesAndDrops`, set the instance's catalog store connection string before `instance.Server.Start()` (line 42 as the file stands), exactly the way the sister test and the three other fixtures that configure a busy timeout already do:

```csharp
instance.Server.CatalogStoreConnectionString = TestServerInstance.CatalogStoreConnectionString + ";BusyTimeout=120000";
```

with a short comment saying what the longer wait is for and sending the reader to where the reason is recorded — the `NOTE:` at `SQLiteStore.DefaultBusyTimeout` and the 130103 bullet in `docs/architecture/catalog-and-store.md` — plus the evidence from this failure (one of 120 cycles, a wait past the 30 s default with nothing held long, on a CI machine several times slower than the development machine). Keep the comment to the mechanism and this run's evidence; the sister test's measurement table belongs where it already is and should not be copied here.

Nothing else changes: no production code, no shared default in `TestServerInstance`, no change to `SQLiteStore.DefaultBusyTimeout`, which is what a deployment serves.

## The other tests in the fixture, surveyed

Only this one test needs it. For the record, so the next reader does not redo the survey:

- `StoreLockWaitReportsStoreLocked` (line 152) and `BusyAtTransactionStartLeavesNoTransaction` (line 411) set `BusyTimeout=1000` **on purpose** — they assert that the wait fails and that it fails quickly. Leave both alone.
- `LongDDLTransactionBlocksOnlyWriters` runs on the default, but its contention is deterministic and single-file: one writer (D) waits for one holder (A), the test asserts D is still waiting after 1 s and completes within 20 s of A's commit, and there is no second competitor to be passed over. No starvation tail to cross 30 s.
- `StoreForcesWriteAheadLog`, `BrowseRollbackRollsBackStore` and `TransactionReadsItsOwnStoreWrites` are single-session (the first does no DDL at all). Not exposed.
- Outside this file, `MemoryDeviceConcurrencyTest` is the other sustained-concurrency fixture: its DDL is single-threaded setup and its concurrent phase is data access against a memory-device table, so it drives no concurrent catalog-store writes. Not exposed.

## What not to do

- Do not loosen what the test asserts. Every exception from a session thread still lands in `failures` and the test still asserts `failures` is empty — a 130103 here after this change is real news.
- Do not reduce the load: `SessionCount` 8 and `CycleCount` 15 stay as they are. The point of the test is the contention.
- Do not raise `SQLiteStore.DefaultBusyTimeout` or change the operator-facing advice for 130103. The engine-side answer to this starvation, if an application is ever seen taking spurious store-lock timeouts, is a fair gate in front of the store write transaction; that is parked as a tripwire at the constant, and the operator advice in `docs/migration-notes.md` was already corrected by the earlier ticket.
- No migration note: this is one test's own connection string, invisible to applications, deployment scripts and C# extensions.
- No new test. The reproduction of this bug **is** `ConcurrentDDLWithQueriesAndDrops`, and the fix is to its own configuration; `StoreLockWaitReportsStoreLocked` already owns the engine's bound on 130103.

## Source hygiene

`tests/DAE.Server.Tests/CatalogStoreConcurrencyTest.cs` is UTF-8 with a byte-order mark, CRLF line endings, tab-indented. Keep all three.

## TODO

- Add the `CatalogStoreConnectionString` assignment with its comment to `ConcurrentDDLWithQueriesAndDrops`, before `instance.Server.Start()`.
- Confirm by reading the diff that the test's load and its `Assert.That(failures, Is.Empty, ...)` are untouched.
- `dotnet build Dataphor.slnx` — 0 errors (203 warnings at this commit, all pre-existing).
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CatalogStoreConcurrencyTest"` — the whole fixture the change is in, including the two tests that time out on purpose, so the shortened-timeout cases are proved still to fail as they should. Expect well under 3 minutes.
- Record in the handoff the filters run, the fixture's wall time, and that the longer timeout is not consumed in the normal case (the test's own `8 sessions x 15 cycles in N ms; 0 failed` line should stay in the single-digit seconds locally).
