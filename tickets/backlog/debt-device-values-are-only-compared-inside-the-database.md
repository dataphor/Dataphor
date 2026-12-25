description: Nothing checks that a value of each kind - a money amount, a date, a flag, a picture - comes back unchanged after being stored in a SQL database. The tests that exist compare the value inside the database, so a value the database quietly altered is compared against a literal it altered the same way and the loss looks like a pass.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/libraries/TestFramework.Coverage.Devices/Documents/InsertDeviceCase.d4, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs
difficulty: medium
tradeoffs: The device-coverage corpus is deliberately the only oracle for what a device ought to do, and `LiveDeviceTest` says so in as many words, so a maintainer may reasonably hold that expectations written in C# are a second and unreviewed oracle; the cases proposed here also need a configured server to run at all, so they add coverage only where one is configured, and a single awkward value per type is a sample rather than a proof.
----
## What is not checked

A device stores a D4 value in a column whose SQL type it chose, and reads it back. Nothing in the suite asks whether what comes back is what went in.

The device-coverage corpus looks as though it does. Its cases write values into a table on the device and compare - but the comparison is part of the same D4 expression, so the engine pushes it into the database alongside the write. Both sides of the comparison are then the column's SQL type, and a value the column could not hold is compared with a literal the same conversion altered in the same way. The two agree, the case passes, and the value is gone.

That is not a hypothetical. It is how `bug-pgsql-device-money-loses-precision` hid: a PostgreSQL `Money` column held two decimal places where a D4 `Money` holds more, the corpus had a case writing `$0.128` into one and comparing it with `$0.128`, and that case passed for years with `$0.13` in the column. It took a case written by hand - read the row into the engine first, compare there - to see it, and that is the only kind of case that can.

Two more defects of the same shape have been found by hand on the same device in the last month, each in a place the corpus cannot reach: a `Time` column was written through a conversion the driver no longer performs, and a binary column could not be created at all. Each was fixed with a case of its own in `LivePGSQLDeviceTest`. There is no general case, so the next type to lose a value will be found the same way: by someone wondering.

## What would catch the class

One case per D4 scalar type a device maps, each the same shape:

- create a one-column table on the device, so the device chooses the column's SQL type as it would for an application;
- write one value chosen to be **awkward for the SQL type the device picked** rather than a round number - more decimal places than the column's scale, a sub-second time, a magnitude near the type's edge, a string with characters outside the database's single-byte code page;
- read the row **into the engine** and compare it there, where the comparison is the engine's own and nothing is pushed into the database;
- report the D4 type, the native column type and both values when it fails, since the useful part of such a failure is which representation lost what.

The same set should run against both SQL devices, which have different native types for the same D4 types and so lose different values. Like the live cases beside it, the set is ignored unless a server is configured.

Choosing each awkward value is the whole of the work and is where the judgement is: a value that the type genuinely cannot hold is not a defect to find but a limit to record, so each case's value and the reason for it belong in the case.

## What this is evidence of

The underlying question is whether a device's declared column type is required to hold every value of the D4 type it was chosen for, and nothing in the specification says. Where it cannot - a PostgreSQL `decimal(28, 8)` column rounds a `Money` amount past eight decimal places, as it does a `Decimal` - the honest outcome is a recorded limit rather than a green test. A set of cases like this one makes the limits visible all at once instead of one bug ticket at a time, which is why it is worth more than the three point fixes it would have replaced.

## A SQL Server `Money` keeps four decimal places (added 24 December 2026 by `device-corpus-expectations-the-engine-contradicts`)

The SQL Server device declares a D4 `Money` column as SQL Server's own `money` (`MSSQLMoney` in `MSSQLTypes.cs`) and translates `ToMoney(Decimal)` to `Convert(money, ...)` (`MSSQLToMoney` in `MSSQLOperators.cs`). That type has four decimal places; the engine's `Money` is a decimal and does not round. Measured with `sqlcmd` on SQL Server 2016 LocalDB, running that conversion directly rather than through the device: -0.32769 becomes -0.3277 and -21474.83649 becomes -21474.8365, where the engine keeps every digit. This is the same loss the PostgreSQL column had at two places, and nothing reports it. The device-coverage check over `ToMoney(Decimal)` (955 in a run's report) fails for another reason, its recorded answers being rounded to two places, so it does not show this one. Whether the column type should change is the question the paragraph above asks: `money` is the type existing databases already have.
