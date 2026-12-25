description: Joining two tables on a column whose type was given its own sort order can silently drop matching rows, even with no database involved, because the join walks the rows in one order while comparing them by another.
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Runtime.Instructions/JoinNodes.cs, src/engine/DAE/Runtime.Data/JoinTables.cs, src/engine/DAE/Compiling/Compiler.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Sorts.d4, tests/DAE.Server.Tests/DeviceSequenceProbe.cs
repro: verified
severity: wrong-result
likelihood: unusual
----
# A merge join compares by a sort its rows are not in

A D4 type can be given a default sort (`create sort`), and it also keeps a *unique* sort, which the engine derives and uses wherever an order has to tell any two values apart. Keys are kept in the unique sort. A merge join steps through two inputs in key order and compares with the *default* sort. Where the two differ, it steps past rows it has not matched.

## Reproduction

Measured 2026-12-25 with `dataphor d4 run --in-process`, tables in `System.Temp`, no database server. The engine at `ticket(plan): device-pushdown-comparison-and-order-semantics` and the one after `engine-algorithms-assume-a-devices-order-is-their-own` answer the same.

```d4
create type RevInt like Integer;
create sort RevInt using right.value ?= left.value;
create type Nm like String;
create sort Nm using CompareText(left.value, right.value);
create table A in System.Temp { K : RevInt, W : Integer, key { K } };     // 2, 3
create table B in System.Temp { K : RevInt, V : Integer, key { K } };     // 1, 2, 3
create table C in System.Temp { K : Nm, W : Integer, key { K } };         // Banana, Date, apple
create table D in System.Temp { K : Nm, V : Integer, key { K } };         // Banana, cherry, apple, Date
```

| Expression | Algorithm | Rows | Expected |
|---|---|---|---|
| `A join B` | `UniqueMergeJoinTable` | **0** | 2 |
| `(A left join B) where IsNotNil(V)` | `MergeLeftJoinTable` | **0** | 2 |
| `C join D` | `UniqueMergeJoinTable` | 3 | 3 |
| `(C left join D) where IsNotNil(V)` | `MergeLeftJoinTable` | **2** | 3 |

A type that sorts text without regard to case, like `Nm`, is the likely one in an application.

## Cause

`DetermineJoinAlgorithm` builds `_joinOrder` with `Compiler.OrderFromKey`, which sets each column's unique sort, and then replaces that with `Compiler.GetSort`, the default one. It is written three times, for the inner, left and right joins. `ConditionedTable.CompareKeys` compares with `_joinOrder`. `IsJoinOrder`, which decides whether an input's sequence will do, compares that sequence with `OrderFromKey` again, so it approves the unique sort.

## What is wanted

The comparison an algorithm steps by is the one its rows are sorted by, from one place, so that the two cannot differ.

Using the unique sort throughout also decides which rows *match*, and that needs stating. Under the default sort a merge could match `apple` with `APPLE` on a type like `Nm`, while a searched join finds a row by its unique key and cannot. So today the answer can depend on the algorithm. The `=` operator over the type is what a natural join is written in terms of; for `Nm`, `Nm('a') = Nm('A')` is false, which is the unique sort's answer. Check that the two agree in general, and say in the migration notes what changes.

`DeviceSequenceProbe` has no question about such a type, because its in-memory copy gives the wrong count. Add one when this lands: `SQLDevice.OrdersAsEngine` answers false for a type whose default sort was replaced, no test holds that, and the left join of `RevInt` rows on a device was checked only by hand (searched, 3 rows of 3).
