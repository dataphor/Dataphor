description: When a program turns off Dataphor's automatic per-statement transactions, the engine abandons the transaction it had already opened for that very statement, so everything the program writes afterwards is thrown away when it disconnects - even when the program opens a transaction of its own and commits it.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Server/ServerProcess.cs, tests/DAE.Server.Tests/LibraryDropTransactionTest.cs, tests/DAE.Server.Tests/ApplicationTransactionTest.cs, tests/DAE.Server.Tests/CliReplTest.cs, tests/DAE.Server.Tests/CoverageScripts.cs, docs/migration-notes/d4-transactions.md, docs/migration-notes/catalog-and-libraries.md, docs/architecture/libraries-and-class-loading.md, docs/modernization-plan.md
repro: verified
----
## The diagnosis in the fix ticket was wrong, and the real one is worse

The fix ticket filed this as a device defect and pointed at `SQLDeviceSession` in `libraries/SQLDevice/Source/SQLDevice.cs`, on the theory that a write reaching a SQL device with no transaction open is sent on a connection nobody commits. That is not what happens. **There is a transaction** - the engine leaves one open behind the program's back - and the site is `ServerProcess.EndTransactionalCall` in `src/engine/DAE/Server/ServerProcess.cs`. The device is innocent: a write that genuinely has no transaction around it is committed correctly today (measured below). The slug is kept so that the thread from the device-coverage work is not lost, but nothing in `libraries/SQLDevice/` is to be changed by this ticket.

## What is actually broken

The engine wraps every statement crossing its interface in a transaction and commits it when the statement succeeds - the Transactional Call Protocol, which `docs/developers-guide/modeling-process-logic.md` states as "If the call succeeds, the implicit transaction is committed." `ServerProcess.BeginTransactionalCall` opens that transaction when `UseImplicitTransactions` is on at the *start* of the statement; `ServerProcess.EndTransactionalCall` commits it only if `UseImplicitTransactions` is still on at the *end* of the statement:

```csharp
if (UseImplicitTransactions)
{
    Exception commitException = null;
    while (_transactions.Count > nestingLevel)
        ...commit, or roll back if the statement failed...
}
```

So the one statement that switches the flag off - `SetUseImplicitTransactions(false);` - opens a transaction and then abandons it. It stays open. The program never began it, cannot see it without asking `TransactionCount()`, and will never commit it, so every row the session writes from then on sits in it, is visible to that session alone, and is rolled back when the process is disposed. There is no error, no warning and no differing row count anywhere along the way.

This is original Dataphor code, not a porting mistake: the same guard is in the 3.x source. What the port added (`engine-at-leave-discards-transaction-work`, commit `797331c3`) was the `ImplicitCallDepth` stamp and a line in the same method's `finally` that *reclassifies* the abandoned transaction as "an ordinary open transaction" - which is how the behaviour came to be written down in three places as though it were intended.

## What was measured

All of it on the built layout at `3e1d7405`, through `artifacts/layout/debug/bin/dataphor.exe d4 run --in-process` over a copied library folder, each statement its own batch. The PostgreSQL arms are against a throwaway PostgreSQL 16.2 cluster on `127.0.0.1:15432`, device class `PostgreSQLDevice.PostgreSQLDevice`, read back with `psql` while nothing else was connected. Measured 2026-12-11.

**The mechanism, with no database server at all.** `SetUseImplicitTransactions(false);` as one batch, then `TransactionCount()` in the next, answers **1**. On an in-memory table, a row written after the switch and then a `RollbackTransaction();` leaves the table holding only the row written *before* the switch - so the later write was inside the abandoned transaction, not outside it.

**Arm 1 - the fix ticket's own case.** `SetUseImplicitTransactions(false);` then an insert into a table on the PostgreSQL device: the session reads back both rows and `TransactionCount()` is 1; `psql` holds only the row that was there before. Reproduced exactly as filed.

**Arm 2 - a write with genuinely no transaction.** The same, with a `RollbackTransaction();` between the switch and the insert so that `TransactionCount()` is 0: the row **is** in PostgreSQL. A device write outside any transaction already commits, which is the "commit it" answer the fix ticket proposed as one of two options. **Nothing is owed in the device code.**

