description: A program that turns off Dataphor's automatic per-statement transactions used to lose everything it wrote afterwards, silently, because the engine left a transaction open that nobody could close; the engine now closes the transaction belonging to that statement, so the writes land.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Server/ServerTransaction.cs, tests/DAE.Server.Tests/ImplicitTransactionSwitchTest.cs, tests/DAE.Server.Tests/LibraryDropTransactionTest.cs, tests/DAE.Server.Tests/ApplicationTransactionTest.cs, tests/DAE.Server.Tests/CliReplTest.cs, tests/DAE.Server.Tests/CoverageScripts.cs, docs/migration-notes/d4-transactions.md, docs/migration-notes/catalog-and-libraries.md, docs/architecture/libraries-and-class-loading.md, docs/modernization-plan.md, docs/modernization-plan/known-defects.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
## What changed

One guard in `ServerProcess.EndTransactionalCall` (`src/engine/DAE/Server/ServerProcess.cs:2428`). The method commits the transaction a statement began only while `UseImplicitTransactions` is still on at the *end* of the call, so the one statement that can turn the flag off during its own call - `SetUseImplicitTransactions(false);` - abandoned the transaction it had itself begun. It stayed open with nobody to commit it, and every row the session wrote afterwards sat in it and was rolled back when the process was disposed, with no error anywhere. A program that then opened and committed a transaction of its own lost that work too, because its commit only collapsed its own level into the abandoned one.

The guard now also fires when the call is ending the implicit transaction it began itself:

```csharp
bool endsOwnImplicitTransaction =
	(nestingLevel == 0) && (_transactions.Count > 0)
		&& (_transactions[0].ImplicitCallDepth == _transactionalCallDepth);

if (UseImplicitTransactions || endsOwnImplicitTransaction)
```

Those are the same three conditions the method's own `finally` block already tested, and the comment above the guard spells out why the stamp comparison identifies a transaction this call began. Nothing else in the method changed; the commit-or-roll-back loop is untouched.

## What a reviewer should check first

**The guard's three conditions, against nesting.** The argument is that `nestingLevel == 0` plus `ImplicitCallDepth == _transactionalCallDepth` can only be true for the outermost call that began the transaction. `BeginTransactionalCall` stamps `_transactionalCallDepth + 1` and then increments the depth; `EndTransactionalCall` decrements it in the `finally`, after this block. Worth re-deriving for a nested call (`ExecuteScript` calling `Execute` per statement), for a call whose session already had an explicit transaction open, and for the `StopError` path that rolls everything back before the block is reached.

**The `NOTE:` at the site is the one judgement call the ticket named.** A compound statement that both switches the flag off and opens a transaction of its own - `begin SetUseImplicitTransactions(false); BeginTransaction(); end;` - has *both* levels committed, because the loop commits everything above `nestingLevel` and level 0 cannot be ended without ending what is stacked on it. The reasoning recorded at the site is that committing is what the flag-on path does with the same shape, and that leaving level 0 open is the defect itself. It is a `NOTE:` rather than a ticket because it is the deliberate consequence, not a deferred concern. **This shape is not covered by a test** - the reviewer may judge it worth one.

**The `finally` line that resets `ImplicitCallDepth` to 0 is now a residual path**, reached only if the commit-or-roll-back block threw and left the transaction in place. It is kept with a comment saying so, and the summaries of `ServerTransaction.ImplicitCallDepth` and `ServerProcess.InExplicitTransaction` were narrowed to that one case. Worth confirming the path is genuinely still reachable (an `InternalPrepareTransaction` throw followed by an `InternalRollbackTransaction` throw) rather than dead - if it is dead, the right change is to remove it, and this handoff is wrong.

## Use cases to exercise

Each is a sequence of *separate* top-level statements through `IServerProcess.ExecuteScript` (or `dataphor d4 repl` submissions) - one batch per line. The behaviour only appears across calls, because a transaction is what one call hands to the next.

**1. The mechanism.** `SetUseImplicitTransactions(false);` then `TransactionCount()` answers **0** (it answered 1). Nothing is left open.

**2. The headline, which is what the defect cost.** `SetUseImplicitTransactions(false);` / `BeginTransaction();` / a write / `CommitTransaction();` - the documented way for a program to take transaction management into its own hands. Every statement reported success before the fix and the write was discarded; it now lands, and `TransactionCount()` is 0 afterwards.

**3. The switch still does what it exists for.** After `SetUseImplicitTransactions(false);`, a standalone `BeginTransaction();` still leaves that transaction open across the statements after it - exercised by both `LibraryDropTransactionTest` and `CliReplTest.LeavingWithATransactionOpenRollsItBack`.

