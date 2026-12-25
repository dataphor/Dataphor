description: Filtering a right join by the column it joins on loses the rows that had no match, when the join is run by SQL Server or PostgreSQL. Other uses of that column give no value where there is one.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: libraries/SQLDevice/Source/SQLOperators.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs
repro: verified
severity: wrong-result
likelihood: normal-use
----
# A SQL device reads the joined column of a right join from the wrong table

A natural right join has one column for the value both tables share, and its value comes from the right table, which is the one that always has a row. A SQL device selects it from the right table, but any operator put on top of the join reads it from the left one, where it is null in a row with no match.

## Measured

2026-12-25, `dataphor d4 run --in-process`, the same on SQL Server 2016 LocalDB and PostgreSQL 16.2. `LN { ID, V, key { ID } }` holds IDs 1, 2 and 3, and `LD { ID, X, key { ID, X } }` holds one row, for ID 1. The table shows the values of `ID` returned.

| Expression | In memory | On either server |
|---|---|---|
| `LD right join LN` | 1 2 3 | 1 2 3 |
| `(LD right join LN) where ID = 2` | 2 | **no rows** |
| `(LD right join LN) over { ID }` | 1 2 3 | **nil 1** |
| `(LD right join LN) rename { ID RID }` | 1 2 3 | **nil nil 1** |

`where ID >= 2` and `where ID <> 1` also return nothing on the servers. `add { ID + 100 I }` computes `I` from the wrong column. `FindKey` in a searchable cursor over the plain join misses the rows with no match, because it is a condition too. The same questions with the tables exchanged and a left join are answered correctly.

The statement PostgreSQL was sent for the second row:

```sql
select "T2"."ID" as "ID", "T1"."X" as "X", "T2"."V" as "V"
	from "LD" as "T1" right outer join "LN" as "T2" on ("T1"."ID" = "T2"."ID")
	where ("T1"."ID" = 2)
```

## Where

The join translation in `SQLOperators.cs` merges the two sides' query contexts by adding the left side's range variables and then the right's. `SQLQueryContext.FindRangeVarColumn` (`SQLDevice.cs`) answers the first column of a given name, so the shared column is always the left table's. The select list is right only because it asks the right side's context for the columns of a right join's key.

## Expected behaviour

Every operator over a right join reads the shared columns from the right table, as the select list does, and gives what the engine gives in memory. The join's own condition still needs both sides' columns. `left join` and inner join statements stay as they are.

The translation goldens have a right join only with nothing on top of it (`Query.Join.Right`), and that statement is right, so they did not show this.
