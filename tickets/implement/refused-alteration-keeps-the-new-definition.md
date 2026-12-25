description: When a change to a table is refused part-way and the program catches the error and carries on, the table's definition keeps part of the change. The owner decided to leave that as it is and write it down; the writing down is done, so only a check that nothing broke remains.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, docs/modernization-plan.md, docs/modernization-plan/known-defects.md, docs/architecture/devices/the-memory-device/altering-a-table.md
difficulty: easy
review: skip
----
Decided by the owner, 2026-12-24 (the date of the commit that recorded the answer; the ticket named nobody): option A, "Change nothing; record the gap as an accepted tradeoff at the site, keeping 3.1's rule that a failed statement is not undone", with the note "Also file a backlog ticket for option B".

## Nothing is left to build

The planning stage applied the whole answer. It changed comments and documents only, no behaviour:

- `AlterTableNode.InternalExecute` (`DDLNodes.cs`): an accepted-tradeoff `NOTE:` at the last device call, with the condition for looking at it again.
- `NativeTable.Reconcile`: its `NOTE:` no longer calls this an open question and points at the one above.
- The plan's WS2 design notes: a line stating the rule.
- `altering-a-table.md` and K65 in `known-defects.md`: "open question" and "blocked question" replaced by the decision.
- `backlog/feat-a-failed-alter-table-undoes-its-own-changes`: option B.

No migration note is needed. The entry about error 104241 in `docs/migration-notes/d4-language/tables-in-memory.md` already says that an application which catches the error and commits keeps the altered definition, as before.

## What was measured on the way

Measured 2026-12-25 through `dataphor d4 run --in-process`, and against SQL Server 2016 LocalDB. The question put to the owner called this gap rare, needing a uniqueness rule the application promised and broke. It is wider than that, and the backlog ticket for option B says so:

- An ordinary, checked key reaches it too. The new key's rows are checked after the old key has left the definition.
- On a table with one key, the result is a table with no key, which cannot be read. That has a fix of its own that needs no undo: `backlog/bug-replacing-a-tables-only-key-is-refused`.
- The guess that SQL Server has the same gap was not borne out. An index it refused cost the whole transaction, and the definition came back.
- Adding an unchecked key with `alter table` always fails, for an unrelated reason: `fix/bug-adding-an-unchecked-key-to-a-table-fails`.

## Edge cases & interactions

- The comments must not be read as covering the two bug tickets above. They describe a refusal that leaves a definition changed, not the two defects that make such refusals common. By inspection.

## TODO

- Build `Dataphor.slnx`. The planning stage built `DAE.csproj` alone, with no errors.
- No test to run: no behaviour changed.
