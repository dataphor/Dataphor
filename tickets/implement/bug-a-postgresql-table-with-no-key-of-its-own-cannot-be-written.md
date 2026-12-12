description: When Dataphor takes over a table that already exists in a PostgreSQL database and that table has no rule saying which of its columns identify a row, every attempt to add or change a row in it fails with an error from the server. Reading it works.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/Language.PGSQL/Emitter.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLOperators.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/PGSQL, tests/goldens/devices/MSSQL, docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md, AGENTS.md
repro: verified
difficulty: medium
----
## What a deployment cannot do

A SQL table that declares no unique index still has to be given a key when a device adopts it, because D4 has no table without one. The device's answer is a generated key over every column of the table, tagged `Storage.IsImposedKey`, and every read of such a table is emitted as `select distinct` - so that the key is true of what the engine sees, which is sound, a relation having no duplicate rows and SQL's not belonging to it.

On PostgreSQL every write to such a table fails. Before a write the engine checks the key, which opens the same select with `for update` on it, and PostgreSQL refuses a locking clause on a `distinct` select outright. Both an `insert` and an `update` fail this way; a `delete` does not, because nothing checks a key before one.

## Where it comes from

Two lines of `PostgreSQLRetrieve.Translate` in `libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLOperators.cs`, twenty lines apart in the same method: `ForSpecifier.Update` where the cursor is updateable and isolated, and `SelectClause.Distinct` where the table variable's single key carries `Storage.IsImposedKey`. `TSQLTextEmitter.EmitSelectExpression` in `libraries/PGSQLDevice/Source/Language.PGSQL/Emitter.cs` then prints both.

Neither line is wrong on its own. The defect is that PostgreSQL has **no statement shape that both de-duplicates and locks**, and nothing in the device knows that.

## What was measured

PostgreSQL 16.2, a local trust-authentication cluster, through a `PostgreSQLDevice` with `reconciliation { mode = { command }, master = device }`, on the code at `9e0ace93`. A table the server created, with no unique index:

```sql
create table nokeytest (id integer not null, note varchar(10));
insert into nokeytest values (1, 'x'), (3, 'z');
```

It adopts as `key { .id, .note } tags { Storage.IsImposedKey = "true" }` over both its columns and reads both rows. `insert row { 9 id, 'n' note }` and `update ... set { note := 'q' } where id = 1` both fail with `0A000: FOR UPDATE is not allowed with DISTINCT clause`, under *Exceptions occurred while attempting to validate insert transition for constraint "Keyidnote"* (and *update transition* for the update). The statement the server logged for the insert:

```sql
select
    case when not(exists((select
        distinct *
        from "public"."nokeytest" as "T1"
        where (("T1"."id" = $1) and (("T1"."note"  is null and $2  is null) or ("T1"."note" = $3)))
        for update ))) then 1 else 0 end as "dummy1"
```

Four further measurements decide the shape of the correction.

**1. No PostgreSQL statement both de-duplicates and locks.** Six shapes were sent to the server directly. Rejected: `distinct` with `for update` in one select; `for update` on an outer select over a `distinct` sub-query in its `from` (the locking clause propagates inward and is refused there); `distinct` with `for update` inside a sub-query in a `from` clause; `distinct` with `for update of <alias>`; `group by` with `for update`; `having` with `for update`. Accepted: `for update` with no `distinct`, at the top level and nested in an `exists` and in a `from`; `distinct` with no locking clause. (`select count(*) ... for update` is refused as *not allowed with aggregate functions* and a `union` with one as *not allowed with UNION/INTERSECT/EXCEPT*; neither is a shape this device emits with a locking clause.) So there is no clever spelling to find: the device has to drop one of the two.

**2. Dropping the lock costs nothing the lock was providing.** The key check in front of an insert is `not exists(<the table> where <the new key values>)`. Where the key is absent - the case where the insert proceeds - that select returns no rows, and PostgreSQL's locking clause locks only rows a query returns, so it locks nothing. Measured: with one session holding a transaction open just after that key check, a second session inserted the same key and both inserts landed, leaving two identical rows. Where the key is present the clause does lock the existing rows (a second session's `update` of one of them timed out at two seconds), but then the key check fails and the write is refused anyway. So on PostgreSQL the locking clause in this select does not prevent the duplicate it is there to prevent, in either case.

