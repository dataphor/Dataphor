description: When the storage behind a table refuses a change to its uniqueness rules or sort orders, and the program catches the error and carries on, the table's definition keeps the change while the stored data does not, so the two disagree from then on. Deciding whether a failed table change should undo its own definition change is a question about language behaviour, which only the owner can settle.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4
repro: verified
needs: decision
question: When an alter table is refused by the storage after its definition change is applied, and the error is caught, should the definition change be undone?
options:
  - A: Change nothing; record the gap as an accepted tradeoff at the site, keeping 3.1's rule that a failed statement is not undone. → implement
  - B: Make alter table undo its own definition changes when any later step of it fails, on every device. → plan
  - C: Have the in-memory device check that its new trees can be built before the definition changes, so it refuses first. → plan
recommend: A — rare (a caught refusal of a broken unchecked-uniqueness promise), and B changes language behaviour for every device.
if-nothing: Nothing breaks further; the disagreement stays reachable exactly as it is today, with no deadline.
reversible: yes — A adds only a comment; B or C can still be chosen later.
confidence: low — turns on whether statement atomicity for alter table is worth a behaviour change, which is the owner's call.
checked: 2026-12-18
decision: A
decision-note: Also file a backlog ticket for option B.
----
Blocked category: the specification is silent - D4 has no rule for a statement that fails part-way through inside a transaction other than 3.1's behaviour (it is not undone), and changing that for `alter table` is a change to language semantics, which the project rules forbid without a ticket that says so. Unblocked by the owner choosing an option above.

Split out of `bug-rolling-back-an-alteration-leaves-a-memory-table-unreadable`, which fixes the rollback half (the definition restored by a rollback, the in-memory device's trees not). This is the half no rollback reaches.

## What happens

`AlterTableNode.InternalExecute` (`src/engine/DAE/Runtime.Instructions/DDLNodes.cs`) applies an alteration in three calls to the device, and the catalog's own changes between them: the columns, then the dropped keys and orders, then - after the catalog already holds the dropped **and** created keys and orders - the created ones. The in-memory device brings its trees into step in that third call (`NativeTable.Reconcile`), and refuses with error 104241 where the rows break a key the definition now relies on (typically a key tagged `DAE.Enforced = "false"` that two rows share). By then the catalog has changed. A failed statement inside a transaction is not undone in D4, so if the error is caught - by `try ... except`, or by `CheckErrorCode` in a coverage script - and the transaction goes on to commit, the catalog keeps the altered definition while the trees stay as they were.

Measured 2026-12-18 at `3fa15dbe` through `dataphor d4 run --in-process` with no database server: over `create table T4 in System.Temp { A : Byte, B : Byte, C : Byte, key { A }, key { C } tags { DAE.Enforced = "false" }, order { B, A, C } tags { DAE.IsClustered = "true" } }` holding `(1,2,1)` and `(2,1,1)`, inside `BeginTransaction()`, `alter table T4 { drop key { A }, create order { A } }` was refused with 104241 and caught, and `CommitTransaction()` succeeded. `Script('T4')` then showed `key { .C } tags { DAE.Enforced = "false" }`, the clustered order and the new `order { .A asc }` - `key { A }` gone. In that run, reads `order by { A }`, `order by { A, C }` and `Count(T4 where A = 2)` still answered correctly; the review of `bug-a-refused-insert-leaves-a-row-in-another-tree` reported a read `order by { A }` over the same declaration failing with *keeps no access path that can be read in order { A asc, C asc }*, so whether a read fails depends on the form of the read, but the definition disagreeing with the storage does not.

It needs no explicit transaction: the blocks `TestAlterRebuildRefused` and `TestAlterReconcileRefused` in the coverage script `Orders` already reach it through `CheckErrorCode`, and only check the row count afterwards.

**SQL devices, inferred from the code (not run):** `SQLDevice` issues `create index` for the created keys and orders in the same third call (`libraries/SQLDevice/Source/SQLDevice.cs`, around line 1679), after the catalog holds them, so a database that refuses a unique index because of duplicate rows would leave the same disagreement. To confirm, run the same shape against `DATAPHOR_TEST_MSSQL` with rows that break the new key.

## Options

**A - change nothing, record it.** Add an accepted-tradeoff `NOTE:` in `AlterTableNode.InternalExecute` beside the third device call, and adjust the `NOTE:` on `NativeTable.Reconcile`: a device refusal after the definition change leaves the definition altered if the error is caught; the application should roll back. Revisit if an application is seen to hit it. Keeps 3.1 behaviour.

**B - alter table undoes itself on failure.** Wrap the work of `AlterTableNode.InternalExecute` so that a failure undoes the catalog changes it made, for every device. The engine has no statement-level undo today; a nested transaction around the statement is the obvious mechanism, and since `bug-a-nested-transaction-is-not-reflected-at-the-database` (24 December 2026) rolling one back undoes the device's own DDL on SQL Server and PostgreSQL. It does not on a device whose driver has no savepoints, such as ODBC. A change to D4 semantics: it needs a migration note.

**C - the in-memory device refuses before the definition changes.** Have the device test the new trees against the rows before the catalog applies the new keys and orders. `Reconcile` derives the trees from the table variable itself, so this needs either a copy of the table variable with the changes applied, or the trees built from the prospective definition and swapped in afterwards. Covers the in-memory device only; SQL devices keep the gap.

## Rejected

Deriving the trees again later (on the next read, or the next alteration) does not help: the rows still break the promise the altered definition relies on, so the same refusal comes back.
