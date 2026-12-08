description: SQL Server's modern date-and-time column type, the one Microsoft has recommended for over a decade, cannot be used from Dataphor at all - a table using it reconciles without that column. Giving Dataphor a date-and-time type that keeps the full precision would let such a schema be used as it stands.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs, libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/SQLDevice/Documents/Register.d4, tests/DAE.Server.Tests/MSSQLVersionMatrixTest.cs
tradeoffs: It adds a D4 type and a set of operators to a shipped library for the benefit of schemas Dataphor did not create, which is a permanent widening of the surface every later release has to keep working; the cheaper answers - a SQL Server view that casts the column to `datetime`, or `alter column` in SQL Server - cost a deployment one object and nothing here, so a maintainer may reasonably decide the platform should not grow a type for this.
----
## What a deployment runs into

SQL Server has had `datetime2` since 2008, and Microsoft's own guidance has recommended it in place of `datetime` ever since: it holds a wider range of dates and up to 100-nanosecond resolution where `datetime` rounds to about three and a third milliseconds. A schema written any time in the last decade is likely to use it.

Dataphor cannot see such a column. The SQL Server device maps `datetime`, `date` and `time` and not `datetime2`, so a table using it reconciles into a D4 table variable without that column: nothing in Dataphor can read it, write it or show it. Once `bug-mssql-device-drops-datetime2-columns` lands, the device at least says which columns it left out, in the server log and in a tag on the table variable - but it still leaves them out. A deployment adopting such a schema today has two workarounds, both outside Dataphor: expose the table through a SQL Server view that casts the column to `datetime`, which loses the sub-second precision anyway, or alter the column in SQL Server to `datetime`, which may not be the deployment's to do.

What would close the gap is a date-and-time type in Dataphor that keeps the precision, so a `datetime2` column reconciles into something that behaves correctly end to end.

## Why it is not a one-line fix

D4's own `DateTime` is backed by ticks, so the *values* fit it. The obstruction is the device's type mapping, and it has three parts.

**A device maps one D4 type to one SQL type.** The SQL Server device registers `System.DateTime` to the class `MSSQLDateTime`, whose SQL type is `datetime`. That class deliberately truncates every value it reads to whole seconds, because that is what `datetime`'s coarse resolution needs to make a round trip stable, and it refuses dates before 1753, which is `datetime`'s floor and not `datetime2`'s. So a `datetime2` column reconciled as `System.DateTime` would arrive truncated to the second and would reject dates the column can hold - a wrong value where there is now a missing column, which is worse.

**The operator translations are written for `datetime`.** Every `DateTime` operator the device registers in its catalog script translates to T-SQL built around `datetime` - casts to it, a zero-date constant in it, `datepart` against it. A value that survived the read would lose the same precision the moment an operator touched it.

**So the honest shape is a type of its own.** The repository already has the pattern: `SQLDevice.MSSQLBinary` is a D4 type declared in a shipped library's registration script, with its own type map in each SQL device and its own operator declarations. The 2008 note still in `MSSQLTypes.cs` asks for exactly that - "we need an MSSQLDateTime2 mapping to support it". Whatever shape is chosen has to answer: where the D4 type is declared and what it is called; whether `System.DateTime` converts to and from it, and in which direction that conversion loses precision; which operators it supports and how each is translated; and what the PostgreSQL device, which has `timestamp` with microsecond resolution and the same one-map-per-type constraint, does with the same type.

## The adjacent question this ticket does not answer

Time zones. SQL Server's `datetimeoffset` and PostgreSQL's `timestamp with time zone` carry an offset, and **D4 has no time-zone-aware type at all**, so there is nothing to map them to without inventing a convention and hiding it in a device. Giving D4 such a type is a language change and a much larger decision than this ticket; the migration notes already record that nothing in the PostgreSQL device converts time zones. Until someone takes that decision, columns of those types stay unreconciled and - after `bug-mssql-device-drops-datetime2-columns` - reported. A deployment that must carry an offset can store it as a second column.

Keeping the two apart is deliberate: the precision half can be built with the mechanisms that exist, while the time-zone half cannot.
