description: A table that holds pictures or documents and was written without saying which of its columns identify a row can no longer be created in a SQL Server or PostgreSQL database - it is now refused outright, where before it was created and worked.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs, src/engine/DAE/Compiling/Compiler.cs, tests/libraries/TestFramework.Coverage.Devices/Documents/InsertDeviceCase.d4, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs
repro: verified
----
## What happens

A D4 table declaration may leave out the `key` clause, and the compiler then works out the key for itself: it takes every column whose type the engine can order. `bug-binary-comparison-needs-the-mssql-device` taught the engine to order `Binary` and `Graphic` - which it had to, because a table whose only column was one of those used to get a key of no columns and could hold exactly one row - so those columns are now part of an inferred key.

A table that lives in a SQL Server or PostgreSQL database cannot have such a key. A device refuses to store a table whose key holds a column *the device* cannot compare, and neither SQL device maps any comparison for `System.Binary` or `System.Graphic`. So

```
create table T { ID : Integer, Payload : Binary } in MSSQLDevice;
```

now fails to compile with Dataphor error 113221:

> Table "T" cannot be stored in device "MSSQLDevice" because the device does not support comparison for the type "System.Binary" of key column "Payload".

Before, `Payload` was simply left out of the inferred key, the table was created with a key of `{ ID }` and it worked. The same statement with an explicit `key { ID }` still works, which is what makes this narrow: only a declaration written without a `key` clause is affected.

**Verified** 2026-12-08, with no database server: the statement above was put through the recording device of `tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs` and both the SQL Server and the PostgreSQL subclass raised it. The refusal is made while the statement is compiled, in `SQLDevice.CheckSupported` (`libraries/SQLDevice/Source/SQLDevice.cs`), so no server is contacted and no SQL is generated.

## Why it is not simply a missing device map

Mapping the comparison operators for `System.Binary` in each device would get the statement past the refusal, and would then put the column into the unique index the device creates for every key with columns (`SQLDevice.TranslateCreateTable`). On SQL Server that index cannot exist: the device maps `System.Binary` and `System.Graphic` onto `image` (`MSSQLBinary` and `MSSQLGraphic` in `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs`), and SQL Server refuses an `image` column as an index key column outright. So the failure would move from compile time to the `create table` itself, which is worse. PostgreSQL's `bytea` can be indexed, so that half would work there - the two devices want different answers, which is the first thing this ticket has to settle.

Three candidate answers, and the ticket should choose between them rather than assume one:

- **The engine's inferred key skips a column the target device cannot compare.** The device is already known at the point the key is inferred, so this is reachable; it makes the engine's own notion of "comparable" depend on where the table lives, which is a change in what inference means and wants writing down.
- **Each device maps the comparisons, and the device stops putting a column it cannot index into an index.** This keeps the key in the engine, enforced by the engine, and lets the database hold the column without a unique index over it - so the device no longer guarantees the key it was given, which is a change of contract and probably needs saying in the user's guide beside the device.
- **The declaration is required to name its key, and the refusal is the answer.** Cheapest, and arguably the honest one, but it breaks statements that compiled before, and the error message does not tell the writer what to do about it.

Whatever is chosen, the error message deserves attention: it names the type and the column and is accurate, and it tells a reader nothing about adding a `key` clause.

## What a correct outcome looks like

- A declaration with no `key` clause, a `Binary` or `Graphic` column and a SQL device either creates a table that works, or is refused with a message that says what to write instead. It does not fail with a bare internal-sounding refusal, and it does not fail later against the database.
- Whatever is decided, the entry on `docs/migration-notes/d4-language.md` whose `Look for` cell names `Binary`, `Graphic` and `create table` says it. That entry carries the compile-time refusal today, written as the behaviour rather than as a defect.
- Device case 70 of the device-coverage corpus (`tests/libraries/TestFramework.Coverage.Devices/Documents/InsertDeviceCase.d4`, the `&ListTable({"Binary"})` case) is the corpus's own statement of what should happen: it creates `ListBinaryTestTable` with no `key` clause and then asserts that a second row holding the same value is refused. It fails today for this reason, and it is the case to run once a decision is made. There is no longer an entry to move here: `bug-pgsql-connection-discards-the-error-code` removed the known-failure family naming `bug-binary-comparison-needs-the-mssql-device` from `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs`, because case 70's result is no longer reported at all on a PostgreSQL server - the corpus's result rows for every case before its first server-side failure are discarded by the rollback that ticket introduced (`debt-the-device-corpus-loses-the-results-before-its-first-failure` owns that). So this ticket adds a new entry for the message case 70 produces rather than repointing an existing one, and it can only measure case 70 on PostgreSQL once that debt ticket has landed; the SQL Server side (`LiveDeviceTest`) reports it either way.
- A regression test that needs no database server: `DeviceTranslationGoldenTests` can reach this with a statement case, and its `UnsupportedCase` list - which today only takes expressions - is the shape to follow for a statement a device must refuse.
