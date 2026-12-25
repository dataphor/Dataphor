description: A join between data of Dataphor's own and a table in a case-insensitive SQL Server database can leave out matching rows, when several rows of that table share the joined value and some are spelled in a different case.
prereq: engine-algorithms-assume-a-devices-order-is-their-own
architecture: docs/architecture/devices/whose-answer-a-device-gives.md#what-the-engine-may-assume
files: src/engine/DAE/Runtime.Data/JoinTables.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs, src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/DeviceSequenceProbe.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs
repro: verified
severity: wrong-result
likelihood: normal-use
----
# A search for a key several rows share stops at the first row the engine tells apart

Where a join looks its inner side up by a key that several rows share, the engine positions on the first match and then steps to its neighbours while its **own** comparison says they are equal. A case-insensitive SQL Server returns `a, A, a, A` as one run of equal values in no particular order among themselves. The engine tells `a` from `A`, so it stops at the first change of case and leaves out the rest.

## Reproduction

Measured 2026-12-25 against SQL Server 2016 LocalDB (`SQL_Latin1_General_CP1_CI_AS`) and PostgreSQL 16.2, with `dataphor d4 run --in-process`, on the build before `engine-algorithms-assume-a-devices-order-is-their-own` and on the one after it, with the same result.

```d4
create table D2 in Dev { S : String, ID : Integer, V : Integer, key { S, ID } };        // (a,1) (A,2) (a,3) (A,4) (b,1)
create table MU in System.Temp { S : String, W : Integer, key { W } };          // a 1, A 2, b 3, APPLE 4, Date 5
```

| Row count of | Copy in memory | SQL Server | PostgreSQL |
|---|---|---|---|
| `(MU join D2) over { W, V }` | 5 | **2** | 5 |
| `((MU left join D2) where IsNotNil(V)) over { W, ID }` | 5 | **2** | 5 |
| `(D2 join MU) over { W, V }`, which searches `MU` | 5 | 5 | 5 |

## Cause

`FindRightKey` and `OnRightRow` in `NonUniqueRightSearchedJoinTable`, and the same pair in `NonUniqueLeftSearchedJoinTable`, `NonUniqueSearchedLeftJoinTable` and `NonUniqueSearchedRightJoinTable` (`src/engine/DAE/Runtime.Data/JoinTables.cs`), walk the run with `CompareKeys`.

`engine-algorithms-assume-a-devices-order-is-their-own` corrected the outer joins it moved off a merge: it reads the inner side into a sorted copy where the key is not unique (`Compiler.EnsureEngineSequenceNode`). It left alone the joins that were already searched, because the same remedy there reads a whole device table into memory for a join that today reads a few rows of it.

## What is wanted

The join answers what the same join over a copy answers. `Order.IsDeviceSequence`, over the join's columns, says when the question arises. The copy is the simple remedy and its cost is known: about 70 MB for 200,000 narrow rows. Asking the device for the run, one restriction per outer row, is the other one to weigh. A key that is unique, or whose type the device orders as the engine does, must keep the plan it has.

## `having` and `without` have the same fault, hidden for now

By reading, 2026-12-25, not run. `SearchedHavingTable` and `SearchedWithoutTable` ask `FindKey` once per outer row and look at the first row the device returns. Where several rows of the right side share the value under the database's rules, that first row can be `a` when the outer row holds `A`, so the row is reported missing although `A` is there. Nothing shows it today, because on a key with more columns than the join `FindKey` over a device finds nothing at all (`debt-a-search-row-narrower-than-the-order-it-is-looked-up-in`). Whoever fixes that one second should ask this question of both operators.
