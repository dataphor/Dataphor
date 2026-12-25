description: Updating or deleting a row in a SQL Server or PostgreSQL table does nothing, and reports no error, when one of the row's key columns has no value.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections.md
difficulty: medium
repro: verified
severity: wrong-result
likelihood: unusual
----
# A SQL device cannot find a row again when its key has a nil in it

A key column may be nilable (`B : Integer { nil }` with `key { A, B }`), and D4 treats a nil there as one more value: a second row with the same `A` and no `B` is refused. The two SQL devices store such a row and read it back, but an update or a delete of it changes nothing, and the statement succeeds.

## Measured

2026-12-25, `dataphor d4 run --in-process`, the same on SQL Server 2016 LocalDB and PostgreSQL 16.2. The table holds `{ 1 A, 1 B, 1 V }` and `{ 1 A, nil B, 2 V }`, with `key { A, B }`.

| Statement | `System.Temp` | Either server |
|---|---|---|
| `update DV set { V := V + 10 }` | both rows change | only the row with a `B` changes |
| `update DX set { V := 7 } where V = 1`, over one row with no `B` | it changes | it does not |
| `delete DU` | no rows left | the row with no `B` is left |
| inserting a second row with the same `A` and no `B` | refused | refused |

## Where

`SQLDeviceSession.InternalDeleteRow` and `InternalUpdateRow` in `SQLDevice.cs` find the row with `column = @P` for each column of the clustering key, and pass a null parameter where the row has no value. In SQL no value equals null, so the `where` clause is never true. Neither method looks at how many rows the statement changed, so nothing is reported.

## Expected

- An update and a delete reach the row on both devices, as they do in memory. An update that gives the key column a value, or takes it away, works too.
- A column that cannot be nil keeps the statement it has today. SQL Server and PostgreSQL both find such a row through the key's index, and a longer condition could lose that.
- Any other place in the devices that looks a row up by its key has the same rule. The concurrency check, which reads a row again before changing it, was not looked at.

## Not measured

Whether the methods should report an error when a statement by key changes no row. That would show this class of fault wherever it is left, but a row that another session deleted would then raise an error too, which changes behaviour. Treat it as a separate question.
