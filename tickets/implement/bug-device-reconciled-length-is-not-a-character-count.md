description: When Dataphor adopts a table that a database server already holds, it records the wrong width for some text columns - twice the real width on SQL Server, and zero for a PostgreSQL column declared with no limit at all - so Dataphor either accepts text the server will refuse or refuses every value but the empty string.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLTypes.cs, libraries/PGSQLConnection/Source/PostgreSQLCommand.cs, tests/DAE.Server.Tests/MSSQLVersionMatrixTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/users-guide/dataphor-service.md, docs/migration-notes/devices-and-connections.md
repro: verified
difficulty: medium
----
## The invariant one piece of code reads and two devices break

Pointing a device at a database Dataphor did not create - *reconciliation* with the device as master - is how a deployment adopts an existing schema. Each device runs a query against the server's own catalog views that returns one row per column, and one of that row's values is called `Length`. `SQLDevice.GetDeviceTables` (`libraries/SQLDevice/Source/SQLDevice.cs`, around line 2437) reads it and does three things with it: it is written onto the D4 column as its `Storage.Length` tag, it becomes the column's `Frontend.Width`, and - this is the part that bites - it is compiled into a column constraint named `LengthValid`, asserting `Length(value) <= <that number>`.

So the number has to mean one thing: **the column's capacity in characters, or a negative number to mean the server declared no bound.** That is the contract `GetDeviceTables` is written to, and the `if (length >= 0)` guard around the constraint is the proof - it is there because SQL Server reports -1 for an `(n)varchar(max)` column, where no length constraint is wanted at all.

Both SQL devices break that contract, in opposite directions, and `GetDeviceTables` cannot tell.

## Arm one: SQL Server reports bytes

`MSSQLDevice.GetDeviceTablesExpression` selects `convert(integer, sc.max_length) as Length` on SQL Server 9 and above, and `convert(integer, sc.length)` on the compatibility views below it. Both are **byte** counts. For `char` and `varchar` a byte is a character, so those are right by accident; for `nchar` and `nvarchar` the number is twice the column's width.

Measured three times over. `device-sqlserver-version-matrix` found it against SQL Server 2016 LocalDB, 2019 (LocalDB and a Linux container) and 2022, all four agreeing. `MSSQLVersionMatrixTest` pins it today, recording an `nvarchar(30)` column as a D4 `String` with `Storage.Length` 60. And re-measured on 2026-12-08 against SQL Server 2016 SP1 Express LocalDB (`13.0.4001.0`): a table the device itself created with an `nvarchar(40)` column reports `sys.columns.max_length` 80.

What a deployment gets from it: a D4 column that accepts a 45-character value for a column that holds 30, so the rejection arrives from SQL Server when the row is written rather than from Dataphor when the value is entered - for a user editing a form, a server error instead of a field-level message; for a batch insert, a failure partway through. It also makes every parameter sent against that column twice as wide as it needs to be, and any `nvarchar` column wider than 2,000 characters is described as `nvarchar(max)`, because the doubled number passes the 4,000-character limit a SQL Server parameter descriptor can name. Nothing is lost by that second part - a value still arrives intact, and an index key cannot be that wide anyway - but a plain parameter becomes a large-object one.

The fix is to report the column's character capacity. Where to put it is the one real choice, and there is a trap in each option:

- **In the two queries.** Natural, and it keeps one number right for all three of `GetDeviceTables`' uses. But the arithmetic has to leave -1 alone: in T-SQL `-1 / 2` is 0, so a naive `sc.max_length / 2` turns an `nvarchar(max)` column into a zero-length one and resurrects this ticket's other arm on SQL Server. Both query shapes need the same treatment, the pre-9 one included.
- **In `MSSQLDevice.FindScalarType`,** where the number is interpreted and written to the tag. Cleaner to read, but it fixes only the tag: `GetDeviceTables` computes `Frontend.Width` and `LengthValid` from its own `length` local, not from the tag the device just wrote, so the constraint would stay wrong. Taking this option means also making `GetDeviceTables` read the tag back - arguably the better architecture, the device's own reading of its server being the authoritative one, but a larger change that touches both devices.

## Arm two: PostgreSQL reports zero for "no bound"

PostgreSQL lets a text column be declared with no length at all - `character varying`, which is idiomatic there and holds a string of any length. `information_schema.columns.character_maximum_length` is null for such a column, and `PostgreSQLDevice.GetDeviceTablesExpression` collapses every null length to zero:

```
case
    when character_maximum_length is not null then character_maximum_length
    when numeric_precision is not null then numeric_precision
    when datetime_precision is not null then datetime_precision
    else 0
end as Length
```

`FindScalarType`'s `character varying` arm writes that number onto the column as its `Storage.Length` tag, so `GetDeviceTables` compiles `Length(value) <= 0` - a D4 column that accepts the empty string and **rejects every other value**, in the engine, before anything reaches the server. The same number becomes `Frontend.Width`, which comes out as 3 (the floor `GetDeviceTables` applies), so a form derived from that table variable shows a three-character field for a column that holds any string at all.

