description: A Dataphor device that reaches its database over ODBC cannot send a time-of-day value at all - the attempt fails inside Dataphor before anything reaches the database - because the ODBC code asks for a kind of value that no part of Dataphor hands it.
prereq: bug-odbc-money-parameter-precision
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/ODBCConnection/Source/ODBCConnection.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, libraries/PGSQLConnection/Source/PostgreSQLCommand.cs, tests/DAE.Server.Tests/ODBCParameterTest.cs
repro: verified
severity: edge-case
likelihood: unusual
tradeoffs: ODBC is a deprioritized back end (decision D15), no device ships configured for it, and the fix is a choice about which of two libraries converts the value rather than a typo - so a maintainer may reasonably leave a loud, contained failure alone until someone actually runs a D4 Time column through an ODBC device.
----
## What is wrong

A D4 `Time` value sent as a query parameter over an ODBC connection never reaches the database. `ODBCCommand.PrepareParameters` describes such a parameter as `OdbcType.Time`, and the .NET ODBC provider then requires the value to be a `System.TimeSpan`; every Dataphor device hands over a `System.DateTime` instead, so the provider throws *Invalid cast from 'System.DateTime' to 'System.TimeSpan'* while binding, before any statement is sent. The failure is loud and immediate - no wrong value is ever stored or read - and it affects reading as much as writing, because a restriction on a `Time` column binds the same parameter.

Measured on 2026-12-08 against SQL Server 2016 LocalDB through `ODBC Driver 17 for SQL Server`, driving the real connection class on .NET 10. The same sweep found every other parameter arm of that method sound except the two that `bug-odbc-money-parameter-precision` fixes and the string arm that `device-mssql-string-parameters` owns.

## What makes this a decision rather than a typo

The two obvious one-line repairs were both measured, and only one of them works:

- **Hand the parameter a `TimeSpan` and keep `OdbcType.Time`.** Measured working: a `TimeSpan` bound this way lands correctly in the `datetime` column that the SQL Server device creates for a D4 `Time` (it arrives as `1900-01-01` plus the time, SQL Server's own zero date for a time-only value).
- **Switch the arm to `OdbcType.DateTime` and keep the `DateTime`.** Measured **not** working: a Dataphor time-only value carries the year 1, the provider sends it as a `datetime2`, and SQL Server refuses the conversion to `datetime` with *The conversion of a datetime2 data type to a datetime data type resulted in an out-of-range value*.

So the value has to change shape somewhere, and the question is where. The same question was answered for PostgreSQL by `device-pgsql-port`: it changed the **device's** scalar type (`PostgreSQLTime.FromScalar` now hands over a `TimeOnly`) and left a comment on the connection class declaring the contract - what reaches that parameter has to be a shape the driver converts. That answer is not available here unaltered, because the ODBC connection class is shared: the device whose `Time` column would be written over ODBC is the SQL Server device, and its scalar type must keep handing a `DateTime` to its own native connection, which wants exactly that. Changing the device would break the path that works to fix the one that does not.

The remaining shapes of a fix, for whoever takes this:

- Convert inside the ODBC command - override the value-setting step so that a `SQLTimeType` parameter's `DateTime` becomes its time of day - which keeps every device unchanged and puts the knowledge of the driver's requirement in the class that knows the driver. This is the one the measurement above supports.
- Or give the shared connection layer a declared contract for what a `SQLTimeType` parameter carries, and make each device meet it. Larger, and it touches classes that work today.

Either way the connection class should end up carrying a comment that says which shape it requires and why, as the PostgreSQL one now does.

Also worth knowing before choosing: a SQL Server `time` column cannot be reached through this driver path at all - binding anything to one fails with *Unknown SQL type - SS_TIME_EX* - but no Dataphor device creates one, so that is a dead end rather than a constraint.

## How it would be confirmed and pinned

`bug-odbc-money-parameter-precision` builds the fixture this belongs in: `tests/DAE.Server.Tests/ODBCParameterTest.cs`, which drives the ODBC connection class against whatever ODBC data source the environment variable `DATAPHOR_TEST_ODBC` names, and reports Inconclusive where none is set. A `SQLTimeType` case there is the reproduction, which is why that ticket is named as the prerequisite; nothing else about this work depends on it.
