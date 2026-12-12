description: A test that has eight sessions create and drop catalog objects at once failed in CI because one session waited more than thirty seconds for its turn at the catalog file and gave up - the same unfair wait its sister test was already given a longer timeout for.
architecture: docs/architecture/catalog-and-store.md
files: tests/DAE.Server.Tests/CatalogStoreConcurrencyTest.cs, tests/DAE.Server.Tests/ConcurrentDDLTest.cs, src/engine/Store.SQLite/SQLiteStore.cs
----
## What failed

CI run 48952838685 (Build and test, **Debug** job only; Release passed) on commit `4dc5d7a5`, `ticket(implement): bug-a-failed-device-query-breaks-the-next-statement`, 2026-12-12:

```
Failed ConcurrentDDLWithQueriesAndDrops [1 m 16 s]
session 7 cycle 3: SQLiteException: database is locked
RuntimeException: The catalog store is locked by another session's open transaction and did not become available within 30 seconds.
  ... SQLiteTransaction.Begin ... ServerCatalogDeviceSession.BeginStoreWriteTransaction() ... DDLNode.InternalBeforeExecute
```

1 failed, 1,750 passed, 77 skipped in `DAE.Server.Tests`. Last green Debug run on the branch: `b32037e8` (run 48941889950).

## Why this is not the commit's fault

`4dc5d7a5` changes the SQL Server cursor (`src/engine/Server/Connection/MSSQLServerCursor.cs`), two device/connection exception classes and the live-device tests. Nothing on the catalog store or the SQLite store path the stack runs through.

## Cause, already measured once

This is the starvation tail `bug-concurrent-ddl-test-times-out-on-the-store-lock-in-ci` (complete) measured for the sister test `ConcurrentDDLTest.ConcurrentSessionsStoreTheirOwnScripts`: SQLite's busy wait is a sleep-and-retry loop, not a queue, so under sustained concurrent DDL one unlucky session can wait past the 30-second `SQLiteStore.DefaultBusyTimeout` with no transaction held long; the CI machine is several times slower than a workstation. That ticket fixed only its own test, by appending `;BusyTimeout=120000` to the catalog store connection string (`ConcurrentDDLTest.cs` line 67). `CatalogStoreConcurrencyTest.ConcurrentDDLWithQueriesAndDrops` (8 sessions x 15 cycles of create table / insert / create view / create operator / evaluate / drop) still runs on the default and is exposed to the same tail.

## Expected fix

Give `ConcurrentDDLWithQueriesAndDrops` the same longer busy timeout, the same way, with a comment pointing at the reason already recorded at `SQLiteStore.DefaultBusyTimeout`. Check whether any other concurrent test in `CatalogStoreConcurrencyTest.cs` drives sustained concurrent DDL on the default timeout and treat it the same; leave the tests that set `BusyTimeout=1000` on purpose (they assert the timeout fires) alone. No production change: the operator-facing advice for 130103 was already corrected by the earlier ticket.

Do not loosen what the test asserts - any exception other than none should still fail it.