**Arm 3 - the headline, and the reason this is not a documentation ticket.** The documented way for a program to take transaction management into its own hands loses every write:

```
SetUseImplicitTransactions(false);
BeginTransaction();
insert table { row { 9995 ID } } into PT;
CommitTransaction();
```

Every statement reports success. `TransactionCount()` afterwards is **1** - the program's own level was committed and the abandoned one is still there - and the row never reaches PostgreSQL. This is not an exotic "wrote without a transaction" case that documentation could warn about; it is the normal idiom, reporting success and silently discarding the data.

**Arm 4 - the workaround that exists today.** Adding `while TransactionCount() > 0 do CommitTransaction();` after the commit lands everything. `tests/DAE.Server.Tests/CoverageScripts.cs` already carries exactly that loop after a preamble, as a workaround for this defect.

## The correction, and it is proved

Make the end of a statement end the transaction that statement began, whatever the flag now says. One disjunct on the guard, no change to the loop body:

```csharp
// The flag is read at the end of the call, so the statement that switches implicit transactions off used to abandon
// the transaction it had itself begun: it stayed open with nobody to commit it, and every later write on the process
// was rolled back when the process was disposed. A call ends the transaction it began.
bool endsOwnImplicitTransaction =
    (nestingLevel == 0) && (_transactions.Count > 0)
        && (_transactions[0].ImplicitCallDepth == _transactionalCallDepth);

if (UseImplicitTransactions || endsOwnImplicitTransaction)
{
    ...
}
```

`ImplicitCallDepth` is set to `_transactionalCallDepth + 1` by `BeginTransactionalCall` before it increments the depth, and the depth is decremented in `EndTransactionalCall`'s `finally`, *after* this block - so inside the block the stamp of a transaction this call began implicitly equals the current depth. An implicit transaction is only ever begun when `_transactions.Count == 0`, so it is always level 0 and `nestingLevel` is always 0 for the call that began it; the same three conditions are what the existing line in the `finally` already tests.

Verified by patching a `git worktree` at HEAD with exactly the above and rebuilding: `TransactionCount()` after the switch is **0**; arm 1's row reaches PostgreSQL; arm 3's row reaches PostgreSQL. Switching the flag off and then calling `BeginTransaction();` as its own statement still leaves that transaction open across statements, which is the behaviour the switch exists for.

**The one judgement call to make at the site.** The loop commits everything above `nestingLevel`, so a *compound* statement that both switched the flag off and opened a transaction of its own - `begin SetUseImplicitTransactions(false); BeginTransaction(); end;` - would have both levels committed rather than only the abandoned one. You cannot end level 0 without ending what is stacked on it, and committing is what the flag-on path does with the same shape, so commit both and say so in a `NOTE:` at the site. Leaving level 0 open instead is precisely the defect.

## Why this is an implement ticket and not a question for the owner

It changes the observable effect of a D4 operator, which the project's compatibility rule puts behind an explicit ticket - this one - with a migration note. It is not a case for `blocked/`, because the specification is not silent or contradictory: `docs/developers-guide/modeling-process-logic.md` says the implicit transaction of a successful call is committed, and the code fails to do that for exactly one call. The fix makes the code keep the documented contract.

One application shape does get a loud error where it used to work: a program that writes after the switch and then calls `CommitTransaction()` with no `BeginTransaction()` of its own is today committing the abandoned transaction, and will now be told there is no transaction in progress. Its data still lands - the write commits on its own - so the change turns silent reliance into a visible error, which the migration note must say. Nothing inside the product is affected: the only two places that turn implicit transactions off (`LibraryNodes.UpgradeLibrary` via `DefaultUseImplicitTransactions`, and `IntegrationNodes` via `ProcessInfo.UseImplicitTransactions`) set the flag before their session or process starts, so no statement of theirs ever begins an implicit transaction to abandon, and the library upgrade machinery opens its transaction with an explicit `BeginTransaction()`.

## What the fix breaks, measured rather than predicted

