description: When a SQL device is configured to write values into the text of its queries instead of passing them as parameters, a binary value is written in the wrong notation, and SQL Server stores the letters of that notation rather than the value - so data is silently corrupted instead of the statement failing.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLTypes.cs, libraries/SQLDevice/Source/SQLDevice.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs
repro: verified
severity: corruption
likelihood: unusual
tradeoffs: It takes a non-default device setting to reach at all, no deployment in evidence sets it, and a correct answer needs one literal form per SQL dialect rather than one shared implementation - so a maintainer may reasonably prefer to delete the unreachable code, or to make the setting refuse a binary column, over writing and testing four dialects' notations.
----
## What is wrong

A SQL device can send a value to its database in one of two ways: as a parameter the database driver binds, or written into the text of the statement as a literal. Which one it does is a setting on the device - `UseParametersForCursors`, a public property of `SQLDevice` and therefore a device attribute a `create device` statement can set - and each scalar type the device maps supplies the literal form for its own values. The literal form every binary-valued type supplies is base64 inside a cast, which is not the notation any of these databases uses for binary data.

The site is `SQLBinary.ToLiteral` and `SQLGraphic.ToLiteral` in `libraries/SQLDevice/Source/SQLTypes.cs`; the SQL Server and PostgreSQL devices' own binary types inherit both. All of them produce text of the shape `cast('AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0e' as binary(30))`.

## What it does, measured

Measured against SQL Server 2016 LocalDB on 2026-12-08:

```
select convert(varchar(200), cast('AQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0e' as binary(30)), 1);
-- 0x41514944424155474277674A4367734D4451345045424553457851564668
```

The value those 40 base64 characters encode is the bytes 1 to 30. What T-SQL stores is `0x4151494442415547...` - the ASCII codes of the characters `A`, `Q`, `I`, `D`, ... - truncated to the column's 30 bytes. T-SQL's `cast` from a character string to `binary` reinterprets the string's bytes; it does not decode base64, and it raises no error. So a binary value written this way is silently replaced by the text of its own encoding. On PostgreSQL the same text is not a valid `bytea` literal at all, so there the statement fails rather than corrupting, which is the better of the two outcomes.

## Why nothing hits it today

Both shipped SQL devices set `UseParametersForCursors` to true in their constructors (`libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs`, `libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs`), and with it on the device binds a parameter and never asks a scalar type for a literal. A device definition that sets the attribute to `False` turns the path on for every value the device writes, binary ones included. Nothing in this repository sets it, and nothing tests the off case, so this has been unreachable-by-default rather than unreachable since the code was written.

The SQL Server and PostgreSQL binary types each carry a `NOTE:` at the site pointing here, so a reader who finds the wrong literal finds this ticket.

## What correct would mean

Each database spells a binary literal its own way - SQL Server `0x0102...`, PostgreSQL `'\x0102'::bytea` or the escape form, and a third device would bring a third - so the shared base class cannot be right for all of them with one implementation. That is the shape of the work: either a per-device literal form with the base class refusing rather than guessing, or the setting declining to write a binary column as a literal at all, or - if the setting turns out to be a relic no deployment uses - deleting the literal implementations and the setting together. Whichever way it goes, the honest guard is a device-level pass with `UseParametersForCursors` off that writes and reads back one value of every type the device maps, not a case for binary alone: the same configuration asks every scalar type on the device for a literal, and only binary has been looked at.

Related but not the same site: `debt-sql-translation-coverage` in `plan/` covers the base SQL emitter as a unit - the tree-to-text step - not the scalar types' literal forms.
