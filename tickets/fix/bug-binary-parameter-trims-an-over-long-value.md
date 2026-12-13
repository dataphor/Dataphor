description: When an application stores a piece of binary data that is bigger than the column it is going into, the database usually refuses the write - but on three of the four kinds of database connection the extra bytes are quietly cut off first and the write succeeds, so the shortened value is stored with nothing to say it happened.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/Server/Connection/DotNetCommand.cs, src/engine/Server/Connection/MSSQLCommand.cs, libraries/Connection/Source/OLEDBConnection.cs, src/engine/Store.SQLite/SQLiteCommand.cs, libraries/ODBCConnection/Source/ODBCConnection.cs
repro: verified
severity: corruption
likelihood: unusual
tradeoffs: Nobody has reported it, the behaviour is the same as 3.1's on every shipped path, and turning a silent trim into an error changes what an existing application sees - a write that used to succeed would start failing, which is the correct outcome but still a behaviour change on a compatibility surface.
----
## What is wrong

A parameter that carries binary data to a database is described to the driver with a declared length - the length of the column it is going into - and the driver then refuses to send more bytes than that: it sends the first *n* and drops the rest, and the statement runs as if nothing happened. So a write of a value bigger than its column stores a shortened value and reports success, where the same write with the parameter left unbounded is refused by the database.

Three connection classes bound a binary parameter this way:

- `src/engine/Server/Connection/MSSQLCommand.cs` - `SqlDbType.Binary` with `Size` from `SQLByteArrayType.Length`. This is the shipped SQL Server device's own path and the SQL Server catalog store's, so it is the one that matters most.
- `libraries/Connection/Source/OLEDBConnection.cs` - `OleDbType.Binary` with the same `Size`.
- `src/engine/Store.SQLite/SQLiteCommand.cs` - `DbType.Binary` with the same `Size`.

The fourth, `libraries/ODBCConnection/Source/ODBCConnection.cs`, leaves it unbounded, with the measurement at the site; `libraries/PGSQLConnection/Source/PostgreSQLCommand.cs` leaves it unbounded too, for its own reason recorded there.

## Where the one fix goes

`DotNetCommand.SetParameters` in `src/engine/Server/Connection/DotNetCommand.cs` - the shared method every one of the five connection classes inherits - already contains half of this guard. When a **string** value is longer than the bound `PrepareParameters` declared, it grows the bound to the value's own length, so the whole value reaches the driver and the database decides whether to accept it. There is no such line for a byte array. That missing half is the root cause, and closing it fixes all five classes at once, whatever each of them declares in `PrepareParameters`.

It is the right rung to fix at for a second reason: it makes the bad state unreachable rather than fixing three instances of it, so a connection class added later cannot reintroduce the defect by copying a sibling.

## How the behaviour was measured

Measured 2026-12-08 through `ODBCCommand` against `ODBC Driver 17 for SQL Server` and SQL Server 2016 LocalDB, over a `binary(30)` column - the column the SQL Server device declares for the shared D4 type `SQLDevice.MSSQLBinary`, whose `Storage.Length` defaults to 30. "Bounded" is `Size` set to the declared length; "unbounded" is `Size` left alone.

| Value | Bounded | Unbounded |
| --- | --- | --- |
| 30 bytes (the column's width) | stored intact | stored intact |
| 24 bytes | stored, zero-padded to 30 by the column | stored, zero-padded to 30 by the column |
| 0 bytes | stored as 30 zero bytes | stored as 30 zero bytes |
| 40 bytes | **insert succeeds, first 30 bytes stored** | insert refused by the server |
| 24-byte value used as a key against the padded row | matches | matches |

So the bound makes no difference to any value the column can hold, and silently discards the part of a value it cannot. The same measurement through a `cast` rather than a column is the reproduction case now in `tests/DAE.Server.Tests/ODBCParameterTest.cs`.

**The three classes above were not measured, because each is a different provider.** The ODBC driver's trimming is the measured case; `Microsoft.Data.SqlClient`, `System.Data.OleDb` and the SQLite provider each have to be measured on their own before the entry above is treated as fact for them, and the fix should not be landed on the strength of the ODBC measurement alone. The strings half of `SetParameters` exists because the same thing was true of string parameters, which is corroboration rather than proof.

## Why a value can be longer than its column

Nothing between D4 and the parameter caps it. `Storage.Length` is a tag the device reads when it declares the column and when it builds `SQLByteArrayType`; the D4 value itself is an unbounded `Binary`, and no constraint ties the two together. So an application that declares a column of the shared `SQLDevice.MSSQLBinary` type and writes a value bigger than the tag reaches this path in ordinary use - it just has to be holding more data than it said it would.

## What a fix should and should not do

- The shortened write must become an error rather than a success. Which error is the database's business, not Dataphor's: growing the bound and letting the server refuse the statement is the behaviour the string half already has, and it keeps every provider's own message.
- Do not cap or validate the value in the device or in D4. The column's declared length is a storage hint, not a D4 constraint, and making it one is a separate and much larger question.
- A value the column *can* hold must keep behaving exactly as it does now, including the zero padding a fixed-length column applies and a key lookup with a value shorter than the column.
- The reproduction belongs at the connection layer, as the existing ODBC case is. A case per provider needs a live server for that provider, so each is gated the way the suite's other live passes are.

## Related

- `bug-mssql-binary-column-cannot-take-a-value` (in `implement/`) repairs the SQL Server device's scalar type for this same D4 type and explicitly scopes the connection layer out, so it does not collide with this.
- `bug-odbc-money-parameter-precision` is where this was found; its review removed the bound from the ODBC arm rather than ship a fourth instance, and the comment there records the measurement.
