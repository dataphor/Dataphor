description: A table that already exists in a PostgreSQL database and has a true/false column cannot be used from Dataphor. Dataphor takes the column but treats its values as numbers, so the database refuses every attempt to write to that column or to search on it.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceColumnTypeMappingTests.cs, tests/goldens/devices/PGSQL/
repro: static
severity: wrong-result
likelihood: normal-use
tradeoffs: The clean fix changes the column type a PostgreSQL device creates for every D4 Boolean from `integer` to `boolean`, which no existing PostgreSQL deployment's tables have, so it cannot be done quietly; and an application can sidestep the whole thing with a PostgreSQL view that casts the column, so a maintainer may reasonably decide to document that instead and leave the mapping alone.
----
## What is wrong

The PostgreSQL device's two answers about a `boolean` column disagree with each other.

Asked whether to take a column a PostgreSQL server reports as `boolean`, the device says yes and maps it to the D4 type `System.Boolean` (`ShouldIncludeColumn` and `FindScalarType` in `PostgreSQLDevice.cs`). But `System.Boolean` on this device is registered as `SQLDevice.SQLBoolean` (`SystemCatalog.d4`, first entry), whose native type is **`integer`** and whose value conversions are integers in both directions: `FromScalar` returns 1 or 0, `GetSQLType` returns `SQLIntegerType`, and `ToLiteral` writes `cast(1 as integer)`. So the device, having adopted a `boolean` column, then writes and compares it as an integer. PostgreSQL has no implicit conversion between `boolean` and `integer`, so:

- an insert or update binds an integer parameter to a `boolean` column, which PostgreSQL refuses (`column "..." is of type boolean but expression is of type integer`);
- a restriction, key check or join the device pushes down emits `"Column" = cast(1 as integer)`, which PostgreSQL refuses too (`42883: operator does not exist: boolean = integer`).

Reading the column works, because `SQLBoolean.ToScalar` calls `Convert.ToBoolean` and takes a real boolean happily. So a table variable adopted from a PostgreSQL schema with a true/false column can be listed and nothing else.

The device has the right class already written and turned off. `PostgreSQLDevice.PostgreSQLBoolean` (`PostgreSQLTypes.cs`) declares the native type `boolean`, returns `SQLBooleanType`, and accepts either a boolean or an integer on the way in; `PostgreSQLCommand` already binds `SQLBooleanType`. Its registration sits commented out in `SystemCatalog.d4` immediately below the live `SQLBoolean` one, and four `System.ToBoolean` operators mapped to the device's `PostgreSQLToBit` class sit commented out further down the same script. Nothing records why any of it was turned off. The live block is the type and three value accessors; the commented block is the same four lines with the type class swapped, plus three `AsString` operators whose translation strings are T-SQL (`Convert(BigInt, {0})`), which is to say the commented block is not something to uncomment wholesale - the three `AsString` lines would register SQL no PostgreSQL server accepts, and the live Boolean has no `AsString` mapping at all today.

This is reconciliation-only. A table the device **creates** for a D4 `Boolean` column gets an `integer` column (visible in `tests/goldens/devices/PGSQL/Table.AllTypes.sql`, where the D4 `Boolean` column `Flag` is `integer not null`), and everything about it is consistent - which is why the device-coverage corpus, whose tables the device creates itself, passes its Boolean cases against live PostgreSQL servers while this defect sits beside it unseen. It only bites a deployment that points a device at a schema it did not create.

The same mismatch exists on the SQL Server device - it also maps `bit` to `System.Boolean` and also creates `integer` - and is harmless there, because T-SQL converts between `bit` and `int` implicitly. That is a fact about the dialects rather than something measured here.

## What a fix has to decide

**Register the device's own `PostgreSQLBoolean`.** Change the live block's type class to it - four lines, three of which are unchanged - and the column type, the literal, the parameter and the reconciled column all agree on `boolean`. The cost is the one every change of this kind on this device carries: every `Boolean` column a PostgreSQL device has already created is an `integer` column, so after the change the device's `create table` disagrees with the schema it created itself, an adopted `integer` column still arrives as a D4 `Integer` (which it does today), and the device's translation goldens move. Whether the four commented-out `System.ToBoolean` operators belong in the same change has to be decided with it - `PostgreSQLToBit` writes the device's own conversion and nothing uses it today - and the three commented `AsString` lines beside the type should be left where they are or written for PostgreSQL, not carried over.

**Or stop taking the column.** Remove `boolean` from `ShouldIncludeColumn`, and an adopted `boolean` column is left out and reported, like the three time types. That is honest and loses the column, which for a true/false flag an application needs is not much better than a column it cannot write.

**Or leave it and say so.** A deployment can expose the column through a PostgreSQL view that casts it to `integer` and point the device at the view, which is the remedy the migration notes already offer for an unmapped type. That is the cheapest and it leaves a trap set.

The first is the one that makes the device's two directions agree, and it is the same shape of decision as `bug-pgsql-device-time-is-timestamp` - a native column type this device has been creating for years against a D4 type whose operators were written for something else. The two are separate defects at separate registrations, but whoever takes either should read both, because the compatibility argument is one argument and a deployment would rather absorb one change of column type than two.

## How to reproduce

No PostgreSQL server was reachable from the run that found this (`repro: static`); it is read out of the registration, the type class and the goldens. What would settle it, in `LivePGSQLDeviceTest` beside the cases that already run against a container:

- create `create table flags (id integer primary key, ok boolean)` on the server directly,
- reconcile the device, and check the column arrives as a D4 `Boolean`,
- insert a row through D4 and expect today's failure,
- restrict on the column through D4 and expect the `42883` failure.

`DeviceColumnTypeMappingTests` already pins the mapping half (`boolean -> System.Boolean`, with a remark pointing here), so a fix that changes which D4 type a `boolean` column becomes has to change that case deliberately - and a fix that keeps the D4 type and changes the native type does not touch it at all.