**3. The locking clause never reaches the server for a top-level cursor anyway.** An `update` of the adopted keyless table sent `select distinct "T1"."id" ..., "T1"."note" ... from "public"."nokeytest" as "T1" where ("T1"."id" = 1) order by "note" asc nulls first` - no locking clause, accepted by the server - and then failed on the key check, whose nested select carried `for update` for the same table variable in the same statement. The code says why: `SQLTable`'s constructor in `libraries/SQLDevice/Source/SQLDevice.cs` rebuilds the top-level select as a plain `Language.SQL.SelectExpression`, copying the select, from, where, group and having clauses, and that class has no `ForSpecifier` to copy. An `update` of an adopted table that *has* a key of its own likewise issued no locking clause anywhere in the run. So the clause this device sets reaches a server only where the translation nests the select inside a larger statement.

**4. The SQL Server device is unaffected, measured rather than assumed.** It writes the same intent as an `(updlock)` table hint on the table reference rather than as a clause of the select, and SQL Server accepts that beside `distinct` - both nested in an `exists` and at the top level (SQL Server LocalDB, `sqlcmd` 17). Nothing about that device changes.

## The correction

**Do not print the locking clause where the select cannot carry one.** The gate belongs in `TSQLTextEmitter.EmitSelectExpression`, which is the one place that sees the finished select and so the actual combination: emit the `for` clause only when the select clause is not `distinct` and there is no group or having clause.

The emitter rather than the translation site, for two reasons. It is where "this dialect has no statement that both de-duplicates and locks" is a fact about PostgreSQL rather than a fact about one plan, so the restriction is stated once and holds for every statement the device will ever build. And `distinct` can be set on a select *after* `PostgreSQLRetrieve` has set the locking clause on it, by two shared operators that reach into the retrieve's own select expression - `SQLProject` where the projection has to de-duplicate (`libraries/SQLDevice/Source/SQLOperators.cs`, the `DistinctRequired` arm) and `SQLJoin`'s semi-join arm where the right key is not unique - so a gate at the retrieve closes only the route measured today and leaves those two to fail the same way if they are ever reached with an updateable isolated retrieve under them.

Measured both ways in a worktree at `9e0ace93`, with the device assembly built into a copy of the runtime layout: with the emitter gate in place the insert lands (`Count` 2 then 3), a duplicate insert is still refused by the engine's own key constraint - *The table Nokeytest already has a row with Id (9) and Note "n"* - and the update and delete go out as `update`/`delete from "public"."nokeytest" where (("id" = $1) and ("note" = $2))`, with no locking clause anywhere in the run. An insert into an adopted table that has a key of its own still carries `for update` in its key check, so the clause is lost only where it could not have been printed. A gate at the translation site instead was measured to the same end for this reproduction, which is what makes the choice between them about the other two routes rather than about this one.

The key stays enforced either way: the engine checks it itself, with the `distinct` select, which is what refused the duplicate above. The imposed key was never enforced by the server - a table with no unique index has nothing to enforce it with - so no protection is being given up by not asking for a row lock that locks nothing.

## What not to do

Clearing `Distinct` where the shared `SQLExists` wraps a select in an `exists` also makes the insert succeed - `distinct` inside an `exists` cannot change the answer - and it is the wrong place. It changes the SQL that **every** SQL device emits, for a restriction only PostgreSQL has, and it closes only the `exists` route: a select nested in a `from` clause carries the same two clauses and is refused just as flatly (measurement 1).

Neither arm of this is a compatibility break. Nothing is being changed about D4 semantics, a class name, a file format, an error code or a port; and no deployment can depend on today's behaviour for such a table, because today every write to one fails.

## Tests

The live fixture is the reproduction - the defect is the server's refusal, and no server-free pass can see it. The golden corpus is the net that catches a regression without one.

`tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs` already has the pattern this needs, in `TheDeviceAdoptsATableWhoseOnlyUniqueIndexIsOverAnExpression`: create the table on the server with `SQLDevice.SQLExecute`, reconcile that one table by name (the fixture shares one database with the device-coverage corpus, so never the whole device), assert, and drop it in a `finally`. The new case creates a table with **no** unique index, reconciles it, and writes to it: insert a row, assert the row count rose, assert that inserting the same row again is refused, update it, delete it. CI provides a PostgreSQL server (`DATAPHOR_TEST_PGSQL` in `.github/workflows/build.yml`), so the case runs there; it skips itself with `Assert.Ignore` where the variable is unset, like its siblings.

