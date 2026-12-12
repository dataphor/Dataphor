description: When Dataphor takes over a table that already exists in a PostgreSQL database and that table has no rule saying which of its columns identify a row, every attempt to add or change a row in it fails with an error from the server. Reading it works.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLOperators.cs, libraries/SQLDevice/Source/SQLOperators.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLOperators.cs, tests/goldens/devices/PGSQL/DML.Insert.sql, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs
repro: verified
----
## What a deployment cannot do

A SQL table that declares no unique index still has to be given a key when a device adopts it, because D4 has no table without one. The device's answer is a generated key over every column of the table, tagged `Storage.IsImposedKey`, and the read of such a table is emitted as `select distinct` - so that the key is true of what the engine sees, which is sound, a relation having no duplicate rows and SQL's not belonging to it.

On PostgreSQL every write to such a table fails. Before an insert the engine checks the key, which opens the same select with `for update` on it, and PostgreSQL refuses a locking clause on a `distinct` select outright.

## What was measured

PostgreSQL 16.2 on a local cluster, through a `PostgreSQLDevice` with `reconciliation { mode = { command }, master = device }`, on the code at `c8590914`. A table the server created, with no unique index:

```sql
create table nokeytest (id integer not null, note varchar(10));
insert into nokeytest values (1, 'x'), (3, 'z');
```

It adopts correctly and reads correctly - `key { id, note }` over both its columns, `Count` returns both rows. `insert row { 9 id, 'n' note }` into it fails:

```
Exceptions occurred while attempting to validate insert transition for constraint "Keyidnote" defined on table "PGSQLDevice.public.nokeytest".
  caused by: Transaction failure on device "PGSQLDevice.ProbeDevice". All active transactions have been rolled back.
  caused by: 0A000: FOR UPDATE is not allowed with DISTINCT clause
```

The statement the server logged:

```sql
select
    case when not(exists((select
        distinct *
        from "public"."nokeytest" as "T1"
        where (("T1"."id" = $1) and (("T1"."note"  is null and $2  is null) or ("T1"."note" = $3)))
        for update ))) then 1 else 0 end as "dummy1"
```

So the failure is the combination, not either part: a table with a key of its own is written through the same path with no `distinct` and works - the device's 1,180-case coverage corpus passes against a live server - and a read of the imposed-key table carries `distinct` without `for update` and works.

## Where it comes from

`PostgreSQLRetrieve.Translate` in `libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLOperators.cs` sets both, twenty lines apart in the same method: `ForSpecifier.Update` where the cursor is updateable and isolated, and `SelectClause.Distinct` where the table variable's single key carries `Storage.IsImposedKey`. The `NOTE` already on that site says the nested `for update` "needs a server to settle: whether the statement is accepted at all, and whether it takes the lock the key check is asking for", and that "a rejection would affect every insert rather than an edge case". This settles half of it: the construct is accepted, except when `distinct` is on the same select.

The SQL Server device writes the same intent as an `(updlock)` table hint rather than a clause of the select (`MSSQLOperators.cs`), and T-SQL allows that hint beside `distinct`, so that device is very likely unaffected - **not measured**; a SQL Server pass would settle it.

Two directions are worth weighing rather than one being obviously right, and both need the question answered of what lock the key check is entitled to:

- `distinct` inside an `exists` cannot change the answer, so clearing it where the select is being wrapped in one would leave the lock in place and cost nothing. `SQLOperators.cs` builds that `exists` (the `iExists` arm around line 1874 of the same file, reached through `EnsureUnarySelectExpression`); a probe that cleared `Distinct` there made the insert succeed. Whether `exists` is the only route from an imposed key to a `for update` - a cursor update and a delete rebuild the statement in `SQLTable` and append a key condition of their own - is the part that needs reading before choosing this.
- Not asking for the lock where the select carries `distinct` would also be accepted by the server, and would silently weaken the key check that the lock is there to make safe.

## Relationship to the other tickets on this mechanism

Independent of `bug-an-excluded-column-costs-a-reconciled-table-its-key`, which is in `tickets/implement/`: that ticket stops a table whose own unique index was dropped from being adopted at all, and the table in the reproduction above has no unique index to drop, so it keeps its imposed key and keeps failing every write. No `prereq` either way, and the two touch different files.
