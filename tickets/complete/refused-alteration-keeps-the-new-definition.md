description: When a change to a table is refused part-way and the program catches the error and carries on, the table's definition keeps part of the change. The owner decided to leave that as it is, and the decision is now written down where a reader of the code or the documentation will meet it.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, docs/modernization-plan.md, docs/modernization-plan/known-defects.md, docs/architecture/devices/the-memory-device/altering-a-table.md
difficulty: easy
review: skip
----
Decided by the owner, 2026-12-24 (the date of the commit that recorded the answer; the ticket named nobody): option A, "Change nothing; record the gap as an accepted tradeoff at the site, keeping 3.1's rule that a failed statement is not undone", with the note "Also file a backlog ticket for option B".

## What was done

Comments and documents only; no behaviour changed. The planning stage made the edits, and the implement stage read them through and changed none of them.

- `AlterTableNode.InternalExecute` (`DDLNodes.cs`): an accepted-tradeoff `NOTE:` at the last device call, with the condition for looking at it again (an application seen to hit it).
- `NativeTable.Reconcile`: its `NOTE:` points at the one above instead of calling this an open question.
- The plan's WS2 design notes state the rule. `altering-a-table.md` and K65 in `known-defects.md` record the decision.
- Option B, making the statement undo itself, is `backlog/feat-a-failed-alter-table-undoes-its-own-changes`.

For an application: a program that catches a failed `alter table` should roll the transaction back, which restores both the definition and the storage. Committing instead keeps the changes made before the failure. No migration note was added, because 3.1 did the same; the entry about error 104241 in `docs/migration-notes/d4-language/tables-in-memory.md` already says so.

## Related tickets

The comments describe a refusal that leaves a definition changed. They do not excuse these two defects, which make such refusals more common and have tickets of their own:

- `backlog/bug-replacing-a-tables-only-key-is-refused`: replacing the only key of a table can leave a table with no key, which cannot be read.
- `fix/bug-adding-an-unchecked-key-to-a-table-fails`: adding an unchecked key with `alter table` always fails.

## Validation

- `dotnet build Dataphor.slnx` (Debug): 0 errors.
- The documentation size check, the documentation link check (with the installed set and index coverage) and the path hygiene check.
- No tests were run or added, because no behaviour changed. The kept behaviour itself has no test of its own.

## Review findings

No review pass: the ticket carries `review: skip`. One accepted tradeoff is recorded, at `AlterTableNode.InternalExecute` in `DDLNodes.cs`.
