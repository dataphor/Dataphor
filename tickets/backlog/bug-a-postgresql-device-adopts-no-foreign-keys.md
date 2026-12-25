description: When Dataphor takes over an existing PostgreSQL database it brings in the tables but none of the links between them, and says nothing, so the forms it builds offer no way to look up a related row.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md
repro: verified
severity: wrong-result
likelihood: normal-use
tradeoffs: 3.1 did the same, so no application relies on these references being there; adopting them adds references to schemas that have run without them, and the forms derived from those tables change.
----
# A PostgreSQL device adopts no foreign keys

`SQLDevice.GetDeviceForeignKeys` turns each foreign key of the database into a D4 reference. It reads the nine columns that the comment at the top of `SQLDevice.cs` describes, by position, and `SourceTableSchema` is the third. The query in `PostgreSQLDevice.GetDeviceForeignKeysExpression` returns eight columns and leaves that one out. Every position after it is one off, so the table names it looks up are column names, no table is found, and every foreign key is passed by without an error or a line in the log.

## Measured

2026-12-25, on PostgreSQL 16 and SQL Server 2016 LocalDB, before and after the change for `bug-a-unique-index-that-allows-repeated-nulls-is-adopted-as-a-key`, with `Reconcile` over a whole device whose master was the device or both:

- PostgreSQL, a one-column foreign key to a primary key and a two-column one to a unique constraint: all the tables adopted, no reference, no error.
- SQL Server, a one-column foreign key to a primary key: the reference was adopted.

By reading, `AvailableReferences` is empty on PostgreSQL for the same reason.

## A second fault in the same query

Adding the missing column is not enough. The query joins `key_column_usage` to `constraint_column_usage` on the constraint's name alone, so a foreign key of two columns returns four rows, each source column paired with each target column. Two tables that each have a constraint of the same name, which PostgreSQL allows, are mixed as well. `information_schema.constraint_column_usage` also shows only the tables the login owns.

`pg_constraint` has the pairs in order. This was run by hand on PostgreSQL 16 and returned one row for each column of each key:

```
from pg_constraint c
    cross join lateral unnest(c.conkey, c.confkey) with ordinality as k(source, target, ord)
where c.contype = 'f'
```

## Expected

- Adopting a PostgreSQL schema gives a D4 reference for each foreign key between two adopted tables, with its columns paired in order, as on SQL Server.
- A foreign key to a table or a column that was not adopted is passed by, as today.
- A live case on each server covers a key of one column and one of two. No test covers an adopted reference today.
- A migration note: an application whose PostgreSQL schema is reconciled again gains references, and the forms derived from those tables change.
