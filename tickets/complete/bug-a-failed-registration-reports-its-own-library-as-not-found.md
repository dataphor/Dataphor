description: When a library's registration script failed in a particular but ordinary way, the operator was told the library did not exist instead of being shown the error the script raised. The fix came from an outside contributor and has been merged.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Server/ServerPlan.cs, src/engine/DAE/Server/ServerTransaction.cs, tests/DAE.Server.Tests/FailedRegistrationCleanupTest.cs, tests/DAE.Server.Tests/CliLibraryCommandTest.cs
----
# Complete: a failed registration reports the error its script raised

GitHub issue #104, fixed by pull request #105 from an outside contributor, merged into `modernization` on 2026-12-17 with the owner's approval. This work did not go through the ticket pipeline; this file is the board's record of it.

## What landed

A regression from K49 (a held plan recompiled when the catalog changes): a failed registration's rollback took the library's types out of the catalog, then stopping the process recompiled a deferred-check table's held plan over those types, and that failure replaced the script's own error. `ServerExpressionPlan` gained `internal bool IsServerInternal`, `RecompileIfStale` skips a plan marked with it, and `ServerCheckTable.OpenCheckTable` marks its two plans. These plans are prepared in the global context over a session table of fixed shape, so recompiling them has nothing to bring up to date.

## Tests

- `FailedRegistrationCleanupTest.AProcessWhoseRegistrationFailedStopsWithoutRaising`: stopping the process after the failed registration raises nothing.
- `CliLibraryCommandTest.RegisteringALibraryWhoseScriptRaisesReportsWhatTheScriptRaised`: `dataphor library register` shows the script's error.

## Review findings

- **Red/green:** both tests fail without the two marking lines, with exactly `Object "Probe.…" not found`, and pass with them.
- **Other server-internal plans:** the only other places in `ServerTransaction.cs` that prepare in the global context are the check table's create statement (prepared, executed once, unprepared) and `DropCheckTable` (a bare `Plan` that never reaches `RecompileIfStale`). So no other held plan has this exposure.
- **Regression set**, run on the merged tree: `HeldPlanStaleness`, `PreparedPlanRecompile`, `CliLibraryCommandTest`, `SchemaCacheInvalidation`, `LibraryRegistration`, and every `Constraint`, `References`, `ApplicationTransactions` and `Transaction` coverage script. 170 passed, 0 failed, 13 skipped (cases needing a SQL Server, and recorded expected failures). Rerun with pull request #107 merged as well: 167 passed, 0 failed.
- **Migration notes:** none owed; the only visible change is that the real error now shows.
- **Not done:** K49's row in `docs/modernization-plan/known-defects.md` does not yet mention that these two plans are exempt from it.
- **Left out on purpose:** the `finally { StopProcess }` shape that let a cleanup failure replace the real error is still at the CLI and elsewhere, and `throw exception;` still discards a stack. Filed as `debt-a-failure-while-stopping-a-process-replaces-the-error-before-it`.
