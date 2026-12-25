description: Dataphor cannot use a picture or document column to tell one row from another when the table lives in a SQL Server or PostgreSQL database, so a table made only of such columns can hold just one row there. The test corpus says it should hold one row per distinct value.
prereq: bug-a-keyless-table-of-pictures-cannot-be-created-in-a-device
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs, libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLTypes.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/libraries/TestFramework.Coverage.Devices/Documents/InsertDeviceCase.d4, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs
tradeoffs: It changes what SQL reaches a customer's database for every comparison and every sort of a picture column, and on SQL Server it needs the column type to change from the one existing databases already have - so a maintainer may reasonably say that a table identified by its pictures is a strange thing to want, that the explicit `key` clause is the answer, and that one permanently recorded test failure is cheaper than that blast radius.
----
## What a user cannot do

In D4, `Binary` holds a picture or a file and `Graphic` holds an image. A table may be identified by such a column - "one row per distinct picture" - and in Dataphor's own in-memory storage it can be: two different pictures are two rows, and the same picture twice is refused.

A table held in a SQL Server or PostgreSQL database cannot do that. Dataphor works out which columns identify a row from the ones the storage can compare, and neither database is told how to compare a picture column, so a table made only of picture columns ends up identified by *nothing at all* - which in D4 means it holds exactly one row. A table with a picture column beside an ordinary one is identified by the ordinary column alone, which is usually what the writer wanted anyway; the one-row case is the one that surprises.

## What the specification says

Device case 70 of the device-coverage corpus (`tests/libraries/TestFramework.Coverage.Devices/Documents/InsertDeviceCase.d4`, the `System.Binary` type case at sequence 200) is the corpus's statement of what should happen: it creates a table of one `Binary` column with no `key` clause, stores a value, asserts that storing the same value again is refused, stores a *different* value, and asserts that storing *that* again is refused. The corpus is the record of correct behaviour for a device - there is no reference runtime, and the project's rules forbid editing an expected value to make a case pass - so this is a capability the corpus asks for and neither SQL device has ever had. The case has failed since before this port began.

Its sibling, case 17, is the same script over the device's own `SQLDevice.MSSQLBinary` type, and it works: that type is a fixed-width binary column, which SQL Server compares and indexes happily. So the obstacle is the column type D4's unbounded `Binary` is given, not anything about devices.

## Why it is not a small change

Three things have to be true at once, and today none of them is.

**The database has to be able to compare the column.** SQL Server is given a D4 `Binary` or `Graphic` column as `image` (`MSSQLBinary` and `MSSQLGraphic` in `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLTypes.cs`), and it will not compare, sort or index an `image` column at all. PostgreSQL is given `bytea`, which it will do all three with. So the two devices start from different places, and the SQL Server half needs the column type to change - which is a column type existing customer databases already contain, and the page `docs/migration-notes/devices-and-connections/column-types-a-device-declares.md` exists because that is a compatibility surface.

**The database has to be able to sort by it.** Every read of a device table is handed back in an order that includes the identifying columns, and the device has to produce that order in SQL (`SQLDevice.DetermineCursorBehavior` and `SQLDevice.TranslateOrder`, `libraries/SQLDevice/Source/SQLDevice.cs`). A device that can compare a column but not sort by it still cannot hold a table identified by it - the engine raises *does not support retrieval for the table variable* rather than reading the rows (measured 2026-12-09; the evidence is in `bug-a-keyless-table-of-pictures-cannot-be-created-in-a-device`).

**The database has to accept, or be allowed to skip, the index.** A device creates a unique index for every set of identifying columns, and no SQL Server binary column that can hold an unbounded value can be an index key. So the device needs a notion of "this column can be compared but not indexed" that it does not have today - a per-key `Storage.ShouldReconcile` tag already exists and is the nearest thing to it. Skipping the index is not a correctness problem: the engine checks the identifying columns itself before every insert, with a select it sends to the database. It is a performance and defence-in-depth question.

**And one ruling is needed before any of it.** Whether a comparison the database server evaluates is promised to give the same answer D4 would give is an open question, parked in `tickets/blocked/device-pushdown-comparison-and-order-semantics.md`. Teaching a device to compare picture columns is a new instance of exactly that question. PostgreSQL's `bytea` comparison happens to be bytewise, which is what D4's ordering of `Binary` is, so that half may be sound - but it is the owner's call, not this ticket's.

## What done would look like

- Device case 70 passes against a real SQL Server and a real PostgreSQL server, and the known-failure family that names this ticket in `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs` is removed rather than repointed.
- A keyless table of one picture column, created in either device, holds one row per distinct value.
- The two devices behave the same way, so that the same declaration does not infer different identifying columns depending on which database holds it.
- Whatever column type SQL Server is given instead of `image` has an entry on `docs/migration-notes/devices-and-connections/column-types-a-device-declares.md` saying what an existing table needs.

## If nothing is done

One device case stays a recorded known failure on both live device fixtures, with this ticket's slug on it, and the user's guide keeps the limitation in its list. An application that wants a table identified by a picture column writes an explicit `key` clause naming an ordinary column instead, which is what every shipped and sample library already does.

## Two more checks wait on this (added 24 December 2026 by the plan stage of `device-corpus-expectations-the-engine-contradicts`)

Two operator checks of the same corpus turn out to need the same capability, once the typing mistakes that stopped them running are repaired (`device-corpus-expectations-the-engine-contradicts` repairs them): `System.Binary(String)` sequence 1 (check 71) and `System.IsSpecial(Binary)` sequence 1 (check 568). Each stores rows that differ only in a `Binary` column, in a keyless table with one other column, so the table is identified by that other column alone and the second row is refused: *The table ListBinaryStringBinaryTestTable already has a row with String2 "07f9b0d7ea0843708a9e24245b19e12e"* and *The table ListBinaryBooleanTestTable already has a row with Boolean2 (False)*. Measured with the repaired text on SQL Server 2016 LocalDB and PostgreSQL 16.2, the same on both.

Check 71 has a second thing to say after that, and it has not been measured because the row never gets in. The engine's `Binary(String)` reads its argument as base64 (`SystemBinarySelectorNode` in `src/engine/DAE/Runtime.Instructions/SystemNodes.cs`), while both devices translate it to a cast of the text to bytes (`Convert(varbinary, ...)` and `(...)::bytea` in the two `SystemCatalog.d4` files), so read from the code the two will disagree once the rows are stored.