This arm is `static`: it was read out of the code while reviewing `bug-pgsql-device-drops-its-own-column-types`, and no PostgreSQL server was reachable from that run or from the one that wrote this ticket. What would confirm it is one case in `LivePGSQLDeviceTest`: create `t (c character varying)` on the server, reconcile the device, insert a one-character value through D4 and watch the engine refuse it.

The fix is for the query to say -1 where the server declared no bound, which is the same thing SQL Server already says for `(n)varchar(max)` and what the existing guard is waiting for. Note that 0 is also what that query reports for every type with no length of any kind - `bytea`, `text`, `date` - which is harmless only because none of their mapping arms writes a `Storage.Length` tag; a future arm that did would acquire this defect for free, so correcting the `else` rather than special-casing the text arm is the shape that retires the class.

## One hazard that applies to both arms

**-1 is load-bearing; do not replace it with an absent tag.** Leaving the `Storage.Length` tag off an unbounded column looks tidier, and it would give the honest result for `Frontend.Width` and `LengthValid`, neither of which is produced without the tag. But `SQLString.GetLength` (`libraries/SQLDevice/Source/SQLTypes.cs`) defaults a missing `Storage.Length` to **20**, so a parameter sent against that column would be declared 20 characters wide and would silently narrow the value - trading a constraint that is too tight for data loss, which is a worse defect than the one being fixed. SQL Server's side already handles -1 correctly: `MSSQLCommand.NVarCharDescriptor` turns a length at or below 0 into `nvarchar(max)`. The PostgreSQL side is unchecked - `PostgreSQLCommand.PrepareParameters` passes the length straight to `NpgsqlParameter.Size` - and what Npgsql does with -1 has not been measured. Measure it before relying on it.

## Why this is one ticket with two arms

Same site - a device's reconciliation query and the one piece of code that reads it - and the same invariant, broken two ways. A byte count on SQL Server and a zero-for-null on PostgreSQL are indistinguishable to `GetDeviceTables`, which is why both have to be corrected for the guard it already carries to mean anything.

**Land this before `bug-mssql-device-text-columns-lose-characters`** if the order is yours to choose. That ticket makes the SQL Server device create `nvarchar` columns, which turns arm one's byte count from something only an adopted schema meets into something Dataphor's own tables meet too. Neither ticket breaks the other, so this is a preference rather than a prerequisite, and that is why no `prereq:` is declared.

## Tests

The reproduction for arm one exists and has to change: `MSSQLVersionMatrixTest`'s expectation for `NVarcharColumn` goes from `("System.String", "60")` to `("System.String", "30")`, and that is the one edit to that fixture which is correct to make. Arm two needs a case of its own in `LivePGSQLDeviceTest` - the one named under "What would confirm it" above - which reports Inconclusive with no server configured and runs in CI, where a PostgreSQL 14 service is started.

No new offline test. `debt-offline-device-reconciliation-tests` in `backlog/` owns the harness that would let reconciliation be tested with no server at all; this ticket should not build it.

## TODO

- Decide which of the two placements the SQL Server arm takes, and write the reason at the site. If the queries are changed, handle -1 explicitly in both query shapes rather than relying on integer division.
- Correct the SQL Server reconciliation so that an `nchar` or `nvarchar` column's reported `Length` is its width in characters, and an `(n)varchar(max)` column still reports -1.
- Correct the PostgreSQL reconciliation query so that a column the server declares with no length bound reports -1 rather than 0, for every type and not only the text ones.
- Measure what Npgsql does with `NpgsqlParameter.Size = -1` before letting an unbounded PostgreSQL column's parameter take that path. If it refuses, say what the device does instead and record the measurement at the site.
- Change `MSSQLVersionMatrixTest`'s `NVarcharColumn` expectation from 60 to 30.
- Add the `character varying` case to `LivePGSQLDeviceTest`: create the column on the server, reconcile, insert a one-character value through D4, assert the engine accepts it.
- Update `docs/users-guide/dataphor-service.md`. Its "Adopting a schema the device did not create" section says a Unicode column reconciles twice as wide as it is and that a release fixing it will say so in the migration notes; that paragraph goes.
- Add a migration-notes entry to `docs/migration-notes/devices-and-connections.md` - the length constraint on a reconciled column changes, which an application can notice - with a `Look for` cell naming `Storage.Length`, `LengthValid`, `nvarchar` and `character varying`, and run `python tools/docs-migration-notes/check_notes.py`.
- Targeted tests: build, then run `MSSQLVersionMatrixTest`, `LivePGSQLDeviceTest` and both device translation golden fixtures by `--filter`, with `DATAPHOR_TEST_MSSQL` set (`(localdb)\MSSQLLocalDB` works, after `sqllocaldb start MSSQLLocalDB`) and `DATAPHOR_TEST_PGSQL` if a server can be had. Name the filters used in the handoff.