Run against the patched worktree: of the five transaction fixtures in `tests/DAE.Server.Tests` (25 cases), exactly three fail, and all three fail on a *premise* they state in their own comments rather than on the behaviour they are testing. Every coverage script that uses a `SetUseImplicitTransactions(false)` preamble still passes (`AsyncExecution`, `DebugBreakpoints`, `DebugStepping`, `LibraryUpgrades`, `SecurityLibrary`), as do `ApplicationTransactions` and `DistributedTransactions`.

- **`LibraryDropTransactionTest.DropIsRefusedInTheTransactionLeftOpenByTurningImplicitTransactionsOff`** - fails on its own first assertion, "The premise of this case: turning implicit transactions off leaves its own transaction open" (expected 1, got 0). The refusal it covers (error 113251, a `DropLibrary` inside a transaction the session opened itself) is unchanged for a `BeginTransaction()`. Open the transaction explicitly, and rewrite the fixture's name, summary and remarks: the "one shape of such a transaction that nobody opens on purpose" no longer exists, so the case becomes the ordinary explicit-transaction one and its remarks should say why it is still C# rather than a coverage script (the coverage harness runs every script as a nested `ExecuteScript`, so a script never gets a top-level call) - or be merged into `LibraryAdministration.d4`'s error section if it now belongs there.
- **`ApplicationTransactionTest.TestLeaveInsideTransactionRefused`** - the second `AssertLeaveRefused` no longer catches, because the extra abandoned level it was counting on is gone. Drop one level from the case: one `CommitTransaction()` and one `AssertLeaveRefused`, and correct the comment that reads "The transaction SetUseImplicitTransactions left open now holds the insert". The refusal (125111) itself is unchanged.
- **`CliReplTest.LeavingWithATransactionOpenRollsItBack`** - the prompt correctly says nothing about an open transaction on leaving, because there is none. Add `BeginTransaction();` as a submission after the switch and correct the comment above it, which currently explains that the switch is what leaves one open.

`tests/DAE.Server.Tests/CoverageScripts.cs`'s `while (process.InTransaction) process.CommitTransaction();` after a preamble becomes a no-op. Keep it as a guard and correct its comment, which states the abandonment as fact.

## Documentation that becomes wrong, with the room left on each page

Four tracked statements describe the abandoned transaction as how the engine behaves. Each needs a correction in the same commit, and three of the four pages are nearly at their word cap, so these have to be replacements that shrink or hold - measure with `python tools/docs-size-check/check_size.py` after editing, and `python tools/docs-migration-notes/check_notes.py` after adding the entry.

- `docs/migration-notes/catalog-and-libraries.md` (**3,717 of 4,000 words**) - the `DropLibrary`/113251 entry calls out three callers, the third being "a session that has called `SetUseImplicitTransactions(false)` keeps the transaction that statement left open"; that caller is gone, so the entry drops to two.
- `docs/migration-notes/d4-transactions.md` (**3,208 of 4,000**) - the `LeaveApplicationTransaction`/125111 entry lists "one left open by `SetUseImplicitTransactions(false)`" among the transactions that make a leave refuse. Same removal. This page is also where the new entry for this change goes.
- `docs/architecture/libraries-and-class-loading.md` (**1,489 of 1,500 - eleven words of headroom**) - the "Library DDL is not transactional" paragraph defines an explicit transaction as including "one the engine began implicitly and then left open because implicit transactions were switched off during that statement". Deleting that clause shrinks the page, which is the only edit it can take.
- `docs/modernization-plan.md`, the `tool-d4-repl` row of WS10 - "`SetUseImplicitTransactions(false);` is what leaves one open, and that is what the case submits". After the fix it takes the switch *and* a `BeginTransaction()`; correct the clause rather than deleting the paragraph, which is otherwise still an accurate record.

The new migration-note entry states the change in both directions - work after the switch is now committed instead of being silently discarded at disconnect, and a `CommitTransaction()` that was relying on the abandoned transaction now reports that there is none - with a `Look for` cell naming `SetUseImplicitTransactions`, `CommitTransaction`, `RollbackTransaction` and `TransactionCount`.

## The reproduction this owes

