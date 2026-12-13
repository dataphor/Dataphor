description: A table whose rows are kept privately per connection can be changed from one connection and not from the others, so after someone adds a sort order or a uniqueness rule to it the other connections stop being able to read it in that order until they reconnect.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/SessionAndProcessScopedTables.d4
repro: verified
severity: edge-case
likelihood: contrived
tradeoffs: Nothing in the product, in any shipped library or in any sample declares the tag this needs, so a maintainer may reasonably say that no application can be hitting it and that the fix - giving the device a way to reach a table's private copies in other sessions - costs more structure than the shape is worth.
----
## What is wrong

A table on the in-memory device normally holds one set of rows that every connection shares. A table *variable* can ask for something different with a tag on its declaration: `Storage.Scope = "Session"` gives each session its own private set of rows, and `Storage.Scope = "Process"` gives each connection within a session its own. The declaration itself - the columns, the keys, the declared sort orders - stays a single shared thing in the catalog that any of them can change.

Changing it only reaches the copy belonging to whoever ran the change. Each private copy carries its own internal indexes, built from the declaration as it stood when that copy was first used, and `bug-altering-a-memory-table-leaves-its-indexes-behind` taught the alteration to bring those indexes back into step - but it can only reach the one copy the altering connection holds. Every other copy goes on carrying the indexes it was built with, while the declaration they all share now promises more. A read in a newly added order from one of those connections fails, and goes on failing until that connection is closed and a fresh copy gets built.

Measured on 2026-12-13 through an in-process engine with no database server, over two connections of one session on a table declared `tags { Storage.Scope = "Process" }`, each holding one row:

- the connection that ran `alter table TP { create order { B } }` then read the table in that order without trouble;
- the other failed with *Table "General.TP" keeps no access path that can be read in order { B asc, A asc }*.

Dropping such a table has the same reach and the same shape: the rows held by every other connection are not released when the table goes, they are simply left behind until those connections close.

## Why this is filed rather than fixed

It is the same single code site in both arms - the in-memory device reaching for "the table this declaration stands for" and only ever finding the one its own connection holds - but closing it needs the device to be able to find a table variable's private copies across connections, which it has no way to do today. That is a structural change to how the device tracks its tables, not a correction at the call site, so it wants its own decision rather than being carried by the ticket that found it.

Nothing in `libraries/`, `samples/` or `tests/` declares `Storage.Scope` except the one coverage script that demonstrates the privacy itself (`SessionAndProcessScopedTables`), and that script never alters such a table, so nothing shipped is affected. An application that declares the tag and then alters such a table is.

## What done looks like

A change to a table's declaration reaches every private copy of it, or the device refuses the change with an error that says why - either is a defensible answer, and which one it should be is part of the decision. The reach of dropping such a table is settled the same way and in the same place. A block in `SessionAndProcessScopedTables.d4` pins whichever answer is chosen, over two connections as the measurement above was taken.
