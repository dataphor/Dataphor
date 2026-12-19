description: On the device that keeps each table in a file, dropping a table and creating a new one with the same name inside one transaction, and then rolling that transaction back, brings the old table back but leaves its file deleted, so its rows are gone the next time the server starts.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: libraries/SimpleDevice/Source/SimpleDevice.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, tests/DAE.Server.Tests/RolledBackDropTest.cs
repro: static
severity: corruption
likelihood: unusual
tradeoffs: The shape is narrow - a drop and a create of the same name in one transaction that is then rolled back, on a simple device - and the fix adds a second kind of pending state to the device session, a file deletion deferred until the create can no longer be rolled back, which has to be released at exactly the points the kept storage is.
----
## What is wrong

The simple device (class `SimpleDevice.SimpleDevice`) is a memory device that saves each table to a file named after the table, `<instance>/Data/<qualified table name>.dat`. Its session answers every user `create table` by deleting any file of that name (reconcile mode `command`, the default), so that a new table does not pick up an old table's rows.

`bug-rolling-back-a-drop-empties-a-memory-table` (K67) made a rolled-back `drop table` give the table back with its rows: the memory device keeps the dropped table's storage, and the simple device keeps its header and no longer deletes the file when the catalog's undo re-creates the table. But where the same transaction also creates a new table under the dropped table's name, that create is a user statement and deletes the file, which is the old table's file too. Rolling the transaction back then:

- undoes the new table's create, dropping it;
- gives the old table back with the storage the memory device kept - its rows, if the server had read the table since it started, and none if it had not, since the rows were then only in the file;
- leaves the file deleted, and the header given back says the rows in memory are already saved, so nothing writes the file again: after the next restart the table is empty.

Inferred from the code (`SimpleDeviceSession.InternalExecute`, the `CreateTableNode` branch); not run. To confirm: in a test like `RolledBackDropTest.ADropRolledBackKeepsASimpleDeviceTablesFile`, open a transaction, drop the table, create a table of the same name on the same device, roll back, then check the `.dat` file and, after a restart, the row count.

## Expected

A rolled-back transaction leaves the old table's file as it was, whatever the transaction created under the same name. The `NOTE:` at `_droppedHeaders` in `SimpleDevice.cs` records the gap; the K67 row in `docs/modernization-plan/known-defects.md` and `docs/architecture/devices/the-memory-device/dropping-a-table.md` name this ticket as what is not covered.
