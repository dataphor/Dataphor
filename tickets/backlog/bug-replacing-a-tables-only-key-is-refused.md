description: Replacing the only uniqueness rule on a table with a different one, in a single statement, is always refused, even when the data fits the new rule. If the program catches that error and carries on, the table is left with no rule at all and can no longer be read.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Compiling/Compiler.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4
repro: verified
severity: corruption
likelihood: unusual
tradeoffs: There is an easy way round it (add the new key in one statement, drop the old one in the next), an uncaught error is rolled back cleanly, the 3.1 source takes the same steps in the same order, and the fix makes a statement that is refused today succeed.
----
## What goes wrong

Measured 2026-12-25 with `dataphor d4 run --in-process`, no database server:

```
create table U1 in System.Temp { A : Byte, B : Byte, key { A } };
insert table { row { 1 A, 5 B }, row { 2 A, 6 B } } into U1;
alter table U1 { drop key { A }, create key { B } };
```

The last statement fails with *Unable to determine a clustering order for table variable "<intermediate result>" because it has no non-sparse keys defined*. It fails on an empty table too, and on a table in a SQL Server database. Written as two statements, `create key { B }` and then `drop key { A }`, it works.

`alter table U1 { drop key { A } }` alone, which leaves no key, is refused with the same error naming the table. That refusal is right, but it comes too late.

In both cases `key { A }` has already left the definition when the error is raised. An uncaught error is rolled back and the table is fine. If the program catches the error and its transaction commits, the table has no key. `Count` and inserts then fail with the same error, and so does `alter table ... { create key { A } }`, so the rows cannot be reached. Only `drop table` works. No explicit transaction is needed.

## Where

`AlterTableNode.InternalExecute` drops the keys from the definition first (`DropKeys`). `CreateKeys` then checks that the rows fit the new key by compiling a query over the table, which cannot be compiled over a table with no key. Nothing checks beforehand that the table will still have a key.

The same order causes a milder form on a table with two keys: a new key that two rows break is refused, rightly, after the old key has gone. With the error caught, the definition and the in-memory device's indexes then disagree. `feat-a-failed-alter-table-undoes-its-own-changes` has that measurement.

## What is expected

- Replacing the only key in one statement works when the rows fit the new key.
- A statement that would leave a table with no usable key is refused before anything changes.
- A new key the rows break is refused before the old key is dropped.

This does not need a failed statement to be undone, which the owner decided against in `refused-alteration-keeps-the-new-definition`. It only moves the refusal ahead of the first change. A migration note is needed, because a statement refused today will succeed.
