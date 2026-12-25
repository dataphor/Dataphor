description: Joining Dataphor's own data to a database table on a text column that has no index can now take longer than it did, because the database reads the whole table again for every row being matched.
prereq: bug-a-search-for-a-shared-key-misses-rows-that-differ-only-in-case
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs, src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, tests/DAE.Server.Tests/DeviceSequenceProbe.cs
repro: verified
----
# A join on a text column with no index reads the table once per outer row

Where the engine evaluates a join and looks one side up by a text key that several rows share, it sends the device one query for each row of the other side: `where S = <key>` (`Compiler.EnsureRunSearchableNode`, `BrowseRunTable`). `bug-a-search-for-a-shared-key-misses-rows-that-differ-only-in-case` chose that over reading the whole table into a sorted copy, on measurements of a table whose key begins with the joined column. The database then has an index for the query. Where it has none, each query reads the whole table.

## Measurement

2026-12-25, one run each, Debug, one-second resolution, a 200,000-row table with ten rows to each `S`, SQL Server 2016 LocalDB and PostgreSQL 16 on the same machine. Times are SQL Server / PostgreSQL.

| Join | Whole copy | One query per outer row |
|---|---|---|
| 10,000 outer rows, table keyed on `{ S, ID }` | 6 to 7 s / 5 to 6 s | 4 s / 5 to 6 s |
| 1 outer row, table keyed on `{ ID }` | 7 s / 6 s | under 1 to 1 s / under 1 s |
| 200 outer rows, table keyed on `{ ID }` | 7 s / 6 s | 4 s / 17 s |
| `OUTERH left join BIGN`, 300 outer rows, table keyed on `{ ID }` | 10 s / 9 s | 9 s / 26 s |

The last row is the case that got slower, and its *whole copy* column was measured with the engine as it was before that ticket. At 10,000 outer rows it would take minutes, by extrapolation. A database seldom indexes every column that applications join on.

## Which joins got slower

Only a left or right join whose outer side is keyed on the joined column. That join used to be a merge, which reads the table once, and in release 3.1 as well. Every other join of this kind searched before too, with several statements per outer row that each read to one end of the table, so the query is never worse for those.

## Expected behaviour

- An outer join that could have been merged does not cost a read of the table for each outer row where the database has nothing to find the rows by.
- A join with a few outer rows stays as fast as it is, with or without an index.
- The rows returned are unchanged: the questions in `DeviceSequenceProbe` go on passing on both servers.

## Worth knowing

- The number of outer rows is not known when the plan is compiled. What is known is the keys and orders declared on the table, which reconciliation takes from the database's indexes. Keeping the copy for the joins that could have been merged, where no key or order of the inner table begins with the joined columns, is one candidate. It would make such a join slow again for a few outer rows, as it was.
- `BrowseCopyTable` already serves a searched join from a whole copy (it is what a type with no mapped `=` gets), so either remedy can be chosen when the join runs, not only when it is compiled.
- The figures are also in the `NOTE:` at `ShouldMerge` in `JoinNodes.cs` and in the migration note on joins, and both have to follow the change.
