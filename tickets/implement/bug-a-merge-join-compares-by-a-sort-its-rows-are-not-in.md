description: Joining two tables on a column whose type was given its own sort order can silently drop matching rows, even with no database involved, because the join walks the rows in one order while comparing them by another.
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Runtime.Instructions/JoinNodes.cs, src/engine/DAE/Runtime.Data/JoinTables.cs, src/engine/DAE/Compiling/Compiler.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Sorts.d4, tests/DAE.Server.Tests/DeviceSequenceProbe.cs, docs/migration-notes/d4-language/comparing-and-ordering-values.md, docs/modernization-plan/known-defects.md
difficulty: easy
repro: verified
severity: wrong-result
likelihood: unusual
----
# A merge join compares by a sort its rows are not in

A D4 type can be given a default sort (`create sort`). It also keeps a *unique* sort, which the engine derives from the type's `?=` operator and uses wherever an order has to tell any two values apart. Keys are kept in the unique sort. A merge join steps through two inputs in key order but compares with the *default* sort. Where the two differ, it steps past rows it has not matched.

## The cause and the fix

`DetermineJoinAlgorithm` exists three times in `JoinNodes.cs`: `JoinNode` (line 1206), the left outer join (line 3406) and the right outer join (line 4235). Each begins with `_joinOrder = Compiler.OrderFromKey(plan, _leftKey.Columns)`, which gives each column its unique sort, and then has a loop that replaces each sort with `Compiler.GetSort`, the default one. `ConditionedTable.CompareKeys` in `JoinTables.cs` compares with `_joinOrder`. `IsJoinOrder`, which decides whether an input's sequence will do, asks `OrderFromKey` again and so approves the unique sort.

Delete the loop in all three. `OrderFromKey` already sets `IsDefaultSort` and records the dependency, so nothing in the loop has to be kept. Put the one remaining line in a single method the three share, with a comment saying that the comparison has to be the one `IsJoinOrder` approved, so that the two cannot differ again.

This was tried on an engine built outside the tree, with `GetUniqueSort` in place of `GetSort` in the three loops, which gives the same `_joinOrder`. Row counts, tables in `System.Temp`, no database server:

| Join | Algorithm | Before | After | Right |
|---|---|---|---|---|
| `RevInt` inner / left / right | `UniqueMergeJoinTable` / `MergeLeftJoinTable` / `MergeRightJoinTable` | 0 / 0 / 0 | 2 / 2 / 2 | 2 |
| `Nm` inner / left / right | the same three | 3 / 2 / 2 | 3 / 3 / 3 | 3 |
| `Nm`, `apple` against `APPLE`, inner / left / right | the same three | 1 / 1 / 1 | 0 / 0 / 0 | 0 |
| `Nm`, left table keyed on another column, inner / left | `RightUniqueSearchedJoinTable` / `RightUniqueSearchedLeftJoinTable` | 3 / 3 | 3 / 3 | 3 |

The outer joins count matched rows only (`where IsNotNil(V)`, or `W` for the right join). The types and data:

```d4
create type RevInt like Integer;
create sort RevInt using right.value ?= left.value;
create type Nm like String;
create sort Nm using CompareText(left.value, right.value);
// RevInt: A = 2, 3 and B = 1, 2, 3.  Nm: A = Banana, Date, apple and B = Banana, cherry, apple, Date.
// Each table is { K, W } or { K, V } with key { K }.
```

## Which rows match

The third row of the table is a change in which rows match. A merge used to match `apple` with `APPLE` over `Nm`, and a searched join never did, so the answer depended on the algorithm. `Nm('a') = Nm('A')` is false, and a natural join is written in terms of `=`, so no match is the right answer.

`=` and `?=` were checked against each other:

- Over the built-in types they agree, by reading `ComparisonNodes.cs`. Text is compared by character code in both.
- A type declared `like` another, or made of several components, gets both operators generated from the same component type (`Compiler.CompileComparisonOperator`), so they agree there too.
- They can disagree only where an application drops one of the two generated operators and declares its own. Every engine join then goes by `?=`, before and after this change. Measured with `iEqual` replaced by a case-insensitive one and `iCompare` left alone: `=` answers true for `a` and `A`, and merged and searched joins both find 0 rows. With only `iCompare` replaced: `=` answers false, and both kinds of join match. This ticket does not change that. Say in the migration note that a join in the engine matches by `?=`.

## Side effects to know about

- `GetSort` also recorded a dependency on the type's default sort, so an operator or view holding such a join could stand in the way of `drop sort`. After the change it depends on the unique sort only. That is right, since the join no longer uses the other one.
- `a-join-on-a-text-column-with-no-index-reads-the-table-once-per-row` (in `plan/`) also works in `DetermineJoinAlgorithm`. This change does not affect which algorithm is chosen.

## The device probe

`SQLDevice.OrdersAsEngine` answers false for a type whose default sort was replaced, and no test holds that. Measured 2026-12-25 on SQL Server 2016 LocalDB with the unchanged engine: a left join from memory to a device table keyed by `RevInt` is `RightUniqueSearchedLeftJoinTable` and finds 3 rows of 3.

After the fix a merge there would give the right count as well, because it would step by the unique sort, which is the database's own order for such a type. So a row count alone cannot show that `OrdersAsEngine` still answers false: the probe has to check the algorithm's name too. The false answer has to stay, because a quota or `distinct` ordered by the default sort depends on it.

A key column whose type has its own `iCompare` cannot be put on a SQL device at all. The device refuses the table with *does not support comparison for the type*, so that case needs no question.

## Not in this ticket

Three other defects were found while reproducing this one, and each has its own ticket in `fix/`: `bug-a-join-between-columns-of-two-types-compares-as-one-of-them`, `bug-an-order-that-names-a-column-twice-fails` and `bug-dropping-a-types-generated-comparison-stops-the-server-opening`. The coverage below keeps clear of all three: join columns of the same type, no `browse by` or `order by` over the key, and no dropped `iCompare`.

## TODO

- Move the join order into one shared method in `JoinNodes.cs` and delete the three loops that replace its sorts.
- Append blocks to `Sorts.d4` (add only; leave the existing blocks as they are) for `RevInt` and `Nm`, covering the inner, left and right join. Check each count, and check the algorithm with `GetJoinAlgorithm` so that the blocks go on testing a merge. Add `apple` against `APPLE` finding nothing by a merge and by a searched join. Drop everything the blocks create.
- Confirm the new blocks fail on the engine before the change.
- Add a type with a replaced default sort to `DeviceSequenceProbe`: a device table keyed by it, its in-memory copy and an outer table, one left join question, and a `Check` that the algorithm is `RightUniqueSearchedLeftJoinTable`. Drop the sort and the type in `Removal`. Run it against SQL Server LocalDB and, if one is available, PostgreSQL.
- Add an entry to `docs/migration-notes/d4-language/comparing-and-ordering-values.md` (`Look for`: `create sort`, `join`): joins over such a type now return rows they used to drop, two values that only the default sort calls equal no longer join, and a join in the engine matches by `?=`. Run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Say in `docs/architecture/devices/whose-answer-a-device-gives.md`, under *What the engine may assume*, that the engine's own order for a key is the type's unique sort and that a merge compares by it. The page was 1,259 words of 1,500.
- Add the next free K number (K77 when this was written) to `docs/modernization-plan/known-defects.md`.
- Build `Dataphor.slnx`, then run `Name=Sorts`, `Name=NodeOptimization`, the coverage scripts whose names concern joins, and the two live device fixtures' sequence cases.
