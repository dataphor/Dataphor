description: Reading the text of a large-text column of an existing SQL Server or PostgreSQL table fails with an internal error whenever Dataphor, rather than the database, evaluates the expression.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/SystemNodes.cs, src/engine/DAE/Runtime.Data/DataValue.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs
repro: verified
severity: wrong-result
likelihood: normal-use
----
# A deferred text value reaches the engine as a stream handle, not as text

A column tagged `Storage.Deferred` is not fetched with the row. The device hands the engine a handle (`StreamID`) and reads the value when something opens it. Adopting a table sets the tag on every `text` column of a PostgreSQL table, and on `text` and `ntext` in SQL Server, giving the column the type `SQLDevice.SQLText`.

Asking such a value for its text in the engine fails: *Unable to cast object of type 'Alphora.Dataphor.DAE.Streams.StreamID' to type 'System.String'*.

## Measured

2026-12-25:

- PostgreSQL 16, over an adopted table with a `text` column `t`: `foreach row in adt do R := R + t.Value;` fails on every row. `adt { v, t.Value tv }` works, because the database evaluates it.
- SQL Server 2016 LocalDB and PostgreSQL 16, over a table created with `D : SQLDevice.SQLText { nil } tags { Storage.Deferred = 'true' }`: the same failure. A `String` column with the tag fails the same way.
- A `Binary` column with the tag works: `Length(D)` answers.

## Where

By reading only: `ScalarReadAccessorNode`, behind `SQLText.Value`, copies whatever it is given (`DataValue.CopyValue`), and for a `StreamID` that is another handle. Its result is declared `String`, and whatever uses it casts it to one.

## Expected

An expression over a deferred text value gives the same answer whether the database or the engine evaluates it. A value nothing asks for is still not fetched.