A new fixture in `tests/DAE.Server.Tests` over `InProcessTestFixture`, with **no database server**: the defect is in the engine and a PostgreSQL-gated case would prove nothing the in-memory one does not while costing another gated pass. (The fix ticket asked for a `DATAPHOR_TEST_PGSQL` case beside `LivePGSQLDeviceTest` on the belief that this was device-specific; arm 2 above disproves that.) `InProcessTestFixture` gives each test its own session and process, which is what this case needs, since it leaves implicit transactions switched off on whatever process it runs on; `IServerProcess.ExecuteScript` runs each statement as its own top-level transactional call, which is what forms the abandoned transaction.

Two assertions carry it. The mechanism: `TransactionCount` is 0 after `SetUseImplicitTransactions(false);`, and 0 again after the whole explicit idiom (switch, `BeginTransaction();`, insert, `CommitTransaction();`) - nothing is left open at either point. The consequence: a row written through that idiom is still there when read from a **second** process on the same server, which is what distinguishes a committed write from one sitting in a transaction. Check that second-process read actually distinguishes the two on the in-memory device before relying on it - the memory device's transaction isolation is a known gap (`debt-memory-device-transaction-isolation` in `backlog/`) - and if it does not isolate, assert the measured rollback shape instead: write after the switch, `RollbackTransaction()`, and the row is gone while one written before the switch remains, which on today's engine is what shows the write was captive.

## Related work this unblocks

`debt-the-device-corpus-loses-the-results-before-its-first-failure` (complete) recorded "switch implicit transactions off" as a lead it rejected, and this defect is why it had to be. The lead becomes usable again - though a corpus run would still want the explicit idiom rather than relying on autocommit. `bug-a-nested-transaction-is-not-reflected-at-the-database` (in `backlog/`) is a different defect at a different site, about an inner transaction level having no existence at the database; it is unaffected by this change and neither ticket blocks the other.

## TODO

- Add the `endsOwnImplicitTransaction` disjunct to the guard in `ServerProcess.EndTransactionalCall`, with the comment above explaining why the flag cannot be read at the end of the call, and a `NOTE:` recording that a compound statement which both switches the flag off and opens its own level has both committed.
- Review the line in the same method's `finally` that resets `ImplicitCallDepth` to 0: it is now reached only if the commit loop itself threw. Keep it as that residual path and say so, and take the "or begun implicitly by a call that ended without ending it" clause of `ServerTransaction.ImplicitCallDepth`'s summary and the matching clause of `ServerProcess.InExplicitTransaction`'s summary down to that one case.
- Add the reproduction fixture described above (`tests/DAE.Server.Tests`, no database server), and check its second-process read really distinguishes committed from captive before relying on it.
- Repair the three failing fixtures - `LibraryDropTransactionTest`, `ApplicationTransactionTest.TestLeaveInsideTransactionRefused`, `CliReplTest.LeavingWithATransactionOpenRollsItBack` - as premise changes, correcting the comments that state the abandonment as fact. Do not weaken what any of them asserts about 113251, 125111 or the prompt's rollback message.
- Correct the comment on the `while (process.InTransaction) process.CommitTransaction();` guard in `tests/DAE.Server.Tests/CoverageScripts.cs`.
- Correct the four tracked statements listed above, add the migration-note entry to `docs/migration-notes/d4-transactions.md` with its `Look for` cell, and run `python tools/docs-size-check/check_size.py` and `python tools/docs-migration-notes/check_notes.py`.
- Build (`dotnet build Dataphor.slnx`), then run the targeted set: `--filter "FullyQualifiedName~LibraryDropTransactionTest|FullyQualifiedName~ApplicationTransactionTest|FullyQualifiedName~CliReplTest|FullyQualifiedName~TransactionBeginTest|FullyQualifiedName~ConnectionTransactionLevelTest"` plus the new fixture, and the coverage scripts that use the preamble: `--filter "Name=Transaction.Atomicity.Run|Name=Transaction.Isolation.Run|Name=ApplicationTransactions|Name=DistributedTransactions|Name=LibraryUpgrades|Name=SecurityLibrary|Name=AsyncExecution|Name=DebugBreakpoints|Name=DebugStepping"` (25 + 10 cases, about 80 s together on the patched worktree). Name the filters in the handoff.
