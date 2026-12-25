description: When a change to a table fails part-way and the program catches the error and carries on, some of the change stays in place, so the table's definition can disagree with its stored data. A failed change to a table would instead leave the table exactly as it was.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, libraries/SQLDevice/Source/SQLDevice.cs
difficulty: hard
tradeoffs: It changes what a caught error leaves behind in D4, on every device, for one kind of statement only, and the owner chose in December 2026 to keep the 3.1 behaviour; rolling the transaction back already restores everything, and fixing the key-replacement defect separately removes the worst case.
----
Filed at the owner's request with the decision on `refused-alteration-keeps-the-new-definition`. That decision keeps today's behaviour for now. This ticket holds the alternative. Doing it is a deliberate change to D4 behaviour and needs a migration note.

## What happens today

`alter table` makes its changes in steps: columns, then dropped keys and orders, then created ones, then references and constraints. If a step fails, the steps before it stay. An uncaught error rolls the transaction back and everything returns. If the program catches the error and the transaction commits, the earlier steps are kept.

Measured 2026-12-25 with `dataphor d4 run --in-process`, on tables in `System.Temp`, with the error caught:

| Table and statement | Afterwards |
|---|---|
| `key { A }, key { C }`; `drop key { A }, create key { B }` where two rows share a `B` | `key { A }` is gone from the definition, but a new row repeating an `A` is still refused, with *Row cannot be stored in table "General.G1" because another row already has the same values for order { A asc include nil }* |
| only `key { A }`; `drop key { A }` | The definition has no key. Counting the table fails, and so does adding the key back; `drop table` works. Owned by `bug-replacing-a-tables-only-key-is-refused`, which can be fixed without this |

The first statement needs no unusual declaration. The original case, a refusal by the in-memory device (error 104241) over a key tagged `DAE.Enforced = "false"`, is a third.

## What is wanted

An `alter table` that fails leaves the table's definition and its storage as they were before the statement, whether or not the error is caught, and leaves earlier work in the same transaction alone.

## What is known about how

The engine has no undo for a single statement. A nested transaction around the statement is the obvious mechanism: rolling one back already undoes the definition, and the in-memory device brings its indexes back into step afterwards. Limits to settle when this is designed:

- **Devices without savepoints.** Rolling back a nested transaction undoes the database's own changes on SQL Server and PostgreSQL. It does not where the driver has no savepoints, such as ODBC (`docs/architecture/devices/nested-transactions.md`).
- **SQL Server may leave nothing to undo.** An index it refused cost the whole transaction, and the definition came back (measured with `create order` over a `SQLDevice.SQLText` column, SQL Server 2016 LocalDB). PostgreSQL loses only the refused statement, so the gap probably exists there. That was not run.
- **Other statements.** `alter view` shares much of this code, and every other `alter` has the same rule today. Whether they should change too is part of the question.