The shared translation corpus in `tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs` can hold the emitted SQL with no server at all: a `Storage.IsImposedKey` tag declared by hand on a key makes the retrieve emit `distinct` exactly as reconciliation does - measured, `create table ImposedKeyProbe in <device> { ID : Integer, Note : String tags { Storage.Length = "10" }, key { ID, Note } tags { Storage.IsImposedKey = "true" } }` then `SQLDevice.D4ToSQL` returned `select distinct "T1"."ID" as "ID", "T1"."Note" as "Note" from "ImposedKeyProbe" as "T1"`. One statement case holding the `create table` and an `insert` into it, with the recorder armed for the key-check select the way `DML.Insert` arms it, gives one golden per device: the PostgreSQL one showing `distinct` with no locking clause, the SQL Server one showing `distinct` beside `(updlock)`, which is the pair that says the correction is the one device's. No existing golden moves - the corpus's other tables all have keys of their own, so none of their selects is `distinct` - and a golden that does move means something wider changed.

## Documentation

`docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md` owns this subject (which tables a device adopts and with what key) and already carries the imposed-key entries this sits beside. The entry says that writes to an adopted PostgreSQL table with no unique index now reach the server, that reads are unchanged, that the key is still checked by the engine, and that the device no longer asks PostgreSQL for a row lock on such a table - with the measurement that the lock prevented no duplicate. There is nothing literal for an application to search for, so the `Look for` cell takes the `nothing literal - <how to tell instead>` form: a table variable adopted from a PostgreSQL table that has no unique index, which `Script('<library>.<schema>.<table>')` shows by its key carrying `Storage.IsImposedKey`.

The `NOTE` now at the `ForSpecifier.Update` line asks exactly the two questions these measurements answer - whether a server accepts the nested locking clause, and whether it takes the lock the key check is asking for - so it is replaced rather than left to mislead the next reader: the clause is accepted except beside `distinct`, it locks nothing when the key check passes, and it is dropped by `SQLTable` for every top-level cursor. A second `NOTE` at the emitter gate carries the list of clauses PostgreSQL refuses a locking clause beside, so that a later reader widening the gate does not have to re-measure.

AGENTS.md records the size of the translation corpus - "A corpus of 41 cases (measured 2026-12-11 ...)" at the device-translation-goldens paragraph - so adding a case means re-measuring that figure with the command the sentence names.

## TODO

- Gate the `for` clause in `TSQLTextEmitter.EmitSelectExpression` (`libraries/PGSQLDevice/Source/Language.PGSQL/Emitter.cs`) on the select having no `distinct`, group clause or having clause, with a `NOTE` carrying the measured list of clauses PostgreSQL refuses a locking clause beside.
- Replace the stale `NOTE` at the `ForSpecifier.Update` line in `PostgreSQLRetrieve.Translate` (`libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLOperators.cs`) with what the measurements settled, and point it at the emitter gate.
- Add a `NOTE` at `SQLTable`'s constructor in `libraries/SQLDevice/Source/SQLDevice.cs` saying that the rebuilt select is a plain `Language.SQL.SelectExpression` and so carries no dialect clause a device set on the translated one - the PostgreSQL locking clause being the live case, measured.
- Add the live case to `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`: a server-created table with no unique index, reconciled by name, then insert, duplicate-insert refused, update, delete; dropped in a `finally`; `Assert.Ignore` where `DATAPHOR_TEST_PGSQL` is unset.
- Add the imposed-key statement case to the shared corpus in `tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs` and write both devices' goldens with `DATAPHOR_UPDATE_DEVICE_GOLDENS=1`, reading the diff before committing it.
- Re-measure the corpus size quoted in AGENTS.md with the command that sentence names, and correct the figure and its date.
- Add the migration-note entry to `docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md` and run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Build (`dotnet build Dataphor.slnx`), then run the targeted tests and name the filters in the handoff: `dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~DeviceTranslationGoldenTests"` for both devices' goldens, and the live fixture against a PostgreSQL server - a throwaway cluster is enough, `initdb` a trust-authentication one from `C:\Program Files\PostgreSQL\16\bin` on a spare port and point `DATAPHOR_TEST_PGSQL` at it - with `--filter "FullyQualifiedName~LivePGSQLDeviceTest"`. Report the before and after of the new live case.
