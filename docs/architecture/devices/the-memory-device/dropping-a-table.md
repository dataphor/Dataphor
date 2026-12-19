# Dropping a table on the memory device

What a `drop table` does to a table on the in-memory device while a transaction is open, and how a rolled-back drop gives the table back with its rows. Part of the [Dataphor architecture](../../../architecture.md); how the device stores a table is on the parent page, [the-memory-device.md](../the-memory-device.md), and the related case of a rolled-back `alter table` is on [altering-a-table.md](altering-a-table.md).

## Why a drop cannot free the rows at once

Rolling a drop back is the catalog's job: the catalog device session logs each change it makes to a definition, and its undo of a drop is a `create table` of the same table variable, sent to the table's device like any other. The memory device used to free a dropped table's rows at the drop and answer that create by building a new, empty table, so a rolled-back drop reported success and gave the table back empty (K67). The simple device, a memory device that keeps each table in a file, also deleted the file on that create.

A second loss came first. The memory device keeps no undo of its own: the engine's undo log in `Schema.DeviceSession` records each insert, update and delete, and a rollback replays it in reverse. `Schema.DeviceSession.Execute` forgot every entry for a table before passing its drop to the device, so the changes a transaction made to the table before dropping it could not be undone either.

## What the device does now

A drop the device receives in a transaction (`MemoryDeviceSession.DefersDrop`) leaves the table's storage where it is, in the table collection for its `Storage.Scope`, and records it as kept. The undo log is kept with it: the session answers `KeepsUndoLogOfDroppedTable`, which `Execute` asks before forgetting the log, by keeping it. Nothing else reaches the kept storage, because the catalog no longer resolves the dropped table variable, and a table created under the same name is a new table variable with storage of its own (the collection matches by reference).

A rollback then runs in the order `ServerProcess.InternalRollbackTransaction` gives it. The undo of the rows comes first and finds the kept storage, so the table's rows become the ones it held before the transaction. The catalog's undo comes next, and its create reaches `EnsureNativeTable`, which finds the table variable still in its collection and hands the storage back; the record is taken off the kept list. Last, `AfterCatalogRollback` brings into step any table an alteration reached (K66), a table altered and then dropped included, since by then it has been given back - but not one still on the kept list, which is either dropped at a level still open or one whose undo failed.

Three kinds of drop still free the storage at once:

- **A drop received while the process is rolling back** (`InProcessRollback`), which is the catalog's undo of a create: nothing will ask for that table again.
- **A drop in a loading context**, which the catalog does not log, so no rollback undoes it. The server creates and drops the tables it checks a transaction's constraints with in one.
- **A drop at the level that created the table.** No rollback can undo it without undoing the create as well, so the table is gone either way. The session records the level of each table it creates in a transaction and hands the record to the outer level when an inner one commits, as the catalog does with its own undo. This keeps a table that a transaction creates, fills and drops for its own use from being held to the end of the transaction, and keeps the streams its undo log refers to from being held with it.

In the last two the session forgets the table's undo log itself, matching by reference; in the first, the levels still open began before the table existed and hold nothing logged against it. The engine's own removal matches by name and would also take the log of an earlier table of that name dropped in the same transaction and waiting to be given back.

The record of creates leaves out a create in a loading context for the same reason (`CatalogLogsDefinitionChange`). The catalog loads a table an earlier transaction created, at the first reference to it since the server started, by sending its device such a create; recorded, it made a transaction that referred to a table for the first time, read it and dropped it free the rows when it should have kept them.

## When the kept storage is released

The kept storage is released (`ReleaseDroppedTables`) at three points: the session's next outermost `begin`, the end of a rollback of the outermost level, and the session's close. It is not released at the outermost commit, for the reason the alteration record is not: the simple device saves its tables after the memory device's commit and can still fail there, and the rollback that follows needs the storage. So a committed drop of a table the transaction did not create holds that table's rows until the session's next transaction begins or the session closes.

## The simple device

The simple device's session takes the table's header off the device at the drop, and keeps it aside while the drop can be rolled back: the undo of the rows counts each change against that header, before the catalog's undo puts it back. A create received while the process is rolling back puts the kept header back and leaves the file alone. Where the table had never been read since the server started, its rows are only in the file and the memory device has no storage to keep; the first read after the rollback loads them from the file as usual.

A table's file is named after the table, so a table created again under the same name in the same transaction would read the dropped table's rows from it. An ordinary create deletes the file of an earlier table of its name; where that file belongs to a drop the session can still give back, the create moves it to a name of its own instead (`<name>.dat.<guid>.dropped`, which nothing reads). The undo of the drop moves it back, over any file the new table saved meanwhile, and `ReleaseDroppedTables` deletes it once the drop is final. Of two such drops of one name, at a level and at one nested in it, the create takes the file of the later. A server that stops abruptly before the transaction ends leaves the file under the moved name, and the dropped table, which the catalog never recorded as dropped, comes back without its rows, as it did when the create deleted the file.

The device marks a table as read by its name, so a read of the new table marks the dropped one as well, and the restored file would never be loaded. Where the dropped table had not been read before the drop, the undo takes the mark off again.

The Frontend device, another memory device, clears its designer and document-type lists when it receives a create of the tables that hold them; it no longer does so during a rollback.

## Not covered

Like the alteration record, the kept storage belongs to the device session that dropped the table. A table tagged `Storage.Scope` `Session` or `Process` has one copy per session or per process, and the drop and its undo reach only the copy of the session or process that ran them.
