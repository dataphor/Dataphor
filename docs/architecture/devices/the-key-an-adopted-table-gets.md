# The key an adopted table gets

What key a SQL Server or PostgreSQL device gives a table variable it builds from a table it did not create, and when it refuses the table instead. Part of the [Dataphor architecture](../../architecture.md); what a device does with the plan nodes it claims is on the parent page, [devices.md](../devices.md).

**A D4 key promises that no two rows agree on its columns, a nil counting as one value.** The engine says which row a cursor is on by a key, and builds the `where` clause of an update or a delete from one. Where the key is false of the table's rows, a change to one row changes every row that shares its values. So a reconciliation whose master is the device makes a unique index a key only as far as the index keeps that promise (`SQLDevice.GetDeviceIndexes`):

| Unique index in the database | On the table variable |
|---|---|
| holds every row of the table, and either no column is nullable or two nulls count as equal | a key |
| over a nullable column, two nulls counting as different: PostgreSQL, unless the index is declared `nulls not distinct` | a sparse key (`DAE.IsSparse`) |
| does not hold every row of the table: it has a `where` clause, is disabled (SQL Server) or invalid (PostgreSQL), or belongs to a PostgreSQL table with child tables (`inherits`), whose rows a read of the parent returns | nothing; logged, and listed in `Storage.ExcludedKeys` |
| names a column the table variable does not have, because the device does not map its type | the same |

**A sparse key has the rule the PostgreSQL index has:** it is enforced only among rows with a value in every column of it. The engine still refuses a real duplicate before the database does, and a D4 reference may name those columns, but the engine never finds a row by a sparse key.

**An index that does not hold every row is not made an order either.** `ReconcileTable` drops from the database an order the D4 table variable does not have, so the script `DeviceReconciliationScript` writes would drop the index. A *non-unique* index is made an order whatever its `where` clause.

**There is one key for each set of columns** (`AttachKey`). Where a sparse key and a dense one - one that is not sparse - cover the same columns, only the dense one is kept, because it says everything the sparse one does.

## A table left with no dense key

Such a table is treated as one with no unique index: the reconciliation *imposes* a key over every column (`Storage.IsImposedKey`). The imposed key is true only because it covers the whole table and the device reads the table with `select distinct`: a relation has no duplicate rows, and SQL's do not belong to it. `SQLDevice.MustReadDistinct` decides that for the shared `Retrieve` translation and for each device's own: some key is imposed, and every other dense key is too. A sparse key beside the imposed one does not count.

**A key over fewer columns is a claim the read does not make true**, so none is imposed where one would be:

- A column whose type the device does not map is left out of the table variable (`ShouldIncludeColumn`, `Storage.ExcludedColumns`). The `distinct` would then compare only the columns that are left, and hide rows that differ.
- A `Storage.Deferred` column is read as a stream and cannot be compared, so it is inside the `distinct` and outside the key. A write by that key can act on more than one row.

`CreateDeviceTableInServer` refuses such a table with error 126126, naming each index and column that cost it a key. `Device.Reconcile` catches that for each object, so the result is one error row and the rest of the device adopts. Adopting it without a key is not the alternative: a base table variable with no keys crashes the engine (`debt-a-keyless-table-variable-crashes-the-engine`). Losing an index does not refuse a table by itself. The PostgreSQL query gives the text of an indexed expression where a column's name would be, which no column has; that costs the table variable no column, so the imposed key covers the table and it adopts.

## Reconciling again

PostgreSQL enforces a D4 key `{ A, B }` with a nilable `B` by an ordinary unique index, which reads back as a sparse key. So `ReconcileTable` does not take a sparse and a dense key over the same columns for a difference; if it did, `DeviceReconciliationScript` would always propose to rebuild that index. The exception is a sparse key declared in D4 whose index in the database refuses rows the key allows: the script replaces that index with one that is not unique. Nor is an imposed key added to a table variable that has a dense key of its own.

A reconciliation never drops a key from a table variable, so one adopted with a false key by an earlier release keeps it until it is dropped and reconciled again.

## What the index query says

The query is a device setting, `DeviceIndexesExpression`, and a deployment may have written its own. Two of its columns are therefore optional and count as 0 where they are missing: `IsPartial`, which is 1 where the index does not hold every row, and `NullsAreDistinct`, which is 1 where the rows with a null in the index are exempt from it. A query without them behaves as it did before they existed: every unique index becomes a dense key. The comment at the top of `SQLDevice.cs` describes the whole result.

The PostgreSQL query takes a column's name from the table, not from `pg_attribute`'s entry for the index. That entry keeps the old name when the column is renamed, and has a made-up name for an expression (`lower` for `lower(name)`); either can be the name of another column, and the key would then be over the wrong one.
