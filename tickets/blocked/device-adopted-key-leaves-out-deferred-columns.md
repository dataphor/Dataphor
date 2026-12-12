description: When Dataphor takes over a table that already exists in a database and that table has no rule saying which of its columns identify a row, Dataphor invents one - and leaves out the columns holding large text or binary values. The invented rule is then not true of the rows Dataphor itself reads back, so changing one row can change another. Every way of fixing that costs something, so the choice needs a decision.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLOperators.cs, libraries/SQLDevice/Documents/Register.d4
----
**Blocked because the architecture is silent and every available answer costs something a deployment has today.** What unblocks it: a decision between the three options below - refuse such a table (recommended), leave it as it is with a warning, or build a read-only adoption - and whether it is settled before `bug-a-postgresql-table-with-no-key-of-its-own-cannot-be-written` lands, because that fix is what turns this from a loud failure into a silent one on PostgreSQL.

## What is wrong, in plain terms

A device adopting an existing SQL table has to give the D4 table variable a key, because D4 has no table without one. Where the table declares no unique index of its own, the device invents one over the table's columns and the read of that table is emitted as `select distinct`, which is what makes the invented key true: a relation has no duplicate rows, so de-duplicating the read makes the claim honest.

The invention leaves out one kind of column. A column the device marks for deferred reading - `text` and `bytea` on the PostgreSQL device, `text` and `image` on the SQL Server device - is skipped when the key is built (`Storage.Deferred`, in the imposing loop at the end of `SQLDevice.GetDeviceCatalog`), while the `distinct` still covers every column. So the key is over fewer columns than the read de-duplicates on, and the engine ends up holding a key that the rows it reads do not satisfy.

Measured on PostgreSQL 16.2 through a device whose reconciliation master is the device, on the code at `c8590914`:

```sql
create table deftest (id integer not null, note text);
insert into deftest values (1, 'a'), (1, 'b');
```

It adopts as `key { id }`, generated, `Storage.IsImposedKey`, with `note` carrying `Storage.Deferred`. The device then reads **both rows**, so `Count(deftest where id = 1)` is 2 for a table variable whose declared key says it can be at most 1. The engine acts on a declared key: it uses it to say which row a cursor is on and to build the `where` clause of an update or a delete. With `key { id }` over two rows that share `id`, writing one of them writes both.

Today on PostgreSQL that is masked, because every write to a table with an invented key fails first (*FOR UPDATE is not allowed with DISTINCT clause* - `bug-a-postgresql-table-with-no-key-of-its-own-cannot-be-written`). On the SQL Server device the same intent is written as an `(updlock)` table hint rather than a clause of the select, which T-SQL accepts beside `distinct`, so there the writes are expected to go through - not measured.

## Why there is no cost-free answer

- **The column cannot simply be put into the key.** Measured: with the imposed key built over every column including the deferred one, the table is refused anyway - `SQLDevice.CheckSupported` requires that the device can compare every key column, and neither SQL device compares `SQLDevice.SQLText`. The engine declares no `iCompare(SQLText, SQLText)` at all (it is commented out in `libraries/SQLDevice/Documents/Register.d4`, as it is for the binary types) and no device operator maps one. `feat-let-a-sql-device-key-a-binary-column` in `backlog/` is the ticket that would change that, for the binary types; it does not cover `SQLText` today.
- **The `distinct` cannot cover the key columns only.** `select distinct on (...)` is PostgreSQL-only and the shared layer emits this statement for both devices.
- **Dropping the `distinct` makes it worse**, not better: the read would then return SQL duplicate rows as well, and the key would be false of more of them.

## The three options

**Recommended: refuse such a table, and say why.** Treat it exactly as `bug-an-excluded-column-costs-a-reconciled-table-its-key` now treats a table whose own unique index named an excluded column: report it, impose nothing, and refuse that one table so `Reconcile` returns an error row naming it and every other table on the device adopts. The deployment's remedies are both one statement on the server - `create unique index` on the columns that do identify a row, or a view that exposes the table with its large column cast to a bounded type - and it finds out at adoption time rather than after a write has gone wrong. The set this takes away is narrow: a table with **no** unique index at all *and* a deferred column. Such a table is of limited use in Dataphor either way, and on PostgreSQL it cannot be written today.

The proposed wording for the architecture page, to follow the sentence about the key a device table infers:

> The key a device table *adopts* is the table's own. Where the device cannot hold that key - because a column of it is one the device excluded, or one it cannot compare - the table is not adopted, and the reconciliation says so per table. The key the device imposes where a table declares no unique index of its own is sound only because it covers every column and the read de-duplicates on them; a key over fewer columns than that is a claim the read does not make true.

**Alternative: leave the behaviour and add the warning.** The device reports, in the instance log and in a tag on the table variable, that the imposed key does not cover the deferred columns and that row identity on this table variable is therefore not reliable. Nothing a deployment has stops working. The hazard stays, in a place nobody reads at the moment they write.

**Alternative: adopt it read-only.** The reads are correct - the `distinct` covers every column, so no row is hidden - and only the writes and the key-positioned cursors are unsound, so a table variable that could be read and not written would lose nothing. There is no mechanism for that: `ReadOnly` in `Schema.TableVar.cs` is a characteristic of a *column*, and `DeviceCapability` is a property of a device rather than of one table. This option is a feature to design, not a choice to make, and it is the only one that keeps both the table and the soundness.

## If nothing is decided

The arm stays as it is: tables with a large text or binary column and no unique index go on adopting with a key that is false, every release. `bug-an-excluded-column-costs-a-reconciled-table-its-key` leaves a `NOTE:` at the site with this measurement in it, so the knowledge is not lost; what is lost is the chance to settle it before the PostgreSQL write failure is fixed and the wrong writes become possible there too.

## How reversible

The recommended option is reversible in one commit either way - it is a condition on one loop and a raise in one override, with no change to a stored catalog, a file format or an error code already in use. What is not reversible is a write that went to two rows instead of one in a deployment's own database.
