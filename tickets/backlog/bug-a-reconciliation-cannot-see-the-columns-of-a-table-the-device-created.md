description: Asking Dataphor to bring its picture of a database table up to date fails for a table Dataphor created itself, because it takes every column of that table for a new one.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs
repro: verified
severity: edge-case
likelihood: unusual
tradeoffs: It needs a device whose reconciliation master is the device or both, over tables Dataphor created rather than adopted, and it changes nothing in the database; a deployment can avoid it by leaving the master as the server.
----
# A device takes the columns of its own tables for new ones

`SQLDevice.ColumnIndexFromNativeColumnName` finds a column by its `Storage.Name` tag and compares with an empty string where there is none. A column the device adopted has the tag; a column of a table created with `create table ... in <device>` does not. So when the database's table is reconciled into the catalog, no column matches and `ReconcileTable` tries to add them all.

## Measured

2026-12-25, on SQL Server 2016 LocalDB and PostgreSQL 16, with the code as it was before any change for `bug-a-unique-index-that-allows-repeated-nulls-is-adopted-as-a-key`. The device had `master = both` and its `Schema` set (`dbo`, `public`), so that it recognised its own tables:

```
create table M in D { A : Integer, B : Integer { nil }, V : Integer, key { A, B } };
Reconcile('<library>.D')
```

`Reconcile` returned an error row for the table: *Column "A" in table "M" cannot be created not nil because the column does not have a default definition.* The indexes in the database were unchanged.

Not measured: a table whose columns are all nilable, where the statement might add duplicates instead of failing, and `mode = { automatic }`, where `Device.CheckReconcile` raises the first error row instead of returning it.

## Expected

- A column with no `Storage.Name` tag is matched by the name the device gives it in the database (`ToSQLIdentifier`), in `ReconcileTable` and in the other callers of the method.
- Reconciling a table the device created, with nothing changed on either side, reports nothing and changes nothing.
