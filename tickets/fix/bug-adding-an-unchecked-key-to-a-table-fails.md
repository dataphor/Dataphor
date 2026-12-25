description: Adding a uniqueness rule that the server is told not to check to an existing table always fails with an internal error. The rule is left in the table's definition anyway, and rolling the transaction back does not take it out.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, src/engine/DAE/Runtime.Instructions/DDLNodes.cs, tests/DAE.Server.Tests/AlteredKeyEnforcementTest.cs
difficulty: easy
repro: verified
----
## What goes wrong

Measured 2026-12-25 with `dataphor d4 run --in-process`, no database server:

```
create table W in System.Temp { A : Byte, B : Byte, key { A } };
insert table { row { 1 A, 5 B }, row { 2 A, 6 B } } into W;
alter table W { create key { B } tags { DAE.Enforced = "false" } };
```

The last statement fails with *A nil was encountered where a value was expected*, caused by *Object reference not set to an instance of an object*. The rows fit the key. A table in a SQL Server database gives the same error. Declaring the same key in `create table` works.

The key is left behind. With the statement between `BeginTransaction()` and `RollbackTransaction()` and the error caught, `Script('W')` afterwards still shows `key { .B } tags { DAE.Enforced = "false" }`.

## Where

`CatalogDeviceSession.AttachKey` adds the key to the table and then adds `key.Constraint` to three constraint lists. An unchecked key has no constraint, so it adds nil and fails. That was found by reading the code; no stack trace was taken. `CreateKey` logs its undo instruction only after `AttachKey` returns, so the rollback knows nothing about the key already added.

`AttachKey` is also what undoes a dropped key (`DetachKeyInstruction.Undo`), so rolling back the drop of an unchecked key probably fails in the same place. That was not run.

## What is expected

- An unchecked key can be added with `alter table`, and the table then behaves as one declared with that key from the start.
- Rolling back the addition removes the key. Rolling back the drop of an unchecked key puts it back.
- Where the rows break the promise, the in-memory device still refuses with error 104241, as it does when such a key becomes the one it relies on.
