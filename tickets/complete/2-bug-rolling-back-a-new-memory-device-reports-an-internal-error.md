description: When a script created an in-memory storage device and then failed, the user saw an internal error about the rollback instead of the reason the script failed. The rollback now succeeds and the real reason is reported.
files: src/engine/DAE/Server/ServerProcess.cs, tests/DAE.Server.Tests/DeferredDeviceStopTest.cs, docs/architecture/devices/the-memory-device/altering-a-table.md
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
difficulty: easy
repro: verified
----
# Rolling back a transaction that created and used a memory device reports an internal error

## Cause

`ServerProcess.InternalRollbackTransaction` rolls back the device sessions, then the catalog, then calls `AfterCatalogRollback` on each device session it rolled back. Where the transaction created the device, undoing the catalog stops that device, which disposes its sessions; the last step then called a disposed session and threw a `NullReferenceException`.

## Change

The last loop skips a session that is no longer in the process's `DeviceSessions` list, which a disposed session removes itself from. A comment gives the reason. This applies to every device class. The architecture page that describes the call order says so in one clause.

## Tests

Both are in `DeferredDeviceStopTest` rather than in either fixture the ticket suggested, because that fixture is about when a transaction's end stops a device. Both were run without the fix and failed with the errors the ticket records.

| Test | What it verifies |
|---|---|
| `TestFailureAfterCreatingADeviceReportsItsOwnCause` | a script that creates a device, writes to a table in it and raises an error reports *the real cause*, and no message in the chain mentions a rollback |
| `TestRollingBackACreatedDeviceSucceeds` | the same work between `BeginTransaction()` and `RollbackTransaction()` rolls back without an error, and the same device and table can then be created again |

`dotnet build Dataphor.slnx` has no errors. Filters run, all passing with exit code 0: `DeferredDeviceStopTest` (6), `ColumnChangeRollbackTest` (3), `RolledBackDropTest` (5), `CatalogRollbackSnapshotTest` (103), `GeneratedOperatorDropTest` (10), and the coverage script `Name=Orders`, which holds the rolled-back alterations `AfterCatalogRollback` exists for.

## Notes

No migration note and no known-defects entry were added: `AfterCatalogRollback` was added by this port (K66, 2026-12-18), so the defect was never in a release an application has used.

## Review findings

**Outcome:** the fix is correct and no code, test or documentation change was needed. No tickets filed.

### Checked

- **The membership test.** `DeviceSessions.Contains(deviceSession)` binds to the list's own reference test, not to the `Contains(Device)` overload. The process's list drops a session when it is disposed, so membership does mean "not disposed".
- **The skipped work.** For the memory device the skipped call reconciles altered tables and releases storage kept for dropped ones. Both belong to the device that no longer exists. A session-scoped table, whose storage is not held by the device, was run by hand (below).
- **The other rollback path.** `RollbackBegunParticipants`, which undoes a begin that failed part-way, rolls the catalog back last and calls nothing on a device session afterwards, so it does not have this defect.
- **Tests.** Each covers a different outcome: the error reported, and a rollback that succeeds. Neither repeats an existing test, so both stay.
- **Documentation.** `altering-a-table.md` states the exception. `dropping-a-table.md` also mentions the call, and nothing there became wrong. `tools/docs-size-check/check_size.py` reports no page over its limit. Line endings and byte-order marks are preserved.

### The gap the handoff named

The implementer had run only `System.MemoryDevice` at one transaction level. These were run by hand with `dataphor d4 run --in-process`, and all were correct:

| Case | Result |
|---|---|
| `SimpleDevice.SimpleDevice` created, used, then `raise` | only *the real cause* |
| `SimpleDevice.SimpleDevice` created, used, rolled back, then created again | succeeds, one row |
| memory device created in a nested level that is rolled back, then created again in the outer level and committed | succeeds, one row |
| memory device created in the outer level, a nested level rolled back, then the outer level | succeeds; the device can be created again |
| table tagged `Storage.Scope = "Session"`, created, filled and dropped, then rolled back | succeeds; the table can be created again, one row |

They were not added as tests: they take the same path as the two there. A SQL device was not run, because it needs a database server. Its session does not override `AfterCatalogRollback`, so the call does nothing there and could not have failed.

### Found

- **Minor:** none; the change is one condition, and its comment gives the reason.
- **Major:** none; every caller and transaction level checked behaves correctly.
- **Tripwires:** none; the condition depends on nothing that is expected to change.

### Tests run

`dotnet build Dataphor.slnx`: 0 errors. One wider set, run once as four parallel processes, all with exit code 0 (261 passed, 4 skipped):

- `DeferredDeviceStopTest`, `ColumnChangeRollbackTest`, `RolledBackDropTest`, `GeneratedOperatorDropTest`, `DeviceShutdownTest`, `DeviceClassAttribute*`, `DeviceSupportedAlgorithmTest`, `AlteredOperatorTest`: 52 passed
- `CatalogRollbackSnapshotTest`, `PartialCommitTest`, `LostTransactionTest`, `ServerLinkUserRollbackTest`: 153 passed
- `TransactionBeginTest`, `ConnectionTransactionLevelTest`, `LibraryDropTransactionTest`, `PreparedPlanRecompileTest`, `SchemaCacheInvalidationTest`: 26 passed
- cases matching `Transaction.`, and the coverage scripts `Devices`, `SerializationDevices`, `ApplicationTransactions`, `DistributedTransactions`, `Orders` and `DML`: 30 passed, 4 skipped (reported as Skipped by the coverage runner, not failures)
