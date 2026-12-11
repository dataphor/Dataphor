description: When Dataphor takes over a table that already exists in a database and has to leave one of its columns out, it also throws away the table's uniqueness rule if that column was part of it, and invents a different one over the columns that remain - without saying so. Rows then go missing from what Dataphor shows of the table, and on PostgreSQL every attempt to write to it fails.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLOperators.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/users-guide/dataphor-service.md, docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md
repro: verified
difficulty: hard
----
<!-- resume-note -->
RESUME: A prior agent run on this ticket did not complete.
  Prior run: 2026-12-11T16:25:52.279Z (agent: claude)
  Log file: C:\Projects\DataphorModernized\modernization\tickets\.logs\bug-an-excluded-column-costs-a-reconciled-table-its-key.fix.2026-12-11T16-25-52-279Z.log
Read the log to see what was done. Resume where it left off.
If the prior run hit a timeout or repeated error, be cautious not to rush into the same situation.
<!-- /resume-note -->
## What is wrong

Pointing a device at a database it did not create - reconciliation whose master is the device - builds a D4 table variable per SQL table. Two parts of that act on their own and contradict each other when they meet.

A column whose SQL type the device does not map is left out of the table variable, and said so: `SQLDevice.GetDeviceTables` asks `ShouldIncludeColumn` and reports every rejection through `ReportExcludedColumn` - a warning per column in the instance log, and a `Storage.ExcludedColumns` tag on the table variable. That is deliberate and documented.

Then `SQLDevice.GetDeviceIndexes` reads the table's indexes, and an index naming a column that is not on the table variable is **dropped silently** - a column the loop cannot find on the table variable takes the `else` of its `columnIndex >= 0` test, which sets `shouldIncludeIndex = false`, and nothing is logged or tagged. If the table's only unique index was the one naming the excluded column, the table variable now has no key at all, and the last thing `GetDeviceCatalog` does is impose one: a generated key over every non-deferred column, tagged `Storage.IsImposedKey`.

That imposed key is right for the case it was written for - a table that declares no unique index, where a key over all its columns is the only sound choice. It is wrong here, because the table *does* have a unique index and the device simply cannot see one of its columns. The result is a table variable whose declared key is false of the data.

Two things go wrong downstream, because `Storage.IsImposedKey` is not just metadata. `SQLOperators.cs` (and each device's copy of the same expression) emits **`select distinct`** for a base table variable whose single key carries that tag:

```
selectExpression.SelectClause.Distinct =
    (tableVar.Keys.Count == 1) &&
    Convert.ToBoolean(D4.MetaData.GetTag(tableVar.Keys[0].MetaData, "Storage.IsImposedKey", "false"));
```

So rows that differ only in the excluded column collapse into one on the way out, and the key check the engine runs before an insert opens a `select ... for update` over the same expression, which PostgreSQL refuses outright when the select is `distinct`.

**Measured**, PostgreSQL 16.2 on a local cluster, through the device `LivePGSQLDeviceTest` builds, on the commit that landed `ticket(implement): bug-pgsql-device-boolean-column-is-an-integer`:

```sql
create table fk2booltest (id integer not null, ok boolean not null default false, note varchar(10), primary key (id, ok));
insert into fk2booltest values (1, true, 'x'), (1, false, 'x'), (3, true, 'z');
```

| What | Result |
|---|---|
| `Reconcile('<device>', 'fk2booltest')` | no error reported |
| the table variable's columns | `id, note` - `Storage.ExcludedColumns = "ok boolean"`, as intended |
| its keys | `key { id, note }`, generated, `Storage.IsImposedKey` - **the primary key `(id, ok)` is gone and nothing says so** |
| `Count(<the table variable>)` | **2**, where the table holds 3 rows |
| `insert row { 9 id, 'n' note }` | fails: *0A000: FOR UPDATE is not allowed with DISTINCT clause*, wrapped as a device transaction failure |

With the two `boolean` arms put back in `PostgreSQLDevice.cs` (a scratch patch at the same commit), the same table reconciles to columns `id, ok, note` with `key { id, ok }` and no imposed key. So the exclusion is what turns a sound table variable into this one - but the exclusion is not the defect, and reverting it would only move the hazard back to the column itself.

## Why this is a class and not one device's accident

Nothing above is specific to `boolean` or to PostgreSQL. Any excluded column reaches it: `time with time zone` and `timestamp with time zone` on the PostgreSQL device, `datetime2`, `datetimeoffset`, `xml`, `geography` and `sql_variant` on the SQL Server device, and a user-defined type on either. What changed on 9 December 2026 is the *likelihood*: a flag column inside a unique index - `unique (parent_id, is_default)`, `primary key (id, ok)` - is an ordinary thing for a hand-written schema to have, where a key over a time-zone-aware timestamp is not.

The row loss is device-independent, the `distinct` being emitted by the shared layer. The write failure as measured is PostgreSQL's wording; the SQL Server device adds an `(updlock)` hint rather than `for update`, so that half was not measured there and may fail differently or not at all.

## What the fix has to settle

One decision, and it belongs to whoever takes this rather than to this ticket: **what a reconciliation should do when an excluded column participates in a unique index.** The shapes worth weighing, with what each costs:

- **Report the dropped index the way the excluded column is reported, and refuse to impose a key in its place.** A table variable with no key is itself a problem the engine has to accept (see `bug-a-keyless-table-of-pictures-cannot-be-created-in-a-device`), but it fails honestly rather than hiding rows.
- **Leave the whole table out of the reconciliation and say so**, as the column is. Loses tables that would otherwise be usable read-only.
- **Keep the imposed key only where it is sound** - distinguish "the table declares no unique index", which is what the imposed key was written for, from "the declared index names a column we dropped".

Whatever is chosen, two things are requirements rather than options. The silence has to go: a dropped index is exactly as consequential as a dropped column and the mechanism for saying so already exists beside it. And a table variable must not be given a key that the database does not enforce, because the engine treats a declared key as true - for row identity, for the `distinct` above, and for the key check before a write.

## What a reproduction looks like

The lowest layer that shows it is a live reconciliation, and `LivePGSQLDeviceTest` already has every helper needed - `ReconcileOneTable`, `FindReconciledTableVar`, `DropTheTable`, and the `SQLDevice.SQLExecute` route for creating a table on the server rather than through the device. `TheDeviceLeavesABooleanColumnOutAndSaysSo` is the case to copy; the table above, its three rows, and the two measurements in the table above are the assertions.

## Where it is already written down

The hazard is recorded as a caveat for a deployment in two places, both naming this ticket, and both should be rewritten to the new behaviour when this lands: the `boolean`-exclusion entry on `docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md`, and the *Adopting a PostgreSQL schema the device did not create* section of `docs/users-guide/dataphor-service.md`.
