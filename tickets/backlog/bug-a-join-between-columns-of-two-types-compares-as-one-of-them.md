description: Joining two tables on columns of two different types that can be compared, such as a whole number and a long whole number, fails with an internal error, and with some application-defined types silently leaves out matching rows.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/JoinNodes.cs, src/engine/DAE/Runtime.Data/JoinTables.cs, src/engine/DAE/Compiling/Compiler.cs
prereq: bug-a-merge-join-compares-by-a-sort-its-rows-are-not-in
repro: verified
severity: wrong-result
likelihood: normal-use
----
# A join between columns of two types compares as one of them

D4 lets a program compare values of two types where one converts to the other: an `Integer` column can be joined to a `Long` one. The compiler accepts such a join. The engine then carries it out as though both columns had one type.

## Reproduction

Measured 2026-12-25 with `dataphor d4 run --in-process`, tables in `System.Temp`, no database server. Each table holds the same two values, 1 and 2, so each join should find 2 rows.

| Join | Result |
|---|---|
| `Integer` key to `Long` key, `L join N by KA = KB` | *Unable to cast object of type 'System.Int64' to type 'System.Int32'* |
| `Integer` key to `Decimal` key | *Unable to cast object of type 'System.Decimal' to type 'System.Int32'* |
| The `Integer` side not keyed on the column, inner and left join by `KA = KB` | *Unable to cast object of type 'System.Int32' to type 'System.Int64'* |
| The same tables with one column name, natural join | the same cast error |
| `OwnCmp` key to `Integer` key | **1 row**, no error (`UniqueMergeJoinTable`) |

`OwnCmp` is `like Integer` with its generated `iCompare` dropped and one that reverses the order declared instead.

## Cause

`ConditionedTableNode.IsEquiJoin` and `DetermineJoinKeys` in `JoinNodes.cs` decide from the text of the condition alone that it is a comparison of two columns, and never ask whether the columns have one type. The code carries a `TODO` saying the decision should be a semantic one. Two things then go wrong:

- **The comparison and the search row assume one type.** `ConditionedTable.CompareKeys` compares both values with the left column's sort, and `GetRightKey` and `GetLeftKey` copy a value from one side into the other side's search row without converting it.
- **A merge is approved when the two sides are in different orders.** `AreJoinOrdersMergeable` checks each side against its own type's sort and never checks that the two sorts agree. That is the `OwnCmp` row. `Schema.Sort.Equivalent` cannot answer the question as it stands, because it compares the text of the two expressions, and that text is `left.value ?= right.value` for every type.

## What is wanted

A join between columns of two types finds the rows for which `=` over those columns is true, or is refused when it is compiled with an error that names the two types. It must not fail with a cast error at run time or drop rows. A join between columns of one type keeps its algorithm.

Not checked: whether release 3.1 behaved the same way, and what a SQL device answers when it carries out such a join itself.
