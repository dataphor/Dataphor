description: When a library's registration script fails in a particular but ordinary way, the operator is told the library does not exist instead of being shown the error the script actually raised, which sends them looking for the wrong problem.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Server/ServerPlan.cs, src/engine/DAE/Server/ServerTransaction.cs, src/engine/DAE/Server/ServerProcess.cs, src/hosts/Cli/LibraryCommands.cs, tests/DAE.Server.Tests/FailedRegistrationCleanupTest.cs, tests/DAE.Server.Tests/CliLibraryCommandTest.cs, docs/modernization-plan/known-defects.md
repro: verified
severity: wrong-result
likelihood: normal-use
tradeoffs: The fix is already written by an outside contributor (pull request #105) and reviewed; the only reason to hold it is that it exempts two plans from the stale-plan rule by a flag rather than by a general rule about which plans that rule applies to.
----
**Reported upstream as GitHub issue #104; the fix is pull request #105**, from an outside contributor, targeting `modernization`. This ticket is the board's record of it and is not meant for the runner while that pull request is open: if the pull request is merged, delete this ticket (or move it to `complete/` with the review below); if it is declined, promote this ticket to `fix/` and the issue's reproduction and root cause stand as written there.

## What goes wrong

A library whose registration script fails after it has inserted a row that a reference has to check at commit, where the referencing column is of a scalar type the same library created, is reported as `Object "<library>" not found`. The error the script raised is lost.

Reproduction (from the issue, verified by the reporter and by the review below): a library with no requisites whose `Register.d4` is

```d4
create type ProbeID like String;
create table ProbeParent { ID : ProbeID, key { ID } };
create table ProbeChild { ID : ProbeID, ParentID : ProbeID, key { ID }, reference ProbeChild_ProbeParent { ParentID } references ProbeParent { ID } };
insert row { ProbeID('P') ID } into ProbeParent;
insert row { ProbeID('C') ID, ProbeID('P') ParentID } into ProbeChild;
raise Error('registration failed on purpose');
```

`dataphor library register` prints `Library "..." could not be registered. Object "..." not found.` instead of `registration failed on purpose`. No database server is needed.

## Cause

A regression from K49 (`bug-a-held-query-plan-keeps-answering-from-a-stale-catalog`, in `docs/modernization-plan/known-defects.md`). The insert leaves a deferred reference check in a session check table (`ServerCheckTable`, in `src/engine/DAE/Server/ServerTransaction.cs`) whose columns carry the library's own type. The failed registration's rollback removes the library from the catalog and advances the catalog's plan-cache timestamp. When the process is then stopped, disposing it clears the deferred checks by opening the check table's own held plan; K49's `ServerExpressionPlan.RecompileIfStale` sees the plan as stale and recompiles it, which fails because the type's library is gone. That exception escapes `ServerProcess.Dispose`, and the CLI stops its process in a `finally` (`LibraryCommands.OnAProcess`), so it replaces the script's error.

The check table's two plans should never be recompiled: they are prepared in the global context over a session table the server created with a fixed shape, and a recompilation happens in the caller's context at the time of use, so it cannot reproduce them and has nothing to bring up to date.

## The fix in pull request #105

`ServerExpressionPlan` gains `internal bool IsServerInternal`; `RecompileIfStale` skips a plan marked with it; `ServerCheckTable.OpenCheckTable` marks its two plans. Two tests: `FailedRegistrationCleanupTest.AProcessWhoseRegistrationFailedStopsWithoutRaising` (engine level) and `CliLibraryCommandTest.RegisteringALibraryWhoseScriptRaisesReportsWhatTheScriptRaised` (through `dataphor library register`). The fixture's remarks name this ticket's slug.

## Not in this fix

The `finally { StopProcess }` shape that let a cleanup failure replace the real error is still there, at the CLI and elsewhere, and so is the `throw exception;` that discards the stack of the cleanup failure. Both are `debt-a-failure-while-stopping-a-process-replaces-the-error-before-it`.