**4. A write with no transaction at all** still commits on its own, as it did before - `SetUseImplicitTransactions(false);` then a write with nothing open. (The fix ticket's premise was that this case was broken; it was not, and nothing in `libraries/SQLDevice/` was touched.)

**5. The one shape that now errors.** A program that writes after the switch and then calls `CommitTransaction()` or `RollbackTransaction()` with **no** `BeginTransaction()` of its own was ending the abandoned transaction, and is now told there is none: error 106117, "No transaction in progress for this process." Its writes still land. This is the compatibility break the migration note carries, and it is **not covered by a test** - a reviewer may want one, or may judge the migration note enough.

**6. Against a real database.** Not re-run in this stage. The fix ticket measured the equivalent arms against PostgreSQL 16.2 on a throwaway cluster and confirmed the corrected guard lands the rows; this stage verified the same shapes on the in-memory device, where the engine-level defect lives. A reviewer with `DATAPHOR_TEST_PGSQL` or `DATAPHOR_TEST_MSSQL` set could widen the device-gated run, but no gated case was added, deliberately - the defect is in `EndTransactionalCall` and a device arm would prove nothing the in-memory one does not.

## Tests

| Test | What it verifies |
|---|---|
| `ImplicitTransactionSwitchTest.WorkCommittedAfterSwitchingImplicitTransactionsOffSurvivesTheProcess` (new) | The reproduction. Two assertions: `TransactionCount` is 0 after the switch and 0 again after the whole explicit idiom, and a row written through that idiom is still readable from another process once the writing process and session are gone. **Both assertions were checked to fail independently** on the unfixed engine - the guard's new disjunct was temporarily `&& false`-ed and the fixture run with each assertion parked in turn: the first reports 1 instead of 0, the second reports the row discarded. |

No other test was added. The ticket's suggestion of a second-process read *while the writer is still alive* was deliberately not taken: it would depend on the memory device's transaction isolation, which is a known gap (`debt-memory-device-transaction-isolation` in `backlog/`, and `Transaction.Isolation.Run` is a `known-failure` against it). Reading after the writer is disposed distinguishes committed from captive without relying on isolation at all - a captive write is rolled back with its process - and it is the symptom the defect actually had.

### The three fixtures repaired as premise changes

All three failed on a premise their own comments stated, not on the behaviour they test. Nothing any of them asserts about 113251, 125111 or the prompt's rollback message was weakened.

- `LibraryDropTransactionTest` - the "transaction nobody opens on purpose" no longer exists, so the case now opens one explicitly (`SetUseImplicitTransactions(false);` then `BeginTransaction();`) and the fixture's summary, remarks, library name and test-method name were rewritten to say what it covers: the shape only a client can make, a transaction spanning separate top-level calls. **A reviewer should weigh whether it still earns its place.** `LibraryAdministration.d4`'s error section already covers the block-scoped explicit transaction with 113251, the message, the nothing-removed check, the displacement of 113104 and 113196, and the drop succeeding after rollback - so what is left here is the top-level-call shape (which the coverage harness cannot produce, it running every script as a nested `ExecuteScript`) and the drop succeeding with implicit transactions off and nothing open. The ticket allowed either keeping it rewritten or merging it into the script; it was kept, which is the more conservative call, and a reviewer who judges it a duplicate of the script's case is entitled to cut it.
- `ApplicationTransactionTest.TestLeaveInsideTransactionRefused` - one abandoned level fewer, so one `CommitTransaction()` and one `AssertLeaveRefused` came out, and the comment that read "The transaction SetUseImplicitTransactions left open now holds the insert" was corrected.
- `CliReplTest.LeavingWithATransactionOpenRollsItBack` - `BeginTransaction();` added as a second submission, and the comment that explained the switch as what leaves a transaction open was corrected. The prompt's "rolls it back" message and the fresh-connection read are unchanged.

### One more comment corrected beyond the ticket's list

`ApplicationTransactionTest.TestCommitOutsideTransaction` set `Process.ProcessInfo.UseImplicitTransactions = false` directly, with a comment saying the operator was avoided because "its own batch's implicit transaction would stay open". That reason is gone, so the case now calls `SetUseImplicitTransactions(false);` like its sibling and the comment is gone with it. The case's own subject - committing an application transaction outside any transaction - is untouched and still passes.

`CoverageScripts.cs`'s `while (process.InTransaction) process.CommitTransaction();` after a preamble is kept as a guard; its comment no longer states the abandonment as fact. It is now a no-op for every preamble in the manifest.

## Tests run, with the filters

Build first, `dotnet build Dataphor.slnx` - 0 errors, warning count unchanged at 203 (all pre-existing).

- `--filter "FullyQualifiedName~LibraryDropTransactionTest|FullyQualifiedName~ApplicationTransactionTest|FullyQualifiedName~CliReplTest|FullyQualifiedName~TransactionBeginTest|FullyQualifiedName~ConnectionTransactionLevelTest|FullyQualifiedName~ImplicitTransactionSwitchTest"` - **26 passed**, 23 s. Before the three repairs, the same filter gave exactly the three failures the ticket predicted and no others.
- `--filter "Name=ApplicationTransactions|Name=DistributedTransactions|Name=LibraryUpgrades|Name=SecurityLibrary|Name=AsyncExecution|Name=DebugBreakpoints|Name=DebugStepping|Name=LibraryAdministration|Name=Transaction.Atomicity.Run|Name=Transaction.Isolation.Run"` - **9 passed, 2 skipped**, 49 s. The two skips are not a gap in this run: `Transaction.Atomicity.Run` is a manifest `fragment` (it runs only inside its composite cases) and `Transaction.Isolation.Run` is a `known-failure` owned by `debt-memory-device-transaction-isolation`, so neither is a standalone case. `LibraryAdministration` was added to the ticket's list because it is the script that covers 113251.
- `--filter "Name=Transaction.Atomicity.TestDAE|Name=Transaction.Atomicity.SetOne|Name=Transactions|Name=NestedTransactions|Name=TransactionsAndCursors"` - **2 passed**, 5 s. Run in place of the two skipped fragments: `Transaction.Atomicity.TestDAE` is the composite that runs `Run` without a database server. The three other names match no case in the manifest, which is worth a reviewer's glance - the transaction coverage that needs no database server may be thinner than the ticket's filter assumed.

No pre-existing failure surfaced, so `tickets/.pre-existing-error.md` was not written.

**Regression testing is review's.** Per the project rules this stage ran targeted tests only. The ring a reviewer should widen to: the rest of `tests/DAE.Server.Tests`'s transaction, application-transaction and rollback fixtures (`CatalogRollbackSnapshotTest`, `PartialCommitTest`, `ServerLinkUserRollbackTest`, `ColumnChangeRollbackTest`, `CatalogStoreConcurrencyTest`), and the CLI fixtures around `CliReplTest`. The guard sits on the path **every** statement crossing the engine's interface takes, so a regression could show up almost anywhere - but the changed branch is reached only by a statement that turns the flag off, which narrows it to the fixtures and scripts that do.

## Documentation

Five tracked statements corrected, one new migration-note entry, and a known-defects row. `python tools/docs-size-check/check_size.py` (0 over the limit), `python tools/docs-migration-notes/check_notes.py` (312 entries, 0 errors) and `python tools/docs-link-check/check_links.py docs` (4,232 links, 0 errors) all pass.

- `docs/migration-notes/catalog-and-libraries.md` - the `DropLibrary`/113251 entry drops its third caller; 3,717 → **3,703** words. Its `Look for` cell traded `SetUseImplicitTransactions`, which is no longer a route to the refusal on its own, for `BeginTransaction`, which is what an affected application contains. **A reviewer should check that trade** - it changes what a grep over an application finds.
- `docs/migration-notes/d4-transactions.md` - the `LeaveApplicationTransaction`/125111 entry drops "one left open by `SetUseImplicitTransactions(false)`" from its list of transactions that make a leave refuse, and the page carries the **new entry** for this change: what is now committed, the 106117 error a `CommitTransaction()` with no `BeginTransaction()` of its own now gets, the compound-statement consequence, and that nothing shipped in the product is affected. `Look for` is `SetUseImplicitTransactions`, `CommitTransaction`, `RollbackTransaction`, `TransactionCount`, `106117`. 3,208 → **3,689** words.
- `docs/architecture/libraries-and-class-loading.md` - the "Library DDL is not transactional" paragraph loses the clause defining an explicit transaction to include one the engine left open. 1,489 → **1,469** words; the page had eleven words of headroom, so a replacement that shrinks it was the only edit it could take.
- `docs/modernization-plan.md`, the `tool-d4-repl` row of WS10 - the clause about what leaves a transaction open across submissions now says it takes the switch *and* a `BeginTransaction()`, which is what the case submits.
- `tools/docs-migration-notes/pages.tsv` - the two edited entries' keys updated, one line added for the new entry.

**One addition the ticket did not ask for, flagged for the reviewer to accept or cut:** a `K52` row in `docs/modernization-plan/known-defects.md`. That register is "the bugs the port has found" and K45-K51 are recent engine defects found by bug tickets, so the convention seemed to call for it - but the ticket completed immediately before this one (`bug-a-decimal-literal-with-an-exponent-fails-to-compile`) added no row, so the convention is not uniform. The row is accurate and self-contained; cutting it costs one line.

## What was not done, and why

- **No `blocked/` question.** The change alters the observable effect of a D4 operator, which the compatibility rule puts behind an explicit ticket with a migration note - this ticket, and the note is written. The specification is not silent: `docs/developers-guide/modeling-process-logic.md` says the implicit transaction of a successful call is committed, and the code failed to do that for exactly one call.
- **Nothing in `libraries/SQLDevice/`.** The fix ticket's diagnosis pointed there; the implement ticket's measurement disproved it and this stage did not revisit it.
- **No new tripwire beyond the one at the site.** The compound-statement shape is the deliberate consequence of the design rather than a condition that might trip later, so it is a `NOTE:` at the guard and no `docs/` bullet was added for it.

## Review findings

- The compound-statement consequence - a single statement that both switches the flag off and opens its own transaction has both levels committed - is parked as a `NOTE:` at the guard in `ServerProcess.EndTransactionalCall`, with the reasoning for choosing that over leaving level 0 open.
