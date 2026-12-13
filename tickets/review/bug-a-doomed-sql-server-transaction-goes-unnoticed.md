description: When a SQL Server database threw away a transaction because one statement in it failed, Dataphor did not notice: it carried on, told the application its work was saved, and the work was gone. It now notices, rolls the transaction back and says so.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/Server/Connection/MSSQLConnection.cs, src/engine/DAE/Connection/ConnectionException.cs, src/engine/DAE/Connection/ConnectionException.resx, tests/DAE.Server.Tests/LiveDeviceTest.cs, AGENTS.md, docs/migration-notes/devices-and-connections.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan/known-defects.md, tickets/blocked/device-corpus-expectations-the-engine-contradicts.md
difficulty: medium
----
## What changed

Two arms at one site, exactly as the fix ticket specified, plus the documentation and the reproduction they owe.

**Arm one - `MSSQLConnection.IsTransactionFailure(Exception)` asks the client's own flag.** The error-number loop is unchanged; after it, the method returns `(_transaction != null) && IsZombied(_transaction)`. The null guard is required rather than defensive, and the reason is at the site: `SQLConnection.WrapException` asks this whenever `InTransaction` is true, and `DotNetConnection.InternalRollbackTransaction` clears `_transaction` in a `finally`, so a `Rollback()` that throws reaches `WrapException` with the field gone and `_inTransaction` not yet false. The measurement that rules out growing the error-number list instead is written in two places: the region comment above the method (the ten failures, the flag agreeing with `XACT_STATE()` in all ten) and a `<remarks>` on `IsTransactionFailure(int)` saying plainly not to add a number to that list, with 245 dooming and 220 not, both severity 16.

**Arm two - `InternalCommitTransaction` raises instead of quietly doing nothing.** The explicit form the ticket preferred: a new `ConnectionException.Codes.TransactionDoomed`, error 127125, message *The server discarded this transaction before the commit reached it: a statement in it failed in a way that dooms the transaction, so none of the work in it was kept.* `docs/reference/error-codes.md` lists prefixes only and 127 is already there, so no documentation is owed for the code.

**The rollback arm's guard is unchanged**, with a comment saying it is belt and braces rather than measured necessity. **The stale `_transaction` field** is a `NOTE:` paragraph in the commit arm's `<remarks>`, saying what was measured about it rather than treating it as work.

## What was measured, and the one prediction that was wrong

**The reproduction, by hand, through the built engine** (`dataphor d4 run --in-process` over a copy of `artifacts/layout/debug/Libraries`, a device against `(localdb)\MSSQLLocalDB`, a table holding one row with `abc`). One statement - a `begin … end` block - inserts a second row, asks the device for `ToInteger` of that text, and catches the error in D4. Before the fix the runner printed *Statement executed successfully* and the row was gone. After it:

```
Transaction failure on device ""MSSQLDevice.DoomDevice"". All active transactions have been rolled back.
  caused by: Exceptions occurred while executing SQL command.
  caused by: The server discarded this transaction before the commit reached it: …
```

and the table holds one row, read both through the device and with `select` straight against the database. Worth knowing: **both arms fire on this path and they compose.** The fix ticket predicted arm one alone. What happens is that the D4 handler swallows the conversion error, the statement's implicit commit then reaches arm two, which raises 127125, and `WrapException` wrapping that is where arm one sets the transaction-failure flag - so the application gets the device's transaction failure with the connection error under it.

**The corpus roll-up: re-measured, and the fix ticket's prediction about it did not hold.** The ticket expected the twelve `To<numeric>(String)` checks to stop recording *Cannot drop the table …* "because the create is no longer silently rolled back under them". That is not what happens: the fix does not stop SQL Server dooming the transaction, so the create really is gone and the drop really cannot find the table. Measured from the fixture (962 apply, 899 pass, 63 fail, 1 m 37 s), the twelve still fail and still record that message as their innermost line - now with the device's transaction failure reported over it, where before they reported the drop's SQL failure alone. The failing set is **identical before and after**, verified by diffing the 63 ids against the pre-fix run recorded in `tickets/.logs/bug-sql-devices-render-a-decimal-with-trailing-zeros.corpus.log`.

So the family entry is kept and its pattern is unchanged; what changed is its comment and **its owner**, and that re-attribution is the one judgement call in this ticket:

- The twelve are no longer anyone's defect. `CheckDeviceItemFromTable` (`tests/libraries/TestFramework.Coverage.Devices/Documents/Logic.d4`) runs create, insert, script and the `finally` drop in one statement and so one transaction; on a server that throws transactions away, that shape cannot work. No device or engine change makes the drop succeed.
- Making them pass means changing the harness operator's shape, which is arm two's question of `tickets/blocked/device-corpus-expectations-the-engine-contradicts` (may this old text be repaired?) asked of the harness instead of a check's data. So the family now names that slug, and **a third arm was appended to that blocked ticket**: the twelve, why they cannot pass, the proposed answer (record them and leave the operator alone), and the recount - 52 of the 63 are now that ticket's.
- The proposal's own evidence includes a measurement that cuts against restructuring: **ten of the same twelve also fail on PostgreSQL** (893, 894, 915, 916, 936, 937, 953, 954, 978, 979, reported as *No transaction in progress for this process*, which `bug-a-nested-transaction-is-not-reflected-at-the-database` owns); only 959 and 960 pass there.

