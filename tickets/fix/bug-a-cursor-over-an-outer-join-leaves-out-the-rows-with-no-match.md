description: Reading the result of an outer join through a cursor that can move backwards or search leaves out the rows that had no match, although the same expression read only forwards returns them.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/CursorNodes.cs, src/engine/DAE/Runtime.Instructions/OrderNodes.cs, src/engine/DAE/Schema/TableVar.cs, tests/DAE.Server.Tests/CursorTest.cs, docs/developers-guide/space-between-data.md
difficulty: hard
repro: verified
severity: wrong-result
likelihood: normal-use
----
# A column the engine adds to a cursor's order leaves out the rows that have no value in it

A cursor that has to move backwards or search is given a browse (`BrowseNode`) where its source cannot do that itself. A browse leaves out every row with no value in a column of its order, unless the column says `include nil`. The Developer's Guide documents that for the columns an application names in a `browse by`.

The engine also adds columns of its own, to tell any two rows apart, and does not mark them `include nil`. The key of an outer join contains the key of its optional side, which has no value in a row with no match. So those rows disappear, and the application never named the column that removed them.

## Measured

2026-12-25, with `dataphor d4 run --in-process`. The results are the same on SQL Server 2016 LocalDB and PostgreSQL 16, and the same with the engine from before `bug-a-search-for-a-shared-key-misses-rows-that-differ-only-in-case`, whose review found this.

The database answers the whole join here, so no engine-side join is involved. `Dev` is the SQL device:

```d4
create table LN in Dev { S : String { nil }, ID : Integer, V : Integer, key { ID } };     // V is 1, 2, 3
create table LD in Dev { ID : Integer, X : Integer, key { ID, X } };                      // one row, for ID 1
```

| Cursor | Values of `V` returned |
|---|---|
| `LN left join LD capabilities { navigable }` | 1 2 3 |
| `LN left join LD capabilities { navigable, backwardsnavigable }` | 1 2 3 |
| `LN left join LD order by { V } capabilities { navigable, backwardsnavigable }` | **1** |
| `LN left join LD browse by { V } capabilities { navigable, backwardsnavigable }` | **1** |

It needs no database either. With both tables in `System.Temp`, `OM { S : String { nil }, W : Integer, key { W } }` and `SGC { S : String, ID : Integer, V : Integer, key { S, ID } }`, a cursor over `OM left join SGC` returns the two unmatched rows when it is `navigable`, and leaves them out when it is `navigable, searchable`. With `SGC` on a SQL device instead, `backwardsnavigable` alone is enough to lose them. A right join does the same.

## Where

Two places in `Compiler.cs` build order columns without `include nil`:

- `EnsureOrderUnique`, which completes an order the application wrote with the clustering key.
- `EmitBrowseNode(Plan, TableNode, Key, MetaData, bool)`, which builds the whole order from the key where the source has none.

`OrderFromKey`, beside them, does include nils. The two read from the code are the likely cause; no changed engine has been measured.

## Expected behaviour

- The capabilities a cursor asks for do not change which rows it returns.
- An `order by` never leaves out a row.
- A `browse by` goes on leaving out the rows with no value in a column the application named without `include nil`. That is documented, and applications depend on it.

## Worth knowing

- **Whether a `browse by` should also keep the rows it loses only through an added column** has to be settled. The guide says the browse excludes rows with no value "for the columns of the order", and says separately that the compiler appends key columns to that order. It never says the appended ones exclude rows. Including them makes lists over outer joins show more rows than they do today, which needs a migration note.
- An added column that includes nils gets a longer condition in each statement a browse sends. The guide gives speed as the reason for leaving nils out, so measure a list over a large table on both servers. A column that cannot be nil gets no extra condition.
- `OrderColumn.Equivalent` ignores `IncludeNils` on purpose; the comparison is commented out there, with the reason. So two orders that differ only in it count as the same, and a source that already leaves such rows out can be taken as it is where one that keeps them was asked for.
