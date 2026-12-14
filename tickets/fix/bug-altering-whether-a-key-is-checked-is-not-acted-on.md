description: A table can say whether Dataphor should check each of its uniqueness rules. Changing that setting on an existing table is accepted and then ignored: the server goes on doing what it was doing before, and switching a check back on leaves the table unreadable from the next server start onwards.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Compiling/Compiler.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Tables.d4
repro: verified
severity: corruption
likelihood: unusual
tradeoffs: Nothing in this repository alters a key's tags, and an application that wants to change whether a key is checked can drop the key and create it again - which does all of this correctly - so a maintainer may reasonably say the statement should be refused rather than made to work, and that is a narrower change than making it work.
----

## What is wrong

A D4 key carries the tag `DAE.Enforced`, which says whether the engine checks the uniqueness it declares. The engine reads that tag once, when the key is created, and keeps the answer in three further places: the `Schema.Key.Enforced` flag, the key constraint it compiles for a key it will check, and the list of operators that constraint needs, which is stored as the table's dependencies and is what lets the table be compiled again at the next server start.

`alter table ... alter key ... alter tags ...` writes the tag and touches none of those. `AlterKeys` (`src/engine/DAE/Runtime.Instructions/DDLNodes.cs:1180`) finds the key and calls `AlterMetaData` on it, and `AlterMetaData` sets tags. So after such a statement the tag and what the engine actually does disagree, and the disagreement outlives the session.

Three consequences, all measured on 2026-12-13 through an in-process engine with no database server (`dataphor d4 run --in-process` over a copied library folder), on a table declared

```
create table Q { A : Byte, U : Byte, key { A }, key { U } tags { DAE.Enforced = "false" } };
```

**Switching the check on makes the table unloadable.** `alter table Q { alter key { U } alter tags { alter DAE.Enforced = "true" } }` succeeds. At the next server start every statement naming the table fails with

```
Errors occurred while attempting to deserialize catalog object id (2288).
  caused by: Unable to resolve operator reference "iOrder" with signature "(table{A:System.Byte, U:System.Byte})".
```

and goes on failing for the life of the instance, because nothing re-stores the definition. The rows are still in the store; nothing can reach them. The cause is the fourth record above: the table was written into the catalog with the dependency list of a table whose key needed no constraint, and the stored definition now asks for one. Altering a tag the engine derives nothing from - `Frontend.Title` on the same key - does not do this, so it is the enforcement change and not the alter statement itself. Measured identically at `de953a12`, before `ticket(implement): bug-sorting-by-an-unenforced-key-column-fails`, so this is not that change's doing.

**Switching the check off is accepted and ignored until a restart.** The same statement in the other direction - adding `DAE.Enforced = "false"` to a key that was being checked - leaves the constraint in place for the rest of the server's life, so an insert the application has just been told is permitted is still refused. After a restart the check really is gone: measured, two rows sharing a value in that key's columns were both accepted.

**A value that is not a boolean is accepted and then raises in an unrelated statement.** `alter tags { alter DAE.Enforced = "yes" }` succeeds; `select Q order by { U }` then fails with *Internal error: Unexpected exception encountered during compilation. caused by: String 'yes' was not recognized as a valid Boolean.* The same value in the `create table` statement is refused there and then, which is the behaviour to match. This arm is new as of the implement commit above - the compiler now reads that tag while deciding whether an order is already unique - and the only way to plant such a value is the alter statement, which is why it belongs here.

## Why one site

All three are the one omission: a statement that changes a tag the engine derived something from must re-derive it, or refuse. `AlterOrders`, three methods below, has the same shape for a declared order's `DAE.IsClustered` tag; one probe of it (altering an order to clustered on a table on the in-memory device, then reading the table in that order) gave the right sequence, so that arm is named here as the sibling shape rather than as a measured defect.

The ticket is filed on enforcement because the interaction with how the sort of a partial order is planned is already live. `Compiler.IsOrderUnique` reads the tag (and carries a remark saying so), while `NativeTable.AccessPaths` reads the `Schema.Key.Enforced` flag beside it: after this alter those two readers of one fact disagree, and sorting a table whose data breaks the promise fails again with the internal duplicate-key error that `bug-sorting-by-an-unenforced-key-column-fails` was filed for. Measured: with the table above holding `(1,10), (2,20), (3,20), (4,30)` and the key altered to `DAE.Enforced = "true"`, `cursor((Q where A > 0) order by { U })` fails with *Internal Index Error: "Duplicate key violation."*.

## What done looks like

Either answer closes it, and choosing between them is part of the work:

- **The statement does what it says.** Altering `DAE.Enforced` on a key re-derives the flag, validates the existing rows and compiles the key constraint where the change switches checking on, drops the constraint where it switches it off, and records the operators the new constraint needs as dependencies of the table so that the stored definition can be compiled again. `Compiler.MakeCopiedKeysTheTablesOwn` is the nearest precedent - it re-derives the flag from the metadata for a copied key, and its remarks say why the dependency half is the dangerous one.
- **The statement is refused.** `alter key ... alter tags` rejects a change to a tag the engine derives something from, naming the tag and saying to drop and create the key instead. This is the smaller change and it closes the unloadable-table arm outright.

Whichever is chosen, an invalid value for a boolean tag is refused by the statement that writes it rather than by whatever reads it later.

A block in `Tables.d4`, where `alter key` is already exercised, pins the answer: the alter and then a read of the table, over a table whose rows break the promise, with the sequence stated.

## What this is not

- Not `debt-key-inference-drops-whether-a-key-is-policed`, which is the same fact kept twice at a different site: inference carries a key's metadata to an inherited key and drops the flag. That ticket makes the two records agree for a *derived* table variable; it does not make either of them follow an alter statement. The two are worth reading together, and the shape that ticket prefers - deriving the flag from the tag - settles only the first of the three arms here.
- Not `bug-sorting-by-an-unenforced-key-column-fails`, which is landed: it stopped the compiler counting a key the engine does not police. What is left is that the tag it reads can be made to lie.
- Not `bug-altering-a-memory-table-leaves-its-indexes-behind` or `bug-altering-a-memory-table-reaches-one-process`, both about what an alter statement does to the in-memory device's own trees. This is about the catalog and the constraint, and is the same whatever device the table is on.