**The counts in the fixture's remarks and in `AGENTS.md` were already stale by one before this ticket** - they said 900 pass / 62 fail, which `bug-sql-devices-render-a-decimal-with-trailing-zeros` superseded with 899 / 63 when it added check 992 and did not update the prose. Both are corrected to the re-measured 899 / 63, with the attribution arithmetic (253 − 186 − 8 + 4 = 63), the ruling split (62 of 63 wait on a ruling: 52 corpus-expectations in three arms, 10 pushdown) and the one remaining work item (`feat-let-a-sql-device-key-a-binary-column`). The `LiveDeviceTest` bullet in `AGENTS.md` also goes from nine cases to ten.

## The test, and what it verifies

One test added, which is the reproduction:

| Test | What it verifies |
|---|---|
| `LiveDeviceTest.ADoomedTransactionIsNotReportedAsSuccessful` | One statement writes a row, asks the device for a conversion the server cannot make, and catches that error in D4. The statement **raises** rather than reporting success, the error is the device's transaction failure (*Transaction failure on device*) rather than the server's own conversion error, and the table afterwards holds exactly the row that was there before - so neither did the doomed statement's row survive, nor did the earlier row go with it. |

**The trap the case is written around, recorded in its remarks**: a case that asserted on a D4 variable set inside the D4 `except` handler would pass on both builds, because the handler catches the error either way. What the fix changes is that `Device.WrapException` sets the process's stop error, so `EndTransactionalCall` rolls every level back and fails the statement. The assertion therefore has to be in C#, on the statement.

No other test is owed. The commit arm's effect on the catalog store is covered by `MSSQLStoreContractTests` only in the sense that those 15 cases still pass - see the gaps below.

## What to run

Build first (`dotnet build Dataphor.slnx`; clean, 0 errors). Then, with `sqllocaldb start MSSQLLocalDB` done and `DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI'`:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LiveDeviceTest|FullyQualifiedName~EngineResourceTest"
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~MSSQLStoreContractTests|FullyQualifiedName~MSSQLTextParameterTest|Name~Transaction.Atomicity"
```

Both ran green here: 13 tests (12 passed, 1 "skipped" - the corpus case, which is NUnit's warning outcome and carries the roll-up) and 37 tests (34 passed, 3 skipped - the three `fragment` coverage scripts). `EngineResourceTest` is in the first set because this ticket edits a `.resx`; it checks resource names rather than codes, and adding a `<data>` entry does not move one. The three `Transaction.Atomicity.Test*MSSQL*` scripts are the `needs-database-server` entries that drive a device transaction end to end, and `MSSQLStoreContractTests` is there for arm two's effect on the catalog store.

The documentation gates also ran clean: `python tools/docs-migration-notes/check_notes.py` (327 entries, 30 pages, 0 errors), `python tools/docs-size-check/check_size.py` (0 over the limit; `devices-and-connections.md` is now 3,083 words of 4,000) and `python tools/docs-link-check/check_links.py` (0 errors).

A reviewer widening this by one ring should take the rest of `LiveDeviceTest`'s neighbours and the transaction coverage scripts - nothing here touches the lexer, parser, compiler or build infrastructure, so the part commands are not owed.

## Gaps, honestly

- **The re-attribution of the twelve-check family is a judgement, not a measurement.** It is defensible - they are not a defect any more and the ruling owner is the natural home - but a reviewer may reasonably decide it belongs somewhere else, or that the appended arm overstates the case against restructuring `CheckDeviceItemFromTable`. The measurement behind it (identical failing sets, the message changing, ten of twelve failing on PostgreSQL too) is in the log files named above and reproducible in one fixture run.
- **One client and one server.** Everything is measured through `Microsoft.Data.SqlClient` 7.1.2 against SQL Server 2016 LocalDB. The supported minimum is SQL Server 2022 and CI's LocalDB is at most 2019, so nothing here - the `IsZombied` reflection included - has been exercised against 2022 or 2025.
- **Arm two's effect on the catalog store is reasoned, not measured.** `src/engine/Store.MSSQL` shares this connection class, and `MSSQLStoreContractTests` passes, but no case in the suite dooms a *store* transaction, so "a doomed store transaction now raises instead of committing silently" is read off the code and the migration note says so.
- **The `IsZombied` reflection is still the mechanism**, with the pre-existing caveat its own comment carries: a client release that renames or drops the member fails at run time on a developer's live run rather than in CI. Arm one widens how often that member is read - every device statement failure inside a transaction now reads it - which makes that caveat matter more than it did, and is worth a reviewer's second look even though nothing new was introduced.
- **No new migration-notes page or split was needed**, and the entry's `Look for` cell is the honest `nothing literal - …` form the fix ticket specified: there is no string an existing application contains. That means an application affected by this change cannot be found by grep, only by reading its error handlers.
- The by-hand probe created and dropped a LocalDB database (`DataphorDoomProbe`); its instance directory and scripts are in the session scratchpad, and nothing was written under `%ProgramData%`.

## Out of scope, unchanged

The rollback guard (left in place, comment added), the stale `_transaction` field (a `NOTE:`), nested transactions and savepoints (`bug-a-nested-transaction-is-not-reflected-at-the-database`, which names the same file and changes different methods), and the static-cursor half of the connection defect (`bug-freeing-a-connection-destroys-the-statement-that-needed-it`).
