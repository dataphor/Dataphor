description: While a form is editing data, rows of a SQL Server or PostgreSQL table whose key has a column with no value are missing, so they cannot be seen, changed or deleted there, and nothing says so.
prereq: bug-a-change-to-a-device-row-whose-key-has-a-nil-does-nothing
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/TableNodes.cs, src/engine/DAE/Device.ApplicationTransaction/ApplicationTransaction.cs, src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections.md
difficulty: medium
repro: verified
severity: wrong-result
likelihood: normal-use
----
# An application transaction does not load a row whose key has a nil in it

An application transaction is the private copy of the data that a form edits before it is accepted. The engine fills it as it goes: each row a query reads is copied from the real table by its key. A row whose key has a nil is not copied, so inside the transaction it does not exist.

## Measured

2026-12-25, the same on SQL Server 2016 LocalDB and PostgreSQL 16. The table has `key { A, B }`, `B` nilable, and holds `(1, 1, 1)`, `(1, nil, 2)` and `(2, nil, 3)`.

| Inside an application transaction | In-memory table | Device table |
|---|---|---|
| reading the table | three rows | `(1, 1, 1)` only |
| `update T set { V := V + 40 }`, then commit | all three change | only `(1, 1)` changes |
| `delete T where A = 1`, then commit | (not run) | `(1, nil, 2)` is left |
| a cursor over `T where A = 2` | (not run) | empty |

The device correction in the `prereq:` ticket alone does not change this table. The two together make every line right.

## Cause

`BaseTableVarNode.EnsureJoinATNode` in `TableNodes.cs` compiles the copying statement, with the condition from `Compiler.BuildKeyEqualExpression`, a plain `column = value`. A device sends that to the database, where nothing equals null. An in-memory table finds the row, apparently because it seeks in its key, where nil is a value like any other.

## The correction

In both conditions of `EnsureJoinATNode`, use `Compiler.BuildRowEqualExpression(plan, String.Empty, "ATRow", key.Columns, isNilable)`, with `isNilable` filled from `key.Columns[index].IsNilable`. The key constraint is already built this way (`definition.OnInsertExpression`, about line 4215 of `Compiler.cs`). Only a nilable column gets the longer condition, so a table whose key cannot be nil keeps its statement. This was tried and corrects every line of the table.

`HasDeletedRowNode` and `HasRowNode` in `ApplicationTransaction.cs` (about lines 1793 and 1818) use the plain comparison too, over the transaction's own in-memory tables. They were not tested by themselves. If one of them misses a nil, a row deleted inside the transaction could come back on the next read. Check that, and give them the same condition if they do or if it is simply safer.

Cost was not measurable: the transaction's copy of a table holds at most 100 rows by default, and reading 100 took the same time with either condition.

Other callers of `BuildKeyEqualExpression` were not examined. Those for references and joins are meant not to match a nil; do not change them here.

## TODO

- Correct `EnsureJoinATNode`; check the two nodes in `ApplicationTransaction.cs`.
- Add a case to each live device fixture, sharing the probe the `prereq:` ticket adds: inside an application transaction, read, update, delete, and give the key column a value, then commit and compare with an in-memory table. Include a delete followed by a read in the same transaction.
- See it fail without the correction.
- Run by `--filter`: the new cases, `ApplicationTransactionTest`, and the coverage script `ApplicationTransactions`.
- Add a K row to `known-defects.md` and a migration note; see the `prereq:` ticket for which pages have room.
